using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Pipeline;
using WheelConvt.Core.Tools;

namespace WheelConvt.Core.Tests;

/// <summary>A tool runner that records what it was given and answers as told.</summary>
internal sealed class FakeToolRunner : IToolRunner
{
    public ConcurrentQueue<List<string>> Jobs { get; } = new();

    public Func<IReadOnlyList<string>, ConversionOutcome>? Answer { get; init; }

    public ConversionErrorCode? Throw { get; init; }

    public TimeSpan Delay { get; init; }

    public async Task<ConversionOutcome> RunAsync(ToolJob job, IReadOnlyList<Stream> inputs, Stream output, IProgress<ConversionProgress> progress, CancellationToken cancellationToken)
    {
        await Task.Delay(Delay, cancellationToken);
        var contents = new List<string>();
        foreach (var input in inputs)
        {
            using var ms = new MemoryStream();
            await input.CopyToAsync(ms, cancellationToken);
            contents.Add(Encoding.Latin1.GetString(ms.ToArray()));
        }

        Jobs.Enqueue(contents);
        if (Throw is { } code)
        {
            throw new ConversionException(code);
        }

        var outcome = Answer?.Invoke(contents) ?? ConversionOutcome.Plain;
        if (outcome.Skipped is null)
        {
            await output.WriteAsync(Encoding.ASCII.GetBytes("tool:" + string.Join("|", contents.Select(c => c[^2..]))), cancellationToken);
        }

        return outcome;
    }
}

/// <summary>Phase 2 T7: the tool batch pipeline (PHASE2_PLAN.md section 4; SPEC 5.4 AC2, AC5).</summary>
public sealed class ToolBatchPipelineTests : IDisposable
{
    private static readonly byte[] PngHeader = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R'];
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wcvt-toolbatch", Guid.NewGuid().ToString("N"));

    public ToolBatchPipelineTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    /// <summary>A PNG-signature file whose last two bytes identify it in the fake runner's output.</summary>
    private string Png(string name, string tag)
    {
        var p = Path.Combine(_dir, name);
        File.WriteAllBytes(p, [.. PngHeader, .. Encoding.ASCII.GetBytes(tag)]);
        return p;
    }

    private string Svg(string name)
    {
        var p = Path.Combine(_dir, name);
        File.WriteAllText(p, "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"1\" height=\"1\"/>");
        return p;
    }

    private static ToolCatalog Catalog() => ToolCatalog.Build(
    [
        ToolCatalogTests.Tool(ImageToolId.RotateFlip, [ImageFormat.Png, ImageFormat.Jpeg]),
        ToolCatalogTests.Tool(ImageToolId.Compress, [ImageFormat.Png]),
        ToolCatalogTests.Tool(ImageToolId.Combine, [ImageFormat.Png, ImageFormat.Svg], min: 2),
    ]);

    private static ToolBatchPipeline Pipeline(IToolRunner runner, IAllowanceGate? gate = null) =>
        new(runner, new SimpleOutputs(), gate ?? AlwaysAllowGate.Instance, Catalog(), 3);

    private static readonly ToolParameters Rotate = new RotateFlipParameters(RotateFlip.Rotate90Clockwise);
    private static readonly ToolParameters CombineA4 = new CombineParameters(PdfPageSize.A4);

    private string[] Files() => [.. Directory.GetFiles(_dir, "*", new EnumerationOptions { AttributesToSkip = 0 }).Select(Path.GetFileName).Order()!];

    [Fact]
    public async Task Per_file_tools_write_suffixed_outputs_and_skips_leave_nothing_behind()
    {
        var a = Png("a.png", "AA");
        var b = Png("b.png", "BB");
        var c = Png("c.png", "CC");
        var runner = new FakeToolRunner { Answer = contents => contents[0].EndsWith("BB", StringComparison.Ordinal) ? new ConversionOutcome([], ToolSkip.NotSmaller) : ConversionOutcome.Plain };
        var hashes = new[] { a, b, c }.Select(f => SHA256.HashData(File.ReadAllBytes(f))).ToList();

        var summary = await Pipeline(runner).RunAsync(new ToolBatchRequest([a, b, c], Rotate, ConversionOptions.Default), new Progress<BatchProgress>(), CancellationToken.None);

        Assert.Equal(2, summary.Succeeded);
        var skipped = Assert.Single(summary.Files, f => f.Outcome == FileOutcome.Skipped);
        Assert.Equal(ToolSkip.NotSmaller, skipped.ToolSkip);
        Assert.Equal(["a (rotated).png", "a.png", "b.png", "c (rotated).png", "c.png"], Files()); // no temp, no output for b
        Assert.Equal("tool:AA", File.ReadAllText(Path.Combine(_dir, "a (rotated).png")));
        Assert.Equal(hashes, new[] { a, b, c }.Select(f => SHA256.HashData(File.ReadAllBytes(f))).ToList()); // originals untouched
    }

    [Fact]
    public async Task Collisions_are_numbered_and_nothing_is_replaced()
    {
        var a = Png("a.png", "AA");
        File.WriteAllText(Path.Combine(_dir, "a (rotated).png"), "mine");
        var runner = new FakeToolRunner();
        await Pipeline(runner).RunAsync(new ToolBatchRequest([a], Rotate, ConversionOptions.Default), new Progress<BatchProgress>(), CancellationToken.None);
        var second = await Pipeline(runner).RunAsync(new ToolBatchRequest([a], Rotate, ConversionOptions.Default), new Progress<BatchProgress>(), CancellationToken.None);
        Assert.Equal("mine", File.ReadAllText(Path.Combine(_dir, "a (rotated).png")));
        Assert.EndsWith("a (rotated) (2).png", second.Files[0].OutputPath, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Files_the_tool_does_not_take_fail_and_the_others_continue()
    {
        var png = Png("a.png", "AA");
        var svg = Svg("logo.svg");
        var empty = Path.Combine(_dir, "empty.png");
        File.WriteAllBytes(empty, []);
        var summary = await Pipeline(new FakeToolRunner()).RunAsync(new ToolBatchRequest([svg, png, empty, Path.Combine(_dir, "gone.png")], CompressParameters.Level(CompressLevel.Smaller), ConversionOptions.Default), new Progress<BatchProgress>(), CancellationToken.None);
        Assert.Equal([FileOutcome.Failed, FileOutcome.Succeeded, FileOutcome.Failed, FileOutcome.Failed], summary.Files.Select(f => f.Outcome));
        Assert.Equal(ConversionErrorCode.UnsupportedFormat, summary.Files[0].Error);
        Assert.Equal(ConversionErrorCode.Corrupt, summary.Files[2].Error);
        Assert.Equal(ConversionErrorCode.SourceUnreadable, summary.Files[3].Error);
    }

    [Fact]
    public async Task Outputs_go_to_the_chosen_folder_when_set()
    {
        var other = Path.Combine(_dir, "out");
        Directory.CreateDirectory(other);
        var a = Png("a.png", "AA");
        var summary = await Pipeline(new FakeToolRunner()).RunAsync(new ToolBatchRequest([a], Rotate, ConversionOptions.Default, OutputLocation.ChosenFolder, other), new Progress<BatchProgress>(), CancellationToken.None);
        Assert.Equal(Path.Combine(other, "a (rotated).png"), summary.Files[0].OutputPath);
    }

    [Fact]
    public async Task Combine_is_one_job_in_natural_order_named_after_the_first_image()
    {
        var p10 = Png("page 10.png", "10");
        var p2 = Png("page 2.png", "02");
        var p1 = Png("page 1.png", "01");
        var gif = Path.Combine(_dir, "anim.gif");
        File.WriteAllBytes(gif, "GIF89a"u8.ToArray());
        var runner = new FakeToolRunner();

        var summary = await Pipeline(runner).RunAsync(new ToolBatchRequest([p10, gif, p2, p1], CombineA4, ConversionOptions.Default), new Progress<BatchProgress>(), CancellationToken.None);

        var job = Assert.Single(runner.Jobs);
        Assert.Equal(["01", "02", "10"], job.Select(c => c[^2..]));
        var output = Assert.Single(summary.Created);
        Assert.Equal(Path.Combine(_dir, "page 1 (combined).pdf"), output.OutputPath);
        Assert.Equal(3, summary.Succeeded); // every included image succeeded...
        Assert.Single(summary.Created);     // ...but there is one output, carried by the first page
        Assert.Equal(FileOutcome.Failed, summary.Files[1].Outcome); // the GIF
        Assert.Equal(["anim.gif", "page 1 (combined).pdf", "page 1.png", "page 10.png", "page 2.png"], Files());
    }

    [Fact]
    public async Task Images_the_tool_left_out_are_reported_and_the_name_follows_the_first_included()
    {
        var p1 = Png("p1.png", "01");
        var p2 = Png("p2.png", "02");
        var p3 = Png("p3.png", "03");
        var runner = new FakeToolRunner { Answer = _ => new ConversionOutcome([], FailedInputs: [new InputFailure(0, ConversionErrorCode.Corrupt)]) };
        var summary = await Pipeline(runner).RunAsync(new ToolBatchRequest([p1, p2, p3], CombineA4, ConversionOptions.Default), new Progress<BatchProgress>(), CancellationToken.None);
        Assert.Equal(ConversionErrorCode.Corrupt, summary.Files[0].Error);
        Assert.Equal(Path.Combine(_dir, "p2 (combined).pdf"), Assert.Single(summary.Created).OutputPath);
        Assert.Equal(2, summary.Succeeded);
    }

    [Fact]
    public async Task Combine_with_fewer_than_two_usable_images_writes_nothing()
    {
        var p1 = Png("p1.png", "01");
        var bad = Path.Combine(_dir, "bad.png");
        File.WriteAllBytes(bad, []);
        var runner = new FakeToolRunner();
        var summary = await Pipeline(runner).RunAsync(new ToolBatchRequest([p1, bad], CombineA4, ConversionOptions.Default), new Progress<BatchProgress>(), CancellationToken.None);
        Assert.Empty(runner.Jobs);
        Assert.Equal(ToolSkip.NotEnoughImages, summary.Files[0].ToolSkip);
        Assert.Equal(FileOutcome.Failed, summary.Files[1].Outcome);
        Assert.Equal(["bad.png", "p1.png"], Files());
    }

    [Theory]
    [InlineData(ConversionErrorCode.Corrupt, FileOutcome.Failed)]
    [InlineData(ConversionErrorCode.Cancelled, FileOutcome.Cancelled)]
    public async Task A_failed_combine_leaves_no_file_and_reports_every_image(ConversionErrorCode code, FileOutcome expected)
    {
        var files = new[] { Png("p1.png", "01"), Png("p2.png", "02") };
        var summary = await Pipeline(new FakeToolRunner { Throw = code }).RunAsync(new ToolBatchRequest(files, CombineA4, ConversionOptions.Default), new Progress<BatchProgress>(), CancellationToken.None);
        Assert.All(summary.Files, f => Assert.Equal(expected, f.Outcome));
        Assert.Equal(["p1.png", "p2.png"], Files());
    }

    [Fact]
    public async Task Undo_after_combine_recycles_only_the_pdf()
    {
        var files = new[] { Png("p1.png", "01"), Png("p2.png", "02"), Png("p3.png", "03") };
        var summary = await Pipeline(new FakeToolRunner()).RunAsync(new ToolBatchRequest(files, CombineA4, ConversionOptions.Default), new Progress<BatchProgress>(), CancellationToken.None);
        var bin = new RecordingBin();
        var results = Undo.Run(summary, bin);
        Assert.Equal(UndoOutcome.Recycled, Assert.Single(results).Outcome);
        Assert.Equal([Path.Combine(_dir, "p1 (combined).pdf")], bin.Recycled);
        Assert.All(files, f => Assert.True(File.Exists(f)));
    }

    [Fact]
    public async Task Allowance_and_cancel_are_respected()
    {
        var a = Png("a.png", "AA");
        var denied = await Pipeline(new FakeToolRunner(), new DenyGate()).RunAsync(new ToolBatchRequest([a], Rotate, ConversionOptions.Default), new Progress<BatchProgress>(), CancellationToken.None);
        Assert.Equal(ConversionErrorCode.AllowanceExhausted, denied.Files[0].Error);
        var deniedCombine = await Pipeline(new FakeToolRunner(), new DenyGate()).RunAsync(new ToolBatchRequest([a, Png("b.png", "BB")], CombineA4, ConversionOptions.Default), new Progress<BatchProgress>(), CancellationToken.None);
        Assert.All(deniedCombine.Files, f => Assert.Equal(ConversionErrorCode.AllowanceExhausted, f.Error));

        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
        var many = Enumerable.Range(0, 20).Select(i => Png($"m{i}.png", $"{i:00}")).ToList();
        var cancelled = await Pipeline(new FakeToolRunner { Delay = TimeSpan.FromSeconds(5) }).RunAsync(new ToolBatchRequest(many, Rotate, ConversionOptions.Default), new Progress<BatchProgress>(), cts.Token);
        Assert.All(cancelled.Files, f => Assert.Equal(FileOutcome.Cancelled, f.Outcome));
        Assert.DoesNotContain(Files(), f => f.StartsWith(".test-", StringComparison.Ordinal) || f.Contains("(rotated)", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Invalid_settings_or_an_unknown_tool_are_programming_errors()
    {
        var a = Png("a.png", "AA");
        await Assert.ThrowsAsync<ArgumentException>(() => Pipeline(new FakeToolRunner()).RunAsync(new ToolBatchRequest([a], ResizeParameters.Percent(0), ConversionOptions.Default), new Progress<BatchProgress>(), CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() => Pipeline(new FakeToolRunner()).RunAsync(new ToolBatchRequest([a], new StripMetadataParameters(), ConversionOptions.Default), new Progress<BatchProgress>(), CancellationToken.None)); // not in this catalogue
    }

    private sealed class RecordingBin : IRecycleBin
    {
        public List<string> Recycled { get; } = [];

        public bool IsAvailableFor(string path) => true;

        public bool TryRecycle(string path)
        {
            Recycled.Add(path);
            File.Delete(path);
            return true;
        }
    }
}

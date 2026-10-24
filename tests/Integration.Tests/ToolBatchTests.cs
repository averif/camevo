using System.Diagnostics;
using System.Security.Cryptography;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Pipeline;
using WheelConvt.Core.Tools;
using WheelConvt.Engines.Images;
using WheelConvt.Engines.Images.Tests;
using WheelConvt.Native.Files;

namespace WheelConvt.Integration.Tests;

/// <summary>
/// Phase 2 T7 end to end: real files, the real safe output files, the real sandboxed worker and the
/// real Recycle Bin (PHASE2_PLAN.md section 4; SPEC 5.4 AC2 never destructive, AC5 batch).
/// </summary>
public sealed class ToolBatchTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wcvt-int", Guid.NewGuid().ToString("N"));

    public ToolBatchTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
            // A just-killed worker can hold a handle for a moment; it's only %TEMP%.
        }
    }

    private static ToolBatchPipeline Pipeline(IToolRunner runner) =>
        new(runner, new SafeOutputFileFactory(), AlwaysAllowGate.Instance, ImageToolDeclarations.Catalog(), 2);

    private static readonly DateTime Stamp = new(2021, 5, 6, 7, 8, 9, DateTimeKind.Utc);

    private string Write(string name, byte[] bytes)
    {
        var p = Path.Combine(_dir, name);
        File.WriteAllBytes(p, bytes);
        File.SetLastWriteTimeUtc(p, Stamp);
        return p;
    }

    private string[] TempLeftovers() => Directory.GetFiles(_dir, ".wcvt-*", new EnumerationOptions { AttributesToSkip = 0 });

    private static void AssertUntouched(string path, byte[] hash)
    {
        Assert.Equal(hash, SHA256.HashData(File.ReadAllBytes(path)));
        Assert.Equal(Stamp, File.GetLastWriteTimeUtc(path));
    }

    public static TheoryData<string> EveryTool() => new() { "compress", "resize", "crop", "rotate", "strip" };

    private static ToolParameters For(string tool) => tool switch
    {
        "compress" => CompressParameters.Level(CompressLevel.Smallest),
        "resize" => ResizeParameters.Percent(50),
        "crop" => CropParameters.Aspect(1, 1),
        "rotate" => new RotateFlipParameters(RotateFlip.Rotate90Clockwise),
        _ => new StripMetadataParameters(),
    };

    /// <summary>Every same-format tool on real files: suffixed outputs, originals byte- and time-identical,
    /// no temp files left, and a second run numbers its outputs instead of replacing anything.</summary>
    [Theory]
    [MemberData(nameof(EveryTool))]
    public async Task Every_tool_writes_named_outputs_and_never_touches_the_originals(string tool)
    {
        var jpg = Write("photo.jpg", Fixtures.For(ImageFormat.Jpeg));
        var png = Write("shot.png", Fixtures.For(ImageFormat.Png));
        var hashes = new[] { jpg, png }.ToDictionary(f => f, f => SHA256.HashData(File.ReadAllBytes(f)));
        using var pool = Workers.Pool();
        var parameters = For(tool);

        var first = await Pipeline(pool).RunAsync(new ToolBatchRequest([jpg, png], parameters, ConversionOptions.Default), new Progress<BatchProgress>(), CancellationToken.None);
        var second = await Pipeline(pool).RunAsync(new ToolBatchRequest([jpg, png], parameters, ConversionOptions.Default), new Progress<BatchProgress>(), CancellationToken.None);

        foreach (var summary in new[] { first, second })
        {
            Assert.Equal(0, summary.Failed);
            foreach (var created in summary.Created)
            {
                Assert.Contains(ToolNaming.Suffix(parameters), Path.GetFileName(created.OutputPath!), StringComparison.Ordinal);
                Assert.True(Fixtures.Decode(File.ReadAllBytes(created.OutputPath!)).Width > 0);
            }
        }

        var firstNames = first.Created.Select(c => c.OutputPath!).ToHashSet();
        Assert.DoesNotContain(second.Created, c => firstNames.Contains(c.OutputPath!)); // numbered, never replaced
        Assert.All(second.Created, c => Assert.Contains(" (1).", c.OutputPath, StringComparison.Ordinal));
        foreach (var (path, hash) in hashes)
        {
            AssertUntouched(path, hash);
        }

        Assert.Empty(TempLeftovers());
    }

    [Fact]
    public async Task A_skipped_file_leaves_nothing_on_disk()
    {
        var small = Write("small.png", Fixtures.For(ImageFormat.Png));
        using var pool = Workers.Pool();
        var summary = await Pipeline(pool).RunAsync(new ToolBatchRequest([small], ResizeParameters.LongEdge(1920), ConversionOptions.Default), new Progress<BatchProgress>(), CancellationToken.None);
        Assert.Equal(ToolSkip.AlreadySmallEnough, summary.Files[0].ToolSkip);
        Assert.Equal(["small.png"], Directory.GetFiles(_dir, "*", new EnumerationOptions { AttributesToSkip = 0 }).Select(Path.GetFileName));
    }

    [Fact]
    public async Task Combine_writes_one_pdf_and_undo_recycles_only_it()
    {
        var b = Write("scan 2.png", Fixtures.For(ImageFormat.Png));
        var a = Write("scan 1.jpg", Fixtures.For(ImageFormat.Jpeg));
        var bad = Write("scan 3.jpg", Hostile.Truncated(Fixtures.For(ImageFormat.Jpeg)));
        var hashes = new[] { a, b, bad }.ToDictionary(f => f, f => SHA256.HashData(File.ReadAllBytes(f)));
        using var pool = Workers.Pool();

        var summary = await Pipeline(pool).RunAsync(new ToolBatchRequest([b, bad, a], new CombineParameters(PdfPageSize.A4), ConversionOptions.Default), new Progress<BatchProgress>(), CancellationToken.None);

        var pdf = Assert.Single(summary.Created).OutputPath!;
        Assert.Equal(Path.Combine(_dir, "scan 1 (combined).pdf"), pdf);
        Assert.Equal(FileOutcome.Failed, summary.Files[1].Outcome); // the damaged one, reported
        Assert.Equal(2, summary.Succeeded);
        Assert.StartsWith("%PDF-", System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(pdf), 0, 5), StringComparison.Ordinal);
        Assert.Empty(TempLeftovers());

        var undone = Undo.Run(summary, new RecycleBin());
        Assert.Equal(UndoOutcome.Recycled, Assert.Single(undone).Outcome);
        Assert.False(File.Exists(pdf));
        foreach (var (path, hash) in hashes)
        {
            AssertUntouched(path, hash);
        }
    }

    [Fact]
    public async Task Undo_after_a_tool_batch_recycles_its_outputs_only()
    {
        var a = Write("a.png", Fixtures.For(ImageFormat.Png));
        var b = Write("b.jpg", Fixtures.For(ImageFormat.Jpeg));
        using var pool = Workers.Pool();
        var summary = await Pipeline(pool).RunAsync(new ToolBatchRequest([a, b], new RotateFlipParameters(RotateFlip.Rotate180), ConversionOptions.Default), new Progress<BatchProgress>(), CancellationToken.None);
        var outputs = summary.Created.Select(c => c.OutputPath!).ToList();
        Assert.Equal(2, outputs.Count);

        var undone = Undo.Run(summary, new RecycleBin());
        Assert.All(undone, r => Assert.Equal(UndoOutcome.Recycled, r.Outcome));
        Assert.All(outputs, o => Assert.False(File.Exists(o)));
        Assert.True(File.Exists(a) && File.Exists(b));
    }

    [Fact]
    public async Task Cancel_stops_promptly_and_leaves_no_temp_files()
    {
        var noisy = Workers.NoisyPng(2500);
        var files = Enumerable.Range(0, 6).Select(i => Write($"big{i}.png", noisy)).ToList();
        using var pool = Workers.Pool();
        using var cts = new CancellationTokenSource();
        var run = Pipeline(pool).RunAsync(new ToolBatchRequest(files, CompressParameters.Level(CompressLevel.Smallest), ConversionOptions.Default), new Progress<BatchProgress>(), cts.Token);
        await Task.Delay(1500);
        var sw = Stopwatch.StartNew();
        await cts.CancelAsync();
        var summary = await run;
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(3), $"cancel took {sw.Elapsed.TotalSeconds:F1}s");
        Assert.True(summary.Cancelled >= 1);
        Assert.Empty(TempLeftovers());
    }
}

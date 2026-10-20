using System.Collections.Concurrent;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Output;
using WheelConvt.Core.Pipeline;

namespace WheelConvt.Core.Tests;

internal sealed class FakeRunner : IConversionRunner
{
    private int _active;

    public ConcurrentDictionary<int, ConversionErrorCode> FailOnCall { get; } = new();

    public TimeSpan Delay { get; init; }

    public int MaxConcurrent { get; private set; }

    public int Calls;

    public async Task<ConversionOutcome> RunAsync(ConversionJob job, Stream input, Stream output, IProgress<ConversionProgress> progress, CancellationToken cancellationToken)
    {
        var call = Interlocked.Increment(ref Calls);
        var now = Interlocked.Increment(ref _active);
        lock (this)
        {
            MaxConcurrent = Math.Max(MaxConcurrent, now);
        }

        try
        {
            await Task.Delay(Delay, cancellationToken);
            using var ms = new MemoryStream();
            await input.CopyToAsync(ms, cancellationToken);
            if (FailOnCall.TryGetValue(call, out var code))
            {
                throw new ConversionException(code);
            }

            await output.WriteAsync("converted"u8.ToArray(), cancellationToken);
            return ConversionOutcome.Plain;
        }
        finally
        {
            Interlocked.Decrement(ref _active);
        }
    }
}

/// <summary>Writes to a real temp file next to the target; commit = rename to the first free name.</summary>
internal sealed class SimpleOutputs : IOutputFileFactory
{
    public ConcurrentBag<string> Folders { get; } = [];

    public ISafeOutputFile Create(string directory)
    {
        Folders.Add(directory);
        return new Out(directory);
    }

    private sealed class Out(string dir) : ISafeOutputFile
    {
        private readonly string _temp = Path.Combine(dir, $".test-{Guid.NewGuid():N}.tmp");
        private FileStream? _stream;
        private bool _committed;

        public Stream Stream => _stream ??= new FileStream(_temp, FileMode.CreateNew);

        public string Commit(IEnumerable<string> candidates)
        {
            Stream.Flush();
            _stream!.Dispose();
            foreach (var c in candidates)
            {
                try
                {
                    File.Move(_temp, c, overwrite: false);
                    _committed = true;
                    return c;
                }
                catch (IOException) when (File.Exists(c))
                {
                }
            }

            throw new ConversionException(ConversionErrorCode.CannotWriteOutput);
        }

        public void Dispose()
        {
            _stream?.Dispose();
            if (!_committed)
            {
                File.Delete(_temp);
            }
        }
    }
}

internal sealed class DenyGate : IAllowanceGate
{
    public ValueTask<bool> TryConsumeAsync(CancellationToken cancellationToken) => ValueTask.FromResult(false);
}

public sealed class BatchPipelineTests : IDisposable
{
    private static readonly byte[] PngHeader = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R'];
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wcvt-batch", Guid.NewGuid().ToString("N"));

    public BatchPipelineTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static CapabilityMatrix Matrix() => CapabilityMatrix.Build([new FakeConverter("x",
        new ConversionPair(ImageFormat.Png, ImageFormat.Jpeg),
        new ConversionPair(ImageFormat.Jpeg, ImageFormat.Png),
        new ConversionPair(ImageFormat.Png, ImageFormat.WebP))]);

    private string Png(string name)
    {
        var p = Path.Combine(_dir, name);
        File.WriteAllBytes(p, PngHeader);
        return p;
    }

    private static BatchPipeline Pipeline(IConversionRunner runner, IOutputFileFactory? outputs = null, IAllowanceGate? gate = null, int parallel = 3) =>
        new(runner, outputs ?? new SimpleOutputs(), gate ?? AlwaysAllowGate.Instance, Matrix(), parallel);

    [Fact]
    public async Task One_bad_file_in_ten_does_not_stop_the_other_nine()
    {
        var files = Enumerable.Range(0, 10).Select(i => Png($"img{i}.png")).ToList();
        var runner = new FakeRunner();
        runner.FailOnCall[4] = ConversionErrorCode.Corrupt;
        var summary = await Pipeline(runner).RunAsync(new BatchRequest(files, ImageFormat.Jpeg, ConversionOptions.Default), new Progress<BatchProgress>(), CancellationToken.None);

        Assert.Equal(9, summary.Succeeded);
        Assert.Equal(1, summary.Failed);
        Assert.Equal(ConversionErrorCode.Corrupt, Assert.Single(summary.Files, f => f.Outcome == FileOutcome.Failed).Error);
        Assert.All(summary.Created, f => Assert.Equal("converted", File.ReadAllText(f.OutputPath!)));
        Assert.Equal(9, Directory.GetFiles(_dir, "*.jpg").Length);
        Assert.Empty(Directory.GetFiles(_dir, ".test-*"));
    }

    [Fact]
    public async Task Parallelism_is_bounded()
    {
        var files = Enumerable.Range(0, 12).Select(i => Png($"p{i}.png")).ToList();
        var runner = new FakeRunner { Delay = TimeSpan.FromMilliseconds(50) };
        await Pipeline(runner, parallel: 3).RunAsync(new BatchRequest(files, ImageFormat.Jpeg, ConversionOptions.Default), new Progress<BatchProgress>(), CancellationToken.None);
        Assert.InRange(runner.MaxConcurrent, 1, 3);
        Assert.Equal(12, runner.Calls);
    }

    [Fact]
    public async Task Cancel_stops_promptly_marks_the_rest_cancelled_and_leaves_no_temp_files()
    {
        var files = Enumerable.Range(0, 8).Select(i => Png($"c{i}.png")).ToList();
        var runner = new FakeRunner { Delay = TimeSpan.FromSeconds(30) };
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var summary = await Pipeline(runner, parallel: 2).RunAsync(new BatchRequest(files, ImageFormat.Jpeg, ConversionOptions.Default), new Progress<BatchProgress>(), cts.Token);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(3));
        Assert.Equal(8, summary.Cancelled);
        Assert.Empty(Directory.GetFiles(_dir, "*.jpg"));
        Assert.Empty(Directory.GetFiles(_dir, ".test-*"));
    }

    [Fact]
    public async Task File_already_in_target_format_is_skipped()
    {
        var summary = await Pipeline(new FakeRunner()).RunAsync(new BatchRequest([Png("a.png")], ImageFormat.Png, ConversionOptions.Default), new Progress<BatchProgress>(), CancellationToken.None);
        Assert.Equal(FileOutcome.Skipped, summary.Files[0].Outcome);
    }

    [Fact]
    public async Task File_changed_since_the_drag_is_re_detected()
    {
        var path = Png("changed.png");
        File.WriteAllText(path, "GIF89a now a gif");
        var runner = new FakeRunner();
        var summary = await Pipeline(runner).RunAsync(new BatchRequest([path], ImageFormat.Jpeg, ConversionOptions.Default), new Progress<BatchProgress>(), CancellationToken.None);
        Assert.Equal(ConversionErrorCode.UnsupportedFormat, summary.Files[0].Error);
        Assert.Equal(0, runner.Calls);
    }

    [Fact]
    public async Task Missing_and_empty_files_fail_with_typed_errors()
    {
        var empty = Path.Combine(_dir, "empty.png");
        File.WriteAllBytes(empty, []);
        var summary = await Pipeline(new FakeRunner()).RunAsync(new BatchRequest([Path.Combine(_dir, "gone.png"), empty], ImageFormat.Jpeg, ConversionOptions.Default), new Progress<BatchProgress>(), CancellationToken.None);
        Assert.Equal(ConversionErrorCode.SourceUnreadable, summary.Files[0].Error);
        Assert.Equal(ConversionErrorCode.Corrupt, summary.Files[1].Error);
    }

    [Fact]
    public async Task Allowance_gate_is_consulted_for_every_conversion()
    {
        var runner = new FakeRunner();
        var summary = await Pipeline(runner, gate: new DenyGate()).RunAsync(new BatchRequest([Png("g.png")], ImageFormat.Jpeg, ConversionOptions.Default), new Progress<BatchProgress>(), CancellationToken.None);
        Assert.Equal(ConversionErrorCode.AllowanceExhausted, summary.Files[0].Error);
        Assert.Equal(0, runner.Calls);
    }

    [Fact]
    public async Task Chosen_output_folder_is_used()
    {
        var target = Path.Combine(_dir, "out");
        Directory.CreateDirectory(target);
        var outputs = new SimpleOutputs();
        var summary = await Pipeline(new FakeRunner(), outputs).RunAsync(new BatchRequest([Png("f.png")], ImageFormat.Jpeg, ConversionOptions.Default, OutputLocation.ChosenFolder, target), new Progress<BatchProgress>(), CancellationToken.None);
        Assert.Equal(Path.Combine(target, "f.jpg"), summary.Files[0].OutputPath);
        Assert.Equal([target], outputs.Folders);
    }

    [Fact]
    public async Task Collisions_are_numbered()
    {
        var src = Png("n.png");
        File.WriteAllText(Path.Combine(_dir, "n.jpg"), "existing");
        var summary = await Pipeline(new FakeRunner()).RunAsync(new BatchRequest([src], ImageFormat.Jpeg, ConversionOptions.Default), new Progress<BatchProgress>(), CancellationToken.None);
        Assert.Equal(Path.Combine(_dir, "n (1).jpg"), summary.Files[0].OutputPath);
        Assert.Equal("existing", File.ReadAllText(Path.Combine(_dir, "n.jpg")));
    }

    [Fact]
    public async Task Progress_counts_every_file()
    {
        var reports = new ConcurrentBag<BatchProgress>();
        var files = Enumerable.Range(0, 5).Select(i => Png($"r{i}.png")).ToList();
        await Pipeline(new FakeRunner()).RunAsync(new BatchRequest(files, ImageFormat.Jpeg, ConversionOptions.Default), new SyncProgress<BatchProgress>(reports.Add), CancellationToken.None);
        Assert.Equal(5, reports.Count);
        Assert.Contains(new BatchProgress(5, 5), reports);
    }

    private sealed class SyncProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}

public sealed class UndoTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wcvt-undo", Guid.NewGuid().ToString("N"));

    public UndoTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private sealed class FakeBin(bool available) : IRecycleBin
    {
        public List<string> Recycled { get; } = [];

        public bool IsAvailableFor(string path) => available;

        public bool TryRecycle(string path)
        {
            Recycled.Add(path);
            File.Delete(path);
            return true;
        }
    }

    private FileResult Created(string name, string content = "out")
    {
        var p = Path.Combine(_dir, name);
        File.WriteAllText(p, content);
        var info = new FileInfo(p);
        return new FileResult(0, FileOutcome.Succeeded, p, OutputLength: info.Length, OutputWrittenUtc: info.LastWriteTimeUtc);
    }

    [Fact]
    public void Recycles_only_unchanged_outputs_and_never_touches_anything_else()
    {
        var keep = Created("keep.jpg");
        var edited = Created("edited.jpg");
        File.AppendAllText(edited.OutputPath!, " user edit");
        var gone = Created("gone.jpg");
        File.Delete(gone.OutputPath!);
        var original = Path.Combine(_dir, "original.png");
        File.WriteAllText(original, "source");

        var bin = new FakeBin(available: true);
        var summary = new BatchSummary([keep, edited, gone, new FileResult(1, FileOutcome.Failed, Error: ConversionErrorCode.Corrupt)]);
        var results = Undo.Run(summary, bin);

        Assert.Equal([UndoOutcome.Recycled, UndoOutcome.ChangedSinceCreated, UndoOutcome.Missing], results.Select(r => r.Outcome));
        Assert.Equal([keep.OutputPath!], bin.Recycled);
        Assert.True(File.Exists(edited.OutputPath));
        Assert.True(File.Exists(original));
    }

    [Fact]
    public void Without_a_recycle_bin_nothing_is_deleted()
    {
        var file = Created("x.jpg");
        var bin = new FakeBin(available: false);
        var results = Undo.Run(new BatchSummary([file]), bin);
        Assert.Equal(UndoOutcome.NoRecycleBin, results[0].Outcome);
        Assert.Empty(bin.Recycled);
        Assert.True(File.Exists(file.OutputPath));
    }

    private sealed class ThrowingBin(Exception toThrow, string failOn) : IRecycleBin
    {
        public List<string> Recycled { get; } = [];

        public bool IsAvailableFor(string path) => true;

        public bool TryRecycle(string path)
        {
            if (path.EndsWith(failOn, StringComparison.Ordinal))
            {
                throw toThrow;
            }

            Recycled.Add(path);
            File.Delete(path);
            return true;
        }
    }

    [Theory]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(UnauthorizedAccessException))]
    public void A_file_that_errors_is_reported_failed_and_the_others_are_still_undone(Type error)
    {
        var bad = Created("locked.jpg");
        var good = Created("fine.jpg");
        var bin = new ThrowingBin((Exception)Activator.CreateInstance(error)!, "locked.jpg");

        var results = Undo.Run(new BatchSummary([bad, good]), bin);

        Assert.Equal([UndoOutcome.Failed, UndoOutcome.Recycled], results.Select(r => r.Outcome));
        Assert.True(File.Exists(bad.OutputPath));
        Assert.False(File.Exists(good.OutputPath));
    }
}

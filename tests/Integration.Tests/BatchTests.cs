using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using NetVips;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Pipeline;
using WheelConvt.Engines.Images;
using WheelConvt.Engines.Images.Tests;
using WheelConvt.Native.Files;

namespace WheelConvt.Integration.Tests;

/// <summary>Slice 7, end to end: real pipeline, real sandboxed worker, real crash-proof outputs.
/// SPEC 5.4 AC2 (never destructive), AC5 (batch), AC7 (performance), 5.2 (100 MP, Undo).</summary>
public sealed class BatchTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wcvt-int", Guid.NewGuid().ToString("N"));

    public BatchTests() => Directory.CreateDirectory(_dir);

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

    private static BatchPipeline Pipeline(IConversionRunner runner, int parallel = 2) =>
        new(runner, new SafeOutputFileFactory(), AlwaysAllowGate.Instance, CapabilityMatrix.Build([new ImageConverter()]), parallel);

    private string Write(string name, byte[] bytes)
    {
        var p = Path.Combine(_dir, name);
        File.WriteAllBytes(p, bytes);
        File.SetLastWriteTimeUtc(p, new DateTime(2021, 5, 6, 7, 8, 9, DateTimeKind.Utc));
        return p;
    }

    private string[] TempLeftovers() =>
        Directory.GetFiles(_dir, ".wcvt-*", new EnumerationOptions { AttributesToSkip = 0 });

    [Fact]
    public async Task Ten_files_one_bad_nine_converted_summary_exact_originals_untouched()
    {
        var files = Enumerable.Range(0, 9).Select(i => Write($"photo{i}.png", Fixtures.For(ImageFormat.Png))).ToList();
        files.Insert(5, Write("broken.png", Hostile.Truncated(Fixtures.For(ImageFormat.Png))));
        var before = files.ToDictionary(f => f, f => (SHA256.HashData(File.ReadAllBytes(f)), File.GetLastWriteTimeUtc(f)));

        using var pool = Workers.Pool();
        var summary = await Pipeline(pool).RunAsync(new BatchRequest(files, ImageFormat.WebP, ConversionOptions.Default), new Progress<BatchProgress>(), CancellationToken.None);

        Assert.Equal(9, summary.Succeeded);
        Assert.Equal(1, summary.Failed);
        Assert.Equal(0, summary.Cancelled + summary.Skipped);
        var failed = Assert.Single(summary.Files, f => f.Outcome == FileOutcome.Failed);
        Assert.Equal(5, failed.Index);
        Assert.Contains(failed.Error, new ConversionErrorCode?[] { ConversionErrorCode.Truncated, ConversionErrorCode.Corrupt });

        foreach (var created in summary.Created)
        {
            Assert.EndsWith(".webp", created.OutputPath, StringComparison.Ordinal);
            Assert.Equal(Fixtures.W, Fixtures.Decode(File.ReadAllBytes(created.OutputPath!)).Width);
        }

        Assert.False(File.Exists(Path.Combine(_dir, "broken.webp")));
        Assert.Empty(TempLeftovers());
        foreach (var (f, (hash, time)) in before)
        {
            Assert.Equal(hash, SHA256.HashData(File.ReadAllBytes(f)));
            Assert.Equal(time, File.GetLastWriteTimeUtc(f));
        }
    }

    [Fact]
    public async Task Running_twice_numbers_the_outputs_and_never_overwrites()
    {
        var src = Write("same.png", Fixtures.For(ImageFormat.Png));
        using var pool = Workers.Pool();
        var first = await Pipeline(pool).RunAsync(new BatchRequest([src], ImageFormat.Jpeg, ConversionOptions.Default), new Progress<BatchProgress>(), CancellationToken.None);
        var firstBytes = File.ReadAllBytes(first.Files[0].OutputPath!);
        var second = await Pipeline(pool).RunAsync(new BatchRequest([src], ImageFormat.Jpeg, ConversionOptions.Default with { JpegQuality = 20 }), new Progress<BatchProgress>(), CancellationToken.None);
        Assert.Equal(Path.Combine(_dir, "same.jpg"), first.Files[0].OutputPath);
        Assert.Equal(Path.Combine(_dir, "same (1).jpg"), second.Files[0].OutputPath);
        Assert.Equal(firstBytes, File.ReadAllBytes(first.Files[0].OutputPath!));
    }

    [Fact]
    public async Task Cancel_stops_promptly_and_cleans_up_temp_files()
    {
        var noisy = Workers.NoisyPng(2500);
        var files = Enumerable.Range(0, 6).Select(i => Write($"big{i}.png", noisy)).ToList();
        using var pool = Workers.Pool();
        using var cts = new CancellationTokenSource();
        var run = Pipeline(pool).RunAsync(new BatchRequest(files, ImageFormat.Avif, ConversionOptions.Default with { AvifSpeed = AvifSpeed.Best }), new Progress<BatchProgress>(), cts.Token);
        await Task.Delay(1500);
        var sw = Stopwatch.StartNew();
        await cts.CancelAsync();
        var summary = await run;
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(3), $"cancel took {sw.Elapsed.TotalSeconds:F1}s");

        Assert.Equal(6, summary.Files.Count);
        Assert.True(summary.Cancelled >= 1);
        Assert.Equal(6, summary.Succeeded + summary.Cancelled);
        Assert.Empty(TempLeftovers());
        Assert.Equal(summary.Succeeded, Directory.GetFiles(_dir, "*.avif").Length);
        foreach (var created in summary.Created)
        {
            Assert.Equal(2500, Fixtures.Decode(File.ReadAllBytes(created.OutputPath!)).Width); // complete files only
        }
    }

    [Fact]
    public async Task Undo_moves_created_outputs_to_the_recycle_bin_and_keeps_originals()
    {
        var src = Write("undo-me.png", Fixtures.For(ImageFormat.Png));
        using var pool = Workers.Pool();
        var summary = await Pipeline(pool).RunAsync(new BatchRequest([src], ImageFormat.Tiff, ConversionOptions.Default), new Progress<BatchProgress>(), CancellationToken.None);
        var output = summary.Files[0].OutputPath!;
        Assert.True(File.Exists(output));

        var results = Undo.Run(summary, new RecycleBin());
        Assert.Equal(UndoOutcome.Recycled, Assert.Single(results).Outcome);
        Assert.False(File.Exists(output));
        Assert.True(File.Exists(src));
    }

    [Fact]
    public async Task Hundred_megapixel_image_converts_within_the_memory_cap()
    {
        var src = Write("panorama.jpg", Image.Gaussnoise(10_000, 10_000, mean: 128, sigma: 40).Cast(Enums.BandFormat.Uchar).Bandjoin(Image.Black(10_000, 10_000) + 90, Image.Black(10_000, 10_000) + 200).Cast(Enums.BandFormat.Uchar).Copy(interpretation: Enums.Interpretation.Srgb).JpegsaveBuffer(q: 85));
        using var pool = Workers.Pool(o => o with { MaxWorkers = 1 }); // default 2 GB cap and 120 s wall clock
        var summary = await Pipeline(pool, parallel: 1).RunAsync(new BatchRequest([src], ImageFormat.WebP, ConversionOptions.Default), new Progress<BatchProgress>(), CancellationToken.None);
        var file = Assert.Single(summary.Files);
        Assert.True(file.Outcome == FileOutcome.Succeeded, $"{file.Outcome} {file.Error}");
        var img = Image.NewFromFile(file.OutputPath!);
        Assert.Equal((10_000, 10_000), (img.Width, img.Height));
    }

    /// <summary>AC7: 12 MP JPG→WebP. The baseline lives in docs/perf-baseline.json (recorded on the
    /// owner's dev PC); the test fails on a regression beyond PERF_TOLERANCE × baseline (default 2).</summary>
    [Fact]
    [Trait("Category", "Performance")]
    public async Task Twelve_megapixel_jpeg_to_webp_stays_within_the_baseline()
    {
        var photo = Image.Gaussnoise(4000, 3000, mean: 128, sigma: 30).Cast(Enums.BandFormat.Uchar);
        var src = Write("12mp.jpg", photo.Bandjoin(photo.Rot180(), photo.Flip(Enums.Direction.Horizontal)).Copy(interpretation: Enums.Interpretation.Srgb).JpegsaveBuffer(q: 90));
        using var pool = Workers.Pool(o => o with { MaxWorkers = 1 });
        var pipeline = Pipeline(pool, parallel: 1);
        await pipeline.RunAsync(new BatchRequest([Write("warm.png", Fixtures.For(ImageFormat.Png))], ImageFormat.WebP, ConversionOptions.Default), new Progress<BatchProgress>(), CancellationToken.None);

        var times = new List<double>();
        for (var i = 0; i < 3; i++)
        {
            var sw = Stopwatch.StartNew();
            var s = await pipeline.RunAsync(new BatchRequest([src], ImageFormat.WebP, ConversionOptions.Default), new Progress<BatchProgress>(), CancellationToken.None);
            times.Add(sw.Elapsed.TotalMilliseconds);
            Assert.Equal(1, s.Succeeded);
        }

        var median = times.Order().ElementAt(1);
        var baselinePath = Path.Combine(MatrixRoot(), "docs", "perf-baseline.json");
        if (Environment.GetEnvironmentVariable("RECORD_PERF_BASELINE") == "1")
        {
            File.WriteAllText(baselinePath, JsonSerializer.Serialize(new Dictionary<string, object>
            {
                ["jpg_to_webp_12mp_ms"] = Math.Round(median),
                ["recorded"] = DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["machine"] = $"{Environment.ProcessorCount} logical CPUs, {Environment.OSVersion.VersionString}",
            }, new JsonSerializerOptions { WriteIndented = true }));
            return;
        }

        Assert.True(File.Exists(baselinePath), "docs/perf-baseline.json missing; record it with RECORD_PERF_BASELINE=1");
        var baseline = JsonDocument.Parse(File.ReadAllText(baselinePath)).RootElement.GetProperty("jpg_to_webp_12mp_ms").GetDouble();
        var tolerance = double.TryParse(Environment.GetEnvironmentVariable("PERF_TOLERANCE"), NumberStyles.Float, CultureInfo.InvariantCulture, out var t) ? t : 2.0;
        Assert.True(median <= baseline * tolerance, $"12 MP JPG→WebP took {median:F0} ms; baseline {baseline:F0} ms × {tolerance}");
    }

    private static string MatrixRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "WheelConvt.sln")))
        {
            dir = dir.Parent;
        }

        return dir!.FullName;
    }
}

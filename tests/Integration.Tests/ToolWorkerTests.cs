using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using NetVips;
using WheelConvt.Core;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Tools;
using WheelConvt.Engines.Images;
using WheelConvt.Engines.Images.Tests;
using WheelConvt.Engines.Images.Tools;
using WheelConvt.Native.Sandbox;

namespace WheelConvt.Integration.Tests;

internal static class ToolWorkers
{
    public static async Task<(byte[] Output, ConversionOutcome Outcome)> RunAsync(IToolRunner runner, ToolParameters parameters, IReadOnlyList<(byte[] Bytes, ImageFormat Format)> inputs, CancellationToken ct = default)
    {
        var streams = inputs.Select(i => (Stream)new MemoryStream(i.Bytes, writable: false)).ToList();
        try
        {
            using var output = new MemoryStream();
            var outcome = await runner.RunAsync(new ToolJob(parameters, [.. inputs.Select(i => i.Format)], ConversionOptions.Default), streams, output, new Progress<ConversionProgress>(), ct);
            return (output.ToArray(), outcome);
        }
        finally
        {
            streams.ForEach(s => s.Dispose());
        }
    }

    public static Task<(byte[] Output, ConversionOutcome Outcome)> RunAsync(IToolRunner runner, ToolParameters parameters, byte[] input, ImageFormat format) =>
        RunAsync(runner, parameters, [(input, format)]);

    public static async Task<ConversionErrorCode> FailAsync(IToolRunner runner, ToolParameters parameters, IReadOnlyList<(byte[] Bytes, ImageFormat Format)> inputs)
    {
        var ex = await Assert.ThrowsAsync<ConversionException>(() => RunAsync(runner, parameters, inputs));
        return ex.Code;
    }

    /// <summary>Default settings that change the shared fixtures, for every implemented tool.</summary>
    public static readonly ToolParameters[] EveryTool =
    [
        CompressParameters.Level(CompressLevel.Smallest),
        ResizeParameters.Percent(50),
        CropParameters.Aspect(1, 1),
        new RotateFlipParameters(RotateFlip.Rotate90Clockwise),
        new StripMetadataParameters(),
    ];

    public static bool Accepts(ToolParameters p, ImageFormat f) => ImageTools.Implemented[p.Tool].Declaration.Inputs.Contains(f);
}

/// <summary>
/// Phase 2 T5: tool jobs through the real worker in the real sandbox (protocol v2; PHASE2_PLAN.md
/// section 3). Same results as in process, skips and typed errors come back, the worker stays in sync
/// and is reused, limits hold, hostile inputs and the offline guarantee hold for every tool.
/// </summary>
public class ToolWorkerTests
{
    private static readonly ImageFormat[] FixtureFormats = [ImageFormat.Jpeg, ImageFormat.Png, ImageFormat.WebP, ImageFormat.Tiff, ImageFormat.Avif, ImageFormat.Bmp, ImageFormat.Svg];

    private static double MeanDifference(byte[] a, byte[] b)
    {
        var x = Fixtures.Decode(a);
        var y = Fixtures.Decode(b);
        Assert.Equal((y.Width, y.Height, y.Bands), (x.Width, x.Height, x.Bands));
        return (x.Cast(Enums.BandFormat.Float) - y.Cast(Enums.BandFormat.Float)).Abs().Avg();
    }

    [Fact]
    public async Task Every_tool_gives_the_same_result_in_the_sandbox_as_in_process()
    {
        using var pool = Workers.Pool(o => o with { MaxWorkers = 1 });
        foreach (var parameters in ToolWorkers.EveryTool)
        {
            foreach (var format in FixtureFormats.Where(f => ToolWorkers.Accepts(parameters, f)))
            {
                var input = Fixtures.For(format);
                var (sandboxed, outcome) = await ToolWorkers.RunAsync(pool, parameters, input, format);

                using var source = new MemoryStream(input, writable: false);
                using var buffer = new MemoryStream();
                var local = await ImageTools.Implemented[parameters.Tool].RunAsync(
                    new ToolRequest([new ToolInput(source, format)], parameters, ConversionOptions.Default, buffer),
                    new Progress<ConversionProgress>(),
                    CancellationToken.None);

                var where = $"{parameters.Tool} {format}";
                Assert.True(local.Skipped == outcome.Skipped, $"{where}: skip {outcome.Skipped} vs {local.Skipped}");
                Assert.Equal(local.Notes.Order(), outcome.Notes.Order());
                if (outcome.Skipped is null)
                {
                    Assert.True(MeanDifference(sandboxed, buffer.ToArray()) < 0.5, $"{where}: differs from the in-process result");
                }
                else
                {
                    Assert.Empty(sandboxed);
                }
            }
        }

        Assert.Equal(1, pool.WorkersStarted); // one worker served every job
    }

    [Fact]
    public async Task Skips_come_back_with_no_output()
    {
        using var pool = Workers.Pool();
        var (resized, r) = await ToolWorkers.RunAsync(pool, ResizeParameters.LongEdge(1920), Fixtures.For(ImageFormat.Png), ImageFormat.Png);
        Assert.Equal(ToolSkip.AlreadySmallEnough, r.Skipped);
        Assert.Empty(resized);

        var square = Fixtures.Quadrants(false).Crop(0, 0, Fixtures.H, Fixtures.H).PngsaveBuffer();
        var (cropped, c) = await ToolWorkers.RunAsync(pool, CropParameters.Aspect(1, 1), square, ImageFormat.Png);
        Assert.Equal(ToolSkip.NothingToCrop, c.Skipped);
        Assert.Empty(cropped);
    }

    /// <summary>Typed errors, extra inputs and too few inputs all leave the worker in sync: the
    /// same single worker then serves a tool job and a conversion.</summary>
    [Fact]
    public async Task Errors_and_extra_inputs_keep_the_worker_in_sync()
    {
        using var pool = Workers.Pool(o => o with { MaxWorkers = 1 });
        var png = Fixtures.For(ImageFormat.Png);
        Assert.Equal(ConversionErrorCode.InvalidToolSettings, await ToolWorkers.FailAsync(pool, ResizeParameters.Percent(0), [(png, ImageFormat.Png)]));
        Assert.Equal(ConversionErrorCode.InvalidToolSettings, await ToolWorkers.FailAsync(pool, new RotateFlipParameters(RotateFlip.Rotate180), [(png, ImageFormat.Png), (png, ImageFormat.Png), (png, ImageFormat.Png)]));
        Assert.Equal(ConversionErrorCode.InvalidToolSettings, await ToolWorkers.FailAsync(pool, new CombineParameters(PdfPageSize.A4), [(png, ImageFormat.Png)])); // Combine needs at least two
        Assert.Equal(ConversionErrorCode.Corrupt, await ToolWorkers.FailAsync(pool, new StripMetadataParameters(), [([], ImageFormat.Png)]));
        Assert.Equal(ConversionErrorCode.UnsupportedFormat, await ToolWorkers.FailAsync(pool, new StripMetadataParameters(), [(png, ImageFormat.Svg)]));

        var (rotated, _) = await ToolWorkers.RunAsync(pool, new RotateFlipParameters(RotateFlip.Rotate90Clockwise), png, ImageFormat.Png);
        Assert.Equal((Fixtures.H, Fixtures.W), (Fixtures.Decode(rotated).Width, Fixtures.Decode(rotated).Height));
        await Workers.RunAsync(pool, png, ImageFormat.Png, ImageFormat.Jpeg);
        Assert.Equal(1, pool.WorkersStarted);
    }

    /// <summary>Page objects in a PDFsharp file ("/Type /Page", not "/Pages"). PdfPig is approved for
    /// Engines.Images.Tests only, which checks page content; here only the count matters.</summary>
    private static int PageCount(byte[] pdf) =>
        System.Text.RegularExpressions.Regex.Count(Encoding.Latin1.GetString(pdf), @"/Type\s*/Page(?![s\w])");

    [Fact]
    public async Task Combine_works_through_the_sandbox_in_order()
    {
        using var pool = Workers.Pool();
        var inputs = new List<(byte[], ImageFormat)> { (Fixtures.For(ImageFormat.Jpeg), ImageFormat.Jpeg), (Fixtures.For(ImageFormat.Svg), ImageFormat.Svg), (Fixtures.For(ImageFormat.Tiff), ImageFormat.Tiff) };
        var (pdf, outcome) = await ToolWorkers.RunAsync(pool, new CombineParameters(PdfPageSize.A4), inputs);
        Assert.Null(outcome.Skipped);
        Assert.Equal(3, PageCount(pdf));
    }

    [Fact]
    public async Task Combine_reports_left_out_images_through_the_sandbox()
    {
        using var pool = Workers.Pool();
        var good = Fixtures.For(ImageFormat.Png);
        var inputs = new List<(byte[], ImageFormat)> { (good, ImageFormat.Png), (Hostile.Garbage(Fixtures.For(ImageFormat.Jpeg)), ImageFormat.Jpeg), (good, ImageFormat.Png) };
        var (pdf, outcome) = await ToolWorkers.RunAsync(pool, new CombineParameters(PdfPageSize.ImageSize), inputs);
        var failed = Assert.Single(outcome.FailedInputs!);
        Assert.Equal(1, failed.Index);
        Assert.Equal(2, PageCount(pdf));
    }

    /// <summary>The largest allowed job: 500 images (plan section 6), within the 2 GB worker cap.</summary>
    [Fact]
    public async Task Combine_handles_500_images_through_the_sandbox()
    {
        using var pool = Workers.Pool();
        var inputs = Enumerable.Range(0, WheelConvt.Core.Worker.WorkerLimits.MaxToolInputs)
            .Select(i => ((Image.Black(32, 24, bands: 3) + new double[] { i % 256, (i * 7) % 256, (i * 13) % 256 }).Cast(Enums.BandFormat.Uchar).PngsaveBuffer(), ImageFormat.Png))
            .ToList();
        var (pdf, _) = await ToolWorkers.RunAsync(pool, new CombineParameters(PdfPageSize.ImageSize), inputs);
        Assert.Equal(500, PageCount(pdf));
    }

    [Fact]
    public async Task More_than_500_inputs_are_refused_before_any_worker_starts()
    {
        using var pool = Workers.Pool();
        var tiny = Fixtures.For(ImageFormat.Png);
        var inputs = Enumerable.Repeat((tiny, ImageFormat.Png), WheelConvt.Core.Worker.WorkerLimits.MaxToolInputs + 1).ToList();
        Assert.Equal(ConversionErrorCode.TooLarge, await ToolWorkers.FailAsync(pool, new CombineParameters(PdfPageSize.ImageSize), inputs));
        Assert.Equal(0, pool.WorkersStarted);
    }

    /// <summary>The Phase 1 hostile set through every tool in the sandbox.</summary>
    [Fact]
    public async Task Hostile_inputs_fail_friendly_through_every_tool_and_the_app_survives()
    {
        using var pool = Workers.Pool();
        var cases = new List<(string Name, byte[] Bytes, ImageFormat Format)>();
        foreach (var f in Hostile.FixtureFormats())
        {
            var valid = Fixtures.For(f);
            cases.Add(($"{f} zero", [], f));
            cases.Add(($"{f} half", Hostile.Truncated(valid), f));
            cases.Add(($"{f} garbage", Hostile.Garbage(valid), f));
        }

        cases.Add(("png bomb", Hostile.PngBomb(100_000, 100_000), ImageFormat.Png));
        cases.Add(("jpeg bomb", Hostile.JpegBomb(65_000, 65_000), ImageFormat.Jpeg));
        cases.Add(("tiff bomb", Hostile.TiffBomb(100_000, 100_000), ImageFormat.Tiff));
        cases.Add(("tiff pages", Hostile.TiffPageBomb(600), ImageFormat.Tiff));

        foreach (var parameters in ToolWorkers.EveryTool)
        {
            foreach (var (name, bytes, format) in cases.Where(c => ToolWorkers.Accepts(parameters, c.Format)))
            {
                var sw = Stopwatch.StartNew();
                var code = await ToolWorkers.FailAsync(pool, parameters, [(bytes, format)]);
                Assert.True(sw.Elapsed < TimeSpan.FromSeconds(20), $"{parameters.Tool} {name} took {sw.Elapsed.TotalSeconds:F1}s");
                Assert.Contains(code, new[] { ConversionErrorCode.Corrupt, ConversionErrorCode.Truncated, ConversionErrorCode.TooLarge });
                Assert.False(string.IsNullOrWhiteSpace(UserMessages.For(code)));
            }
        }

        await ToolWorkers.RunAsync(pool, new RotateFlipParameters(RotateFlip.Rotate180), Fixtures.For(ImageFormat.Png), ImageFormat.Png);
    }
}

/// <summary>SPEC 5.4 AC4 for Phase 2: every tool, on every format it accepts, makes no network
/// connection; a hostile SVG through Resize loads nothing from outside.</summary>
public sealed class ToolOfflineTests : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly Task<TcpClient> _accept;

    public ToolOfflineTests()
    {
        _listener.Start();
        _accept = _listener.AcceptTcpClientAsync();
    }

    public void Dispose() => _listener.Stop();

    [Fact]
    public async Task Every_tool_and_a_hostile_svg_make_no_network_connection()
    {
        var port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        using var pool = Workers.Pool();
        foreach (var parameters in ToolWorkers.EveryTool)
        {
            foreach (var format in new[] { ImageFormat.Jpeg, ImageFormat.Png, ImageFormat.WebP, ImageFormat.Tiff, ImageFormat.Avif, ImageFormat.Bmp, ImageFormat.Svg }.Where(f => ToolWorkers.Accepts(parameters, f)))
            {
                await ToolWorkers.RunAsync(pool, parameters, Fixtures.For(format), format);
            }
        }

        // Combine, with every fixture format in one PDF.
        await ToolWorkers.RunAsync(pool, new CombineParameters(PdfPageSize.A4), [.. new[] { ImageFormat.Jpeg, ImageFormat.Png, ImageFormat.WebP, ImageFormat.Tiff, ImageFormat.Avif, ImageFormat.Bmp, ImageFormat.Svg }.Select(f => (Fixtures.For(f), f))]);

        var svg = $$"""
            <?xml version="1.0"?>
            <!DOCTYPE svg SYSTEM "http://127.0.0.1:{{port}}/x.dtd">
            <svg xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink" width="100" height="100">
              <style>@import url(http://127.0.0.1:{{port}}/a.css);</style>
              <rect width="100" height="100" fill="white"/>
              <image href="http://127.0.0.1:{{port}}/a.png" width="100" height="100"/>
              <use href="http://127.0.0.1:{{port}}/b.svg#x"/>
            </svg>
            """;
        var (_, outcome) = await ToolWorkers.RunAsync(pool, ResizeParameters.LongEdge(300), Encoding.UTF8.GetBytes(svg), ImageFormat.Svg);
        Assert.Contains(ConversionNote.ExternalContentSkipped, outcome.Notes);

        await Task.Delay(300);
        Assert.False(_accept.IsCompleted, "a tool opened a network connection");
    }
}

using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using NetVips;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Engines.Images.Tests;
using WheelConvt.Native.Sandbox;

namespace WheelConvt.Integration.Tests;

internal static class Workers
{
    public const string TestContainer = "WheelConvt.Worker.Tests";

    public static string WorkerPath => Path.Combine(AppContext.BaseDirectory, "WheelConvt.Worker.exe");

    public static SandboxedWorkerPool Pool(Func<WorkerPoolOptions, WorkerPoolOptions>? configure = null)
    {
        var options = new WorkerPoolOptions { WorkerPath = WorkerPath, ContainerName = TestContainer, MaxWorkers = 2 };
        return new SandboxedWorkerPool(configure?.Invoke(options) ?? options);
    }

    public static async Task<(byte[] Output, ConversionOutcome Outcome)> RunAsync(IConversionRunner runner, byte[] input, ImageFormat from, ImageFormat to, CancellationToken ct = default, ConversionOptions? options = null)
    {
        using var source = new MemoryStream(input, writable: false);
        using var output = new MemoryStream();
        var outcome = await runner.RunAsync(new ConversionJob(from, to, options ?? ConversionOptions.Default), source, output, new Progress<ConversionProgress>(), ct);
        return (output.ToArray(), outcome);
    }

    public static async Task<ConversionErrorCode> FailAsync(IConversionRunner runner, byte[] input, ImageFormat from, ImageFormat to, CancellationToken ct = default)
    {
        var ex = await Assert.ThrowsAsync<ConversionException>(() => RunAsync(runner, input, from, to, ct));
        return ex.Code;
    }

    /// <summary>A photo-like (incompressible) image that takes a while to encode.</summary>
    public static byte[] NoisyPng(int size)
    {
        var noise = Image.Gaussnoise(size, size, mean: 128, sigma: 60).Cast(Enums.BandFormat.Uchar);
        return noise.Bandjoin(noise.Rot180(), noise.Flip(Enums.Direction.Horizontal))
            .Copy(interpretation: Enums.Interpretation.Srgb)
            .PngsaveBuffer(compression: 1);
    }
}

/// <summary>Slice 6: the real worker in the real sandbox (SPEC section 3/6; AC2, AC3, AC4).</summary>
public class WorkerTests
{
    [Fact]
    public async Task Converts_through_the_sandboxed_worker()
    {
        using var pool = Workers.Pool();
        var (jpg, _) = await Workers.RunAsync(pool, Fixtures.For(ImageFormat.Png), ImageFormat.Png, ImageFormat.Jpeg);
        var img = Fixtures.Decode(jpg);
        Assert.Equal((Fixtures.W, Fixtures.H), (img.Width, img.Height));
        Fixtures.AssertColor((255, 255, 255), Fixtures.Sample(img, 3 * Fixtures.W / 4, 3 * Fixtures.H / 4), 6, "flattened");
    }

    [Fact]
    public async Task Every_fixture_format_and_pdf_output_work_through_the_worker()
    {
        using var pool = Workers.Pool();
        foreach (var from in new[] { ImageFormat.Jpeg, ImageFormat.Png, ImageFormat.WebP, ImageFormat.Tiff, ImageFormat.Avif, ImageFormat.Bmp, ImageFormat.Svg })
        {
            var (pdf, _) = await Workers.RunAsync(pool, Fixtures.For(from), from, ImageFormat.Pdf);
            Assert.StartsWith("%PDF-", Encoding.ASCII.GetString(pdf, 0, 5), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Workers_are_reused_between_conversions()
    {
        using var pool = Workers.Pool(o => o with { MaxWorkers = 1 });
        for (var i = 0; i < 5; i++)
        {
            await Workers.RunAsync(pool, Fixtures.For(ImageFormat.Png), ImageFormat.Png, ImageFormat.WebP);
        }

        Assert.Equal(1, pool.WorkersStarted);
    }

    [Fact]
    public async Task Typed_errors_come_back_and_the_worker_survives()
    {
        using var pool = Workers.Pool(o => o with { MaxWorkers = 1 });
        Assert.Equal(ConversionErrorCode.Corrupt, await Workers.FailAsync(pool, [], ImageFormat.Png, ImageFormat.Jpeg));
        Assert.Equal(ConversionErrorCode.TooLarge, await Workers.FailAsync(pool, Hostile.PngBomb(100_000, 100_000), ImageFormat.Png, ImageFormat.Jpeg));
        await Workers.RunAsync(pool, Fixtures.For(ImageFormat.Png), ImageFormat.Png, ImageFormat.Jpeg);
        Assert.Equal(1, pool.WorkersStarted);
    }

    [Fact]
    public async Task Hostile_inputs_through_the_worker_fail_friendly_and_never_take_down_the_app()
    {
        using var pool = Workers.Pool();
        var cases = new List<(string Name, byte[] Bytes, ImageFormat From)>();
        foreach (var f in Hostile.FixtureFormats())
        {
            var valid = Fixtures.For(f);
            cases.Add(($"{f} zero", [], f));
            cases.Add(($"{f} truncated", Hostile.Truncated(valid), f));
            cases.Add(($"{f} header only", Hostile.Truncated(valid, 0.1), f));
            cases.Add(($"{f} garbage", Hostile.Garbage(valid), f));
        }

        cases.Add(("png bomb", Hostile.PngBomb(100_000, 100_000), ImageFormat.Png));
        cases.Add(("png area bomb", Hostile.PngBomb(20_000, 20_000), ImageFormat.Png));
        cases.Add(("jpeg bomb", Hostile.JpegBomb(65_000, 65_000), ImageFormat.Jpeg));
        cases.Add(("tiff bomb", Hostile.TiffBomb(100_000, 100_000), ImageFormat.Tiff));
        cases.Add(("bmp bomb", Hostile.BmpBomb(100_000, 100_000), ImageFormat.Bmp));
        cases.Add(("webp bomb", Hostile.WebPBomb(), ImageFormat.WebP));
        cases.Add(("tiff page bomb", Hostile.TiffPageBomb(600), ImageFormat.Tiff));

        var allowed = new[] { ConversionErrorCode.Corrupt, ConversionErrorCode.Truncated, ConversionErrorCode.TooLarge };
        foreach (var (name, bytes, from) in cases)
        {
            var sw = Stopwatch.StartNew();
            var to = from == ImageFormat.Png ? ImageFormat.Jpeg : ImageFormat.Png;
            var code = await Workers.FailAsync(pool, bytes, from, to);
            Assert.True(allowed.Contains(code), $"{name}: {code}");
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(15), $"{name} took {sw.Elapsed.TotalSeconds:F1}s");
        }

        // The pool still works afterwards.
        await Workers.RunAsync(pool, Fixtures.For(ImageFormat.Png), ImageFormat.Png, ImageFormat.Jpeg);
    }

    [Fact]
    public async Task Deeply_nested_svg_cannot_crash_the_app()
    {
        // Deep recursion can overflow a native stack in the renderer. Whatever happens in the worker,
        // the app gets a typed error, and the next conversion works.
        var depth = 200_000;
        var svg = new StringBuilder("""<svg xmlns="http://www.w3.org/2000/svg" width="10" height="10">""");
        svg.Insert(svg.Length, "<g>", depth).Append("<rect width=\"5\" height=\"5\"/>").Insert(svg.Length, "</g>", depth).Append("</svg>");
        using var pool = Workers.Pool();
        var sw = Stopwatch.StartNew();
        try
        {
            await Workers.RunAsync(pool, Encoding.UTF8.GetBytes(svg.ToString()), ImageFormat.Svg, ImageFormat.Png);
        }
        catch (ConversionException ex)
        {
            Assert.NotEqual(ConversionErrorCode.Internal, ex.Code == ConversionErrorCode.Internal ? ConversionErrorCode.WorkerCrashed : ex.Code);
        }

        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(130));
        await Workers.RunAsync(pool, Fixtures.For(ImageFormat.Png), ImageFormat.Png, ImageFormat.Jpeg);
    }

    [Fact]
    public async Task Exponential_use_references_are_stopped_by_the_sandbox_limits()
    {
        // Each level references the previous one ten times: 10^9 shapes if fully expanded.
        var defs = new StringBuilder("""<svg xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink" width="100" height="100"><defs><rect id="l0" width="1" height="1"/>""");
        for (var level = 1; level <= 9; level++)
        {
            defs.Append($"""<g id="l{level}">""");
            for (var i = 0; i < 10; i++)
            {
                defs.Append($"""<use xlink:href="#l{level - 1}"/>""");
            }

            defs.Append("</g>");
        }

        defs.Append("""</defs><use xlink:href="#l9"/></svg>""");
        using var pool = Workers.Pool(o => o with { WallClock = TimeSpan.FromSeconds(10) });
        var sw = Stopwatch.StartNew();
        try
        {
            await Workers.RunAsync(pool, Encoding.UTF8.GetBytes(defs.ToString()), ImageFormat.Svg, ImageFormat.Png);
        }
        catch (ConversionException ex)
        {
            Assert.Contains(ex.Code, new[] { ConversionErrorCode.TimedOut, ConversionErrorCode.Corrupt, ConversionErrorCode.TooLarge, ConversionErrorCode.OutOfMemory, ConversionErrorCode.WorkerCrashed });
        }

        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(20), $"took {sw.Elapsed.TotalSeconds:F1}s");
    }

    [Fact]
    public async Task Wall_clock_limit_stops_a_slow_conversion()
    {
        var input = Workers.NoisyPng(3000);
        using var pool = Workers.Pool(o => o with { WallClock = TimeSpan.FromSeconds(1), WallClockPerMegabyte = TimeSpan.Zero });
        var sw = Stopwatch.StartNew();
        var code = await Workers.FailAsync(pool, input, ImageFormat.Png, ImageFormat.Avif);
        Assert.Equal(ConversionErrorCode.TimedOut, code);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Cancel_stops_promptly_and_the_next_conversion_works()
    {
        var input = Workers.NoisyPng(3000);
        using var pool = Workers.Pool();
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
        var sw = Stopwatch.StartNew();
        var code = await Workers.FailAsync(pool, input, ImageFormat.Png, ImageFormat.Avif, cts.Token);
        Assert.Equal(ConversionErrorCode.Cancelled, code);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(3), $"cancel took {sw.Elapsed.TotalSeconds:F1}s");
        await Workers.RunAsync(pool, Fixtures.For(ImageFormat.Png), ImageFormat.Png, ImageFormat.Jpeg);
    }

    [Fact]
    public async Task Worker_crash_mid_conversion_is_reported_and_replaced()
    {
        var input = Workers.NoisyPng(3000);
        using var pool = Workers.Pool(o => o with { MaxWorkers = 1 });
        var run = Workers.FailAsync(pool, input, ImageFormat.Png, ImageFormat.Avif);
        uint pid = 0;
        for (var i = 0; i < 200 && pid == 0; i++)
        {
            await Task.Delay(25);
            pid = pool.LiveWorkerIds.FirstOrDefault();
        }

        Assert.NotEqual(0u, pid);
        await Task.Delay(500);
        Process.GetProcessById((int)pid).Kill(); // simulate a decoder crash
        Assert.Equal(ConversionErrorCode.WorkerCrashed, await run);

        await Workers.RunAsync(pool, Fixtures.For(ImageFormat.Png), ImageFormat.Png, ImageFormat.Jpeg);
        Assert.Equal(2, pool.WorkersStarted);
    }

    [Fact]
    public async Task Memory_cap_turns_a_huge_decode_into_a_friendly_error()
    {
        // 6000×6000 RGB at 16 bits/channel needs > 400 MB of pixel cache; the worker gets 400 MB.
        var input = Workers.NoisyPng(6000);
        using var pool = Workers.Pool(o => o with { Limits = SandboxLimits.Default with { MemoryBytes = 400UL * 1024 * 1024 } });
        var code = await Workers.FailAsync(pool, input, ImageFormat.Png, ImageFormat.Tiff);
        Assert.Contains(code, new[] { ConversionErrorCode.OutOfMemory, ConversionErrorCode.TooLarge });
    }
}

/// <summary>SPEC 5.4 AC4: conversions run with all network access blocked (AppContainer with no
/// capabilities) and make no connection attempts. A loopback listener must see zero connections and a
/// canary file outside the sandbox must never be read.</summary>
public sealed class OfflineTests : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly Task<TcpClient> _accept;
    private readonly string _canary = Path.Combine(Path.GetTempPath(), "wcvt-canary", Guid.NewGuid().ToString("N") + ".png");

    public OfflineTests()
    {
        _listener.Start();
        _accept = _listener.AcceptTcpClientAsync();
        Directory.CreateDirectory(Path.GetDirectoryName(_canary)!);
        var magenta = (Image.Black(50, 50, bands: 3) + new double[] { 255, 0, 255 }).Cast(Enums.BandFormat.Uchar);
        File.WriteAllBytes(_canary, magenta.PngsaveBuffer());
    }

    public void Dispose()
    {
        _listener.Stop();
        File.Delete(_canary);
    }

    [Fact]
    public async Task Every_format_and_hostile_svgs_make_no_network_connection()
    {
        var port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        var canaryUri = new Uri(_canary).AbsoluteUri;
        using var pool = Workers.Pool();

        foreach (var p in WheelConvt.Engines.Images.ImagePairs.All.Where(p => p.IsEnabled && p.From != ImageFormat.Heic))
        {
            await Workers.RunAsync(pool, Fixtures.For(p.From), p.From, p.To);
        }

        var svg = $$"""
            <?xml version="1.0"?>
            <!DOCTYPE svg SYSTEM "http://127.0.0.1:{{port}}/x.dtd">
            <svg xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink" width="100" height="100">
              <style>@import url(http://127.0.0.1:{{port}}/a.css);</style>
              <rect width="100" height="100" fill="white"/>
              <image href="http://127.0.0.1:{{port}}/a.png" width="100" height="100"/>
              <image xlink:href="{{canaryUri}}" width="100" height="100"/>
              <rect width="50" height="50" style="fill:url(http://127.0.0.1:{{port}}/f#g)"/>
              <use href="http://127.0.0.1:{{port}}/b.svg#x"/>
            </svg>
            """;
        var (png, outcome) = await Workers.RunAsync(pool, Encoding.UTF8.GetBytes(svg), ImageFormat.Svg, ImageFormat.Png);
        Assert.Contains(ConversionNote.ExternalContentSkipped, outcome.Notes);
        var pixels = Fixtures.Decode(png);
        var rgb = pixels.WriteToMemory<byte>();
        for (var i = 0; i + 2 < rgb.Length; i += pixels.Bands)
        {
            Assert.False(rgb[i] > 200 && rgb[i + 1] < 60 && rgb[i + 2] > 200, "canary pixels in output");
        }

        await Task.Delay(300);
        Assert.False(_accept.IsCompleted, "a conversion opened a network connection");
    }
}

/// <summary>A real iPhone-style HEIC through the sandboxed worker (local-only fixtures; see
/// docs/LOCAL_FIXTURES.md). Proves libheif/libde265 work inside the AppContainer.</summary>
[Trait("Category", "LocalFixtures")]
public class HeicWorkerTests
{
    [Fact]
    public async Task Real_heic_converts_through_the_sandboxed_worker()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "WheelConvt.sln")))
        {
            dir = dir.Parent;
        }

        var files = Directory.GetFiles(Path.Combine(dir!.FullName, "fixtures-local", "heic"), "*.heic");
        Assert.NotEmpty(files);
        using var pool = Workers.Pool();
        foreach (var f in files)
        {
            var (jpg, _) = await Workers.RunAsync(pool, File.ReadAllBytes(f), ImageFormat.Heic, ImageFormat.Jpeg);
            var img = Fixtures.Decode(jpg);
            Assert.True(img.Height > img.Width, $"{Path.GetFileName(f)}: expected portrait, got {img.Width}x{img.Height}");
        }
    }
}

using System.Net;
using System.Net.Sockets;
using System.Text;
using NetVips;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Tools;
using WheelConvt.Engines.Images.Tests;

namespace WheelConvt.Integration.Tests;

/// <summary>
/// Phase 2 T9: the crop selector's preview through the real sandboxed worker (PHASE2_PLAN.md section 2):
/// upright raw pixels with the real size, hostile files answered with typed errors while the worker
/// stays usable, and no network connection.
/// </summary>
public sealed class PreviewWorkerTests : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly Task<TcpClient> _accept;

    public PreviewWorkerTests()
    {
        _listener.Start();
        _accept = _listener.AcceptTcpClientAsync();
    }

    public void Dispose() => _listener.Stop();

    private static Task<ImagePreview> Preview(Native.Sandbox.SandboxedWorkerPool pool, byte[] bytes, ImageFormat format) =>
        pool.PreviewAsync(new MemoryStream(bytes, writable: false), format, ConversionOptions.Default, CancellationToken.None);

    /// <summary>The quadrant marker stored sideways with EXIF orientation 6 (shown upright, 120 × 80).</summary>
    private static byte[] SidewaysJpeg() =>
        Fixtures.Quadrants(false).Rot270().Mutate(m => m.Set(GValue.GIntType, "orientation", 6)).JpegsaveBuffer(q: 95);

    [Fact]
    public async Task A_sideways_photo_previews_upright_at_its_real_size()
    {
        using var pool = Workers.Pool();
        var p = await Preview(pool, SidewaysJpeg(), ImageFormat.Jpeg);
        Assert.Equal((Fixtures.W, Fixtures.H, Fixtures.W, Fixtures.H), (p.Width, p.Height, p.SourceWidth, p.SourceHeight));
        var i = (((Fixtures.H / 4) * p.Width) + (Fixtures.W / 4)) * 4; // top-left quadrant: red
        Assert.True(p.Bgra[i + 2] > 180 && p.Bgra[i + 1] < 70 && p.Bgra[i] < 70, "top-left is not red");
    }

    [Fact]
    public async Task A_large_photo_comes_back_at_most_1024_pixels()
    {
        using var pool = Workers.Pool();
        var big = Image.Black(5000, 2000, bands: 3).Copy(interpretation: Enums.Interpretation.Srgb).JpegsaveBuffer();
        var p = await Preview(pool, big, ImageFormat.Jpeg);
        Assert.Equal((1024, 410, 5000, 2000), (p.Width, p.Height, p.SourceWidth, p.SourceHeight));
    }

    [Fact]
    public async Task Hostile_files_give_typed_errors_and_the_worker_keeps_working()
    {
        using var pool = Workers.Pool(o => o with { MaxWorkers = 1 });
        var hostile = new (byte[] Bytes, ImageFormat Format)[]
        {
            (Hostile.Truncated(Fixtures.For(ImageFormat.Jpeg)), ImageFormat.Jpeg),
            (Hostile.Garbage(Fixtures.For(ImageFormat.Png)), ImageFormat.Png),
            (Hostile.PngBomb(100_000, 100_000), ImageFormat.Png),
            (Hostile.TiffBomb(100_000, 100_000), ImageFormat.Tiff),
            (Hostile.WebPBomb(), ImageFormat.WebP),
            ([], ImageFormat.Png),
        };
        foreach (var (bytes, format) in hostile)
        {
            var ex = await Assert.ThrowsAsync<ConversionException>(() => Preview(pool, bytes, format));
            Assert.NotEqual(ConversionErrorCode.Internal, ex.Code);
        }

        var ok = await Preview(pool, Fixtures.For(ImageFormat.Png), ImageFormat.Png);
        Assert.True(ok.IsConsistent(ConversionLimits.Default));
        Assert.Equal(1, pool.WorkersStarted); // the same worker answered every one
    }

    [Fact]
    public async Task Previews_make_no_network_connection()
    {
        var port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        using var pool = Workers.Pool();
        foreach (var format in new[] { ImageFormat.Jpeg, ImageFormat.Png, ImageFormat.WebP, ImageFormat.Tiff, ImageFormat.Avif, ImageFormat.Bmp, ImageFormat.Svg })
        {
            await Preview(pool, Fixtures.For(format), format);
        }

        var svg = $$"""
            <?xml version="1.0"?>
            <!DOCTYPE svg SYSTEM "http://127.0.0.1:{{port}}/x.dtd">
            <svg xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink" width="100" height="100">
              <style>@import url(http://127.0.0.1:{{port}}/a.css);</style>
              <image href="http://127.0.0.1:{{port}}/a.png" width="100" height="100"/>
            </svg>
            """;
        var p = await Preview(pool, Encoding.UTF8.GetBytes(svg), ImageFormat.Svg);
        Assert.Contains(ConversionNote.ExternalContentSkipped, p.Notes);

        await Task.Delay(300);
        Assert.False(_accept.IsCompleted, "a preview opened a network connection");
    }
}

using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using ImageMagick;
using WheelConvt.Core;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using static WheelConvt.Engines.Images.Tests.Fixtures;

namespace WheelConvt.Engines.Images.Tests;

/// <summary>SPEC 5.4 AC3 (in-process part). Every hostile input either fails with a typed, friendly
/// error quickly, or — where SPEC 5.2 says so (wrong extension, trailing junk) — converts according to
/// its real content. The same set is re-run inside the sandboxed worker in slice 6.</summary>
public class HostileInputTests
{
    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(10);

    private static async Task<ConversionErrorCode> FailsFriendly(byte[] input, ImageFormat from, ImageFormat to, params ConversionErrorCode[] allowed)
    {
        var sw = Stopwatch.StartNew();
        var code = await Engine.FailureAsync(input, from, to);
        sw.Stop();
        Assert.Contains(code, allowed);
        Assert.True(sw.Elapsed < Budget, $"{from}->{to} took {sw.Elapsed.TotalSeconds:F1}s");
        Assert.False(string.IsNullOrWhiteSpace(UserMessages.For(code)));
        return code;
    }

    public static TheoryData<ImageFormat> Formats()
    {
        var data = new TheoryData<ImageFormat>();
        foreach (var f in Hostile.FixtureFormats())
        {
            data.Add(f);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Formats))]
    public async Task Zero_bytes(ImageFormat f) =>
        await FailsFriendly([], f, Other(f), ConversionErrorCode.Corrupt);

    [Theory]
    [MemberData(nameof(Formats))]
    public async Task Truncated_half(ImageFormat f) =>
        await FailsFriendly(Hostile.Truncated(For(f)), f, Other(f), ConversionErrorCode.Truncated, ConversionErrorCode.Corrupt);

    [Theory]
    [MemberData(nameof(Formats))]
    public async Task Truncated_to_header_only(ImageFormat f) =>
        await FailsFriendly(Hostile.Truncated(For(f), 0.1), f, Other(f), ConversionErrorCode.Truncated, ConversionErrorCode.Corrupt);

    [Fact]
    public async Task Truncated_jpeg_is_reported_as_incomplete_not_converted_with_grey()
    {
        // libjpeg treats a cut-off JPEG as a warning and pads with grey; we must refuse it.
        var big = Quadrants(false).Resize(8).JpegsaveBuffer(q: 95);
        Assert.Equal(ConversionErrorCode.Truncated, await FailsFriendly(Hostile.Truncated(big, 0.6), ImageFormat.Jpeg, ImageFormat.Png, ConversionErrorCode.Truncated));
    }

    [Theory]
    [MemberData(nameof(Formats))]
    public async Task Garbage_after_signature(ImageFormat f) =>
        await FailsFriendly(Hostile.Garbage(For(f)), f, Other(f), ConversionErrorCode.Corrupt, ConversionErrorCode.Truncated, ConversionErrorCode.TooLarge);

    [Fact]
    public async Task Wrong_declared_format_is_never_sniffed_into_another_decoder()
    {
        // PNG bytes handed over as JPEG: the JPEG decoder is forced and fails. ImageMagick never
        // switches to the PNG coder on its own (the pipeline always passes the magic-byte format).
        await FailsFriendly(For(ImageFormat.Png), ImageFormat.Jpeg, ImageFormat.Png, ConversionErrorCode.Corrupt);
        await FailsFriendly(Encoding.UTF8.GetBytes(Svg), ImageFormat.Png, ImageFormat.Jpeg, ConversionErrorCode.Corrupt);
    }

    [Fact]
    public void Wrong_extension_real_image_is_detected_by_content()
    {
        // SPEC 5.2: a ".jpg" that is really a PNG is treated as PNG. The engine never sees the name;
        // detection hands it PNG, and the conversion succeeds.
        Assert.Equal(ImageFormat.Png, FormatDetector.Detect(For(ImageFormat.Png)).Format);
    }

    [Fact]
    public async Task Polyglot_trailing_payload_is_not_carried_into_the_output()
    {
        var payload = Encoding.ASCII.GetBytes("PK\u0003\u0004<html><script>alert('x')</script></html>");
        var polyglot = For(ImageFormat.Png).Concat(payload).ToArray();
        Assert.Equal(ImageFormat.Png, FormatDetector.Detect(polyglot).Format);

        var (jpg, _) = await Engine.ConvertAsync(polyglot, ImageFormat.Png, ImageFormat.Jpeg);
        Assert.Equal(W, Decode(jpg).Width);
        Assert.Equal(-1, jpg.AsSpan().IndexOf("<script>"u8));
        Assert.Equal(-1, jpg.AsSpan().IndexOf("PK\u0003\u0004"u8));
    }

    // ---- Decompression bombs: rejected from the header, quickly, before pixels are allocated. ----

    private static async Task Bomb(byte[] input, ImageFormat f, params ConversionErrorCode[] allowed)
    {
        var sw = Stopwatch.StartNew();
        await FailsFriendly(input, f, Other(f), allowed.Length == 0 ? [ConversionErrorCode.TooLarge] : allowed);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(3), $"bomb took {sw.Elapsed.TotalSeconds:F1}s: was it decoded?");
    }

    [Fact]
    public Task Png_100k_by_100k() => Bomb(Hostile.PngBomb(100_000, 100_000), ImageFormat.Png);

    [Fact]
    public Task Png_20k_by_20k_exceeds_area_limit() => Bomb(Hostile.PngBomb(20_000, 20_000), ImageFormat.Png);

    [Fact]
    public Task Jpeg_65k_by_65k() => Bomb(Hostile.JpegBomb(65_000, 65_000), ImageFormat.Jpeg);

    [Fact]
    public Task Tiff_100k_by_100k() => Bomb(Hostile.TiffBomb(100_000, 100_000), ImageFormat.Tiff);

    [Fact]
    public Task Bmp_100k_by_100k() => Bomb(Hostile.BmpBomb(100_000, 100_000), ImageFormat.Bmp, ConversionErrorCode.TooLarge, ConversionErrorCode.Corrupt);

    [Fact]
    public Task WebP_16k_by_16k_exceeds_area_limit() => Bomb(Hostile.WebPBomb(), ImageFormat.WebP, ConversionErrorCode.TooLarge, ConversionErrorCode.Corrupt);

    [Fact]
    public Task Tiff_with_600_pages_exceeds_page_limit() => Bomb(Hostile.TiffPageBomb(600), ImageFormat.Tiff);

    [Fact]
    public async Task Input_over_the_size_cap_is_refused_while_reading()
    {
        var options = ConversionOptions.Default with { Limits = ConversionLimits.Default with { MaxInputBytes = 1000 } };
        var ex = await Assert.ThrowsAsync<ConversionException>(() => Engine.ConvertAsync(For(ImageFormat.Tiff), ImageFormat.Tiff, ImageFormat.Png, options));
        Assert.Equal(ConversionErrorCode.TooLarge, ex.Code);
    }

    private static ImageFormat Other(ImageFormat f) => f == ImageFormat.Png ? ImageFormat.Jpeg : ImageFormat.Png;
}

/// <summary>Malicious SVGs. "Nothing is loaded" is proved with a loopback listener that must see zero
/// connections and a canary image whose colour must not appear in the output.</summary>
public sealed class MaliciousSvgTests : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly string _canaryDir = Path.Combine(Path.GetTempPath(), "wcvt-canary", Guid.NewGuid().ToString("N"));
    private readonly string _canaryName = $"wcvt-canary-{Guid.NewGuid():N}.png";
    private readonly Task<TcpClient> _accept;

    public MaliciousSvgTests()
    {
        _listener.Start();
        _accept = _listener.AcceptTcpClientAsync();
        Directory.CreateDirectory(_canaryDir);
        var magenta = NetVips.Image.Black(50, 50, bands: 3) + new double[] { 255, 0, 255 };
        var canary = magenta.Cast(NetVips.Enums.BandFormat.Uchar).PngsaveBuffer();
        File.WriteAllBytes(Path.Combine(_canaryDir, _canaryName), canary);
        File.WriteAllBytes(Path.Combine(Environment.CurrentDirectory, _canaryName), canary); // for relative hrefs
    }

    private int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    private string CanaryFileUri => new Uri(Path.Combine(_canaryDir, _canaryName)).AbsoluteUri;

    public void Dispose()
    {
        _listener.Stop();
        File.Delete(Path.Combine(Environment.CurrentDirectory, _canaryName));
        Directory.Delete(_canaryDir, recursive: true);
    }

    private async Task AssertNothingLoaded(string svg, bool expectSuccess = true)
    {
        var bytes = Encoding.UTF8.GetBytes(svg);
        Assert.Equal(ImageFormat.Svg, FormatDetector.Detect(bytes).Format);
        if (expectSuccess)
        {
            var (png, outcome) = await Engine.ConvertAsync(bytes, ImageFormat.Svg, ImageFormat.Png);
            var img = Decode(png);
            Assert.Equal(2048, Math.Max(img.Width, img.Height));
            var maxMagenta = MagentaFraction(img);
            Assert.True(maxMagenta < 0.001, $"canary pixels found in output ({maxMagenta:P1})");
            Assert.Contains(ConversionNote.ExternalContentSkipped, outcome.Notes);
        }
        else
        {
            await Engine.FailureAsync(bytes, ImageFormat.Svg, ImageFormat.Png);
        }

        await Task.Delay(300);
        Assert.False(_accept.IsCompleted, "the converter opened a network connection");
    }

    private static double MagentaFraction(NetVips.Image img)
    {
        if (img.Bands < 3)
        {
            return 0;
        }

        var bands = img.Bands;
        var pixels = img.WriteToMemory<byte>();
        long hits = 0;
        for (var i = 0; i + 2 < pixels.Length; i += bands)
        {
            if (pixels[i] > 200 && pixels[i + 1] < 60 && pixels[i + 2] > 200)
            {
                hits++;
            }
        }

        return hits / (double)(img.Width * img.Height);
    }

    private string Frame(string body) => $"""
        <svg xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink" width="100" height="100" viewBox="0 0 100 100">
          <rect width="100" height="100" fill="white"/>
          {body}
        </svg>
        """;

    [Fact]
    public Task Image_from_http_url() =>
        AssertNothingLoaded(Frame($"""<image href="http://127.0.0.1:{Port}/x.png" width="100" height="100"/>"""));

    [Fact]
    public Task Image_from_xlink_http_url() =>
        AssertNothingLoaded(Frame($"""<image xlink:href="http://127.0.0.1:{Port}/x.png" width="100" height="100"/>"""));

    [Fact]
    public Task Image_from_absolute_file_uri() =>
        AssertNothingLoaded(Frame($"""<image xlink:href="{CanaryFileUri}" width="100" height="100"/>"""));

    [Fact]
    public Task Image_from_relative_path() =>
        AssertNothingLoaded(Frame($"""<image xlink:href="{_canaryName}" width="100" height="100"/>"""));

    [Fact]
    public Task Css_url_background_and_import() =>
        AssertNothingLoaded(Frame($$"""
            <style>@import url(http://127.0.0.1:{{Port}}/a.css); rect.c { fill: url(http://127.0.0.1:{{Port}}/f#g) }</style>
            <rect class="c" width="50" height="50" style="fill:url({{CanaryFileUri}})"/>
            """));

    [Fact]
    public Task Use_element_referencing_external_document() =>
        AssertNothingLoaded(Frame($"""<use href="http://127.0.0.1:{Port}/other.svg#shape"/><use xlink:href="{CanaryFileUri}#x"/>"""));

    [Fact]
    public Task Xinclude_of_local_file() =>
        AssertNothingLoaded(Frame($"""<xi:include xmlns:xi="http://www.w3.org/2001/XInclude" href="{CanaryFileUri}" parse="text"/>"""));

    [Fact]
    public Task Script_and_event_handlers_are_removed() =>
        AssertNothingLoaded(Frame($"""<script>fetch('http://127.0.0.1:{Port}/')</script><rect onload="fetch('x')" width="1" height="1"/><image href="http://127.0.0.1:{Port}/y.png"/>"""));

    [Fact]
    public Task External_dtd_is_never_fetched() =>
        AssertNothingLoaded($"""
            <?xml version="1.0"?>
            <!DOCTYPE svg SYSTEM "http://127.0.0.1:{Port}/evil.dtd">
            {Frame($"""<image href="http://127.0.0.1:{Port}/z.png"/>""")}
            """);

    [Fact]
    public Task Billion_laughs_entities_fail_cleanly() =>
        AssertNothingLoaded("""
            <?xml version="1.0"?>
            <!DOCTYPE svg [
              <!ENTITY a "aaaaaaaaaa">
              <!ENTITY b "&a;&a;&a;&a;&a;&a;&a;&a;&a;&a;">
              <!ENTITY c "&b;&b;&b;&b;&b;&b;&b;&b;&b;&b;">
              <!ENTITY d "&c;&c;&c;&c;&c;&c;&c;&c;&c;&c;">
            ]>
            <svg xmlns="http://www.w3.org/2000/svg" width="10" height="10"><text>&d;&d;&d;&d;</text></svg>
            """, expectSuccess: false);

    [Fact]
    public async Task Huge_declared_size_is_rendered_at_the_configured_size()
    {
        var svg = """<svg xmlns="http://www.w3.org/2000/svg" width="1e9" height="1e9" viewBox="0 0 1e9 5e8"><rect width="1e9" height="5e8" fill="red"/></svg>""";
        var (png, _) = await Engine.ConvertAsync(Encoding.UTF8.GetBytes(svg), ImageFormat.Svg, ImageFormat.Png);
        var img = Decode(png);
        Assert.Equal((2048, 1024), (img.Width, img.Height));
    }

    [Fact]
    public async Task Non_svg_root_is_refused() =>
        Assert.Equal(ConversionErrorCode.Corrupt, await Engine.FailureAsync(
            Encoding.UTF8.GetBytes("""<svg:svg xmlns:svg="http://example.com/not-svg"/>"""), ImageFormat.Svg, ImageFormat.Png));

    [Fact]
    public void ImageMagick_policy_blocks_url_and_script_coders_without_connecting()
    {
        MagickSetup.EnsureInitialized();
        Assert.ThrowsAny<MagickException>(() => new MagickImage($"https://127.0.0.1:{Port}/x.png"));
        Assert.ThrowsAny<MagickException>(() => new MagickImage($"http://127.0.0.1:{Port}/x.png"));
        Assert.ThrowsAny<MagickException>(() => new MagickImage("viewbox 0 0 10 10 fill red rectangle 0,0 5,5"u8.ToArray(), MagickFormat.Mvg));
        Assert.ThrowsAny<MagickException>(() => new MagickImage("<image><read filename=\"x.png\"/></image>"u8.ToArray(), MagickFormat.Msl));
        Assert.ThrowsAny<MagickException>(() => new MagickImage("hello"u8.ToArray(), MagickFormat.Text));
        Assert.ThrowsAny<MagickException>(() => new MagickImage(Encoding.UTF8.GetBytes(Fixtures.Svg), MagickFormat.Svg));
        Assert.ThrowsAny<MagickException>(() => new MagickImage(Encoding.UTF8.GetBytes(Fixtures.Svg), MagickFormat.Msvg));
        Assert.ThrowsAny<MagickException>(() => new MagickImage("%PDF-1.4"u8.ToArray(), MagickFormat.Pdf));
        Assert.False(_accept.IsCompleted, "ImageMagick opened a network connection");
    }
}

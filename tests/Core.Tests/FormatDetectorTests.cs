using System.Text;
using WheelConvt.Core.Formats;

namespace WheelConvt.Core.Tests;

public class FormatDetectorTests
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R'];
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0, 16, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0];

    private static byte[] Cat(params byte[][] parts) => parts.SelectMany(p => p).ToArray();

    private static byte[] Ascii(string s) => Encoding.ASCII.GetBytes(s);

    private static byte[] Ftyp(string major, params string[] compatible)
    {
        var size = 16 + (4 * compatible.Length);
        var b = new List<byte> { 0, 0, 0, (byte)size };
        b.AddRange(Ascii("ftyp"));
        b.AddRange(Ascii(major));
        b.AddRange(new byte[4]);
        foreach (var c in compatible)
        {
            b.AddRange(Ascii(c));
        }

        b.AddRange(new byte[16]); // following box
        return [.. b];
    }

    private static byte[] Bmp(int dibSize, uint pixelOffset)
    {
        var b = new byte[64];
        b[0] = (byte)'B';
        b[1] = (byte)'M';
        BitConverter.GetBytes(pixelOffset).CopyTo(b, 10);
        BitConverter.GetBytes(dibSize).CopyTo(b, 14);
        return b;
    }

    private static DetectionResult Detect(byte[] bytes) => FormatDetector.Detect(bytes);

    private static void AssertFormat(ImageFormat expected, byte[] bytes)
    {
        var r = Detect(bytes);
        Assert.Equal(DetectionOutcome.Recognized, r.Outcome);
        Assert.Equal(expected, r.Format);
    }

    [Fact]
    public void Png_signature() => AssertFormat(ImageFormat.Png, Png);

    [Fact]
    public void Jpeg_signature() => AssertFormat(ImageFormat.Jpeg, Jpeg);

    [Theory]
    [InlineData("VP8 ")]
    [InlineData("VP8L")]
    [InlineData("VP8X")]
    public void WebP_signature(string chunk) =>
        AssertFormat(ImageFormat.WebP, Cat(Ascii("RIFF"), [1, 2, 3, 4], Ascii("WEBP"), Ascii(chunk)));

    [Fact]
    public void Riff_that_is_not_webp_is_unrecognized() =>
        Assert.Equal(DetectionOutcome.Unrecognized, Detect(Cat(Ascii("RIFF"), [1, 2, 3, 4], Ascii("WAVEfmt "))).Outcome);

    [Theory]
    [InlineData(new byte[] { 0x49, 0x49, 0x2A, 0x00, 8, 0, 0, 0 })]
    [InlineData(new byte[] { 0x4D, 0x4D, 0x00, 0x2A, 0, 0, 0, 8 })]
    [InlineData(new byte[] { 0x49, 0x49, 0x2B, 0x00, 8, 0, 0, 0 })]
    [InlineData(new byte[] { 0x4D, 0x4D, 0x00, 0x2B, 0, 8, 0, 0 })]
    public void Tiff_and_bigtiff(byte[] header) => AssertFormat(ImageFormat.Tiff, header);

    [Theory]
    [InlineData(12)]
    [InlineData(40)]
    [InlineData(108)]
    [InlineData(124)]
    public void Bmp_with_known_dib_header(int dib) => AssertFormat(ImageFormat.Bmp, Bmp(dib, (uint)(14 + dib)));

    [Fact]
    public void Text_starting_with_BM_is_not_bmp() =>
        Assert.Equal(DetectionOutcome.Unrecognized, Detect(Ascii("BMW drivers manual, chapter one")).Outcome);

    [Fact]
    public void Bmp_with_pixel_offset_inside_headers_is_rejected() =>
        Assert.Equal(DetectionOutcome.Unrecognized, Detect(Bmp(40, 20)).Outcome);

    [Theory]
    [InlineData("heic", new[] { "mif1", "heic" })]
    [InlineData("heix", new string[0])]
    [InlineData("mif1", new[] { "heic" })]
    [InlineData("msf1", new[] { "hevc" })]
    public void Heic_brands(string major, string[] compat) => AssertFormat(ImageFormat.Heic, Ftyp(major, compat));

    [Theory]
    [InlineData("avif", new[] { "mif1", "miaf" })]
    [InlineData("avis", new string[0])]
    [InlineData("mif1", new[] { "avif", "miaf" })]
    public void Avif_brands(string major, string[] compat) => AssertFormat(ImageFormat.Avif, Ftyp(major, compat));

    [Fact]
    public void Major_brand_wins_over_compatible_brands() =>
        AssertFormat(ImageFormat.Heic, Ftyp("heic", "avif"));

    [Fact]
    public void Generic_mif1_without_codec_brand_is_unrecognized() =>
        Assert.Equal(DetectionOutcome.Unrecognized, Detect(Ftyp("mif1", "miaf")).Outcome);

    [Fact]
    public void Mp4_video_is_reported_as_unsupported()
    {
        var r = Detect(Ftyp("isom", "mp41"));
        Assert.Equal(DetectionOutcome.Unsupported, r.Outcome);
        Assert.Equal("video", r.UnsupportedName);
    }

    [Fact]
    public void Ftyp_with_bogus_box_size_is_unrecognized()
    {
        var bytes = Ftyp("heic");
        bytes[3] = 7;
        Assert.Equal(DetectionOutcome.Unrecognized, Detect(bytes).Outcome);
    }

    [Fact]
    public void Ftyp_box_size_larger_than_header_does_not_overrun()
    {
        var bytes = Ftyp("mif1", "heic");
        bytes[0] = 0x7F; // claims ~2 GB box
        AssertFormat(ImageFormat.Heic, bytes);
    }

    [Theory]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\"/>")]
    [InlineData("<?xml version=\"1.0\"?>\n<svg width=\"10\" height=\"10\">")]
    [InlineData("  \r\n<!-- made by hand -->\n<svg>")]
    [InlineData("<?xml version=\"1.0\"?><!DOCTYPE svg PUBLIC \"-//W3C//DTD SVG 1.1//EN\" \"http://www.w3.org/Graphics/SVG/1.1/DTD/svg11.dtd\"><svg/>")]
    [InlineData("<!DOCTYPE svg [ <!ENTITY a \"x\"> ]><svg>")]
    [InlineData("<?xml-stylesheet href=\"a.css\"?><svg\tviewBox=\"0 0 1 1\">")]
    public void Svg_text(string text) => AssertFormat(ImageFormat.Svg, Encoding.UTF8.GetBytes(text));

    [Fact]
    public void Svg_with_utf8_bom() => AssertFormat(ImageFormat.Svg, Cat([0xEF, 0xBB, 0xBF], Ascii("<svg/>")));

    [Fact]
    public void Svg_utf16_le_with_bom() => AssertFormat(ImageFormat.Svg, Cat([0xFF, 0xFE], Encoding.Unicode.GetBytes("<svg/>")));

    [Fact]
    public void Svg_utf16_be_with_bom() => AssertFormat(ImageFormat.Svg, Cat([0xFE, 0xFF], Encoding.BigEndianUnicode.GetBytes("<svg/>")));

    [Theory]
    [InlineData("<html><svg></svg></html>")]
    [InlineData("<svgx>")]
    [InlineData("hello <svg>")]
    [InlineData("<!-- never closed <svg>")]
    [InlineData("<?xml version=\"1.0\"?><root/>")]
    public void Not_svg(string text) =>
        Assert.Equal(DetectionOutcome.Unrecognized, Detect(Encoding.UTF8.GetBytes(text)).Outcome);

    [Fact]
    public void Svg_after_comments_longer_than_header_is_not_detected()
    {
        var text = "<!--" + new string('x', FormatDetector.HeaderLength) + "--><svg/>";
        Assert.Equal(DetectionOutcome.Unrecognized, Detect(Encoding.UTF8.GetBytes(text)).Outcome);
    }

    [Fact]
    public void Binary_with_nul_is_not_svg() =>
        Assert.Equal(DetectionOutcome.Unrecognized, Detect(Cat(Ascii("<svg"), [0], Ascii(">"))).Outcome);

    [Fact]
    public void Zero_bytes_is_empty() => Assert.Equal(DetectionOutcome.Empty, Detect([]).Outcome);

    [Theory]
    [InlineData(new byte[] { 0xFF })]
    [InlineData(new byte[] { 0xFF, 0xD8 })]
    [InlineData(new byte[] { 0x89, 0x50, 0x4E, 0x47 })]
    [InlineData(new byte[] { 0x52, 0x49, 0x46, 0x46, 0, 0, 0, 0, 0x57, 0x45 })]
    [InlineData(new byte[] { 0x49, 0x49, 0x2A })]
    public void Truncated_headers_are_unrecognized(byte[] header) =>
        Assert.Equal(DetectionOutcome.Unrecognized, Detect(header).Outcome);

    [Theory]
    [InlineData("GIF89a", "GIF")]
    [InlineData("GIF87a", "GIF")]
    [InlineData("%PDF-1.7", "PDF")]
    public void Known_unsupported_formats_are_named(string header, string name)
    {
        var r = Detect(Ascii(header + "......"));
        Assert.Equal(DetectionOutcome.Unsupported, r.Outcome);
        Assert.Equal(name, r.UnsupportedName);
    }

    [Fact]
    public void Gzip_is_unsupported_so_svgz_is_rejected() =>
        Assert.Equal(DetectionOutcome.Unsupported, Detect([0x1F, 0x8B, 0x08, 0, 0, 0]).Outcome);

    // Polyglots: the format is decided by the signature at offset 0 only. Trailing data
    // (ZIP, HTML, script) never changes the decision, and the decoder is later forced to it.
    [Fact]
    public void Png_with_appended_zip_is_png() => AssertFormat(ImageFormat.Png, Cat(Png, Ascii("PK\x03\x04 zip data")));

    [Fact]
    public void Jpeg_with_appended_html_is_jpeg() => AssertFormat(ImageFormat.Jpeg, Cat(Jpeg, Ascii("<html><script>alert(1)</script>")));

    [Fact]
    public void Gif_javascript_polyglot_is_unsupported_gif() =>
        Assert.Equal(DetectionOutcome.Unsupported, Detect(Ascii("GIF89a/*\x00\x00*/=alert(1);")).Outcome);

    [Fact]
    public void Svg_containing_embedded_png_bytes_later_is_svg() =>
        // Only the 8-byte signature (no NUL bytes): real SVG text never contains NUL.
        AssertFormat(ImageFormat.Svg, Cat(Ascii("<svg><!-- "), Png[..8], Ascii(" --></svg>")));

    [Fact]
    public void Only_first_4096_bytes_matter()
    {
        var bytes = new byte[10_000];
        Png.CopyTo(bytes, FormatDetector.HeaderLength + 10);
        Assert.Equal(DetectionOutcome.Unrecognized, Detect(bytes).Outcome);
    }

    [Fact]
    public async Task DetectAsync_reads_short_streams_and_never_throws_at_eof()
    {
        using var s = new MemoryStream(Jpeg);
        Assert.Equal(ImageFormat.Jpeg, (await FormatDetector.DetectAsync(s, CancellationToken.None)).Format);

        using var empty = new MemoryStream();
        Assert.Equal(DetectionOutcome.Empty, (await FormatDetector.DetectAsync(empty, CancellationToken.None)).Outcome);
    }

    [Fact]
    public async Task DetectAsync_reads_at_most_header_length()
    {
        using var s = new MemoryStream(new byte[100_000]);
        await FormatDetector.DetectAsync(s, CancellationToken.None);
        Assert.Equal(FormatDetector.HeaderLength, s.Position);
    }

    [Fact]
    public async Task DetectAsync_honours_cancellation()
    {
        using var s = new MemoryStream(Jpeg);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => FormatDetector.DetectAsync(s, cts.Token));
    }

    [Fact]
    public void Random_bytes_never_throw()
    {
        var rng = new Random(1234);
        for (var i = 0; i < 2000; i++)
        {
            var b = new byte[rng.Next(0, 64)];
            rng.NextBytes(b);
            _ = Detect(b);
        }
    }
}

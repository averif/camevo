using ImageMagick;
using NetVips;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using static WheelConvt.Engines.Images.Tests.Fixtures;

namespace WheelConvt.Engines.Images.Tests;

/// <summary>SPEC 5.2 behaviours: EXIF orientation, wide gamut → sRGB, CMYK, multi-page, metadata.</summary>
public class BehaviourTests
{
    [Fact]
    public async Task Exif_orientation_is_applied_so_output_is_upright()
    {
        // Stored 120×80; orientation 6 means "rotate 90° clockwise to display" → upright is 80×120,
        // and the stored top-left (red) ends up top-right.
        var jpeg = Quadrants(false).Mutate(m => m.Set(GValue.GIntType, "orientation", 6)).JpegsaveBuffer(q: 95);
        Assert.Equal(6, Decode(jpeg).Get("orientation"));

        foreach (var to in new[] { ImageFormat.Png, ImageFormat.WebP, ImageFormat.Tiff })
        {
            var (output, _) = await Engine.ConvertAsync(jpeg, ImageFormat.Jpeg, to);
            var img = Decode(output);
            Assert.Equal(H, img.Width);
            Assert.Equal(W, img.Height);
            AssertColor(TopLeft, Sample(img, 3 * H / 4, W / 4), 30, $"{to}: red should be top-right after rotation");
            Assert.True(!img.Contains("orientation") || (int)img.Get("orientation") == 1, $"{to}: orientation tag must be reset");
        }
    }

    [Fact]
    public async Task Display_p3_source_lands_in_srgb()
    {
        // Pixels in P3 with an embedded P3 profile. Converting back to sRGB must reproduce the original
        // sRGB colours (all are inside both gamuts); the raw P3 numbers differ noticeably.
        var p3 = Quadrants(false).IccTransform("p3", inputProfile: "srgb", embedded: false);
        Assert.True(p3.Contains("icc-profile-data"));
        var raw = Sample(p3, W / 4, 3 * H / 4);
        Assert.True(Math.Abs(raw[2] - BottomLeft.B) > 5 || Math.Abs(raw[0] - BottomLeft.R) > 5, "fixture must differ from sRGB numbers");

        var (tif, _) = await Engine.ConvertAsync(p3.PngsaveBuffer(), ImageFormat.Png, ImageFormat.Tiff);
        var img = Decode(tif);
        Assert.False(img.Contains("icc-profile-data"), "output should be untagged sRGB");
        AssertColor(TopLeft, Sample(img, W / 4, H / 4), 4, "P3 top-left back in sRGB");
        AssertColor(TopRight, Sample(img, 3 * W / 4, H / 4), 4, "P3 top-right back in sRGB");
        AssertColor(BottomLeft, Sample(img, W / 4, 3 * H / 4), 4, "P3 bottom-left back in sRGB");
    }

    [Fact]
    public async Task Keep_original_profile_option_keeps_p3()
    {
        var p3 = Quadrants(false).IccTransform("p3", inputProfile: "srgb", embedded: false).PngsaveBuffer();
        var options = ConversionOptions.Default with { ColorHandling = ColorHandling.KeepOriginalProfile };
        var (tif, _) = await Engine.ConvertAsync(p3, ImageFormat.Png, ImageFormat.Tiff, options);
        Assert.True(Decode(tif).Contains("icc-profile-data"));
    }

    [Fact]
    public async Task Cmyk_jpeg_becomes_srgb()
    {
        // The bright green is outside this CMYK profile's gamut, so the expected sRGB result is what an
        // independent colour pipeline (libvips + its embedded profile) produces for the same file.
        var cmyk = Quadrants(false).IccTransform("cmyk", inputProfile: "srgb", embedded: false).JpegsaveBuffer(q: 95);
        Assert.Equal(4, Decode(cmyk).Bands);
        var reference = Image.NewFromBuffer(cmyk).IccTransform("srgb", embedded: true);
        var (png, _) = await Engine.ConvertAsync(cmyk, ImageFormat.Jpeg, ImageFormat.Png);
        var img = Decode(png);
        Assert.Equal(3, img.Bands);
        foreach (var (x, y) in new[] { (W / 4, H / 4), (3 * W / 4, H / 4), (W / 4, 3 * H / 4), (3 * W / 4, 3 * H / 4) })
        {
            var e = Sample(reference, x, y);
            AssertColor(((byte)e[0], (byte)e[1], (byte)e[2]), Sample(img, x, y), 6, $"CMYK at {x},{y}");
        }
    }

    internal static byte[] MultiPageTiff(int pages)
    {
        var page = Quadrants(false);
        var stack = Image.Arrayjoin(Enumerable.Repeat(page, pages).ToArray(), across: 1);
        return stack.Mutate(m => m.Set(GValue.GIntType, "page-height", H)).TiffsaveBuffer();
    }

    [Fact]
    public async Task Multi_page_tiff_to_pdf_keeps_all_pages()
    {
        var (pdf, outcome) = await Engine.ConvertAsync(MultiPageTiff(3), ImageFormat.Tiff, ImageFormat.Pdf);
        FormatMatrixTests.AssertPdf(pdf, W, H, pages: 3);
        Assert.Empty(outcome.Notes);
    }

    [Fact]
    public async Task Multi_page_tiff_to_image_converts_first_page_with_a_note()
    {
        var (png, outcome) = await Engine.ConvertAsync(MultiPageTiff(3), ImageFormat.Tiff, ImageFormat.Png);
        var img = Decode(png);
        Assert.Equal(W, img.Width);
        Assert.Equal(H, img.Height);
        Assert.Contains(ConversionNote.FirstFrameOnly, outcome.Notes);
    }

    internal static byte[] JpegWithGps()
    {
        // Build EXIF with GPS using Magick.NET only to *create* the fixture; checks use libvips.
        using var image = new MagickImage(Quadrants(false).JpegsaveBuffer(q: 95));
        var exif = new ExifProfile();
        exif.SetValue(ExifTag.Make, "TestCam");
        exif.SetValue(ExifTag.GPSLatitudeRef, "N");
        exif.SetValue(ExifTag.GPSLatitude, [new Rational(51, 1), new Rational(30, 1), new Rational(0, 1)]);
        exif.SetValue(ExifTag.GPSLongitudeRef, "W");
        exif.SetValue(ExifTag.GPSLongitude, [new Rational(0, 1), new Rational(7, 1), new Rational(0, 1)]);
        image.SetProfile(exif);
        return image.ToByteArray(MagickFormat.Jpeg);
    }

    internal static bool HasGps(Image img) => img.GetFields().Any(f => f.StartsWith("exif-ifd3-GPS", StringComparison.Ordinal));

    [Fact]
    public async Task Gps_is_removed_by_default_and_other_exif_is_kept()
    {
        var source = JpegWithGps();
        Assert.True(HasGps(Decode(source)), "fixture must contain GPS");

        // libvips exposes EXIF fields for JPEG and WebP (not TIFF), so those outputs are checked.
        var (webp, _) = await Engine.ConvertAsync(source, ImageFormat.Jpeg, ImageFormat.WebP);
        var (png, _) = await Engine.ConvertAsync(source, ImageFormat.Jpeg, ImageFormat.Png);
        var (jpg, _) = await Engine.ConvertAsync(png, ImageFormat.Png, ImageFormat.Jpeg, ConversionOptions.Default with { RemoveLocation = false });
        foreach (var output in new[] { webp, jpg })
        {
            var img = Decode(output);
            Assert.False(HasGps(img), "GPS must be removed");
            Assert.Contains("TestCam", img.Get("exif-ifd0-Make")?.ToString() ?? string.Empty, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Gps_is_removed_from_every_output_format_including_png_text_chunks()
    {
        // Regression: ImageMagick writes EXIF values as PNG text chunks ("exif:GPSLatitude"), which
        // survived EXIF-only cleaning. Checks every field libvips can see, not just EXIF.
        foreach (var to in new[] { ImageFormat.Png, ImageFormat.WebP, ImageFormat.Tiff, ImageFormat.Avif })
        {
            var (output, _) = await Engine.ConvertAsync(JpegWithGps(), ImageFormat.Jpeg, to);
            var fields = Decode(output).GetFields();
            Assert.DoesNotContain(fields, f => f.Contains("GPS", StringComparison.Ordinal));
            if (to == ImageFormat.Tiff)
            {
                // libvips doesn't expose a TIFF's GPS directory as a field (found in Phase 2): check the tags.
                Assert.False(TiffTags.HasGps(output), "TIFF output still has a GPS directory");
            }
        }
    }

    [Fact]
    public void Tiff_gps_reader_finds_gps_in_a_tiff_that_has_it()
    {
        // Control for the TIFF check above: without it, a reader that never finds GPS would always pass.
        var tiff = TiffTags.WithGps(W, H, Quadrants(false).WriteToMemory<byte>());
        Assert.True(TiffTags.HasGps(tiff));
        Assert.Equal(W, Decode(tiff).Width); // and it is a real, readable TIFF
    }

    /// <summary>Found in Phase 2: ImageMagick writes no EXIF or GPS directory into TIFF output, even when
    /// metadata is kept, so "keep metadata" can't apply to TIFF outputs. Location can't leak there either.
    /// This documents the behaviour; the owner decides whether it needs work.</summary>
    [Fact]
    public async Task Tiff_output_carries_no_exif_even_when_metadata_is_kept()
    {
        var options = ConversionOptions.Default with { RemoveLocation = false };
        var (tiff, _) = await Engine.ConvertAsync(JpegWithGps(), ImageFormat.Jpeg, ImageFormat.Tiff, options);
        Assert.DoesNotContain(TiffTags.Read(tiff), t => t.Tag is TiffTags.ExifIfd or TiffTags.GpsIfd);
    }

    [Fact]
    public async Task Gps_is_kept_when_the_setting_is_off()
    {
        var options = ConversionOptions.Default with { RemoveLocation = false };
        var (webp, _) = await Engine.ConvertAsync(JpegWithGps(), ImageFormat.Jpeg, ImageFormat.WebP, options);
        Assert.True(HasGps(Decode(webp)));
    }

    [Fact]
    public async Task Gps_jpeg_is_not_passed_through_into_pdf()
    {
        var (pdf, _) = await Engine.ConvertAsync(JpegWithGps(), ImageFormat.Jpeg, ImageFormat.Pdf);
        using var doc = UglyToad.PdfPig.PdfDocument.Open(pdf);
        var raw = Assert.Single(doc.GetPage(1).GetImages()).RawBytes.ToArray();
        Assert.NotEqual(JpegWithGps(), raw);
    }

    [Fact]
    public async Task Keep_metadata_off_strips_exif()
    {
        var options = ConversionOptions.Default with { KeepMetadata = false };
        var (webp, _) = await Engine.ConvertAsync(JpegWithGps(), ImageFormat.Jpeg, ImageFormat.WebP, options);
        var img = Decode(webp);
        Assert.DoesNotContain(img.GetFields(), f => f.StartsWith("exif-", StringComparison.Ordinal));
    }

    [Fact]
    public void Xmp_gps_is_removed_and_rest_kept()
    {
        var xmp = """
            <x:xmpmeta xmlns:x="adobe:ns:meta/"><rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">
            <rdf:Description xmlns:exif="http://ns.adobe.com/exif/1.0/" xmlns:dc="http://purl.org/dc/elements/1.1/"
              exif:GPSLatitude="51,30.0N" exif:ExposureTime="1/100">
              <exif:GPSLongitude>0,7.0W</exif:GPSLongitude>
              <dc:creator>Someone</dc:creator>
            </rdf:Description></rdf:RDF></x:xmpmeta>
            """u8.ToArray();
        var cleaned = System.Text.Encoding.UTF8.GetString(ImageConverter.RemoveXmpGps(xmp)!);
        Assert.DoesNotContain("GPS", cleaned, StringComparison.Ordinal);
        Assert.Contains("ExposureTime", cleaned, StringComparison.Ordinal);
        Assert.Contains("Someone", cleaned, StringComparison.Ordinal);
    }

    [Fact]
    public void Unparseable_xmp_is_dropped_not_kept() =>
        Assert.Null(ImageConverter.RemoveXmpGps("<not xml"u8.ToArray()));

    [Fact]
    public async Task Disabled_pair_is_refused() =>
        Assert.Equal(ConversionErrorCode.UnsupportedFormat, await Engine.FailureAsync(For(ImageFormat.Png), ImageFormat.Png, ImageFormat.Heic));

    [Fact]
    public async Task Avif_speed_and_quality_settings_produce_valid_output()
    {
        foreach (var speed in Enum.GetValues<AvifSpeed>())
        {
            var options = ConversionOptions.Default with { AvifSpeed = speed, AvifQuality = 40 };
            var (avif, _) = await Engine.ConvertAsync(For(ImageFormat.Png), ImageFormat.Png, ImageFormat.Avif, options);
            Assert.Equal(W, Decode(avif).Width);
        }
    }

    [Fact]
    public async Task Webp_lossless_option_is_lossless()
    {
        var options = ConversionOptions.Default with { WebPLossless = true };
        var (webp, _) = await Engine.ConvertAsync(For(ImageFormat.Bmp), ImageFormat.Bmp, ImageFormat.WebP, options);
        AssertColor(BottomRight, Sample(Decode(webp), 3 * W / 4, 3 * H / 4), 0, "lossless");
    }

    [Theory]
    [InlineData(TiffCompression.None)]
    [InlineData(TiffCompression.Lzw)]
    [InlineData(TiffCompression.Zip)]
    public async Task Tiff_compression_options(TiffCompression c)
    {
        var options = ConversionOptions.Default with { TiffCompression = c };
        var (tif, _) = await Engine.ConvertAsync(For(ImageFormat.Png), ImageFormat.Png, ImageFormat.Tiff, options);
        Assert.Equal(W, Decode(tif).Width);
    }
}

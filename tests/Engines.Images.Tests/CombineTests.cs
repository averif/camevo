using NetVips;
using UglyToad.PdfPig;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Tools;
using WheelConvt.Engines.Images.Tools;
using static WheelConvt.Engines.Images.Tests.Fixtures;

namespace WheelConvt.Engines.Images.Tests;

/// <summary>Phase 2 T6: Combine images into one PDF (PHASE2_PLAN.md section 6), checked with PdfPig and libvips.</summary>
public class CombineTests
{
    private static readonly CombineTool Combine = new();

    /// <summary>A solid-colour image, so each page can be identified by its colour.</summary>
    private static byte[] Solid(int w, int h, (byte R, byte G, byte B) c, ImageFormat format)
    {
        // 72 dpi (libvips' default is 1 pixel per mm), so "image size" pages are one point per pixel.
        var img = (Image.Black(w, h, bands: 3) + new double[] { c.R, c.G, c.B }).Cast(Enums.BandFormat.Uchar)
            .Copy(interpretation: Enums.Interpretation.Srgb, xres: 72 / 25.4, yres: 72 / 25.4);
        return format switch
        {
            ImageFormat.Jpeg => img.JpegsaveBuffer(q: 95),
            ImageFormat.Png => img.PngsaveBuffer(),
            ImageFormat.WebP => img.WebpsaveBuffer(lossless: true),
            ImageFormat.Tiff => img.TiffsaveBuffer(),
            _ => throw new ArgumentOutOfRangeException(nameof(format)),
        };
    }

    private static (byte R, byte G, byte B) PageColour(UglyToad.PdfPig.Content.Page page)
    {
        var image = Assert.Single(page.GetImages());
        var bytes = image.TryGetPng(out var png) ? png : image.RawBytes.ToArray();
        var decoded = Decode(bytes);
        var s = Sample(decoded, decoded.Width / 2, decoded.Height / 2);
        return ((byte)s[0], (byte)s[1], (byte)s[2]);
    }

    private static void AssertNear((byte R, byte G, byte B) expected, (byte R, byte G, byte B) actual, string where) =>
        Assert.True(Math.Abs(expected.R - actual.R) <= 8 && Math.Abs(expected.G - actual.G) <= 8 && Math.Abs(expected.B - actual.B) <= 8, $"{where}: expected {expected}, got {actual}");

    [Fact]
    public async Task Pages_follow_the_input_order_with_one_image_each_at_image_size()
    {
        var inputs = new List<(byte[], ImageFormat)>
        {
            (Solid(120, 80, TopLeft, ImageFormat.Jpeg), ImageFormat.Jpeg),
            (Solid(60, 90, TopRight, ImageFormat.Png), ImageFormat.Png),
            (Solid(100, 100, BottomLeft, ImageFormat.WebP), ImageFormat.WebP),
        };
        var (pdf, outcome) = await ToolRunner.RunManyAsync(Combine, inputs, new CombineParameters(PdfPageSize.ImageSize));
        Assert.Null(outcome.Skipped);
        using var doc = PdfDocument.Open(pdf);
        Assert.Equal(3, doc.NumberOfPages);
        (int W, int H, (byte, byte, byte) C)[] expected = [(120, 80, TopLeft), (60, 90, TopRight), (100, 100, BottomLeft)];
        for (var i = 0; i < 3; i++)
        {
            var page = doc.GetPage(i + 1);
            Assert.Equal(expected[i].W, page.Width, 1); // 72 dpi: one point per pixel
            Assert.Equal(expected[i].H, page.Height, 1);
            AssertNear(expected[i].C, PageColour(page), $"page {i + 1}");
        }
    }

    [Theory]
    [InlineData(PdfPageSize.A4, 595.276, 841.890)]
    [InlineData(PdfPageSize.Letter, 612.0, 792.0)]
    public async Task Paper_pages_turn_to_match_each_image_and_fit_it_inside_the_margin(PdfPageSize size, double shortSide, double longSide)
    {
        var inputs = new List<(byte[], ImageFormat)>
        {
            (Solid(3000, 2000, TopLeft, ImageFormat.Jpeg), ImageFormat.Jpeg),   // landscape
            (Solid(2000, 3000, TopRight, ImageFormat.Jpeg), ImageFormat.Jpeg),  // portrait
        };
        var (pdf, _) = await ToolRunner.RunManyAsync(Combine, inputs, new CombineParameters(size));
        using var doc = PdfDocument.Open(pdf);
        var landscape = doc.GetPage(1);
        var portrait = doc.GetPage(2);
        Assert.Equal(longSide, landscape.Width, 1);
        Assert.Equal(shortSide, landscape.Height, 1);
        Assert.Equal(shortSide, portrait.Width, 1);
        Assert.Equal(longSide, portrait.Height, 1);

        foreach (var page in new[] { landscape, portrait })
        {
            var b = Assert.Single(page.GetImages()).BoundingBox;
            Assert.InRange(b.Left, 28.3, page.Width);                         // inside the 10 mm margin
            Assert.InRange(b.Bottom, 28.3, page.Height);
            Assert.InRange(b.Right, 0, page.Width - 28.3);
            Assert.InRange(b.Top, 0, page.Height - 28.3);
            Assert.Equal(b.Left, page.Width - b.Right, 1);                    // centred
            Assert.Equal(b.Bottom, page.Height - b.Top, 1);
            Assert.Equal(1.5, Math.Max(b.Width, b.Height) / Math.Min(b.Width, b.Height), 2); // aspect kept
        }
    }

    [Fact]
    public async Task A_small_image_is_never_enlarged_past_300_dpi_on_paper()
    {
        var inputs = new List<(byte[], ImageFormat)> { (Solid(30, 20, TopLeft, ImageFormat.Png), ImageFormat.Png), (Solid(30, 20, TopRight, ImageFormat.Png), ImageFormat.Png) };
        var (pdf, _) = await ToolRunner.RunManyAsync(Combine, inputs, new CombineParameters(PdfPageSize.A4));
        using var doc = PdfDocument.Open(pdf);
        var b = Assert.Single(doc.GetPage(1).GetImages()).BoundingBox;
        Assert.Equal(30 * 72.0 / 300, b.Width, 1); // 0.1 inch: its size at 300 dpi
    }

    [Fact]
    public async Task Every_page_of_a_multi_page_tiff_becomes_a_page()
    {
        var inputs = new List<(byte[], ImageFormat)> { (BehaviourTests.MultiPageTiff(3), ImageFormat.Tiff), (Solid(50, 50, TopRight, ImageFormat.Jpeg), ImageFormat.Jpeg) };
        var (pdf, outcome) = await ToolRunner.RunManyAsync(Combine, inputs, new CombineParameters(PdfPageSize.ImageSize));
        using var doc = PdfDocument.Open(pdf);
        Assert.Equal(4, doc.NumberOfPages);
        Assert.DoesNotContain(ConversionNote.FirstFrameOnly, outcome.Notes);
        AssertNear(TopRight, PageColour(doc.GetPage(4)), "last page");
    }

    [Fact]
    public async Task An_upright_clean_jpeg_is_embedded_byte_for_byte()
    {
        var jpeg = Solid(64, 48, BottomLeft, ImageFormat.Jpeg);
        var inputs = new List<(byte[], ImageFormat)> { (jpeg, ImageFormat.Jpeg), (jpeg, ImageFormat.Jpeg) };
        var (pdf, _) = await ToolRunner.RunManyAsync(Combine, inputs, new CombineParameters(PdfPageSize.ImageSize));
        using var doc = PdfDocument.Open(pdf);
        Assert.Equal(jpeg, Assert.Single(doc.GetPage(1).GetImages()).RawBytes.ToArray());
    }

    [Fact]
    public async Task A_jpeg_with_location_is_not_embedded_as_is()
    {
        var gps = BehaviourTests.JpegWithGps();
        var inputs = new List<(byte[], ImageFormat)> { (gps, ImageFormat.Jpeg), (gps, ImageFormat.Jpeg) };
        var (pdf, _) = await ToolRunner.RunManyAsync(Combine, inputs, new CombineParameters(PdfPageSize.ImageSize));
        using var doc = PdfDocument.Open(pdf);
        foreach (var page in doc.GetPages())
        {
            var image = Assert.Single(page.GetImages());
            var bytes = image.TryGetPng(out var png) ? png : image.RawBytes.ToArray();
            Assert.DoesNotContain(Decode(bytes).GetFields(), f => f.Contains("GPS", StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task Sideways_photos_are_upright_on_their_pages()
    {
        var inputs = new List<(byte[], ImageFormat)> { (OrientationTests.Fixture(6, ImageFormat.Jpeg), ImageFormat.Jpeg), (OrientationTests.Fixture(8, ImageFormat.Jpeg), ImageFormat.Jpeg) };
        var (pdf, _) = await ToolRunner.RunManyAsync(Combine, inputs, new CombineParameters(PdfPageSize.ImageSize));
        using var doc = PdfDocument.Open(pdf);
        foreach (var page in doc.GetPages())
        {
            Assert.True(page.Width > page.Height, "upright 120x80 is landscape");
            var image = Assert.Single(page.GetImages());
            var decoded = Decode(image.TryGetPng(out var png) ? png : image.RawBytes.ToArray());
            AssertColor(TopLeft, Sample(decoded, decoded.Width / 4, decoded.Height / 4), 35, "top-left after orientation");
        }
    }

    [Fact]
    public async Task Svg_bmp_and_alpha_images_combine()
    {
        var inputs = new List<(byte[], ImageFormat)> { (For(ImageFormat.Svg), ImageFormat.Svg), (For(ImageFormat.Bmp), ImageFormat.Bmp), (For(ImageFormat.Png), ImageFormat.Png), (For(ImageFormat.Avif), ImageFormat.Avif) };
        var (pdf, _) = await ToolRunner.RunManyAsync(Combine, inputs, new CombineParameters(PdfPageSize.Letter));
        using var doc = PdfDocument.Open(pdf);
        Assert.Equal(4, doc.NumberOfPages);
    }

    /// <summary>Owner decision 2026-10-24: a damaged image is left out and reported; the rest are combined.</summary>
    [Fact]
    public async Task A_damaged_or_too_large_image_is_left_out_and_reported_and_the_rest_combined()
    {
        var inputs = new List<(byte[], ImageFormat)>
        {
            (Solid(40, 40, TopLeft, ImageFormat.Png), ImageFormat.Png),
            (Hostile.Truncated(For(ImageFormat.Jpeg)), ImageFormat.Jpeg),
            (Solid(40, 40, TopRight, ImageFormat.Png), ImageFormat.Png),
            (Hostile.PngBomb(100_000, 100_000), ImageFormat.Png),
            ([], ImageFormat.Png),
            (Solid(40, 40, BottomLeft, ImageFormat.Jpeg), ImageFormat.Jpeg),
        };
        var (pdf, outcome) = await ToolRunner.RunManyAsync(Combine, inputs, new CombineParameters(PdfPageSize.ImageSize));

        Assert.Equal([1, 3, 4], outcome.FailedInputs!.Select(f => f.Index));
        Assert.Contains(outcome.FailedInputs![0].Code, new[] { ConversionErrorCode.Truncated, ConversionErrorCode.Corrupt });
        Assert.Equal(ConversionErrorCode.TooLarge, outcome.FailedInputs[1].Code);
        Assert.Equal(ConversionErrorCode.Corrupt, outcome.FailedInputs[2].Code);

        using var doc = PdfDocument.Open(pdf);
        Assert.Equal(3, doc.NumberOfPages); // the good ones, in order
        AssertNear(TopLeft, PageColour(doc.GetPage(1)), "page 1");
        AssertNear(TopRight, PageColour(doc.GetPage(2)), "page 2");
        AssertNear(BottomLeft, PageColour(doc.GetPage(3)), "page 3");
    }

    [Fact]
    public async Task If_no_image_is_usable_the_job_fails_with_the_first_reason()
    {
        var inputs = new List<(byte[], ImageFormat)> { (Hostile.Truncated(For(ImageFormat.Jpeg)), ImageFormat.Jpeg), ([], ImageFormat.Png) };
        var ex = await Assert.ThrowsAsync<ConversionException>(() => ToolRunner.RunManyAsync(Combine, inputs, new CombineParameters(PdfPageSize.A4)));
        Assert.Contains(ex.Code, new[] { ConversionErrorCode.Truncated, ConversionErrorCode.Corrupt });
    }

    [Fact]
    public async Task A_clean_job_reports_no_failed_inputs()
    {
        var png = Solid(40, 40, TopLeft, ImageFormat.Png);
        var (_, outcome) = await ToolRunner.RunManyAsync(Combine, [(png, ImageFormat.Png), (png, ImageFormat.Png)], new CombineParameters(PdfPageSize.A4));
        Assert.Null(outcome.FailedInputs);
    }

    [Fact]
    public async Task Limits_and_settings_are_enforced()
    {
        var png = Solid(40, 40, TopLeft, ImageFormat.Png);
        async Task<ConversionErrorCode> Fails(IImageTool tool, List<(byte[], ImageFormat)> inputs, ToolParameters p) =>
            (await Assert.ThrowsAsync<ConversionException>(() => ToolRunner.RunManyAsync(tool, inputs, p))).Code;

        Assert.Equal(ConversionErrorCode.InvalidToolSettings, await Fails(Combine, [(png, ImageFormat.Png)], new CombineParameters(PdfPageSize.A4)));
        Assert.Equal(ConversionErrorCode.InvalidToolSettings, await Fails(Combine, [(png, ImageFormat.Png), (png, ImageFormat.Png)], new CombineParameters((PdfPageSize)9)));
        Assert.Equal(ConversionErrorCode.InvalidToolSettings, await Fails(Combine, [(png, ImageFormat.Png), (png, ImageFormat.Png)], ResizeParameters.Percent(50)));
        Assert.Equal(ConversionErrorCode.UnsupportedFormat, await Fails(Combine, [(png, ImageFormat.Png), (png, ImageFormat.Pdf)], new CombineParameters(PdfPageSize.A4)));
        Assert.Equal(ConversionErrorCode.TooLarge, await Fails(Combine, [(Hostile.PngBomb(100_000, 100_000), ImageFormat.Png), (Hostile.PngBomb(100_000, 100_000), ImageFormat.Png)], new CombineParameters(PdfPageSize.A4)));

        // The embedded-data cap (R2), with a small cap so the test stays fast.
        var capped = new CombineTool(maxEmbeddedBytes: 10_000);
        var photo = Image.Gaussnoise(200, 200, mean: 128, sigma: 50).Cast(Enums.BandFormat.Uchar).PngsaveBuffer();
        Assert.Equal(ConversionErrorCode.TooLarge, await Fails(capped, [(photo, ImageFormat.Png), (photo, ImageFormat.Png)], new CombineParameters(PdfPageSize.A4)));
    }

    [Fact]
    public async Task No_temp_file_is_left_behind_after_success_or_failure()
    {
        string[] Leftovers() => Directory.GetFiles(Path.GetTempPath(), "wcvt-combine-*.pdf");
        var before = Leftovers().Length;
        var png = Solid(40, 40, TopLeft, ImageFormat.Png);
        await ToolRunner.RunManyAsync(Combine, [(png, ImageFormat.Png), (png, ImageFormat.Png)], new CombineParameters(PdfPageSize.A4));
        await Assert.ThrowsAsync<ConversionException>(() => ToolRunner.RunManyAsync(Combine, [([], ImageFormat.Png), ([], ImageFormat.Png)], new CombineParameters(PdfPageSize.A4))); // nothing usable
        Assert.True(Leftovers().Length <= before, "a Combine temp file was left behind");
    }

    [Fact]
    public void Layout_rules()
    {
        var landscape = new PdfPage([], 4000, 3000, 72);
        var (pw, ph, x, y, w, h) = PdfWriter.Layout(landscape, PdfPageSize.A4);
        Assert.Equal((841.890, 595.276), (Math.Round(pw, 3), Math.Round(ph, 3)));
        Assert.Equal(ph - (2 * PdfWriter.Margin), h, 3); // limited by height
        Assert.Equal(4000.0 / 3000, w / h, 3);
        Assert.Equal((pw - w) / 2, x, 3);
        Assert.Equal((ph - h) / 2, y, 3);
    }
}

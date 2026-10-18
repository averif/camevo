using UglyToad.PdfPig;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using static WheelConvt.Engines.Images.Tests.Fixtures;

namespace WheelConvt.Engines.Images.Tests;

/// <summary>SPEC 5.4 AC1: every input fixture × every enabled output converts, opens in an independent
/// decoder, has the right size, keeps or flattens alpha as specified, and keeps its colours/orientation.</summary>
public class FormatMatrixTests
{
    // HEIC input fixtures come from the owner later (decision log); every other input is covered.
    private static readonly ImageFormat[] TestedInputs = [ImageFormat.Jpeg, ImageFormat.Png, ImageFormat.WebP, ImageFormat.Tiff, ImageFormat.Avif, ImageFormat.Bmp, ImageFormat.Svg];

    public static TheoryData<ImageFormat, ImageFormat> EnabledPairs()
    {
        var data = new TheoryData<ImageFormat, ImageFormat>();
        foreach (var p in ImagePairs.All.Where(p => p.IsEnabled && TestedInputs.Contains(p.From)))
        {
            data.Add(p.From, p.To);
        }

        return data;
    }

    [Fact]
    public void Every_enabled_pair_except_heic_input_is_covered() =>
        Assert.Equal(43 - 6, EnabledPairs().Count()); // 6 HEIC→x pairs wait for owner fixtures

    [Theory]
    [MemberData(nameof(EnabledPairs))]
    public async Task Converts_and_opens_in_independent_decoder(ImageFormat from, ImageFormat to)
    {
        var (output, _) = await Engine.ConvertAsync(For(from), from, to);
        Assert.Equal(to == ImageFormat.Pdf ? DetectionOutcome.Unsupported : DetectionOutcome.Recognized, FormatDetector.Detect(output).Outcome);

        var (w, h) = from == ImageFormat.Svg ? (2048, 1365) : (W, H);
        if (to == ImageFormat.Pdf)
        {
            AssertPdf(output, w, h, pages: 1);
            return;
        }

        Assert.Equal(to, FormatDetector.Detect(output).Format);
        var img = Decode(output);
        Assert.Equal(w, img.Width);
        Assert.Equal(h, img.Height);

        var lossy = to is ImageFormat.Jpeg or ImageFormat.WebP or ImageFormat.Avif || from is ImageFormat.Jpeg;
        var tolerance = lossy ? 30 : 3;
        AssertColor(TopLeft, Sample(img, w / 4, h / 4), tolerance, $"{from}->{to} top-left");
        AssertColor(TopRight, Sample(img, 3 * w / 4, h / 4), tolerance, $"{from}->{to} top-right");
        AssertColor(BottomLeft, Sample(img, w / 4, 3 * h / 4), tolerance, $"{from}->{to} bottom-left");

        var sourceAlpha = HasAlpha(from);
        if (to == ImageFormat.Jpeg)
        {
            Assert.Equal(3, img.Bands);
            if (sourceAlpha)
            {
                // Transparent quadrant flattened onto white (the default background).
                AssertColor((255, 255, 255), Sample(img, 3 * w / 4, 3 * h / 4), 6, $"{from}->JPG flattened");
            }
        }
        else if (sourceAlpha)
        {
            Assert.True(img.HasAlpha(), $"{from}->{to} lost transparency");
            Assert.True(Sample(img, 3 * w / 4, 3 * h / 4)[img.Bands - 1] < 5, $"{from}->{to} transparent quadrant became opaque");
            Assert.True(Sample(img, w / 4, h / 4)[img.Bands - 1] > 250, $"{from}->{to} opaque quadrant became transparent");
        }
        else
        {
            AssertColor(BottomRight, Sample(img, 3 * w / 4, 3 * h / 4), tolerance, $"{from}->{to} bottom-right");
        }
    }

    internal static void AssertPdf(byte[] pdf, int pixelWidth, int pixelHeight, int pages)
    {
        using var doc = PdfDocument.Open(pdf);
        Assert.Equal(pages, doc.NumberOfPages);
        foreach (var page in doc.GetPages())
        {
            var image = Assert.Single(page.GetImages());
            Assert.Equal(pixelWidth, image.WidthInSamples);
            Assert.Equal(pixelHeight, image.HeightInSamples);
        }
    }

    [Fact]
    public async Task Pdf_page_is_native_size_at_the_image_dpi()
    {
        var (pdf, _) = await Engine.ConvertAsync(For(ImageFormat.Png), ImageFormat.Png, ImageFormat.Pdf);
        using var doc = PdfDocument.Open(pdf);
        var page = doc.GetPage(1);
        Assert.Equal(W, page.Width, 1.0);  // 72 dpi fixture: 1 px = 1 pt
        Assert.Equal(H, page.Height, 1.0);
    }

    [Fact]
    public async Task Plain_jpeg_is_embedded_in_pdf_without_recompression()
    {
        var jpeg = For(ImageFormat.Jpeg);
        var (pdf, _) = await Engine.ConvertAsync(jpeg, ImageFormat.Jpeg, ImageFormat.Pdf);
        using var doc = PdfDocument.Open(pdf);
        var image = Assert.Single(doc.GetPage(1).GetImages());
        Assert.Equal(jpeg, image.RawBytes.ToArray());
    }

    [Fact]
    public async Task Jpeg_background_colour_setting_is_used_for_transparency()
    {
        var options = ConversionOptions.Default with { JpegBackground = new RgbColor(0, 0, 0) };
        var (jpg, _) = await Engine.ConvertAsync(For(ImageFormat.Png), ImageFormat.Png, ImageFormat.Jpeg, options);
        AssertColor((0, 0, 0), Sample(Decode(jpg), 3 * W / 4, 3 * H / 4), 6, "black background");
    }

    [Fact]
    public async Task Svg_respects_the_long_side_setting()
    {
        var options = ConversionOptions.Default with { SvgLongSide = 600 };
        var (png, _) = await Engine.ConvertAsync(For(ImageFormat.Svg), ImageFormat.Svg, ImageFormat.Png, options);
        var img = Decode(png);
        Assert.Equal(600, img.Width);
        Assert.Equal(400, img.Height);
    }
}

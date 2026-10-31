using ImageMagick;
using NetVips;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Tools;
using WheelConvt.Engines.Images.Tools;
using static WheelConvt.Engines.Images.Tests.Fixtures;

namespace WheelConvt.Engines.Images.Tests;

/// <summary>
/// Phase 2 T9 (engine): the crop selector's preview (upright raw pixels, at most 1024 px, every Phase 1
/// safeguard), a crop drawn on the preview cutting exactly that part of the real image, Resize Fit,
/// and a crop that doesn't fit every page of a multi-page TIFF. Checked with libvips.
/// </summary>
public class PreviewAndFitTests
{
    private static Task<ImagePreview> Preview(byte[] input, ImageFormat format, ConversionOptions? options = null) =>
        PreviewRenderer.RenderAsync(new MemoryStream(input), format, options ?? ConversionOptions.Default, CancellationToken.None);

    /// <summary>The colour of preview pixel (x, y) as R, G, B, A.</summary>
    private static (int R, int G, int B, int A) At(ImagePreview p, int x, int y)
    {
        var i = ((y * p.Width) + x) * 4;
        return (p.Bgra[i + 2], p.Bgra[i + 1], p.Bgra[i], p.Bgra[i + 3]);
    }

    private static void AssertNear((byte R, byte G, byte B) expected, (int R, int G, int B, int A) actual, string where)
    {
        Assert.True(Math.Abs(expected.R - actual.R) <= 12 && Math.Abs(expected.G - actual.G) <= 12 && Math.Abs(expected.B - actual.B) <= 12, $"{where}: expected {expected}, got {actual}");
    }

    private static void AssertQuadrants(ImagePreview p, string where)
    {
        AssertNear(TopLeft, At(p, p.Width / 4, p.Height / 4), where + " top-left");
        AssertNear(TopRight, At(p, p.Width * 3 / 4, p.Height / 4), where + " top-right");
        AssertNear(BottomLeft, At(p, p.Width / 4, p.Height * 3 / 4), where + " bottom-left");
    }

    public static TheoryData<int, ImageFormat> Orientations()
    {
        var data = new TheoryData<int, ImageFormat>();
        foreach (var o in Enumerable.Range(1, 8))
        {
            foreach (var f in new[] { ImageFormat.Jpeg, ImageFormat.Tiff, ImageFormat.WebP })
            {
                data.Add(o, f);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Orientations))]
    public async Task The_preview_is_upright_for_every_orientation(int orientation, ImageFormat format)
    {
        var p = await Preview(OrientationTests.Fixture(orientation, format), format);
        Assert.Equal((W, H, W, H), (p.Width, p.Height, p.SourceWidth, p.SourceHeight));
        Assert.True(p.IsConsistent(ConversionLimits.Default));
        AssertQuadrants(p, $"o{orientation} {format}");
    }

    [Theory]
    [InlineData(ImageFormat.Jpeg)]
    [InlineData(ImageFormat.Png)]
    [InlineData(ImageFormat.WebP)]
    [InlineData(ImageFormat.Tiff)]
    [InlineData(ImageFormat.Avif)]
    [InlineData(ImageFormat.Bmp)]
    [InlineData(ImageFormat.Svg)]
    public async Task Every_crop_input_format_gives_a_consistent_preview(ImageFormat format)
    {
        var p = await Preview(For(format), format);
        Assert.True(p.IsConsistent(ConversionLimits.Default));
        if (format != ImageFormat.Svg)
        {
            Assert.Equal((W, H), (p.SourceWidth, p.SourceHeight));
            AssertQuadrants(p, format.ToString());
        }
    }

    [Fact]
    public async Task Transparency_is_kept_as_straight_alpha()
    {
        var p = await Preview(For(ImageFormat.Png), ImageFormat.Png);
        Assert.Equal(255, At(p, W / 4, H / 4).A);
        Assert.Equal(0, At(p, W * 3 / 4, H * 3 / 4).A);
    }

    [Fact]
    public async Task A_large_image_is_scaled_to_1024_and_reports_its_real_size()
    {
        var big = Image.Black(4100, 3000, bands: 3).Copy(interpretation: Enums.Interpretation.Srgb).JpegsaveBuffer();
        var p = await Preview(big, ImageFormat.Jpeg);
        Assert.Equal((1024, 749, 4100, 3000), (p.Width, p.Height, p.SourceWidth, p.SourceHeight));
        Assert.Equal(1024 * 749 * 4, p.Bgra.Length);
    }

    [Fact]
    public async Task A_multi_page_tiff_previews_its_first_page_with_a_note()
    {
        var p = await Preview(BehaviourTests.MultiPageTiff(3), ImageFormat.Tiff);
        Assert.Equal((W, H), (p.SourceWidth, p.SourceHeight));
        Assert.Contains(ConversionNote.FirstFrameOnly, p.Notes);
    }

    [Fact]
    public void Inconsistent_previews_are_rejected()
    {
        var good = new ImagePreview(2, 1, 2, 1, new byte[8], []);
        Assert.True(good.IsConsistent(ConversionLimits.Default));
        Assert.False((good with { Bgra = new byte[7] }).IsConsistent(ConversionLimits.Default));
        Assert.False((good with { Width = 3 }).IsConsistent(ConversionLimits.Default));
        Assert.False((good with { SourceWidth = 0 }).IsConsistent(ConversionLimits.Default));
        Assert.False((good with { SourceWidth = 40_000 }).IsConsistent(ConversionLimits.Default));
        Assert.False(new ImagePreview(2000, 1, 2000, 1, new byte[8000], []).IsConsistent(ConversionLimits.Default)); // preview over 1024
        Assert.False((good with { Bgra = null! }).IsConsistent(ConversionLimits.Default));
    }

    public static TheoryData<string, ImageFormat> HostileCases()
    {
        var data = new TheoryData<string, ImageFormat>();
        foreach (var f in Hostile.FixtureFormats())
        {
            data.Add("truncated", f);
            data.Add("garbage", f);
        }

        data.Add("png-bomb", ImageFormat.Png);
        data.Add("jpeg-bomb", ImageFormat.Jpeg);
        data.Add("tiff-bomb", ImageFormat.Tiff);
        data.Add("bmp-bomb", ImageFormat.Bmp);
        data.Add("webp-bomb", ImageFormat.WebP);
        return data;
    }

    [Theory]
    [MemberData(nameof(HostileCases))]
    public async Task Hostile_files_fail_with_a_typed_error(string kind, ImageFormat format)
    {
        var bytes = kind switch
        {
            "truncated" => Hostile.Truncated(For(format)),
            "garbage" => Hostile.Garbage(For(format)),
            "png-bomb" => Hostile.PngBomb(100_000, 100_000),
            "jpeg-bomb" => Hostile.JpegBomb(65_000, 65_000),
            "tiff-bomb" => Hostile.TiffBomb(100_000, 100_000),
            "bmp-bomb" => Hostile.BmpBomb(100_000, 100_000),
            _ => Hostile.WebPBomb(),
        };
        var ex = await Assert.ThrowsAsync<ConversionException>(() => Preview(bytes, format));
        Assert.NotEqual(ConversionErrorCode.Internal, ex.Code);
    }

    [Fact]
    public async Task Formats_crop_does_not_take_are_refused() =>
        Assert.Equal(ConversionErrorCode.UnsupportedFormat, (await Assert.ThrowsAsync<ConversionException>(() => Preview(For(ImageFormat.Png), ImageFormat.Pdf))).Code);

    /// <summary>The whole chain the crop selector relies on: a rectangle drawn on the upright preview of a
    /// sideways (orientation 6) photo, mapped to source pixels, cuts exactly that part of the real image.</summary>
    [Theory]
    [InlineData(6)]
    [InlineData(8)]
    [InlineData(3)]
    public async Task A_rectangle_drawn_on_the_preview_crops_that_part_of_the_photo(int orientation)
    {
        var input = OrientationTests.Fixture(orientation, ImageFormat.Jpeg);
        var p = await Preview(input, ImageFormat.Jpeg);
        var selection = new CropSelection(p.SourceWidth, p.SourceHeight);

        // Drag over the top-right (green) quadrant of the preview, inside its edges.
        selection.Draw(
            CropSelection.FromPreview(p.Width * 0.6, p.Width, p.SourceWidth),
            CropSelection.FromPreview(p.Height * 0.1, p.Height, p.SourceHeight),
            CropSelection.FromPreview(p.Width * 0.9, p.Width, p.SourceWidth),
            CropSelection.FromPreview(p.Height * 0.4, p.Height, p.SourceHeight));
        var (output, _) = await ToolRunner.RunAsync(new CropTool(), input, ImageFormat.Jpeg, selection.ToParameters());

        var img = Decode(output);
        Assert.Equal((selection.Width, selection.Height), (img.Width, img.Height));
        AssertColor(TopRight, Sample(img, img.Width / 2, img.Height / 2), 14, $"o{orientation} centre");
    }

    // ---- Resize: Fit (decision A) ----

    [Theory]
    [InlineData(60, 0, 60, 40)]
    [InlineData(0, 40, 60, 40)]
    [InlineData(100, 40, 60, 40)]  // the tighter side wins
    [InlineData(60, 70, 60, 40)]
    public async Task Fit_shrinks_into_the_box_keeping_the_shape(int boxW, int boxH, int w, int h)
    {
        var (output, outcome) = await ToolRunner.RunAsync(new ResizeTool(), For(ImageFormat.Png), ImageFormat.Png, ResizeParameters.Fit(boxW, boxH));
        Assert.Null(outcome.Skipped);
        var img = Decode(output);
        Assert.Equal((w, h), (img.Width, img.Height));
    }

    [Theory]
    [InlineData(120, 80)]
    [InlineData(1000, 0)]
    [InlineData(0, 5000)]
    public async Task Fit_never_enlarges(int boxW, int boxH)
    {
        var (output, outcome) = await ToolRunner.RunAsync(new ResizeTool(), For(ImageFormat.Png), ImageFormat.Png, ResizeParameters.Fit(boxW, boxH));
        Assert.Equal(ToolSkip.AlreadySmallEnough, outcome.Skipped);
        Assert.Empty(output);
    }

    [Fact]
    public async Task Fit_uses_the_upright_shape_of_a_sideways_photo()
    {
        // Orientation 6 shows 120 × 80 (stored 80 × 120): fitting 60 wide gives 60 × 40.
        var (output, _) = await ToolRunner.RunAsync(new ResizeTool(), OrientationTests.Fixture(6, ImageFormat.Jpeg), ImageFormat.Jpeg, ResizeParameters.Fit(60, 0));
        var img = Decode(output);
        Assert.Equal((60, 40), (img.Width, img.Height));
    }

    // ---- Crop on a multi-page TIFF (decision C) ----

    [Fact]
    public async Task A_crop_is_applied_to_every_page_of_a_tiff()
    {
        var (output, _) = await ToolRunner.RunAsync(new CropTool(), BehaviourTests.MultiPageTiff(3), ImageFormat.Tiff, CropParameters.Rectangle(0, 0, 60, 40));
        var img = Image.NewFromBuffer(output, "n=-1");
        Assert.Equal(3, img.Get("n-pages") is int n ? n : 1);
        Assert.Equal(60, img.Width);
    }

    [Fact]
    public async Task A_crop_that_does_not_fit_a_smaller_page_fails_clearly()
    {
        // Pages of different sizes: libvips can't write those in one TIFF, so it makes each page and
        // Magick.NET only joins them (the security policy rightly blocks its colour-fill coder).
        using var pages = new MagickImageCollection
        {
            new MagickImage(Quadrants(false).TiffsaveBuffer(), MagickFormat.Tiff),
            new MagickImage(Image.Black(40, 30, bands: 3).Copy(interpretation: Enums.Interpretation.Srgb).TiffsaveBuffer(), MagickFormat.Tiff),
        };
        var tiff = pages.ToByteArray(MagickFormat.Tiff);
        Assert.Equal(ConversionErrorCode.CropOutsideImage, await ToolRunner.FailureAsync(new CropTool(), tiff, ImageFormat.Tiff, CropParameters.Rectangle(10, 10, 60, 40)));
    }
}

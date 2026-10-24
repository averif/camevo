using NetVips;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Tools;
using WheelConvt.Engines.Images.Tools;
using static WheelConvt.Engines.Images.Tests.Fixtures;

namespace WheelConvt.Engines.Images.Tests;

/// <summary>Phase 2 T3: Crop and Compress (PHASE2_PLAN.md section 5), checked with libvips.</summary>
public partial class ToolEngineTests
{
    // ---------- Crop ----------

    public static TheoryData<ImageFormat, int, int, int, int> AspectCases()
    {
        var data = new TheoryData<ImageFormat, int, int, int, int>();
        foreach (var f in RasterFixtures)
        {
            data.Add(f, 1, 1, 80, 80);     // 120×80 → centred 80×80
            data.Add(f, 16, 9, 120, 68);   // wider than 3:2: full width, height 67.5 rounded up
            data.Add(f, 9, 16, 45, 80);    // portrait from landscape: full height
            data.Add(f, 4, 3, 107, 80);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(AspectCases))]
    public async Task Crop_to_an_aspect_keeps_the_largest_centred_area(ImageFormat from, int aw, int ah, int ew, int eh)
    {
        var (output, outcome) = await ToolRunner.RunAsync(Crop, For(from), from, CropParameters.Aspect(aw, ah));
        Assert.Null(outcome.Skipped);
        var img = Decode(output);
        Assert.Equal((ew, eh), (img.Width, img.Height));

        // A centred crop keeps the quadrant layout (each sample point stays inside its quadrant).
        AssertQuadrants(img, Identity, TransparentCorner(from), $"crop {aw}:{ah} {from}");
        Assert.True(!img.Contains("orientation") || (int)img.Get("orientation") == 1);
    }

    [Theory]
    [InlineData(ImageFormat.Jpeg)]
    [InlineData(ImageFormat.Png)]
    [InlineData(ImageFormat.WebP)]
    [InlineData(ImageFormat.Tiff)]
    [InlineData(ImageFormat.Avif)]
    [InlineData(ImageFormat.Bmp)]
    public async Task Crop_to_a_rectangle_keeps_exactly_that_area(ImageFormat from)
    {
        // The top-right quadrant only: everything in the output is green.
        var (output, _) = await ToolRunner.RunAsync(Crop, For(from), from, CropParameters.Rectangle(W / 2, 0, W / 2, H / 2));
        var img = Decode(output);
        Assert.Equal((W / 2, H / 2), (img.Width, img.Height));
        foreach (var (x, y) in new[] { (5, 5), (W / 4, H / 4), ((W / 2) - 6, (H / 2) - 6) })
        {
            AssertColor(TopRight, Sample(img, x, y), 35, $"{from} at {x},{y}");
        }
    }

    /// <summary>The rectangle is in upright coordinates (what the user sees), for every EXIF orientation.</summary>
    [Theory]
    [MemberData(nameof(OrientationCases))]
    public async Task Crop_rectangle_is_in_upright_coordinates(int orientation, ImageFormat from, bool withXmp)
    {
        var input = OrientationTests.Fixture(orientation, from, withXmp, xmpElementForm: orientation % 2 == 0);
        var (output, _) = await ToolRunner.RunAsync(Crop, input, from, CropParameters.Rectangle(0, 0, W / 2, H / 2));
        var img = Decode(output);
        Assert.Equal((W / 2, H / 2), (img.Width, img.Height));
        AssertColor(TopLeft, Sample(img, W / 4, H / 4), 35, $"o{orientation} {from}: the upright top-left (red) quadrant");
        AssertNoRotationRecord(img, $"o{orientation} {from}");
    }

    [Fact]
    public async Task Crop_rectangle_outside_the_image_is_refused()
    {
        Assert.Equal(ConversionErrorCode.InvalidToolSettings, await ToolRunner.FailureAsync(Crop, For(ImageFormat.Png), ImageFormat.Png, CropParameters.Rectangle(W - 10, 0, 11, 10)));
        Assert.Equal(ConversionErrorCode.InvalidToolSettings, await ToolRunner.FailureAsync(Crop, For(ImageFormat.Png), ImageFormat.Png, CropParameters.Rectangle(0, H, 10, 1)));
    }

    [Fact]
    public async Task An_image_already_that_shape_is_skipped_without_writing()
    {
        var square = Quadrants(false).Crop(0, 0, H, H).PngsaveBuffer();
        var (output, outcome) = await ToolRunner.RunAsync(Crop, square, ImageFormat.Png, CropParameters.Aspect(1, 1));
        Assert.Equal(ToolSkip.NothingToCrop, outcome.Skipped);
        Assert.Empty(output);
    }

    [Fact]
    public async Task Crop_applies_to_every_page_of_a_multi_page_tiff()
    {
        var (output, _) = await ToolRunner.RunAsync(Crop, BehaviourTests.MultiPageTiff(3), ImageFormat.Tiff, CropParameters.Rectangle(0, H / 2, W / 2, H / 2));
        Assert.Equal(3, (int)Image.NewFromBuffer(output).Get("n-pages"));
        for (var page = 0; page < 3; page++)
        {
            var img = Image.NewFromBuffer(output, kwargs: new VOption { { "page", page } });
            Assert.Equal((W / 2, H / 2), (img.Width, img.Height));
            AssertColor(BottomLeft, Sample(img, W / 4, H / 4), 35, $"page {page}");
        }
    }

    /// <summary>Q5: a cropped JPEG keeps the source's quality.</summary>
    [Fact]
    public async Task Cropped_jpeg_keeps_the_source_quality()
    {
        var source = Image.Gaussnoise(400, 300, mean: 128, sigma: 40).Cast(Enums.BandFormat.Uchar).Bandjoin([Image.Black(400, 300) + 90, Image.Black(400, 300) + 160]).Cast(Enums.BandFormat.Uchar)
            .Copy(interpretation: Enums.Interpretation.Srgb).JpegsaveBuffer(q: 60);
        var (output, _) = await ToolRunner.RunAsync(Crop, source, ImageFormat.Jpeg, CropParameters.Aspect(1, 1));
        Assert.InRange(LuminanceTableSum(output), LuminanceTableSum(source) * 0.95, LuminanceTableSum(source) * 1.05);
    }

    [Fact]
    public void Crop_areas_follow_the_rules()
    {
        Assert.Equal((20, 0, 80u, 80u), CropTool.Area(120, 80, CropParameters.Aspect(1, 1)));
        Assert.Equal((0, 0, 120u, 80u), CropTool.Area(120, 80, CropParameters.Aspect(3, 2)));
        Assert.Equal((0, 6, 120u, 68u), CropTool.Area(120, 80, CropParameters.Aspect(16, 9)));
        Assert.Equal((0, 0, 1u, 1u), CropTool.Area(1, 1, CropParameters.Aspect(100, 1))); // never 0 pixels
        Assert.Equal((5, 6, 7u, 8u), CropTool.Area(120, 80, CropParameters.Rectangle(5, 6, 7, 8)));
    }

    // ---------- Compress ----------

    /// <summary>A photo-like image (noise over gradients): compresses like a real photo, unlike flat fixtures.</summary>
    private static Image Photo(int w = 400, int h = 300)
    {
        var xyz = Image.Xyz(w, h);
        var noise = Image.Gaussnoise(w, h, mean: 0, sigma: 18);
        return ((xyz[0] * (255.0 / w)) + noise).Bandjoin([(xyz[1] * (255.0 / h)) + noise, ((xyz[0] + xyz[1]) * (255.0 / (w + h))) + noise])
            .Cast(Enums.BandFormat.Uchar).Copy(interpretation: Enums.Interpretation.Srgb);
    }

    private static double MeanDifference(Image a, Image b) =>
        (a.Cast(Enums.BandFormat.Float) - b.Cast(Enums.BandFormat.Float)).Abs().Avg();

    [Fact]
    public async Task Jpeg_smaller_and_smallest_shrink_a_high_quality_photo_in_order()
    {
        var source = Photo().JpegsaveBuffer(q: 97);
        var (smaller, o1) = await ToolRunner.RunAsync(Compress, source, ImageFormat.Jpeg, CompressParameters.Level(CompressLevel.Smaller));
        var (smallest, o2) = await ToolRunner.RunAsync(Compress, source, ImageFormat.Jpeg, CompressParameters.Level(CompressLevel.Smallest));
        Assert.Null(o1.Skipped);
        Assert.Null(o2.Skipped);
        Assert.True(smaller.Length < source.Length, $"{smaller.Length} >= {source.Length}");
        Assert.True(smallest.Length < smaller.Length, $"{smallest.Length} >= {smaller.Length}");
        var img = Decode(smaller);
        Assert.Equal((400, 300), (img.Width, img.Height));
        Assert.True(MeanDifference(img, Decode(source)) < 8, "Smaller should still look like the source");
        Assert.InRange(LuminanceTableSum(smaller), LuminanceTableSum(Photo().JpegsaveBuffer(q: 80)) * 0.95, LuminanceTableSum(Photo().JpegsaveBuffer(q: 80)) * 1.05);
    }

    /// <summary>Q9: a result that isn't smaller is never written.</summary>
    [Fact]
    public async Task A_jpeg_that_compress_cannot_shrink_is_skipped_without_writing()
    {
        var source = Photo().JpegsaveBuffer(q: 50); // Smaller (80) would make it bigger
        var (output, outcome) = await ToolRunner.RunAsync(Compress, source, ImageFormat.Jpeg, CompressParameters.Level(CompressLevel.Smaller));
        Assert.Equal(ToolSkip.NotSmaller, outcome.Skipped);
        Assert.Empty(output);
    }

    [Fact]
    public async Task Jpeg_target_size_is_met()
    {
        var source = Photo(800, 600).JpegsaveBuffer(q: 97);
        const long target = 60 * 1024;
        Assert.True(source.Length > 2 * target, $"fixture too small: {source.Length}");
        var (output, outcome) = await ToolRunner.RunAsync(Compress, source, ImageFormat.Jpeg, CompressParameters.TargetSize(target));
        Assert.True(output.Length <= target, $"{output.Length} > {target}");
        Assert.DoesNotContain(ConversionNote.TargetSizeNotReached, outcome.Notes);
        Assert.Equal((800, 600), (Decode(output).Width, Decode(output).Height));
    }

    [Fact]
    public async Task An_unreachable_target_keeps_the_smallest_result_with_a_note()
    {
        // 6 MP of fine noise can't fit in 10 KB as a JPEG at any quality.
        var source = Image.Gaussnoise(3000, 2000, mean: 128, sigma: 60).Cast(Enums.BandFormat.Uchar).Bandjoin([Image.Gaussnoise(3000, 2000, mean: 128, sigma: 60), Image.Gaussnoise(3000, 2000, mean: 128, sigma: 60)])
            .Cast(Enums.BandFormat.Uchar).Copy(interpretation: Enums.Interpretation.Srgb).JpegsaveBuffer(q: 97);
        var (output, outcome) = await ToolRunner.RunAsync(Compress, source, ImageFormat.Jpeg, CompressParameters.TargetSize(CompressParameters.MinTargetBytes));
        Assert.Null(outcome.Skipped);
        Assert.True(output.Length < source.Length);
        Assert.Contains(ConversionNote.TargetSizeNotReached, outcome.Notes);
    }

    [Fact]
    public async Task Png_smaller_is_lossless_and_keeps_alpha()
    {
        var withAlpha = Photo().Bandjoin(Image.Black(400, 300) + 200).Cast(Enums.BandFormat.Uchar).Copy(interpretation: Enums.Interpretation.Srgb);
        var source = withAlpha.PngsaveBuffer(compression: 0); // uncompressed
        var (output, outcome) = await ToolRunner.RunAsync(Compress, source, ImageFormat.Png, CompressParameters.Level(CompressLevel.Smaller));
        Assert.Null(outcome.Skipped);
        Assert.True(output.Length < source.Length);
        var img = Decode(output);
        Assert.Equal(4, img.Bands);
        Assert.Equal(0, MeanDifference(img, Decode(source)));
    }

    [Fact]
    public async Task Png_smallest_uses_a_palette_and_keeps_transparency()
    {
        var source = For(ImageFormat.Png);
        var big = Photo().Bandjoin(Image.Black(400, 300) + 255).Cast(Enums.BandFormat.Uchar).Copy(interpretation: Enums.Interpretation.Srgb).PngsaveBuffer();
        var (output, outcome) = await ToolRunner.RunAsync(Compress, big, ImageFormat.Png, CompressParameters.Level(CompressLevel.Smallest));
        Assert.Null(outcome.Skipped);
        Assert.True(output.Length < big.Length, $"{output.Length} >= {big.Length}");
        var loaded = Image.NewFromBuffer(output);
        Assert.Equal(8, (int)loaded.Get("bits-per-sample"));
        Assert.True(loaded.Contains("palette") || loaded.Contains("palette-bit-depth"), "expected a palette PNG");

        var (quadrants, o) = await ToolRunner.RunAsync(Compress, source, ImageFormat.Png, CompressParameters.Level(CompressLevel.Smallest));
        if (o.Skipped is null)
        {
            AssertQuadrants(Decode(quadrants), Identity, transparentCorner: true, "palette png");
        }
    }

    [Fact]
    public async Task A_lossless_webp_stays_lossless_at_smaller_and_turns_lossy_at_smallest()
    {
        var source = Photo().WebpsaveBuffer(lossless: true, effort: 0); // fast, bigger lossless
        Assert.True(CompressTool.IsLosslessWebP(source));
        var (smaller, o1) = await ToolRunner.RunAsync(Compress, source, ImageFormat.WebP, CompressParameters.Level(CompressLevel.Smaller));
        Assert.Null(o1.Skipped);
        Assert.True(CompressTool.IsLosslessWebP(smaller), "Smaller must keep a lossless WebP lossless");
        Assert.Equal(0, MeanDifference(Decode(smaller), Decode(source)));

        var (smallest, o2) = await ToolRunner.RunAsync(Compress, source, ImageFormat.WebP, CompressParameters.Level(CompressLevel.Smallest));
        Assert.Null(o2.Skipped);
        Assert.False(CompressTool.IsLosslessWebP(smallest));
        Assert.True(smallest.Length < smaller.Length);
    }

    [Fact]
    public async Task Webp_target_size_is_met_by_searching_the_quality()
    {
        var source = Photo(800, 600).WebpsaveBuffer(q: 95);
        const long target = 40 * 1024;
        Assert.True(source.Length > 2 * target, $"fixture too small: {source.Length}");
        var (output, outcome) = await ToolRunner.RunAsync(Compress, source, ImageFormat.WebP, CompressParameters.TargetSize(target));
        Assert.True(output.Length <= target, $"{output.Length} > {target}");
        Assert.DoesNotContain(ConversionNote.TargetSizeNotReached, outcome.Notes);
    }

    [Fact]
    public async Task Avif_smaller_shrinks_a_high_quality_avif()
    {
        var source = Photo().HeifsaveBuffer(q: 95, compression: Enums.ForeignHeifCompression.Av1);
        var (output, outcome) = await ToolRunner.RunAsync(Compress, source, ImageFormat.Avif, CompressParameters.Level(CompressLevel.Smaller));
        Assert.Null(outcome.Skipped);
        Assert.True(output.Length < source.Length);
        Assert.Equal(ImageFormat.Avif, FormatDetector.Detect(output).Format);
        Assert.Equal((400, 300), (Decode(output).Width, Decode(output).Height));
    }

    [Fact]
    public async Task Tiff_is_compressed_losslessly_on_every_page()
    {
        var page = Photo(200, 150);
        var source = Image.Arrayjoin([page, page, page], across: 1).Mutate(m => m.Set(GValue.GIntType, "page-height", 150)).TiffsaveBuffer(); // uncompressed
        var (output, outcome) = await ToolRunner.RunAsync(Compress, source, ImageFormat.Tiff, CompressParameters.Level(CompressLevel.Smallest));
        Assert.Null(outcome.Skipped);
        Assert.True(output.Length < source.Length);
        Assert.Equal(3, (int)Image.NewFromBuffer(output).Get("n-pages"));
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(0, MeanDifference(Image.NewFromBuffer(output, kwargs: new VOption { { "page", i } }), page));
        }
    }

    [Fact]
    public async Task Bmp_is_compressed_to_a_lossless_png_with_a_note()
    {
        var photo = Photo(); // random noise: build it once
        var source = Bmp24(photo);
        var (output, outcome) = await ToolRunner.RunAsync(Compress, source, ImageFormat.Bmp, CompressParameters.Level(CompressLevel.Smaller));
        Assert.Equal(ImageFormat.Png, FormatDetector.Detect(output).Format);
        Assert.Contains(ConversionNote.OutputFormatChanged, outcome.Notes);
        Assert.Equal(0, MeanDifference(Decode(output).ExtractBand(0, n: 3), photo));
    }

    [Theory]
    [InlineData(ImageFormat.Png)]
    [InlineData(ImageFormat.Tiff)]
    [InlineData(ImageFormat.Bmp)]
    public async Task Lossless_outputs_have_no_target_size(ImageFormat from) =>
        Assert.Equal(ConversionErrorCode.InvalidToolSettings, await ToolRunner.FailureAsync(Compress, For(from), from, CompressParameters.TargetSize(50_000)));

    [Fact]
    public void Quality_search_returns_the_best_fit_within_the_encode_budget()
    {
        var calls = 0;
        byte[] Fake(uint q)
        {
            calls++;
            return new byte[q * 100]; // size grows with quality
        }

        Assert.Equal(5000, CompressTool.Search(Fake, 5000).Length); // q 50 exactly
        Assert.True(calls <= CompressTool.MaxTargetEncodes);
        calls = 0;
        Assert.Equal(100, CompressTool.Search(Fake, 10).Length); // nothing fits: smallest tried (q 1)
        Assert.True(calls <= CompressTool.MaxTargetEncodes);
    }

    [Fact]
    public void Webp_chunk_reader_survives_damaged_sizes()
    {
        var damaged = "RIFF"u8.ToArray().Concat(new byte[4]).Concat("WEBP"u8.ToArray()).Concat("VP8X"u8.ToArray()).Concat(new byte[] { 0xFF, 0xFF, 0xFF, 0xFF }).ToArray();
        Assert.False(CompressTool.IsLosslessWebP(damaged));
        Assert.False(CompressTool.IsLosslessWebP("RIFF"u8.ToArray()));
    }
}

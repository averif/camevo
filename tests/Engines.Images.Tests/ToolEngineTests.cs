using System.Diagnostics;
using ImageMagick;
using NetVips;
using WheelConvt.Core;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Tools;
using WheelConvt.Engines.Images.Tools;
using static WheelConvt.Engines.Images.Tests.Fixtures;

namespace WheelConvt.Engines.Images.Tests;

internal static class ToolRunner
{
    public static async Task<(byte[] Output, ConversionOutcome Outcome)> RunAsync(IImageTool tool, byte[] input, ImageFormat from, ToolParameters parameters, ConversionOptions? options = null)
    {
        // Forward-only streams, like the worker's pipes.
        using var source = new ForwardOnlyStream(new MemoryStream(input, writable: false));
        using var buffer = new MemoryStream();
        using var output = new ForwardOnlyStream(buffer);
        var outcome = await tool.RunAsync(
            new ToolRequest([new ToolInput(source, from)], parameters, options ?? ConversionOptions.Default, output),
            new Progress<ConversionProgress>(),
            CancellationToken.None);
        return (buffer.ToArray(), outcome);
    }

    /// <summary>Several inputs (Combine), each as a forward-only stream.</summary>
    public static async Task<(byte[] Output, ConversionOutcome Outcome)> RunManyAsync(IImageTool tool, IReadOnlyList<(byte[] Bytes, ImageFormat Format)> inputs, ToolParameters parameters, ConversionOptions? options = null)
    {
        var streams = inputs.Select(i => new ForwardOnlyStream(new MemoryStream(i.Bytes, writable: false))).ToList();
        try
        {
            using var buffer = new MemoryStream();
            using var output = new ForwardOnlyStream(buffer);
            var outcome = await tool.RunAsync(
                new ToolRequest([.. inputs.Select((i, n) => new ToolInput(streams[n], i.Format))], parameters, options ?? ConversionOptions.Default, output),
                new Progress<ConversionProgress>(),
                CancellationToken.None);
            return (buffer.ToArray(), outcome);
        }
        finally
        {
            streams.ForEach(s => s.Dispose());
        }
    }

    public static async Task<ConversionErrorCode> FailureAsync(IImageTool tool, byte[] input, ImageFormat from, ToolParameters parameters)
    {
        var ex = await Assert.ThrowsAsync<ConversionException>(() => RunAsync(tool, input, from, parameters));
        return ex.Code;
    }
}

/// <summary>
/// Phase 2 T2: Rotate/Flip and Resize (PHASE2_PLAN.md sections 3 and 5). Outputs are checked with
/// libvips, independent of ImageMagick: size, where each coloured quadrant ends up, alpha, orientation
/// records, GPS, colour profile, multi-page TIFF, JPEG quality, EXIF thumbnail and limits.
/// </summary>
public partial class ToolEngineTests
{
    private static readonly RotateFlipTool Rotate = new();
    private static readonly ResizeTool Resize = new();
    private static readonly CropTool Crop = new();
    private static readonly CompressTool Compress = new();
    private static readonly StripMetadataTool Strip = new();

    /// <summary>Every tool with settings that change the test fixtures (for the cross-tool rules).</summary>
    private static readonly (IImageTool Tool, ToolParameters Parameters)[] AllTools =
    [
        (Rotate, new RotateFlipParameters(RotateFlip.Rotate180)),
        (Resize, ResizeParameters.Percent(50)),
        (Crop, CropParameters.Aspect(1, 1)),
        (Compress, CompressParameters.Level(CompressLevel.Smallest)),
        (Strip, new StripMetadataParameters()),
    ];

    private enum Q
    {
        TopLeft,
        TopRight,
        BottomLeft,
        BottomRight,
    }

    /// <summary>For each output quadrant (TL, TR, BL, BR), the source quadrant that lands there.</summary>
    private static Q[] Map(RotateFlip t) => t switch
    {
        RotateFlip.Rotate90Clockwise => [Q.BottomLeft, Q.TopLeft, Q.BottomRight, Q.TopRight],
        RotateFlip.Rotate90CounterClockwise => [Q.TopRight, Q.BottomRight, Q.TopLeft, Q.BottomLeft],
        RotateFlip.Rotate180 => [Q.BottomRight, Q.BottomLeft, Q.TopRight, Q.TopLeft],
        RotateFlip.FlipHorizontal => [Q.TopRight, Q.TopLeft, Q.BottomRight, Q.BottomLeft],
        RotateFlip.FlipVertical => [Q.BottomLeft, Q.BottomRight, Q.TopLeft, Q.TopRight],
        _ => throw new ArgumentOutOfRangeException(nameof(t)),
    };

    private static readonly Q[] Identity = [Q.TopLeft, Q.TopRight, Q.BottomLeft, Q.BottomRight];

    private static (byte R, byte G, byte B) ColorOf(Q q) => q switch
    {
        Q.TopLeft => TopLeft,
        Q.TopRight => TopRight,
        Q.BottomLeft => BottomLeft,
        _ => BottomRight,
    };

    /// <summary>The bottom-right quadrant is transparent in the alpha fixtures and in the SVG.</summary>
    private static bool TransparentCorner(ImageFormat source) => HasAlpha(source);

    private static void AssertQuadrants(Image img, Q[] map, bool transparentCorner, string where)
    {
        var w = img.Width;
        var h = img.Height;
        (int X, int Y)[] at = [(w / 4, h / 4), (3 * w / 4, h / 4), (w / 4, 3 * h / 4), (3 * w / 4, 3 * h / 4)];
        for (var i = 0; i < 4; i++)
        {
            var sample = Sample(img, at[i].X, at[i].Y);
            if (map[i] == Q.BottomRight && transparentCorner)
            {
                Assert.True(img.HasAlpha(), $"{where}: alpha channel lost");
                Assert.True(sample[^1] < 20, $"{where}: quadrant {i} should be transparent, alpha {sample[^1]:F0}");
                continue;
            }

            AssertColor(ColorOf(map[i]), sample, 35, $"{where} quadrant {i}");
            if (img.HasAlpha())
            {
                Assert.True(sample[^1] > 235, $"{where}: quadrant {i} should be opaque");
            }
        }
    }

    private static void AssertNoRotationRecord(Image img, string where)
    {
        var tag = img.Contains("orientation") ? (int)img.Get("orientation") : 1;
        Assert.True(tag == 1, $"{where}: output still says orientation {tag}");
        if (img.Contains("xmp-data"))
        {
            var xmp = System.Text.Encoding.UTF8.GetString((byte[])img.Get("xmp-data"));
            Assert.False(System.Text.RegularExpressions.Regex.IsMatch(xmp, @"Orientation(=""|>)\s*[2-8]"), $"{where}: XMP still rotates: {xmp}");
        }
    }

    private static readonly ImageFormat[] RasterFixtures = [ImageFormat.Jpeg, ImageFormat.Png, ImageFormat.WebP, ImageFormat.Tiff, ImageFormat.Avif, ImageFormat.Bmp];

    public static TheoryData<RotateFlip, ImageFormat> RotateCases()
    {
        var data = new TheoryData<RotateFlip, ImageFormat>();
        foreach (var t in Enum.GetValues<RotateFlip>())
        {
            foreach (var f in RasterFixtures.Append(ImageFormat.Svg))
            {
                data.Add(t, f);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(RotateCases))]
    public async Task Rotate_and_flip_move_every_quadrant_and_keep_alpha(RotateFlip transform, ImageFormat from)
    {
        var (output, outcome) = await ToolRunner.RunAsync(Rotate, For(from), from, new RotateFlipParameters(transform));
        var expectedFormat = ToolOutput.FormatFor(ToolOutputRule.SameFormat, from);
        Assert.Equal(expectedFormat, FormatDetector.Detect(output).Format);
        Assert.Equal(expectedFormat != from, outcome.Notes.Contains(ConversionNote.OutputFormatChanged));

        var img = Decode(output);
        var (sw, sh) = from == ImageFormat.Svg ? (2048, 1365) : (W, H); // SVG renders at the 2048 px default
        var turned = transform is RotateFlip.Rotate90Clockwise or RotateFlip.Rotate90CounterClockwise;
        var (ew, eh) = turned ? (sh, sw) : (sw, sh);
        Assert.InRange(img.Width, ew - 1, ew + 1);
        Assert.InRange(img.Height, eh - 1, eh + 1);
        AssertQuadrants(img, Map(transform), TransparentCorner(from), $"{transform} {from}");
        AssertNoRotationRecord(img, $"{transform} {from}");
    }

    public static TheoryData<ImageFormat, string, int, int> ResizeCases()
    {
        var data = new TheoryData<ImageFormat, string, int, int>();
        foreach (var f in RasterFixtures)
        {
            data.Add(f, "50%", 60, 40);
            data.Add(f, "edge60", 60, 40);
            data.Add(f, "exact100x100", 100, 100);
            data.Add(f, "400%", 480, 320);
        }

        return data;
    }

    private static ResizeParameters Parse(string spec) => spec switch
    {
        "50%" => ResizeParameters.Percent(50),
        "25%" => ResizeParameters.Percent(25),
        "400%" => ResizeParameters.Percent(400),
        "edge60" => ResizeParameters.LongEdge(60),
        "exact100x100" => ResizeParameters.Exact(100, 100),
        _ => throw new ArgumentOutOfRangeException(nameof(spec)),
    };

    [Theory]
    [MemberData(nameof(ResizeCases))]
    public async Task Resize_produces_the_exact_size_with_quadrants_and_alpha_in_place(ImageFormat from, string spec, int ew, int eh)
    {
        var (output, _) = await ToolRunner.RunAsync(Resize, For(from), from, Parse(spec));
        var img = Decode(output);
        Assert.Equal(ew, img.Width);
        Assert.Equal(eh, img.Height);
        AssertQuadrants(img, Identity, TransparentCorner(from), $"resize {spec} {from}");
    }

    public static TheoryData<int, ImageFormat, bool> OrientationCases()
    {
        var data = new TheoryData<int, ImageFormat, bool>();
        foreach (var o in Enumerable.Range(1, 8))
        {
            foreach (var f in new[] { ImageFormat.Jpeg, ImageFormat.Tiff, ImageFormat.WebP })
            {
                data.Add(o, f, false);
                data.Add(o, f, true);
            }
        }

        return data;
    }

    /// <summary>EXIF (and XMP) orientation is applied before the tool: the user rotates and resizes what
    /// they see, and the output carries no rotation a viewer would apply again.</summary>
    [Theory]
    [MemberData(nameof(OrientationCases))]
    public async Task Orientation_is_applied_before_the_tool(int orientation, ImageFormat from, bool withXmp)
    {
        var input = OrientationTests.Fixture(orientation, from, withXmp, xmpElementForm: orientation % 2 == 0);

        var (rotated, _) = await ToolRunner.RunAsync(Rotate, input, from, new RotateFlipParameters(RotateFlip.Rotate90Clockwise));
        var r = Decode(rotated);
        Assert.Equal((H, W), (r.Width, r.Height));
        AssertQuadrants(r, Map(RotateFlip.Rotate90Clockwise), false, $"rotate o{orientation} {from} xmp={withXmp}");
        AssertNoRotationRecord(r, "rotate");

        var (resized, _) = await ToolRunner.RunAsync(Resize, input, from, ResizeParameters.Percent(50));
        var s = Decode(resized);
        Assert.Equal((W / 2, H / 2), (s.Width, s.Height));
        AssertQuadrants(s, Identity, false, $"resize o{orientation} {from} xmp={withXmp}");
        AssertNoRotationRecord(s, "resize");
    }

    [Fact]
    public async Task Multi_page_tiff_keeps_every_page_and_changes_each()
    {
        var tiff = BehaviourTests.MultiPageTiff(3);
        foreach (var (tool, parameters, w, h, map) in new (IImageTool, ToolParameters, int, int, Q[])[]
        {
            (Rotate, new RotateFlipParameters(RotateFlip.Rotate180), W, H, Map(RotateFlip.Rotate180)),
            (Resize, ResizeParameters.Percent(50), W / 2, H / 2, Identity),
        })
        {
            var (output, outcome) = await ToolRunner.RunAsync(tool, tiff, ImageFormat.Tiff, parameters);
            Assert.DoesNotContain(ConversionNote.FirstFrameOnly, outcome.Notes);
            var first = Image.NewFromBuffer(output);
            Assert.Equal(3, first.Contains("n-pages") ? (int)first.Get("n-pages") : 1);
            for (var page = 0; page < 3; page++)
            {
                var img = Image.NewFromBuffer(output, kwargs: new VOption { { "page", page } });
                Assert.Equal((w, h), (img.Width, img.Height));
                AssertQuadrants(img, map, false, $"{parameters} page {page}");
            }
        }
    }

    [Fact]
    public async Task Animated_webp_uses_the_first_frame_with_a_note()
    {
        var frame = Quadrants(false);
        var animated = Image.Arrayjoin([frame, frame.Rot180()], across: 1)
            .Mutate(m =>
            {
                m.Set(GValue.GIntType, "page-height", H);
                m.Set(GValue.ArrayIntType, "delay", new[] { 100, 100 });
            })
            .WebpsaveBuffer(lossless: true);
        Assert.Equal(2, (int)Image.NewFromBuffer(animated).Get("n-pages"));

        var (output, outcome) = await ToolRunner.RunAsync(Rotate, animated, ImageFormat.WebP, new RotateFlipParameters(RotateFlip.FlipHorizontal));
        Assert.Contains(ConversionNote.FirstFrameOnly, outcome.Notes);
        var img = Decode(output);
        Assert.False(img.Contains("n-pages") && (int)img.Get("n-pages") > 1, "output must be a single frame");
        AssertQuadrants(img, Map(RotateFlip.FlipHorizontal), false, "animated webp first frame");
    }

    /// <summary>GPS fixtures for every format a tool writes, built with Magick.NET (checked with libvips).</summary>
    private static byte[] WithGps(ImageFormat format)
    {
        if (format == ImageFormat.Jpeg)
        {
            return BehaviourTests.JpegWithGps();
        }

        if (format == ImageFormat.Tiff)
        {
            return TiffTags.WithGps(W, H, Quadrants(false).WriteToMemory<byte>()); // no library writes TIFF GPS
        }

        // Photo-like content, so Compress really writes a smaller file and the check means something.
        using var image = new MagickImage(Photo().PngsaveBuffer());
        var exif = new ExifProfile();
        exif.SetValue(ExifTag.Make, "TestCam");
        exif.SetValue(ExifTag.GPSLatitudeRef, "N");
        exif.SetValue(ExifTag.GPSLatitude, [new Rational(51, 1), new Rational(30, 1), new Rational(0, 1)]);
        exif.SetValue(ExifTag.GPSLongitudeRef, "W");
        exif.SetValue(ExifTag.GPSLongitude, [new Rational(0, 1), new Rational(7, 1), new Rational(0, 1)]);
        image.SetProfile(exif);
        return image.ToByteArray(ImageConverter.ToMagick(format));
    }

    // libvips doesn't expose a TIFF's EXIF/GPS directories, so TIFFs are checked with our own tag reader.
    private static bool AnyGps(byte[] bytes, ImageFormat format) =>
        format == ImageFormat.Tiff ? TiffTags.HasGps(bytes) : Decode(bytes).GetFields().Any(f => f.Contains("GPS", StringComparison.Ordinal));

    [Theory]
    [InlineData(ImageFormat.Jpeg)]
    [InlineData(ImageFormat.Png)]
    [InlineData(ImageFormat.WebP)]
    [InlineData(ImageFormat.Tiff)]
    [InlineData(ImageFormat.Avif)]
    public async Task Location_is_removed_by_default_in_every_format_and_kept_when_the_setting_is_off(ImageFormat format)
    {
        var source = WithGps(format);
        Assert.True(AnyGps(source, format), $"{format} fixture must contain GPS");
        foreach (var (tool, parameters) in AllTools)
        {
            var (output, outcome) = await ToolRunner.RunAsync(tool, source, format, parameters);
            Assert.True(outcome.Skipped is null, $"{tool.Declaration.Id} {format}: skipped ({outcome.Skipped}), so nothing was checked");
            Assert.False(AnyGps(output, format), $"{tool.Declaration.Id} {format}: GPS must be removed");

            var (kept, _) = await ToolRunner.RunAsync(tool, source, format, parameters, ConversionOptions.Default with { RemoveLocation = false });
            if (tool == Strip)
            {
                Assert.False(AnyGps(kept, format), $"Strip {format}: location goes even when the setting keeps it");
            }
            else if (format != ImageFormat.Tiff) // ImageMagick writes no EXIF into TIFF (K5)
            {
                Assert.True(AnyGps(kept, format), $"{tool.Declaration.Id} {format}: GPS kept when the setting is off");
            }
        }
    }

    [Fact]
    public async Task Other_exif_is_kept_and_its_pixel_size_follows_the_resize()
    {
        using var image = new MagickImage(For(ImageFormat.Jpeg));
        var exif = new ExifProfile();
        exif.SetValue(ExifTag.Make, "TestCam");
        exif.SetValue(ExifTag.PixelXDimension, new Number(W));
        exif.SetValue(ExifTag.PixelYDimension, new Number(H));
        image.SetProfile(exif);
        var source = image.ToByteArray(MagickFormat.Jpeg);

        var (output, _) = await ToolRunner.RunAsync(Resize, source, ImageFormat.Jpeg, ResizeParameters.Percent(50));
        var img = Decode(output);
        Assert.StartsWith("TestCam", img.Get("exif-ifd0-Make").ToString(), StringComparison.Ordinal);
        Assert.StartsWith("60 ", img.Get("exif-ifd2-PixelXDimension").ToString(), StringComparison.Ordinal);
        Assert.StartsWith("40 ", img.Get("exif-ifd2-PixelYDimension").ToString(), StringComparison.Ordinal);
    }

    /// <summary>A JPEG whose EXIF carries an embedded thumbnail (IFD1), written by hand.</summary>
    private static byte[] JpegWithExifThumbnail()
    {
        var thumb = Quadrants(false).Resize(0.2).JpegsaveBuffer(q: 80);
        using var tiff = new MemoryStream();
        using (var w = new BinaryWriter(tiff))
        {
            w.Write("II"u8.ToArray());
            w.Write((ushort)42);
            w.Write(8u);                 // IFD0 offset
            w.Write((ushort)1);          // IFD0: one entry
            w.Write((ushort)0x010F);     // Make
            w.Write((ushort)2);          // ASCII
            w.Write(4u);                 // count, inline
            w.Write("Cam"u8.ToArray());
            w.Write((byte)0);
            w.Write(26u);                // next IFD (IFD1) offset
            w.Write((ushort)2);          // IFD1: two entries
            w.Write((ushort)0x0201);     // JPEGInterchangeFormat
            w.Write((ushort)4);          // LONG
            w.Write(1u);
            w.Write(56u);                // thumbnail offset
            w.Write((ushort)0x0202);     // JPEGInterchangeFormatLength
            w.Write((ushort)4);
            w.Write(1u);
            w.Write((uint)thumb.Length);
            w.Write(0u);                 // no more IFDs
            w.Write(thumb);
        }

        var blob = "Exif"u8.ToArray().Concat(new byte[2]).Concat(tiff.ToArray()).ToArray();
        return Quadrants(false).Mutate(m => m.Set(GValue.BlobType, "exif-data", blob)).JpegsaveBuffer(q: 95);
    }

    [Fact]
    public async Task The_cameras_embedded_thumbnail_is_removed()
    {
        var source = JpegWithExifThumbnail();
        Assert.Contains(Decode(source).GetFields(), f => f.StartsWith("exif-ifd1-", StringComparison.Ordinal));
        foreach (var (tool, parameters) in AllTools)
        {
            var (output, outcome) = await ToolRunner.RunAsync(tool, source, ImageFormat.Jpeg, parameters);
            Assert.Null(outcome.Skipped);
            Assert.DoesNotContain(Decode(output).GetFields(), f => f.StartsWith("exif-ifd1-", StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task Display_p3_lands_in_srgb_and_keep_profile_keeps_it()
    {
        var p3 = Quadrants(false).IccTransform("p3", inputProfile: "srgb", embedded: false).PngsaveBuffer();
        var (output, _) = await ToolRunner.RunAsync(Rotate, p3, ImageFormat.Png, new RotateFlipParameters(RotateFlip.Rotate180));
        var img = Decode(output);
        Assert.False(img.Contains("icc-profile-data"), "output should be untagged sRGB");
        AssertColor(TopLeft, Sample(img, 3 * W / 4, 3 * H / 4), 4, "P3 red back in sRGB after 180");

        var (kept, _) = await ToolRunner.RunAsync(Rotate, p3, ImageFormat.Png, new RotateFlipParameters(RotateFlip.Rotate180), ConversionOptions.Default with { ColorHandling = ColorHandling.KeepOriginalProfile });
        Assert.True(Decode(kept).Contains("icc-profile-data"));
    }

    /// <summary>Sum of the first (luminance) JPEG quantisation table, read from the bytes directly.</summary>
    private static int LuminanceTableSum(byte[] jpeg)
    {
        for (var i = 2; i + 4 < jpeg.Length; i++)
        {
            if (jpeg[i] == 0xFF && jpeg[i + 1] == 0xDB)
            {
                var precision = jpeg[i + 4] >> 4;
                var sum = 0;
                for (var k = 0; k < 64; k++)
                {
                    sum += precision == 0 ? jpeg[i + 5 + k] : (jpeg[i + 5 + (2 * k)] << 8) | jpeg[i + 6 + (2 * k)];
                }

                return sum;
            }
        }

        throw new InvalidOperationException("no quantisation table");
    }

    /// <summary>Q5: a rotated JPEG is re-encoded at the source's own quality, not the 90 default (which
    /// would make a low-quality JPEG much bigger without making it look better).</summary>
    [Theory]
    [InlineData(50)]
    [InlineData(75)]
    [InlineData(95)]
    public async Task Jpeg_is_reencoded_at_the_source_quality(int quality)
    {
        var source = Image.Gaussnoise(400, 300, mean: 128, sigma: 40).Cast(Enums.BandFormat.Uchar).Bandjoin([Image.Black(400, 300) + 90, Image.Black(400, 300) + 160]).Cast(Enums.BandFormat.Uchar)
            .Copy(interpretation: Enums.Interpretation.Srgb).JpegsaveBuffer(q: quality);
        var (output, _) = await ToolRunner.RunAsync(Rotate, source, ImageFormat.Jpeg, new RotateFlipParameters(RotateFlip.Rotate90Clockwise));
        var expected = LuminanceTableSum(source);
        var actual = LuminanceTableSum(output);
        Assert.InRange(actual, expected * 0.95, expected * 1.05);
    }

    [Fact]
    public async Task Long_edge_never_upscales_and_skips_without_writing()
    {
        var (output, outcome) = await ToolRunner.RunAsync(Resize, For(ImageFormat.Png), ImageFormat.Png, ResizeParameters.LongEdge(1920));
        Assert.Equal(ToolSkip.AlreadySmallEnough, outcome.Skipped);
        Assert.Empty(output);
    }

    [Fact]
    public async Task More_than_4x_upscaling_is_refused_and_4x_is_allowed()
    {
        Assert.Equal(ConversionErrorCode.InvalidToolSettings, await ToolRunner.FailureAsync(Resize, For(ImageFormat.Png), ImageFormat.Png, ResizeParameters.Exact((W * 4) + 1, H)));
        var (output, _) = await ToolRunner.RunAsync(Resize, For(ImageFormat.Png), ImageFormat.Png, ResizeParameters.Exact(W * 4, H * 4));
        Assert.Equal((W * 4, H * 4), (Decode(output).Width, Decode(output).Height));
    }

    /// <summary>Plan section 3: the output size is checked from the header, before any pixels exist. The
    /// fixture declares 8000×8000 but holds almost no data, so decoding it would fail differently.</summary>
    [Fact]
    public async Task An_output_over_the_limits_is_refused_before_decoding()
    {
        var sw = Stopwatch.StartNew();
        Assert.Equal(ConversionErrorCode.TooLarge, await ToolRunner.FailureAsync(Resize, Hostile.PngBomb(8000, 8000), ImageFormat.Png, ResizeParameters.Percent(400)));
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(3), $"took {sw.Elapsed.TotalSeconds:F1}s");
    }

    /// <summary>Per-page limits aren't enough for multi-page TIFF: the total is capped too, from the header.</summary>
    [Fact]
    public async Task Multi_page_totals_over_the_cap_are_refused_before_decoding()
    {
        var page = Image.Black(1000, 1000).Cast(Enums.BandFormat.Uchar);
        var pages = Image.Arrayjoin(Enumerable.Repeat(page, 100).ToArray(), across: 1)
            .Mutate(m => m.Set(GValue.GIntType, "page-height", 1000))
            .TiffsaveBuffer(compression: Enums.ForeignTiffCompression.Deflate); // 100 MP in, tiny file

        var sw = Stopwatch.StartNew();
        Assert.Equal(ConversionErrorCode.TooLarge, await ToolRunner.FailureAsync(Resize, pages, ImageFormat.Tiff, ResizeParameters.Percent(400))); // 1.6 GP out
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5), $"took {sw.Elapsed.TotalSeconds:F1}s");

        var (ok, _) = await ToolRunner.RunAsync(Resize, pages, ImageFormat.Tiff, ResizeParameters.Percent(25)); // fine: 6 MP out
        Assert.Equal(100, (int)Image.NewFromBuffer(ok).Get("n-pages"));
    }

    [Fact]
    public async Task Svg_rendered_at_a_huge_long_edge_fails_as_too_large()
    {
        var sw = Stopwatch.StartNew();
        Assert.Equal(ConversionErrorCode.TooLarge, await ToolRunner.FailureAsync(Resize, For(ImageFormat.Svg), ImageFormat.Svg, ResizeParameters.LongEdge(30_000)));
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(10), $"took {sw.Elapsed.TotalSeconds:F1}s");
    }

    [Fact]
    public void Target_sizes_follow_the_rules()
    {
        var limits = ConversionLimits.Default;
        Assert.Equal((1920u, 1440u), ResizeTool.TargetSize(4000, 3000, ResizeParameters.LongEdge(1920), limits));
        Assert.Equal((1440u, 1920u), ResizeTool.TargetSize(3000, 4000, ResizeParameters.LongEdge(1920), limits));
        Assert.Null(ResizeTool.TargetSize(1920, 1080, ResizeParameters.LongEdge(1920), limits));
        Assert.Equal((1u, 1u), ResizeTool.TargetSize(1, 1, ResizeParameters.Percent(25), limits)); // never 0
        Assert.Equal((800u, 600u), ResizeTool.TargetSize(4000, 3000, ResizeParameters.Exact(800, 600), limits));
        Assert.Throws<ConversionException>(() => ResizeTool.TargetSize(20_000, 20_000, ResizeParameters.Percent(150), limits));
    }

    [Fact]
    public void Jpeg_size_hint_is_in_stored_orientation_and_only_for_big_reductions()
    {
        var landscape = new ImageConverter.HeaderFrame(4000, 3000, OrientationType.TopLeft);
        Assert.Equal((1000u, 750u), Size(ResizeTool.JpegSizeHint(landscape, (1000, 750))));
        Assert.Null(ResizeTool.JpegSizeHint(landscape, (2500, 1875)));

        // Orientation 6: stored landscape, shown portrait. The upright target is swapped back.
        var rotated = new ImageConverter.HeaderFrame(4000, 3000, OrientationType.RightTop);
        Assert.Equal((1000u, 750u), Size(ResizeTool.JpegSizeHint(rotated, (750, 1000))));

        static (uint, uint) Size(MagickGeometry? g) => (g!.Width, g.Height);
    }

    /// <summary>The reduced-scale JPEG decode gives the same picture as a full decode (compared with
    /// libvips' own high-quality downscale), at exactly the requested size.</summary>
    [Fact]
    public async Task Reduced_scale_jpeg_decode_matches_a_full_quality_downscale()
    {
        var big = Image.Xyz(2000, 1500);
        var gradient = (big[0] / 2000.0 * 255).Bandjoin([big[1] / 1500.0 * 255, (big[0] + big[1]) / 3500.0 * 255]).Cast(Enums.BandFormat.Uchar)
            .Copy(interpretation: Enums.Interpretation.Srgb);
        var source = gradient.JpegsaveBuffer(q: 92);
        var (output, _) = await ToolRunner.RunAsync(Resize, source, ImageFormat.Jpeg, ResizeParameters.LongEdge(400));
        var img = Decode(output);
        Assert.Equal((400, 300), (img.Width, img.Height));
        var reference = Image.NewFromBuffer(source).Resize(0.2, kernel: Enums.Kernel.Lanczos3);
        var diff = (img.Cast(Enums.BandFormat.Float) - reference.Cast(Enums.BandFormat.Float)).Abs().Avg();
        Assert.True(diff < 4, $"mean difference {diff:F2}");
    }

    [Fact]
    public async Task Svg_long_edge_is_rendered_directly_at_that_size()
    {
        var (output, outcome) = await ToolRunner.RunAsync(Resize, For(ImageFormat.Svg), ImageFormat.Svg, ResizeParameters.LongEdge(4096));
        var img = Decode(output);
        Assert.Equal(4096, img.Width);
        Assert.InRange(img.Height, 2730, 2731);
        Assert.Contains(ConversionNote.OutputFormatChanged, outcome.Notes);
        AssertQuadrants(img, Identity, true, "svg 4096");
    }

    [Fact]
    public async Task Svg_external_references_are_never_loaded()
    {
        var svg = System.Text.Encoding.UTF8.GetBytes(Fixtures.Svg.Replace("</svg>", "<image href=\"http://example.invalid/x.png\" width=\"10\" height=\"10\"/></svg>", StringComparison.Ordinal));
        var (_, outcome) = await ToolRunner.RunAsync(Rotate, svg, ImageFormat.Svg, new RotateFlipParameters(RotateFlip.Rotate180));
        Assert.Contains(ConversionNote.ExternalContentSkipped, outcome.Notes);
    }

    [Fact]
    public async Task Wrong_or_invalid_settings_and_inputs_are_typed_errors()
    {
        var png = For(ImageFormat.Png);
        Assert.Equal(ConversionErrorCode.InvalidToolSettings, await ToolRunner.FailureAsync(Rotate, png, ImageFormat.Png, ResizeParameters.Percent(50)));
        Assert.Equal(ConversionErrorCode.InvalidToolSettings, await ToolRunner.FailureAsync(Resize, png, ImageFormat.Png, ResizeParameters.Percent(0)));
        Assert.Equal(ConversionErrorCode.InvalidToolSettings, await ToolRunner.FailureAsync(Rotate, png, ImageFormat.Png, new RotateFlipParameters((RotateFlip)99)));
        Assert.Equal(ConversionErrorCode.UnsupportedFormat, await ToolRunner.FailureAsync(Rotate, png, ImageFormat.Pdf, new RotateFlipParameters(RotateFlip.Rotate180)));

        using var a = new MemoryStream(png);
        using var b = new MemoryStream(png);
        var two = new ToolRequest([new ToolInput(a, ImageFormat.Png), new ToolInput(b, ImageFormat.Png)], new RotateFlipParameters(RotateFlip.Rotate180), ConversionOptions.Default, Stream.Null);
        var ex = await Assert.ThrowsAsync<ConversionException>(() => Rotate.RunAsync(two, new Progress<ConversionProgress>(), CancellationToken.None));
        Assert.Equal(ConversionErrorCode.InvalidToolSettings, ex.Code);
    }

    public static TheoryData<ImageFormat> HostileFormats()
    {
        var data = new TheoryData<ImageFormat>();
        foreach (var f in Hostile.FixtureFormats())
        {
            data.Add(f);
        }

        return data;
    }

    /// <summary>The Phase 1 hostile inputs through every tool, in process (the worker run is slice T5).</summary>
    [Theory]
    [MemberData(nameof(HostileFormats))]
    public async Task Hostile_inputs_fail_friendly_in_every_tool(ImageFormat f)
    {
        var valid = For(f);
        foreach (var (tool, parameters) in AllTools.Where(t => t.Tool.Declaration.Inputs.Contains(f)))
        {
            foreach (var (name, input) in new[] { ("zero", Array.Empty<byte>()), ("half", Hostile.Truncated(valid)), ("header", Hostile.Truncated(valid, 0.1)), ("garbage", Hostile.Garbage(valid)) })
            {
                var sw = Stopwatch.StartNew();
                var code = await ToolRunner.FailureAsync(tool, input, f, parameters);
                Assert.True(sw.Elapsed < TimeSpan.FromSeconds(10), $"{tool.Declaration.Id} {f} {name} took {sw.Elapsed.TotalSeconds:F1}s");
                Assert.Contains(code, new[] { ConversionErrorCode.Corrupt, ConversionErrorCode.Truncated, ConversionErrorCode.TooLarge });
                Assert.False(string.IsNullOrWhiteSpace(UserMessages.For(code)));
            }
        }
    }

    [Theory]
    [InlineData("png")]
    [InlineData("jpeg")]
    [InlineData("tiff")]
    [InlineData("tiff-pages")]
    public async Task Decompression_bombs_are_refused_by_every_tool(string kind)
    {
        var (input, format) = kind switch
        {
            "png" => (Hostile.PngBomb(100_000, 100_000), ImageFormat.Png),
            "jpeg" => (Hostile.JpegBomb(65_000, 65_000), ImageFormat.Jpeg),
            "tiff" => (Hostile.TiffBomb(100_000, 100_000), ImageFormat.Tiff),
            _ => (Hostile.TiffPageBomb(600), ImageFormat.Tiff),
        };
        foreach (var (tool, parameters) in AllTools)
        {
            var sw = Stopwatch.StartNew();
            Assert.Equal(ConversionErrorCode.TooLarge, await ToolRunner.FailureAsync(tool, input, format, parameters));
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(10), $"{tool.Declaration.Id} {kind} took {sw.Elapsed.TotalSeconds:F1}s");
        }
    }
}

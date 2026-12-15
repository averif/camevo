using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Wheel;

namespace WheelConvt.Core.Tests;

internal sealed class FakeConverter(string id, params ConversionPair[] pairs) : IConverter
{
    public string Id { get; } = id;

    public IReadOnlyList<ConversionPair> Pairs { get; } = pairs;

    public Task<ConversionOutcome> ConvertAsync(ConversionRequest request, IProgress<ConversionProgress> progress, CancellationToken cancellationToken) =>
        Task.FromResult(ConversionOutcome.Plain);
}

public class CapabilityMatrixTests
{
    [Fact]
    public void Duplicate_pair_across_converters_throws() =>
        Assert.Throws<InvalidOperationException>(() => CapabilityMatrix.Build(
        [
            new FakeConverter("a", new ConversionPair(ImageFormat.Png, ImageFormat.Jpeg)),
            new FakeConverter("b", new ConversionPair(ImageFormat.Png, ImageFormat.Jpeg)),
        ]));

    [Fact]
    public void Identity_pair_throws() =>
        Assert.Throws<InvalidOperationException>(() => CapabilityMatrix.Build(
            [new FakeConverter("a", new ConversionPair(ImageFormat.Png, ImageFormat.Png))]));

    [Fact]
    public void Disabled_pairs_are_counted_but_not_offered()
    {
        var c = new FakeConverter("a",
            new ConversionPair(ImageFormat.Png, ImageFormat.Jpeg),
            new ConversionPair(ImageFormat.Png, ImageFormat.Heic, PairStatus.DisabledPendingDecision, "x"));
        var m = CapabilityMatrix.Build([c]);
        Assert.Equal(2, m.Pairs.Count);
        Assert.Equal(1, m.EnabledCount);
        Assert.True(m.IsEnabled(ImageFormat.Png, ImageFormat.Jpeg));
        Assert.False(m.IsEnabled(ImageFormat.Png, ImageFormat.Heic));
        Assert.Null(m.ConverterFor(ImageFormat.Png, ImageFormat.Heic));
        Assert.Same(c, m.ConverterFor(ImageFormat.Png, ImageFormat.Jpeg));
    }

    [Fact]
    public void Outputs_follow_canonical_order()
    {
        var m = CapabilityMatrix.Build([new FakeConverter("a",
            new ConversionPair(ImageFormat.Png, ImageFormat.Pdf),
            new ConversionPair(ImageFormat.Png, ImageFormat.Avif),
            new ConversionPair(ImageFormat.Png, ImageFormat.Jpeg))]);
        Assert.Equal([ImageFormat.Jpeg, ImageFormat.Avif, ImageFormat.Pdf], m.Outputs);
    }

    [Fact]
    public void Matrix_document_lists_counts_and_disabled_reasons()
    {
        var m = CapabilityMatrix.Build([new FakeConverter("a",
            new ConversionPair(ImageFormat.Png, ImageFormat.Jpeg),
            new ConversionPair(ImageFormat.Png, ImageFormat.Heic, PairStatus.DisabledPendingDecision, "Licensing."))]);
        var doc = MatrixDocument.Render(m);
        Assert.Contains("**1 enabled** conversion pairs, 1 declared but disabled, 2 total.", doc, StringComparison.Ordinal);
        Assert.Contains("PNG→HEIC: Licensing.", doc, StringComparison.Ordinal);
        Assert.Contains("| **PNG** | ✓ | ○ |", doc, StringComparison.Ordinal);
    }
}

public class WheelModelTests
{
    private static readonly ImageFormat[] Ins = [ImageFormat.Jpeg, ImageFormat.Png, ImageFormat.WebP, ImageFormat.Heic, ImageFormat.Tiff, ImageFormat.Avif, ImageFormat.Svg, ImageFormat.Bmp];
    private static readonly ImageFormat[] Outs = [ImageFormat.Jpeg, ImageFormat.Png, ImageFormat.WebP, ImageFormat.Heic, ImageFormat.Tiff, ImageFormat.Avif, ImageFormat.Pdf];

    // Mirrors the real image matrix shape: everything to everything, HEIC output disabled.
    private static CapabilityMatrix ImageLike() => CapabilityMatrix.Build([new FakeConverter("img",
        [.. from i in Ins
            from o in Outs
            where i != o
            select o == ImageFormat.Heic
                ? new ConversionPair(i, o, PairStatus.DisabledPendingDecision, "x")
                : new ConversionPair(i, o)])]);

    private static SelectedFile File(ImageFormat f) => new($"C:\\x\\a.{f.Extension()}", false, DetectionResult.Of(f));

    private static List<ImageFormat> Targets(WheelModel w) => [.. w.Items.Select(i => i.Target!.Value)];

    [Fact]
    public void Audio_intersection_skips_identities_and_requires_a_shared_target()
    {
        var wav = new SelectedFile("a", false, DetectionResult.UnsupportedFormat("WAV"), new AudioSource(MediaHeader.Wav, false, 0));
        var mp3 = wav with { Audio = new AudioSource(MediaHeader.Mp3, false, 0) };
        var film = wav with { Audio = new AudioSource(MediaHeader.Mp4, true, 1) };
        var silent = film with { Audio = null, AudioUnavailable = true };
        var mixed = WheelModel.Build([wav, mp3, film, silent], ImageLike());
        var target = Assert.Single(mixed.Items);
        Assert.Equal(AudioFormat.Mp3, target.AudioTarget);
        Assert.Equal([0, 2], target.FileIndexes);
        Assert.Contains(new SkippedFile(1, SkipReason.AlreadyInTargetFormat), target.Skipped);
        Assert.Contains(new SkippedFile(3, SkipReason.UnsupportedFormat), target.Skipped);
        Assert.Equal(WheelMessage.NoCommonTarget, WheelModel.Build([wav, File(ImageFormat.Png)], ImageLike()).Message);
        Assert.Equal(WheelMessage.NoAudio, WheelModel.Build([silent], ImageLike()).Message);
        Assert.Equal(7, WheelModel.Build([wav, mp3], ImageLike()).Items.Count);
        Assert.Empty(WheelModel.Build([wav with { Audio = null }], ImageLike()).Items);
    }

    [Fact]
    public void Every_video_input_offers_exactly_its_declared_targets_and_only_audible_movies_offer_extraction()
    {
        foreach (var group in VideoConversion.Pairs.GroupBy(p => p.From))
        {
            var file = new SelectedFile("clip", false, DetectionResult.UnsupportedFormat("video"), Video: group.Key);
            var silent = WheelModel.Build([file], ImageLike());
            Assert.Equal(group.Select(p => p.To), silent.Items.Select(i => i.VideoTarget!.Value));
            Assert.All(silent.Items, item => Assert.Equal([0], item.FileIndexes));
            if (group.Key != MediaHeader.Gif)
            {
                var audible = file with { Audio = new AudioSource(group.Key, true, 1) };
                var mixed = WheelModel.Build([audible, file], ImageLike());
                var extraction = Assert.Single(mixed.Items, i => i.AudioTarget == AudioFormat.Mp3);
                Assert.Equal([0], extraction.FileIndexes);
                Assert.Equal(new SkippedFile(1, SkipReason.NoAudioTrack), Assert.Single(extraction.Skipped));
                Assert.Equal(silent.Items.Count + 1, mixed.Items.Count);
            }
        }
    }

    [Fact]
    public void Mixed_movies_skip_matching_containers_and_only_share_compatible_targets()
    {
        var mov = new SelectedFile("clip", false, DetectionResult.UnsupportedFormat("MOV"), Video: MediaHeader.QuickTime);
        var mp4 = mov with { Video = MediaHeader.Mp4 };
        var wave = mov with { Video = null, Audio = new AudioSource(MediaHeader.Wav, false, 0) };
        var mixed = WheelModel.Build([mov, mp4], ImageLike());
        var toMov = Assert.Single(mixed.Items, i => i.VideoTarget == VideoFormat.Mov);
        Assert.Equal([1], toMov.FileIndexes);
        Assert.Equal(new SkippedFile(0, SkipReason.AlreadyInTargetFormat), Assert.Single(toMov.Skipped));
        Assert.Equal([0, 1], Assert.Single(mixed.Items, i => i.VideoTarget == VideoFormat.Gif).FileIndexes);
        Assert.Equal(WheelMessage.NoCommonTarget, WheelModel.Build([mov, File(ImageFormat.Png)], ImageLike()).Message);
        Assert.Equal(AudioFormat.Mp3, Assert.Single(WheelModel.Build([mov, wave], ImageLike()).Items).AudioTarget);
    }

    [Fact]
    public void Single_png_offers_all_enabled_targets_except_itself_in_canonical_order()
    {
        var w = WheelModel.Build([File(ImageFormat.Png)], ImageLike());
        Assert.Equal(WheelMessage.None, w.Message);
        Assert.Equal([ImageFormat.Jpeg, ImageFormat.WebP, ImageFormat.Tiff, ImageFormat.Avif, ImageFormat.Pdf], Targets(w));
        Assert.All(w.Items, i => Assert.Equal([0], i.FileIndexes));
    }

    [Fact]
    public void Svg_input_offers_png_and_jpg()
    {
        var w = WheelModel.Build([File(ImageFormat.Svg)], ImageLike());
        Assert.Contains(ImageFormat.Png, Targets(w));
        Assert.Contains(ImageFormat.Jpeg, Targets(w));
        Assert.DoesNotContain(ImageFormat.Svg, Targets(w));
    }

    [Fact]
    public void Heic_output_is_never_offered() =>
        Assert.DoesNotContain(ImageFormat.Heic, Targets(WheelModel.Build([File(ImageFormat.Jpeg)], ImageLike())));

    [Fact]
    public void Mixed_jpg_and_png_offer_png_and_skip_the_file_already_png()
    {
        var w = WheelModel.Build([File(ImageFormat.Jpeg), File(ImageFormat.Png)], ImageLike());
        var png = Assert.Single(w.Items, i => i.Target == ImageFormat.Png);
        Assert.Equal([0], png.FileIndexes);
        Assert.Equal([new SkippedFile(1, SkipReason.AlreadyInTargetFormat)], png.Skipped);

        var webp = Assert.Single(w.Items, i => i.Target == ImageFormat.WebP);
        Assert.Equal([0, 1], webp.FileIndexes);
        Assert.Empty(webp.Skipped);
    }

    [Fact]
    public void Target_missing_for_one_file_is_hidden()
    {
        var m = CapabilityMatrix.Build([new FakeConverter("a",
            new ConversionPair(ImageFormat.Png, ImageFormat.Jpeg),
            new ConversionPair(ImageFormat.Png, ImageFormat.WebP),
            new ConversionPair(ImageFormat.Bmp, ImageFormat.Jpeg))]);
        var w = WheelModel.Build([File(ImageFormat.Png), File(ImageFormat.Bmp)], m);
        Assert.Equal([ImageFormat.Jpeg], Targets(w));
    }

    [Fact]
    public void Unsupported_files_are_skipped_but_rest_still_convert()
    {
        var files = new List<SelectedFile>
        {
            File(ImageFormat.Png),
            new("C:\\x\\doc.pdf", false, DetectionResult.UnsupportedFormat("PDF")),
            new("C:\\x\\zero.jpg", false, DetectionResult.Empty),
            new("C:\\x\\junk.png", false, DetectionResult.Unrecognized),
            new("C:\\x\\folder", true, DetectionResult.Unrecognized),
        };
        var w = WheelModel.Build(files, ImageLike());
        Assert.Equal(WheelMessage.None, w.Message);
        Assert.Equal(
            [new(1, SkipReason.UnsupportedFormat), new(2, SkipReason.EmptyFile), new(3, SkipReason.Unrecognized), new SkippedFile(4, SkipReason.Folder)],
            w.Unsupported);
        Assert.All(w.Items, i => Assert.Equal([0], i.FileIndexes));
        Assert.All(w.Items, i => Assert.Equal(4, i.Skipped.Count));
    }

    [Fact]
    public void Pdf_as_input_is_not_offered()
    {
        var w = WheelModel.Build([new("C:\\x\\a.pdf", false, DetectionResult.Of(ImageFormat.Pdf))], ImageLike());
        Assert.Empty(w.Items);
        Assert.Equal(WheelMessage.NoSupportedFiles, w.Message);
    }

    [Fact]
    public void Empty_drag_says_save_the_file_first()
    {
        var w = WheelModel.Build([], ImageLike());
        Assert.Empty(w.Items);
        Assert.Equal(WheelMessage.NoFilesInDrag, w.Message);
    }

    [Fact]
    public void Only_folders_says_folders_not_supported()
    {
        var w = WheelModel.Build([new("C:\\x\\a", true, DetectionResult.Unrecognized), new("C:\\x\\b", true, DetectionResult.Unrecognized)], ImageLike());
        Assert.Empty(w.Items);
        Assert.Equal(WheelMessage.FoldersNotSupported, w.Message);
    }

    [Fact]
    public void Folder_and_unsupported_file_says_no_supported_files()
    {
        var w = WheelModel.Build([new("C:\\x\\a", true, DetectionResult.Unrecognized), new("C:\\x\\b.gif", false, DetectionResult.UnsupportedFormat("GIF"))], ImageLike());
        Assert.Equal(WheelMessage.NoSupportedFiles, w.Message);
    }

    [Fact]
    public void Wheel_items_always_match_the_matrix()
    {
        var m = ImageLike();
        foreach (var f in Ins)
        {
            var w = WheelModel.Build([File(f)], m);
            var expected = m.Outputs.Where(o => o != f && m.IsEnabled(f, o)).ToList();
            Assert.Equal(expected, Targets(w));
        }
    }
}

public class WheelPlacementTests
{
    private static readonly PixelRect Screen = new(0, 0, 1920, 1040); // taskbar below

    [Fact]
    public void Center_of_screen_is_unchanged() =>
        Assert.Equal(new PixelPoint(960, 500), WheelPlacement.Clamp(new(960, 500), 150, Screen));

    [Theory]
    [InlineData(0, 0, 150, 150)]          // top-left corner
    [InlineData(1919, 0, 1770, 150)]      // top-right
    [InlineData(0, 1039, 150, 890)]       // bottom-left (above taskbar)
    [InlineData(1919, 1039, 1770, 890)]   // bottom-right
    [InlineData(10, 500, 150, 500)]       // left edge
    [InlineData(960, 1030, 960, 890)]     // bottom edge
    public void Corners_and_edges_keep_wheel_inside(int x, int y, int ex, int ey) =>
        Assert.Equal(new PixelPoint(ex, ey), WheelPlacement.Clamp(new(x, y), 150, Screen));

    [Fact]
    public void Monitor_with_negative_coordinates()
    {
        var left = new PixelRect(-2560, -200, 0, 1240);
        Assert.Equal(new PixelPoint(-150, -50), WheelPlacement.Clamp(new(-5, -190), 150, left));
    }

    [Fact]
    public void Work_area_smaller_than_wheel_centers_it()
    {
        var tiny = new PixelRect(100, 100, 300, 200);
        Assert.Equal(new PixelPoint(200, 150), WheelPlacement.Clamp(new(110, 110), 150, tiny));
    }

    [Fact]
    public void Result_is_always_inside_for_random_points()
    {
        var rng = new Random(7);
        for (var i = 0; i < 1000; i++)
        {
            var p = WheelPlacement.Clamp(new(rng.Next(-5000, 5000), rng.Next(-5000, 5000)), 150, Screen);
            Assert.InRange(p.X, 150, 1770);
            Assert.InRange(p.Y, 150, 890);
        }
    }
}

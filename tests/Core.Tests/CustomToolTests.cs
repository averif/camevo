using System.Text;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Pipeline;
using WheelConvt.Core.Tools;
using WheelConvt.Core.Wheel;

namespace WheelConvt.Core.Tests;

/// <summary>Phase 2 T9 (Core): Resize Fit mode, "Custom…" on the wheel, the crop selector's rectangle,
/// remembered custom values, and Combine in the user's order.</summary>
public sealed class CustomToolTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wcvt-custom", Guid.NewGuid().ToString("N"));

    public CustomToolTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    // ---- Resize: Fit (decision A) ----

    [Theory]
    [InlineData(1920, 1080, ToolParameterError.None)]
    [InlineData(1920, 0, ToolParameterError.None)]
    [InlineData(0, 1080, ToolParameterError.None)]
    [InlineData(0, 0, ToolParameterError.OutOfRange)]
    [InlineData(-1, 100, ToolParameterError.OutOfRange)]
    [InlineData(100, -1, ToolParameterError.OutOfRange)]
    [InlineData(30001, 0, ToolParameterError.TooLarge)]
    [InlineData(0, 30001, ToolParameterError.TooLarge)]
    public void Fit_needs_at_least_one_side_within_the_limits(int w, int h, ToolParameterError expected) =>
        Assert.Equal(expected, ResizeParameters.Fit(w, h).Validate());

    [Fact]
    public void Fit_has_its_own_labels_and_name_suffixes()
    {
        Assert.Equal("max 1920×1080", ToolLabels.For(ResizeParameters.Fit(1920, 1080)));
        Assert.Equal("800 px wide", ToolLabels.For(ResizeParameters.Fit(800, 0)));
        Assert.Equal("600 px high", ToolLabels.For(ResizeParameters.Fit(0, 600)));
        Assert.Equal(" (max 1920×1080)", ToolNaming.Suffix(ResizeParameters.Fit(1920, 1080)));
        Assert.Equal(" (800 px wide)", ToolNaming.Suffix(ResizeParameters.Fit(800, 0)));
        Assert.Equal(" (600 px high)", ToolNaming.Suffix(ResizeParameters.Fit(0, 600)));
    }

    [Fact]
    public void Fit_survives_the_worker_protocol_json() =>
        Assert.Equal(ResizeParameters.Fit(0, 600), System.Text.Json.JsonSerializer.Deserialize<ToolParameters>(System.Text.Json.JsonSerializer.Serialize<ToolParameters>(ResizeParameters.Fit(0, 600))));

    [Fact]
    public void The_crop_error_has_a_friendly_message() =>
        Assert.Equal("The selected area doesn't fit this image or one of its pages.", UserMessages.For(ConversionErrorCode.CropOutsideImage));

    // ---- "Custom…" on the wheel ----

    private static ToolWheelSession Session(params (int Presets, bool Custom)[] tools)
    {
        var ids = Enum.GetValues<ImageToolId>();
        var items = tools.Select((t, i) => new ToolWheelItem(
            ids[i],
            [0],
            [],
            [.. Enumerable.Range(0, t.Presets).Select(p => new ToolPreset($"t{i}p{p}", ToolCatalogTests.Params(ids[i], 0)))],
            $"t{i}p0",
            t.Custom)).ToList();
        var s = new ToolWheelSession();
        s.SetModel(new ToolWheelModel(items, WheelMessage.None, []));
        return s;
    }

    [Fact]
    public void Custom_is_the_last_choice_by_keyboard_and_applies_as_custom()
    {
        var s = Session((2, true), (5, false));
        s.Navigate(1);               // first tool
        s.Ring(outward: true);       // its default (choice 0)
        s.Navigate(1);
        s.Navigate(1);               // past the 2 presets: Custom
        Assert.Equal(2, s.HighlightedPreset);
        Assert.Null(s.HighlightedPresetValue);
        var choice = s.Apply()!;
        Assert.True(choice.Custom);
        Assert.Null(choice.Preset);
    }

    [Fact]
    public void Keyboard_wraps_through_custom_and_tools_without_custom_have_none()
    {
        var s = Session((2, true), (5, false));
        s.Navigate(1);
        s.Ring(outward: true);
        s.Navigate(3);               // 0 → 3 wraps over 3 choices to 0
        Assert.Equal(0, s.HighlightedPreset);
        s.Navigate(-1);              // back over the edge to Custom
        Assert.Equal(2, s.HighlightedPreset);

        var t = Session((2, true), (5, false));
        t.Navigate(1);
        t.Navigate(1);               // second tool, no Custom
        t.Ring(outward: true);
        t.Navigate(-1);
        Assert.Equal(4, t.HighlightedPreset); // wrapped to its last preset
        Assert.False(t.Apply()!.Custom);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    [InlineData(6)]
    public void Custom_is_reachable_by_pointer_on_the_fan(int presets)
    {
        var s = Session((presets, true), (3, true), (1, false));
        var layout = new ToolWheelLayout(3);
        void Move(double r, double a)
        {
            s.ApplyHit(layout.HitTest(r * Math.Sin(a), -r * Math.Cos(a), s.HighlightedTool, s.HighlightedItem?.ChoiceCount ?? 0));
        }

        for (var r = 20.0; r <= 124; r += 2)
        {
            Move(r, layout.ToolCenter(0));
        }

        var target = layout.PresetCenter(0, presets, presets + 1);
        var delta = Math.Atan2(Math.Sin(target - layout.ToolCenter(0)), Math.Cos(target - layout.ToolCenter(0)));
        for (var i = 1; i <= 60; i++)
        {
            Move(124, layout.ToolCenter(0) + (delta * i / 60));
            Assert.Equal(0, s.HighlightedTool);
        }

        Assert.Equal(presets, s.HighlightedPreset);
        Assert.True(s.Apply()!.Custom);
    }

    [Fact]
    public void Crop_custom_is_only_offered_for_a_single_file()
    {
        var catalog = ToolCatalog.Build(
        [
            ToolCatalogTests.Tool(ImageToolId.Crop, customSingleFileOnly: true) with { HasCustom = true },
            ToolCatalogTests.Tool(ImageToolId.Resize) with { HasCustom = true },
        ]);
        SelectedFile Png(int i) => new($@"C:\x\{i}.png", false, DetectionResult.Of(ImageFormat.Png));
        var one = ToolWheelModel.Build([Png(0)], catalog);
        var two = ToolWheelModel.Build([Png(0), Png(1)], catalog);
        Assert.True(one.Items.Single(i => i.Tool == ImageToolId.Crop).CustomAvailable);
        Assert.False(two.Items.Single(i => i.Tool == ImageToolId.Crop).CustomAvailable);
        Assert.True(two.Items.Single(i => i.Tool == ImageToolId.Resize).CustomAvailable);
    }

    // ---- The crop selector's rectangle (upright source pixels) ----

    [Fact]
    public void A_new_selection_is_the_whole_image()
    {
        var c = new CropSelection(4000, 3000);
        Assert.True(c.IsWholeImage);
        Assert.Equal(CropParameters.Rectangle(0, 0, 4000, 3000), c.ToParameters());
    }

    [Fact]
    public void Preview_coordinates_map_to_source_pixels_and_back()
    {
        // A 4000 × 3000 photo shown as a 1024 × 768 preview.
        Assert.Equal(2000, CropSelection.FromPreview(512, 1024, 4000), 6);
        Assert.Equal(3000, CropSelection.FromPreview(768, 768, 3000), 6);
        Assert.Equal(512, CropSelection.ToPreview(2000, 1024, 4000), 6);
        Assert.Equal(0, CropSelection.FromPreview(10, 0, 4000)); // a broken preview size never divides by 0
    }

    [Fact]
    public void Drawing_in_any_direction_gives_a_normalised_rectangle_inside_the_image()
    {
        var c = new CropSelection(400, 300);
        c.Draw(300, 250, 100, 50); // dragged up and left
        Assert.Equal((100, 50, 200, 200), (c.X, c.Y, c.Width, c.Height));
        c.Draw(350, 280, 900, -40); // pointer far outside: clamped to the image
        Assert.Equal((350, 0, 50, 280), (c.X, c.Y, c.Width, c.Height));
        c.Draw(10, 10, 10, 10);     // a click without a drag still leaves 1 × 1 pixel
        Assert.Equal((10, 10, 1, 1), (c.X, c.Y, c.Width, c.Height));
    }

    [Fact]
    public void An_aspect_lock_keeps_the_shape_and_shrinks_to_fit_the_room()
    {
        var c = new CropSelection(400, 300);
        c.SetAspect(new CropAspect(16, 9));
        Assert.Equal((0, 38, 400, 225), (c.X, c.Y, c.Width, c.Height)); // largest 16:9, centred
        c.Draw(300, 200, 400, 210);                                    // 100 wide, but only 100 of room down
        Assert.Equal((300, 200, 100, 56), (c.X, c.Y, c.Width, c.Height));
        c.Draw(390, 290, 0, 0);                                         // up-left from near the corner
        Assert.Equal(16.0 / 9, (double)c.Width / c.Height, 1);
        Assert.True(c.X >= 0 && c.Y >= 0 && c.X + c.Width <= 400 && c.Y + c.Height <= 300);
        c.SetAspect(null);
        c.Set(0, 0, 50, 70);
        Assert.Equal((50, 70), (c.Width, c.Height)); // unlocked again
    }

    [Fact]
    public void Typed_values_are_clamped_into_the_image()
    {
        var c = new CropSelection(400, 300);
        c.Set(390, 290, 100, 100); // would end outside: moved back in
        Assert.Equal((300, 200, 100, 100), (c.X, c.Y, c.Width, c.Height));
        c.Set(-50, -50, 0, 99999);
        Assert.Equal((0, 0, 1, 300), (c.X, c.Y, c.Width, c.Height));
        c.SetAspect(new CropAspect(1, 1));
        c.Set(10, 10, 350, 0); // the height follows the width, then the image height limits both
        Assert.Equal((300, 300), (c.Width, c.Height));
    }

    [Fact]
    public void A_typed_position_wins_over_the_old_size_and_a_typed_size_over_the_old_position()
    {
        // Typing Left = 2900 while the width is still 3000, then Width = 500 (the order people type in).
        var c = new CropSelection(3000, 4000);
        c.Set(2900, 0, 3000, 4000, keepPosition: true);
        Assert.Equal((2900, 0, 100, 4000), (c.X, c.Y, c.Width, c.Height)); // the size shrank to fit
        c.Set(2900, 200, 100, 4000, keepPosition: true);
        Assert.Equal((2900, 200, 100, 3800), (c.X, c.Y, c.Width, c.Height));
        c.Set(2900, 200, 500, 3800);
        Assert.Equal((2500, 200, 500, 3800), (c.X, c.Y, c.Width, c.Height)); // the position moved back
        c.Set(-5, 99999, 10, 10, keepPosition: true);
        Assert.Equal((0, 3999, 10, 1), (c.X, c.Y, c.Width, c.Height));       // still inside, at least 1 px
    }

    [Fact]
    public void A_typed_position_with_a_shape_lock_keeps_the_shape_from_that_corner()
    {
        var c = new CropSelection(400, 300);
        c.SetAspect(new CropAspect(1, 1));
        c.Set(350, 100, 300, 300, keepPosition: true);
        Assert.Equal((350, 100, 50, 50), (c.X, c.Y, c.Width, c.Height));
        c.Set(10, 250, 300, 300, keepPosition: true);
        Assert.Equal((10, 250, 50, 50), (c.X, c.Y, c.Width, c.Height));
    }

    [Fact]
    public void Arrow_keys_move_and_resize_without_leaving_the_image()
    {
        var c = new CropSelection(400, 300);
        c.Set(0, 0, 100, 100);
        c.MoveBy(-10, -10);
        Assert.Equal((0, 0), (c.X, c.Y));
        c.MoveBy(1000, 1000);
        Assert.Equal((300, 200), (c.X, c.Y));
        c.ResizeBy(10, 0); // would reach past the right edge: ignored
        Assert.Equal(100, c.Width);
        c.MoveBy(-100, 0);
        c.ResizeBy(10, -5);
        Assert.Equal((110, 95), (c.Width, c.Height));
        c.ResizeBy(-200, 0); // would go below 1 px: ignored
        Assert.Equal(110, c.Width);
        c.SetAspect(new CropAspect(2, 1));
        c.ResizeBy(0, 10);   // with a lock, height steps change the width too
        Assert.Equal(2.0, (double)c.Width / c.Height, 1);
    }

    [Fact]
    public void The_result_is_a_valid_rectangle_for_every_rotation_of_a_sideways_photo()
    {
        // The selector always works on the upright image, so a portrait photo stored sideways
        // (orientation 6: stored 4000 × 3000, shown 3000 × 4000) gets portrait coordinates.
        var c = new CropSelection(3000, 4000);
        c.Draw(CropSelection.FromPreview(100, 768, 3000), CropSelection.FromPreview(200, 1024, 4000), CropSelection.FromPreview(700, 768, 3000), CropSelection.FromPreview(1000, 1024, 4000));
        var p = c.ToParameters();
        Assert.Equal(ToolParameterError.None, p.Validate());
        Assert.True(p.X + p.Width <= 3000 && p.Y + p.Height <= 4000);
        Assert.Equal(new CropParameters(CropMode.Rectangle, 0, 0, 391, 781, 2344, 3125), p);
    }

    [Fact]
    public void Invalid_aspect_locks_are_refused() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new CropSelection(10, 10).SetAspect(new CropAspect(0, 1)));

    // ---- Remembered custom values (decision B) ----

    [Fact]
    public void Recent_values_round_trip_and_hold_numbers_only()
    {
        var store = new RecentToolValuesStore(Path.Combine(_dir, "recent-tools.json"));
        var values = new RecentToolValues(ResizeParameters.Fit(1920, 0), CompressParameters.TargetSize(500 * 1024), new CropAspect(16, 9), PdfPageSize.Letter);
        Assert.True(store.Save(values));
        Assert.Equal(values, store.Load());
        var json = File.ReadAllText(store.FilePath);
        Assert.DoesNotContain(":\\\\", json, StringComparison.Ordinal);
        Assert.DoesNotContain(_dir, json, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("[1,2,3]")]
    [InlineData("{\"Resize\":{\"Mode\":\"Percent\",\"Value\":99999,\"Width\":0,\"Height\":0}}")]
    [InlineData("{\"Compress\":{\"CompressionLevel\":\"Smaller\",\"TargetBytes\":1}}")]
    [InlineData("{\"CropAspect\":{\"Width\":0,\"Height\":-4}}")]
    [InlineData("{\"CombinePageSize\":\"Tabloid\"}")]
    [InlineData("{\"CombinePageSize\":77}")]
    [InlineData("{\"a\":{\"b\":{\"c\":{\"d\":{\"e\":{\"f\":{\"g\":{\"h\":{\"i\":{}}}}}}}}}}")]
    public void Broken_or_hostile_files_give_no_recent_values_never_a_crash(string content)
    {
        var path = Path.Combine(_dir, "recent-tools.json");
        File.WriteAllText(path, content);
        var loaded = new RecentToolValuesStore(path).Load();
        Assert.Null(loaded.Resize);
        Assert.Null(loaded.Compress);
        Assert.Null(loaded.CropAspect);
        Assert.Null(loaded.CombinePageSize);
    }

    [Fact]
    public void A_huge_or_missing_file_is_ignored()
    {
        var path = Path.Combine(_dir, "recent-tools.json");
        Assert.Equal(RecentToolValues.None, new RecentToolValuesStore(path).Load());
        File.WriteAllText(path, new string(' ', RecentToolValuesStore.MaxFileBytes + 1));
        Assert.Equal(RecentToolValues.None, new RecentToolValuesStore(path).Load());
    }

    [Fact]
    public void Saving_into_an_unwritable_place_reports_false()
    {
        var blocker = Path.Combine(_dir, "file");
        File.WriteAllText(blocker, "x");
        Assert.False(new RecentToolValuesStore(Path.Combine(blocker, "recent-tools.json")).Save(RecentToolValues.None)); // a file where the folder should be
    }

    // ---- Combine in the user's order ----

    [Fact]
    public async Task Combine_keeps_the_given_order_when_asked_and_names_the_pdf_after_the_first()
    {
        byte[] header = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R'];
        string Png(string name, string tag)
        {
            var p = Path.Combine(_dir, name);
            File.WriteAllBytes(p, [.. header, .. Encoding.ASCII.GetBytes(tag)]);
            return p;
        }

        var p1 = Png("page 1.png", "01");
        var p2 = Png("page 2.png", "02");
        var p10 = Png("page 10.png", "10");
        var runner = new FakeToolRunner();
        var pipeline = new ToolBatchPipeline(runner, new SimpleOutputs(), AlwaysAllowGate.Instance, ToolCatalog.Build([ToolCatalogTests.Tool(ImageToolId.Combine, [ImageFormat.Png], min: 2)]), 2);

        var summary = await pipeline.RunAsync(new ToolBatchRequest([p10, p1, p2], new CombineParameters(PdfPageSize.A4), ConversionOptions.Default, KeepGivenOrder: true), new Progress<BatchProgress>(), CancellationToken.None);

        Assert.Equal(["10", "01", "02"], Assert.Single(runner.Jobs).Select(c => c[^2..]));
        Assert.Equal(Path.Combine(_dir, "page 10 (combined).pdf"), Assert.Single(summary.Created).OutputPath);
    }
}

/// <summary>T9: the preview answer from the worker is checked before the app uses any of it.</summary>
public class PreviewProtocolTests
{
    [Fact]
    public void A_consistent_answer_becomes_a_preview_with_known_notes_only()
    {
        var answer = new Worker.WorkerPreviewResult(2, 1, 2, 1, [ConversionNote.FirstFrameOnly, (ConversionNote)999, ConversionNote.FirstFrameOnly]);
        var preview = answer.ToPreview(new byte[8], ConversionLimits.Default);
        Assert.Equal([ConversionNote.FirstFrameOnly], preview.Notes);
    }

    [Theory]
    [InlineData(2, 1, 2, 1, 7)]          // one byte short
    [InlineData(2, 1, 2, 1, 9)]          // one byte too many
    [InlineData(2, 2, 2, 1, 16)]         // preview shape doesn't match the source
    [InlineData(1025, 1, 1025, 1, 4100)] // larger than 1024
    [InlineData(0, 0, 0, 0, 0)]
    [InlineData(-1, -1, 2, 1, 4)]
    [InlineData(1024, 1, 40000, 1, 4096)] // source beyond the limits
    public void Anything_inconsistent_is_a_protocol_error(int w, int h, int sw, int sh, int bytes) =>
        Assert.Throws<Worker.WorkerProtocolException>(() => new Worker.WorkerPreviewResult(w, h, sw, sh, []).ToPreview(new byte[bytes], ConversionLimits.Default));

    [Fact]
    public void Preview_frames_are_known_frame_types() =>
        Assert.True(Enum.IsDefined(Worker.FrameType.PreviewRequest) && Enum.IsDefined(Worker.FrameType.PreviewResult));
}

/// <summary>T9: what is typed into the Custom dialogs, checked before anything runs.</summary>
public class CustomInputTests
{
    [Theory]
    [InlineData("50", 50)]
    [InlineData(" 400 ", 400)]
    [InlineData("1", 1)]
    public void Percent_accepts_1_to_400(string text, int expected) =>
        Assert.Equal(ResizeParameters.Percent(expected), CustomInput.Resize(ResizeChoice.Percent, text, null, null, null, true).Value);

    [Theory]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("401")]
    [InlineData("-5")]
    [InlineData("12.5")]
    [InlineData("abc")]
    [InlineData("99999999999999")]
    [InlineData(null)]
    public void Percent_refuses_anything_else(string? text)
    {
        var (value, error) = CustomInput.Resize(ResizeChoice.Percent, text, null, null, null, true);
        Assert.Null(value);
        Assert.Equal(CustomInputError.Percent, error);
        Assert.Equal("Enter a whole number from 1 to 400.", CustomInput.Message(error));
    }

    [Theory]
    [InlineData("1920", true)]
    [InlineData("30000", true)]
    [InlineData("30,000", true)]   // thousands separator, not a decimal
    [InlineData("30001", false)]
    [InlineData("0", false)]
    [InlineData("", false)]
    public void Long_edge_takes_1_to_30000_pixels(string text, bool ok) =>
        Assert.Equal(ok, CustomInput.Resize(ResizeChoice.LongEdge, null, text, null, null, true).Error == CustomInputError.None);

    [Fact]
    public void A_box_with_keep_aspect_is_fit_and_needs_one_side()
    {
        Assert.Equal(ResizeParameters.Fit(1920, 1080), CustomInput.Resize(ResizeChoice.Box, null, null, "1920", "1080", true).Value);
        Assert.Equal(ResizeParameters.Fit(800, 0), CustomInput.Resize(ResizeChoice.Box, null, null, "800", " ", true).Value);
        Assert.Equal(ResizeParameters.Fit(0, 600), CustomInput.Resize(ResizeChoice.Box, null, null, null, "600", true).Value);
        Assert.Equal(CustomInputError.WidthOrHeight, CustomInput.Resize(ResizeChoice.Box, null, null, "", "", true).Error);
        Assert.Equal(CustomInputError.Pixels, CustomInput.Resize(ResizeChoice.Box, null, null, "x", "600", true).Error);
    }

    [Fact]
    public void A_box_without_keep_aspect_is_an_exact_size_and_needs_both_sides()
    {
        Assert.Equal(ResizeParameters.Exact(800, 600), CustomInput.Resize(ResizeChoice.Box, null, null, "800", "600", false).Value);
        Assert.Equal(CustomInputError.WidthAndHeight, CustomInput.Resize(ResizeChoice.Box, null, null, "800", "", false).Error);
        Assert.Equal(CustomInputError.WidthAndHeight, CustomInput.Resize(ResizeChoice.Box, null, null, "30000", "30000", false).Error); // 900 MP
    }

    private static readonly ImageFormat[] Jpegs = [ImageFormat.Jpeg, ImageFormat.WebP];

    [Theory]
    [InlineData("500", SizeUnit.Kilobytes, 500 * 1024)]
    [InlineData("1.5", SizeUnit.Megabytes, 1572864)]
    [InlineData("10", SizeUnit.Kilobytes, 10 * 1024)]
    [InlineData("1024", SizeUnit.Megabytes, 1024L * 1024 * 1024)]
    public void A_target_size_is_read_in_kb_or_mb(string text, SizeUnit unit, long bytes) =>
        Assert.Equal(CompressParameters.TargetSize(bytes), CustomInput.Compress(CompressLevel.Smaller, true, text, unit, Jpegs).Value);

    [Theory]
    [InlineData("9")]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("1e400")]
    [InlineData("")]
    public void Target_sizes_out_of_range_are_refused(string text) =>
        Assert.Equal(CustomInputError.TargetSize, CustomInput.Compress(CompressLevel.Smaller, true, text, SizeUnit.Kilobytes, Jpegs).Error);

    [Fact]
    public void A_level_needs_no_size()
    {
        Assert.Equal(CompressParameters.Level(CompressLevel.Smallest), CustomInput.Compress(CompressLevel.Smallest, false, "junk", SizeUnit.Kilobytes, [ImageFormat.Png]).Value);
    }

    [Theory]
    [InlineData(ImageFormat.Png)]
    [InlineData(ImageFormat.Tiff)]
    [InlineData(ImageFormat.Bmp)]   // saved as PNG (decision Q2)
    [InlineData(ImageFormat.Svg)]   // saved as PNG
    public void A_target_is_refused_when_any_file_is_saved_losslessly(ImageFormat lossless)
    {
        Assert.False(CustomInput.TargetAllowed([ImageFormat.Jpeg, lossless]));
        Assert.Equal(CustomInputError.TargetNotForLossless, CustomInput.Compress(CompressLevel.Smaller, true, "500", SizeUnit.Kilobytes, [ImageFormat.Jpeg, lossless]).Error);
    }

    [Fact]
    public void Heic_counts_as_jpeg_for_a_target() => Assert.True(CustomInput.TargetAllowed([ImageFormat.Heic, ImageFormat.Avif]));

    [Fact]
    public void Every_error_has_a_message()
    {
        foreach (var e in Enum.GetValues<CustomInputError>().Where(e => e != CustomInputError.None))
        {
            Assert.False(string.IsNullOrWhiteSpace(CustomInput.Message(e)), e.ToString());
        }
    }
}

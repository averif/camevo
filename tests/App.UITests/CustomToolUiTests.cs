using System.Text.Json;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;

namespace WheelConvt.App.UITests;

/// <summary>
/// Phase 2 T9 (PHASE2_PLAN.md section 2; T9 decisions A–E): the Custom dialogs refuse bad input and pass
/// the right values on, remember them, and the crop selector reports its rectangle in upright source
/// pixels. Runs the production <c>CustomToolFlow</c> and dialogs in the test host; only the worker's
/// preview is a stand-in (the real one is tested through the sandbox in PreviewWorkerTests).
/// Values are typed through UI Automation, never as real keystrokes.
/// </summary>
[Collection("UI")]
public sealed class CustomToolUiTests : IDisposable
{
    private static readonly byte[] PngBytes = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wcvt-uitests", Guid.NewGuid().ToString("N"));

    public CustomToolUiTests() => Directory.CreateDirectory(_dir);

    private string Recent => Path.Combine(_dir, "recent-tools.json");

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
            // Leftovers live in %TEMP% only.
        }
    }

    private string File(string name)
    {
        var path = Path.Combine(_dir, name);
        System.IO.File.WriteAllBytes(path, PngBytes);
        return path;
    }

    private static Window Dialog(Host host, string id) => Host.WaitFor(() => host.TopLevel(id), id);

    private static AutomationElement El(Window w, string id) => Host.Find(w, cf => cf.ByAutomationId(id), id);

    private static void Type(Window w, string id, string text) => El(w, id).AsTextBox().Text = text;

    private static void Check(Window w, string id) => El(w, id).AsRadioButton().IsChecked = true;

    private static void Ok(Window w, string id = "CustomOk") => El(w, id).AsButton().Invoke();

    private static string Error(Window w, string id = "CustomError") =>
        Host.WaitFor(() => El(w, id).Name is { Length: > 0 } s ? s : null, "error message");

    private static string Result(Host host) => host.WaitForStatus(s => s.StartsWith("CUSTOM", StringComparison.Ordinal), "result");

    /// <summary>The crop rectangle a "CUSTOM Crop {json} order=…" result carries.</summary>
    private static (int Mode, int X, int Y, int W, int H) Rect(string result)
    {
        Assert.StartsWith("CUSTOM Crop {", result, StringComparison.Ordinal);
        var json = result["CUSTOM Crop ".Length..result.LastIndexOf(" order=", StringComparison.Ordinal)];
        using var doc = JsonDocument.Parse(json);
        int N(string name) => doc.RootElement.GetProperty(name).GetInt32();
        return (N("Mode"), N("X"), N("Y"), N("Width"), N("Height"));
    }

    // ---- Resize ----

    [Fact]
    public void Resize_refuses_a_bad_percent_then_runs_a_good_one()
    {
        using var host = new Host("custom", "resize", File("a.png"), Recent);
        host.Click("Start");
        var d = Dialog(host, "ResizeDialog");
        Check(d, "ResizePercent");
        Type(d, "ResizePercentValue", "0");
        Ok(d);
        Assert.Equal("Enter a whole number from 1 to 400.", Error(d));
        Assert.Equal("READY", host.StatusText); // nothing ran
        Type(d, "ResizePercentValue", "50");
        Ok(d);
        var r = Result(host);
        Assert.StartsWith("CUSTOM Resize ", r, StringComparison.Ordinal);
        Assert.Contains("\"Mode\":0,\"Value\":50", r, StringComparison.Ordinal); // Percent 50
    }

    [Fact]
    public void Resize_keep_aspect_with_one_side_is_fit_and_is_remembered_next_time()
    {
        using (var host = new Host("custom", "resize", File("a.png"), Recent))
        {
            host.Click("Start");
            var d = Dialog(host, "ResizeDialog");
            Check(d, "ResizeBox");
            Type(d, "ResizeWidthValue", "1920");
            Type(d, "ResizeHeightValue", "");
            Assert.True(El(d, "ResizeKeepAspect").AsCheckBox().IsChecked);
            Ok(d);
            Assert.Contains("\"Mode\":3,\"Value\":0,\"Width\":1920,\"Height\":0", Result(host), StringComparison.Ordinal); // Fit
        }

        using (var host = new Host("custom", "resize", File("a.png"), Recent))
        {
            host.Click("Start");
            var d = Dialog(host, "ResizeDialog");
            Assert.True(El(d, "ResizeBox").AsRadioButton().IsChecked);
            Assert.Equal("1920", El(d, "ResizeWidthValue").AsTextBox().Text);
        }

        Assert.DoesNotContain(_dir, System.IO.File.ReadAllText(Recent), StringComparison.OrdinalIgnoreCase); // numbers only, no paths
    }

    [Fact]
    public void Resize_exact_size_needs_both_sides_and_cancel_runs_nothing()
    {
        using var host = new Host("custom", "resize", File("a.png"), Recent);
        host.Click("Start");
        var d = Dialog(host, "ResizeDialog");
        Check(d, "ResizeBox");
        El(d, "ResizeKeepAspect").AsCheckBox().IsChecked = false;
        Type(d, "ResizeWidthValue", "800");
        Type(d, "ResizeHeightValue", "");
        Ok(d);
        Assert.StartsWith("Enter both a width and a height", Error(d), StringComparison.Ordinal);
        El(d, "CustomCancel").AsButton().Invoke();
        Assert.Equal("CUSTOM-CANCELLED", Result(host));
        Assert.False(System.IO.File.Exists(Recent)); // a cancelled dialog remembers nothing
    }

    // ---- Compress ----

    [Fact]
    public void Compress_target_size_is_offered_for_jpeg_and_checked()
    {
        using var host = new Host("custom", "compress", File("a.jpg"), Recent);
        host.Click("Start");
        var d = Dialog(host, "CompressDialog");
        Check(d, "CompressTarget");
        Type(d, "CompressTargetValue", "5");
        Ok(d);
        Assert.Equal("Enter a size from 10 KB to 1024 MB.", Error(d));
        Type(d, "CompressTargetValue", "500");
        Ok(d);
        Assert.Contains("\"TargetBytes\":512000", Result(host), StringComparison.Ordinal);
    }

    [Fact]
    public void Compress_target_size_is_greyed_out_with_a_note_for_png()
    {
        using var host = new Host("custom", "compress", File("a.jpg") + "," + File("b.png"), Recent);
        host.Click("Start");
        var d = Dialog(host, "CompressDialog");
        Assert.False(El(d, "CompressTarget").IsEnabled);
        Assert.Equal("A target size isn't possible for PNG or TIFF files. Choose a level instead.", El(d, "CompressTargetNote").Name);
        Check(d, "CompressSmallest");
        Ok(d);
        Assert.Contains("\"CompressionLevel\":1,\"TargetBytes\":null", Result(host), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void Media_order_dialog_reorders_or_cancels_without_pdf_controls(bool confirm, bool audio)
    {
        using var host = new Host("custom", audio ? "audio-merge" : "merge",
            audio ? "clip 10.wav,clip 2.mp3,clip 1.wav" : "clip 10.mp4,clip 2.mov,clip 1.mp4");
        host.Click("Start");
        var dialog = Dialog(host, "MergeDialog");
        Assert.Null(dialog.FindFirstDescendant(cf => cf.ByAutomationId("CombinePageSize")));
        var list = El(dialog, "CombineOrder");
        var items = list.FindAllChildren(cf => cf.ByControlType(ControlType.ListItem));
        Assert.Equal(audio ? "Track order" : "Clip order", list.Name);
        string[] expected = audio ? ["1. clip 1.wav", "2. clip 2.mp3", "3. clip 10.wav"] : ["1. clip 1.mp4", "2. clip 2.mov", "3. clip 10.mp4"];
        Assert.Equal(expected, items.Select(i => i.Name));
        items[2].AsListBoxItem().Select();
        El(dialog, "CombineMoveUp").AsButton().Invoke();
        Ok(dialog, confirm ? "CustomOk" : "CustomCancel");
        Assert.Equal(confirm ? "CUSTOM Merge order=2,0,1" : "CUSTOM-CANCELLED", Result(host));
    }

    // ---- Combine ----

    [Fact]
    public void Combine_starts_in_name_order_and_keeps_the_order_you_set()
    {
        var files = string.Join(",", File("page 10.png"), File("page 2.png"), File("page 1.png")); // indexes 0, 1, 2
        using var host = new Host("custom", "combine", files, Recent);
        host.Click("Start");
        var d = Dialog(host, "CombineDialog");
        var list = El(d, "CombineOrder");
        string[] Items() => [.. list.FindAllChildren(cf => cf.ByControlType(ControlType.ListItem)).Select(i => i.Name)];
        Assert.Equal(["1. page 1.png", "2. page 2.png", "3. page 10.png"], Items());

        list.FindAllChildren(cf => cf.ByControlType(ControlType.ListItem))[2].AsListBoxItem().Select();
        El(d, "CombineMoveUp").AsButton().Invoke();
        El(d, "CombineMoveUp").AsButton().Invoke();
        Host.WaitFor(() => Items()[0] == "1. page 10.png" ? "ok" : null, "moved to the top");
        El(d, "CombinePageSize").AsComboBox().Select(1); // A4
        Ok(d);
        var r = Result(host);
        Assert.Contains("\"PageSize\":1", r, StringComparison.Ordinal);
        Assert.EndsWith("order=0,2,1", r, StringComparison.Ordinal);
    }

    // ---- Crop ----

    private static Window CropReady(Host host)
    {
        var w = Dialog(host, "CropWindow");
        Host.WaitFor(() => El(w, "CropOk").IsEnabled ? "ok" : null, "preview shown");
        return w;
    }

    [Fact]
    public void Crop_starts_on_the_whole_upright_image_and_refuses_to_crop_nothing()
    {
        using var host = new Host("custom", "crop", File("photo.jpg"), Recent);
        host.Click("Start");
        var w = CropReady(host);
        Assert.Equal(["0", "0", "3000", "4000"], new[] { "CropX", "CropY", "CropW", "CropH" }.Select(id => El(w, id).AsTextBox().Text));
        Assert.Equal("Selected: 3000 × 4000 px of 3000 × 4000 px", El(w, "CropStatus").Name);
        Ok(w, "CropOk");
        Assert.Equal("The selection is the whole image, so there is nothing to crop.", Error(w, "CropError"));
        Assert.Equal("READY", host.StatusText);
    }

    [Fact]
    public void Typed_numbers_give_a_rectangle_in_upright_source_pixels_clamped_into_the_image()
    {
        using var host = new Host("custom", "crop", File("photo.jpg"), Recent);
        host.Click("Start");
        var w = CropReady(host);
        Type(w, "CropX", "2900");   // would reach past the right edge with a 500 px width
        Type(w, "CropY", "200");
        Type(w, "CropW", "500");
        Type(w, "CropH", "2000");
        Ok(w, "CropOk");
        Assert.Equal((1, 2500, 200, 500, 2000), Rect(Result(host))); // Rectangle mode, moved back inside the 3000 px width
    }

    [Fact]
    public void A_shape_lock_gives_the_largest_centred_area_and_is_remembered()
    {
        using (var host = new Host("custom", "crop", File("photo.jpg"), Recent))
        {
            host.Click("Start");
            var w = CropReady(host);
            El(w, "CropShape").AsComboBox().Select("1:1");
            Host.WaitFor(() => El(w, "CropH").AsTextBox().Text == "3000" ? "ok" : null, "square");
            Ok(w, "CropOk");
            Assert.Equal((1, 0, 500, 3000, 3000), Rect(Result(host)));
        }

        using (var host = new Host("custom", "crop", File("photo.jpg"), Recent))
        {
            host.Click("Start");
            var w = CropReady(host);
            Assert.Equal("1:1", El(w, "CropShape").AsComboBox().SelectedItem?.Text);
            Assert.Equal("3000", El(w, "CropH").AsTextBox().Text);
        }
    }

    [Fact]
    public void Letters_in_the_boxes_are_refused()
    {
        using var host = new Host("custom", "crop", File("photo.jpg"), Recent);
        host.Click("Start");
        var w = CropReady(host);
        Type(w, "CropW", "wide");
        Ok(w, "CropOk");
        Assert.Equal("Enter whole numbers of pixels.", Error(w, "CropError"));
        Assert.Equal("READY", host.StatusText);
    }

    [Fact]
    public void A_preview_the_worker_refuses_shows_why_and_runs_nothing()
    {
        using var host = new Host("custom", "crop", File("photo.jpg"), Recent, "fail");
        host.Click("Start");
        var w = Dialog(host, "CropWindow");
        Assert.StartsWith("The preview couldn't be made.", Error(w, "CropError"), StringComparison.Ordinal);
        Assert.False(El(w, "CropOk").IsEnabled);
        El(w, "CropCancel").AsButton().Invoke();
        Assert.Equal("CUSTOM-CANCELLED", Result(host));
    }

    [Fact]
    public void The_app_process_loads_no_image_decoder_while_the_crop_selector_shows_a_picture()
    {
        using var host = new Host("custom", "crop", File("photo.jpg"), Recent);
        host.Click("Start");
        var w = CropReady(host);
        El(w, "CropCancel").AsButton().Invoke(); // the status window is disabled while the selector is open
        Assert.Equal("CUSTOM-CANCELLED", Result(host));
        host.Click("Assemblies"); // an assembly once loaded stays loaded: this covers the whole time it was shown
        Assert.Equal("ASSEMBLIES decoders=0 ", host.WaitForStatus(s => s.StartsWith("ASSEMBLIES", StringComparison.Ordinal), "assemblies"));
    }
}

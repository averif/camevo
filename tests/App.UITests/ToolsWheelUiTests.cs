using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.WindowsAPI;

namespace WheelConvt.App.UITests;

/// <summary>
/// Phase 2 T8 (PHASE2_PLAN.md sections 1, 2, 8): the File tools wheel generated from the catalogue, its
/// preset ring by keyboard, switching wheels, the Settings additions, and a tool run through the real
/// service with Undo. Keys are fed after the OS hook (test host buttons), never as real keystrokes.
/// </summary>
[Collection("UI")]
public class ToolsWheelUiTests
{
    private static Window Wheel(Host host) => Host.WaitFor(() => host.TopLevel("Wheel"), "wheel window");

    private static string[] ItemNames(Window wheel) =>
        [.. wheel.FindAllDescendants(cf => cf.ByControlType(ControlType.ListItem)).Select(i => i.Name)];

    private static string[] ToolNames(Window wheel) =>
        [.. wheel.FindAllDescendants(cf => cf.ByControlType(ControlType.ListItem)).Where(i => i.AutomationId.StartsWith("WheelTool_", StringComparison.Ordinal)).Select(i => i.Name)];

    private static string[] PresetNames(Window wheel) =>
        [.. wheel.FindAllDescendants(cf => cf.ByControlType(ControlType.ListItem)).Where(i => i.AutomationId.StartsWith("WheelPreset_", StringComparison.Ordinal)).Select(i => i.Name)];

    private static string Hub(Window wheel) => wheel.FindFirstDescendant(cf => cf.ByAutomationId("WheelHub"))?.Name ?? string.Empty;

    [Fact]
    public void Pdf_tools_include_ordering_and_owner_password_options()
    {
        using var host = new Host("tools", "pdfs");
        var wheel = Wheel(host);
        Assert.Equal(["Compress PDF", "Split pages", "Merge PDFs", "Extract pages", "Rotate pages", "Password", "Create ZIP"], ToolNames(wheel));
        host.Press(VirtualKeyShort.LEFT);
        host.Press(VirtualKeyShort.LEFT);
        host.Press(VirtualKeyShort.UP);
        host.Press(VirtualKeyShort.RIGHT);
        Host.WaitFor(() => Hub(wheel) == "Unlock" ? "ok" : null, "unlock");
        host.Press(VirtualKeyShort.RETURN);
        Assert.Equal("APPLY-TOOL PdfSecurity custom 2", host.WaitForStatus(s => s.StartsWith("APPLY", StringComparison.Ordinal), "apply"));
    }

    [Fact]
    public void Subtitle_shift_and_zip_are_keyboard_accessible()
    {
        using var host = new Host("tools", "captions");
        var wheel = Wheel(host);
        Assert.Equal(["Shift timing", "Create ZIP"], ToolNames(wheel));
        host.Press(VirtualKeyShort.RIGHT);
        host.Press(VirtualKeyShort.UP);
        host.Press(VirtualKeyShort.RIGHT);
        Host.WaitFor(() => Hub(wheel) == "-1000 ms" ? "ok" : null, "negative shift");
        host.Press(VirtualKeyShort.RETURN);
        Assert.Equal("APPLY-TOOL Shift Shift1 1", host.WaitForStatus(s => s.StartsWith("APPLY", StringComparison.Ordinal), "apply"));
    }

    [Fact]
    public void One_png_shows_every_tool_but_combine_with_screen_reader_names()
    {
        using var host = new Host("tools", "png");
        var wheel = Wheel(host);
        Assert.Equal(["Compress", "Resize", "Crop", "Rotate / Flip", "Strip metadata"], ToolNames(wheel));
        Assert.Equal("File tools wheel", wheel.Name);
        Assert.Equal("1 file", Hub(wheel));
        Assert.Empty(PresetNames(wheel)); // the ring appears for a highlighted tool
    }

    [Fact]
    public void Two_images_add_combine_and_an_svg_drops_compress_and_strip()
    {
        using (var host = new Host("tools", "jpg,png"))
        {
            Assert.Contains("Combine to PDF", ToolNames(Wheel(host)));
        }

        using (var host = new Host("tools", "svg"))
        {
            Assert.Equal(["Resize", "Crop", "Rotate / Flip"], ToolNames(Wheel(host)));
        }
    }

    [Fact]
    public void Video_tools_offer_named_presets_and_apply_trim_by_keyboard()
    {
        using var host = new Host("tools", "movie");
        var wheel = Wheel(host);
        Assert.Equal(["Compress", "Trim", "Crop", "Resize", "Mute", "Frame"], ToolNames(wheel));
        host.Press(VirtualKeyShort.RIGHT);
        host.Press(VirtualKeyShort.RIGHT);
        Host.WaitFor(() => Hub(wheel) == "Trim" ? "ok" : null, "highlight Trim");
        Assert.Equal(["Trim: First 5 s", "Trim: First 15 s", "Trim: First 30 s"], PresetNames(wheel));
        host.Press(VirtualKeyShort.UP);
        host.Press(VirtualKeyShort.RIGHT);
        Host.WaitFor(() => Hub(wheel) == "First 15 s" ? "ok" : null, "select 15 seconds");
        host.Press(VirtualKeyShort.RETURN);
        Assert.Equal("APPLY-TOOL VideoTrim First15 1", host.WaitForStatus(s => s.StartsWith("APPLY", StringComparison.Ordinal), "apply"));
    }

    [Fact]
    public void Audio_tools_allow_keyboard_selection_of_loudness()
    {
        using var host = new Host("tools", "tracks");
        var wheel = Wheel(host);
        Assert.Equal(["Trim", "Compress", "Merge", "Normalize"], ToolNames(wheel));
        host.Press(VirtualKeyShort.LEFT);
        Host.WaitFor(() => Hub(wheel) == "Normalize" ? "ok" : null, "highlight Normalize");
        host.Press(VirtualKeyShort.UP);
        host.Press(VirtualKeyShort.RIGHT);
        Host.WaitFor(() => Hub(wheel) == "−14 LUFS" ? "ok" : null, "select loudness");
        host.Press(VirtualKeyShort.RETURN);
        Assert.Equal("APPLY-TOOL AudioNormalize Lufs14 2", host.WaitForStatus(s => s.StartsWith("APPLY", StringComparison.Ordinal), "apply"));
    }

    [Fact]
    public void Enter_on_a_tool_runs_its_default()
    {
        using var host = new Host("tools", "png");
        var wheel = Wheel(host);
        host.Press(VirtualKeyShort.RIGHT);
        Host.WaitFor(() => Hub(wheel) == "Compress" ? "ok" : null, "highlight Compress");
        host.Press(VirtualKeyShort.RETURN);
        Assert.Equal("APPLY-TOOL Compress default 1", host.WaitForStatus(s => s.StartsWith("APPLY", StringComparison.Ordinal), "apply"));
    }

    [Fact]
    public void Up_opens_the_preset_ring_and_enter_runs_the_chosen_preset()
    {
        using var host = new Host("tools", "png");
        var wheel = Wheel(host);
        host.Press(VirtualKeyShort.RIGHT);
        host.Press(VirtualKeyShort.RIGHT); // Resize
        Host.WaitFor(() => Hub(wheel) == "Resize" ? "ok" : null, "highlight Resize");
        Assert.Equal(["Resize: 50%", "Resize: 25%", "Resize: 3840 px", "Resize: 1920 px", "Resize: 1280 px", "Resize: 640 px", "Resize: Custom…"], PresetNames(wheel));

        host.Press(VirtualKeyShort.UP);   // into the ring, on the default (1920 px)
        Host.WaitFor(() => Hub(wheel) == "1920 px" ? "ok" : null, "default preset");
        host.Press(VirtualKeyShort.RIGHT);
        Host.WaitFor(() => Hub(wheel) == "1280 px" ? "ok" : null, "next preset");
        host.Press(VirtualKeyShort.RETURN);
        Assert.Equal("APPLY-TOOL Resize 1280 1", host.WaitForStatus(s => s.StartsWith("APPLY", StringComparison.Ordinal), "apply"));
    }

    [Fact]
    public void Custom_is_the_last_choice_of_the_ring_and_enter_chooses_it()
    {
        using var host = new Host("tools", "png");
        var wheel = Wheel(host);
        host.Press(VirtualKeyShort.RIGHT);
        host.Press(VirtualKeyShort.RIGHT); // Resize
        host.Press(VirtualKeyShort.UP);    // its default, 1920 px (4th)
        Host.WaitFor(() => Hub(wheel) == "1920 px" ? "ok" : null, "default preset");
        host.Press(VirtualKeyShort.RIGHT);
        host.Press(VirtualKeyShort.RIGHT);
        host.Press(VirtualKeyShort.RIGHT); // past 640 px: Custom…
        Host.WaitFor(() => Hub(wheel) == "Custom…" ? "ok" : null, "Custom highlighted");
        host.Press(VirtualKeyShort.RETURN);
        Assert.Equal("APPLY-TOOL Resize custom 1", host.WaitForStatus(s => s.StartsWith("APPLY", StringComparison.Ordinal), "apply"));
    }

    [Fact]
    public void Down_leaves_the_ring_and_escape_runs_nothing()
    {
        using var host = new Host("tools", "png");
        var wheel = Wheel(host);
        host.Press(VirtualKeyShort.RIGHT);
        host.Press(VirtualKeyShort.UP);
        Host.WaitFor(() => Hub(wheel) == "Smaller" ? "ok" : null, "in the ring");
        host.Press(VirtualKeyShort.DOWN);
        Host.WaitFor(() => Hub(wheel) == "Compress" ? "ok" : null, "back on the tool");
        host.Press(VirtualKeyShort.ESCAPE);
        Assert.Equal("CLOSED", host.WaitForStatus(s => s != "READY", "close"));
    }

    [Fact]
    public void Switching_wheels_keeps_the_selection_and_swaps_the_items()
    {
        using var host = new Host("switch", "png");
        var wheel = Wheel(host);
        Assert.Contains("Convert to JPG", ItemNames(wheel));
        host.Click("SwitchTools");
        Host.WaitFor(() => ToolNames(wheel).Contains("Compress") ? "ok" : null, "tools shown");
        Assert.DoesNotContain("Convert to JPG", ItemNames(wheel));
        Assert.Equal("File tools wheel", wheel.Name);
        host.Click("SwitchConversions");
        Host.WaitFor(() => ItemNames(wheel).Contains("Convert to JPG") ? "ok" : null, "conversions back");
        Assert.Empty(ToolNames(wheel));
    }

    [Fact]
    public void Settings_show_the_tool_defaults_and_refuse_one_key_for_both_wheels()
    {
        using var host = new Host("settings");
        var settings = Host.WaitFor(() => host.TopLevel("Settings"), "settings window");
        Assert.True(Host.Find(settings, cf => cf.ByAutomationId("ToolsKeyCtrl"), "tools key Ctrl").AsRadioButton().IsChecked);

        Host.Find(settings, cf => cf.ByAutomationId("ToolsKeyShift"), "tools key Shift").AsRadioButton().IsChecked = true; // same as Conversions
        Host.Find(settings, cf => cf.ByAutomationId("SaveSettings"), "Save").AsButton().Invoke();
        Thread.Sleep(300);
        Assert.NotNull(host.TopLevel("Settings")); // refused
        Assert.Equal("READY", host.StatusText);

        Host.Find(settings, cf => cf.ByAutomationId("ToolsKeyCtrl"), "tools key Ctrl").AsRadioButton().IsChecked = true;
        Host.Find(settings, cf => cf.ByAutomationId("SaveSettings"), "Save").AsButton().Invoke();
        Assert.Equal("SAVED jpeg=90 key=Shift tools=Ctrl compress=Smaller combine=ImageSize hotkey=on:Ctrl+Alt+Space", host.WaitForStatus(s => s.StartsWith("SAVED", StringComparison.Ordinal), "saved"));
    }
}

/// <summary>A tool through the production ConversionService and tool pipeline (real safe output files,
/// real Recycle Bin; only the decoder is a stand-in), its notification and Undo.</summary>
[Collection("UI")]
public sealed class ToolRunUiTests : IDisposable
{
    private static readonly byte[] PngBytes = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4, 5, 6, 7, 8];
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wcvt-uitests", Guid.NewGuid().ToString("N"));

    public ToolRunUiTests() => Directory.CreateDirectory(_dir);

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

    [Fact]
    public void A_tool_run_writes_a_suffixed_file_the_notification_says_so_and_undo_removes_it()
    {
        var input = Path.Combine(_dir, "photo.png");
        File.WriteAllBytes(input, PngBytes);
        using var host = new Host("convert", input, Path.Combine(_dir, "logs"));
        host.Click("Tool");
        Assert.Equal("TOOLED 1", host.WaitForStatus(s => s.StartsWith("TOOLED", StringComparison.Ordinal), "tool run"));
        var output = Path.Combine(_dir, "photo (rotated).png");
        Assert.True(File.Exists(output), "output not created");

        var note = Host.WaitFor(() => host.TopLevel("Notification"), "notification");
        Assert.Equal("Rotate / Flip: done.", Host.Find(note, cf => cf.ByAutomationId("NotificationText"), "headline").Name);
        Host.Find(note, cf => cf.ByAutomationId("Undo"), "Undo button").AsButton().Invoke();
        for (var i = 0; i < 150 && File.Exists(output); i++)
        {
            Thread.Sleep(100);
        }

        Assert.False(File.Exists(output), "tool output not recycled");
        Assert.Equal(PngBytes, File.ReadAllBytes(input));
    }
}

/// <summary>
/// The owner's Crop bug (2026-10-25): every choice of every tool reachable by mouse in one natural
/// movement, through the real window (its DPI scale and screen placement) and the same drop-target calls
/// OLE makes. One file (Compress 2, Resize 6, Crop 5, Rotate/Flip 5, Strip 1 choices) and two files
/// (+ Combine 3), with the wheel opened in the middle and against every edge and corner.
/// </summary>
[Collection("UI")]
public class ToolsWheelPointerUiTests
{
    // Drops = every choice + each tool itself. Since T9 the ring ends with "Custom…" where a tool has it:
    // one PNG 5 tools + 19 presets + 3 Custom (Compress, Resize, Crop); two files add Combine (3 + Custom)
    // but Crop loses Custom (one file only); an SVG has Resize, Crop, Rotate/Flip: 3 + 16 + 2.
    [Theory]
    [InlineData("captions", "center", 9)]
    [InlineData("tracks", "center", 14)]
    [InlineData("movies", "center", 23)]
    [InlineData("movie", "center", 21)]
    [InlineData("png", "center", 27)]
    [InlineData("jpg,png", "center", 31)]
    [InlineData("jpg,png", "topleft", 31)]
    [InlineData("jpg,png", "topright", 31)]
    [InlineData("jpg,png", "bottomleft", 31)]
    [InlineData("jpg,png", "bottomright", 31)]
    [InlineData("jpg,png", "left", 31)]
    [InlineData("jpg,png", "top", 31)]
    [InlineData("jpg,png", "right", 31)]
    [InlineData("jpg,png", "bottom", 31)]
    [InlineData("svg", "center", 21)]
    public void Every_choice_of_every_tool_is_reached_by_pointer_and_dropping_runs_it(string selection, string placement, int drops)
    {
        using var host = new Host("trace", selection, placement);
        host.Click("Trace");
        var result = host.WaitForStatus(s => s.StartsWith("TRACE", StringComparison.Ordinal), "trace");
        Assert.Equal($"TRACE {drops}/{drops} inside=True keys=ok", result);
    }
}

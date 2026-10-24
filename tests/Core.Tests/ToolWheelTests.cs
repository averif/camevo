using System.Diagnostics;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Interaction;
using WheelConvt.Core.Settings;
using WheelConvt.Core.Tools;
using WheelConvt.Core.Wheel;

namespace WheelConvt.Core.Tests;

/// <summary>Phase 2 T8: the second wheel key, switching wheels, the File tools session and its defaults.</summary>
public class TwoWheelControllerTests
{
    private const int LShift = 0xA0;
    private const int LCtrl = 0xA2;

    private static long Ms(long ms) => ms * Stopwatch.Frequency / 1000;

    private static InteractionController New(ModifierKey conversions = ModifierKey.Shift, ModifierKey? tools = ModifierKey.Ctrl) =>
        new(4, 4, conversions, tools, TimeSpan.FromMilliseconds(400));

    private static void StartDrag(InteractionController c)
    {
        c.Handle(new InputEvent(InputKind.LeftDown, 100, 100, 0, Ms(0)));
        c.Handle(new InputEvent(InputKind.Move, 150, 120, 0, Ms(10)));
    }

    private static ControllerOutput Tap(InteractionController c, int vk, long at)
    {
        c.Handle(new InputEvent(InputKind.KeyDown, 0, 0, vk, Ms(at)));
        return c.Handle(new InputEvent(InputKind.KeyUp, 0, 0, vk, Ms(at + 50)));
    }

    [Fact]
    public void Each_key_opens_its_own_wheel()
    {
        var c = New();
        StartDrag(c);
        var o = Tap(c, LCtrl, 100);
        Assert.Equal((ControllerAction.OpenWheel, WheelKind.Tools), (o.Action, o.Wheel));

        var d = New();
        StartDrag(d);
        o = Tap(d, LShift, 100);
        Assert.Equal((ControllerAction.OpenWheel, WheelKind.Conversions), (o.Action, o.Wheel));
    }

    [Fact]
    public void Tapping_the_other_key_while_open_switches_and_the_same_key_does_nothing()
    {
        var c = New();
        StartDrag(c);
        Tap(c, LShift, 100);
        Assert.Equal(ControllerAction.None, Tap(c, LShift, 300).Action);
        var s = Tap(c, LCtrl, 500);
        Assert.Equal((ControllerAction.SwitchWheel, WheelKind.Tools), (s.Action, s.Wheel));
        s = Tap(c, LShift, 700);
        Assert.Equal((ControllerAction.SwitchWheel, WheelKind.Conversions), (s.Action, s.Wheel));
        Assert.Equal(WheelKind.Conversions, c.OpenWheelKind);
    }

    [Fact]
    public void Keys_held_together_are_not_a_tap()
    {
        var c = New();
        StartDrag(c);
        c.Handle(new InputEvent(InputKind.KeyDown, 0, 0, LShift, Ms(100)));
        c.Handle(new InputEvent(InputKind.KeyDown, 0, 0, LCtrl, Ms(120))); // Ctrl+Shift: Explorer's "create shortcut"
        Assert.Equal(ControllerAction.None, c.Handle(new InputEvent(InputKind.KeyUp, 0, 0, LCtrl, Ms(150))).Action);
        Assert.Equal(ControllerAction.None, c.Handle(new InputEvent(InputKind.KeyUp, 0, 0, LShift, Ms(160))).Action);
    }

    [Fact]
    public void A_tools_key_held_before_the_drag_never_counts()
    {
        var c = New();
        c.Handle(new InputEvent(InputKind.LeftDown, 100, 100, 0, Ms(0)));
        c.Handle(new InputEvent(InputKind.KeyDown, 0, 0, LCtrl, Ms(5)));   // Ctrl+click in Explorer
        c.Handle(new InputEvent(InputKind.Move, 150, 120, 0, Ms(10)));     // drag starts
        Assert.Equal(ControllerAction.None, c.Handle(new InputEvent(InputKind.KeyUp, 0, 0, LCtrl, Ms(60))).Action);
    }

    [Fact]
    public void Arrow_output_says_which_wheel_and_whether_vertical()
    {
        var c = New();
        StartDrag(c);
        Tap(c, LCtrl, 100);
        var up = c.Handle(new InputEvent(InputKind.KeyDown, 0, 0, 0x26, Ms(300)));
        Assert.Equal((ControllerAction.Navigate, -1, WheelKind.Tools, true), (up.Action, up.Step, up.Wheel, up.Vertical));
        var right = c.Handle(new InputEvent(InputKind.KeyDown, 0, 0, 0x27, Ms(320)));
        Assert.False(right.Vertical);
    }

    [Fact]
    public void Without_a_tools_key_only_the_conversions_wheel_exists()
    {
        var c = New(tools: null);
        StartDrag(c);
        Assert.Equal(ControllerAction.None, Tap(c, LCtrl, 100).Action);
        Assert.Null(c.ToolsKey);
    }

    [Fact]
    public void Two_wheels_never_share_a_key()
    {
        Assert.Null(New(ModifierKey.Shift, ModifierKey.Shift).ToolsKey);
        var c = New(ModifierKey.Shift, ModifierKey.Ctrl);
        c.Key = ModifierKey.Ctrl;
        Assert.Null(c.ToolsKey); // the caller sets the tools key next (AppHost, from normalised settings)
        c.ToolsKey = ModifierKey.Shift;
        Assert.Equal(ModifierKey.Shift, c.ToolsKey);
    }
}

public class ToolWheelSessionTests
{
    private static ToolWheelSession Ready()
    {
        var catalog = ToolCatalog.Build(
        [
            ToolCatalogTests.Tool(ImageToolId.Compress) with { DefaultPresetId = "b" },
            ToolCatalogTests.Tool(ImageToolId.RotateFlip),
        ]);
        var s = new ToolWheelSession();
        s.SetModel(ToolWheelModel.Build([new SelectedFile("a.png", false, DetectionResult.Of(ImageFormat.Png))], catalog));
        return s;
    }

    [Fact]
    public void Left_right_move_between_tools_and_wrap()
    {
        var s = Ready();
        s.Navigate(+1);
        Assert.Equal(ImageToolId.Compress, s.HighlightedItem!.Tool);
        s.Navigate(+1);
        Assert.Equal(ImageToolId.RotateFlip, s.HighlightedItem!.Tool);
        s.Navigate(+1);
        Assert.Equal(ImageToolId.Compress, s.HighlightedItem!.Tool);
        Assert.Equal(-1, s.HighlightedPreset);
    }

    [Fact]
    public void Up_enters_the_ring_on_the_default_preset_and_left_right_then_move_presets()
    {
        var s = Ready();
        s.Navigate(+1);
        s.Ring(outward: true);
        Assert.Equal("b", s.HighlightedPresetValue!.Id); // Compress's declared default here
        s.Navigate(+1);
        Assert.Equal("a", s.HighlightedPresetValue!.Id); // wraps within the ring
        Assert.Equal(ImageToolId.Compress, s.HighlightedItem!.Tool);
        s.Ring(outward: false);
        Assert.Null(s.HighlightedPresetValue);
    }

    [Fact]
    public void Enter_on_a_tool_means_its_default_and_on_a_preset_that_preset()
    {
        var onTool = Ready();
        onTool.Navigate(+1);
        Assert.Null(onTool.Apply()!.Preset);

        var onPreset = Ready();
        onPreset.Navigate(+1);
        onPreset.Ring(outward: true);
        Assert.Equal("b", onPreset.Apply()!.Preset!.Id);
        Assert.Equal(WheelSessionState.Applied, onPreset.State);
    }

    [Fact]
    public void Pointer_over_the_ring_keeps_its_tool_and_over_the_hub_clears()
    {
        var s = Ready();
        s.HoverTool(1);
        s.HoverPreset(0);
        Assert.Equal((ImageToolId.RotateFlip, "a"), (s.HighlightedItem!.Tool, s.HighlightedPresetValue!.Id));
        s.HoverTool(-1);
        Assert.Null(s.HighlightedItem);
        Assert.Null(s.Apply()); // nothing highlighted: nothing runs
    }

    [Fact]
    public void Nothing_happens_before_the_model_or_after_closing()
    {
        var s = new ToolWheelSession();
        s.Navigate(+1);
        Assert.Null(s.Apply());
        var r = Ready();
        r.Navigate(+1);
        r.Close();
        Assert.Null(r.Apply());
    }
}

public class ToolDefaultsAndSettingsTests
{
    private static ToolWheelItem Item(ImageToolId id) =>
        new(id, [0], [], ToolCatalogTests.Tool(id).Presets, "a", false);

    [Fact]
    public void The_tool_itself_uses_the_settings_for_compress_and_combine_and_the_declared_default_otherwise()
    {
        var settings = AppSettings.Default with { CompressDefault = CompressLevel.Smallest, CombinePageSize = PdfPageSize.Letter };
        Assert.Equal(CompressParameters.Level(CompressLevel.Smallest), ToolDefaults.Resolve(new ToolChoice(Item(ImageToolId.Compress), null), settings));
        Assert.Equal(new CombineParameters(PdfPageSize.Letter), ToolDefaults.Resolve(new ToolChoice(Item(ImageToolId.Combine), null), settings));
        Assert.Equal(ToolCatalogTests.Params(ImageToolId.RotateFlip, 0), ToolDefaults.Resolve(new ToolChoice(Item(ImageToolId.RotateFlip), null), settings));
        var preset = new ToolPreset("x", CompressParameters.Level(CompressLevel.Smaller));
        Assert.Equal(preset.Parameters, ToolDefaults.Resolve(new ToolChoice(Item(ImageToolId.Compress), preset), settings));
    }

    [Theory]
    [InlineData(ModifierKey.Shift, ModifierKey.Ctrl, ModifierKey.Ctrl)]
    [InlineData(ModifierKey.Ctrl, ModifierKey.Ctrl, ModifierKey.Shift)]   // Q4: tools falls back to Shift
    [InlineData(ModifierKey.Shift, ModifierKey.Shift, ModifierKey.Ctrl)]
    [InlineData(ModifierKey.Shift, ModifierKey.Alt, ModifierKey.Ctrl)]    // Alt not offered
    public void Tools_key_is_valid_and_never_the_conversions_key(ModifierKey conversions, ModifierKey tools, ModifierKey expected) =>
        Assert.Equal(expected, (AppSettings.Default with { WheelKey = conversions, ToolsWheelKey = tools }).Normalized().ToolsWheelKey);

    [Fact]
    public void Defaults_match_the_approved_plan()
    {
        var d = AppSettings.Default;
        Assert.Equal((ModifierKey.Shift, ModifierKey.Ctrl, CompressLevel.Smaller, PdfPageSize.ImageSize), (d.WheelKey, d.ToolsWheelKey, d.CompressDefault, d.CombinePageSize));
    }

    [Fact]
    public void A_phase_1_settings_file_with_ctrl_for_conversions_loads_with_shift_for_tools()
    {
        var dir = Path.Combine(Path.GetTempPath(), "wcvt-settings", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "settings.json");
            File.WriteAllText(path, "{\"WheelKey\":\"Ctrl\"}");
            var (s, result) = new SettingsStore(path).Load();
            Assert.Equal(SettingsLoadResult.Loaded, result);
            Assert.Equal((ModifierKey.Ctrl, ModifierKey.Shift), (s.WheelKey, s.ToolsWheelKey));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}

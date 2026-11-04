using System.Diagnostics;
using WheelConvt.Core.Interaction;
using WheelConvt.Core.Settings;

namespace WheelConvt.Core.Tests;

/// <summary>Phase 2 T10 (Core): the selection hotkey's rules (decision B), parsing and display, the
/// setting, what a selection leads to (decision C), and the wheel keys without a drag.</summary>
public sealed class HotkeyTests : IDisposable
{
    private const HotkeyModifiers Ctrl = HotkeyModifiers.Ctrl;
    private const HotkeyModifiers Alt = HotkeyModifiers.Alt;
    private const HotkeyModifiers Shift = HotkeyModifiers.Shift;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wcvt-hotkey", Guid.NewGuid().ToString("N"));

    public HotkeyTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void The_default_is_ctrl_alt_space_and_valid()
    {
        Assert.Equal(new Hotkey(Ctrl | Alt, 0x20), Hotkey.Default);
        Assert.Equal("Ctrl+Alt+Space", Hotkey.Default.ToString());
        Assert.Equal(HotkeyError.None, Hotkey.Default.Validate());
        Assert.Equal(new SelectionHotkeySetting(true, Hotkey.Default), AppSettings.Default.SelectionHotkey);
    }

    public static TheoryData<HotkeyModifiers, int, HotkeyError> Rules() => new()
    {
        { Ctrl | Alt, 'W', HotkeyError.None },
        { Ctrl | Shift, '7', HotkeyError.None },
        { Alt, 0x70, HotkeyError.None },                 // Alt+F1
        { Ctrl | Alt | Shift, 0x87, HotkeyError.None },  // F24
        { Ctrl, 0x24, HotkeyError.None },                // Ctrl+Home
        { Shift, 'W', HotkeyError.NeedsCtrlOrAlt },
        { HotkeyModifiers.None, 0x70, HotkeyError.NeedsCtrlOrAlt },
        { Ctrl | Alt, 0x7B, HotkeyError.KeyNotAllowed },  // F12: reserved for debuggers by Windows
        { Ctrl | Alt, 0x1B, HotkeyError.KeyNotAllowed },  // Esc
        { Ctrl | Alt, 0x09, HotkeyError.KeyNotAllowed },  // Tab
        { Ctrl | Alt, 0x0D, HotkeyError.KeyNotAllowed },  // Enter
        { Ctrl | Alt, 0x11, HotkeyError.KeyNotAllowed },  // Ctrl alone
        { Ctrl | Alt, 0x25, HotkeyError.KeyNotAllowed },  // arrow keys drive the wheel
        { Ctrl | (HotkeyModifiers)0x8, 'W', HotkeyError.KeyNotAllowed }, // the Windows key isn't offered
        { Alt, 0x20, HotkeyError.Reserved },              // window menu
        { Alt | Shift, 0x20, HotkeyError.Reserved },
        { Alt, 0x73, HotkeyError.Reserved },              // Alt+F4
        { Ctrl | Alt, 0x2E, HotkeyError.Reserved },       // Ctrl+Alt+Delete
    };

    [Theory]
    [MemberData(nameof(Rules))]
    public void Rules_of_decision_b(HotkeyModifiers modifiers, int key, HotkeyError expected)
    {
        var error = new Hotkey(modifiers, key).Validate();
        Assert.Equal(expected, error);
        if (error != HotkeyError.None)
        {
            Assert.False(string.IsNullOrWhiteSpace(HotkeyPlan.Message(error)));
        }
    }

    [Theory]
    [InlineData("Ctrl+Alt+Space", "Ctrl+Alt+Space")]
    [InlineData("alt + ctrl + space", "Ctrl+Alt+Space")]
    [InlineData("Shift+Control+F7", "Ctrl+Shift+F7")]
    [InlineData("Ctrl+Alt+w", "Ctrl+Alt+W")]
    [InlineData("Ctrl+PageDown", "Ctrl+PageDown")]
    [InlineData("Alt+F24", "Alt+F24")]
    public void Text_round_trips_in_a_fixed_order(string text, string shown)
    {
        Assert.True(Hotkey.TryParse(text, out var h));
        Assert.Equal(shown, h.ToString());
        Assert.True(Hotkey.TryParse(h.ToString(), out var again));
        Assert.Equal(h, again);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Ctrl+Alt")]           // no key
    [InlineData("Ctrl+Alt+A+B")]       // two keys
    [InlineData("Ctrl+Ctrl+A")]        // a modifier twice
    [InlineData("Ctrl+Alt+F12")]
    [InlineData("Ctrl+Alt+F25")]
    [InlineData("Ctrl+Alt+F0")]
    [InlineData("Ctrl+Alt+Escape")]
    [InlineData("Win+A")]
    [InlineData("Ctrl+Alt+ÄÖ")]
    [InlineData("Ctrl+Alt+Spacexxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx")]
    public void Anything_else_does_not_parse(string? text) => Assert.False(Hotkey.TryParse(text, out _));

    [Fact]
    public void The_setting_round_trips_and_an_invalid_hotkey_falls_back_to_the_default()
    {
        var store = new SettingsStore(Path.Combine(_dir, "s.json"));
        var custom = AppSettings.Default with { SelectionHotkey = new SelectionHotkeySetting(false, new Hotkey(Ctrl | Shift, 'K')) };
        store.Save(custom);
        Assert.Equal(custom.SelectionHotkey, store.Load().Settings.SelectionHotkey);

        var broken = AppSettings.Default with { SelectionHotkey = new SelectionHotkeySetting(false, new Hotkey(Alt, 0x73)) };
        Assert.Equal(new SelectionHotkeySetting(false, Hotkey.Default), broken.Normalized().SelectionHotkey); // off stays off
        Assert.Equal(SelectionHotkeySetting.Default, (AppSettings.Default with { SelectionHotkey = null! }).Normalized().SelectionHotkey);
    }

    [Fact]
    public void Settings_written_before_t10_get_the_hotkey_default()
    {
        var path = Path.Combine(_dir, "old.json");
        File.WriteAllText(path, "{\"WheelKey\":\"Shift\",\"ToolsWheelKey\":\"Ctrl\"}");
        Assert.Equal(SelectionHotkeySetting.Default, new SettingsStore(path).Load().Settings.SelectionHotkey);
    }

    // ---- What a selection leads to (decision C) ----

    [Fact]
    public void Real_files_open_the_wheel_and_virtual_items_are_left_out_as_in_a_drag()
    {
        var plan = HotkeyPlan.For(new ShellSelection(ShellSelectionStatus.Read, [new(@"C:\a.jpg"), new(null), new(@"C:\b.png"), new(@"c:\A.JPG"), new("")]));
        Assert.Equal(HotkeyOutcome.OpenWheel, plan.Outcome);
        Assert.Equal([@"C:\a.jpg", @"C:\b.png"], plan.Paths);
    }

    [Fact]
    public void Only_virtual_items_say_save_them_first_without_opening_the_wheel()
    {
        var plan = HotkeyPlan.For(new ShellSelection(ShellSelectionStatus.Read, [new(null), new("")]));
        Assert.Equal(HotkeyOutcome.NotSaved, plan.Outcome);
        Assert.Empty(plan.Paths);
        Assert.Equal("These items aren't saved as files. Save them first, then select them.", HotkeyPlan.Message(plan.Outcome));
    }

    [Theory]
    [InlineData(ShellSelectionStatus.NotExplorer, false, 0, HotkeyOutcome.NotExplorer, "Select files in File Explorer first, then press the shortcut.")]
    [InlineData(ShellSelectionStatus.NoAnswer, false, 0, HotkeyOutcome.NoAnswer, "File Explorer didn't answer. Try again.")]
    [InlineData(ShellSelectionStatus.Read, false, 0, HotkeyOutcome.NothingSelected, "Nothing is selected in File Explorer.")]
    [InlineData(ShellSelectionStatus.Read, true, 3, HotkeyOutcome.TooMany, "Too many items are selected. Select at most 1,000.")]
    public void Problems_become_a_notification_message(ShellSelectionStatus status, bool tooMany, int items, HotkeyOutcome outcome, string message)
    {
        var plan = HotkeyPlan.For(new ShellSelection(status, [.. Enumerable.Range(0, items).Select(i => new ShellItem($@"C:\{i}.jpg"))], tooMany));
        Assert.Equal(outcome, plan.Outcome);
        Assert.Empty(plan.Paths);
        Assert.Equal(message, HotkeyPlan.Message(outcome));
    }

    // ---- The wheel keys without a drag ----

    private const int LShift = 0xA0;
    private const int LCtrl = 0xA2;
    private const int LAlt = 0xA4;
    private const int Right = 0x27;
    private const int Enter = 0x0D;
    private const int Esc = 0x1B;

    private static long Ms(long ms) => ms * Stopwatch.Frequency / 1000;

    private static InteractionController New() => new(4, 4, ModifierKey.Shift, ModifierKey.Ctrl, TimeSpan.FromMilliseconds(400));

    private static ControllerOutput Key(InteractionController c, int vk, bool up, long ms) =>
        c.Handle(new InputEvent(up ? InputKind.KeyUp : InputKind.KeyDown, 0, 0, vk, Ms(ms)));

    [Fact]
    public void Without_the_hotkey_or_a_drag_wheel_keys_do_nothing()
    {
        var c = New();
        Assert.Equal(ControllerAction.None, Key(c, Right, false, 0).Action);
        Assert.False(c.KeyboardMode);
    }

    [Fact]
    public void After_the_hotkey_arrows_enter_and_esc_drive_the_wheel()
    {
        var c = New();
        c.NotifyOpenedByHotkey(WheelKind.Conversions);
        Assert.True(c.WheelOpen && c.KeyboardMode);
        Assert.Equal((ControllerAction.Navigate, 1), (Key(c, Right, false, 0).Action, Key(c, Right, false, 10).Step));
        Assert.Equal(ControllerAction.Apply, Key(c, Enter, false, 20).Action);
        Assert.Equal(ControllerAction.CancelWheel, Key(c, Esc, false, 30).Action);
        Assert.False(c.WheelOpen || c.KeyboardMode);
        Assert.Equal(ControllerAction.None, Key(c, Right, false, 40).Action); // closed: keys go back to normal
    }

    [Fact]
    public void Letting_go_of_the_hotkeys_own_ctrl_and_alt_is_never_a_tap()
    {
        var c = New();
        Key(c, LCtrl, false, 0);   // Ctrl+Alt held for the hotkey...
        Key(c, LAlt, false, 5);
        c.NotifyOpenedByHotkey(WheelKind.Conversions);
        Assert.Equal(ControllerAction.None, Key(c, LAlt, true, 60).Action);
        Assert.Equal(ControllerAction.None, Key(c, LCtrl, true, 80).Action); // ...released: no switch to File tools
        Assert.Equal(WheelKind.Conversions, c.OpenWheelKind);
    }

    [Fact]
    public void Tapping_the_file_tools_key_switches_wheels_and_back()
    {
        var c = New();
        c.NotifyOpenedByHotkey(WheelKind.Conversions);
        Key(c, LCtrl, false, 100);
        var o = Key(c, LCtrl, true, 150);
        Assert.Equal((ControllerAction.SwitchWheel, WheelKind.Tools), (o.Action, o.Wheel));
        Key(c, LShift, false, 300);
        Assert.Equal(WheelKind.Conversions, Key(c, LShift, true, 350).Wheel);
    }

    [Fact]
    public void Closing_the_hotkey_wheel_ends_keyboard_mode()
    {
        var c = New();
        c.NotifyOpenedByHotkey(WheelKind.Tools);
        c.NotifyWheelClosed();
        Assert.False(c.KeyboardMode);
        Assert.Equal(ControllerAction.None, Key(c, Enter, false, 0).Action);
    }
}

/// <summary>Owner decision 2026-11-04 (option C): the default falls back to Ctrl+Alt+Shift+Space when
/// another app has it; any other shortcut is never swapped.</summary>
public class HotkeyFallbackTests
{
    [Fact]
    public void The_fallback_is_ctrl_alt_shift_space_and_valid()
    {
        Assert.Equal("Ctrl+Alt+Shift+Space", Hotkey.Fallback.ToString());
        Assert.Equal(HotkeyError.None, Hotkey.Fallback.Validate());
    }

    [Fact]
    public void Only_the_default_has_a_fallback()
    {
        Assert.Equal([Hotkey.Default, Hotkey.Fallback], SelectionHotkeySetting.Default.Candidates);
        var mine = new Hotkey(HotkeyModifiers.Ctrl | HotkeyModifiers.Shift, 'K');
        Assert.Equal([mine], new SelectionHotkeySetting(true, mine).Candidates);
        Assert.Empty((SelectionHotkeySetting.Default with { Enabled = false }).Candidates);
    }
}

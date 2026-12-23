using System.Diagnostics;
using WheelConvt.Core.Interaction;
using WheelConvt.Core.Settings;
using WheelConvt.Core.Wheel;

namespace WheelConvt.Core.Tests;

public class FileActionTests
{
    private static InteractionController Controller() => new(4, 4, ModifierKey.Shift, ModifierKey.Ctrl, TimeSpan.FromMilliseconds(400)) { ActionsKey = ModifierKey.Alt };
    private static long Ms(int value) => value * Stopwatch.Frequency / 1000;

    [Fact]
    public void Alt_tap_switches_all_three_wheels_but_holds_and_chords_do_not()
    {
        var c = Controller();
        c.Handle(new(InputKind.LeftDown, 0, 0, 0, 0));
        c.Handle(new(InputKind.Move, 10, 10, 0, Ms(10)));
        ControllerOutput Key(int key, int time, bool up = false) => c.Handle(new(up ? InputKind.KeyUp : InputKind.KeyDown, 0, 0, key, Ms(time)));
        Key(0xa4, 15);
        Assert.Equal(ControllerAction.None, Key(0xa4, 450, true).Action);
        Key(0xa2, 500);
        Key(0xa4, 510);
        Assert.Equal(ControllerAction.None, Key(0xa2, 520, true).Action);
        Assert.Equal(ControllerAction.None, Key(0xa4, 530, true).Action);
        Key(0xa4, 600);
        var open = Key(0xa4, 650, true);
        Assert.Equal((ControllerAction.OpenWheel, WheelKind.Actions), (open.Action, open.Wheel));
        Key(0xa2, 700);
        Assert.Equal(WheelKind.Tools, Key(0xa2, 750, true).Wheel);
        Key(0xa0, 800);
        Assert.Equal(WheelKind.Conversions, Key(0xa0, 850, true).Wheel);
        Key(0xa4, 900);
        Assert.Equal(ControllerAction.SwitchWheel, Key(0xa4, 950, true).Action);
    }

    [Fact]
    public void Modifier_held_before_the_drag_blocks_an_alt_chord()
    {
        var c = Controller();
        c.Handle(new(InputKind.KeyDown, 0, 0, 0xa2, 0));
        c.Handle(new(InputKind.LeftDown, 0, 0, 0, Ms(10)));
        c.Handle(new(InputKind.Move, 10, 10, 0, Ms(20)));
        c.Handle(new(InputKind.KeyDown, 0, 0, 0xa4, Ms(30)));
        Assert.Equal(ControllerAction.None, c.Handle(new(InputKind.KeyUp, 0, 0, 0xa4, Ms(40))).Action);
        c.Handle(new(InputKind.KeyUp, 0, 0, 0xa2, Ms(50)));
        c.Handle(new(InputKind.KeyDown, 0, 0, 0xa4, Ms(60)));
        Assert.Equal(WheelKind.Actions, c.Handle(new(InputKind.KeyUp, 0, 0, 0xa4, Ms(70))).Wheel);
    }

    [Theory]
    [InlineData(true, 399, false)]
    [InlineData(true, 400, true)]
    [InlineData(false, 700, false)]
    public void Touch_hold_requires_drag_threshold(bool touch, int delay, bool open)
    {
        var c = Controller();
        c.Handle(new(InputKind.LeftDown, 0, 0, 0, 0, touch));
        Assert.Equal(ControllerAction.None, c.Handle(new(InputKind.Move, 2, 3, 0, Ms(delay), touch)).Action);
        var result = c.Handle(new(InputKind.Move, 10, 0, 0, Ms(delay), touch));
        Assert.Equal(open ? ControllerAction.OpenWheel : ControllerAction.None, result.Action);
        Assert.Equal(ControllerAction.None, c.Handle(new(InputKind.Move, 20, 0, 0, Ms(delay + 1), touch)).Action);
    }

    [Fact]
    public void All_six_key_permutations_round_trip()
    {
        var keys = Enum.GetValues<ModifierKey>();
        foreach (var a in keys)
        {
            foreach (var b in keys.Where(b => b != a))
            {
                var s = AppSettings.Default with { WheelKey = a, ToolsWheelKey = b, ActionsWheelKey = keys.Single(k => k != a && k != b) };
                Assert.Equal(s, s.Normalized());
            }
        }
    }

    [Fact]
    public void All_actions_keep_mixed_paths_and_guard_destinations()
    {
        var root = Path.GetFullPath("photos");
        var file = Path.GetFullPath("special & 2.txt");
        Assert.Equal(root + Environment.NewLine + file, ActionPaths.ClipboardText([root, file, root]));
        Assert.Throws<ArgumentException>(() => ActionPaths.Normalize(["relative"]));
        Assert.Throws<ArgumentException>(() => ActionPaths.Normalize([Path.Combine(root, "*")]));
        Assert.False(ActionPaths.ValidDestination([root], Path.Combine(root, "sub"), false));
        Assert.False(ActionPaths.ValidDestination([file], Path.GetDirectoryName(file)!, true));
        Assert.False(ActionPaths.ValidDestination([root, Path.Combine(root, "sub")], file, false));
        Assert.True(ActionPaths.ValidDestination([root, file], root + " other", false));
        var model = FileActions.Model(2);
        Assert.Equal(6, model.Items.Count);
        Assert.All(model.Items, i => Assert.Equal([0, 1], i.FileIndexes));
        Assert.Empty(FileActions.Model(0).Items);
    }
}

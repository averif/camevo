using System.Diagnostics;
using WheelConvt.Core.Interaction;

namespace WheelConvt.Core.Tests;

public class DragDetectorTests
{
    [Fact]
    public void Move_within_threshold_does_not_start_drag()
    {
        var d = new DragDetector(4, 4);
        d.OnButtonDown(100, 100);
        Assert.Equal(DragTransition.None, d.OnMove(104, 96));
        Assert.Equal(DragPhase.Pressed, d.Phase);
    }

    [Fact]
    public void Move_past_threshold_on_either_axis_starts_drag_once()
    {
        var d = new DragDetector(4, 4);
        d.OnButtonDown(100, 100);
        Assert.Equal(DragTransition.Started, d.OnMove(100, 105));
        Assert.Equal(DragTransition.None, d.OnMove(200, 200));
        Assert.Equal(DragPhase.Dragging, d.Phase);
    }

    [Fact]
    public void Up_ends_drag_only_if_dragging()
    {
        var d = new DragDetector(4, 4);
        d.OnButtonDown(0, 0);
        Assert.Equal(DragTransition.None, d.OnButtonUp());
        d.OnButtonDown(0, 0);
        d.OnMove(50, 0);
        Assert.Equal(DragTransition.Ended, d.OnButtonUp());
        Assert.Equal(DragPhase.Idle, d.Phase);
    }

    [Fact]
    public void Move_without_button_is_ignored()
    {
        var d = new DragDetector(4, 4);
        Assert.Equal(DragTransition.None, d.OnMove(500, 500));
        Assert.Equal(DragPhase.Idle, d.Phase);
    }

    [Fact]
    public void Down_while_dragging_ends_previous_drag()
    {
        var d = new DragDetector(4, 4);
        d.OnButtonDown(0, 0);
        d.OnMove(50, 0);
        Assert.Equal(DragTransition.Ended, d.OnButtonDown(10, 10));
        Assert.Equal(DragPhase.Pressed, d.Phase);
    }

    [Fact]
    public void Extreme_coordinates_do_not_overflow()
    {
        var d = new DragDetector(4, 4);
        d.OnButtonDown(int.MinValue, 0);
        Assert.Equal(DragTransition.Started, d.OnMove(int.MaxValue, 0));
    }
}

public class TapDetectorTests
{
    private const int LShift = 0xA0;
    private const int RShift = 0xA1;
    private const int LCtrl = 0xA2;
    private const int LAlt = 0xA4;
    private const int KeyA = 0x41;

    private static TapDetector Shift() => new(ModifierKey.Shift, TimeSpan.FromMilliseconds(400));

    [Fact]
    public void Quick_press_and_release_is_a_tap()
    {
        var t = Shift();
        Assert.False(t.OnKey(LShift, isUp: false, 1000));
        Assert.True(t.OnKey(LShift, isUp: true, 1100));
    }

    [Fact]
    public void Right_shift_also_taps()
    {
        var t = Shift();
        t.OnKey(RShift, false, 0);
        Assert.True(t.OnKey(RShift, true, 50));
    }

    [Fact]
    public void Holding_longer_than_max_is_not_a_tap()
    {
        var t = Shift();
        t.OnKey(LShift, false, 1000);
        Assert.False(t.OnKey(LShift, true, 1401));
    }

    [Fact]
    public void Exactly_max_is_still_a_tap()
    {
        var t = Shift();
        t.OnKey(LShift, false, 1000);
        Assert.True(t.OnKey(LShift, true, 1400));
    }

    [Fact]
    public void Other_key_during_hold_cancels_tap()
    {
        var t = Shift();
        t.OnKey(LShift, false, 0);
        t.OnKey(KeyA, false, 10);
        t.OnKey(KeyA, true, 20);
        Assert.False(t.OnKey(LShift, true, 30));
    }

    [Fact]
    public void Other_modifier_during_hold_cancels_tap()
    {
        var t = Shift();
        t.OnKey(LShift, false, 0);
        t.OnKey(LCtrl, false, 10);
        Assert.False(t.OnKey(LShift, true, 30));
    }

    [Fact]
    public void Autorepeat_down_does_not_restart_timer()
    {
        var t = Shift();
        t.OnKey(LShift, false, 0);
        t.OnKey(LShift, false, 300);
        t.OnKey(LShift, false, 390);
        Assert.False(t.OnKey(LShift, true, 500));
    }

    [Fact]
    public void Up_without_down_is_not_a_tap()
    {
        var t = Shift();
        Assert.False(t.OnKey(LShift, true, 10));
    }

    [Fact]
    public void Reset_forgets_a_key_held_before_reset()
    {
        var t = Shift();
        t.OnKey(LShift, false, 0);
        t.Reset();
        Assert.False(t.OnKey(LShift, true, 50));
    }

    [Fact]
    public void Other_family_is_ignored()
    {
        var t = new TapDetector(ModifierKey.Alt, TimeSpan.FromMilliseconds(400));
        t.OnKey(LShift, false, 0);
        Assert.False(t.OnKey(LShift, true, 50));
        t.OnKey(LAlt, false, 100);
        Assert.True(t.OnKey(LAlt, true, 150));
    }

    [Fact]
    public void Clock_going_backwards_is_not_a_tap()
    {
        var t = Shift();
        t.OnKey(LShift, false, 1000);
        Assert.False(t.OnKey(LShift, true, 900));
    }

    [Theory]
    [InlineData(ModifierKey.Shift, 0x10, true)]
    [InlineData(ModifierKey.Shift, 0xA2, false)]
    [InlineData(ModifierKey.Ctrl, 0x11, true)]
    [InlineData(ModifierKey.Ctrl, 0xA3, true)]
    [InlineData(ModifierKey.Alt, 0x12, true)]
    [InlineData(ModifierKey.Alt, 0xA5, true)]
    [InlineData(ModifierKey.Alt, 0x41, false)]
    public void IsModifier_maps_virtual_keys(ModifierKey key, int vk, bool expected) =>
        Assert.Equal(expected, TapDetector.IsModifier(key, vk));
}

public class WheelGeometryTests
{
    private readonly WheelGeometry _g = new(4, 40, 140);

    [Theory]
    [InlineData(0, -100, 0)]   // top
    [InlineData(100, 0, 1)]    // right
    [InlineData(0, 100, 2)]    // bottom
    [InlineData(-100, 0, 3)]   // left
    [InlineData(60, -80, 0)]   // up-right, still top segment (< 45°)
    [InlineData(80, -60, 1)]   // up-right, right segment (> 45°)
    [InlineData(-60, -80, 0)]  // up-left, wraps to segment 0
    public void Hits_expected_segment(double dx, double dy, int expected)
    {
        var hit = _g.HitTest(dx, dy);
        Assert.Equal(WheelHitKind.Segment, hit.Kind);
        Assert.Equal(expected, hit.Index);
    }

    [Fact]
    public void Center_is_hub_and_far_is_outside()
    {
        Assert.Equal(WheelHit.Hub, _g.HitTest(0, 0));
        Assert.Equal(WheelHit.Hub, _g.HitTest(30, 0));
        Assert.Equal(WheelHit.Outside, _g.HitTest(141, 0));
        Assert.Equal(WheelHit.Outside, _g.HitTest(double.NaN, 0));
    }

    [Fact]
    public void Zero_segments_is_all_hub()
    {
        var g = new WheelGeometry(0, 40, 140);
        Assert.Equal(WheelHit.Hub, g.HitTest(100, 0));
    }

    [Fact]
    public void Every_point_on_a_dense_ring_maps_to_a_valid_index()
    {
        var g = new WheelGeometry(7, 40, 140);
        for (var deg = 0; deg < 360; deg++)
        {
            var a = deg * Math.PI / 180;
            var hit = g.HitTest(100 * Math.Sin(a), -100 * Math.Cos(a));
            Assert.Equal(WheelHitKind.Segment, hit.Kind);
            Assert.InRange(hit.Index, 0, 6);
        }
    }

    [Fact]
    public void Invalid_radii_throw() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new WheelGeometry(3, 50, 50));
}

public class InteractionControllerTests
{
    private const int LShift = 0xA0;
    private const int Esc = 0x1B;

    private static long Ms(long ms) => ms * Stopwatch.Frequency / 1000;

    private static InteractionController New() =>
        new(4, 4, ModifierKey.Shift, TimeSpan.FromMilliseconds(400));

    private static void StartDrag(InteractionController c)
    {
        c.Handle(new InputEvent(InputKind.LeftDown, 100, 100, 0, Ms(0)));
        c.Handle(new InputEvent(InputKind.Move, 150, 120, 0, Ms(10)));
    }

    [Fact]
    public void Tap_during_drag_opens_wheel_at_cursor()
    {
        var c = New();
        StartDrag(c);
        c.Handle(new InputEvent(InputKind.KeyDown, 0, 0, LShift, Ms(100)));
        var o = c.Handle(new InputEvent(InputKind.KeyUp, 0, 0, LShift, Ms(180)));
        Assert.Equal(ControllerAction.OpenWheel, o.Action);
        Assert.Equal((150, 120), (o.X, o.Y));
        Assert.Equal(Ms(180), o.TriggerTimestamp);
        Assert.True(c.WheelOpen);
    }

    [Fact]
    public void Tap_without_drag_does_nothing()
    {
        var c = New();
        c.Handle(new InputEvent(InputKind.KeyDown, 0, 0, LShift, Ms(0)));
        Assert.Equal(ControllerAction.None, c.Handle(new InputEvent(InputKind.KeyUp, 0, 0, LShift, Ms(50))).Action);
    }

    [Fact]
    public void Tap_while_only_pressed_not_dragging_does_nothing()
    {
        var c = New();
        c.Handle(new InputEvent(InputKind.LeftDown, 100, 100, 0, Ms(0)));
        c.Handle(new InputEvent(InputKind.KeyDown, 0, 0, LShift, Ms(10)));
        Assert.Equal(ControllerAction.None, c.Handle(new InputEvent(InputKind.KeyUp, 0, 0, LShift, Ms(50))).Action);
    }

    [Fact]
    public void Shift_held_before_drag_and_released_during_it_is_not_a_tap()
    {
        var c = New();
        c.Handle(new InputEvent(InputKind.KeyDown, 0, 0, LShift, Ms(0)));
        StartDrag(c);
        Assert.Equal(ControllerAction.None, c.Handle(new InputEvent(InputKind.KeyUp, 0, 0, LShift, Ms(50))).Action);
    }

    [Fact]
    public void Holding_shift_during_drag_is_left_to_explorer()
    {
        var c = New();
        StartDrag(c);
        c.Handle(new InputEvent(InputKind.KeyDown, 0, 0, LShift, Ms(100)));
        Assert.Equal(ControllerAction.None, c.Handle(new InputEvent(InputKind.KeyUp, 0, 0, LShift, Ms(900))).Action);
        Assert.False(c.WheelOpen);
    }

    [Fact]
    public void Second_tap_while_open_does_not_reopen()
    {
        var c = New();
        StartDrag(c);
        c.Handle(new InputEvent(InputKind.KeyDown, 0, 0, LShift, Ms(100)));
        c.Handle(new InputEvent(InputKind.KeyUp, 0, 0, LShift, Ms(150)));
        c.Handle(new InputEvent(InputKind.KeyDown, 0, 0, LShift, Ms(300)));
        Assert.Equal(ControllerAction.None, c.Handle(new InputEvent(InputKind.KeyUp, 0, 0, LShift, Ms(350))).Action);
    }

    [Fact]
    public void Esc_cancels_open_wheel()
    {
        var c = New();
        StartDrag(c);
        c.Handle(new InputEvent(InputKind.KeyDown, 0, 0, LShift, Ms(100)));
        c.Handle(new InputEvent(InputKind.KeyUp, 0, 0, LShift, Ms(150)));
        Assert.Equal(ControllerAction.CancelWheel, c.Handle(new InputEvent(InputKind.KeyDown, 0, 0, Esc, Ms(200))).Action);
        Assert.False(c.WheelOpen);
    }

    [Fact]
    public void Button_up_reports_drag_end()
    {
        var c = New();
        StartDrag(c);
        Assert.Equal(ControllerAction.DragEnded, c.Handle(new InputEvent(InputKind.LeftUp, 150, 120, 0, Ms(500))).Action);
    }

    [Fact]
    public void Watchdog_force_end_reports_drag_end_once()
    {
        var c = New();
        StartDrag(c);
        Assert.Equal(ControllerAction.DragEnded, c.ForceEndDrag(Ms(500)).Action);
        Assert.Equal(ControllerAction.None, c.ForceEndDrag(Ms(600)).Action);
    }

    private static InteractionController OpenWheel()
    {
        var c = New();
        StartDrag(c);
        c.Handle(new InputEvent(InputKind.KeyDown, 0, 0, LShift, Ms(100)));
        c.Handle(new InputEvent(InputKind.KeyUp, 0, 0, LShift, Ms(150)));
        return c;
    }

    [Theory]
    [InlineData(0x27, 1)]  // Right
    [InlineData(0x28, 1)]  // Down
    [InlineData(0x25, -1)] // Left
    [InlineData(0x26, -1)] // Up
    public void Arrow_keys_navigate_the_open_wheel(int vk, int step)
    {
        var o = OpenWheel().Handle(new InputEvent(InputKind.KeyDown, 0, 0, vk, Ms(300)));
        Assert.Equal(ControllerAction.Navigate, o.Action);
        Assert.Equal(step, o.Step);
    }

    [Fact]
    public void Enter_applies_the_highlighted_item() =>
        Assert.Equal(ControllerAction.Apply, OpenWheel().Handle(new InputEvent(InputKind.KeyDown, 0, 0, 0x0D, Ms(300))).Action);

    [Fact]
    public void Arrows_and_enter_do_nothing_when_the_wheel_is_closed()
    {
        var c = New();
        StartDrag(c);
        Assert.Equal(ControllerAction.None, c.Handle(new InputEvent(InputKind.KeyDown, 0, 0, 0x27, Ms(100))).Action);
        Assert.Equal(ControllerAction.None, c.Handle(new InputEvent(InputKind.KeyDown, 0, 0, 0x0D, Ms(120))).Action);
    }

    [Fact]
    public void Key_up_of_arrows_is_ignored() =>
        Assert.Equal(ControllerAction.None, OpenWheel().Handle(new InputEvent(InputKind.KeyUp, 0, 0, 0x27, Ms(300))).Action);

    [Fact]
    public void Changing_key_takes_effect()
    {
        var c = New();
        c.Key = ModifierKey.Ctrl;
        StartDrag(c);
        c.Handle(new InputEvent(InputKind.KeyDown, 0, 0, LShift, Ms(100)));
        Assert.Equal(ControllerAction.None, c.Handle(new InputEvent(InputKind.KeyUp, 0, 0, LShift, Ms(150))).Action);
        c.Handle(new InputEvent(InputKind.KeyDown, 0, 0, 0xA2, Ms(200)));
        Assert.Equal(ControllerAction.OpenWheel, c.Handle(new InputEvent(InputKind.KeyUp, 0, 0, 0xA2, Ms(250))).Action);
    }
}

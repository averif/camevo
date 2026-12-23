using System.Diagnostics;

namespace WheelConvt.Core.Interaction;

public enum InputKind
{
    LeftDown,
    LeftUp,
    Move,
    KeyDown,
    KeyUp,
}

/// <summary>
/// One low-level input event, copied out of a hook callback. Coordinates are physical screen
/// pixels. <see cref="Timestamp"/> is a <see cref="Stopwatch.GetTimestamp"/> value.
/// </summary>
public readonly record struct InputEvent(InputKind Kind, int X, int Y, int VirtualKey, long Timestamp, bool Touch = false);

public enum ControllerAction
{
    None,
    OpenWheel,
    DragEnded,
    CancelWheel,

    /// <summary>Arrow key while the wheel is open: move the highlight by <see cref="ControllerOutput.Step"/>.</summary>
    Navigate,

    /// <summary>Enter while the wheel is open: convert to the highlighted item.</summary>
    Apply,

    /// <summary>The other wheel's key was tapped while a wheel is open: show that wheel instead.</summary>
    SwitchWheel,
}

/// <summary>Which wheel a key opens (SPEC 2.1: Conversions, File tools; File actions).</summary>
public enum WheelKind
{
    Conversions,
    Tools,
    Actions,
}

/// <summary>One decision of the controller. <see cref="Wheel"/> is the wheel to open or switch to, or
/// the open one. <see cref="Vertical"/> is true for Up/Down (the File tools wheel uses them to move
/// into and out of the preset ring; the Conversions wheel treats them like Left/Right).</summary>
public readonly record struct ControllerOutput(ControllerAction Action, int X, int Y, long TriggerTimestamp, int Step = 0, WheelKind Wheel = WheelKind.Conversions, bool Vertical = false)
{
    public static readonly ControllerOutput Nothing = new(ControllerAction.None, 0, 0, 0);
}

/// <summary>
/// Pure state machine: drag detection + modifier tap → "open the wheel here", then keyboard control of
/// the open wheel (arrows choose, Enter applies, Esc cancels). The conversion, tools and actions keys switch wheels during a drag or selection session. Runs off the hook thread (events are queued), never
/// touches Win32 or UI.
/// </summary>
public sealed class InteractionController
{
    private const int VkEscape = 0x1B;
    private const int VkReturn = 0x0D;
    private const int VkLeft = 0x25;
    private const int VkUp = 0x26;
    private const int VkRight = 0x27;
    private const int VkDown = 0x28;

    private readonly DragDetector _drag;
    private readonly TimeSpan _maxTap;
    private TapDetector _tap;
    private TapDetector? _toolsTap;
    private TapDetector? _actionsTap;
    private long? _touchDown;
    private int _lastX;
    private int _lastY;

    public InteractionController(int dragThresholdX, int dragThresholdY, ModifierKey key, TimeSpan maxTap)
        : this(dragThresholdX, dragThresholdY, key, null, maxTap)
    {
    }

    public InteractionController(int dragThresholdX, int dragThresholdY, ModifierKey key, ModifierKey? toolsKey, TimeSpan maxTap)
    {
        _drag = new DragDetector(dragThresholdX, dragThresholdY);
        _maxTap = maxTap;
        _tap = new TapDetector(key, maxTap);
        ToolsKey = toolsKey;
    }

    public bool WheelOpen { get; private set; }

    /// <summary>The wheel that is open (meaningful while <see cref="WheelOpen"/>).</summary>
    public WheelKind OpenWheelKind { get; private set; }

    /// <summary>The File tools key, or null for no File tools wheel. Never the same as <see cref="Key"/>
    /// (Settings refuse that; a clash here turns the tools key off rather than guess).</summary>
    public ModifierKey? ToolsKey
    {
        get => _toolsTap?.Key;
        set => _toolsTap = value is { } k && k != Key ? new TapDetector(k, _maxTap) : null;
    }

    public ModifierKey? ActionsKey
    {
        get => _actionsTap?.Key;
        set => _actionsTap = value is { } k && k != Key && k != ToolsKey ? new TapDetector(k, _maxTap) : null;
    }

    public DragPhase DragPhase => _drag.Phase;

    public ModifierKey Key
    {
        get => _tap.Key;
        set
        {
            _tap = new TapDetector(value, _maxTap);
            if (_toolsTap?.Key == value)
            {
                _toolsTap = null; // never two wheels on one key; the caller sets ToolsKey next
            }
        }
    }

    public ControllerOutput Handle(InputEvent e)
    {
        switch (e.Kind)
        {
            case InputKind.LeftDown:
                _touchDown = e.Touch ? e.Timestamp : null;
                _lastX = e.X;
                _lastY = e.Y;
                return Ended(_drag.OnButtonDown(e.X, e.Y), e.Timestamp);

            case InputKind.Move:
                _lastX = e.X;
                _lastY = e.Y;
                if (_drag.OnMove(e.X, e.Y) == DragTransition.Started)
                {
                    // A modifier already held when the drag started must never count as a tap.
                    _tap.Reset();
                    _toolsTap?.Reset();
                    _actionsTap?.Reset();
                    if (!WheelOpen && _touchDown is { } down && Stopwatch.GetElapsedTime(down, e.Timestamp) >= TimeSpan.FromMilliseconds(400))
                    {
                        WheelOpen = true;
                        OpenWheelKind = WheelKind.Conversions;
                        return new ControllerOutput(ControllerAction.OpenWheel, _lastX, _lastY, e.Timestamp);
                    }
                }

                return ControllerOutput.Nothing;

            case InputKind.LeftUp:
                return Ended(_drag.OnButtonUp(), e.Timestamp);

            case InputKind.KeyDown:
            case InputKind.KeyUp:
                return HandleKey(e);

            default:
                return ControllerOutput.Nothing;
        }
    }

    /// <summary>Keys that control an open wheel: arrows choose, Enter applies, Esc cancels.</summary>
    public static (ControllerAction Action, int Step)? MapWheelKey(int virtualKey) => virtualKey switch
    {
        VkEscape => (ControllerAction.CancelWheel, 0),
        VkRight or VkDown => (ControllerAction.Navigate, +1),
        VkLeft or VkUp => (ControllerAction.Navigate, -1),
        VkReturn => (ControllerAction.Apply, 0),
        _ => null,
    };

    /// <summary>The UI closed the wheel (drop handled, watchdog, Esc, focus lost).</summary>
    public void NotifyWheelClosed()
    {
        WheelOpen = false;
        KeyboardMode = false;
    }

    /// <summary>True while a wheel opened by the selection hotkey is open (no drag): wheel keys and the
    /// wheel-switching taps work without a drag (T10).</summary>
    public bool KeyboardMode { get; private set; }

    /// <summary>The selection hotkey opened <paramref name="kind"/>. Keys still held from the hotkey
    /// itself (Ctrl, Alt) never count as a tap.</summary>
    public void NotifyOpenedByHotkey(WheelKind kind)
    {
        WheelOpen = true;
        OpenWheelKind = kind;
        KeyboardMode = true;
        _tap.Reset();
        _toolsTap?.Reset();
        _actionsTap?.Reset();
    }

    public void NotifyShelfDrag()
    {
        WheelOpen = true;
        OpenWheelKind = WheelKind.Conversions;
        KeyboardMode = false;
    }

    /// <summary>Watchdog: the button is no longer physically held but we missed the up event.</summary>
    public ControllerOutput ForceEndDrag(long timestamp) => Ended(_drag.Reset(), timestamp);

    private ControllerOutput HandleKey(InputEvent e)
    {
        // Track chord state across drag boundaries. In particular AltGr can
        // generate a Ctrl down before the drag and an Alt tap during it.
        var isUp = e.Kind == InputKind.KeyUp;
        var ms = e.Timestamp * 1000 / Stopwatch.Frequency;
        var conversions = _tap.OnKey(e.VirtualKey, isUp, ms);
        var tools = _toolsTap?.OnKey(e.VirtualKey, isUp, ms) ?? false;
        var actions = _actionsTap?.OnKey(e.VirtualKey, isUp, ms) ?? false;
        if (_drag.Phase != DragPhase.Dragging && !KeyboardMode)
        {
            return ControllerOutput.Nothing;
        }

        if (!isUp && WheelOpen && MapWheelKey(e.VirtualKey) is { } key)
        {
            if (key.Action == ControllerAction.CancelWheel)
            {
                WheelOpen = false;
                KeyboardMode = false;
            }

            return new ControllerOutput(key.Action, _lastX, _lastY, e.Timestamp, key.Step, OpenWheelKind, IsVertical(e.VirtualKey));
        }

        WheelKind? tapped = conversions ? WheelKind.Conversions : tools ? WheelKind.Tools : actions ? WheelKind.Actions : null;
        if (tapped is not { } kind)
        {
            return ControllerOutput.Nothing;
        }

        if (!WheelOpen)
        {
            WheelOpen = true;
            OpenWheelKind = kind;
            return new ControllerOutput(ControllerAction.OpenWheel, _lastX, _lastY, e.Timestamp, Wheel: kind);
        }

        if (kind != OpenWheelKind)
        {
            OpenWheelKind = kind;
            return new ControllerOutput(ControllerAction.SwitchWheel, _lastX, _lastY, e.Timestamp, Wheel: kind);
        }

        return ControllerOutput.Nothing; // the open wheel's own key: nothing to do
    }

    /// <summary>Up and Down (the File tools wheel moves into and out of the preset ring with them).</summary>
    public static bool IsVertical(int virtualKey) => virtualKey is VkUp or VkDown;

    private ControllerOutput Ended(DragTransition t, long timestamp) =>
        t == DragTransition.Ended
            ? new ControllerOutput(ControllerAction.DragEnded, _lastX, _lastY, timestamp)
            : ControllerOutput.Nothing;
}

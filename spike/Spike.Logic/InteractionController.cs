using System.Diagnostics;

namespace Spike.Logic;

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
public readonly record struct InputEvent(InputKind Kind, int X, int Y, int VirtualKey, long Timestamp);

public enum ControllerAction
{
    None,
    OpenWheel,
    DragEnded,
    CancelWheel,
}

public readonly record struct ControllerOutput(ControllerAction Action, int X, int Y, long TriggerTimestamp)
{
    public static readonly ControllerOutput Nothing = new(ControllerAction.None, 0, 0, 0);
}

/// <summary>
/// Pure state machine for the spike: drag detection + modifier tap → "open the wheel here".
/// Runs off the hook thread (events are queued), never touches Win32 or UI.
/// </summary>
public sealed class InteractionController
{
    private const int VkEscape = 0x1B;

    private readonly DragDetector _drag;
    private readonly TimeSpan _maxTap;
    private TapDetector _tap;
    private int _lastX;
    private int _lastY;

    public InteractionController(int dragThresholdX, int dragThresholdY, ModifierKey key, TimeSpan maxTap)
    {
        _drag = new DragDetector(dragThresholdX, dragThresholdY);
        _maxTap = maxTap;
        _tap = new TapDetector(key, maxTap);
    }

    public bool WheelOpen { get; private set; }

    public DragPhase DragPhase => _drag.Phase;

    public ModifierKey Key
    {
        get => _tap.Key;
        set => _tap = new TapDetector(value, _maxTap);
    }

    public ControllerOutput Handle(InputEvent e)
    {
        switch (e.Kind)
        {
            case InputKind.LeftDown:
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

    /// <summary>The UI closed the wheel (drop handled, watchdog, Esc).</summary>
    public void NotifyWheelClosed() => WheelOpen = false;

    /// <summary>Watchdog: the button is no longer physically held but we missed the up event.</summary>
    public ControllerOutput ForceEndDrag(long timestamp) => Ended(_drag.Reset(), timestamp);

    private ControllerOutput HandleKey(InputEvent e)
    {
        if (_drag.Phase != DragPhase.Dragging)
        {
            return ControllerOutput.Nothing;
        }

        var isUp = e.Kind == InputKind.KeyUp;
        if (!isUp && e.VirtualKey == VkEscape && WheelOpen)
        {
            WheelOpen = false;
            return new ControllerOutput(ControllerAction.CancelWheel, _lastX, _lastY, e.Timestamp);
        }

        var ms = e.Timestamp * 1000 / Stopwatch.Frequency;
        if (_tap.OnKey(e.VirtualKey, isUp, ms) && !WheelOpen)
        {
            WheelOpen = true;
            return new ControllerOutput(ControllerAction.OpenWheel, _lastX, _lastY, e.Timestamp);
        }

        return ControllerOutput.Nothing;
    }

    private ControllerOutput Ended(DragTransition t, long timestamp) =>
        t == DragTransition.Ended
            ? new ControllerOutput(ControllerAction.DragEnded, _lastX, _lastY, timestamp)
            : ControllerOutput.Nothing;
}

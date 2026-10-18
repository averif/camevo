namespace WheelConvt.Core.Interaction;

public enum DragPhase
{
    Idle,
    Pressed,
    Dragging,
}

public enum DragTransition
{
    None,
    Started,
    Ended,
}

/// <summary>
/// Turns raw left-button and move events (physical screen pixels) into "a drag is in progress".
/// A drag starts when the pointer moves more than the system drag threshold (SM_CXDRAG / SM_CYDRAG)
/// away from the button-down point on either axis. It only tells us that *some* drag is happening;
/// whether it carries files is learned later from the OLE data object.
/// </summary>
public sealed class DragDetector
{
    private readonly int _thresholdX;
    private readonly int _thresholdY;
    private int _downX;
    private int _downY;

    public DragDetector(int thresholdX, int thresholdY)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(thresholdX);
        ArgumentOutOfRangeException.ThrowIfNegative(thresholdY);
        _thresholdX = thresholdX;
        _thresholdY = thresholdY;
    }

    public DragPhase Phase { get; private set; } = DragPhase.Idle;

    public DragTransition OnButtonDown(int x, int y)
    {
        // A second down without an up (lost up event, e.g. the up happened over an elevated window
        // our hook cannot see) ends any previous drag before starting over.
        var transition = Phase == DragPhase.Dragging ? DragTransition.Ended : DragTransition.None;
        Phase = DragPhase.Pressed;
        _downX = x;
        _downY = y;
        return transition;
    }

    public DragTransition OnMove(int x, int y)
    {
        if (Phase != DragPhase.Pressed)
        {
            return DragTransition.None;
        }

        if (Math.Abs((long)x - _downX) > _thresholdX || Math.Abs((long)y - _downY) > _thresholdY)
        {
            Phase = DragPhase.Dragging;
            return DragTransition.Started;
        }

        return DragTransition.None;
    }

    public DragTransition OnButtonUp()
    {
        var wasDragging = Phase == DragPhase.Dragging;
        Phase = DragPhase.Idle;
        return wasDragging ? DragTransition.Ended : DragTransition.None;
    }

    /// <summary>Forget everything (e.g. the watchdog saw the button is no longer held).</summary>
    public DragTransition Reset() => OnButtonUp();
}

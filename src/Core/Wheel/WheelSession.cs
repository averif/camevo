namespace WheelConvt.Core.Wheel;

public enum WheelSessionState
{
    /// <summary>Open, waiting for the drag data (first DragEnter) or for file inspection.</summary>
    Loading,

    /// <summary>Items (or a message) are shown.</summary>
    Ready,

    /// <summary>A conversion was started from this session (Enter or drop); the wheel only absorbs
    /// the rest of the drag.</summary>
    Applied,

    Closed,
}

/// <summary>
/// One opening of the wheel: its model, the highlighted item, and keyboard/drop handling. Pure state;
/// the UI only renders it. Highlight index -1 means nothing highlighted.
/// </summary>
public sealed class WheelSession
{
    public WheelSessionState State { get; private set; } = WheelSessionState.Loading;

    public WheelModel? Model { get; private set; }

    public int Highlighted { get; private set; } = -1;

    public int ItemCount => Model?.Items.Count ?? 0;

    public WheelItem? HighlightedItem => Highlighted >= 0 && Highlighted < ItemCount ? Model!.Items[Highlighted] : null;

    public bool AcceptsDrop => State == WheelSessionState.Ready && ItemCount > 0;

    public void SetModel(WheelModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (State is WheelSessionState.Closed or WheelSessionState.Applied)
        {
            return;
        }

        Model = model;
        Highlighted = -1;
        State = WheelSessionState.Ready;
    }

    /// <summary>Pointer over segment <paramref name="index"/> (or -1 for hub/outside).</summary>
    public void Hover(int index)
    {
        if (State == WheelSessionState.Ready)
        {
            Highlighted = index >= 0 && index < ItemCount ? index : -1;
        }
    }

    /// <summary>Arrow keys: move the highlight, wrapping around. From nothing, +1 starts at the first
    /// item and -1 at the last.</summary>
    public void Navigate(int step)
    {
        if (State != WheelSessionState.Ready || ItemCount == 0 || step == 0)
        {
            return;
        }

        Highlighted = Highlighted < 0
            ? (step > 0 ? 0 : ItemCount - 1)
            : (((Highlighted + step) % ItemCount) + ItemCount) % ItemCount;
    }

    /// <summary>Enter, or a drop on a segment: returns the item to convert to, or null if none.</summary>
    public WheelItem? Apply(int? droppedOn = null)
    {
        if (!AcceptsDrop)
        {
            return null;
        }

        if (droppedOn is { } i)
        {
            Hover(i);
        }

        var item = HighlightedItem;
        if (item is not null)
        {
            State = WheelSessionState.Applied;
        }

        return item;
    }

    public void Close() => State = WheelSessionState.Closed;
}

namespace WheelConvt.Core.Interaction;

/// <summary>
/// What a drag carries, read ONCE per wheel session (decision log) and cached, including a failure.
/// <see cref="Files"/> are real paths from CF_HDROP. Empty files and a non-null <see cref="ReadError"/>
/// mean "no real files" (web drags, virtual files), shown as "Save the file first, then drag it".
/// </summary>
public sealed record DragPayload(IReadOnlyList<string> Files, int? ReadError)
{
    public static DragPayload None { get; } = new([], null);

    public bool HasFiles => Files.Count > 0;
}

/// <summary>Effects we ever hand back to the drag source. Never Move: that would let the source
/// delete the user's original after the drop.</summary>
public enum DropFeedback
{
    None,
    Copy,
}

/// <summary>Receives drop-target events on the UI thread. Coordinates are physical screen pixels.</summary>
public interface IDropSink
{
    DropFeedback OnEnter(DragPayload payload, int x, int y);

    DropFeedback OnOver(int x, int y);

    void OnLeave();

    void OnDrop(DragPayload payload, int x, int y);
}

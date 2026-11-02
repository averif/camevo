namespace WheelConvt.Core.Interaction;

/// <summary>How reading File Explorer's selection went (T10).</summary>
public enum ShellSelectionStatus
{
    /// <summary>The selection was read (it may contain items without a file path).</summary>
    Read,

    /// <summary>The window in front is not File Explorer or the Desktop.</summary>
    NotExplorer,

    /// <summary>File Explorer didn't answer in time, or reading failed.</summary>
    NoAnswer,
}

/// <summary>One selected item: its real file-system path, or null for a virtual item (a phone, zip
/// contents, search results without a path, the Recycle Bin).</summary>
public sealed record ShellItem(string? FileSystemPath);

public sealed record ShellSelection(ShellSelectionStatus Status, IReadOnlyList<ShellItem> Items, bool TooMany = false)
{
    /// <summary>The most items read from one selection; more is reported instead of read.</summary>
    public const int MaxItems = 1000;

    public static ShellSelection NotExplorer { get; } = new(ShellSelectionStatus.NotExplorer, []);

    public static ShellSelection NoAnswer { get; } = new(ShellSelectionStatus.NoAnswer, []);
}

/// <summary>What the hotkey does with a selection (decision C: problems go to the notification).</summary>
public enum HotkeyOutcome
{
    /// <summary>Open the wheel for <see cref="HotkeyPlan.Paths"/>; the wheel itself then says "Folders
    /// aren't supported yet" or "No supported images", exactly as for a drag.</summary>
    OpenWheel,

    /// <summary>Only virtual items (a phone, zip contents): nothing is a real file to convert.</summary>
    NotSaved,

    NotExplorer,

    NothingSelected,

    TooMany,

    NoAnswer,
}

public sealed record HotkeyPlan(HotkeyOutcome Outcome, IReadOnlyList<string> Paths)
{
    /// <summary>Turns a selection into the same list of paths a drag would carry. Virtual items are
    /// left out, as a drag leaves them out of its file list.</summary>
    public static HotkeyPlan For(ShellSelection selection)
    {
        ArgumentNullException.ThrowIfNull(selection);
        return selection switch
        {
            { Status: ShellSelectionStatus.NotExplorer } => new(HotkeyOutcome.NotExplorer, []),
            { Status: not ShellSelectionStatus.Read } => new(HotkeyOutcome.NoAnswer, []),
            { TooMany: true } => new(HotkeyOutcome.TooMany, []),
            { Items.Count: 0 } => new(HotkeyOutcome.NothingSelected, []),
            _ => WithPaths([.. selection.Items.Select(i => i.FileSystemPath).OfType<string>().Where(p => p.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)]),
        };

        static HotkeyPlan WithPaths(List<string> paths) => paths.Count == 0 ? new(HotkeyOutcome.NotSaved, []) : new(HotkeyOutcome.OpenWheel, paths);
    }

    public static string Message(HotkeyOutcome outcome) =>
        outcome == HotkeyOutcome.OpenWheel ? string.Empty : UserMessages.Text($"Hotkey_{outcome}");

    public static string Message(HotkeyError error) =>
        error == HotkeyError.None ? string.Empty : UserMessages.Text($"HotkeyError_{error}");
}

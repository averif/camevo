namespace WheelConvt.Core.Pipeline;

/// <summary>Moves files to the Recycle Bin. Implementations must never delete permanently.</summary>
public interface IRecycleBin
{
    /// <summary>True if <paramref name="path"/> is on a drive with a Recycle Bin.</summary>
    bool IsAvailableFor(string path);

    /// <summary>Recycles the file; returns false if it could not be recycled (it stays where it is).</summary>
    bool TryRecycle(string path);
}

public enum UndoOutcome
{
    Recycled,

    /// <summary>The output was changed after we created it (edited, replaced); left alone.</summary>
    ChangedSinceCreated,

    /// <summary>Already gone (moved or deleted by the user).</summary>
    Missing,

    /// <summary>No Recycle Bin for that location (e.g. some network or removable drives); left alone
    /// rather than deleted permanently.</summary>
    NoRecycleBin,

    Failed,
}

public sealed record UndoResult(string Path, UndoOutcome Outcome);

/// <summary>Undo after a conversion: only files this batch created, only if unchanged since.</summary>
public static class Undo
{
    public static IReadOnlyList<UndoResult> Run(BatchSummary summary, IRecycleBin bin)
    {
        ArgumentNullException.ThrowIfNull(summary);
        ArgumentNullException.ThrowIfNull(bin);
        var results = new List<UndoResult>();
        foreach (var created in summary.Created)
        {
            var path = created.OutputPath!;
            UndoOutcome outcome;
            try
            {
                outcome = UndoOne(created, path, bin);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The file vanished, is locked, or its drive went away mid-check: leave it, carry on.
                outcome = UndoOutcome.Failed;
            }

            results.Add(new UndoResult(path, outcome));
        }

        return results;
    }

    private static UndoOutcome UndoOne(FileResult created, string path, IRecycleBin bin)
    {
        var info = new FileInfo(path);
        if (!info.Exists)
        {
            return UndoOutcome.Missing;
        }

        if (info.Length != created.OutputLength || info.LastWriteTimeUtc != created.OutputWrittenUtc)
        {
            return UndoOutcome.ChangedSinceCreated;
        }

        if (!bin.IsAvailableFor(path))
        {
            return UndoOutcome.NoRecycleBin;
        }

        return bin.TryRecycle(path) ? UndoOutcome.Recycled : UndoOutcome.Failed;
    }
}

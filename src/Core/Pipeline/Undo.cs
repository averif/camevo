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
            var info = new FileInfo(path);
            if (!info.Exists)
            {
                results.Add(new UndoResult(path, UndoOutcome.Missing));
            }
            else if (info.Length != created.OutputLength || info.LastWriteTimeUtc != created.OutputWrittenUtc)
            {
                results.Add(new UndoResult(path, UndoOutcome.ChangedSinceCreated));
            }
            else if (!bin.IsAvailableFor(path))
            {
                results.Add(new UndoResult(path, UndoOutcome.NoRecycleBin));
            }
            else
            {
                results.Add(new UndoResult(path, bin.TryRecycle(path) ? UndoOutcome.Recycled : UndoOutcome.Failed));
            }
        }

        return results;
    }
}

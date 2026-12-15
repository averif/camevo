using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;

namespace WheelConvt.Core.Wheel;

/// <summary>One dragged item as seen by the wheel: whether it is a folder and what its content is.
/// The path is carried for the conversion step only; Core never logs it.</summary>
public sealed record SelectedFile(string Path, bool IsDirectory, DetectionResult Detection, AudioSource? Audio = null, bool AudioUnavailable = false);

public enum SkipReason
{
    Folder,
    EmptyFile,
    Unrecognized,
    UnsupportedFormat,
    AlreadyInTargetFormat,
}

public sealed record SkippedFile(int Index, SkipReason Reason);

/// <summary>A wheel segment: converting to <see cref="Target"/> applies to <see cref="FileIndexes"/>;
/// <see cref="Skipped"/> lists files that will be reported as skipped for this target.</summary>
public sealed record WheelItem(ImageFormat? Target, IReadOnlyList<int> FileIndexes, IReadOnlyList<SkippedFile> Skipped, AudioFormat? AudioTarget = null)
{
    public string Label => AudioTarget?.Extension().ToUpperInvariant() ?? Target!.Value.Label();
}

/// <summary>Why the wheel has no segments. Mapped to user text by the App.</summary>
public enum WheelMessage
{
    None,

    /// <summary>The drag carried no real files ("Save the file first, then drag it").</summary>
    NoFilesInDrag,

    /// <summary>Only folders were dragged ("Folders aren't supported yet").</summary>
    FoldersNotSupported,

    /// <summary>Files were dragged but none can be converted.</summary>
    NoSupportedFiles,
    NoCommonTarget,
    NoAudio,
}

public sealed record WheelModel(IReadOnlyList<WheelItem> Items, WheelMessage Message, IReadOnlyList<SkippedFile> Unsupported)
{
    /// <summary>
    /// Builds the wheel for a selection. A target is offered if every convertible file whose format
    /// differs from the target has an enabled pair to it; files already in the target format are
    /// skipped for that target. Items follow the canonical format order. Nothing is hard-coded:
    /// the targets come from <paramref name="matrix"/>.
    /// </summary>
    public static WheelModel Build(IReadOnlyList<SelectedFile> files, CapabilityMatrix matrix)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(matrix);
        if (files.Count == 0)
        {
            return new WheelModel([], WheelMessage.NoFilesInDrag, []);
        }

        var unsupported = new List<SkippedFile>();
        var media = new List<(int Index, AudioSource Source)>();
        var convertible = new List<(int Index, ImageFormat Format)>();
        for (var i = 0; i < files.Count; i++)
        {
            var f = files[i];
            if (!f.IsDirectory && f.Audio is { } source)
            {
                media.Add((i, source));
                continue;
            }

            var reason = Classify(f, matrix);
            if (reason is { } r)
            {
                unsupported.Add(new SkippedFile(i, r));
            }
            else
            {
                convertible.Add((i, f.Detection.Format!.Value));
            }
        }

        if (media.Count > 0)
        {
            if (convertible.Count > 0)
            {
                return new WheelModel([], WheelMessage.NoCommonTarget, unsupported);
            }

            var audioItems = new List<WheelItem>();
            foreach (var target in AudioConversion.Pairs.Select(p => p.To).Distinct().Order())
            {
                var eligible = media.Where(m => m.Source.Header != target.Header()).ToList();
                if (eligible.Count == 0 || !eligible.All(m => AudioConversion.Pairs.Contains(new AudioPair(m.Source.Header, target, m.Source.HasVideo))))
                {
                    continue;
                }

                var already = media.Where(m => m.Source.Header == target.Header())
                    .Select(m => new SkippedFile(m.Index, SkipReason.AlreadyInTargetFormat));
                audioItems.Add(new WheelItem(null, [.. eligible.Select(m => m.Index)], [.. unsupported, .. already], target));
            }

            return new WheelModel(audioItems, audioItems.Count == 0 ? WheelMessage.NoCommonTarget : WheelMessage.None, unsupported);
        }

        if (convertible.Count == 0)
        {
            if (files.Any(f => f.AudioUnavailable))
            {
                return new WheelModel([], WheelMessage.NoAudio, unsupported);
            }

            var message = unsupported.All(s => s.Reason == SkipReason.Folder)
                ? WheelMessage.FoldersNotSupported
                : WheelMessage.NoSupportedFiles;
            return new WheelModel([], message, unsupported);
        }

        var items = new List<WheelItem>();
        foreach (var target in matrix.Outputs)
        {
            var targets = convertible.Where(c => c.Format != target).ToList();
            if (targets.Count == 0 || !targets.All(c => matrix.IsEnabled(c.Format, target)))
            {
                continue;
            }

            var already = convertible
                .Where(c => c.Format == target)
                .Select(c => new SkippedFile(c.Index, SkipReason.AlreadyInTargetFormat));
            items.Add(new WheelItem(target, [.. targets.Select(t => t.Index)], [.. unsupported, .. already]));
        }

        return new WheelModel(items, items.Count == 0 ? WheelMessage.NoSupportedFiles : WheelMessage.None, unsupported);
    }

    private static SkipReason? Classify(SelectedFile f, CapabilityMatrix matrix)
    {
        if (f.IsDirectory)
        {
            return SkipReason.Folder;
        }

        return f.Detection.Outcome switch
        {
            DetectionOutcome.Empty => SkipReason.EmptyFile,
            DetectionOutcome.Unrecognized => SkipReason.Unrecognized,
            DetectionOutcome.Unsupported => SkipReason.UnsupportedFormat,
            DetectionOutcome.Recognized when f.Detection.Format is { } fmt && matrix.IsInput(fmt) => null,
            _ => SkipReason.UnsupportedFormat,
        };
    }
}

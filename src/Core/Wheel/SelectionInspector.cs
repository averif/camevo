using WheelConvt.Core.Formats;

namespace WheelConvt.Core.Wheel;

/// <summary>
/// Turns dragged paths into <see cref="SelectedFile"/>s: folder or file, and the file's real format
/// from its first 4 KB. Runs off the UI thread; never decodes anything.
/// </summary>
public static class SelectionInspector
{
    /// <summary>More files than this are inspected only up to the limit; the rest are skipped.</summary>
    public const int MaxFiles = 2_000;

    public static async Task<IReadOnlyList<SelectedFile>> InspectAsync(IReadOnlyList<string> paths, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var result = new List<SelectedFile>(Math.Min(paths.Count, MaxFiles));
        foreach (var path in paths.Take(MaxFiles))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Directory.Exists(path))
            {
                result.Add(new SelectedFile(path, IsDirectory: true, DetectionResult.Unrecognized));
                continue;
            }

            DetectionResult detection;
            try
            {
                await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.Asynchronous);
                detection = await FormatDetector.DetectAsync(stream, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Missing, locked or unreadable: shown as "not a supported image".
                detection = DetectionResult.Unrecognized;
            }

            result.Add(new SelectedFile(path, IsDirectory: false, detection));
        }

        return result;
    }
}

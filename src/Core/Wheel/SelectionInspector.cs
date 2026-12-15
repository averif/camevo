using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Output;

namespace WheelConvt.Core.Wheel;

/// <summary>
/// Turns dragged paths into <see cref="SelectedFile"/>s: folder or file, and the file's real format
/// from its first 4 KB. Runs off the UI thread; never decodes anything.
/// </summary>
public static class SelectionInspector
{
    /// <summary>More files than this are inspected only up to the limit; the rest are skipped.</summary>
    public const int MaxFiles = 2_000;

    public static async Task<IReadOnlyList<SelectedFile>> InspectAsync(IReadOnlyList<string> paths, CancellationToken cancellationToken,
        Func<FileStream, CancellationToken, Task<MediaInfo>>? probe = null)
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

        if (probe is not null)
        {
            var files = result.ToArray();
            var options = new ParallelOptions { MaxDegreeOfParallelism = 2, CancellationToken = cancellationToken };
            await Parallel.ForEachAsync(Enumerable.Range(0, files.Length), options, async (i, ct) =>
            {
                var file = files[i];
                if (file.Detection.Media is not { } header)
                {
                    return;
                }

                try
                {
                    await using var source = SourceFile.OpenRead(file.Path);
                    var info = await probe(source, ct).ConfigureAwait(false);
                    var video = info.HasVideo && VideoConversion.Pairs.Any(p => p.From == header);
                    var canExtract = !info.HasVideo || AudioConversion.Pairs.Any(p => p.HasVideo && p.From == header);
                    files[i] = file with
                    {
                        Video = video ? header : null,
                        Audio = info.HasAudio && canExtract ? AudioConversion.Resolve(header, info) : null,
                        AudioUnavailable = !info.HasAudio || !canExtract,
                    };
                }
                catch (Exception ex) when (ex is ConversionException or IOException or UnauthorizedAccessException)
                {
                    files[i] = file with { AudioUnavailable = true };
                }
            }).ConfigureAwait(false);
            return files;
        }

        return result;
    }
}

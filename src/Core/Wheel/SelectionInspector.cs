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
        Func<FileStream, CancellationToken, Task<MediaInfo>>? probe = null, IDataRunner? dataRunner = null)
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

            var readable = false;
            DetectionResult detection;
            try
            {
                await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.Asynchronous);
                detection = await FormatDetector.DetectAsync(stream, cancellationToken).ConfigureAwait(false);
                readable = true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Missing, locked or unreadable: shown as "not a supported image".
                detection = DetectionResult.Unrecognized;
            }

            result.Add(new SelectedFile(path, IsDirectory: false, detection, CanPack: readable && dataRunner is not null));
        }

        if (probe is not null || dataRunner is not null)
        {
            var files = result.ToArray();
            var options = new ParallelOptions { MaxDegreeOfParallelism = 2, CancellationToken = cancellationToken };
            await Parallel.ForEachAsync(Enumerable.Range(0, files.Length), options, async (i, ct) =>
            {
                var file = files[i];
                if (file.CanPack && file.Detection.Media is null && file.Detection.Format is null &&
                    file.Detection.UnsupportedName != "PDF" && dataRunner is not null)
                {
                    try
                    {
                        await using var input = SourceFile.OpenRead(file.Path);
                        var answer = await dataRunner.RunDataAsync(DataJob.Inspect, input, ct).ConfigureAwait(false);
                        if (answer.Length == 1 && DataFormats.Pairs.Any(p => (byte)p.From == answer[0]))
                        {
                            files[i] = file with { Data = (DataFormat)answer[0] };
                        }
                    }
                    catch (Exception ex) when (ex is ConversionException or IOException or UnauthorizedAccessException)
                    {
                        // Keep the original unsupported detection. ZIP creation can still copy the bytes.
                        ct.ThrowIfCancellationRequested();
                    }

                    return;
                }

                if (file.Detection.Media is not { } header || probe is null)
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

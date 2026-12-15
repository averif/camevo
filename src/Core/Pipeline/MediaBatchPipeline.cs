using WheelConvt.Core.Conversion;
using WheelConvt.Core.Output;
using WheelConvt.Core.Wheel;

namespace WheelConvt.Core.Pipeline;

/// <summary>Both engines recheck the locked input and consume the allowance once per conversion.</summary>
public sealed class MediaBatchPipeline(IConverter<AudioPair, AudioRequest> audio, IConverter<VideoPair, VideoRequest> video,
    IOutputFileFactory outputs, int maxParallel)
{
    public Task<BatchSummary> RunAsync(WheelItem item, IReadOnlyList<SelectedFile> files, OutputLocation location,
        string? outputFolder, IProgress<BatchProgress> progress, CancellationToken cancellationToken)
    {
        if ((item.AudioTarget is null) == (item.VideoTarget is null) || item.Target is not null)
        {
            throw new ArgumentException("Expected one media target.", nameof(item));
        }

        if (location == OutputLocation.ChosenFolder)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(outputFolder);
        }

        var selected = item.FileIndexes.ToHashSet();
        var skipped = item.Skipped.ToDictionary(s => s.Index, s => s.Reason);
        return BatchPipeline.RunFilesAsync([.. files.Select(f => f.Path)], maxParallel, progress, cancellationToken, ConvertAsync);

        async Task<FileResult> ConvertAsync(int index, string path, CancellationToken ct)
        {
            if (!selected.Contains(index))
            {
                return new FileResult(index, FileOutcome.Skipped, MediaSkip: skipped[index]);
            }

            try
            {
                var folder = location == OutputLocation.ChosenFolder ? outputFolder! : Path.GetDirectoryName(Path.GetFullPath(path))!;
                await using var input = SourceFile.OpenRead(path);
                using var output = outputs.Create(folder);
                var stages = new Progress<ConversionProgress>();
                IEnumerable<string> candidates;
                if (item.VideoTarget is { } movie)
                {
                    await video.ConvertAsync(new VideoRequest(input, movie, output), stages, ct).ConfigureAwait(false);
                    candidates = OutputNamer.Candidates(path, folder, movie);
                }
                else
                {
                    var sound = item.AudioTarget!.Value;
                    await audio.ConvertAsync(new AudioRequest(input, sound, output), stages, ct).ConfigureAwait(false);
                    candidates = OutputNamer.Candidates(path, folder, sound);
                }

                ct.ThrowIfCancellationRequested();
                var length = output.Stream.Length;
                var created = output.Commit(candidates);
                return new FileResult(index, FileOutcome.Succeeded, created, OutputLength: length, OutputWrittenUtc: File.GetLastWriteTimeUtc(created));
            }
            catch (ConversionException ex)
            {
                var outcome = ex.Code switch
                {
                    ConversionErrorCode.Cancelled => FileOutcome.Cancelled,
                    ConversionErrorCode.AllowanceExhausted => FileOutcome.Skipped,
                    _ => FileOutcome.Failed,
                };
                return new FileResult(index, outcome, Error: ex.Code);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return new FileResult(index, FileOutcome.Failed, Error: ConversionErrorCode.CannotWriteOutput);
            }
        }
    }
}

using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Output;
using WheelConvt.Core.Wheel;

namespace WheelConvt.Core.Pipeline;

/// <summary>The audio engine rechecks the locked input and consumes the allowance once per conversion.</summary>
public sealed class AudioBatchPipeline(IConverter<AudioPair, AudioRequest> engine, IOutputFileFactory outputs, int maxParallel)
{
    public Task<BatchSummary> RunAsync(WheelItem item, IReadOnlyList<SelectedFile> files, OutputLocation location,
        string? outputFolder, IProgress<BatchProgress> progress, CancellationToken cancellationToken)
    {
        var target = item.AudioTarget ?? throw new ArgumentException("Expected an audio target.", nameof(item));
        if (location == OutputLocation.ChosenFolder)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(outputFolder);
        }

        var selected = item.FileIndexes.ToHashSet();
        return BatchPipeline.RunFilesAsync([.. files.Select(f => f.Path)], maxParallel, progress, cancellationToken, ConvertAsync);

        async Task<FileResult> ConvertAsync(int index, string path, CancellationToken ct)
        {
            if (!selected.Contains(index))
            {
                return new FileResult(index, FileOutcome.Skipped);
            }

            try
            {
                var folder = location == OutputLocation.ChosenFolder ? outputFolder! : Path.GetDirectoryName(Path.GetFullPath(path))!;
                await using var input = SourceFile.OpenRead(path);
                using var output = outputs.Create(folder);
                await engine.ConvertAsync(new AudioRequest(input, target, output), new Progress<ConversionProgress>(), ct).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                var length = output.Stream.Length;
                var created = output.Commit(OutputNamer.Candidates(path, folder, target));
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

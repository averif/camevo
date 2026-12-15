using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Output;

namespace WheelConvt.Core.Pipeline;

/// <summary>Every conversion passes this gate (SPEC 2.5). Phase 1 ships <see cref="AlwaysAllowGate"/>.</summary>
public interface IAllowanceGate
{
    ValueTask<bool> TryConsumeAsync(CancellationToken cancellationToken);
}

public sealed class AlwaysAllowGate : IAllowanceGate
{
    public static AlwaysAllowGate Instance { get; } = new();

    public ValueTask<bool> TryConsumeAsync(CancellationToken cancellationToken) => ValueTask.FromResult(true);
}

public enum OutputLocation
{
    NextToOriginal,
    ChosenFolder,
}

public sealed record BatchRequest(
    IReadOnlyList<string> InputPaths,
    ImageFormat Target,
    ConversionOptions Options,
    OutputLocation Location = OutputLocation.NextToOriginal,
    string? OutputFolder = null);

public enum FileOutcome
{
    Succeeded,
    Failed,
    Skipped,
    Cancelled,
}

/// <summary>Result for one input. <see cref="OutputPath"/> is set on success, except for the other inputs
/// of a Combine: they succeeded, but the one PDF is carried by the first included input only, so it is
/// counted and undone once. <see cref="ToolSkip"/> says why a tool skipped the file.</summary>
public sealed record FileResult(
    int Index,
    FileOutcome Outcome,
    string? OutputPath = null,
    ConversionErrorCode? Error = null,
    IReadOnlyList<ConversionNote>? Notes = null,
    long OutputLength = 0,
    DateTime OutputWrittenUtc = default,
    ToolSkip? ToolSkip = null,
    Wheel.SkipReason? MediaSkip = null);

public sealed record BatchSummary(IReadOnlyList<FileResult> Files)
{
    public int Succeeded => Files.Count(f => f.Outcome == FileOutcome.Succeeded);

    public int Failed => Files.Count(f => f.Outcome == FileOutcome.Failed);

    public int Skipped => Files.Count(f => f.Outcome == FileOutcome.Skipped);

    public int Cancelled => Files.Count(f => f.Outcome == FileOutcome.Cancelled);

    /// <summary>The files written by this batch (one per output, so a Combine counts once).</summary>
    public IEnumerable<FileResult> Created => Files.Where(f => f.Outcome == FileOutcome.Succeeded && f.OutputPath is not null);
}

public readonly record struct BatchProgress(int Completed, int Total);

/// <summary>
/// Converts many files to one target with bounded parallelism. One bad file never stops the others;
/// cancel stops promptly and leaves no partial outputs (unfinished temp files delete themselves).
/// Pure orchestration: decoding happens in <see cref="IConversionRunner"/> (the sandboxed worker),
/// writing in <see cref="IOutputFileFactory"/>.
/// </summary>
public sealed class BatchPipeline(IConversionRunner runner, IOutputFileFactory outputs, IAllowanceGate gate, CapabilityMatrix matrix, int maxParallel)
{
    public async Task<BatchSummary> RunAsync(BatchRequest request, IProgress<BatchProgress> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(progress);
        if (request.Location == OutputLocation.ChosenFolder && string.IsNullOrWhiteSpace(request.OutputFolder))
        {
            throw new ArgumentException("An output folder is required.", nameof(request));
        }

        return await RunFilesAsync(request.InputPaths, maxParallel, progress, cancellationToken,
            (index, path, ct) => ConvertOneAsync(index, path, request, ct)).ConfigureAwait(false);
    }

    internal static async Task<BatchSummary> RunFilesAsync(IReadOnlyList<string> paths, int parallelism,
        IProgress<BatchProgress> progress, CancellationToken cancellationToken,
        Func<int, string, CancellationToken, Task<FileResult>> convert)
    {
        var results = new FileResult[paths.Count];
        var completed = 0;
        using var slots = new SemaphoreSlim(Math.Max(1, parallelism));
        var tasks = paths.Select(async (path, index) =>
        {
            FileResult result;
            try
            {
                await slots.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    result = await convert(index, path, cancellationToken).ConfigureAwait(false);
                }
                finally
                {
                    slots.Release();
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                result = new FileResult(index, FileOutcome.Cancelled);
            }

            results[index] = result;
            progress.Report(new BatchProgress(Interlocked.Increment(ref completed), results.Length));
        }).ToList();

        await Task.WhenAll(tasks).ConfigureAwait(false);
        return new BatchSummary(results);
    }

    private async Task<FileResult> ConvertOneAsync(int index, string path, BatchRequest request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!await gate.TryConsumeAsync(ct).ConfigureAwait(false))
        {
            return new FileResult(index, FileOutcome.Skipped, Error: ConversionErrorCode.AllowanceExhausted);
        }

        try
        {
            await using var source = SourceFile.OpenRead(path);

            // Detect again from the bytes we are about to convert: the file may have changed since the drag.
            var detected = await FormatDetector.DetectAsync(source, ct).ConfigureAwait(false);
            source.Position = 0;
            if (detected.Format is not { } from)
            {
                return new FileResult(index, FileOutcome.Failed, Error: detected.Outcome == DetectionOutcome.Empty ? ConversionErrorCode.Corrupt : ConversionErrorCode.UnsupportedFormat);
            }

            if (from == request.Target)
            {
                return new FileResult(index, FileOutcome.Skipped);
            }

            if (!matrix.IsEnabled(from, request.Target))
            {
                return new FileResult(index, FileOutcome.Failed, Error: ConversionErrorCode.UnsupportedFormat);
            }

            var folder = request.Location == OutputLocation.ChosenFolder
                ? request.OutputFolder!
                : Path.GetDirectoryName(Path.GetFullPath(path))!;

            using var output = outputs.Create(folder);
            var outcome = await runner.RunAsync(
                new ConversionJob(from, request.Target, request.Options),
                source,
                output.Stream,
                new Progress<ConversionProgress>(),
                ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();

            var length = output.Stream.Length;
            var created = output.Commit(OutputNamer.Candidates(path, folder, request.Target));
            return new FileResult(index, FileOutcome.Succeeded, created, Notes: outcome.Notes, OutputLength: length, OutputWrittenUtc: File.GetLastWriteTimeUtc(created));
        }
        catch (ConversionException ex) when (ex.Code == ConversionErrorCode.Cancelled)
        {
            return new FileResult(index, FileOutcome.Cancelled);
        }
        catch (ConversionException ex)
        {
            return new FileResult(index, FileOutcome.Failed, Error: ex.Code);
        }
        catch (IOException)
        {
            // Disk full, file vanished mid-read, network share dropped...
            return new FileResult(index, FileOutcome.Failed, Error: ConversionErrorCode.CannotWriteOutput);
        }
    }
}

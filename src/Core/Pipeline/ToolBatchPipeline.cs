using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Output;
using WheelConvt.Core.Tools;

namespace WheelConvt.Core.Pipeline;

public sealed record ToolBatchRequest(
    IReadOnlyList<string> InputPaths,
    ToolParameters Parameters,
    ConversionOptions Options,
    OutputLocation Location = OutputLocation.NextToOriginal,
    string? OutputFolder = null,
    bool KeepGivenOrder = false);

/// <summary>
/// Runs a tool on many files (PHASE2_PLAN.md section 4), with the same guarantees as conversions:
/// originals are only ever opened read-only, outputs go to a hidden temp file that is renamed to a free
/// name (never replacing anything, never an input's path), a skip leaves nothing behind, one bad file
/// never stops the others, cancel stops promptly. Same-format tools run per file in parallel; Combine
/// is one job over all eligible files in natural name order, producing one PDF carried by the first
/// included input, so the summary and Undo see it once.
/// </summary>
public sealed class ToolBatchPipeline(IToolRunner runner, IOutputFileFactory outputs, IAllowanceGate gate, ToolCatalog catalog, int maxParallel)
{
    public async Task<BatchSummary> RunAsync(ToolBatchRequest request, IProgress<BatchProgress> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(progress);
        if (request.Parameters.Validate() != ToolParameterError.None)
        {
            throw new ArgumentException("Invalid tool settings.", nameof(request));
        }

        if (request.Location == OutputLocation.ChosenFolder && string.IsNullOrWhiteSpace(request.OutputFolder))
        {
            throw new ArgumentException("An output folder is required.", nameof(request));
        }

        var tool = catalog.Find(request.Parameters.Tool) ?? throw new ArgumentException("Unknown tool.", nameof(request));
        return tool.Output == ToolOutputRule.Pdf
            ? await CombineAsync(tool, request, progress, cancellationToken).ConfigureAwait(false)
            : await PerFileAsync(tool, request, progress, cancellationToken).ConfigureAwait(false);
    }

    private string FolderFor(string path, ToolBatchRequest request) =>
        request.Location == OutputLocation.ChosenFolder ? request.OutputFolder! : Path.GetDirectoryName(Path.GetFullPath(path))!;

    private async Task<BatchSummary> PerFileAsync(ToolDeclaration tool, ToolBatchRequest request, IProgress<BatchProgress> progress, CancellationToken ct)
    {
        var results = new FileResult[request.InputPaths.Count];
        var completed = 0;
        using var slots = new SemaphoreSlim(Math.Max(1, maxParallel));
        var tasks = request.InputPaths.Select(async (path, index) =>
        {
            FileResult result;
            try
            {
                await slots.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    result = await OneAsync(tool, index, path, request, ct).ConfigureAwait(false);
                }
                finally
                {
                    slots.Release();
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                result = new FileResult(index, FileOutcome.Cancelled);
            }

            results[index] = result;
            progress.Report(new BatchProgress(Interlocked.Increment(ref completed), results.Length));
        }).ToList();

        await Task.WhenAll(tasks).ConfigureAwait(false);
        return new BatchSummary(results);
    }

    private async Task<FileResult> OneAsync(ToolDeclaration tool, int index, string path, ToolBatchRequest request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!await gate.TryConsumeAsync(ct).ConfigureAwait(false))
        {
            return new FileResult(index, FileOutcome.Skipped, Error: ConversionErrorCode.AllowanceExhausted);
        }

        try
        {
            await using var source = SourceFile.OpenRead(path);
            var (from, failure) = await DetectAsync(source, tool, ct).ConfigureAwait(false);
            if (failure is { } f)
            {
                return new FileResult(index, FileOutcome.Failed, Error: f);
            }

            var folder = FolderFor(path, request);
            var target = ToolOutput.FormatFor(tool.Output, from);
            using var output = outputs.Create(folder);
            var outcome = await runner.RunAsync(new ToolJob(request.Parameters, [from], request.Options), [source], output.Stream, new Progress<ConversionProgress>(), ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            if (outcome.Skipped is { } skip)
            {
                return new FileResult(index, FileOutcome.Skipped, Notes: outcome.Notes, ToolSkip: skip); // temp file discarded
            }

            var length = output.Stream.Length;
            var created = output.Commit(ToolNaming.Candidates([path], folder, target, request.Parameters));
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
            return new FileResult(index, FileOutcome.Failed, Error: ConversionErrorCode.CannotWriteOutput);
        }
    }

    /// <summary>The format from the bytes (the file may have changed since the drag), or why the tool can't take it.</summary>
    private static async Task<(ImageFormat Format, ConversionErrorCode? Failure)> DetectAsync(Stream source, ToolDeclaration tool, CancellationToken ct)
    {
        var detected = await FormatDetector.DetectAsync(source, ct).ConfigureAwait(false);
        source.Position = 0;
        if (detected.Format is not { } from)
        {
            return (default, detected.Outcome == DetectionOutcome.Empty ? ConversionErrorCode.Corrupt : ConversionErrorCode.UnsupportedFormat);
        }

        return tool.Inputs.Contains(from) ? (from, null) : (from, ConversionErrorCode.UnsupportedFormat);
    }

    private async Task<BatchSummary> CombineAsync(ToolDeclaration tool, ToolBatchRequest request, IProgress<BatchProgress> progress, CancellationToken ct)
    {
        var results = new FileResult?[request.InputPaths.Count];
        // Natural name order, unless the user put the images in order in the Combine dialog (T9).
        var given = request.InputPaths.Select((path, index) => (Path: path, Index: index));
        var order = request.KeepGivenOrder
            ? given.ToList()
            : given
                .OrderBy(x => Path.GetFileName(x.Path), NaturalStringComparer.Instance)
                .ThenBy(x => x.Path, NaturalStringComparer.Instance)
                .ThenBy(x => x.Index)
                .ToList();

        var sources = new List<(int Index, string Path, Stream Stream, ImageFormat Format)>();
        try
        {
            if (!await gate.TryConsumeAsync(ct).ConfigureAwait(false))
            {
                return Finish(results, null, ConversionErrorCode.AllowanceExhausted, FileOutcome.Skipped);
            }

            foreach (var (path, index) in order)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var stream = SourceFile.OpenRead(path);
                    var (from, failure) = await DetectAsync(stream, tool, ct).ConfigureAwait(false);
                    if (failure is { } f)
                    {
                        await stream.DisposeAsync().ConfigureAwait(false);
                        results[index] = new FileResult(index, FileOutcome.Failed, Error: f);
                        continue;
                    }

                    sources.Add((index, path, stream, from));
                }
                catch (ConversionException ex)
                {
                    results[index] = new FileResult(index, FileOutcome.Failed, Error: ex.Code);
                }
                catch (IOException)
                {
                    // Locked or vanished since the drag: this file only.
                    results[index] = new FileResult(index, FileOutcome.Failed, Error: ConversionErrorCode.SourceUnreadable);
                }
            }

            if (sources.Count < tool.MinFiles)
            {
                foreach (var s in sources)
                {
                    results[s.Index] = new FileResult(s.Index, FileOutcome.Skipped, ToolSkip: ToolSkip.NotEnoughImages);
                }

                return Finish(results, progress);
            }

            var folder = FolderFor(sources[0].Path, request);
            using var output = outputs.Create(folder);
            var outcome = await runner.RunAsync(
                new ToolJob(request.Parameters, [.. sources.Select(s => s.Format)], request.Options),
                [.. sources.Select(s => s.Stream)],
                output.Stream,
                new Progress<ConversionProgress>(),
                ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();

            var left = (outcome.FailedInputs ?? []).ToDictionary(f => f.Index, f => f.Code);
            var included = sources.Where((_, i) => !left.ContainsKey(i)).ToList();
            foreach (var (i, code) in left)
            {
                results[sources[i].Index] = new FileResult(sources[i].Index, FileOutcome.Failed, Error: code);
            }

            var length = output.Stream.Length;
            var created = output.Commit(ToolNaming.Candidates([.. included.Select(s => s.Path), .. request.InputPaths], folder, ImageFormat.Pdf, request.Parameters));
            var written = File.GetLastWriteTimeUtc(created);
            for (var i = 0; i < included.Count; i++)
            {
                results[included[i].Index] = i == 0
                    ? new FileResult(included[i].Index, FileOutcome.Succeeded, created, Notes: outcome.Notes, OutputLength: length, OutputWrittenUtc: written)
                    : new FileResult(included[i].Index, FileOutcome.Succeeded, Notes: outcome.Notes);
            }

            return Finish(results, progress);
        }
        catch (Exception ex) when (ex is OperationCanceledException && ct.IsCancellationRequested || ex is ConversionException { Code: ConversionErrorCode.Cancelled })
        {
            return Finish(results, progress, null, FileOutcome.Cancelled);
        }
        catch (ConversionException ex)
        {
            return Finish(results, progress, ex.Code, FileOutcome.Failed);
        }
        catch (IOException)
        {
            return Finish(results, progress, ConversionErrorCode.CannotWriteOutput, FileOutcome.Failed);
        }
        finally
        {
            foreach (var s in sources)
            {
                await s.Stream.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>Fills every input without a result yet with <paramref name="rest"/> and reports progress.</summary>
    private static BatchSummary Finish(FileResult?[] results, IProgress<BatchProgress>? progress, ConversionErrorCode? error = null, FileOutcome rest = FileOutcome.Failed)
    {
        var all = results.Select((r, i) => r ?? new FileResult(i, rest, Error: rest == FileOutcome.Cancelled ? null : error)).ToList();
        progress?.Report(new BatchProgress(all.Count, all.Count));
        return new BatchSummary(all);
    }
}

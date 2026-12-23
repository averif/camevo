using WheelConvt.App.Logging;
using WheelConvt.App.Resources;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Output;
using WheelConvt.Core.Pipeline;
using WheelConvt.Core.Settings;
using WheelConvt.Core.Tools;
using WheelConvt.Core.Wheel;

namespace WheelConvt.App.Notifications;

/// <summary>Runs a conversion or tool batch (in the sandboxed workers) and reports it in the
/// notification window. Remembers the last finished batch for Undo. UI thread for all public members.</summary>
internal sealed class ConversionService
{
    private readonly MonthlyAllowance? _meter;
    private readonly Func<AppSettings> _settings;
    private readonly DataBatchPipeline? _data;
    private readonly MediaBatchPipeline? _media;
    private readonly BatchPipeline _pipeline;
    private readonly ToolBatchPipeline _tools;
    private readonly IRecycleBin _recycleBin;
    private readonly AppLog _log;
    private readonly Lazy<NotificationWindow> _window;
    private CancellationTokenSource? _current;

    public ConversionService(Func<AppSettings> settings, IConversionRunner runner, IToolRunner toolRunner, IOutputFileFactory outputs, CapabilityMatrix matrix, ToolCatalog tools, IRecycleBin recycleBin, AppLog log, int maxParallel, MediaBatchPipeline? media = null, MonthlyAllowance? meter = null)
    {
        _settings = settings;
        _media = media;
        _meter = meter;
        IAllowanceGate gate = meter is null ? AlwaysAllowGate.Instance : meter;
        if (runner is IDataRunner data)
        {
            _data = new DataBatchPipeline(data, outputs, gate, maxParallel);
        }
        _pipeline = new BatchPipeline(runner, outputs, gate, matrix, maxParallel);
        _tools = new ToolBatchPipeline(toolRunner, outputs, gate, tools, maxParallel);
        _recycleBin = recycleBin;
        _log = log;
        _window = new Lazy<NotificationWindow>(() =>
        {
            var w = new NotificationWindow();
            w.CancelRequested += (_, _) => Cancel();
            w.UndoRequested += (_, _) => UndoLast("notification");
            return w;
        });
    }

    public event Action? Completed;

    public BatchSummary? LastSummary { get; private set; }

    public bool IsRunning => _current is not null;

    public Task Start(WheelItem item, IReadOnlyList<SelectedFile> files)
    {
        if (item.DataTarget != null && _data != null)
        {
            return RunAsync(item.Label, files.Count,
                (s, progress, ct) => Task.Run(() => _data.ConvertAsync(item, files, s.OutputLocation, s.OutputFolder, progress, ct)),
                (window, summary) => window.ShowConversionSummary(summary, item.Label));
        }

        if (item.AudioTarget is not null || item.VideoTarget is not null)
        {
            var media = _media ?? throw new InvalidOperationException("Media tools unavailable.");
            return RunAsync(item.Label, files.Count,
                (s, progress, ct) => Task.Run(() => media.RunAsync(item, files, s.OutputLocation, s.OutputFolder, progress, ct)),
                (window, summary) => window.ShowConversionSummary(summary, item.Label));
        }

        var target = item.Target!.Value;
        var paths = item.FileIndexes.Where(i => i >= 0 && i < files.Count).Select(i => files[i].Path).ToList();
        return RunAsync(
            item.Label,
            paths.Count,
            (s, progress, ct) => _pipeline.RunAsync(new BatchRequest(paths, target, s.Conversion, s.OutputLocation, s.OutputFolder), progress, ct),
            (window, summary) => window.ShowSummary(summary, target));
    }

    /// <summary>Runs the tool chosen on the File tools wheel (the tool itself means its default).</summary>
    /// <remarks>
    /// <paramref name="custom"/>: values from a Custom dialog (T9) instead of the choice's preset or
    /// default. <paramref name="order"/>: the Combine dialog's order, the same file indexes as the
    /// choice in a new order; Combine then keeps it instead of sorting by name.
    /// </remarks>
    public Task StartTool(ToolChoice choice, IReadOnlyList<SelectedFile> files, ToolParameters? custom = null, IReadOnlyList<int>? order = null)
    {
        ArgumentNullException.ThrowIfNull(choice);
        ArgumentNullException.ThrowIfNull(files);
        if (choice.Item.Operation != null && _data != null)
        {
            if (choice.Item.Operation == DataTool.PdfMerge)
            {
                ArgumentNullException.ThrowIfNull(order);
                if (!order.Order().SequenceEqual(choice.Item.FileIndexes.Order()))
                {
                    throw new ArgumentException(nameof(order));
                }
                choice = choice with { Item = choice.Item with { FileIndexes = order } };
            }
            return RunAsync(choice.Item.Id, files.Count,
                (s, progress, ct) => Task.Run(() => _data.ToolAsync(choice, files, s.OutputLocation, s.OutputFolder, progress, ct)),
                (window, summary) => window.ShowMediaToolSummary(summary, choice.Item.Label));
        }

        if (choice.Edit is not null || choice.Sound is not null)
        {
            var media = _media ?? throw new InvalidOperationException("Media tools unavailable.");
            if (choice.IsMerge)
            {
                ArgumentNullException.ThrowIfNull(order);
                return RunAsync(choice.Item.Id, order.Count + 1,
                    (s, progress, ct) => Task.Run(() => media.MergeAsync(choice, files, order, s.OutputLocation, s.OutputFolder, progress, ct)),
                    (window, summary) => window.ShowMergeSummary(summary, choice.Sound is not null), merging: true);
            }

            return RunAsync(choice.Item.Id, files.Count,
                (s, progress, ct) => Task.Run(() => media.EditAsync(choice, files, s.OutputLocation, s.OutputFolder, progress, ct)),
                (window, summary) => window.ShowMediaToolSummary(summary, choice.Item.Label));
        }

        if (custom is not null && custom.Tool != choice.Item.Tool)
        {
            throw new ArgumentException("Custom values are for another tool.", nameof(custom));
        }

        if (order is not null && !order.Order().SequenceEqual(choice.Item.FileIndexes.Order()))
        {
            throw new ArgumentException("The order must list the same files.", nameof(order));
        }

        var paths = (order ?? choice.Item.FileIndexes).Where(i => i >= 0 && i < files.Count).Select(i => files[i].Path).ToList();
        var tool = choice.Item.Tool!.Value;
        return RunAsync(
            tool.ToString(),
            paths.Count,
            (s, progress, ct) => _tools.RunAsync(new ToolBatchRequest(paths, custom ?? ToolDefaults.Resolve(choice, s), s.Conversion, s.OutputLocation, s.OutputFolder, KeepGivenOrder: order is not null), progress, ct),
            (window, summary) => window.ShowToolSummary(summary, tool));
    }

    public void Cancel() => _current?.Cancel();

    /// <summary>A short message in the notification window (e.g. "Select files in File Explorer first").</summary>
    public void ShowMessage(string headline, string details = "") => _window.Value.ShowMessage(headline, details);

    /// <summary>True when the last finished batch wrote files and no batch is running.</summary>
    public bool CanUndo => !IsRunning && LastSummary is { } last && last.Created.Any();

    /// <summary>Moves the last batch's outputs to the Recycle Bin (only files still unchanged). Once per
    /// batch; does nothing while a batch is running. <paramref name="source"/> is for the log only.</summary>
    public void UndoLast(string source)
    {
        if (!CanUndo)
        {
            _log.Info($"undo from {source}: nothing to undo");
            return;
        }

        var summary = LastSummary!;
        LastSummary = null; // before recycling: a second click can never act on the same batch
        var results = Undo.Run(summary, _recycleBin);
        var recycled = results.Count(r => r.Outcome == UndoOutcome.Recycled);
        _log.Info($"undo from {source}: {recycled} recycled, {results.Count - recycled} left in place"
            + string.Concat(results.Where(r => r.Outcome != UndoOutcome.Recycled).GroupBy(r => r.Outcome).Select(g => $"; {g.Key} x{g.Count()}")));
        _window.Value.ShowMessage(
            Strings.Format(Strings.NotifyUndone, recycled),
            recycled < results.Count ? Strings.NotifyUndoPartial : string.Empty);
    }

    /// <summary>The run shared by conversions and tools: progress, summary, log (counts and codes only),
    /// Undo offer. <paramref name="what"/> names the target or tool for the log (never a file name).</summary>
    private async Task RunAsync(string what, int fileCount, Func<AppSettings, IProgress<BatchProgress>, CancellationToken, Task<BatchSummary>> run, Action<NotificationWindow, BatchSummary> show, bool merging = false)
    {
        if (_current != null)
        {
            return;
        }
        var settings = _settings();
        using var cts = new CancellationTokenSource();
        _current = cts;
        LastSummary = null; // Undo always means the most recent batch, never an older one
        var window = _window.Value;
        window.ShowProgress(0, fileCount, merging);
        var progress = new Progress<BatchProgress>(p =>
        {
            if (ReferenceEquals(_current, cts))
            {
                window.ShowProgress(p.Completed, p.Total, merging);
            }
        });
        try
        {
            _meter?.BeginBatch();
            var summary = await run(settings, progress, cts.Token);
            _meter?.Finish(summary);
            window.StorageError = _meter?.StorageError == true;
            LastSummary = summary;
            _log.Info($"batch {what}: {summary.Succeeded} ok, {summary.Failed} failed, {summary.Skipped} skipped, {summary.Cancelled} cancelled"
                + string.Concat(summary.Files.Where(f => f.Error is not null).GroupBy(f => f.Error).Select(g => $"; {g.Key} x{g.Count()}"))
                + string.Concat(summary.Files.Where(f => f.ToolSkip is not null).GroupBy(f => f.ToolSkip).Select(g => $"; {g.Key} x{g.Count()}")));
            foreach (var f in summary.Files.Where(f => f.OutputPath is not null))
            {
                _log.Debug($"created {f.OutputPath}");
            }

            var outputs = summary.Created.Count();
            if (outputs > 0)
            {
                _log.Info($"undo offered: {outputs} file(s)");
            }

            show(window, summary);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _log.Error("batch failed: " + AppLog.Describe(ex));
            window.ShowMessage(Strings.NotifyNothingConverted, Core.UserMessages.For(ConversionErrorCode.Internal));
        }
        finally
        {
            _meter?.EndBatch();
            if (ReferenceEquals(_current, cts))
            {
                _current = null;
                Completed?.Invoke();
            }
        }
    }
}

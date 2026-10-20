using WheelConvt.App.Logging;
using WheelConvt.App.Resources;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Output;
using WheelConvt.Core.Pipeline;
using WheelConvt.Core.Settings;
using WheelConvt.Core.Wheel;

namespace WheelConvt.App.Notifications;

/// <summary>Runs a batch (in the sandboxed workers) and reports it in the notification window.
/// Remembers the last finished batch for Undo. UI thread for all public members.</summary>
internal sealed class ConversionService
{
    private readonly Func<AppSettings> _settings;
    private readonly BatchPipeline _pipeline;
    private readonly IRecycleBin _recycleBin;
    private readonly AppLog _log;
    private readonly Lazy<NotificationWindow> _window;
    private CancellationTokenSource? _current;

    public ConversionService(Func<AppSettings> settings, IConversionRunner runner, IOutputFileFactory outputs, CapabilityMatrix matrix, IRecycleBin recycleBin, AppLog log, int maxParallel)
    {
        _settings = settings;
        _pipeline = new BatchPipeline(runner, outputs, AlwaysAllowGate.Instance, matrix, maxParallel);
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

    public BatchSummary? LastSummary { get; private set; }

    public bool IsRunning => _current is not null;

    public Task Start(WheelItem item, IReadOnlyList<SelectedFile> files)
    {
        var paths = item.FileIndexes.Where(i => i >= 0 && i < files.Count).Select(i => files[i].Path).ToList();
        return RunAsync(item, paths);
    }

    public void Cancel() => _current?.Cancel();

    /// <summary>True when the last finished batch created files and no batch is running.</summary>
    public bool CanUndo => !IsRunning && LastSummary is { Succeeded: > 0 };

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

    private async Task RunAsync(WheelItem item, List<string> paths)
    {
        var settings = _settings();
        using var cts = new CancellationTokenSource();
        _current = cts;
        LastSummary = null; // Undo always means the most recent batch, never an older one
        var window = _window.Value;
        window.ShowProgress(0, paths.Count);
        var progress = new Progress<BatchProgress>(p => window.ShowProgress(p.Completed, p.Total));
        try
        {
            var request = new BatchRequest(paths, item.Target, settings.Conversion, settings.OutputLocation, settings.OutputFolder);
            var summary = await _pipeline.RunAsync(request, progress, cts.Token);
            LastSummary = summary;
            _log.Info($"batch to {item.Label}: {summary.Succeeded} ok, {summary.Failed} failed, {summary.Skipped} skipped, {summary.Cancelled} cancelled"
                + string.Concat(summary.Files.Where(f => f.Error is not null).GroupBy(f => f.Error).Select(g => $"; {g.Key} x{g.Count()}")));
            foreach (var f in summary.Files.Where(f => f.OutputPath is not null))
            {
                _log.Debug($"created {f.OutputPath}");
            }

            if (summary.Succeeded > 0)
            {
                _log.Info($"undo offered: {summary.Succeeded} file(s)");
            }

            window.ShowSummary(summary, item.Target);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _log.Error("batch failed: " + AppLog.Describe(ex));
            window.ShowMessage(Strings.NotifyNothingConverted, Core.UserMessages.For(ConversionErrorCode.Internal));
        }
        finally
        {
            if (ReferenceEquals(_current, cts))
            {
                _current = null;
            }
        }
    }
}

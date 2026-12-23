using System.Threading.Channels;
using System.Windows;
using System.Windows.Threading;
using WheelConvt.App.Actions;
using WheelConvt.App.Logging;
using WheelConvt.App.Notifications;
using WheelConvt.App.Resources;
using WheelConvt.App.Settings;
using WheelConvt.App.Tools;
using WheelConvt.App.Tray;
using WheelConvt.App.Wheel;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Interaction;
using WheelConvt.Core.Pipeline;
using WheelConvt.Core.Settings;
using WheelConvt.Core.Tools;
using WheelConvt.Core.Wheel;
using WheelConvt.Native.Files;
using WheelConvt.Native.Interaction;
using WheelConvt.Native.Sandbox;
using WheelConvt.Native.Shell;
using WheelConvt.Native.SystemIntegration;

namespace WheelConvt.App;

/// <summary>
/// Composition root: settings, sandboxed worker pool, wheel, drop target, hooks, tray, notifications.
/// Disposal (exit or crash) removes the hooks first, then the drop target, then kills the workers.
/// </summary>
internal sealed class AppHost : IDisposable
{
    private static readonly TimeSpan MaxTap = TimeSpan.FromMilliseconds(400);

    private readonly Dispatcher _ui;
    private readonly AppLog _log;
    private readonly SettingsStore _store;
    private readonly IStartupRegistration _startup = new StartupRegistration();
    private readonly Channel<InputEvent> _input = Channel.CreateUnbounded<InputEvent>(new UnboundedChannelOptions { SingleReader = true, SingleWriter = true });
    private readonly CancellationTokenSource _cts = new();
    private readonly object _gate = new();
    private readonly CapabilityMatrix _matrix = DeclaredImageConverter.Matrix();
    private readonly ToolCatalog _toolCatalog = Engines.Images.ImageToolDeclarations.Catalog();
    private readonly IScreen _screen = new Screen();
    private AppSettings _settings;
    private InteractionController? _controller;
    private SandboxedWorkerPool? _pool;
    private WheelWindow? _wheelWindow;
    private WheelController? _wheel;
    private ActionService? _actions;
    private (FileAction Action, IReadOnlyList<string> Paths)? _pendingAction;
    private OleDropTarget? _dropTarget;
    private LowLevelInputHook? _hook;
    private readonly StorePlan? _plan = StorePlan.Create();
    private PlanWindow? _planWindow;
    private TrayIcon? _tray;
    private LocalAudioTools? _media;
    private ConversionService? _conversions;
    private CustomToolFlow? _custom;
    private readonly IShellSelectionReader _selectionReader = new ExplorerSelectionReader();
    private GlobalHotkey? _hotkey;
    private bool _readingSelection;
    private SelectionHotkeySetting? _hotkeySetting;
    private (ToolChoice Choice, IReadOnlyList<SelectedFile> Files)? _pendingCustom;
    private Task? _pump;
    private int _disposed;

    public AppHost(Dispatcher ui, AppLog log, SettingsStore store)
    {
        _ui = ui;
        _log = log;
        _store = store;
        var (settings, result) = store.Load();
        _settings = settings;
        _log.DebugEnabled = settings.DebugLogging;
        _log.Info($"starting; settings {result}; {Environment.OSVersion.VersionString}; {(Environment.Is64BitProcess ? "64" : "32")}-bit");
    }

    // Preview packages never fall back to a developer override or a PATH lookup.
    internal static string? PackagedMediaDirectory =>
#if MEDIA_PREVIEW
        Path.Combine(AppContext.BaseDirectory, "media");
#else
        null;
#endif

    public void Start()
    {
        _pool = new SandboxedWorkerPool(new WorkerPoolOptions { StoreInstall = _plan != null, WorkerPath = Path.Combine(AppContext.BaseDirectory, "WheelConvt.Worker.exe") });
        if (_plan != null)
        {
            _ = _plan.RefreshAsync();
        }
        var directory = _plan != null ? null : PackagedMediaDirectory ?? Environment.GetEnvironmentVariable("WHEELCONVT_AUDIO_DIR");
        var parallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 4);
        var outputs = new SafeOutputFileFactory();
        MediaBatchPipeline? mediaPipeline = null;
        if (!string.IsNullOrWhiteSpace(directory))
        {
            try
            {
                _media = LocalAudioTools.Open(directory);
                var video = _media.CreateVideoConverter(AlwaysAllowGate.Instance);
                mediaPipeline = new MediaBatchPipeline(_media.Converter, video, outputs, parallelism);
                _log.Info("local audio and video wheel enabled");
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _media?.Dispose();
                _media = null;
                _log.Error("local media wheel disabled: " + ex.GetType().Name);
            }
        }

        _conversions = new ConversionService(() => _settings, _pool, _pool, outputs, _matrix, _toolCatalog, new RecycleBin(), _log, parallelism, mediaPipeline, _plan?.Meter);
        _conversions.Completed += () => _planWindow?.UpdateCount();

        _wheelWindow = new WheelWindow();
        _custom = new CustomToolFlow(() => _settings, _pool, new RecentToolValuesStore(RecentToolValuesStore.DefaultPath), _toolCatalog, (c, f, p, o) => _conversions.StartTool(c, f, p, o), _log);
        _wheel = new WheelController(_wheelWindow, _matrix, _toolCatalog, _screen, _log, (item, files) => _ = _conversions.Start(item, files), OnToolChosen, OnWheelClosed, _media is null ? null : _media.Converter.Probe.ProbeAsync, _pool);
        _actions = new ActionService(message => _conversions.ShowMessage(message), point =>
        {
            if (!_wheel.IsOpen)
            {
                lock (_gate)
                {
                    _controller?.NotifyShelfDrag();
                }
                _wheel.Open(point, System.Diagnostics.Stopwatch.GetTimestamp());
            }
        });
        _wheel.ActionChosen += (action, paths) => _pendingAction = (action, paths);
        _dropTarget = new OleDropTarget(_wheel, _wheelWindow.Handle);
        _dropTarget.SinkFailed += (_, ex) => _log.Error("drop sink: " + AppLog.Describe(ex));
        _wheel.DropTarget = _dropTarget;
        DropTargetRegistration.Register(_wheelWindow.Handle, _dropTarget);

        var (dx, dy) = _screen.DragThreshold;
        _controller = new InteractionController(dx, dy, _settings.WheelKey, _settings.ToolsWheelKey, MaxTap) { ActionsKey = _settings.ActionsWheelKey };
        _hook = new LowLevelInputHook(_input.Writer);
        _pump = Task.Run(() => PumpAsync(_cts.Token));

        _tray = new TrayIcon(Tooltip(), OpenSettings, ShowHelp, () => _conversions.UndoLast("tray"), () => _conversions.CanUndo, () => _conversions.Cancel(), () => Application.Current.Shutdown(), OpenPlan);
        RegisterHotkey(announceProblems: true);
        _log.Info("ready");
    }

    private string Tooltip() => Strings.Format(Strings.TrayTooltip, KeyName(_settings.WheelKey), KeyName(_settings.ToolsWheelKey), KeyName(_settings.ActionsWheelKey));

    private static string KeyName(ModifierKey key) => key == ModifierKey.Alt ? Strings.SettingsKeyAlt : key == ModifierKey.Ctrl ? Strings.SettingsKeyCtrl : Strings.SettingsKeyShift;

    private async Task PumpAsync(CancellationToken ct)
    {
        try
        {
            await foreach (var e in _input.Reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                ControllerOutput o;
                lock (_gate)
                {
                    o = _controller!.Handle(e);
                }

                if (o.Action != ControllerAction.None)
                {
                    _ = _ui.BeginInvoke(DispatcherPriority.Send, () => OnAction(o));
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Normal shutdown.
        }
    }

    private void OnAction(ControllerOutput o)
    {
        switch (o.Action)
        {
            case ControllerAction.OpenWheel:
                _wheel!.Open(new PixelPoint(o.X, o.Y), o.TriggerTimestamp, o.Wheel);
                break;
            case ControllerAction.SwitchWheel:
                _wheel!.Switch(o.Wheel);
                break;
            case ControllerAction.DragEnded:
                _wheel!.DragEnded();
                break;
            case ControllerAction.CancelWheel:
                _pendingAction = null;
                _wheel!.Cancel();
                break;
            case ControllerAction.Navigate:
                _wheel!.Navigate(o.Step, o.Vertical);
                break;
            case ControllerAction.Apply:
                _wheel!.ApplyHighlighted();
                break;
        }
    }

    /// <summary>(Re)registers the selection hotkey from the settings (T10). If another app has the
    /// default, the fallback is used, saved as the setting, and announced once (option C); a shortcut
    /// that can't be had at all is reported in the notification at start.</summary>
    private void RegisterHotkey(bool announceProblems)
    {
        _hotkey?.Dispose();
        _hotkey = null;
        var setting = _settings.SelectionHotkey;
        _hotkeySetting = setting;
        if (!setting.Enabled)
        {
            _log.Info("selection hotkey: off");
            return;
        }

        var (hotkey, used) = GlobalHotkey.RegisterFirstFree(setting.Candidates, () => _ui.BeginInvoke(DispatcherPriority.Input, () => _ = OnHotkeyAsync()));
        _hotkey = hotkey;
        _log.Info($"selection hotkey: {hotkey.Status}{(used != setting.Keys ? " (fallback)" : string.Empty)}");
        if (hotkey.Status == HotkeyRegistration.Registered && used != setting.Keys)
        {
            _settings = _settings with { SelectionHotkey = setting with { Keys = used } };
            _hotkeySetting = _settings.SelectionHotkey;
            _store.Save(_settings);
            _conversions!.ShowMessage(Strings.Format(Strings.NotifyHotkeyFallback, setting.Keys.ToString(), used.ToString()));
        }
        else if (hotkey.Status == HotkeyRegistration.Taken && announceProblems)
        {
            _conversions!.ShowMessage(Strings.Format(Strings.NotifyHotkeyTaken, setting.Keys.ToString()));
        }
    }

    /// <summary>Whether a combination could be used: the one we hold ourselves counts as free.</summary>
    private HotkeyRegistration ProbeHotkey(Hotkey keys) =>
        _hotkey is { Status: HotkeyRegistration.Registered } && _settings.SelectionHotkey.Keys == keys
            ? HotkeyRegistration.Registered
            : GlobalHotkey.Probe(keys);

    /// <summary>The hotkey was pressed (UI thread): read File Explorer's selection, then open the
    /// Conversions wheel for it, or say in the notification why not (decision C). Logs outcomes and
    /// counts only.</summary>
    private async Task OnHotkeyAsync()
    {
        if (_readingSelection || _wheel is null || _wheel.IsOpen)
        {
            return; // one at a time; never over an open wheel
        }

        _readingSelection = true;
        try
        {
            var pressed = System.Diagnostics.Stopwatch.GetTimestamp();
            var foreground = _screen.ForegroundWindow;
            var selection = await _selectionReader.ReadAsync(foreground, _cts.Token);
            var plan = HotkeyPlan.For(selection);
            _log.Info($"hotkey: {plan.Outcome}, {plan.Paths.Count} file(s)");
            if (plan.Outcome != HotkeyOutcome.OpenWheel)
            {
                _conversions!.ShowMessage(HotkeyPlan.Message(plan.Outcome));
                return;
            }

            if (_wheel.IsOpen)
            {
                return; // a drag opened a wheel meanwhile
            }

            var at = ForegroundWindows.WheelPosition(foreground, ForegroundWindows.Cursor());
            lock (_gate)
            {
                _controller?.NotifyOpenedByHotkey(WheelKind.Conversions);
            }

            _wheel.OpenFromSelection(at, pressed, plan.Paths, foreground);
        }
        catch (OperationCanceledException)
        {
            // Shutting down.
        }
        finally
        {
            _readingSelection = false;
        }
    }

    private void OnToolChosen(ToolChoice choice, IReadOnlyList<SelectedFile> files)
    {
        if (choice.Custom || choice.IsMerge)
        {
            // The dialog opens once the wheel has closed: never inside the OLE drop call (a modal window
            // there would hold Explorer's drag) and never while the drag is still going (Enter mid-drag).
            _pendingCustom = (choice, files);
            return;
        }

        _ = _conversions!.StartTool(choice, files);
    }

    private void OnWheelClosed()
    {
        lock (_gate)
        {
            _controller?.NotifyWheelClosed();
        }

        if (_pendingAction is { } pendingAction)
        {
            _pendingAction = null;
            _ui.BeginInvoke(DispatcherPriority.Background, () =>
            {
                if (_disposed == 0)
                {
                    _ = _actions!.RunAsync(pendingAction.Action, pendingAction.Paths);
                }
            });
        }

        if (_pendingCustom is { } pending && _custom is { } custom)
        {
            _pendingCustom = null;
            var max = MaxCropPicture();
            _ui.BeginInvoke(DispatcherPriority.Background, () => _ = RunCustomAsync(custom, pending.Choice, pending.Files, max));
        }
    }

    private async Task RunCustomAsync(CustomToolFlow custom, ToolChoice choice, IReadOnlyList<SelectedFile> files, Size max)
    {
        try
        {
            if (choice.Item.Operation is DataTool.PdfExtract or DataTool.PdfRotate or DataTool.PdfSecurity)
            {
                var settings = new PdfDialog(choice.Item.Operation.Value, choice.DataPreset);
                if (settings.ShowDialog() == true)
                {
                    await _conversions!.StartTool(choice with { Pdf = settings.Options }, files);
                }
                return;
            }
            if (choice.IsMerge)
            {
                var dialog = CombineDialog.ForMedia(choice.Item.FileIndexes, files, choice.Sound is not null, choice.Item.Operation == DataTool.PdfMerge);
                if (dialog.ShowDialog() == true)
                {
                    await _conversions!.StartTool(choice, files, order: dialog.Order);
                }

                return;
            }

            await custom.RunAsync(choice, files, max);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _log.Error("custom tool failed: " + AppLog.Describe(ex)); // type and stack only, never names
        }
    }

    /// <summary>The crop selector's picture stays within 80% of the monitor where the wheel was
    /// (decision E), leaving room for its fields and buttons. In DIPs of that monitor.</summary>
    private Size MaxCropPicture()
    {
        var at = _wheel?.Center ?? new PixelPoint(0, 0);
        var work = _screen.WorkAreaAt(at);
        var scale = Math.Max(0.5, _screen.ScaleAt(at));
        return new Size(Math.Max(200, (work.Right - work.Left) * 0.8 / scale - 40), Math.Max(150, (work.Bottom - work.Top) * 0.8 / scale - 220));
    }

    private void OpenPlan()
    {
        if (_planWindow == null)
        {
            _planWindow = new PlanWindow(_plan);
            _planWindow.Closed += (_, _) => _planWindow = null;
            _planWindow.Show();
        }
        else
        {
            _planWindow.Activate();
        }
    }

    private async Task SetStartupAsync(bool enabled)
    {
        if (!await StorePlan.StartupAsync(enabled))
        {
            MessageBox.Show(Strings.PlanStartup, Strings.TrayPlan);
        }
    }

    private void OpenSettings()
    {
        var window = new SettingsWindow(_settings, ProbeHotkey);
        if (window.ShowDialog() != true || window.Result is not { } updated)
        {
            return;
        }

        bool startupChanged = updated.StartWithWindows != _settings.StartWithWindows;
        _settings = updated;
        _store.Save(updated);
        _log.DebugEnabled = updated.DebugLogging;
        lock (_gate)
        {
            _controller!.Key = updated.WheelKey;
            _controller.ToolsKey = updated.ToolsWheelKey;
            _controller.ActionsKey = updated.ActionsWheelKey;
        }

        try
        {
            if (_plan == null)
            {
                _startup.Set(updated.StartWithWindows, Environment.ProcessPath!);
            }
            else if (startupChanged)
            {
                _ = SetStartupAsync(updated.StartWithWindows);
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            _log.Error("start-with-Windows setting: " + AppLog.Describe(ex));
        }

        if (updated.SelectionHotkey != _hotkeySetting)
        {
            _hotkeySetting = updated.SelectionHotkey;
            RegisterHotkey(announceProblems: false); // Settings already checked it
        }

        _tray?.SetTooltip(Tooltip());
        _log.Info("settings saved");
    }

    private void ShowHelp() =>
        MessageBox.Show(Strings.Format(Strings.HelpText, KeyName(_settings.WheelKey), KeyName(_settings.ToolsWheelKey), _settings.SelectionHotkey.Keys.ToString(), KeyName(_settings.ActionsWheelKey)), Strings.HelpTitle);

    /// <summary>Safe from any thread and more than once (exit and crash paths).</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _hook?.Dispose();          // 1. stop seeing input
        _hotkey?.Dispose();        //    and free the selection hotkey (Windows frees it on exit anyway)
        _cts.Cancel();
        _input.Writer.TryComplete();
        if (_ui.CheckAccess())
        {
            if (_wheelWindow is not null)
            {
                DropTargetRegistration.Revoke(_wheelWindow.Handle); // 2. no more drops
                _wheelWindow.Close();
            }

            _actions?.Dispose();
            _tray?.Dispose();
        }

        _pool?.Dispose();          // 3. kill workers (kill-on-close would do it anyway)
        _media?.Dispose();
        _plan?.Meter.Dispose();
        _cts.Dispose();
        _log.Info("stopped");
    }
}

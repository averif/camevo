using System.Diagnostics;
using System.Windows.Media;
using System.Windows.Threading;
using WheelConvt.App.Logging;
using WheelConvt.App.Resources;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Interaction;
using WheelConvt.Core.Tools;
using WheelConvt.Core.Wheel;
using WheelConvt.Native.Interaction;
using WheelConvt.Native.Shell;

namespace WheelConvt.App.Wheel;

/// <summary>
/// One wheel on screen at a time: Conversions or File tools, switchable while open. Bridges the input
/// pump (open, switch, arrows, Enter, Esc, drag end), the OLE drop target (enter, over, drop) and the
/// window. Rules live in <see cref="WheelSession"/>, <see cref="ToolWheelSession"/>,
/// <see cref="WheelModel"/>, <see cref="ToolWheelModel"/> and <see cref="WheelPlacement"/>; this class only
/// wires them. UI thread only.
/// </summary>
internal sealed class WheelController : IDropSink
{
    private static readonly TimeSpan DropGrace = TimeSpan.FromMilliseconds(400);
    private static readonly TimeSpan NotInFrontLimit = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan WatchdogRelease = TimeSpan.FromMilliseconds(600);

    private readonly WheelWindow _window;
    private readonly CapabilityMatrix _matrix;
    private readonly ToolCatalog _tools;
    private readonly IScreen _screen;
    private readonly AppLog _log;
    private readonly IDataRunner? _dataRunner;
    private readonly Func<FileStream, CancellationToken, Task<MediaInfo>>? _probe;
    private readonly Action<WheelItem, IReadOnlyList<SelectedFile>> _startConversion;
    private readonly Action<ToolChoice, IReadOnlyList<SelectedFile>> _startTool;
    private readonly Action _wheelClosed;
    private readonly DispatcherTimer _watchdog;
    private readonly DispatcherTimer _dropGrace;
    private WheelSession _session = new();
    private WheelSession _actions = new();
    private IReadOnlyList<string> _paths = [];
    private WheelSession Active => Kind == WheelKind.Actions ||
        (Kind == WheelKind.Conversions && _session.Model is { Items.Count: 0 } && _paths.Count > 0) ? _actions : _session;
    public event Action<FileAction, IReadOnlyList<string>>? ActionChosen;
    private ToolWheelSession _toolSession = new();
    private IReadOnlyList<SelectedFile> _files = [];
    private string[] _sources = [];
    private CancellationTokenSource? _inspection;
    private long _releasedSince;

    // Last pointer position seen by the drop target. OLE calls DragOver repeatedly even when the mouse
    // is still; only a real move may change the highlight, so a still pointer never overrides a choice
    // made with the arrow keys (owner-approved, 2026-10-25).
    private (int X, int Y)? _lastPointer;

    // Opened by the selection hotkey (T10): no drag; the wheel has the focus; Explorer gets it back.
    private bool _hotkeyMode;
    private nint _returnFocus;
    private long _notInFrontSince;

    public WheelController(
        WheelWindow window,
        CapabilityMatrix matrix,
        ToolCatalog tools,
        IScreen screen,
        AppLog log,
        Action<WheelItem, IReadOnlyList<SelectedFile>> startConversion,
        Action<ToolChoice, IReadOnlyList<SelectedFile>> startTool,
        Action wheelClosed,
        Func<FileStream, CancellationToken, Task<MediaInfo>>? probe = null, IDataRunner? dataRunner = null)
    {
        _probe = probe;
        _dataRunner = dataRunner;
        _window = window;
        _matrix = matrix;
        _tools = tools;
        _screen = screen;
        _log = log;
        _startConversion = startConversion;
        _startTool = startTool;
        _wheelClosed = wheelClosed;
        _session.Close();
        _toolSession.Close();
        _watchdog = new DispatcherTimer(DispatcherPriority.Normal, window.Dispatcher) { Interval = TimeSpan.FromMilliseconds(100) };
        _watchdog.Tick += OnWatchdog;
        _dropGrace = new DispatcherTimer(DispatcherPriority.Normal, window.Dispatcher) { Interval = DropGrace };
        _dropGrace.Tick += (_, _) =>
        {
            _dropGrace.Stop();
            Close("drag ended without a drop");
        };
        _window.PointerMoved += (x, y) =>
        {
            if (_hotkeyMode)
            {
                Feedback(x, y);
            }
        };
        _window.PointerClicked += (x, y) =>
        {
            if (_hotkeyMode)
            {
                ApplyAt(x, y);
            }
        };
        _window.FocusLost += (_, _) =>
        {
            // Close after Windows has finished giving the focus to the other window: hiding the wheel
            // in the middle of that made Windows pick the next window in line instead (found by the
            // T10 UI test: a click elsewhere landed in File Explorer). Never pull the focus back.
            _window.Dispatcher.BeginInvoke(DispatcherPriority.Normal, () =>
            {
                if (_hotkeyMode)
                {
                    Close("focus lost", restoreFocus: false);
                }
            });
        };
    }

    /// <summary>True while the open wheel came from the selection hotkey.</summary>
    public bool IsHotkeyMode => _hotkeyMode && IsOpen;

    /// <summary>Set by the host after it creates the drop target for this window.</summary>
    public OleDropTarget? DropTarget { get; set; }

    public bool IsOpen => _session.State != WheelSessionState.Closed;

    /// <summary>The wheel being shown.</summary>
    public WheelKind Kind { get; private set; } = WheelKind.Conversions;

    public WheelSession Session => _session;

    public ToolWheelSession ToolSession => _toolSession;

    /// <summary>Where the wheel was last shown (physical pixels): the monitor dialogs after it belong on.</summary>
    public PixelPoint Center { get; private set; }

    public void Open(PixelPoint cursor, long triggerTimestamp, WheelKind kind = WheelKind.Conversions)
    {
        _dropGrace.Stop();
        _inspection?.Cancel();
        _inspection = null;
        _session = new WheelSession();
        _actions = new WheelSession();
        _paths = [];
        _toolSession = new ToolWheelSession();
        if (_hotkeyMode)
        {
            _hotkeyMode = false;
            _window.LeaveFocusMode();
        }

        Kind = kind;
        _files = [];
        _sources = [];
        _lastPointer = null;
        DropTarget?.BeginSession();

        var scale = _screen.ScaleAt(cursor);
        var area = _screen.WorkAreaAt(cursor);
        var size = Math.Min((int)Math.Round(WheelWindow.DipSize * scale), Math.Min(area.Width, area.Height));
        var center = WheelPlacement.Clamp(cursor, (size + 1) / 2, area);
        Center = center;
        Render();
        _window.ShowAt(center, scale, size);

        void FirstFrame(object? s, EventArgs e)
        {
            CompositionTarget.Rendering -= FirstFrame;
            _log.Info($"wheel opened in {Stopwatch.GetElapsedTime(triggerTimestamp).TotalMilliseconds:F1} ms ({kind}){(center != cursor ? " (moved inside the screen edge)" : string.Empty)}");
        }

        CompositionTarget.Rendering += FirstFrame;
        _releasedSince = 0;
        _watchdog.Start();
    }

    /// <summary>
    /// The selection hotkey (T10): the Conversions wheel for <paramref name="paths"/> (read from File
    /// Explorer), checked exactly as a drag's files are. The wheel takes focus; when it closes after a
    /// choice or Esc, <paramref name="returnFocusTo"/> gets it back.
    /// </summary>
    public void OpenFromSelection(PixelPoint at, long triggerTimestamp, IReadOnlyList<string> paths, nint returnFocusTo)
    {
        ArgumentNullException.ThrowIfNull(paths);
        Open(at, triggerTimestamp, WheelKind.Conversions);
        _hotkeyMode = true;
        _returnFocus = returnFocusTo;
        _notInFrontSince = 0;
        _window.EnterFocusMode();
        StartInspection(new DragPayload(paths, null));
    }

    /// <summary>The other wheel's key was tapped: show that wheel, same place, same selection.</summary>
    public void Switch(WheelKind kind)
    {
        if (!IsOpen || kind == Kind || _actions.State == WheelSessionState.Applied || _session.State == WheelSessionState.Applied || _toolSession.State == WheelSessionState.Applied)
        {
            return;
        }

        Active.Hover(-1);
        _toolSession.HoverTool(-1);
        Kind = kind;
        _lastPointer = null;
        if (kind != WheelKind.Actions && _paths.Count > 0 && _session.State == WheelSessionState.Loading && _inspection is null)
        {
            StartInspection(new DragPayload(_paths, null));
        }
        _log.Info($"wheel switched to {kind}");
        Render();
    }

    /// <summary>Opens the wheel with an already-known selection (test host and keyboard paths).</summary>
    public void ShowSelection(IReadOnlyList<SelectedFile> files)
    {
        _paths = [.. files.Select(f => f.Path)];
        _actions.SetModel(FileActions.Model(_paths.Count));
        _files = files;
        SetModels(files);
        Render();
    }

    /// <summary>Arrow keys. On the File tools wheel Up/Down (<paramref name="vertical"/>) move out into
    /// the preset ring (Up) and back (Down); on the Conversions wheel they move like Left/Right.</summary>
    public void Navigate(int step, bool vertical = false)
    {
        if (Kind == WheelKind.Tools)
        {
            if (vertical)
            {
                _toolSession.Ring(outward: step < 0);
            }
            else
            {
                _toolSession.Navigate(step);
            }
        }
        else
        {
            Active.Navigate(step);
        }

        Render();
    }

    public void ApplyHighlighted()
    {
        if (Kind == WheelKind.Tools)
        {
            if (_toolSession.Apply() is { } choice)
            {
                StartTool(choice);
                AfterKeyboardApply();
            }

            return;
        }

        if (Active.Apply() is { } item)
        {
            Start(item);
            AfterKeyboardApply();
        }
    }

    public void Cancel() => Close("cancelled with Esc");

    /// <summary>During a drag the wheel stays open ("Working…") to absorb the rest of the drag; the
    /// hotkey's wheel has no drag to absorb, so it closes.</summary>
    private void AfterKeyboardApply()
    {
        if (_hotkeyMode)
        {
            Close("applied with Enter");
        }
        else
        {
            Render();
        }
    }

    public void DragEnded()
    {
        if (IsOpen && !_hotkeyMode)
        {
            _dropGrace.Stop();
            _dropGrace.Start(); // the OLE drop (if any) arrives right after the button-up
        }
    }

    // ---- IDropSink (called by OleDropTarget on the UI thread) ----

    public DropFeedback OnEnter(DragPayload payload, int x, int y)
    {
        if (_session.State == WheelSessionState.Loading && _inspection is null or { IsCancellationRequested: true })
        {
            StartInspection(payload);
        }

        return Feedback(x, y);
    }

    public DropFeedback OnOver(int x, int y) => Feedback(x, y);

    public void OnLeave()
    {
        _lastPointer = null;
        Active.Hover(-1);
        _toolSession.HoverTool(-1);
        Render();
    }

    public void OnDrop(DragPayload payload, int x, int y) => ApplyAt(x, y);

    /// <summary>A drop, or a click on the hotkey's wheel: what is under the point runs.</summary>
    private void ApplyAt(int x, int y)
    {
        if (Kind == WheelKind.Tools)
        {
            PointAt(x, y); // the drop point decides, as on the Conversions wheel
            var choice = _toolSession.Apply();
            if (choice is not null)
            {
                StartTool(choice);
            }

            Close(choice is null ? "dropped outside a tool" : "dropped on a tool");
            return;
        }

        var item = Active.Apply(_window.SegmentAt(x, y));
        if (item is not null)
        {
            Start(item);
        }

        Close(item is null ? "dropped outside a segment" : "dropped on a segment");
    }

    /// <summary>
    /// The highlight follows the pointer only when it really moved (a still pointer never overrides an
    /// arrow-key choice). The cursor, like the drop, always reflects where the pointer is: Copy only
    /// where a drop would run something; the hub never does (Phase 1 rule M9).
    /// </summary>
    private DropFeedback Feedback(int x, int y)
    {
        var moved = _lastPointer != (x, y);
        _lastPointer = (x, y);
        if (Kind == WheelKind.Tools)
        {
            var hit = _window.ToolHitAt(x, y, _toolSession);
            if (moved)
            {
                _toolSession.ApplyHit(hit);
                Render();
            }

            var droppable = hit.Kind is ToolHitKind.Tool or ToolHitKind.Preset
                || (hit.Kind is ToolHitKind.KeepTool or ToolHitKind.Keep && _toolSession.HighlightedItem is not null);
            return _toolSession.AcceptsDrop && droppable ? DropFeedback.Copy : DropFeedback.None;
        }

        var index = _window.SegmentAt(x, y);
        if (moved)
        {
            Active.Hover(index);
            Render();
        }

        return Active.AcceptsDrop && index >= 0 ? DropFeedback.Copy : DropFeedback.None;
    }

    /// <summary>Updates the File tools highlight from the pointer (rules in <see cref="ToolWheelLayout"/>).</summary>
    private void PointAt(int x, int y) => _toolSession.ApplyHit(_window.ToolHitAt(x, y, _toolSession));

    private void Render()
    {
        if (Kind == WheelKind.Tools)
        {
            _window.Render(_toolSession);
        }
        else
        {
            var active = Active;
            var source = active == _session && active.Highlighted >= 0 && active.Highlighted < _sources.Length
                ? _sources[active.Highlighted] : null;
            _window.Render(active, source);
        }
    }

    private void SetModels(IReadOnlyList<SelectedFile> files)
    {
        // Keep input, keyboard traversal and screen-reader order aligned with the website.
        var model = WheelModel.Build(files, _matrix);
        if (model.Items.FirstOrDefault()?.Target != null)
        {
            model = model with
            {
                Items = model.Items.OrderBy(item => item.Target switch
                {
                    ImageFormat.Png => 0,
                    ImageFormat.Jpeg => 1,
                    ImageFormat.WebP => 2,
                    ImageFormat.Pdf => 3,
                    ImageFormat.Tiff => 4,
                    ImageFormat.Avif => 5,
                    _ => 6,
                }).ToArray(),
            };
        }
        // Compute once per target, never on the pointer path. Skip files already in the target format.
        _sources = model.Items.Select(item =>
        {
            var names = item.FileIndexes.Select(i => SourceLabel(files[i])).Distinct().Take(2).ToArray();
            return names.Length == 1 ? names[0] : Strings.Format(Strings.WheelFileCount, item.FileIndexes.Count);
        }).ToArray();
        _session.SetModel(model);
        _toolSession.SetModel(ToolWheelModel.Build(files, _tools));
    }

    private static string SourceLabel(SelectedFile file)
    {
        if (file.Data != DataFormat.Unknown)
        {
            return file.Data.Label();
        }
        if ((file.Video ?? file.Audio?.Header) is { } media)
        {
            return media switch
            {
                MediaHeader.Asf => file.Video != null || file.Audio?.HasVideo == true ? "WMV" : "WMA",
                MediaHeader.QuickTime => "MOV",
                MediaHeader.Matroska => "MKV",
                _ => media.ToString().ToUpperInvariant(),
            };
        }
        return file.Detection.Format?.Label() ?? Strings.WheelOneFile;
    }

    private void StartInspection(DragPayload payload)
    {
        _paths = payload.Files;
        _actions.SetModel(FileActions.Model(_paths.Count));
        Render();
        if (Kind == WheelKind.Actions && payload.HasFiles)
        {
            return;
        }
        _inspection = new CancellationTokenSource();
        if (!payload.HasFiles)
        {
            _log.Info(payload.ReadError is { } hr ? $"drag has no real files (0x{hr:X8})" : "drag has no real files");
            SetModels([]);
            Render();
            return;
        }

        _log.Info($"drag: {payload.Files.Count} item(s)");
        var token = _inspection.Token;
        _ = InspectAsync(_session, payload.Files, token);
    }

    private async Task InspectAsync(WheelSession session, IReadOnlyList<string> paths, CancellationToken ct)
    {
        try
        {
            var files = await Task.Run(() => SelectionInspector.InspectAsync(paths, ct, _probe, _dataRunner), ct);
            if (ct.IsCancellationRequested || !ReferenceEquals(session, _session))
            {
                return;
            }

            _files = files;
            SetModels(files);
            Render();
        }
        catch (OperationCanceledException)
        {
            // The wheel closed or reopened before inspection finished.
        }
    }

    private void Start(WheelItem item)
    {
        if (item.Action is { } action)
        {
            ActionChosen?.Invoke(action, _paths);
            return;
        }
        var files = _files;
        _log.Info($"convert {item.FileIndexes.Count} file(s) to {item.Label}; {item.Skipped.Count} skipped");
        _startConversion(item, files);
    }

    private void StartTool(ToolChoice choice)
    {
        var files = _files;
        _log.Info($"tool {choice.Item.Id} ({(choice.Custom ? "custom" : choice.PresetId ?? "default")}) on {choice.Item.FileIndexes.Count} file(s); {choice.Item.Skipped.Count} skipped");
        _startTool(choice, files);
    }

    private void Close(string reason, bool restoreFocus = true)
    {
        if (!IsOpen)
        {
            return;
        }

        if (_hotkeyMode)
        {
            _hotkeyMode = false;
            _window.LeaveFocusMode();
            if (restoreFocus)
            {
                ForegroundWindows.Activate(_returnFocus);
            }

            _returnFocus = 0;
        }

        _session.Close();
        _actions.Close();
        _toolSession.Close();
        _inspection?.Cancel();
        _watchdog.Stop();
        _dropGrace.Stop();
        _window.Hide();
        _log.Info($"wheel closed: {reason}");
        _wheelClosed();
    }

    // Never leave an overlay on screen once the drag is over, even if an event was missed.
    private void OnWatchdog(object? sender, EventArgs e)
    {
        if (!IsOpen)
        {
            _watchdog.Stop();
            return;
        }

        if (_hotkeyMode)
        {
            // No drag to watch: it closes on a choice, Esc or focus lost. But if Windows never gave it
            // the focus (or took it without telling), it must not stay on screen: rule 5, never a
            // stuck overlay.
            if (_screen.ForegroundWindow == _window.Handle)
            {
                _notInFrontSince = 0;
            }
            else if (_notInFrontSince == 0)
            {
                _notInFrontSince = Stopwatch.GetTimestamp();
            }
            else if (Stopwatch.GetElapsedTime(_notInFrontSince) >= NotInFrontLimit)
            {
                Close("not in front", restoreFocus: false);
            }

            return;
        }

        if (_screen.IsDragButtonDown)
        {
            _releasedSince = 0;
            return;
        }

        var now = Stopwatch.GetTimestamp();
        if (_releasedSince == 0)
        {
            _releasedSince = now;
        }
        else if (Stopwatch.GetElapsedTime(_releasedSince, now) >= WatchdogRelease)
        {
            Close("watchdog: mouse button released");
        }
    }
}

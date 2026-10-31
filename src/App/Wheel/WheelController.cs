using System.Diagnostics;
using System.Windows.Media;
using System.Windows.Threading;
using WheelConvt.App.Logging;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Interaction;
using WheelConvt.Core.Tools;
using WheelConvt.Core.Wheel;
using WheelConvt.Native.Interaction;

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
    private static readonly TimeSpan WatchdogRelease = TimeSpan.FromMilliseconds(600);

    private readonly WheelWindow _window;
    private readonly CapabilityMatrix _matrix;
    private readonly ToolCatalog _tools;
    private readonly IScreen _screen;
    private readonly AppLog _log;
    private readonly Action<WheelItem, IReadOnlyList<SelectedFile>> _startConversion;
    private readonly Action<ToolChoice, IReadOnlyList<SelectedFile>> _startTool;
    private readonly Action _wheelClosed;
    private readonly DispatcherTimer _watchdog;
    private readonly DispatcherTimer _dropGrace;
    private WheelSession _session = new();
    private ToolWheelSession _toolSession = new();
    private IReadOnlyList<SelectedFile> _files = [];
    private CancellationTokenSource? _inspection;
    private long _releasedSince;

    // Last pointer position seen by the drop target. OLE calls DragOver repeatedly even when the mouse
    // is still; only a real move may change the highlight, so a still pointer never overrides a choice
    // made with the arrow keys (owner-approved, 2026-10-25).
    private (int X, int Y)? _lastPointer;

    public WheelController(
        WheelWindow window,
        CapabilityMatrix matrix,
        ToolCatalog tools,
        IScreen screen,
        AppLog log,
        Action<WheelItem, IReadOnlyList<SelectedFile>> startConversion,
        Action<ToolChoice, IReadOnlyList<SelectedFile>> startTool,
        Action wheelClosed)
    {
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
    }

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
        _session = new WheelSession();
        _toolSession = new ToolWheelSession();
        Kind = kind;
        _files = [];
        _lastPointer = null;
        DropTarget?.BeginSession();

        var scale = _screen.ScaleAt(cursor);
        var radius = (int)Math.Ceiling(WheelWindow.DipSize / 2 * scale);
        var center = WheelPlacement.Clamp(cursor, radius, _screen.WorkAreaAt(cursor));
        Center = center;
        Render();
        _window.ShowAt(center, scale);

        void FirstFrame(object? s, EventArgs e)
        {
            CompositionTarget.Rendering -= FirstFrame;
            _log.Info($"wheel opened in {Stopwatch.GetElapsedTime(triggerTimestamp).TotalMilliseconds:F1} ms ({kind}){(center != cursor ? " (moved inside the screen edge)" : string.Empty)}");
        }

        CompositionTarget.Rendering += FirstFrame;
        _releasedSince = 0;
        _watchdog.Start();
    }

    /// <summary>The other wheel's key was tapped: show that wheel, same place, same selection.</summary>
    public void Switch(WheelKind kind)
    {
        if (!IsOpen || kind == Kind || _session.State == WheelSessionState.Applied || _toolSession.State == WheelSessionState.Applied)
        {
            return;
        }

        Kind = kind;
        _log.Info($"wheel switched to {kind}");
        Render();
    }

    /// <summary>Opens the wheel with an already-known selection (test host and keyboard paths).</summary>
    public void ShowSelection(IReadOnlyList<SelectedFile> files)
    {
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
            _session.Navigate(step);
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
                Render(); // stays open as "Working…" to absorb the rest of the drag
            }

            return;
        }

        if (_session.Apply() is { } item)
        {
            Start(item);
            Render(); // stays open as "Converting…" to absorb the rest of the drag
        }
    }

    public void Cancel() => Close("cancelled with Esc");

    public void DragEnded()
    {
        if (IsOpen)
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
        _session.Hover(-1);
        _toolSession.HoverTool(-1);
        Render();
    }

    public void OnDrop(DragPayload payload, int x, int y)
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

        var item = _session.Apply(_window.SegmentAt(x, y));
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
            _session.Hover(index);
            Render();
        }

        return _session.AcceptsDrop && index >= 0 ? DropFeedback.Copy : DropFeedback.None;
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
            _window.Render(_session);
        }
    }

    private void SetModels(IReadOnlyList<SelectedFile> files)
    {
        _session.SetModel(WheelModel.Build(files, _matrix));
        _toolSession.SetModel(ToolWheelModel.Build(files, _tools));
    }

    private void StartInspection(DragPayload payload)
    {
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
            var files = await Task.Run(() => SelectionInspector.InspectAsync(paths, ct), ct);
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
        var files = _files;
        _log.Info($"convert {item.FileIndexes.Count} file(s) to {item.Label}; {item.Skipped.Count} skipped");
        _startConversion(item, files);
    }

    private void StartTool(ToolChoice choice)
    {
        var files = _files;
        _log.Info($"tool {choice.Item.Tool} ({(choice.Custom ? "custom" : choice.Preset?.Id ?? "default")}) on {choice.Item.FileIndexes.Count} file(s); {choice.Item.Skipped.Count} skipped");
        _startTool(choice, files);
    }

    private void Close(string reason)
    {
        if (!IsOpen)
        {
            return;
        }

        _session.Close();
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

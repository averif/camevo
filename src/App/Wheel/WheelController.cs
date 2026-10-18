using System.Diagnostics;
using System.Windows.Media;
using System.Windows.Threading;
using WheelConvt.App.Logging;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Interaction;
using WheelConvt.Core.Wheel;
using WheelConvt.Native.Interaction;

namespace WheelConvt.App.Wheel;

/// <summary>
/// One wheel on screen at a time. Bridges the input pump (open, arrows, Enter, Esc, drag end), the OLE
/// drop target (enter, over, drop) and the window. Rules live in <see cref="WheelSession"/>,
/// <see cref="WheelModel"/> and <see cref="WheelPlacement"/>; this class only wires them. UI thread only.
/// </summary>
internal sealed class WheelController : IDropSink
{
    private static readonly TimeSpan DropGrace = TimeSpan.FromMilliseconds(400);
    private static readonly TimeSpan WatchdogRelease = TimeSpan.FromMilliseconds(600);

    private readonly WheelWindow _window;
    private readonly CapabilityMatrix _matrix;
    private readonly IScreen _screen;
    private readonly AppLog _log;
    private readonly Action<WheelItem, IReadOnlyList<SelectedFile>> _startConversion;
    private readonly Action _wheelClosed;
    private readonly DispatcherTimer _watchdog;
    private readonly DispatcherTimer _dropGrace;
    private WheelSession _session = new();
    private IReadOnlyList<SelectedFile> _files = [];
    private CancellationTokenSource? _inspection;
    private long _releasedSince;

    public WheelController(WheelWindow window, CapabilityMatrix matrix, IScreen screen, AppLog log, Action<WheelItem, IReadOnlyList<SelectedFile>> startConversion, Action wheelClosed)
    {
        _window = window;
        _matrix = matrix;
        _screen = screen;
        _log = log;
        _startConversion = startConversion;
        _wheelClosed = wheelClosed;
        _session.Close();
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

    public WheelSession Session => _session;

    public void Open(PixelPoint cursor, long triggerTimestamp)
    {
        _dropGrace.Stop();
        _inspection?.Cancel();
        _session = new WheelSession();
        _files = [];
        DropTarget?.BeginSession();

        var scale = _screen.ScaleAt(cursor);
        var radius = (int)Math.Ceiling(WheelWindow.DipSize / 2 * scale);
        var center = WheelPlacement.Clamp(cursor, radius, _screen.WorkAreaAt(cursor));
        _window.Render(_session);
        _window.ShowAt(center, scale);

        void FirstFrame(object? s, EventArgs e)
        {
            CompositionTarget.Rendering -= FirstFrame;
            _log.Info($"wheel opened in {Stopwatch.GetElapsedTime(triggerTimestamp).TotalMilliseconds:F1} ms{(center != cursor ? " (moved inside the screen edge)" : string.Empty)}");
        }

        CompositionTarget.Rendering += FirstFrame;
        _releasedSince = 0;
        _watchdog.Start();
    }

    /// <summary>Opens the wheel with an already-known selection (test host and keyboard paths).</summary>
    public void ShowSelection(IReadOnlyList<SelectedFile> files)
    {
        _files = files;
        _session.SetModel(WheelModel.Build(files, _matrix));
        _window.Render(_session);
    }

    public void Navigate(int step)
    {
        _session.Navigate(step);
        _window.Render(_session);
    }

    public void ApplyHighlighted()
    {
        if (_session.Apply() is { } item)
        {
            Start(item);
            _window.Render(_session); // stays open as "Converting…" to absorb the rest of the drag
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
        _session.Hover(-1);
        _window.Render(_session);
    }

    public void OnDrop(DragPayload payload, int x, int y)
    {
        var item = _session.Apply(_window.SegmentAt(x, y));
        if (item is not null)
        {
            Start(item);
        }

        Close(item is null ? "dropped outside a segment" : "dropped on a segment");
    }

    private DropFeedback Feedback(int x, int y)
    {
        var index = _window.SegmentAt(x, y);
        _session.Hover(index);
        _window.Render(_session);
        return _session.AcceptsDrop && index >= 0 ? DropFeedback.Copy : DropFeedback.None;
    }

    private void StartInspection(DragPayload payload)
    {
        var session = _session;
        _inspection = new CancellationTokenSource();
        if (!payload.HasFiles)
        {
            _log.Info(payload.ReadError is { } hr ? $"drag has no real files (0x{hr:X8})" : "drag has no real files");
            session.SetModel(WheelModel.Build([], _matrix));
            _window.Render(session);
            return;
        }

        _log.Info($"drag: {payload.Files.Count} item(s)");
        var token = _inspection.Token;
        _ = InspectAsync(session, payload.Files, token);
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
            session.SetModel(WheelModel.Build(files, _matrix));
            _window.Render(session);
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

    private void Close(string reason)
    {
        if (!IsOpen)
        {
            return;
        }

        _session.Close();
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

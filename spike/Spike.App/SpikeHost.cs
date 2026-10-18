using System.Diagnostics;
using System.Threading.Channels;
using System.Windows.Media;
using System.Windows.Threading;
using Spike.App.Native;
using Spike.Logic;
using static Spike.App.Native.NativeMethods;

namespace Spike.App;

/// <summary>
/// Wires hook → queue → pure controller → UI. Owns the overlay and every safety net that
/// guarantees the wheel can never stay on screen after the drag is over.
/// </summary>
public sealed class SpikeHost : IDisposable
{
    private const int VK_RBUTTON = 0x02;
    private static readonly TimeSpan MaxTap = TimeSpan.FromMilliseconds(400);
    private static readonly TimeSpan DropGrace = TimeSpan.FromMilliseconds(400);
    private static readonly TimeSpan WatchdogRelease = TimeSpan.FromMilliseconds(600);

    private readonly Dispatcher _ui;
    private readonly Channel<InputEvent> _channel = Channel.CreateUnbounded<InputEvent>(
        new UnboundedChannelOptions { SingleReader = true, SingleWriter = true });

    private readonly object _gate = new();
    private readonly InteractionController _controller;
    private readonly CancellationTokenSource _cts = new();
    private readonly WheelOverlay _overlay;
    private readonly DispatcherTimer _watchdog;
    private readonly DispatcherTimer _dropGrace;
    private LowLevelInputHook? _hook;
    private Task? _pump;
    private long _openTrigger;
    private long _releasedSince;
    private int _disposed;

    public SpikeHost(Dispatcher ui)
    {
        _ui = ui;
        var dragX = Math.Max(1, GetSystemMetrics(SM_CXDRAG));
        var dragY = Math.Max(1, GetSystemMetrics(SM_CYDRAG));
        _controller = new InteractionController(dragX, dragY, ModifierKey.Shift, MaxTap);

        _overlay = new WheelOverlay();
        _overlay.Dropped += OnDropped;
        _overlay.Diagnostic += (_, m) => SpikeLog.Write(m);

        _watchdog = new DispatcherTimer(DispatcherPriority.Normal, ui) { Interval = TimeSpan.FromMilliseconds(100) };
        _watchdog.Tick += OnWatchdog;
        _dropGrace = new DispatcherTimer(DispatcherPriority.Normal, ui) { Interval = DropGrace };
        _dropGrace.Tick += (_, _) =>
        {
            _dropGrace.Stop();
            if (_overlay.IsVisible)
            {
                SpikeLog.Write(_overlay.HasDragEntered
                    ? "Drag ended without a drop on a wheel segment. Wheel closed."
                    : "Drag ended and the wheel never received DragEnter (not an OLE drag, or source not reachable). Wheel closed.");
                CloseWheel();
            }
        };

        SpikeLog.Write($"Spike started. Drag threshold {dragX}x{dragY}px, max tap {MaxTap.TotalMilliseconds} ms, " +
                       $"swapped buttons: {GetSystemMetrics(SM_SWAPBUTTON) != 0}, 64-bit: {Environment.Is64BitProcess}, " +
                       $"OS: {Environment.OSVersion.VersionString}");
    }

    public event EventHandler<WheelDropEventArgs>? Dropped;

    public ModifierKey Key
    {
        get
        {
            lock (_gate)
            {
                return _controller.Key;
            }
        }

        set
        {
            lock (_gate)
            {
                _controller.Key = value;
            }

            SpikeLog.Write($"Wheel key set to {value}.");
        }
    }

    public long HookCallbackErrors => _hook?.CallbackErrors ?? 0;

    public long DroppedEvents => _hook?.DroppedEvents ?? 0;

    public void Start()
    {
        _hook = new LowLevelInputHook(_channel.Writer);
        _pump = Task.Run(() => PumpAsync(_cts.Token));
        SpikeLog.Write("Hooks installed.");
    }

    /// <summary>Safe to call from any thread and more than once (exit and crash paths).</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _hook?.Dispose();
        _cts.Cancel();
        _channel.Writer.TryComplete();
        SpikeLog.Write("Hooks removed.");

        if (_ui.CheckAccess())
        {
            _watchdog.Stop();
            _dropGrace.Stop();
            _overlay.Close();
        }

        try
        {
            _pump?.Wait(TimeSpan.FromSeconds(1));
        }
        catch (AggregateException ex)
        {
            SpikeLog.Write("Input pump ended with an error: " + SpikeLog.Describe(ex.InnerException));
        }

        _cts.Dispose();
    }

    private async Task PumpAsync(CancellationToken ct)
    {
        try
        {
            await foreach (var e in _channel.Reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                ControllerOutput o;
                lock (_gate)
                {
                    o = _controller.Handle(e);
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
                OpenWheel(o);
                break;
            case ControllerAction.DragEnded:
                if (_overlay.IsVisible)
                {
                    // The drop (if any) is delivered by OLE right after the button-up; give it time.
                    _dropGrace.Stop();
                    _dropGrace.Start();
                }

                break;
            case ControllerAction.CancelWheel:
                SpikeLog.Write("Esc pressed: wheel cancelled, no files touched.");
                CloseWheel();
                break;
        }
    }

    private void OpenWheel(ControllerOutput o)
    {
        _openTrigger = o.TriggerTimestamp;

        // A grace timer left over from the previous drag must not close this new wheel.
        _dropGrace.Stop();
        var foreground = GetForegroundWindow();
        var queued = Stopwatch.GetElapsedTime(o.TriggerTimestamp);
        _overlay.ShowAt(o.X, o.Y);
        var shown = Stopwatch.GetElapsedTime(o.TriggerTimestamp);

        void OnFirstFrame(object? s, EventArgs e)
        {
            CompositionTarget.Rendering -= OnFirstFrame;
            var frame = Stopwatch.GetElapsedTime(o.TriggerTimestamp);
            var verdict = frame.TotalMilliseconds <= 150 ? "PASS" : "SLOW";
            SpikeLog.Write($"Wheel opened ({Key} tap). tap→UI thread {queued.TotalMilliseconds:F1} ms, " +
                           $"→shown {shown.TotalMilliseconds:F1} ms, →first frame {frame.TotalMilliseconds:F1} ms [{verdict} vs 150 ms]");
        }

        CompositionTarget.Rendering += OnFirstFrame;

        _releasedSince = 0;
        _watchdog.Start();

        // Did showing the wheel steal focus from the app the user was in?
        var check = new DispatcherTimer(DispatcherPriority.Normal, _ui) { Interval = TimeSpan.FromMilliseconds(200) };
        check.Tick += (_, _) =>
        {
            check.Stop();
            var now = GetForegroundWindow();
            SpikeLog.Write(now == foreground
                ? "Focus check: foreground window unchanged (OK)."
                : now == _overlay.Handle
                    ? "Focus check: FAIL, the wheel became the foreground window."
                    : "Focus check: foreground window changed (not to the wheel; maybe the user switched).");
        };
        check.Start();
    }

    private void OnDropped(object? sender, WheelDropEventArgs e)
    {
        var elapsed = Stopwatch.GetElapsedTime(_openTrigger);
        SpikeLog.Write(e.Target is null
            ? $"Drop on the hub / outside a segment: {e.Files.Count} file(s), ignored. ({elapsed.TotalSeconds:F1}s after tap)"
            : $"Drop on {e.Target}: {e.Files.Count} file(s) received. ({elapsed.TotalSeconds:F1}s after tap)");
        CloseWheel();
        Dropped?.Invoke(this, e);
    }

    private void OnWatchdog(object? sender, EventArgs e)
    {
        if (!_overlay.IsVisible)
        {
            _watchdog.Stop();
            return;
        }

        // GetAsyncKeyState reads physical buttons; with swapped buttons the drag button is VK_RBUTTON.
        var vk = GetSystemMetrics(SM_SWAPBUTTON) != 0 ? VK_RBUTTON : VK_LBUTTON;
        if ((GetAsyncKeyState(vk) & 0x8000) != 0)
        {
            _releasedSince = 0;
            return;
        }

        var now = Stopwatch.GetTimestamp();
        if (_releasedSince == 0)
        {
            _releasedSince = now;
            return;
        }

        if (Stopwatch.GetElapsedTime(_releasedSince, now) >= WatchdogRelease)
        {
            SpikeLog.Write("Watchdog: mouse button not held, wheel force-closed.");
            lock (_gate)
            {
                _controller.ForceEndDrag(now);
            }

            CloseWheel();
        }
    }

    private void CloseWheel()
    {
        _watchdog.Stop();
        _dropGrace.Stop();
        _overlay.HideWheel();
        lock (_gate)
        {
            _controller.NotifyWheelClosed();
        }
    }
}

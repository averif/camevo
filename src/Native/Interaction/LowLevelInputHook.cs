using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Channels;
using WheelConvt.Core.Interaction;
using static WheelConvt.Native.Interaction.InputMethods;

namespace WheelConvt.Native.Interaction;

public interface IInputHook : IDisposable
{
    /// <summary>Number of hook callbacks that hit an unexpected exception (should stay 0).</summary>
    long CallbackErrors { get; }

    /// <summary>Events that could not be queued (should stay 0).</summary>
    long DroppedEvents { get; }
}

/// <summary>
/// Global low-level mouse + keyboard hooks on a dedicated thread with its own message loop.
/// The callbacks only copy a few fields into a channel and return; all logic runs elsewhere.
/// Nothing is ever swallowed: every event is passed on with CallNextHookEx, so other apps
/// (including Explorer's drag-and-drop) see exactly what they would without us.
/// Only one instance may exist per process (the callbacks are static).
/// </summary>
public sealed unsafe class LowLevelInputHook : IInputHook
{
    private static ChannelWriter<InputEvent>? s_writer;
    private static long s_callbackErrors;
    private static long s_dropped;
    private static int s_instances;

    private readonly Thread _thread;
    private readonly ManualResetEventSlim _ready = new();
    private uint _threadId;
    private int _installError;
    private int _disposed;

    public LowLevelInputHook(ChannelWriter<InputEvent> writer)
    {
        if (Interlocked.Increment(ref s_instances) != 1)
        {
            Interlocked.Decrement(ref s_instances);
            throw new InvalidOperationException("Only one LowLevelInputHook may exist per process.");
        }

        s_writer = writer;
        _thread = new Thread(Run) { IsBackground = true, Name = "LowLevelInputHook" };
        _thread.Start();
        _ready.Wait();
        if (_installError != 0)
        {
            Dispose();
            throw new Win32Exception(_installError, "Installing the low-level hooks failed.");
        }
    }

    public long CallbackErrors => Interlocked.Read(ref s_callbackErrors);

    public long DroppedEvents => Interlocked.Read(ref s_dropped);

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        // Ask the hook thread to leave its message loop; it unhooks in its finally block.
        if (_threadId != 0)
        {
            PostThreadMessage(_threadId, WM_QUIT, 0, 0);
        }

        _thread.Join(TimeSpan.FromSeconds(2));
        s_writer = null;
        _ready.Dispose();
        Interlocked.Decrement(ref s_instances);
    }

    private void Run()
    {
        nint mouse = 0;
        nint keyboard = 0;
        try
        {
            _threadId = GetCurrentThreadId();
            var module = GetModuleHandle(null);
            mouse = SetWindowsHookEx(WH_MOUSE_LL, &MouseProc, module, 0);
            if (mouse == 0)
            {
                _installError = Marshal.GetLastPInvokeError();
                return;
            }

            keyboard = SetWindowsHookEx(WH_KEYBOARD_LL, &KeyboardProc, module, 0);
            if (keyboard == 0)
            {
                _installError = Marshal.GetLastPInvokeError();
                return;
            }

            _ready.Set();

            // Low-level hooks are called on this thread while it pumps messages.
            while (GetMessage(out _, 0, 0, 0) > 0)
            {
            }
        }
        finally
        {
            if (keyboard != 0)
            {
                UnhookWindowsHookEx(keyboard);
            }

            if (mouse != 0)
            {
                UnhookWindowsHookEx(mouse);
            }

            _ready.Set();
        }
    }

    // Must return quickly (Windows silently removes a hook that exceeds LowLevelHooksTimeout).
    // No allocation beyond the channel write, no locks, no UI, never throws across the boundary.
    [UnmanagedCallersOnly]
    private static nint MouseProc(int nCode, nint wParam, nint lParam)
    {
        if (nCode >= 0)
        {
            try
            {
                InputKind? kind = (uint)wParam switch
                {
                    WM_MOUSEMOVE => InputKind.Move,
                    WM_LBUTTONDOWN => InputKind.LeftDown,
                    WM_LBUTTONUP => InputKind.LeftUp,
                    _ => null,
                };
                if (kind is { } k)
                {
                    var info = (MSLLHOOKSTRUCT*)lParam;
                    // Promoted touch mouse messages carry the Windows signature and touch bit.
                    var touch = (info->dwExtraInfo & 0xffffff80u) == 0xff515780u;
                    Enqueue(new InputEvent(k, info->pt.X, info->pt.Y, 0, Stopwatch.GetTimestamp(), touch));
                }
            }
            catch (Exception)
            {
                Interlocked.Increment(ref s_callbackErrors);
            }
        }

        return CallNextHookEx(0, nCode, wParam, lParam);
    }

    [UnmanagedCallersOnly]
    private static nint KeyboardProc(int nCode, nint wParam, nint lParam)
    {
        if (nCode >= 0)
        {
            try
            {
                var info = (KBDLLHOOKSTRUCT*)lParam;
                var kind = (info->flags & LLKHF_UP) != 0 ? InputKind.KeyUp : InputKind.KeyDown;
                Enqueue(new InputEvent(kind, 0, 0, (int)info->vkCode, Stopwatch.GetTimestamp()));
            }
            catch (Exception)
            {
                Interlocked.Increment(ref s_callbackErrors);
            }
        }

        return CallNextHookEx(0, nCode, wParam, lParam);
    }

    private static void Enqueue(in InputEvent e)
    {
        if (s_writer is not { } w || !w.TryWrite(e))
        {
            Interlocked.Increment(ref s_dropped);
        }
    }
}

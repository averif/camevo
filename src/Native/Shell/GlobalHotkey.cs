using WheelConvt.Core.Interaction;
using static WheelConvt.Native.Interaction.InputMethods;
using static WheelConvt.Native.Shell.ShellMethods;

namespace WheelConvt.Native.Shell;

public enum HotkeyRegistration
{
    Registered,

    /// <summary>Another app (or Windows) already uses this combination.</summary>
    Taken,

    Failed,
}

/// <summary>
/// A system-wide hotkey (PHASE2_PLAN.md section 7, T10). <c>RegisterHotKey</c> with no window, on a thread
/// of its own that runs a message loop: Windows posts <c>WM_HOTKEY</c> to that thread's queue. The
/// callback runs on that thread and must only hand off (the app queues it to the UI thread). Disposing
/// unregisters it on the same thread; if the process dies, Windows frees it.
/// </summary>
public sealed class GlobalHotkey : IDisposable
{
    private const int Id = 1;

    private readonly Thread _thread;
    private readonly Action _pressed;
    private readonly TaskCompletionSource<HotkeyRegistration> _registered = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Hotkey _hotkey;
    private uint _threadId;
    private int _disposed;

    private GlobalHotkey(Hotkey hotkey, Action pressed)
    {
        _hotkey = hotkey;
        _pressed = pressed;
        _thread = new Thread(Run) { IsBackground = true, Name = "GlobalHotkey" };
    }

    public HotkeyRegistration Status { get; private set; }

    /// <summary>The message-loop thread (tests post a WM_HOTKEY to it).</summary>
    internal uint ThreadId => Volatile.Read(ref _threadId);

    /// <summary>Registers <paramref name="hotkey"/>; check <see cref="Status"/>. Invalid combinations (by
    /// <see cref="Hotkey.Validate"/>) are never passed to Windows.</summary>
    public static GlobalHotkey Register(Hotkey hotkey, Action pressed)
    {
        ArgumentNullException.ThrowIfNull(pressed);
        var h = new GlobalHotkey(hotkey, pressed);
        if (hotkey.Validate() != HotkeyError.None)
        {
            h.Status = HotkeyRegistration.Failed;
            return h;
        }

        h._thread.Start();
        h.Status = h._registered.Task.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
        return h;
    }

    /// <summary>Registers the first of <paramref name="candidates"/> that no other app has. Returns the
    /// registration of the last one tried (check its <see cref="Status"/>) and which shortcut it is.</summary>
    public static (GlobalHotkey Hotkey, Hotkey Keys) RegisterFirstFree(IReadOnlyList<Hotkey> candidates, Action pressed)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentOutOfRangeException.ThrowIfZero(candidates.Count);
        for (var i = 0; ; i++)
        {
            var h = Register(candidates[i], pressed);
            if (h.Status != HotkeyRegistration.Taken || i == candidates.Count - 1)
            {
                return (h, candidates[i]);
            }

            h.Dispose();
        }
    }

    /// <summary>Whether <paramref name="hotkey"/> could be registered now (registers and releases it).</summary>
    public static HotkeyRegistration Probe(Hotkey hotkey)
    {
        using var h = Register(hotkey, static () => { });
        return h.Status;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0 || !_thread.IsAlive)
        {
            return;
        }

        PostThreadMessage(Volatile.Read(ref _threadId), WM_QUIT, 0, 0);
        _thread.Join(TimeSpan.FromSeconds(2));
    }

    private void Run()
    {
        Volatile.Write(ref _threadId, GetCurrentThreadId());
        if (!RegisterHotKey(0, Id, (uint)_hotkey.Modifiers | MOD_NOREPEAT, (uint)_hotkey.Key))
        {
            var error = System.Runtime.InteropServices.Marshal.GetLastPInvokeError();
            _registered.SetResult(error == ERROR_HOTKEY_ALREADY_REGISTERED ? HotkeyRegistration.Taken : HotkeyRegistration.Failed);
            return;
        }

        _registered.SetResult(HotkeyRegistration.Registered);
        try
        {
            while (GetMessage(out var msg, 0, 0, 0) > 0)
            {
                if (msg.message == WM_HOTKEY && msg.wParam == Id)
                {
                    _pressed();
                }
            }
        }
        finally
        {
            UnregisterHotKey(0, Id);
        }
    }
}

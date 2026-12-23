using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using WheelConvt.App.Logging;
using WheelConvt.App.Wheel;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Interaction;
using WheelConvt.Native.Interaction;

namespace WheelConvt.App.TestHost;

/// <summary>
/// <c>hotkey &lt;file,file,…&gt; &lt;step,step,…&gt;</c>: what the app does after the selection hotkey and a
/// successful read of File Explorer's selection: the real <see cref="WheelController.OpenFromSelection"/>
/// (focus mode, the real file inspection) over a stand-in "File Explorer" window that should get the focus
/// back. Steps are played inside the host through a real <see cref="InteractionController"/> in keyboard
/// mode, so no real keystrokes or clicks reach the desktop: Right, Left, Up, Down, Enter, Esc, Ctrl / Shift
/// (a tap: switch wheels), blur (another window of ours takes the focus, like a click elsewhere).
/// The status line collects: <c>OPEN fg=… hub=…</c>, <c>APPLY …</c> / <c>APPLY-TOOL …</c>,
/// <c>CLOSED fg=…</c>, where fg is the window in front: wheel, standin, status or other.
/// </summary>
internal static class HotkeyScenario
{
    private const int LShift = 0xA0;
    private const int LCtrl = 0xA2;

    public static void Run(string[] args, Window status, Action<string> report)
    {
        var events = new List<string>();
        void Add(string e)
        {
            events.Add(e);
            report(string.Join(" | ", events));
        }

        var standIn = new Window { Title = "File Explorer stand-in", Width = 420, Height = 300, Left = 420, Top = 120, WindowStartupLocation = WindowStartupLocation.Manual };
        AutomationProperties.SetAutomationId(standIn, "StandIn");
        standIn.Show();

        var window = new WheelWindow();
        var keys = new InteractionController(4, 4, ModifierKey.Shift, ModifierKey.Ctrl, TimeSpan.FromMilliseconds(400)) { ActionsKey = ModifierKey.Alt };
        var screen = new Screen();
        string Front()
        {
            var fg = screen.ForegroundWindow;
            return fg == window.Handle ? "wheel"
                : fg == new WindowInteropHelper(standIn).Handle ? "standin"
                : fg == new WindowInteropHelper(status).Handle ? "status"
                : "other";
        }

        WheelController? controller = null;
        controller = new WheelController(
            window,
            DeclaredImageConverter.Matrix(),
            Engines.Images.ImageToolDeclarations.Catalog(),
            new HeldButtonScreen(screen),
            new AppLog(Path.Combine(Path.GetTempPath(), "wcvt-testhost-logs")),
            (item, files) => Add($"APPLY {item.Label} {item.FileIndexes.Count}"),
            (choice, files) => Add($"APPLY-TOOL {choice.Item.Tool} {(choice.Custom ? "custom" : choice.Preset?.Id ?? "default")} {choice.Item.FileIndexes.Count}"),
            () =>
            {
                keys.NotifyWheelClosed();
                _ = Later(300, () => Add($"CLOSED fg={Front()}"));
            },
            // Stub only the sandbox response. Selection inspection still reads the real GIF signature.
            (_, _) => Task.FromResult(MediaInfo.Parse("""
                {"streams":[{"index":0,"codec_type":"video","codec_name":"gif","width":64,"height":48,"disposition":{"attached_pic":0}}]}
                """u8.ToArray())));

        controller.ActionChosen += (action, selected) => Add($"ACTION {action} {selected.Count}");
        var paths = args.ElementAtOrDefault(1) is { Length: > 0 } list ? list.Split(',') : [];
        var steps = args.ElementAtOrDefault(2) is { Length: > 0 } s ? s.Split(',') : [];

        _ = Later(300, async () =>
        {
            // Like a real press, the stand-in is in front first (retried: a previous test's window may
            // still be closing).
            var standInHandle = new WindowInteropHelper(standIn).Handle;
            for (var i = 0; i < 20 && screen.ForegroundWindow != standInHandle; i++)
            {
                BringToFront(standInHandle);
                await Task.Delay(100);
            }

            if (screen.ForegroundWindow != standInHandle)
            {
                Add("NO-FOREGROUND (the test host could not come to the front)");
                return;
            }

            // Away from the real mouse pointer, so hovering can't choose for the keys.
            var cursor = Native.Shell.ForegroundWindows.Cursor();
            var w = (int)SystemParameters.PrimaryScreenWidth;
            var h = (int)SystemParameters.PrimaryScreenHeight;
            var at = new Core.Wheel.PixelPoint(cursor.X < w / 2 ? w * 3 / 4 : w / 4, cursor.Y < h / 2 ? h * 3 / 4 : h / 4);
            keys.NotifyOpenedByHotkey(WheelKind.Conversions);
            controller.OpenFromSelection(at, Stopwatch.GetTimestamp(), paths, new WindowInteropHelper(standIn).Handle);
            for (var i = 0; i < 50 && controller.Session.State == Core.Wheel.WheelSessionState.Loading; i++)
            {
                await Task.Delay(100); // the files are inspected as for a drag
            }

            await Task.Delay(200);
            Add($"OPEN fg={Front()} hub={window.HubText}");
            foreach (var step in steps)
            {
                await Task.Delay(200);
                Play(step);
            }
        });

        void Play(string step)
        {
            if (step == "blur")
            {
                status.Activate();
                Add($"BLUR fg={Front()}");
                return;
            }

            var vk = step switch
            {
                "Right" => 0x27,
                "Left" => 0x25,
                "Up" => 0x26,
                "Down" => 0x28,
                "Enter" => 0x0D,
                "Esc" => 0x1B,
                "Alt" => 0xA4,
                "Ctrl" => LCtrl,
                "Shift" => LShift,
                _ => throw new ArgumentException("unknown step " + step),
            };
            var now = Stopwatch.GetTimestamp();
            Dispatch(keys.Handle(new InputEvent(InputKind.KeyDown, 0, 0, vk, now)));
            Dispatch(keys.Handle(new InputEvent(InputKind.KeyUp, 0, 0, vk, now + (Stopwatch.Frequency / 20))));
        }

        // As AppHost does with the controller's output after the OS hook.
        void Dispatch(ControllerOutput o)
        {
            switch (o.Action)
            {
                case ControllerAction.Navigate:
                    controller!.Navigate(o.Step, o.Vertical);
                    break;
                case ControllerAction.Apply:
                    controller!.ApplyHighlighted();
                    break;
                case ControllerAction.CancelWheel:
                    controller!.Cancel();
                    break;
                case ControllerAction.SwitchWheel:
                    controller!.Switch(o.Wheel);
                    Add($"SWITCH {o.Wheel}");
                    break;
            }
        }
    }

    /// <summary>
    /// A real hotkey press gives the app the right to take the foreground; the test host gets no real
    /// press, so it takes the foreground the usual test way (sharing the front thread's input state for a
    /// moment). Test host only: the app itself never does this.
    /// </summary>
    private static void BringToFront(nint hwnd)
    {
        var front = GetWindowThreadProcessId(GetForegroundWindow(), 0);
        var mine = GetCurrentThreadId();
        var attached = front != mine && AttachThreadInput(mine, front, true);
        SetForegroundWindow(hwnd);
        if (attached)
        {
            AttachThreadInput(mine, front, false);
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint hWnd, nint processId);

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(nint hWnd);

    private static async Task Later(int ms, Action action)
    {
        await Task.Delay(ms);
        action();
    }

    private static async Task Later(int ms, Func<Task> action)
    {
        await Task.Delay(ms);
        await action();
    }
}

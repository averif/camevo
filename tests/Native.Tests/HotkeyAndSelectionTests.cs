using System.Diagnostics;
using WheelConvt.Core.Interaction;
using WheelConvt.Native.Shell;

namespace WheelConvt.Native.Tests;

/// <summary>
/// Phase 2 T10 (Native): the global hotkey registers, reports a combination already in use, frees it on
/// dispose and when its process is killed, and delivers presses from its own message loop. Uses
/// Ctrl+Alt+Shift+F2x combinations nobody presses by accident; never injects real keystrokes.
/// </summary>
[Collection("Hotkeys")]
public class GlobalHotkeyTests
{
    private static readonly Hotkey Unusual = new(HotkeyModifiers.Ctrl | HotkeyModifiers.Alt | HotkeyModifiers.Shift, 0x86); // F23

    [Fact]
    public void Registers_and_reports_a_combination_that_is_already_taken()
    {
        using var first = GlobalHotkey.Register(Unusual, static () => { });
        Assert.Equal(HotkeyRegistration.Registered, first.Status);
        using var second = GlobalHotkey.Register(Unusual, static () => { });
        Assert.Equal(HotkeyRegistration.Taken, second.Status);
        Assert.Equal(HotkeyRegistration.Taken, GlobalHotkey.Probe(Unusual));
    }

    [Fact]
    public void Dispose_frees_the_combination()
    {
        var h = GlobalHotkey.Register(Unusual, static () => { });
        Assert.Equal(HotkeyRegistration.Registered, h.Status);
        h.Dispose();
        h.Dispose(); // twice is harmless
        Assert.Equal(HotkeyRegistration.Registered, GlobalHotkey.Probe(Unusual));
    }

    [Fact]
    public void A_killed_process_leaves_the_combination_free()
    {
        var psi = new ProcessStartInfo(SandboxTests.Helper, ["hold-hotkey", Unusual.ToString()]) { RedirectStandardOutput = true, UseShellExecute = false };
        using var helper = Process.Start(psi)!;
        try
        {
            Assert.Equal("REGISTERED", helper.StandardOutput.ReadLine());
            Assert.Equal(HotkeyRegistration.Taken, GlobalHotkey.Probe(Unusual));
        }
        finally
        {
            helper.Kill(entireProcessTree: true);
            helper.WaitForExit(5000);
        }

        Assert.Equal(HotkeyRegistration.Registered, GlobalHotkey.Probe(Unusual));
    }

    [Fact]
    public void A_press_reaches_the_callback_on_the_hotkey_thread()
    {
        using var pressed = new ManualResetEventSlim();
        var thread = 0;
        using var h = GlobalHotkey.Register(Unusual, () =>
        {
            thread = Environment.CurrentManagedThreadId;
            pressed.Set();
        });
        Assert.Equal(HotkeyRegistration.Registered, h.Status);

        // What Windows posts for a press (WM_HOTKEY, id 1) without pressing anything for real.
        Assert.True(Interaction.InputMethods.PostThreadMessage(h.ThreadId, ShellMethods.WM_HOTKEY, 1, 0));
        Assert.True(pressed.Wait(TimeSpan.FromSeconds(5)), "no callback");
        Assert.NotEqual(Environment.CurrentManagedThreadId, thread);
    }

    [Fact]
    public void Invalid_combinations_never_reach_windows()
    {
        using var h = GlobalHotkey.Register(new Hotkey(HotkeyModifiers.Alt, 0x73), static () => { }); // Alt+F4
        Assert.Equal(HotkeyRegistration.Failed, h.Status);
    }
}

/// <summary>
/// Phase 2 T10 decision A: the Explorer selection reader against a real File Explorer window. Opt-in
/// (WHEELCONVT_EXPLORER_TESTS=1) because it opens a window on the desktop; off in check.ps1, where it
/// returns at once. Tabs, the Desktop and virtual folders are manual checks (T-M7, T-M8).
/// </summary>
public class ExplorerSelectionTests
{
    private static bool Enabled => Environment.GetEnvironmentVariable("WHEELCONVT_EXPLORER_TESTS") == "1";

    [Fact]
    public async Task Any_other_window_is_not_explorer()
    {
        // Safe to always run: no Explorer window involved.
        Assert.Equal(ShellSelectionStatus.NotExplorer, (await new ExplorerSelectionReader().ReadAsync(0, CancellationToken.None)).Status);
    }

    [Fact]
    public async Task Reads_the_files_selected_in_a_real_explorer_window()
    {
        if (!Enabled)
        {
            return;
        }

        var dir = Path.Combine(Path.GetTempPath(), "wcvt-explorer", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, "pick me.png");
        File.WriteAllBytes(file, [0x89, 0x50, 0x4E, 0x47]);
        File.WriteAllBytes(Path.Combine(dir, "not me.png"), [0x89, 0x50, 0x4E, 0x47]);
        nint window = 0;
        dynamic? tab = null;
        try
        {
            using (Process.Start(new ProcessStartInfo("explorer.exe", [dir]) { UseShellExecute = false }))
            {
            }

            // Find the window by its location, then select the file through the view's own SelectItem
            // ("explorer /select" opened the folder without selecting anything on Windows 11).
            for (var i = 0; i < 100 && window == 0; i++)
            {
                await Task.Delay(100);
                (window, tab) = ExplorerWindowFor(dir, selectName: "pick me.png");
            }

            Assert.NotEqual(0, window);
            ShellSelection selection = ShellSelection.NoAnswer;
            for (var i = 0; i < 30; i++) // the view may need a moment to apply the selection
            {
                selection = await new ExplorerSelectionReader(TimeSpan.FromSeconds(5)).ReadAsync(window, CancellationToken.None);
                if (selection.Items.Count > 0)
                {
                    break;
                }

                await Task.Delay(100);
            }

            Assert.Equal(ShellSelectionStatus.Read, selection.Status);
            Assert.Equal([file], selection.Items.Select(i => i.FileSystemPath));
        }
        finally
        {
            // Close only what this test opened: the window, or the tab if Explorer opened the folder as a
            // tab in a window of the user's (WM_CLOSE there would close all their tabs).
            tab?.Quit();

            await Task.Delay(500);
            Directory.Delete(dir, recursive: true);
        }
    }

    /// <summary>The top-level Explorer window showing <paramref name="folder"/>, through the same
    /// ShellWindows collection the reader uses.</summary>
    private static (nint Window, dynamic? Tab) ExplorerWindowFor(string folder, string selectName)
    {
        var windows = (IShellWindows)Activator.CreateInstance(Type.GetTypeFromCLSID(ShellMethods.CLSID_ShellWindows, throwOnError: true)!)!;
        for (var i = 0; i < windows.Count; i++)
        {
            dynamic? w = windows.Item(i);
            string? location = w?.Document?.Folder?.Self?.Path;
            if (location is not null && string.Equals(location.TrimEnd('\\'), folder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            {
                const int SelectDeselectOthersEnsureVisibleFocus = 1 | 4 | 8 | 16; // SVSI_SELECT | SVSI_DESELECTOTHERS | SVSI_ENSUREVISIBLE | SVSI_FOCUSED
                w!.Document.SelectItem(w.Document.Folder.ParseName(selectName), SelectDeselectOthersEnsureVisibleFocus);
                return ((nint)Convert.ToInt64(w.HWND), w);
            }
        }

        return (0, null);
    }
}

/// <summary>Owner decision 2026-11-04 (option C): the first free shortcut of the candidates is used.</summary>
[Collection("Hotkeys")]
public class HotkeyFallbackRegistrationTests
{
    private static readonly Hotkey First = new(HotkeyModifiers.Ctrl | HotkeyModifiers.Alt | HotkeyModifiers.Shift, 0x86);  // F23
    private static readonly Hotkey Second = new(HotkeyModifiers.Ctrl | HotkeyModifiers.Alt | HotkeyModifiers.Shift, 0x85); // F22

    [Fact]
    public void Uses_the_first_when_it_is_free()
    {
        var (h, used) = GlobalHotkey.RegisterFirstFree([First, Second], static () => { });
        using (h)
        {
            Assert.Equal((HotkeyRegistration.Registered, First), (h.Status, used));
            Assert.Equal(HotkeyRegistration.Registered, GlobalHotkey.Probe(Second)); // the second is left alone
        }
    }

    [Fact]
    public void Falls_back_when_another_app_has_the_first()
    {
        using var other = GlobalHotkey.Register(First, static () => { }); // "another app"
        var (h, used) = GlobalHotkey.RegisterFirstFree([First, Second], static () => { });
        using (h)
        {
            Assert.Equal((HotkeyRegistration.Registered, Second), (h.Status, used));
        }
    }

    [Fact]
    public void Reports_taken_when_every_candidate_is_taken()
    {
        using var a = GlobalHotkey.Register(First, static () => { });
        using var b = GlobalHotkey.Register(Second, static () => { });
        var (h, used) = GlobalHotkey.RegisterFirstFree([First, Second], static () => { });
        using (h)
        {
            Assert.Equal((HotkeyRegistration.Taken, Second), (h.Status, used));
        }
    }
}

using System.Diagnostics;
using System.Reflection;
using FlaUI.Core;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Tools;
using FlaUI.Core.WindowsAPI;
using FlaUI.UIA3;

namespace WheelConvt.App.UITests;

/// <summary>Launches the test host with a scenario and gives access to its windows via UI Automation.</summary>
internal sealed class Host : IDisposable
{
    private const int HostStartSeconds = 60;

    private readonly Application _app;

    public Host(params string[] args)
    {
        var exe = Path.Combine(AppContext.BaseDirectory, "WheelConvt.App.TestHost.exe");
        Assert.True(File.Exists(exe), "test host not built next to the tests");
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false };
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }

        _app = Application.Launch(psi);
        Automation = new UIA3Automation();
        try
        {
            // Start-up of the harness itself, not what is under test: a cold WPF start while the other
            // test projects load every core (check.ps1 runs them in parallel) took over 15 s on battery.
            StatusWindow = WaitFor(() => _app.GetAllTopLevelWindows(Automation).FirstOrDefault(w => w.AutomationId == "TestHostStatus"), "status window", HostStartSeconds);
            Assert.Equal("READY", WaitFor(() => StatusText is "READY" or { Length: > 0 } ? StatusText : null, "READY"));
        }
        catch
        {
            // Dispose never runs when the constructor throws: a host left running would hang the test run.
            using var process = Process.GetProcessById(_app.ProcessId);
            process.Kill(entireProcessTree: true);
            _app.Dispose();
            Automation.Dispose();
            throw;
        }
    }

    /// <summary>Invokes a button in the host's status window (e.g. "Start" for the convert scenario).</summary>
    public void Click(string automationId) => Find(StatusWindow, cf => cf.ByAutomationId(automationId), automationId).AsButton().Invoke();

    public UIA3Automation Automation { get; }

    public Window StatusWindow { get; }

    public string? StatusText => StatusWindow.FindFirstDescendant(cf => cf.ByAutomationId("Status"))?.Name;

    public Window? TopLevel(string automationId) =>
        _app.GetAllTopLevelWindows(Automation).FirstOrDefault(w => w.AutomationId == automationId);

    /// <summary>Feeds a key into the host's input path (after the OS hook) by invoking its key button:
    /// no real keystrokes reach the desktop and focus doesn't matter.</summary>
    public void Press(VirtualKeyShort key)
    {
        var id = key switch
        {
            VirtualKeyShort.RIGHT => "KeyRight",
            VirtualKeyShort.LEFT => "KeyLeft",
            VirtualKeyShort.UP => "KeyUp",
            VirtualKeyShort.DOWN => "KeyDown",
            VirtualKeyShort.RETURN => "KeyEnter",
            VirtualKeyShort.ESCAPE => "KeyEsc",
            _ => throw new ArgumentOutOfRangeException(nameof(key)),
        };
        Find(StatusWindow, cf => cf.ByAutomationId(id), id).AsButton().Invoke();
        Thread.Sleep(150);
    }

    public static T WaitFor<T>(Func<T?> get, string what, int seconds = 15)
        where T : class
    {
        // A UI Automation call can itself time out (COMException 0x80131505) while the machine is busy;
        // that means "not found yet", so keep polling until the deadline instead of failing at once.
        var result = Retry.WhileNull(get, TimeSpan.FromSeconds(seconds), TimeSpan.FromMilliseconds(100), throwOnTimeout: false, ignoreException: true);
        Assert.True(result.Success && result.Result is not null, $"timed out waiting for {what}");
        return result.Result!;
    }

    public string WaitForStatus(Func<string, bool> condition, string what) =>
        WaitFor(() => StatusText is { } s && condition(s) ? s : null, what);

    public static AutomationElement Find(AutomationElement parent, Func<FlaUI.Core.Conditions.ConditionFactory, FlaUI.Core.Conditions.ConditionBase> condition, string what) =>
        WaitFor(() => parent.FindFirstDescendant(condition), what);

    public void Dispose()
    {
        // Close via the status window (the process's "main window" may be the wheel overlay), then
        // make sure the host is gone so no test window or hook outlives the test.
        try
        {
            StatusWindow.Close();
        }
        catch (Exception ex) when (ex is FlaUI.Core.Exceptions.ElementNotAvailableException or FlaUI.Core.Exceptions.ElementNotEnabledException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            // Already closing, or disabled behind a modal dialog (T9 Custom dialogs); the kill below covers it.
        }

        using var process = Process.GetProcessById(_app.ProcessId);
        if (!process.WaitForExit(3000))
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit(5000);
        }

        _app.Dispose();
        Automation.Dispose();
    }
}

/// <summary>SPEC 5.4 AC6 (automated part): wheel items match the matrix, keyboard operation (arrows,
/// Enter, Esc), clear messages for unsupported selections, screen-reader names, never takes focus.</summary>
[Collection("UI")]
public class WheelUiTests
{
    private static Window Wheel(Host host) => Host.WaitFor(() => host.TopLevel("Wheel"), "wheel window");

    private static string[] ItemNames(Window wheel) =>
        [.. wheel.FindAllDescendants(cf => cf.ByControlType(ControlType.ListItem)).Select(i => i.Name)];

    private static string Hub(Window wheel) => wheel.FindFirstDescendant(cf => cf.ByAutomationId("WheelHub"))?.Name ?? string.Empty;

    [Fact]
    public void Png_selection_shows_exactly_the_matrix_targets_with_screen_reader_names()
    {
        using var host = new Host("wheel", "png");
        var wheel = Wheel(host);
        Assert.Equal(
            ["Convert to JPG", "Convert to WEBP", "Convert to PDF", "Convert to TIFF", "Convert to AVIF"],
            ItemNames(wheel));
        Assert.Equal("Conversion wheel", wheel.Name);
        Assert.Equal("1 file", Hub(wheel));
    }

    [Fact]
    public void Heic_wheel_follows_the_landing_page_clockwise()
    {
        using var host = new Host("wheel", "heic");
        Assert.Equal(["Convert to PNG", "Convert to JPG", "Convert to WEBP", "Convert to PDF", "Convert to TIFF", "Convert to AVIF"], ItemNames(Wheel(host)));
    }

    [Theory]
    [InlineData("wav", 6)]
    [InlineData("movie", 5)]
    public void Audio_targets_are_accessible_and_apply_from_the_keyboard(string scenario, int count)
    {
        using var host = new Host("wheel", scenario);
        var wheel = Wheel(host);
        var names = ItemNames(wheel);
        Assert.Equal(count, names.Length);
        Assert.Contains("Convert to MP3", names);
        Assert.DoesNotContain("Convert to WAV", names);
        if (scenario == "movie")
        {
            Assert.Equal(["Convert to MP3", "Convert to MP4", "Convert to MKV", "Convert to WEBM", "Convert to GIF"], names);
        }

        host.Press(VirtualKeyShort.RIGHT);
        var expected = scenario == "movie" ? "MOV → MP3" : "WAV → MP3";
        Host.WaitFor(() => Hub(wheel) == expected ? "ok" : null, "highlight MP3");
        host.Press(VirtualKeyShort.RETURN);
        Assert.Equal("APPLY MP3 1", host.WaitForStatus(s => s.StartsWith("APPLY", StringComparison.Ordinal), "apply"));
    }

    [Fact]
    public void Silent_mp4_offers_video_only_and_top_segment_drop_applies_mov()
    {
        using var host = new Host("wheel", "silent");
        var wheel = Wheel(host);
        Assert.Equal(["Convert to MOV", "Convert to MKV", "Convert to WEBM", "Convert to GIF"], ItemNames(wheel));
        host.Click("Drop");
        Assert.Equal("APPLY MOV 1", host.WaitForStatus(s => s.StartsWith("APPLY", StringComparison.Ordinal), "drop"));
    }

    [Fact]
    public void Mixed_jpg_and_png_offers_png_and_jpg_for_the_other_file()
    {
        using var host = new Host("wheel", "jpg,png");
        var wheel = Wheel(host);
        var names = ItemNames(wheel);
        host.Press(VirtualKeyShort.RIGHT);
        Host.WaitFor(() => Hub(wheel) == "JPG → PNG" ? "ok" : null, "skip existing PNG");
        host.Press(VirtualKeyShort.RIGHT);
        host.Press(VirtualKeyShort.RIGHT);
        Host.WaitFor(() => Hub(wheel) == "2 files → WEBP" ? "ok" : null, "mixed inputs");
        Assert.Contains("Convert to PNG", names);
        Assert.Contains("Convert to JPG", names);
        Assert.DoesNotContain("Convert to HEIC", names);
    }

    [Fact]
    public void Arrow_keys_move_the_highlight_and_enter_applies_it()
    {
        using var host = new Host("wheel", "png");
        var wheel = Wheel(host);
        host.Press(VirtualKeyShort.RIGHT);
        Host.WaitFor(() => Hub(wheel) == "PNG → JPG" ? "ok" : null, "highlight JPG");
        host.Press(VirtualKeyShort.RIGHT);
        Host.WaitFor(() => Hub(wheel) == "PNG → WEBP" ? "ok" : null, "highlight WEBP");
        host.Press(VirtualKeyShort.LEFT);
        Host.WaitFor(() => Hub(wheel) == "PNG → JPG" ? "ok" : null, "back to JPG");
        host.Press(VirtualKeyShort.RETURN);
        Assert.Equal("APPLY JPG 1", host.WaitForStatus(s => s.StartsWith("APPLY", StringComparison.Ordinal), "apply"));
    }

    [Fact]
    public void Escape_cancels_without_converting()
    {
        using var host = new Host("wheel", "png");
        Wheel(host);
        host.Press(VirtualKeyShort.RIGHT);
        host.Press(VirtualKeyShort.ESCAPE);
        Assert.Equal("CLOSED", host.WaitForStatus(s => s != "READY", "close"));
        Host.WaitFor(() => host.TopLevel("Wheel") is null || host.TopLevel("Wheel")!.IsOffscreen ? "gone" : null, "wheel hidden");
    }

    [Fact]
    public void Enter_with_nothing_highlighted_does_nothing()
    {
        using var host = new Host("wheel", "png");
        Wheel(host);
        host.Press(VirtualKeyShort.RETURN);
        Thread.Sleep(500);
        Assert.Equal("READY", host.StatusText);
    }

    [Theory]
    [InlineData("none", "Save the file first, then drag it.")]
    public void Unsupported_selections_show_a_clear_message_and_no_items(string scenario, string message)
    {
        using var host = new Host("wheel", scenario);
        var wheel = Wheel(host);
        Assert.Empty(ItemNames(wheel));
        Assert.Equal(message, Hub(wheel));
        host.Press(VirtualKeyShort.RIGHT);
        host.Press(VirtualKeyShort.RETURN);
        Thread.Sleep(300);
        Assert.Equal("READY", host.StatusText);
    }

    [Theory]
    [InlineData("folder")]
    [InlineData("gif")]
    public void File_actions_replace_empty_conversion_wheels(string scenario)
    {
        using var host = new Host("wheel", scenario);
        var wheel = Wheel(host);
        Assert.Equal("File actions wheel", wheel.Name);
        Assert.Equal(["Share", "Float", "Copy", "Move", "Copy Path", "Terminal"], ItemNames(wheel));
        host.Press(VirtualKeyShort.LEFT);
        host.Press(VirtualKeyShort.RETURN);
        Assert.Equal("ACTION Terminal 1", host.WaitForStatus(s => s.StartsWith("ACTION", StringComparison.Ordinal), "action"));
    }

    [Fact]
    public void File_actions_shelf_and_share_review_do_not_send_files()
    {
        using (var host = new Host("shelf"))
        {
            var shelf = Host.WaitFor(() => host.TopLevel("Shelf"), "shelf");
            Assert.Equal(2, ItemNames(shelf).Length);
        }
        using var share = new Host("share");
        var review = Host.WaitFor(() => share.TopLevel("ShareWindow"), "share review");
        Assert.Equal(2, ItemNames(review).Length);
        Assert.NotNull(review.FindFirstDescendant(cf => cf.ByName("Share")));
    }

    [Fact]
    public void File_actions_drop_uses_real_drag_payload_without_format_inspection()
    {
        using var host = new Host("actions");
        var wheel = Wheel(host);
        Assert.Equal("File actions wheel", wheel.Name);
        Assert.Equal("Share", Hub(wheel));
        host.Click("DropAction");
        Assert.Equal("ACTION Share 2", host.WaitForStatus(s => s.StartsWith("ACTION", StringComparison.Ordinal), "drop"));
    }

    [Fact]
    public void File_actions_share_can_bind_an_unpacked_desktop_window()
    {
        using var host = new Host("shareInterop");
        host.Click("Connect");
        var result = host.WaitForStatus(s => s != "READY", "share manager");
        Assert.Equal("CONNECTED", result);
    }

    [Fact]
    public void File_actions_terminal_never_interpolates_the_folder()
    {
        const string path = @"C:\Example & (one); dollar$";
        var start = Actions.ActionService.Terminal(path);
        Assert.Equal(path, start.WorkingDirectory);
        Assert.True(Path.IsPathFullyQualified(start.FileName));
        Assert.False(start.UseShellExecute);
        Assert.DoesNotContain(path, start.ArgumentList);
        Assert.Empty(start.Arguments);
    }

    [Fact]
    public void Wheel_never_becomes_the_foreground_window()
    {
        using var host = new Host("wheel", "png");
        var wheel = Wheel(host);
        Thread.Sleep(300);
        Assert.NotEqual(wheel.Properties.NativeWindowHandle.Value, GetForegroundWindow());
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
#pragma warning disable SYSLIB1054
    private static extern nint GetForegroundWindow();
#pragma warning restore SYSLIB1054
}

[Collection("UI")]
public class SettingsAndNotificationUiTests
{
    [Fact]
    public void Settings_shows_defaults_rejects_invalid_values_and_saves_valid_ones()
    {
        using var host = new Host("settings");
        var settings = Host.WaitFor(() => host.TopLevel("Settings"), "settings window");
        var jpeg = Host.Find(settings, cf => cf.ByName("JPG quality (1–100)").And(cf.ByControlType(ControlType.Edit)), "JPG quality box").AsTextBox();
        Assert.Equal("90", jpeg.Text);

        jpeg.Text = "500";
        Host.Find(settings, cf => cf.ByAutomationId("SaveSettings"), "Save").AsButton().Invoke();
        Thread.Sleep(300);
        Assert.NotNull(host.TopLevel("Settings")); // still open: invalid value refused
        Assert.Equal("READY", host.StatusText);

        jpeg.Text = "75";
        Host.Find(settings, cf => cf.ByAutomationId("SaveSettings"), "Save").AsButton().Invoke();
        Assert.Equal("SAVED jpeg=75 key=Shift tools=Ctrl compress=Smaller combine=ImageSize hotkey=on:Ctrl+Alt+Space", host.WaitForStatus(s => s.StartsWith("SAVED", StringComparison.Ordinal), "saved"));
    }

    [Fact]
    public void Notification_summarises_and_offers_undo()
    {
        using var host = new Host("notify");
        var note = Host.WaitFor(() => host.TopLevel("Notification"), "notification");
        Assert.Equal("Converted to PNG.", Host.Find(note, cf => cf.ByAutomationId("NotificationText"), "headline").Name);
        var details = Host.Find(note, cf => cf.ByAutomationId("NotificationDetails"), "details").Name;
        Assert.Contains("1 skipped", details, StringComparison.Ordinal);
        Assert.Contains("1 failed: This file looks damaged and couldn't be read.", details, StringComparison.Ordinal);
        Assert.NotNull(note.FindFirstDescendant(cf => cf.ByAutomationId("ShowInFolder")));
        Host.Find(note, cf => cf.ByAutomationId("Undo"), "Undo button").AsButton().Invoke();
        Assert.Equal("UNDO", host.WaitForStatus(s => s == "UNDO", "undo"));
    }
}

/// <summary>Undo through the production path (K1: the old test only fed a summary to the window):
/// a real batch in ConversionService with real output files, then Undo to the real Recycle Bin.</summary>
[Collection("UI")]
public sealed class UndoUiTests : IDisposable
{
    private static readonly byte[] PngBytes = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4, 5, 6, 7, 8];
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wcvt-uitests", Guid.NewGuid().ToString("N"));

    public UndoUiTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
            // Leftovers live in %TEMP% only.
        }
    }

    private string LogDir => Path.Combine(_dir, "logs");

    private string Log => File.ReadAllText(Path.Combine(LogDir, "wheelconvt.log"));

    [Fact]
    public void Undo_after_a_real_conversion_recycles_the_output_and_keeps_the_original()
    {
        var (host, input, output) = Convert();
        using (host)
        {
            var note = Host.WaitFor(() => host.TopLevel("Notification"), "notification");
            Assert.Equal("Converted to JPG.", Host.Find(note, cf => cf.ByAutomationId("NotificationText"), "headline").Name);
            var undo = Host.Find(note, cf => cf.ByAutomationId("Undo"), "Undo button");
            Assert.False(undo.IsOffscreen, "Undo button is off screen");
            undo.AsButton().Invoke();

            WaitRecycled(output);
            Assert.Equal(PngBytes, File.ReadAllBytes(input));
            Assert.StartsWith("Moved 1 file", Host.Find(note, cf => cf.ByAutomationId("NotificationText"), "undone headline").Name, StringComparison.Ordinal);
            Assert.Null(note.FindFirstDescendant(cf => cf.ByAutomationId("Undo"))); // offered once per batch

            // A second Undo (e.g. from the tray) does nothing: the batch is already undone.
            host.Click("TrayUndo");
            Assert.Equal("TRAYUNDO enabled=False", host.WaitForStatus(s => s.StartsWith("TRAYUNDO", StringComparison.Ordinal), "tray undo"));
            Assert.Equal(PngBytes, File.ReadAllBytes(input));
        }

        Assert.Contains("undo offered: 1 file(s)", Log, StringComparison.Ordinal);
        Assert.Contains("undo from notification: 1 recycled, 0 left in place", Log, StringComparison.Ordinal);
        Assert.DoesNotContain(_dir, Log, StringComparison.OrdinalIgnoreCase); // no paths in the log
        Assert.DoesNotContain("photo", Log, StringComparison.OrdinalIgnoreCase); // no file names either
    }

    [Fact]
    public void Tray_undo_works_after_the_notification_has_closed()
    {
        var (host, input, output) = Convert();
        using (host)
        {
            var note = Host.WaitFor(() => host.TopLevel("Notification"), "notification");
            Host.Find(note, cf => cf.ByAutomationId("CloseNotification"), "Close").AsButton().Invoke();
            Host.WaitFor(() => host.TopLevel("Notification") is { IsOffscreen: false } ? null : "closed", "notification closed");

            host.Click("TrayUndo");
            Assert.Equal("TRAYUNDO enabled=True", host.WaitForStatus(s => s.StartsWith("TRAYUNDO", StringComparison.Ordinal), "tray undo"));
            WaitRecycled(output);
            Assert.Equal(PngBytes, File.ReadAllBytes(input));
        }

        Assert.Contains("undo from tray: 1 recycled, 0 left in place", Log, StringComparison.Ordinal);
    }

    [Fact]
    public void Undo_leaves_an_output_that_was_changed_after_the_conversion()
    {
        var (host, _, output) = Convert();
        using (host)
        {
            File.WriteAllText(output, "edited by the user");
            host.Click("TrayUndo");
            Assert.Equal("TRAYUNDO enabled=True", host.WaitForStatus(s => s.StartsWith("TRAYUNDO", StringComparison.Ordinal), "tray undo"));
            Assert.Equal("edited by the user", File.ReadAllText(output));
        }

        Assert.Contains("undo from tray: 0 recycled, 1 left in place; ChangedSinceCreated x1", Log, StringComparison.Ordinal);
    }

    // On failure, show the app's own log for this run (counts and error codes only, no paths).
    private void WaitRecycled(string output)
    {
        for (var i = 0; i < 150 && File.Exists(output); i++)
        {
            Thread.Sleep(100);
        }

        Assert.False(File.Exists(output), "output not recycled within 15 s. App log:" + Environment.NewLine + (File.Exists(Path.Combine(LogDir, "wheelconvt.log")) ? Log : "(no log)"));
    }

    private (Host Host, string Input, string Output) Convert()
    {
        var input = Path.Combine(_dir, "photo.png");
        File.WriteAllBytes(input, PngBytes);
        var host = new Host("convert", input, LogDir);
        try
        {
            host.Click("TrayUndo");
            Assert.Equal("TRAYUNDO enabled=False", host.WaitForStatus(s => s.StartsWith("TRAYUNDO", StringComparison.Ordinal), "nothing to undo yet"));
            host.Click("Start");
            Assert.Equal("CONVERTED 1", host.WaitForStatus(s => s.StartsWith("CONVERTED", StringComparison.Ordinal), "conversion"));
            var output = Path.Combine(_dir, "photo.jpg");
            Assert.True(File.Exists(output), "output not created");
            return (host, input, output);
        }
        catch
        {
            host.Dispose();
            throw;
        }
    }
}

public class ArchitectureTests
{
    [Fact]
    public void App_does_not_reference_imagemagick_directly()
    {
        var app = Assembly.LoadFrom(Path.Combine(AppContext.BaseDirectory, "WheelConvt.dll"));
        Assert.DoesNotContain(app.GetReferencedAssemblies(), a => a.Name!.StartsWith("Magick", StringComparison.OrdinalIgnoreCase));
    }
}

public class SelfTestTests
{
    [Fact]
    public async Task Self_test_converts_and_resizes_through_the_real_sandbox()
    {
        var log = new WheelConvt.App.Logging.AppLog(Path.Combine(Path.GetTempPath(), "wcvt-selftest-logs", Guid.NewGuid().ToString("N")));
        var worker = Path.Combine(AppContext.BaseDirectory, "WheelConvt.Worker.exe");
        Assert.True(await WheelConvt.App.SelfTest.RunAsync(log, worker, requireMedia: false, CancellationToken.None));
    }

    [Fact]
    public async Task Standard_build_cannot_pass_a_required_packaged_media_check()
    {
        var log = new WheelConvt.App.Logging.AppLog(Path.Combine(Path.GetTempPath(), "wcvt-selftest-logs", Guid.NewGuid().ToString("N")));
        var worker = Path.Combine(AppContext.BaseDirectory, "WheelConvt.Worker.exe");
        Assert.Null(WheelConvt.App.AppHost.PackagedMediaDirectory);
        Assert.False(await WheelConvt.App.SelfTest.RunAsync(log, worker, requireMedia: true, CancellationToken.None));
    }
}

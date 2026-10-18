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
        StatusWindow = WaitFor(() => _app.GetAllTopLevelWindows(Automation).FirstOrDefault(w => w.AutomationId == "TestHostStatus"), "status window");
        Assert.Equal("READY", WaitFor(() => StatusText is "READY" or { Length: > 0 } ? StatusText : null, "READY"));
    }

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
        var result = Retry.WhileNull(get, TimeSpan.FromSeconds(seconds), TimeSpan.FromMilliseconds(100));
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
        catch (Exception ex) when (ex is FlaUI.Core.Exceptions.ElementNotAvailableException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            // Already closing; the kill below covers it.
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
            ["Convert to JPG", "Convert to WEBP", "Convert to TIFF", "Convert to AVIF", "Convert to PDF"],
            ItemNames(wheel));
        Assert.Equal("Conversion wheel", wheel.Name);
        Assert.Equal("1 file", Hub(wheel));
    }

    [Fact]
    public void Mixed_jpg_and_png_offers_png_and_jpg_for_the_other_file()
    {
        using var host = new Host("wheel", "jpg,png");
        var names = ItemNames(Wheel(host));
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
        Host.WaitFor(() => Hub(wheel) == "JPG" ? "ok" : null, "highlight JPG");
        host.Press(VirtualKeyShort.RIGHT);
        Host.WaitFor(() => Hub(wheel) == "WEBP" ? "ok" : null, "highlight WEBP");
        host.Press(VirtualKeyShort.LEFT);
        Host.WaitFor(() => Hub(wheel) == "JPG" ? "ok" : null, "back to JPG");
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
    [InlineData("folder", "Folders aren't supported yet.")]
    [InlineData("gif", "No supported images.")]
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
        Assert.Equal("SAVED jpeg=75 key=Shift", host.WaitForStatus(s => s.StartsWith("SAVED", StringComparison.Ordinal), "saved"));
    }

    [Fact]
    public void Notification_summarises_and_does_not_offer_undo_while_it_is_postponed()
    {
        using var host = new Host("notify");
        var note = Host.WaitFor(() => host.TopLevel("Notification"), "notification");
        Assert.Equal("Converted to PNG.", Host.Find(note, cf => cf.ByAutomationId("NotificationText"), "headline").Name);
        var details = Host.Find(note, cf => cf.ByAutomationId("NotificationDetails"), "details").Name;
        Assert.Contains("1 skipped", details, StringComparison.Ordinal);
        Assert.Contains("1 failed: This file looks damaged and couldn't be read.", details, StringComparison.Ordinal);
        Assert.NotNull(note.FindFirstDescendant(cf => cf.ByAutomationId("ShowInFolder")));
        Assert.Null(note.FindFirstDescendant(cf => cf.ByAutomationId("Undo")));
        Assert.DoesNotContain(note.FindAllDescendants(), e => e.Name.Contains("Undo", StringComparison.OrdinalIgnoreCase));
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
    public async Task Self_test_converts_through_the_real_sandbox()
    {
        var log = new WheelConvt.App.Logging.AppLog(Path.Combine(Path.GetTempPath(), "wcvt-selftest-logs", Guid.NewGuid().ToString("N")));
        Assert.True(await WheelConvt.App.SelfTest.RunAsync(log, Path.Combine(AppContext.BaseDirectory, "WheelConvt.Worker.exe"), CancellationToken.None));
    }
}

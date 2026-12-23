using FlaUI.Core.AutomationElements;

namespace WheelConvt.App.UITests;

/// <summary>
/// Phase 2 T10 (PHASE2_PLAN.md section 7; decisions Q7, B, C): the selection hotkey's wheel takes focus,
/// is driven by keys without a drag, switches wheels, runs the choice, and gives focus back to File
/// Explorer (a stand-in window) after a choice or Esc but not after a click elsewhere. Then the Settings
/// shortcut box. Keys are played inside the test host through the real keyboard-mode path; nothing is
/// typed on the desktop. The reader against a real Explorer window is an opt-in Native test.
/// </summary>
[Collection("UI")]
public sealed class HotkeyUiTests : IDisposable
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R'];
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wcvt-uitests", Guid.NewGuid().ToString("N"));

    public HotkeyUiTests() => Directory.CreateDirectory(_dir);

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

    private string File(string name)
    {
        var path = Path.Combine(_dir, name);
        System.IO.File.WriteAllBytes(path, Png);
        return path;
    }

    private static string Run(string files, string steps, string until)
    {
        using var host = new Host("hotkey", files, steps);
        host.Click("Start");
        return host.WaitForStatus(s => s.Contains(until, StringComparison.Ordinal), until);
    }

    [Fact]
    public void The_wheel_takes_focus_and_enter_runs_the_choice_then_explorer_gets_focus_back()
    {
        var log = Run(File("a.png"), "Right,Enter", "CLOSED");
        Assert.StartsWith("OPEN fg=wheel hub=1 file", log, StringComparison.Ordinal);
        // Which format: whatever is highlighted (the tests share the owner's live desktop, and a real mouse
        // movement over the wheel moves the highlight, as it should). Arrow-key order is tested elsewhere.
        Assert.True(System.Text.RegularExpressions.Regex.IsMatch(log, @"\| APPLY [A-Z]+ 1 \|"), log);
        Assert.EndsWith("CLOSED fg=standin", log, StringComparison.Ordinal);
    }

    [Fact]
    public void Silent_gif_opens_video_options_and_enter_applies_mp4()
    {
        var path = Path.Combine(_dir, "clip.bin");
        System.IO.File.WriteAllBytes(path, Convert.FromBase64String("R0lGODlhAQABAIAAAAAAAP///ywAAAAAAQABAAACAUwAOw=="));
        var log = Run(path, "Right,Enter", "CLOSED");
        Assert.Contains("| APPLY MP4 1 |", log, StringComparison.Ordinal);
        Assert.EndsWith("CLOSED fg=standin", log, StringComparison.Ordinal);
    }

    [Fact]
    public void Esc_closes_without_running_anything_and_gives_focus_back()
    {
        var log = Run(File("a.png"), "Right,Esc", "CLOSED");
        Assert.DoesNotContain("APPLY", log, StringComparison.Ordinal);
        Assert.EndsWith("CLOSED fg=standin", log, StringComparison.Ordinal);
    }

    [Fact]
    public void Clicking_elsewhere_closes_it_and_leaves_the_focus_there()
    {
        var log = Run(File("a.png"), "Right,blur", "CLOSED");
        Assert.DoesNotContain("APPLY", log, StringComparison.Ordinal);
        Assert.EndsWith("CLOSED fg=status", log, StringComparison.Ordinal); // not pulled back to Explorer
    }

    [Fact]
    public void Tapping_the_file_tools_key_switches_wheels_without_a_drag()
    {
        var log = Run(File("a.png"), "Ctrl,Right,Enter", "CLOSED");
        Assert.Contains("| SWITCH Tools |", log, StringComparison.Ordinal);
        Assert.True(System.Text.RegularExpressions.Regex.IsMatch(log, @"\| SWITCH Tools \|.* APPLY-TOOL \w+ \S+ 1 \|"), log); // a tool ran, after the switch
    }

    [Fact]
    public void A_selected_folder_offers_actions_without_conversions()
    {
        var folder = Path.Combine(_dir, "photos");
        Directory.CreateDirectory(folder);
        var log = Run(folder, "Left,Enter", "CLOSED");
        Assert.StartsWith("OPEN fg=wheel hub=1 item", log, StringComparison.Ordinal);
        Assert.Contains("ACTION Terminal 1", log, StringComparison.Ordinal);
    }

    [Fact]
    public void File_actions_alt_switch_keeps_mixed_selection()
    {
        var log = Run(File("a.png") + "," + _dir, "Alt,Left,Left,Enter", "CLOSED");
        Assert.Contains("SWITCH Actions", log, StringComparison.Ordinal);
        Assert.Contains("ACTION CopyPath 2", log, StringComparison.Ordinal);
    }

    // ---- Settings: the shortcut box (decision B) ----

    [Fact]
    public void StoreCheckoutNeedsAnActiveLicenseAndRestoreRefreshesIt()
    {
        using var host = new Host("plan", _dir);
        var window = Host.WaitFor(() => host.TopLevel("Plan"), "plan");
        Host.Find(window, cf => cf.ByText("30 of 30 free conversions left"), "free");
        Host.Find(window, cf => cf.ByText("Unlock Pro · USD 9.99 once"), "buy").AsButton().Invoke();
        Host.Find(window, cf => cf.ByText("Purchase not confirmed. Use Restore purchases before trying again."), "pending");
        Host.Find(window, cf => cf.ByText("30 of 30 free conversions left"), "still free");
        Host.Find(window, cf => cf.ByText("Restore purchases"), "restore").AsButton().Invoke();
        Host.Find(window, cf => cf.ByText("WheelConvt Pro · Unlimited conversions"), "Pro");
    }

    private static Window Settings(Host host) => Host.WaitFor(() => host.TopLevel("Settings"), "settings window");

    private static void Save(Window settings) => Host.Find(settings, cf => cf.ByAutomationId("SaveSettings"), "Save").AsButton().Invoke();

    private static string Validation(Window settings) =>
        Host.WaitFor(() => settings.FindFirstDescendant(cf => cf.ByText("Windows already uses this shortcut. Choose another."))?.Name
            ?? settings.FindFirstDescendant(cf => cf.ByText("Another app already uses this shortcut. Choose another."))?.Name
            ?? settings.FindFirstDescendant(cf => cf.ByText("Use Ctrl or Alt (or both) in the shortcut."))?.Name
            ?? settings.FindFirstDescendant(cf => cf.ByText("Press a shortcut such as Ctrl+Alt+Space in the box."))?.Name, "validation message");

    [Theory]
    [InlineData("Alt+Space", "Windows already uses this shortcut. Choose another.")]
    [InlineData("Shift+K", "Use Ctrl or Alt (or both) in the shortcut.")]
    [InlineData("whatever", "Press a shortcut such as Ctrl+Alt+Space in the box.")]
    public void Settings_refuse_a_shortcut_that_cannot_be_used(string typed, string message)
    {
        using var host = new Host("settings");
        var settings = Settings(host);
        var box = Host.Find(settings, cf => cf.ByAutomationId("HotkeyBox"), "shortcut box").AsTextBox();
        Assert.Equal("Ctrl+Alt+Space", box.Text);
        box.Text = typed;
        Host.WaitFor(() => box.Text == typed ? typed : null, "shortcut text before saving");
        Save(settings);
        Assert.Equal(message, Validation(settings));
        Assert.Equal("READY", host.StatusText); // not saved
    }

    [Fact]
    public void Settings_warn_when_another_app_uses_the_shortcut()
    {
        using var host = new Host("settings", "taken");
        var settings = Settings(host);
        Host.Find(settings, cf => cf.ByAutomationId("HotkeyBox"), "shortcut box").AsTextBox().Text = "Ctrl+Alt+K";
        Save(settings);
        Assert.Equal("Another app already uses this shortcut. Choose another.", Validation(settings));
        Assert.Equal("READY", host.StatusText);
    }

    [Fact]
    public void Settings_save_a_new_shortcut_or_turn_it_off()
    {
        using (var host = new Host("settings"))
        {
            var settings = Settings(host);
            Host.Find(settings, cf => cf.ByAutomationId("HotkeyBox"), "shortcut box").AsTextBox().Text = "ctrl + shift + f7";
            Save(settings);
            Assert.EndsWith("hotkey=on:Ctrl+Shift+F7", host.WaitForStatus(s => s.StartsWith("SAVED", StringComparison.Ordinal), "saved"), StringComparison.Ordinal);
        }

        using (var host = new Host("settings"))
        {
            var settings = Settings(host);
            Host.Find(settings, cf => cf.ByAutomationId("HotkeyEnabled"), "on/off").AsCheckBox().IsChecked = false;
            Save(settings);
            Assert.EndsWith("hotkey=off:Ctrl+Alt+Space", host.WaitForStatus(s => s.StartsWith("SAVED", StringComparison.Ordinal), "saved"), StringComparison.Ordinal);
        }
    }
}

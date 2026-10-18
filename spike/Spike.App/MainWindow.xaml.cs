using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using Spike.Logic;

namespace Spike.App;

public sealed partial class MainWindow : Window
{
    private const int MaxLogLines = 300;
    private readonly SpikeHost _host;
    private readonly DispatcherTimer _status;

    public MainWindow(SpikeHost host)
    {
        _host = host;
        InitializeComponent();
        SpikeLog.Written += OnLogWritten;
        _host.Dropped += OnDropped;
        _status = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _status.Tick += (_, _) => UpdateStatus();
        _status.Start();
        UpdateStatus();
    }

    protected override void OnClosed(EventArgs e)
    {
        _status.Stop();
        SpikeLog.Written -= OnLogWritten;
        base.OnClosed(e);
    }

    private void UpdateStatus() =>
        Status.Text = $"Hooks active. Callback errors: {_host.HookCallbackErrors}. Dropped events: {_host.DroppedEvents}. Log file: {SpikeLog.FilePath}";

    private void OnLogWritten(object? sender, string line)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => OnLogWritten(sender, line));
            return;
        }

        LogList.Items.Add(line);
        while (LogList.Items.Count > MaxLogLines)
        {
            LogList.Items.RemoveAt(0);
        }

        LogList.ScrollIntoView(line);
    }

    private void OnDropped(object? sender, WheelDropEventArgs e)
    {
        var sb = new StringBuilder();
        sb.AppendLine(e.Target is null ? "Dropped on: hub (no action)" : $"Dropped on: {e.Target}");
        sb.AppendLine($"Formats: {string.Join(", ", e.Formats)}");
        foreach (var f in e.Files)
        {
            sb.AppendLine(f);
        }

        LastDrop.Text = sb.ToString();
    }

    private void OnKeyChecked(object sender, RoutedEventArgs e)
    {
        if (_host is null)
        {
            return; // fires during InitializeComponent for the default
        }

        _host.Key = sender == CtrlKey ? ModifierKey.Ctrl : sender == AltKey ? ModifierKey.Alt : ModifierKey.Shift;
    }

    private void OnOpenLog(object sender, RoutedEventArgs e)
    {
        var dir = Path.GetDirectoryName(SpikeLog.FilePath)!;
        Directory.CreateDirectory(dir);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = false })?.Dispose();
    }

    private void OnQuit(object sender, RoutedEventArgs e) => Close();
}

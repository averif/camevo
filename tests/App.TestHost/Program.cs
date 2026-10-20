using System.Threading.Channels;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using WheelConvt.App;
using WheelConvt.App.Logging;
using WheelConvt.App.Notifications;
using WheelConvt.App.Settings;
using WheelConvt.App.Wheel;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Interaction;
using WheelConvt.Core.Pipeline;
using WheelConvt.Core.Settings;
using WheelConvt.Core.Wheel;
using WheelConvt.Native.Interaction;

namespace WheelConvt.App.TestHost;

/// <summary>
/// Usage:
///   wheel png | jpg,png | none | folder | gif     show the wheel for that selection
///   settings                                       show the settings window (defaults)
///   notify                                         show a batch summary notification
///   convert &lt;input.png&gt; &lt;logdir&gt;                    real ConversionService batch to JPG on "Start"; "TrayUndo" = tray item
/// Results go to the "Status" window (AutomationId "Status") and stdout.
/// </summary>
internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var status = new TextBlock { Margin = new Thickness(8) };
        AutomationProperties.SetAutomationId(status, "Status");

        // Key buttons feed the same input path the app uses after the OS hook (channel → shared key
        // mapping → controller). FlaUI invokes them, so tests never inject real keystrokes into the
        // user's desktop and never depend on which window has focus.
        var keys = Channel.CreateUnbounded<InputEvent>();
        var panel = new StackPanel();
        panel.Children.Add(status);
        foreach (var (id, vk) in new[] { ("KeyRight", 0x27), ("KeyLeft", 0x25), ("KeyEnter", 0x0D), ("KeyEsc", 0x1B) })
        {
            var b = new Button { Content = id, Margin = new Thickness(2) };
            AutomationProperties.SetAutomationId(b, id);
            b.Click += (_, _) => keys.Writer.TryWrite(new InputEvent(InputKind.KeyDown, 0, 0, vk, System.Diagnostics.Stopwatch.GetTimestamp()));
            panel.Children.Add(b);
        }

        var statusWindow = new Window { Title = "WheelConvt test host", Width = 360, Height = 260, Content = panel, Left = 20, Top = 20, WindowStartupLocation = WindowStartupLocation.Manual };
        AutomationProperties.SetAutomationId(statusWindow, "TestHostStatus");

        void Report(string text)
        {
            status.Text = text;
            AutomationProperties.SetName(status, text);
            Console.WriteLine(text);
        }

        app.Startup += (_, _) =>
        {
            statusWindow.Show();
            Report("READY");
            switch (args.FirstOrDefault())
            {
                case "wheel":
                    ShowWheel(args.ElementAtOrDefault(1) ?? "png", Report, app.Dispatcher, keys.Reader);
                    break;
                case "settings":
                    var settings = new SettingsWindow(AppSettings.Default);
                    var ok = settings.ShowDialog() == true;
                    Report(ok ? $"SAVED jpeg={settings.Result!.Conversion.JpegQuality} key={settings.Result.WheelKey}" : "CANCELLED");
                    break;
                case "convert":
                    // Starts on request, so the test has seen READY first.
                    var start = new Button { Content = "Start", Margin = new Thickness(2) };
                    AutomationProperties.SetAutomationId(start, "Start");
                    var service = ConversionServiceFor(args[2]);
                    start.Click += (_, _) => _ = Convert(service, args[1], Report);
                    panel.Children.Add(start);

                    // What the tray menu's "Undo last conversion" item does (the notification area itself
                    // can't be driven reliably by UI Automation): enabled state, then the same call.
                    var trayUndo = new Button { Content = "TrayUndo", Margin = new Thickness(2) };
                    AutomationProperties.SetAutomationId(trayUndo, "TrayUndo");
                    trayUndo.Click += (_, _) =>
                    {
                        var enabled = service.CanUndo;
                        service.UndoLast("tray");
                        Report($"TRAYUNDO enabled={enabled}");
                    };
                    panel.Children.Add(trayUndo);
                    break;
                case "notify":
                    var n = new NotificationWindow();
                    n.UndoRequested += (_, _) => Report("UNDO");
                    n.ShowSummary(
                        new BatchSummary(
                        [
                            new FileResult(0, FileOutcome.Succeeded, @"C:\out\a.png"),
                            new FileResult(1, FileOutcome.Failed, Error: ConversionErrorCode.Corrupt),
                            new FileResult(2, FileOutcome.Skipped),
                        ]),
                        ImageFormat.Png);
                    break;
            }
        };
        statusWindow.Closed += (_, _) => app.Shutdown();
        return app.Run();
    }

    private static void ShowWheel(string scenario, Action<string> report, System.Windows.Threading.Dispatcher ui, ChannelReader<InputEvent> keys)
    {
        var matrix = DeclaredImageConverter.Matrix();
        var window = new WheelWindow();
        var controller = new WheelController(
            window,
            matrix,
            new HeldButtonScreen(new Screen()),
            new AppLog(Path.Combine(Path.GetTempPath(), "wcvt-testhost-logs")),
            (item, files) => report($"APPLY {item.Label} {item.FileIndexes.Count}"),
            () => report("CLOSED"));

        var screenCenter = new PixelPoint((int)(SystemParameters.PrimaryScreenWidth / 2), (int)(SystemParameters.PrimaryScreenHeight / 2));
        controller.Open(screenCenter, System.Diagnostics.Stopwatch.GetTimestamp());
        controller.ShowSelection(Selection(scenario));

        // Same path as the app after the OS hook: input events → shared wheel key mapping → controller.
        _ = Task.Run(async () =>
        {
            await foreach (var e in keys.ReadAllAsync())
            {
                if (e.Kind != InputKind.KeyDown || InteractionController.MapWheelKey(e.VirtualKey) is not { } key)
                {
                    continue;
                }

                _ = ui.BeginInvoke(() =>
                {
                    switch (key.Action)
                    {
                        case ControllerAction.Navigate:
                            controller.Navigate(key.Step);
                            break;
                        case ControllerAction.Apply:
                            controller.ApplyHighlighted();
                            break;
                        case ControllerAction.CancelWheel:
                            controller.Cancel();
                            break;
                    }
                });
            }
        });
    }

    /// <summary>The production path after a drop: ConversionService → BatchPipeline → safe output files →
    /// notification → Undo → real Recycle Bin. Only the sandboxed decoder is replaced (it copies bytes).</summary>
    private static ConversionService ConversionServiceFor(string logDirectory) =>
        new(
            () => AppSettings.Default,
            new CopyRunner(),
            new Native.Files.SafeOutputFileFactory(),
            DeclaredImageConverter.Matrix(),
            new Native.Files.RecycleBin(),
            new AppLog(logDirectory),
            maxParallel: 2);

    private static async Task Convert(ConversionService service, string input, Action<string> report)
    {
        await service.Start(
            new WheelItem(ImageFormat.Jpeg, [0], []),
            [new SelectedFile(input, false, DetectionResult.Of(ImageFormat.Png))]);
        report($"CONVERTED {service.LastSummary?.Succeeded ?? -1}");
    }

    private sealed class CopyRunner : IConversionRunner
    {
        public async Task<ConversionOutcome> RunAsync(ConversionJob job, Stream input, Stream output, IProgress<ConversionProgress> progress, CancellationToken cancellationToken)
        {
            await input.CopyToAsync(output, cancellationToken);
            return ConversionOutcome.Plain;
        }
    }

    private static IReadOnlyList<SelectedFile> Selection(string scenario) => scenario switch
    {
        "none" => [],
        "folder" => [new SelectedFile(@"C:\x\folder", true, DetectionResult.Unrecognized)],
        "gif" => [new SelectedFile(@"C:\x\a.gif", false, DetectionResult.UnsupportedFormat("GIF"))],
        _ => [.. scenario.Split(',').Select((ext, i) => new SelectedFile($@"C:\x\f{i}.{ext}", false, DetectionResult.Of(ext switch
        {
            "jpg" => ImageFormat.Jpeg,
            "webp" => ImageFormat.WebP,
            "heic" => ImageFormat.Heic,
            "tiff" => ImageFormat.Tiff,
            "avif" => ImageFormat.Avif,
            "svg" => ImageFormat.Svg,
            "bmp" => ImageFormat.Bmp,
            _ => ImageFormat.Png,
        })))],
    };
}

/// <summary>The real monitor queries, but the drag button reads as held: there is no real drag in the
/// test host, and the production watchdog would otherwise (correctly) close the wheel.</summary>
internal sealed class HeldButtonScreen(IScreen inner) : IScreen
{
    public (int X, int Y) DragThreshold => inner.DragThreshold;

    public bool IsDragButtonDown => true;

    public nint ForegroundWindow => inner.ForegroundWindow;

    public double ScaleAt(PixelPoint point) => inner.ScaleAt(point);

    public PixelRect WorkAreaAt(PixelPoint point) => inner.WorkAreaAt(point);
}

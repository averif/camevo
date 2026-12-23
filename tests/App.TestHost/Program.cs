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
using WheelConvt.Core.Tools;
using WheelConvt.Core.Wheel;
using WheelConvt.Native.Interaction;

namespace WheelConvt.App.TestHost;

/// <summary>
/// Usage:
///   wheel png | jpg,png | none | folder | gif     show the Conversions wheel for that selection
///   tools png | jpg,png | svg | ...                show the File tools wheel for that selection
///   switch png                                     Conversions wheel with "SwitchTools"/"SwitchConversions" buttons
///   trace png | jpg,png  center | topleft | ...    "Trace": pointer paths through the real drop-target
///                                                  path (OnEnter/OnOver/OnDrop) to every choice of every
///                                                  tool, with the wheel opened at that screen position
///   custom resize|compress|combine|crop &lt;files&gt; &lt;recent.json&gt; [portrait|fail]
///                                                  "Start": the real Custom dialog flow (see CustomScenario)
///   hotkey &lt;files&gt; &lt;steps&gt;                       the selection hotkey's wheel (see HotkeyScenario)
///   settings [taken]                               show the settings window (defaults); "taken": only
///                                                  the default shortcut counts as free
///   notify                                         show a batch summary notification
///   convert &lt;input.png&gt; &lt;logdir&gt;                    real ConversionService batch to JPG on "Start"; "Tool" = Rotate 90°
///                                                  right through the real tool pipeline; "TrayUndo" = tray item
/// Results go to the "Status" window (AutomationId "Status") and stdout.
/// </summary>
internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        if (args is ["render-wheel", var selection, var directory])
        {
            return RenderWheel(selection, directory);
        }
        var status = new TextBlock { Margin = new Thickness(8) };
        AutomationProperties.SetAutomationId(status, "Status");

        // Key buttons feed the same input path the app uses after the OS hook (channel → shared key
        // mapping → controller). FlaUI invokes them, so tests never inject real keystrokes into the
        // user's desktop and never depend on which window has focus.
        var keys = Channel.CreateUnbounded<InputEvent>();
        var panel = new StackPanel();
        panel.Children.Add(status);
        foreach (var (id, vk) in new[] { ("KeyRight", 0x27), ("KeyLeft", 0x25), ("KeyUp", 0x26), ("KeyDown", 0x28), ("KeyEnter", 0x0D), ("KeyEsc", 0x1B) })
        {
            var b = new Button { Content = id, Margin = new Thickness(2) };
            AutomationProperties.SetAutomationId(b, id);
            b.Click += (_, _) => keys.Writer.TryWrite(new InputEvent(InputKind.KeyDown, 0, 0, vk, System.Diagnostics.Stopwatch.GetTimestamp()));
            panel.Children.Add(b);
        }

        var statusWindow = new Window { Title = "WheelConvt test host", Width = 360, Height = 420, Content = new ScrollViewer { Content = panel }, Left = 20, Top = 20, WindowStartupLocation = WindowStartupLocation.Manual };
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
                case "shareInterop":
                    var connect = new Button { Content = "Connect" };
                    AutomationProperties.SetAutomationId(connect, "Connect");
                    connect.Click += (_, _) =>
                    {
                        try
                        {
                            using var sharing = new Native.Shell.DesktopShare(new System.Windows.Interop.WindowInteropHelper(statusWindow).Handle);
                            Report("CONNECTED");
                        }
                        catch (Exception ex)
                        {
                            Report($"UNAVAILABLE {ex.GetType().Name} {ex.HResult:X}");
                        }
                    };
                    panel.Children.Add(connect);
                    break;
                case "actions":
                    ShowWheel("actionDrop", Report, app.Dispatcher, keys.Reader, WheelKind.Actions, panel);
                    break;
                case "shelf":
                    var shelf = new Actions.ShelfWindow(_ => Report("CONVERT"), Report);
                    shelf.Add([@"C:\a.bin", @"C:\folder", @"C:\a.bin"]);
                    shelf.Show();
                    break;
                case "share":
                    new Actions.ShareWindow([@"C:\a.bin", @"C:\folder"]).Show();
                    break;
                case "wheel":
                    ShowWheel(args.ElementAtOrDefault(1) ?? "png", Report, app.Dispatcher, keys.Reader, WheelKind.Conversions, panel);
                    break;
                case "tools":
                    ShowWheel(args.ElementAtOrDefault(1) ?? "png", Report, app.Dispatcher, keys.Reader, WheelKind.Tools, panel);
                    break;
                case "switch":
                    ShowWheel(args.ElementAtOrDefault(1) ?? "png", Report, app.Dispatcher, keys.Reader, WheelKind.Conversions, panel, withSwitch: true);
                    break;
                case "trace":
                    var trace = new Button { Content = "Trace", Margin = new Thickness(2) };
                    AutomationProperties.SetAutomationId(trace, "Trace");
                    trace.Click += async (_, _) => Report(await PointerTrace.Run(Selection(args[1]), args[2]));
                    panel.Children.Add(trace);
                    break;
                case "custom":
                    CustomScenario.Add(args, panel, Report);
                    break;
                case "hotkey":
                    // Wait until the driver has observed READY before the wheel can report OPEN.
                    var hotkeyStart = new Button { Content = "Start", Margin = new Thickness(2) };
                    AutomationProperties.SetAutomationId(hotkeyStart, "Start");
                    hotkeyStart.Click += (_, _) => HotkeyScenario.Run(args, statusWindow, Report);
                    panel.Children.Add(hotkeyStart);
                    break;
                case "plan":
                    using (var meter = new MonthlyAllowance(Path.Combine(args[1], "usage"), TimeProvider.System))
                    {
                        new PlanWindow(new StorePlan(new TestCheckout(), meter)).ShowDialog();
                    }
                    break;
                case "settings":
                    // "settings taken": every shortcut but the default counts as used by another app.
                    Func<Hotkey, Native.Shell.HotkeyRegistration>? probe = args.ElementAtOrDefault(1) == "taken"
                        ? h => h == Hotkey.Default ? Native.Shell.HotkeyRegistration.Registered : Native.Shell.HotkeyRegistration.Taken
                        : null;
                    var settings = new SettingsWindow(AppSettings.Default, probe);
                    var ok = settings.ShowDialog() == true;
                    Report(ok ? $"SAVED jpeg={settings.Result!.Conversion.JpegQuality} key={settings.Result.WheelKey} tools={settings.Result.ToolsWheelKey} compress={settings.Result.CompressDefault} combine={settings.Result.CombinePageSize} hotkey={(settings.Result.SelectionHotkey.Enabled ? "on" : "off")}:{settings.Result.SelectionHotkey.Keys}" : "CANCELLED");
                    break;
                case "convert":
                    // Starts on request, so the test has seen READY first.
                    var start = new Button { Content = "Start", Margin = new Thickness(2) };
                    AutomationProperties.SetAutomationId(start, "Start");
                    var service = ConversionServiceFor(args[2]);
                    start.Click += (_, _) => _ = Convert(service, args[1], Report);
                    panel.Children.Add(start);

                    var tool = new Button { Content = "Tool", Margin = new Thickness(2) };
                    AutomationProperties.SetAutomationId(tool, "Tool");
                    tool.Click += (_, _) => _ = RunTool(service, args[1], Report);
                    panel.Children.Add(tool);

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

    // Render the real WPF overlay in isolation, without capturing any desktop content.
    private static int RenderWheel(string selection, string directory)
    {
        var window = new WheelWindow();
        var controller = new WheelController(window, DeclaredImageConverter.Matrix(),
            Engines.Images.ImageToolDeclarations.Catalog(), new HeldButtonScreen(new Screen()),
            new AppLog(directory), (_, _) => { }, (_, _) => { }, () => { });
        var kind = selection switch
        {
            "actions" => WheelKind.Actions,
            "tools" => WheelKind.Tools,
            _ => WheelKind.Conversions,
        };
        controller.Open(new PixelPoint(480, 480), System.Diagnostics.Stopwatch.GetTimestamp(), kind);
        controller.ShowSelection(Selection(selection));
        controller.Navigate(1);
        controller.Navigate(1);
        window.UpdateLayout();
        var visual = (FrameworkElement)window.Content;
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)WheelWindow.DipSize, (int)WheelWindow.DipSize, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        Directory.CreateDirectory(directory);
        using var output = File.Create(Path.Combine(directory, "wheel.png"));
        encoder.Save(output);
        controller.Cancel();
        window.Close();
        return 0;
    }

    private static void ShowWheel(string scenario, Action<string> report, System.Windows.Threading.Dispatcher ui, ChannelReader<InputEvent> keys, WheelKind kind, StackPanel panel, bool withSwitch = false)
    {
        var matrix = DeclaredImageConverter.Matrix();
        var window = new WheelWindow();
        var controller = new WheelController(
            window,
            matrix,
            Engines.Images.ImageToolDeclarations.Catalog(),
            new HeldButtonScreen(new Screen()),
            new AppLog(Path.Combine(Path.GetTempPath(), "wcvt-testhost-logs")),
            (item, files) => report($"APPLY {item.Label} {item.FileIndexes.Count}"),
            (choice, files) => report($"APPLY-TOOL {choice.Item.Id} {(choice.Custom ? "custom" : choice.PresetId ?? "default")} {choice.Item.FileIndexes.Count}"),
            () => { if (scenario is not ("silent" or "actionDrop")) { report("CLOSED"); } });

        controller.ActionChosen += (action, paths) => report($"ACTION {action} {paths.Count}");
        var screenCenter = new PixelPoint((int)(SystemParameters.PrimaryScreenWidth / 2), (int)(SystemParameters.PrimaryScreenHeight / 2));
        controller.Open(screenCenter, System.Diagnostics.Stopwatch.GetTimestamp(), kind);
        if (scenario == "actionDrop")
        {
            var payload = new DragPayload([@"C:\examples\folder", @"C:\examples\file.dat"], null);
            var point = window.ScreenPointFor(0, -90);
            controller.OnEnter(payload, point.X, point.Y);
            var dropAction = new Button { Content = "Drop" };
            AutomationProperties.SetAutomationId(dropAction, "DropAction");
            dropAction.Click += (_, _) => controller.OnDrop(payload, point.X, point.Y);
            panel.Children.Add(dropAction);
        }
        else
        {
            controller.ShowSelection(Selection(scenario));
        }

        if (scenario == "silent")
        {
            var drop = new Button { Content = "Drop", Margin = new Thickness(2) };
            AutomationProperties.SetAutomationId(drop, "Drop");
            drop.Click += (_, _) =>
            {
                var payload = new DragPayload([.. Selection(scenario).Select(f => f.Path)], null);
                var point = window.ScreenPointFor(0, -90);
                controller.OnEnter(payload, point.X, point.Y);
                controller.OnOver(point.X, point.Y);
                controller.OnDrop(payload, point.X, point.Y);
            };
            panel.Children.Add(drop);
        }

        if (withSwitch)
        {
            // What tapping the other wheel's key does (InteractionController emits SwitchWheel).
            foreach (var (id, target) in new[] { ("SwitchActions", WheelKind.Actions), ("SwitchTools", WheelKind.Tools), ("SwitchConversions", WheelKind.Conversions) })
            {
                var b = new Button { Content = id, Margin = new Thickness(2) };
                AutomationProperties.SetAutomationId(b, id);
                b.Click += (_, _) => controller.Switch(target);
                panel.Children.Add(b);
            }
        }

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
                            controller.Navigate(key.Step, InteractionController.IsVertical(e.VirtualKey));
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
            new CopyRunner(),
            new Native.Files.SafeOutputFileFactory(),
            DeclaredImageConverter.Matrix(),
            Engines.Images.ImageToolDeclarations.Catalog(),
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

    /// <summary>Rotate 90° right on one PNG, through the production ConversionService and tool pipeline.</summary>
    private static async Task RunTool(ConversionService service, string input, Action<string> report)
    {
        var catalog = Engines.Images.ImageToolDeclarations.Catalog();
        var decl = catalog.Find(ImageToolId.RotateFlip)!;
        var item = new ToolWheelItem(ImageToolId.RotateFlip, [0], [], decl.Presets, decl.DefaultPresetId, decl.HasCustom);
        await service.StartTool(new ToolChoice(item, null), [new SelectedFile(input, false, DetectionResult.Of(ImageFormat.Png))]);
        report($"TOOLED {service.LastSummary?.Created.Count() ?? -1}");
    }

    private sealed class CopyRunner : IConversionRunner, IToolRunner
    {
        public async Task<ConversionOutcome> RunAsync(ToolJob job, IReadOnlyList<Stream> inputs, Stream output, IProgress<ConversionProgress> progress, CancellationToken cancellationToken)
        {
            foreach (var input in inputs)
            {
                await input.CopyToAsync(output, cancellationToken);
            }

            return ConversionOutcome.Plain;
        }

        public async Task<ConversionOutcome> RunAsync(ConversionJob job, Stream input, Stream output, IProgress<ConversionProgress> progress, CancellationToken cancellationToken)
        {
            await input.CopyToAsync(output, cancellationToken);
            return ConversionOutcome.Plain;
        }
    }

    internal static IReadOnlyList<SelectedFile> Selection(string scenario) => scenario switch
    {
        "wav" => [new SelectedFile(@"C:\x\a.wav", false, DetectionResult.UnsupportedFormat("WAV"), new AudioSource(MediaHeader.Wav, false, 0))],
        "pdfs" => [new SelectedFile(@"C:\x\a.pdf", false, DetectionResult.UnsupportedFormat("PDF"), Data: Core.Formats.DataFormat.Pdf, CanPack: true),
            new SelectedFile(@"C:\x\b.pdf", false, DetectionResult.UnsupportedFormat("PDF"), Data: Core.Formats.DataFormat.Pdf, CanPack: true)],
        "captions" => [new SelectedFile(@"C:\x\test.srt", false, DetectionResult.Unrecognized, Data: Core.Formats.DataFormat.Srt, CanPack: true)],
        "archive" => [new SelectedFile(@"C:\x\test.zip", false, DetectionResult.Unrecognized, Data: Core.Formats.DataFormat.Zip, CanPack: true)],
        "tracks" => [.. Selection("wav"), .. Selection("wav")],
        "movies" => [.. Selection("movie"), .. Selection("silent")],
        "movie" => [new SelectedFile(@"C:\x\a.mov", false, DetectionResult.UnsupportedFormat("MOV"), new AudioSource(MediaHeader.QuickTime, true, 1), Video: MediaHeader.QuickTime)],
        "silent" => [new SelectedFile(@"C:\x\silent.mp4", false, DetectionResult.UnsupportedFormat("MP4"), Video: MediaHeader.Mp4)],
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

/// <summary>
/// The owner's Crop bug (2026-10-25) through the real window: for every choice of every tool, open the
/// File tools wheel at a screen position, move the pointer from the hub into the tool's slice, outward,
/// then along the choices band (screen points from the real window, its DPI scale and placement), and
/// drop there through the same IDropSink calls OLE makes. Checks the tool never changes on the way and
/// the drop runs exactly that choice. Then: a still pointer never overrides an arrow-key choice.
/// </summary>
internal static class PointerTrace
{
    private const double BandRadius = (ToolWheelLayout.PresetInnerRadius + ToolWheelLayout.OuterRadius) / 2;

    public static async Task<string> Run(IReadOnlyList<SelectedFile> selection, string placement)
    {
        var catalog = Engines.Images.ImageToolDeclarations.Catalog();
        var window = new WheelWindow();
        ToolChoice? applied = null;
        var controller = new WheelController(
            window,
            DeclaredImageConverter.Matrix(),
            catalog,
            new HeldButtonScreen(new Screen()),
            new AppLog(Path.Combine(Path.GetTempPath(), "wcvt-testhost-logs")),
            (_, _) => { },
            (choice, _) => applied = choice,
            () => { });
        var work = new Screen().WorkAreaAt(new PixelPoint(0, 0)); // the primary monitor
        var cursor = Cursor(work, placement);
        var payload = new DragPayload([.. selection.Select(f => f.Path)], null);
        var failures = new List<string>();
        var passed = 0;
        var total = 0;
        var inside = true;

        async Task<ToolWheelLayout> Open()
        {
            applied = null;
            controller.Open(cursor, System.Diagnostics.Stopwatch.GetTimestamp(), WheelKind.Tools);
            controller.ShowSelection(selection);
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
            return new ToolWheelLayout(controller.ToolSession.ToolCount);
        }

        (int X, int Y) At(double radius, double angle) => window.ScreenPointFor(radius * Math.Sin(angle), -radius * Math.Cos(angle));

        var first = await Open();
        var items = controller.ToolSession.Model!.Items;

        // Opened near an edge, the whole wheel must still be on the screen.
        for (var a = 0; a < 16; a++)
        {
            var (x, y) = At(ToolWheelLayout.OuterRadius, a * Math.PI / 8);
            inside &= x >= work.Left && x < work.Right && y >= work.Top && y < work.Bottom;
        }

        for (var t = 0; t < items.Count; t++)
        {
            for (var p = -1; p < items[t].ChoiceCount; p++) // -1: drop on the tool itself; last may be "Custom…"
            {
                total++;
                var layout = total == 1 ? first : await Open();
                var custom = items[t].IsCustom(p);
                var name = $"{items[t].Id}/{(p < 0 ? "tool" : custom ? "custom" : items[t].PresetId(p))}";
                var toolAngle = layout.ToolCenter(t);
                var end = p < 0 ? 80.0 : 124.0;
                var point = At(20, toolAngle);
                controller.OnEnter(payload, point.X, point.Y);
                var ok = true;
                for (var r = 22.0; r <= end && ok; r += 2)
                {
                    point = At(r, toolAngle);
                    controller.OnOver(point.X, point.Y);
                    ok = r <= ToolWheelLayout.HubRadius + 2 || controller.ToolSession.HighlightedTool == t;
                }

                if (p >= 0 && ok)
                {
                    var delta = layout.PresetCenter(t, p, items[t].ChoiceCount) - toolAngle;
                    delta = Math.Atan2(Math.Sin(delta), Math.Cos(delta));
                    var steps = Math.Max(1, (int)Math.Ceiling(Math.Abs(delta) / (Math.PI / 90)));
                    for (var i = 1; i <= steps && ok; i++)
                    {
                        point = At(end, toolAngle + (delta * i / steps));
                        controller.OnOver(point.X, point.Y);
                        ok = controller.ToolSession.HighlightedTool == t;
                    }
                }

                if (!ok)
                {
                    failures.Add($"{name}: tool changed to {controller.ToolSession.HighlightedTool}");
                    controller.Cancel();
                    continue;
                }

                controller.OnDrop(payload, point.X, point.Y);
                var expected = p < 0 ? items[t].Operation != null ? items[t].DefaultPresetId : items[t].Video?.Presets[0].ToString() ?? items[t].Audio?.Presets[0].ToString() : custom ? null : items[t].PresetId(p);
                if (applied is { } c && c.Item.Id == items[t].Id && c.Custom == custom && c.PresetId == expected)
                {
                    passed++;
                }
                else
                {
                    failures.Add($"{name}: applied {applied?.Item.Tool}/{(applied?.Custom == true ? "custom" : applied?.Preset?.Id ?? "tool")}");
                }
            }
        }

        // Arrow keys during the drag: a still pointer (OLE keeps calling DragOver) keeps the key's choice.
        var keys = "n/a";
        var multi = items.ToList().FindIndex(i => i.ChoiceCount - (i.CustomAvailable ? 1 : 0) >= 2);
        if (multi >= 0)
        {
            var layout = await Open();
            var point = At(20, layout.ToolCenter(multi));
            controller.OnEnter(payload, point.X, point.Y);
            foreach (var (radius, angle) in new[] { (80.0, layout.ToolCenter(multi)), (124.0, layout.PresetCenter(multi, 0, items[multi].ChoiceCount)) })
            {
                point = At(radius, angle);
                controller.OnOver(point.X, point.Y);
            }

            controller.Navigate(1); // Right: the next choice
            for (var i = 0; i < 5; i++)
            {
                controller.OnOver(point.X, point.Y);
            }

            var kept = controller.ToolSession.HighlightedPreset == 1;
            controller.ApplyHighlighted();
            keys = kept && applied?.PresetId == items[multi].PresetId(1) ? "ok" : $"failed (preset {controller.ToolSession.HighlightedPreset})";
            controller.Cancel();
        }

        return $"TRACE {passed}/{total} inside={inside} keys={keys}" + (failures.Count > 0 ? " | " + string.Join("; ", failures.Take(8)) : string.Empty);
    }

    private static PixelPoint Cursor(PixelRect w, string placement) => placement switch
    {
        "topleft" => new(w.Left + 2, w.Top + 2),
        "topright" => new(w.Right - 3, w.Top + 2),
        "bottomleft" => new(w.Left + 2, w.Bottom - 3),
        "bottomright" => new(w.Right - 3, w.Bottom - 3),
        "left" => new(w.Left + 2, (w.Top + w.Bottom) / 2),
        "right" => new(w.Right - 3, (w.Top + w.Bottom) / 2),
        "top" => new((w.Left + w.Right) / 2, w.Top + 2),
        "bottom" => new((w.Left + w.Right) / 2, w.Bottom - 3),
        _ => new((w.Left + w.Right) / 2, (w.Top + w.Bottom) / 2),
    };
}

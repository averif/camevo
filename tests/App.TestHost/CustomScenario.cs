using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using WheelConvt.App.Logging;
using WheelConvt.App.Tools;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Tools;
using WheelConvt.Core.Wheel;

namespace WheelConvt.App.TestHost;

/// <summary>
/// <c>custom &lt;tool&gt; &lt;file,file,…&gt; &lt;recent-values.json&gt; [preview]</c>: "Start" runs the production
/// <see cref="CustomToolFlow"/> for that tool's "Custom…" choice, with the real dialogs. Only the worker's
/// preview is replaced (<c>preview</c>: <c>portrait</c> = a 3000 × 4000 photo shown as 768 × 1024, the
/// shape a sideways phone photo has once upright; <c>fail</c> = the worker reports a damaged file).
/// Reports <c>CUSTOM &lt;tool&gt; &lt;parameters as JSON&gt; order=&lt;file indexes&gt;</c> or <c>CUSTOM-CANCELLED</c>.
/// "Assemblies" reports whether any image decoder library was ever loaded into this process.
/// </summary>
internal static class CustomScenario
{
    public static void Add(string[] args, StackPanel panel, Action<string> report)
    {
        if (args[1] is "merge" or "audio-merge")
        {
            var clips = args[2].Split(',').Select(path => new SelectedFile(path, false, DetectionResult.UnsupportedFormat("video"), Video: MediaHeader.Mp4)).ToList();
            var button = new Button { Content = "Start" };
            AutomationProperties.SetAutomationId(button, "Start");
            button.Click += (_, _) =>
            {
                var dialog = CombineDialog.ForMedia([.. Enumerable.Range(0, clips.Count)], clips, args[1] == "audio-merge");
                report(dialog.ShowDialog() == true ? $"CUSTOM Merge order={string.Join(",", dialog.Order)}" : "CUSTOM-CANCELLED");
            };
            panel.Children.Add(button);
            return;
        }

        var tool = Enum.Parse<ImageToolId>(args[1], ignoreCase: true);
        var files = args[2].Split(',').Select(path => new SelectedFile(path, false, DetectionResult.Of(Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".jpg" => ImageFormat.Jpeg,
            ".tif" or ".tiff" => ImageFormat.Tiff,
            ".bmp" => ImageFormat.Bmp,
            ".webp" => ImageFormat.WebP,
            _ => ImageFormat.Png,
        }))).ToList();
        var catalog = Engines.Images.ImageToolDeclarations.Catalog();
        var item = ToolWheelModel.Build(files, catalog).Items.Single(i => i.Tool == tool);
        var started = false;
        var flow = new CustomToolFlow(
            () => Core.Settings.AppSettings.Default,
            new FakePreviews(args.ElementAtOrDefault(4) ?? "portrait"),
            new RecentToolValuesStore(args[3]),
            catalog,
            (choice, _, parameters, order) =>
            {
                started = true;
                report($"CUSTOM {choice.Item.Tool} {JsonSerializer.Serialize(parameters)} order={(order is null ? "-" : string.Join(",", order))}");
                return Task.CompletedTask;
            },
            new AppLog(Path.Combine(Path.GetTempPath(), "wcvt-testhost-logs")));

        var start = new Button { Content = "Start", Margin = new Thickness(2) };
        AutomationProperties.SetAutomationId(start, "Start");
        start.Click += async (_, _) =>
        {
            await flow.RunAsync(new ToolChoice(item, null, Custom: true), files, new Size(900, 700));
            if (!started)
            {
                report("CUSTOM-CANCELLED");
            }
        };
        panel.Children.Add(start);

        var assemblies = new Button { Content = "Assemblies", Margin = new Thickness(2) };
        AutomationProperties.SetAutomationId(assemblies, "Assemblies");
        assemblies.Click += (_, _) =>
        {
            var decoders = AppDomain.CurrentDomain.GetAssemblies()
                .Select(a => a.GetName().Name ?? string.Empty)
                .Where(n => n.StartsWith("Magick", StringComparison.OrdinalIgnoreCase) || n.StartsWith("NetVips", StringComparison.OrdinalIgnoreCase) || n.Equals("System.Drawing.Common", StringComparison.OrdinalIgnoreCase))
                .ToList();
            report($"ASSEMBLIES decoders={decoders.Count} {string.Join(",", decoders)}");
        };
        panel.Children.Add(assemblies);
    }

    /// <summary>Stands in for the sandboxed worker: four coloured quadrants, red top-left, as raw BGRA.</summary>
    private sealed class FakePreviews(string kind) : IPreviewRunner
    {
        public async Task<ImagePreview> PreviewAsync(Stream input, ImageFormat format, ConversionOptions options, CancellationToken cancellationToken)
        {
            await Task.Delay(200, cancellationToken); // the window shows "Preparing the preview…" first
            if (kind == "fail")
            {
                throw new ConversionException(ConversionErrorCode.Corrupt);
            }

            const int w = 768, h = 1024;
            var bgra = new byte[w * h * 4];
            for (var y = 0; y < h; y++)
            {
                for (var x = 0; x < w; x++)
                {
                    var (r, g, b) = (x < w / 2, y < h / 2) switch
                    {
                        (true, true) => (220, 30, 30),
                        (false, true) => (30, 200, 30),
                        (true, false) => (30, 30, 220),
                        _ => (100, 100, 100),
                    };
                    var i = ((y * w) + x) * 4;
                    (bgra[i], bgra[i + 1], bgra[i + 2], bgra[i + 3]) = ((byte)b, (byte)g, (byte)r, 255);
                }
            }

            return new ImagePreview(w, h, 3000, 4000, bgra, []);
        }
    }
}

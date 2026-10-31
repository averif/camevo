using System.Windows;
using WheelConvt.App.Logging;
using WheelConvt.Core;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Output;
using WheelConvt.Core.Settings;
using WheelConvt.Core.Tools;
using WheelConvt.Core.Wheel;

namespace WheelConvt.App.Tools;

/// <summary>
/// "Custom…" on the File tools wheel (T9): after the wheel has closed, asks for the values in the tool's
/// dialog, remembers them (decision B), then runs the tool with them. Cancel runs nothing. For Crop the
/// preview comes from the sandboxed worker; the original is only ever opened read-only. Logs counts
/// and outcomes only, never names or paths.
/// </summary>
internal sealed class CustomToolFlow(
    Func<AppSettings> settings,
    IPreviewRunner previews,
    RecentToolValuesStore recent,
    ToolCatalog catalog,
    Func<ToolChoice, IReadOnlyList<SelectedFile>, ToolParameters, IReadOnlyList<int>?, Task> start,
    AppLog log)
{
    /// <param name="maxPicture">The largest picture size for the crop selector, in DIPs.</param>
    public async Task RunAsync(ToolChoice choice, IReadOnlyList<SelectedFile> files, Size maxPicture)
    {
        ArgumentNullException.ThrowIfNull(choice);
        ArgumentNullException.ThrowIfNull(files);
        var indexes = choice.Item.FileIndexes.Where(i => i >= 0 && i < files.Count).ToList();
        if (indexes.Count == 0)
        {
            return;
        }

        var values = recent.Load();
        ToolParameters? parameters = null;
        IReadOnlyList<int>? order = null;
        switch (choice.Item.Tool)
        {
            case ImageToolId.Resize:
                var resize = new ResizeDialog(values.Resize);
                if (resize.ShowDialog() == true && resize.Result is { } r)
                {
                    parameters = r;
                    values = values with { Resize = r };
                }

                break;
            case ImageToolId.Compress:
                var compress = new CompressDialog(values.Compress, [.. indexes.Select(i => files[i].Detection.Format).OfType<Core.Formats.ImageFormat>()]);
                if (compress.ShowDialog() == true && compress.Result is { } c)
                {
                    parameters = c;
                    values = values with { Compress = c };
                }

                break;
            case ImageToolId.Combine:
                var names = indexes
                    .Select(i => (FileIndex: i, Path: files[i].Path))
                    .OrderBy(f => System.IO.Path.GetFileName(f.Path), NaturalStringComparer.Instance)
                    .ThenBy(f => f.Path, NaturalStringComparer.Instance)
                    .Select(f => (f.FileIndex, System.IO.Path.GetFileName(f.Path)))
                    .ToList();
                var combine = new CombineDialog(values.CombinePageSize, names);
                if (combine.ShowDialog() == true && combine.Result is { } p)
                {
                    parameters = p;
                    order = combine.Order;
                    values = values with { CombinePageSize = p.PageSize };
                }

                break;
            case ImageToolId.Crop when indexes.Count == 1:
                (parameters, var aspect) = await CropAsync(files[indexes[0]], values.CropAspect, maxPicture);
                if (parameters is not null)
                {
                    values = values with { CropAspect = aspect };
                }

                break;
            default:
                log.Error($"custom {choice.Item.Tool}: not available for {indexes.Count} file(s)");
                return;
        }

        if (parameters is null)
        {
            log.Info($"custom {choice.Item.Tool}: cancelled");
            return;
        }

        if (!recent.Save(values))
        {
            log.Info("custom values: not remembered (could not write)");
        }

        log.Info($"custom {choice.Item.Tool}: started on {indexes.Count} file(s)");
        await start(choice, files, parameters, order);
    }

    private async Task<(ToolParameters? Parameters, CropAspect? Aspect)> CropAsync(SelectedFile file, CropAspect? recentAspect, Size maxPicture)
    {
        var aspects = catalog.Find(ImageToolId.Crop)?.Presets
            .Select(p => p.Parameters)
            .OfType<CropParameters>()
            .Where(c => c.Mode == CropMode.Aspect)
            .Select(c => new CropAspect(c.AspectWidth, c.AspectHeight))
            .ToList() ?? [];
        var window = new CropWindow(aspects, recentAspect, maxPicture);
        using var cts = new CancellationTokenSource();
        window.Closed += (_, _) => cts.Cancel(); // closing stops the worker if it is still busy
        var loading = LoadPreviewAsync(window, file, cts.Token);
        var ok = window.ShowDialog() == true;
        await loading;
        return ok && window.Result is { } rect ? (rect, window.ChosenAspect) : (null, null);
    }

    private async Task LoadPreviewAsync(CropWindow window, SelectedFile file, CancellationToken ct)
    {
        // The window shows itself first; the preview follows when the worker is done.
        await Task.Yield();
        try
        {
            if (file.Detection.Format is not { } format)
            {
                throw new ConversionException(ConversionErrorCode.UnsupportedFormat);
            }

            await using var source = SourceFile.OpenRead(file.Path);
            var preview = await previews.PreviewAsync(source, format, settings().Conversion, ct);
            if (!ct.IsCancellationRequested)
            {
                window.ShowPreview(preview);
                log.Info($"crop preview: {preview.Width}x{preview.Height}");
            }
        }
        catch (ConversionException ex) when (!ct.IsCancellationRequested)
        {
            log.Info($"crop preview failed: {ex.Code}");
            window.ShowFailure(UserMessages.For(ex.Code));
        }
        catch (Exception ex) when (ct.IsCancellationRequested && ex is ConversionException or OperationCanceledException)
        {
            log.Info("crop preview: cancelled"); // the window was closed first
        }
    }
}

using System.Globalization;

namespace WheelConvt.Core.Tools;

/// <summary>Names shown on the File tools wheel and its preset ring, generated from the tool and
/// its parameters (never hard-coded per wheel item). Text comes from the resources.</summary>
public static class ToolLabels
{
    public static string For(ImageToolId tool) => UserMessages.Text($"Tool_{tool}");

    /// <summary>The "Custom…" choice at the end of a tool's ring (T9).</summary>
    public static string Custom => UserMessages.Text("Preset_Custom");

    public static string For(ToolParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        return parameters switch
        {
            CompressParameters { TargetBytes: { } bytes } => Format("Preset_CompressTarget", FormatSize(bytes)),
            CompressParameters c => UserMessages.Text($"Preset_Compress_{c.CompressionLevel}"),
            ResizeParameters { Mode: ResizeMode.Percent } r => Format("Preset_ResizePercent", r.Value),
            ResizeParameters { Mode: ResizeMode.LongEdge } r => Format("Preset_ResizeLongEdge", r.Value),
            ResizeParameters { Mode: ResizeMode.Fit, Height: 0 } r => Format("Preset_ResizeFitWidth", r.Width),
            ResizeParameters { Mode: ResizeMode.Fit, Width: 0 } r => Format("Preset_ResizeFitHeight", r.Height),
            ResizeParameters { Mode: ResizeMode.Fit } r => Format("Preset_ResizeFit", r.Width, r.Height),
            ResizeParameters r => Format("Preset_ResizeExact", r.Width, r.Height),
            CropParameters { Mode: CropMode.Aspect } c => Format("Preset_CropAspect", c.AspectWidth, c.AspectHeight),
            CropParameters => UserMessages.Text("Preset_CropRectangle"),
            RotateFlipParameters r => UserMessages.Text($"Preset_{r.Transform}"),
            StripMetadataParameters => UserMessages.Text("Tool_StripMetadata"),
            CombineParameters c => UserMessages.Text($"Preset_Page_{c.PageSize}"),
            _ => throw new ArgumentOutOfRangeException(nameof(parameters)),
        };
    }

    private static string FormatSize(long bytes) =>
        bytes >= 1024 * 1024
            ? string.Format(CultureInfo.CurrentCulture, "{0:0.#} MB", bytes / (1024.0 * 1024))
            : string.Format(CultureInfo.CurrentCulture, "{0:0} KB", bytes / 1024.0);

    private static string Format(string key, params object[] args) =>
        string.Format(CultureInfo.CurrentCulture, UserMessages.Text(key), args);
}

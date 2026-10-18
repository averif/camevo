namespace WheelConvt.Core.Formats;

/// <summary>Image formats known to Phase 1. Whether a format is an input, an output, or both is
/// decided only by the capability matrix, never by this enum.</summary>
public enum ImageFormat
{
    Jpeg,
    Png,
    WebP,
    Heic,
    Tiff,
    Avif,
    Svg,
    Bmp,
    Pdf,
}

public static class ImageFormatInfo
{
    /// <summary>Canonical order used everywhere a list of formats is shown (wheel, docs).</summary>
    public static IReadOnlyList<ImageFormat> CanonicalOrder { get; } =
    [
        ImageFormat.Jpeg,
        ImageFormat.Png,
        ImageFormat.WebP,
        ImageFormat.Heic,
        ImageFormat.Tiff,
        ImageFormat.Avif,
        ImageFormat.Pdf,
        ImageFormat.Svg,
        ImageFormat.Bmp,
    ];

    /// <summary>Extension (without dot, lower case) used for output files.</summary>
    public static string Extension(this ImageFormat format) => format switch
    {
        ImageFormat.Jpeg => "jpg",
        ImageFormat.Png => "png",
        ImageFormat.WebP => "webp",
        ImageFormat.Heic => "heic",
        ImageFormat.Tiff => "tiff",
        ImageFormat.Avif => "avif",
        ImageFormat.Svg => "svg",
        ImageFormat.Bmp => "bmp",
        ImageFormat.Pdf => "pdf",
        _ => throw new ArgumentOutOfRangeException(nameof(format), format, null),
    };

    /// <summary>Short label shown on the wheel. Format names are not translated.</summary>
    public static string Label(this ImageFormat format) => format switch
    {
        ImageFormat.Jpeg => "JPG",
        ImageFormat.Png => "PNG",
        ImageFormat.WebP => "WEBP",
        ImageFormat.Heic => "HEIC",
        ImageFormat.Tiff => "TIFF",
        ImageFormat.Avif => "AVIF",
        ImageFormat.Svg => "SVG",
        ImageFormat.Bmp => "BMP",
        ImageFormat.Pdf => "PDF",
        _ => throw new ArgumentOutOfRangeException(nameof(format), format, null),
    };
}

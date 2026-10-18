namespace WheelConvt.Core.Conversion;

public enum AvifSpeed
{
    Best,
    Balanced,
    Fast,
}

public enum TiffCompression
{
    None,
    Lzw,
    Zip,
}

public enum PdfImageMode
{
    /// <summary>Lossless (JPEG sources are embedded as JPEG without recompression where possible).</summary>
    Lossless,

    /// <summary>Re-encode as JPEG 90 for a smaller file.</summary>
    SmallerJpeg,
}

public enum ColorHandling
{
    ConvertToSrgb,
    KeepOriginalProfile,
}

public readonly record struct RgbColor(byte R, byte G, byte B)
{
    public static RgbColor White { get; } = new(255, 255, 255);
}

/// <summary>
/// Everything a conversion needs to know, as an immutable snapshot. Defaults follow SPEC 5.2 and
/// the approved PHASE1_PLAN.md section 8. Do not change a default without the owner's OK.
/// </summary>
public sealed record ConversionOptions
{
    public static ConversionOptions Default { get; } = new();

    public int JpegQuality { get; init; } = 90;

    public int WebPQuality { get; init; } = 85;

    public bool WebPLossless { get; init; }

    public int AvifQuality { get; init; } = 60;

    public AvifSpeed AvifSpeed { get; init; } = AvifSpeed.Balanced;

    public int PngCompressionLevel { get; init; } = 6;

    public TiffCompression TiffCompression { get; init; } = TiffCompression.Lzw;

    public PdfImageMode PdfImageMode { get; init; } = PdfImageMode.Lossless;

    public bool KeepMetadata { get; init; } = true;

    public bool RemoveLocation { get; init; } = true;

    public ColorHandling ColorHandling { get; init; } = ColorHandling.ConvertToSrgb;

    public RgbColor JpegBackground { get; init; } = RgbColor.White;

    public int SvgLongSide { get; init; } = 2048;

    public ConversionLimits Limits { get; init; } = ConversionLimits.Default;
}

/// <summary>Hard safety limits checked from the header before any pixels are decoded.</summary>
public sealed record ConversionLimits
{
    public static ConversionLimits Default { get; } = new();

    public int MaxSide { get; init; } = 30_000;

    public long MaxPixels { get; init; } = 250_000_000;

    public int MaxPages { get; init; } = 500;

    public long MaxInputBytes { get; init; } = 2L * 1024 * 1024 * 1024;
}

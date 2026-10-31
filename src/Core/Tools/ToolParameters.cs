using System.Text.Json.Serialization;
using WheelConvt.Core.Conversion;

namespace WheelConvt.Core.Tools;

/// <summary>Why a tool's parameters were refused. Checked in the app before a job is sent and again
/// in the worker, so a bad value is a typed error, never a crash.</summary>
public enum ToolParameterError
{
    None,
    OutOfRange,
    UnknownValue,
    TooLarge,
}

/// <summary>Parameters for one tool. Each tool has exactly one parameter type (a closed set), so a
/// preset can't be applied to the wrong tool. Sent to the worker as JSON with a type name; an unknown
/// type name is refused when reading.</summary>
[JsonPolymorphic]
[JsonDerivedType(typeof(CompressParameters), "compress")]
[JsonDerivedType(typeof(ResizeParameters), "resize")]
[JsonDerivedType(typeof(CropParameters), "crop")]
[JsonDerivedType(typeof(RotateFlipParameters), "rotate-flip")]
[JsonDerivedType(typeof(StripMetadataParameters), "strip-metadata")]
[JsonDerivedType(typeof(CombineParameters), "combine")]
public abstract record ToolParameters
{
    private protected ToolParameters()
    {
    }

    [JsonIgnore]
    public abstract ImageToolId Tool { get; }

    /// <summary>Static bounds only. Bounds that depend on the decoded image (crop inside the image,
    /// at most 4× upscaling) are checked by the engine once it knows the size.</summary>
    public abstract ToolParameterError Validate();

    private protected static ToolParameterError Side(long value) =>
        value < 1 ? ToolParameterError.OutOfRange
        : value > ConversionLimits.Default.MaxSide ? ToolParameterError.TooLarge
        : ToolParameterError.None;
}

public enum CompressLevel
{
    Smaller,
    Smallest,
}

/// <summary>Compress to a level, or (custom) to at most <see cref="TargetBytes"/>.</summary>
public sealed record CompressParameters(CompressLevel CompressionLevel, long? TargetBytes) : ToolParameters
{
    public const long MinTargetBytes = 10 * 1024;
    public const long MaxTargetBytes = 1024L * 1024 * 1024;

    public override ImageToolId Tool => ImageToolId.Compress;

    public static CompressParameters Level(CompressLevel level) => new(level, null);

    public static CompressParameters TargetSize(long bytes) => new(CompressLevel.Smaller, bytes);

    public override ToolParameterError Validate() =>
        !Enum.IsDefined(CompressionLevel) ? ToolParameterError.UnknownValue
        : TargetBytes is { } t && (t < MinTargetBytes || t > MaxTargetBytes) ? ToolParameterError.OutOfRange
        : ToolParameterError.None;
}

public enum ResizeMode
{
    Percent,
    LongEdge,
    Exact,

    /// <summary>Fit inside <c>Width</c> × <c>Height</c>, keeping the aspect ratio; 0 means "any" for that
    /// side (at least one is set). Shrinks only, like <see cref="LongEdge"/> (T9 decision A).</summary>
    Fit,
}

/// <summary>Resize by percent, to a long edge (aspect kept), or to an exact size.</summary>
public sealed record ResizeParameters(ResizeMode Mode, int Value, int Width, int Height) : ToolParameters
{
    public const int MaxPercent = 400;

    public override ImageToolId Tool => ImageToolId.Resize;

    public static ResizeParameters Percent(int percent) => new(ResizeMode.Percent, percent, 0, 0);

    public static ResizeParameters LongEdge(int pixels) => new(ResizeMode.LongEdge, pixels, 0, 0);

    public static ResizeParameters Exact(int width, int height) => new(ResizeMode.Exact, 0, width, height);

    /// <summary>Fit inside a box; pass 0 for a side that may be any size.</summary>
    public static ResizeParameters Fit(int width, int height) => new(ResizeMode.Fit, 0, width, height);

    public override ToolParameterError Validate() => Mode switch
    {
        ResizeMode.Percent => Value is >= 1 and <= MaxPercent ? ToolParameterError.None : ToolParameterError.OutOfRange,
        ResizeMode.LongEdge => Side(Value),
        ResizeMode.Exact => Side(Width) is var w and not ToolParameterError.None ? w
            : Side(Height) is var h and not ToolParameterError.None ? h
            : (long)Width * Height > ConversionLimits.Default.MaxPixels ? ToolParameterError.TooLarge
            : ToolParameterError.None,
        ResizeMode.Fit => Width < 0 || Height < 0 || (Width == 0 && Height == 0) ? ToolParameterError.OutOfRange
            : Width > 0 && Side(Width) is var w and not ToolParameterError.None ? w
            : Height > 0 && Side(Height) is var h and not ToolParameterError.None ? h
            : ToolParameterError.None,
        _ => ToolParameterError.UnknownValue,
    };
}

public enum CropMode
{
    /// <summary>The largest centred area with this aspect ratio.</summary>
    Aspect,

    /// <summary>A rectangle in upright pixel coordinates (what the user sees).</summary>
    Rectangle,
}

public sealed record CropParameters(CropMode Mode, int AspectWidth, int AspectHeight, int X, int Y, int Width, int Height) : ToolParameters
{
    public const int MaxAspectTerm = 100;

    public override ImageToolId Tool => ImageToolId.Crop;

    public static CropParameters Aspect(int width, int height) => new(CropMode.Aspect, width, height, 0, 0, 0, 0);

    public static CropParameters Rectangle(int x, int y, int width, int height) => new(CropMode.Rectangle, 0, 0, x, y, width, height);

    public override ToolParameterError Validate()
    {
        switch (Mode)
        {
            case CropMode.Aspect:
                return AspectWidth is >= 1 and <= MaxAspectTerm && AspectHeight is >= 1 and <= MaxAspectTerm
                    ? ToolParameterError.None
                    : ToolParameterError.OutOfRange;
            case CropMode.Rectangle:
                if (X < 0 || Y < 0)
                {
                    return ToolParameterError.OutOfRange;
                }

                var w = Side(Width);
                if (w != ToolParameterError.None)
                {
                    return w;
                }

                var h = Side(Height);
                if (h != ToolParameterError.None)
                {
                    return h;
                }

                // The rectangle must end inside the largest image we ever decode.
                var max = ConversionLimits.Default.MaxSide;
                return (long)X + Width > max || (long)Y + Height > max ? ToolParameterError.TooLarge : ToolParameterError.None;
            default:
                return ToolParameterError.UnknownValue;
        }
    }
}

public enum RotateFlip
{
    Rotate90Clockwise,
    Rotate90CounterClockwise,
    Rotate180,
    FlipHorizontal,
    FlipVertical,
}

public sealed record RotateFlipParameters(RotateFlip Transform) : ToolParameters
{
    public override ImageToolId Tool => ImageToolId.RotateFlip;

    [JsonIgnore]
    public bool IsFlip => Transform is RotateFlip.FlipHorizontal or RotateFlip.FlipVertical;

    public override ToolParameterError Validate() =>
        Enum.IsDefined(Transform) ? ToolParameterError.None : ToolParameterError.UnknownValue;
}

/// <summary>Strip metadata has no options: EXIF, XMP, IPTC, comments and GPS go; the ICC profile stays.</summary>
public sealed record StripMetadataParameters : ToolParameters
{
    public override ImageToolId Tool => ImageToolId.StripMetadata;

    public override ToolParameterError Validate() => ToolParameterError.None;
}

public enum PdfPageSize
{
    /// <summary>Each page is its image's size (as Phase 1's image to PDF).</summary>
    ImageSize,

    /// <summary>A4, fitted with a margin, portrait or landscape per image.</summary>
    A4,

    /// <summary>US Letter, fitted with a margin, portrait or landscape per image.</summary>
    Letter,
}

public sealed record CombineParameters(PdfPageSize PageSize) : ToolParameters
{
    public override ImageToolId Tool => ImageToolId.Combine;

    public override ToolParameterError Validate() =>
        Enum.IsDefined(PageSize) ? ToolParameterError.None : ToolParameterError.UnknownValue;
}

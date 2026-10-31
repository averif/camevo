using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;

namespace WheelConvt.Core.Tools;

/// <summary>
/// A small upright picture of an image for the crop selector (PHASE2_PLAN.md section 2, T9). Made by the
/// sandboxed worker, never by the app: the app only receives raw pixels (<see cref="Bgra"/>, 4 bytes per
/// pixel, blue-green-red-alpha, straight alpha, top row first) and shows them without any image decoder.
/// <see cref="SourceWidth"/> × <see cref="SourceHeight"/> is the image as the tools see it: upright, at
/// its real size (first page or frame). Crop rectangles are in those pixels.
/// </summary>
public sealed record ImagePreview(int Width, int Height, int SourceWidth, int SourceHeight, byte[] Bgra, IReadOnlyList<ConversionNote> Notes)
{
    /// <summary>The longest side of a preview, in pixels.</summary>
    public const int MaxSide = 1024;

    /// <summary>The longest preview edge for a source of this upright size: never larger than the source.</summary>
    public static (int Width, int Height) SizeFor(int sourceWidth, int sourceHeight)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(sourceWidth, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(sourceHeight, 1);
        var longest = Math.Max(sourceWidth, sourceHeight);
        if (longest <= MaxSide)
        {
            return (sourceWidth, sourceHeight);
        }

        var scale = (double)MaxSide / longest;
        return (
            Math.Clamp((int)Math.Round(sourceWidth * scale, MidpointRounding.AwayFromZero), 1, MaxSide),
            Math.Clamp((int)Math.Round(sourceHeight * scale, MidpointRounding.AwayFromZero), 1, MaxSide));
    }

    /// <summary>
    /// Checks a preview that came from another process before anything is drawn: the sizes must be in
    /// range and agree with each other, and the pixel buffer must be exactly the size it claims. Returns
    /// false for anything else (the app then shows an error, never the pixels).
    /// </summary>
    public bool IsConsistent(ConversionLimits limits)
    {
        ArgumentNullException.ThrowIfNull(limits);
        if (SourceWidth < 1 || SourceHeight < 1 || SourceWidth > limits.MaxSide || SourceHeight > limits.MaxSide || (long)SourceWidth * SourceHeight > limits.MaxPixels)
        {
            return false;
        }

        return (Width, Height) == SizeFor(SourceWidth, SourceHeight)
            && Bgra is not null
            && Bgra.LongLength == (long)Width * Height * 4
            && Notes is not null;
    }
}

/// <summary>Makes an <see cref="ImagePreview"/> somewhere safe: the production implementation asks a
/// sandboxed worker process. Throws <see cref="ConversionException"/> for every expected failure.</summary>
public interface IPreviewRunner
{
    Task<ImagePreview> PreviewAsync(Stream input, ImageFormat format, ConversionOptions options, CancellationToken cancellationToken);
}

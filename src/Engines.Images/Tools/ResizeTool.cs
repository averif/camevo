using ImageMagick;
using ImageMagick.Formats;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Tools;

namespace WheelConvt.Engines.Images.Tools;

/// <summary>
/// Resize by percent, to a long edge, to fit a box, or to an exact size (Lanczos). Long-edge and fit
/// sizes never upscale: a file already that small is skipped. Percent and exact sizes may upscale up
/// to 4×. The output size
/// is checked against the decode limits from the header, before any pixels exist (plan section 3).
/// </summary>
public sealed class ResizeTool() : ImageToolBase(ImageToolId.Resize)
{
    /// <summary>Upscaling limit for custom sizes (PHASE2_PLAN.md section 5).</summary>
    public const int MaxUpscale = 4;

    /// <summary>The upright output size for an upright source, or null when nothing needs doing
    /// (long edge already small enough). Throws for sizes over the limits or more than 4× upscaling.</summary>
    internal static (uint Width, uint Height)? TargetSize(uint width, uint height, ResizeParameters p, ConversionLimits limits)
    {
        if (p.Mode == ResizeMode.LongEdge && Math.Max(width, height) <= (uint)p.Value)
        {
            return null; // long-edge sizes never upscale
        }

        // Fit inside the box (0 = any size on that side), keeping the aspect ratio; shrink only.
        var fit = Math.Min(p.Width > 0 ? p.Width / (double)width : double.PositiveInfinity, p.Height > 0 ? p.Height / (double)height : double.PositiveInfinity);
        if (p.Mode == ResizeMode.Fit && fit >= 1)
        {
            return null;
        }

        var (w, h) = p.Mode switch
        {
            ResizeMode.Percent => (Scale(width, p.Value / 100.0), Scale(height, p.Value / 100.0)),
            ResizeMode.LongEdge => width >= height
                ? ((long)p.Value, Scale(height, p.Value / (double)width))
                : (Scale(width, p.Value / (double)height), (long)p.Value),
            ResizeMode.Exact => ((long)p.Width, (long)p.Height),
            ResizeMode.Fit => (Math.Min(Scale(width, fit), p.Width > 0 ? p.Width : long.MaxValue), Math.Min(Scale(height, fit), p.Height > 0 ? p.Height : long.MaxValue)),
            _ => throw new ConversionException(ConversionErrorCode.InvalidToolSettings),
        };

        // Never 0 pixels on a side, however thin the image.
        w = Math.Max(1, w);
        h = Math.Max(1, h);

        if (w > (long)width * MaxUpscale || h > (long)height * MaxUpscale)
        {
            throw new ConversionException(ConversionErrorCode.InvalidToolSettings);
        }

        if (w > limits.MaxSide || h > limits.MaxSide || w * h > limits.MaxPixels)
        {
            throw new ConversionException(ConversionErrorCode.TooLarge);
        }

        return ((uint)w, (uint)h);
    }

    private static long Scale(uint side, double factor) => (long)Math.Round(side * factor, MidpointRounding.AwayFromZero);

    /// <summary>
    /// A libjpeg read-size hint (in stored, not upright, orientation) when the output is at most half
    /// the source on both sides: libjpeg then decodes at 1/2, 1/4 or 1/8 scale, which saves memory and
    /// time. libjpeg never scales below the hint, so the final resize is always a downscale.
    /// </summary>
    internal static MagickGeometry? JpegSizeHint(ImageConverter.HeaderFrame stored, (uint Width, uint Height) uprightTarget)
    {
        var (tw, th) = stored.SwapsSides ? (uprightTarget.Height, uprightTarget.Width) : uprightTarget;
        return tw * 2 <= stored.Width && th * 2 <= stored.Height ? new MagickGeometry(tw, th) : null;
    }

    private protected override object? Plan(IReadOnlyList<ImageConverter.HeaderFrame> frames, ImageFormat from, ToolParameters parameters, MagickReadSettings settings, ConversionLimits limits, out ToolSkip? skip)
    {
        var p = (ResizeParameters)parameters;

        // Output sizes come from the declared (upright) size, so a reduced-scale JPEG decode below
        // can't change them.
        var planned = frames.Select(f => new PlannedFrame(f.UprightWidth, f.UprightHeight, TargetSize(f.UprightWidth, f.UprightHeight, p, limits))).ToList();
        if (planned.Sum(f => f.Target is { } t ? (long)t.Width * t.Height : (long)f.UprightWidth * f.UprightHeight) > MaxTotalPixels)
        {
            throw new ConversionException(ConversionErrorCode.TooLarge);
        }

        skip = planned.All(f => f.Target is null) ? ToolSkip.AlreadySmallEnough : null;
        if (skip is null && from == ImageFormat.Jpeg && frames.Count == 1 && planned[0].Target is { } target && JpegSizeHint(frames[0], target) is { } hint)
        {
            settings.SetDefines(new JpegReadDefines { Size = hint });
        }

        return planned;
    }

    /// <summary>The upright size the plan assumed for a frame, and the output size worked out from it.</summary>
    private sealed record PlannedFrame(uint UprightWidth, uint UprightHeight, (uint Width, uint Height)? Target);

    /// <summary>
    /// The planned output size, corrected if the header read didn't know the orientation. ImageMagick's
    /// header-only read reports EXIF orientation for JPEG but not for WebP (found by the orientation
    /// tests): the plan then used the stored, unrotated shape. The decoded, upright frame shows the truth.
    /// </summary>
    private static (uint Width, uint Height)? Corrected(PlannedFrame f, MagickImage image, ResizeParameters p, ConversionLimits limits)
    {
        var plannedLandscape = f.UprightWidth > f.UprightHeight;
        var actualLandscape = image.Width > image.Height;
        return f.UprightWidth != f.UprightHeight && image.Width != image.Height && plannedLandscape != actualLandscape
            ? TargetSize(f.UprightHeight, f.UprightWidth, p, limits)
            : f.Target;
    }

    // Vector input is rendered straight at the requested long edge instead of being scaled afterwards.
    private protected override int SvgLongSide(ToolParameters parameters, ConversionOptions options) =>
        parameters is ResizeParameters { Mode: ResizeMode.LongEdge } p ? p.Value : options.SvgLongSide;

    private protected override bool Transform(MagickImage image, int frameIndex, ToolParameters parameters, object? plan, ConversionLimits limits)
    {
        var p = (ResizeParameters)parameters;
        var target = plan is IReadOnlyList<PlannedFrame> planned
            ? Corrected(planned[frameIndex], image, p, limits)
            : p is { Mode: ResizeMode.LongEdge } && Math.Max(image.Width, image.Height) == (uint)p.Value
                ? null // SVG already rendered at this long edge
                : TargetSize(image.Width, image.Height, p, limits);
        if (target is not { } t || (t.Width == image.Width && t.Height == image.Height))
        {
            return false; // already this size (e.g. a small page of a multi-page TIFF): left as it is
        }

        image.Resize(new MagickGeometry(t.Width, t.Height) { IgnoreAspectRatio = true }, FilterType.Lanczos);
        return true;
    }
}

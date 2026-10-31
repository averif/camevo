using ImageMagick;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Tools;

namespace WheelConvt.Engines.Images.Tools;

/// <summary>
/// The crop selector's preview (PHASE2_PLAN.md section 2, T9), made in the worker with every Phase 1
/// safeguard: the same decode path the tools use (forced format, header checked before pixels, SVG
/// sanitised and rendered at the size Crop renders it, cut-off files refused), the first page or frame,
/// made upright exactly as a tool would (<see cref="ImageConverter.Prepare"/>), then scaled to at most
/// <see cref="ImagePreview.MaxSide"/> and handed out as raw 8-bit BGRA pixels.
/// </summary>
public static class PreviewRenderer
{
    public static async Task<ImagePreview> RenderAsync(Stream input, ImageFormat format, ConversionOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(options);
        if (!ImageToolDeclarations.All.Single(d => d.Id == ImageToolId.Crop).Inputs.Contains(format))
        {
            throw new ConversionException(ConversionErrorCode.UnsupportedFormat);
        }

        MagickSetup.EnsureInitialized();
        var bytes = await ImageConverter.ReadAllAsync(input, options.Limits.MaxInputBytes, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            return Render(bytes, format, options, cancellationToken);
        }
        catch (ConversionException)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ImageConverter.Map(ex) is { } code)
        {
            throw new ConversionException(code, ex);
        }
    }

    private static ImagePreview Render(byte[] bytes, ImageFormat format, ConversionOptions options, CancellationToken ct)
    {
        var notes = new List<ConversionNote>();
        using var frames = ImageConverter.Decode(ref bytes, format, allPages: false, options, notes, new Progress<ConversionProgress>(), ct);
        ct.ThrowIfCancellationRequested();

        // Upright and in the colours the tool's output will have (target as Crop would write it).
        var image = (MagickImage)frames[0];
        ImageConverter.Prepare(image, ToolOutput.FormatFor(ToolOutputRule.SameFormat, format), options);
        if (image.ColorSpace != ColorSpace.sRGB)
        {
            image.ColorSpace = ColorSpace.sRGB;
        }

        var sourceWidth = checked((int)image.Width);
        var sourceHeight = checked((int)image.Height);
        var (w, h) = ImagePreview.SizeFor(sourceWidth, sourceHeight);
        if (w != sourceWidth || h != sourceHeight)
        {
            image.Resize(new MagickGeometry((uint)w, (uint)h) { IgnoreAspectRatio = true }, FilterType.Triangle);
        }

        if (image.Width != (uint)w || image.Height != (uint)h)
        {
            throw new ConversionException(ConversionErrorCode.Internal);
        }

        using var pixels = image.GetPixels();
        var bgra = pixels.ToByteArray(PixelMapping.BGRA) ?? throw new ConversionException(ConversionErrorCode.Internal);
        var preview = new ImagePreview(w, h, sourceWidth, sourceHeight, bgra, notes);
        return preview.IsConsistent(options.Limits) ? preview : throw new ConversionException(ConversionErrorCode.Internal);
    }
}

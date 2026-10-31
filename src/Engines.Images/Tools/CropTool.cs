using ImageMagick;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Tools;

namespace WheelConvt.Engines.Images.Tools;

/// <summary>
/// Crop to a centred aspect ratio, or to a rectangle in upright pixel coordinates (what the user sees,
/// after EXIF orientation). The camera's EXIF thumbnail, which would still show the cut-away parts, is
/// removed by <see cref="ImageToolBase"/>. An image already of the chosen shape is skipped.
/// </summary>
public sealed class CropTool() : ImageToolBase(ImageToolId.Crop)
{
    private protected override ToolSkip? NothingChanged => ToolSkip.NothingToCrop;

    /// <summary>The area to keep in an upright <paramref name="width"/> × <paramref name="height"/>
    /// image. Throws for a rectangle that doesn't fit inside the image.</summary>
    internal static (int X, int Y, uint Width, uint Height) Area(uint width, uint height, CropParameters p)
    {
        switch (p.Mode)
        {
            case CropMode.Aspect:
                uint w = width, h = height;
                if ((long)width * p.AspectHeight > (long)height * p.AspectWidth)
                {
                    w = (uint)Math.Clamp(Math.Round((double)height * p.AspectWidth / p.AspectHeight, MidpointRounding.AwayFromZero), 1, width);
                }
                else
                {
                    h = (uint)Math.Clamp(Math.Round((double)width * p.AspectHeight / p.AspectWidth, MidpointRounding.AwayFromZero), 1, height);
                }

                return ((int)((width - w) / 2), (int)((height - h) / 2), w, h);
            case CropMode.Rectangle:
                // Also a multi-page TIFF with a page smaller than the first (T9 decision C).
                if ((long)p.X + p.Width > width || (long)p.Y + p.Height > height)
                {
                    throw new ConversionException(ConversionErrorCode.CropOutsideImage);
                }

                return (p.X, p.Y, (uint)p.Width, (uint)p.Height);
            default:
                throw new ConversionException(ConversionErrorCode.InvalidToolSettings);
        }
    }

    private protected override bool Transform(MagickImage image, int frameIndex, ToolParameters parameters, object? plan, ConversionLimits limits)
    {
        // Auto-orienting some orientations (e.g. 7, transverse) leaves a virtual-canvas offset that would
        // shift the crop (found by the orientation tests): coordinates must be relative to the pixels.
        image.ResetPage();
        var (x, y, w, h) = Area(image.Width, image.Height, (CropParameters)parameters);
        if (x == 0 && y == 0 && w == image.Width && h == image.Height)
        {
            return false;
        }

        image.Crop(new MagickGeometry(x, y, w, h));
        image.ResetPage(); // drop the virtual canvas offset, or some formats keep the old canvas size
        return true;
    }
}

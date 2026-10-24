using ImageMagick;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Tools;

namespace WheelConvt.Engines.Images.Tools;

/// <summary>Rotate by 90° steps or mirror, applied to the upright image (what the user sees).</summary>
public sealed class RotateFlipTool() : ImageToolBase(ImageToolId.RotateFlip)
{
    private protected override bool Transform(MagickImage image, int frameIndex, ToolParameters parameters, object? plan, ConversionLimits limits)
    {
        switch (((RotateFlipParameters)parameters).Transform)
        {
            case RotateFlip.Rotate90Clockwise:
                image.Rotate(90);
                break;
            case RotateFlip.Rotate90CounterClockwise:
                image.Rotate(270);
                break;
            case RotateFlip.Rotate180:
                image.Rotate(180);
                break;
            case RotateFlip.FlipHorizontal:
                image.Flop(); // ImageMagick: Flop mirrors left-right
                break;
            case RotateFlip.FlipVertical:
                image.Flip(); // ImageMagick: Flip mirrors top-bottom
                break;
            default:
                throw new ConversionException(ConversionErrorCode.InvalidToolSettings);
        }

        return true;
    }
}

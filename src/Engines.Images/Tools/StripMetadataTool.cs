using ImageMagick;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Tools;

namespace WheelConvt.Engines.Images.Tools;

/// <summary>
/// Removes EXIF, XMP, IPTC, comments and location, and keeps the colour profile (PHASE2_PLAN.md
/// section 5). Location goes regardless of the "remove location" setting: that is the point of the
/// tool. JPEG and PNG are rewritten losslessly by <see cref="LosslessStrip"/> (pixels untouched); the
/// file is still fully decoded first, so a damaged or cut-off file fails exactly as in every other
/// tool. Other formats, and PNGs that need rotating, go through ImageMagick with pixels made upright.
/// </summary>
public sealed class StripMetadataTool() : ImageToolBase(ImageToolId.StripMetadata)
{
    private protected override bool Transform(MagickImage image, int frameIndex, ToolParameters parameters, object? plan, ConversionLimits limits)
    {
        var icc = image.GetColorProfile();
        image.Strip();
        if (icc is not null)
        {
            image.SetProfile(icc);
        }

        // ImageMagick also keeps metadata as image properties (exif:*, xmp:*, date:*, comment) and
        // writes some of them out again, e.g. as PNG text chunks (the Phase 1 GPS leak). Drop them all.
        foreach (var name in image.AttributeNames.ToList())
        {
            image.RemoveAttribute(name);
        }

        return true;
    }

    private protected override ToolSkip? Write(MagickImageCollection frames, ImageFormat target, ToolParameters parameters, ConversionOptions options, uint? sourceQuality, byte[] input, Stream output, List<ConversionNote> notes)
    {
        var lossless = target switch
        {
            ImageFormat.Jpeg when IsJpeg(input) => LosslessStrip.Jpeg(input),
            ImageFormat.Png when IsPng(input) => LosslessStrip.Png(input), // null: needs the re-encode below
            _ => null,
        };

        if (lossless is not null)
        {
            output.Write(lossless);
            return null;
        }

        return base.Write(frames, target, parameters, options, sourceQuality, input, output, notes);
    }

    // The target equals the source format for JPEG and PNG, but check the bytes, not the label.
    private static bool IsJpeg(byte[] b) => b.Length > 2 && b[0] == 0xFF && b[1] == 0xD8;

    private static bool IsPng(byte[] b) => b.Length > 8 && b[0] == 0x89 && b[1] == (byte)'P' && b[2] == (byte)'N' && b[3] == (byte)'G';
}

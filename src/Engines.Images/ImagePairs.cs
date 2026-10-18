using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;

namespace WheelConvt.Engines.Images;

/// <summary>The image engine's declared conversion pairs (SPEC 2.2): 8 inputs × 7 outputs minus
/// identities = 50 pairs. HEIC output is declared but disabled until a licensing decision is made.</summary>
public static class ImagePairs
{
    public const string HeicOutputDisabledReason =
        "HEIC output needs an HEVC encoder; disabled until a licensing decision is recorded (SPEC 5.2).";

    public static IReadOnlyList<ImageFormat> Inputs { get; } =
        [ImageFormat.Jpeg, ImageFormat.Png, ImageFormat.WebP, ImageFormat.Heic, ImageFormat.Tiff, ImageFormat.Avif, ImageFormat.Svg, ImageFormat.Bmp];

    public static IReadOnlyList<ImageFormat> Outputs { get; } =
        [ImageFormat.Jpeg, ImageFormat.Png, ImageFormat.WebP, ImageFormat.Heic, ImageFormat.Tiff, ImageFormat.Avif, ImageFormat.Pdf];

    public static IReadOnlyList<ConversionPair> All { get; } = Build();

    private static List<ConversionPair> Build()
    {
        var pairs = new List<ConversionPair>();
        foreach (var from in Inputs)
        {
            foreach (var to in Outputs)
            {
                if (from == to)
                {
                    continue;
                }

                pairs.Add(to == ImageFormat.Heic
                    ? new ConversionPair(from, to, PairStatus.DisabledPendingDecision, HeicOutputDisabledReason)
                    : new ConversionPair(from, to));
            }
        }

        return pairs;
    }
}

using ImageMagick;
using ImageMagick.Formats;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Tools;

namespace WheelConvt.Engines.Images.Tools;

/// <summary>
/// Make a file smaller in its own format (PHASE2_PLAN.md section 5). The result is kept only if it is
/// smaller than the original (Q9); otherwise nothing is written. Settings per output format:
/// <list type="bullet">
/// <item>JPG: quality 80 (Smaller) / 65 (Smallest), optimised Huffman coding; a target size uses
/// ImageMagick's jpeg:extent search.</item>
/// <item>PNG: Smaller is lossless (zlib level 9); Smallest reduces to 256 colours with dithering.</item>
/// <item>WebP: a lossless WebP stays lossless at Smaller; otherwise quality 75 / 60; method 6.</item>
/// <item>AVIF: quality 50 / 40.</item>
/// <item>TIFF: lossless ZIP at both levels, every page.</item>
/// </list>
/// Target sizes for WebP and AVIF search the quality (at most <see cref="MaxTargetEncodes"/> encodes);
/// lossless outputs (PNG, TIFF) have no target size.
/// </summary>
public sealed class CompressTool() : ImageToolBase(ImageToolId.Compress)
{
    public const int MaxTargetEncodes = 7;

    private protected override object? Plan(IReadOnlyList<ImageConverter.HeaderFrame> frames, ImageFormat from, ToolParameters parameters, MagickReadSettings settings, ConversionLimits limits, out ToolSkip? skip)
    {
        skip = null;
        var target = ToolOutput.FormatFor(ToolOutputRule.SameFormat, from);
        if (((CompressParameters)parameters).TargetBytes is not null && target is ImageFormat.Png or ImageFormat.Tiff)
        {
            throw new ConversionException(ConversionErrorCode.InvalidToolSettings); // lossless: no size to aim at
        }

        return null;
    }

    // Compress changes the encoding, not the pixels.
    private protected override bool Transform(MagickImage image, int frameIndex, ToolParameters parameters, object? plan, ConversionLimits limits) => true;

    private protected override ToolSkip? Write(MagickImageCollection frames, ImageFormat target, ToolParameters parameters, ConversionOptions options, uint? sourceQuality, byte[] input, Stream output, List<ConversionNote> notes)
    {
        var p = (CompressParameters)parameters;
        var smallest = p.CompressionLevel == CompressLevel.Smallest;
        byte[] result;
        if (target == ImageFormat.Tiff)
        {
            result = Encoded(s =>
            {
                foreach (var frame in frames)
                {
                    frame.Settings.Compression = CompressionMethod.Zip;
                }

                frames.Write(s, MagickFormat.Tiff);
            });
        }
        else
        {
            var image = (MagickImage)frames[0];
            result = target switch
            {
                ImageFormat.Jpeg => Jpeg(image, smallest ? 65u : 80u, p.TargetBytes),
                ImageFormat.Png => Png(image, smallest),
                ImageFormat.WebP => WebP(image, smallest, p.TargetBytes, IsLosslessWebP(input)),
                ImageFormat.Avif => Avif(image, smallest, p.TargetBytes, options),
                _ => throw new ConversionException(ConversionErrorCode.UnsupportedFormat),
            };
        }

        if (result.LongLength >= input.LongLength)
        {
            return ToolSkip.NotSmaller;
        }

        if (p.TargetBytes is { } t && result.LongLength > t)
        {
            notes.Add(ConversionNote.TargetSizeNotReached);
        }

        output.Write(result);
        return null;
    }

    private static byte[] Encoded(Action<Stream> write)
    {
        using var buffer = new MemoryStream();
        write(buffer);
        return buffer.ToArray();
    }

    private static byte[] Jpeg(MagickImage image, uint quality, long? targetBytes)
    {
        var defines = new JpegWriteDefines { OptimizeCoding = true };
        if (targetBytes is { } t)
        {
            // jpeg:extent is in kilobytes (installed Magick.NET docs) and searches the quality itself.
            defines.Extent = (int)Math.Clamp(t / 1024, 1, int.MaxValue);
        }
        else
        {
            image.Quality = quality;
        }

        return Encoded(s => image.Write(s, defines));
    }

    private static byte[] Png(MagickImage image, bool smallest)
    {
        if (!smallest)
        {
            return Encoded(s => image.Write(s, new PngWriteDefines { CompressionLevel = 9 }));
        }

        image.Quantize(new QuantizeSettings { Colors = 256, DitherMethod = DitherMethod.FloydSteinberg });
        var colorType = image.HasAlpha ? ColorType.PaletteAlpha : ColorType.Palette;
        return Encoded(s => image.Write(s, new PngWriteDefines { CompressionLevel = 9, ColorType = colorType }));
    }

    private static byte[] WebP(MagickImage image, bool smallest, long? targetBytes, bool sourceLossless)
    {
        if (targetBytes is null && sourceLossless && !smallest)
        {
            return Encoded(s => image.Write(s, new WebPWriteDefines { Lossless = true, Method = 6 }));
        }

        byte[] At(uint q)
        {
            image.Quality = q;
            return Encoded(s => image.Write(s, new WebPWriteDefines { Lossless = false, Method = 6 }));
        }

        return targetBytes is { } t ? Search(At, t) : At(smallest ? 60u : 75u);
    }

    private static byte[] Avif(MagickImage image, bool smallest, long? targetBytes, ConversionOptions options)
    {
        byte[] At(uint q)
        {
            image.Quality = q;
            image.Settings.SetDefine(MagickFormat.Heic, "speed", options.AvifSpeed switch
            {
                AvifSpeed.Best => 4,
                AvifSpeed.Fast => 8,
                _ => 6,
            });
            return Encoded(s => image.Write(s, MagickFormat.Avif));
        }

        return targetBytes is { } t ? Search(At, t) : At(smallest ? 40u : 50u);
    }

    /// <summary>Binary search for the highest quality whose result fits <paramref name="target"/>, at
    /// most <see cref="MaxTargetEncodes"/> encodes. If nothing fits, the lowest quality tried is used.</summary>
    internal static byte[] Search(Func<uint, byte[]> encodeAt, long target)
    {
        uint lo = 1, hi = 95;
        byte[]? best = null;
        byte[]? smallestTried = null;
        for (var i = 0; i < MaxTargetEncodes && lo <= hi; i++)
        {
            var q = (lo + hi) / 2;
            var r = encodeAt(q);
            if (smallestTried is null || r.Length < smallestTried.Length)
            {
                smallestTried = r;
            }

            if (r.LongLength <= target)
            {
                best = r;
                lo = q + 1;
            }
            else
            {
                hi = q - 1;
            }
        }

        return best ?? smallestTried!;
    }

    /// <summary>True if the WebP's image data is lossless (VP8L), read from its RIFF chunks.</summary>
    internal static bool IsLosslessWebP(byte[] webp)
    {
        var at = 12; // after "RIFF", size, "WEBP"
        while (at + 8 <= webp.Length)
        {
            var fourcc = webp.AsSpan(at, 4);
            if (fourcc.SequenceEqual("VP8L"u8))
            {
                return true;
            }

            if (fourcc.SequenceEqual("VP8 "u8))
            {
                return false;
            }

            var size = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(webp.AsSpan(at + 4, 4));
            if (size > int.MaxValue - 9 - at)
            {
                return false; // damaged size: treat as lossy (never used for a security decision)
            }

            at += 8 + (int)size + (int)(size & 1);
        }

        return false;
    }
}

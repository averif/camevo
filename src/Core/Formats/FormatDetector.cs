using System.Buffers.Binary;
using System.Text;

namespace WheelConvt.Core.Formats;

public enum DetectionOutcome
{
    /// <summary>A format we know (see <see cref="DetectionResult.Format"/>).</summary>
    Recognized,

    /// <summary>The file is empty.</summary>
    Empty,

    /// <summary>A real format we recognise but do not handle (see <see cref="DetectionResult.UnsupportedName"/>).</summary>
    Unsupported,

    /// <summary>Nothing we recognise.</summary>
    Unrecognized,
}

public readonly record struct DetectionResult(DetectionOutcome Outcome, ImageFormat? Format, string? UnsupportedName)
{
    public MediaHeader? Media { get; init; }

    internal static DetectionResult UnsupportedMedia(MediaHeader media, string? name = null) =>
        UnsupportedFormat(name ?? media.ToString()) with { Media = media };

    public static DetectionResult Empty { get; } = new(DetectionOutcome.Empty, null, null);

    public static DetectionResult Unrecognized { get; } = new(DetectionOutcome.Unrecognized, null, null);

    public static DetectionResult Of(ImageFormat format) => new(DetectionOutcome.Recognized, format, null);

    public static DetectionResult UnsupportedFormat(string name) => new(DetectionOutcome.Unsupported, null, name);
}

/// <summary>
/// Detects the real format from the first bytes of a file (magic bytes), never from the
/// extension. Reads at most <see cref="HeaderLength"/> bytes and decodes nothing, so it is safe
/// to run in the main process on hostile input.
/// </summary>
public static class FormatDetector
{
    public const int HeaderLength = 4096;

    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly int[] BmpDibHeaderSizes = [12, 40, 52, 56, 64, 108, 124];
    private static readonly string[] AvifBrands = ["avif", "avis"];
    private static readonly string[] HeicBrands = ["heic", "heix", "heim", "heis", "hevc", "hevx"];

    public static async Task<DetectionResult> DetectAsync(Stream stream, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var buffer = new byte[HeaderLength];
        var read = await stream.ReadAtLeastAsync(buffer, HeaderLength, throwOnEndOfStream: false, cancellationToken)
            .ConfigureAwait(false);
        return Detect(buffer.AsSpan(0, read));
    }

    public static DetectionResult Detect(ReadOnlySpan<byte> header)
    {
        if (header.IsEmpty)
        {
            return DetectionResult.Empty;
        }

        if (header.Length > HeaderLength)
        {
            header = header[..HeaderLength];
        }

        if (header.StartsWith(PngSignature))
        {
            return DetectionResult.Of(ImageFormat.Png);
        }

        if (header.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]))
        {
            return DetectionResult.Of(ImageFormat.Jpeg);
        }

        if (IsWebP(header))
        {
            return DetectionResult.Of(ImageFormat.WebP);
        }

        if (IsTiff(header))
        {
            return DetectionResult.Of(ImageFormat.Tiff);
        }

        if (IsBmp(header))
        {
            return DetectionResult.Of(ImageFormat.Bmp);
        }

        if (TryIsoBmff(header, out var bmff))
        {
            return bmff;
        }

        if (MediaHeaderDetector.Detect(header) is { } media)
        {
            return DetectionResult.UnsupportedMedia(media, media == MediaHeader.Gif ? "GIF" : null);
        }

        if (header.StartsWith("%PDF-"u8))
        {
            return DetectionResult.UnsupportedFormat("PDF");
        }

        if (header.StartsWith((ReadOnlySpan<byte>)[0x1F, 0x8B]))
        {
            // Could be SVGZ. Compressed SVG is rejected in Phase 1 (decompression-bomb risk).
            return DetectionResult.UnsupportedFormat("GZIP");
        }

        return IsSvg(header) ? DetectionResult.Of(ImageFormat.Svg) : DetectionResult.Unrecognized;
    }

    private static bool IsWebP(ReadOnlySpan<byte> h) =>
        h.Length >= 16
        && h.StartsWith("RIFF"u8)
        && h[8..12].SequenceEqual("WEBP"u8)
        && (h[12..16].SequenceEqual("VP8 "u8) || h[12..16].SequenceEqual("VP8L"u8) || h[12..16].SequenceEqual("VP8X"u8));

    private static bool IsTiff(ReadOnlySpan<byte> h) =>
        h.StartsWith((ReadOnlySpan<byte>)[0x49, 0x49, 0x2A, 0x00])     // II*\0  little-endian TIFF
        || h.StartsWith((ReadOnlySpan<byte>)[0x4D, 0x4D, 0x00, 0x2A])  // MM\0*  big-endian TIFF
        || h.StartsWith((ReadOnlySpan<byte>)[0x49, 0x49, 0x2B, 0x00])  // BigTIFF LE
        || h.StartsWith((ReadOnlySpan<byte>)[0x4D, 0x4D, 0x00, 0x2B]); // BigTIFF BE

    private static bool IsBmp(ReadOnlySpan<byte> h)
    {
        // "BM" alone is too weak (any text starting with "BM"). Require a known DIB header size
        // and a pixel-data offset that lies after the headers.
        if (h.Length < 18 || h[0] != (byte)'B' || h[1] != (byte)'M')
        {
            return false;
        }

        var pixelOffset = BinaryPrimitives.ReadUInt32LittleEndian(h[10..14]);
        var dibSize = BinaryPrimitives.ReadInt32LittleEndian(h[14..18]);
        return Array.IndexOf(BmpDibHeaderSizes, dibSize) >= 0 && pixelOffset >= 14u + (uint)dibSize;
    }

    private static bool TryIsoBmff(ReadOnlySpan<byte> h, out DetectionResult result)
    {
        result = default;
        if (h.Length < 16 || !h[4..8].SequenceEqual("ftyp"u8))
        {
            return false;
        }

        var boxSize = BinaryPrimitives.ReadUInt32BigEndian(h[0..4]);
        if (boxSize < 16 || boxSize % 4 != 0)
        {
            result = DetectionResult.Unrecognized;
            return true;
        }

        var end = (int)Math.Min(boxSize, (uint)h.Length);
        var major = Brand(h[8..12]);
        var brands = new List<string> { major };
        for (var i = 16; i + 4 <= end; i += 4)
        {
            brands.Add(Brand(h[i..(i + 4)]));
        }

        // The major brand decides when it is specific; otherwise look at the compatible brands.
        result = Classify([major]) ?? Classify(brands) ?? ClassifyMedia(major);
        return true;
    }

    private static DetectionResult? Classify(IReadOnlyCollection<string> brands)
    {
        if (brands.Any(b => Array.IndexOf(AvifBrands, b) >= 0))
        {
            return DetectionResult.Of(ImageFormat.Avif);
        }

        if (brands.Any(b => Array.IndexOf(HeicBrands, b) >= 0))
        {
            return DetectionResult.Of(ImageFormat.Heic);
        }

        return null;
    }

    private static DetectionResult ClassifyMedia(string major) => major switch
    {
        "M4A " => DetectionResult.UnsupportedMedia(MediaHeader.M4A),
        "qt  " => DetectionResult.UnsupportedMedia(MediaHeader.QuickTime, "video"),
        "isom" or "iso2" or "iso3" or "iso4" or "iso5" or "iso6" or "mp41" or "mp42" or "M4V " =>
            DetectionResult.UnsupportedMedia(MediaHeader.Mp4, "video"),
        "3gp4" or "3gp5" => DetectionResult.UnsupportedFormat("video"),
        _ => DetectionResult.Unrecognized,
    };

    private static string Brand(ReadOnlySpan<byte> b) => Encoding.Latin1.GetString(b);

    private static bool IsSvg(ReadOnlySpan<byte> h)
    {
        string text;
        if (h.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE]))
        {
            text = Encoding.Unicode.GetString(h[2..]);
        }
        else if (h.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF]))
        {
            text = Encoding.BigEndianUnicode.GetString(h[2..]);
        }
        else
        {
            if (h.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]))
            {
                h = h[3..];
            }

            // Any NUL byte in an 8-bit text file means binary data, not SVG.
            if (h.IndexOf((byte)0) >= 0)
            {
                return false;
            }

            text = Encoding.UTF8.GetString(h);
        }

        return FirstElementIsSvg(text);
    }

    // Skips whitespace, <?...?> processing instructions, <!-- comments --> and <!DOCTYPE ...>
    // (including an internal [subset]) and checks that the first element is <svg.
    private static bool FirstElementIsSvg(string s)
    {
        var i = 0;
        while (true)
        {
            while (i < s.Length && char.IsWhiteSpace(s[i]))
            {
                i++;
            }

            if (i >= s.Length || s[i] != '<')
            {
                return false;
            }

            if (Starts(s, i, "<?"))
            {
                i = IndexAfter(s, i + 2, "?>");
            }
            else if (Starts(s, i, "<!--"))
            {
                i = IndexAfter(s, i + 4, "-->");
            }
            else if (Starts(s, i, "<!DOCTYPE"))
            {
                i = AfterDoctype(s, i + 9);
            }
            else
            {
                if (!Starts(s, i, "<svg") || i + 4 >= s.Length)
                {
                    return false;
                }

                var next = s[i + 4];
                return char.IsWhiteSpace(next) || next is '>' or '/';
            }

            if (i < 0)
            {
                return false; // construct not closed within the header
            }
        }
    }

    private static bool Starts(string s, int i, string token) =>
        string.CompareOrdinal(s, i, token, 0, token.Length) == 0;

    private static int IndexAfter(string s, int from, string token)
    {
        var at = s.IndexOf(token, from, StringComparison.Ordinal);
        return at < 0 ? -1 : at + token.Length;
    }

    private static int AfterDoctype(string s, int from)
    {
        var depth = 0;
        for (var i = from; i < s.Length; i++)
        {
            switch (s[i])
            {
                case '[':
                    depth++;
                    break;
                case ']':
                    depth--;
                    break;
                case '>' when depth <= 0:
                    return i + 1;
            }
        }

        return -1;
    }
}

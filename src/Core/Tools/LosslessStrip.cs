using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;
using WheelConvt.Core.Conversion;

namespace WheelConvt.Core.Tools;

/// <summary>
/// Removes metadata from JPEG and PNG files without decoding or re-encoding pixels (PHASE2_PLAN.md
/// section 5, Strip metadata). The input is hostile: every length is bounds-checked, structure errors
/// throw <see cref="ConversionException"/> (Corrupt), and nothing else is thrown. It runs only in the
/// sandboxed worker.
/// <para>JPEG keeps: JFIF APP0 (its thumbnail zeroed), ICC APP2, Adobe APP14 (needed for CMYK), and
/// every coding segment. Drops: EXIF, XMP, IPTC/Photoshop APP13, comments, all other APPn, and
/// anything after the end-of-image marker (motion-photo video, extra images). A rotated JPEG (EXIF or
/// XMP orientation 2-8) keeps a minimal EXIF holding only that orientation, so it looks the same.</para>
/// <para>PNG keeps the pixel, colour and animation chunks; drops text, eXIf, tIME and unknown
/// ancillary chunks. Returns null (re-encode instead) for a rotated PNG or an unknown critical chunk.</para>
/// </summary>
public static class LosslessStrip
{
    /// <summary>Upper bound on segments or chunks; real files have far fewer.</summary>
    public const int MaxParts = 100_000;

    private static readonly byte[] JfifId = "JFIF\0"u8.ToArray();
    private static readonly byte[] ExifId = "Exif\0\0"u8.ToArray();
    private static readonly byte[] XmpId = "http://ns.adobe.com/xap/1.0/\0"u8.ToArray();
    private static readonly byte[] IccId = "ICC_PROFILE\0"u8.ToArray();
    private static readonly byte[] AdobeId = "Adobe"u8.ToArray();
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private static readonly HashSet<string> PngKeep =
    [
        "IHDR", "PLTE", "IDAT", "IEND",
        "tRNS", "iCCP", "gAMA", "cHRM", "sRGB", "sBIT", "pHYs", "bKGD", "cICP", "mDCv", "cLLi",
        "acTL", "fcTL", "fdAT",
    ];

    private static readonly Regex XmpOrientationPattern = new(
        "tiff:Orientation\\s*(?:=\\s*[\"']|>)\\s*([1-8])",
        RegexOptions.CultureInvariant,
        TimeSpan.FromMilliseconds(200));

    public static byte[] Jpeg(ReadOnlySpan<byte> input)
    {
        if (input.Length < 4 || input[0] != 0xFF || input[1] != 0xD8)
        {
            throw Corrupt();
        }

        var parts = new List<byte[]> { new byte[] { 0xFF, 0xD8 } };
        var insertAt = 1; // where a minimal EXIF goes: after SOI, or after a leading JFIF APP0
        int exifOrientation = 0, xmpOrientation = 0;
        bool sawFrame = false, sawScan = false, sawEnd = false;
        var pos = 2;
        for (var count = 0; !sawEnd; count++)
        {
            if (count > MaxParts || pos >= input.Length || input[pos] != 0xFF)
            {
                throw Corrupt();
            }

            while (pos < input.Length && input[pos] == 0xFF)
            {
                pos++; // fill bytes
            }

            if (pos >= input.Length)
            {
                throw Corrupt();
            }

            var marker = input[pos++];
            switch (marker)
            {
                case 0xD8 or 0x00:
                    throw Corrupt();
                case 0xD9:
                    parts.Add([0xFF, 0xD9]);
                    sawEnd = true; // anything after this is dropped
                    continue;
                case (>= 0xD0 and <= 0xD7) or 0x01:
                    parts.Add([0xFF, marker]); // standalone markers carry no length
                    continue;
            }

            if (pos + 2 > input.Length)
            {
                throw Corrupt();
            }

            var length = BinaryPrimitives.ReadUInt16BigEndian(input[pos..]);
            if (length < 2 || pos + length > input.Length)
            {
                throw Corrupt();
            }

            var payload = input.Slice(pos + 2, length - 2);
            var segment = input.Slice(pos - 2, length + 2);
            pos += length;

            switch (marker)
            {
                case 0xE0: // APP0: keep JFIF only, with no thumbnail
                    if (payload.Length >= 14 && payload.StartsWith(JfifId))
                    {
                        var jfif = new byte[2 + 2 + 14];
                        jfif[0] = 0xFF;
                        jfif[1] = 0xE0;
                        BinaryPrimitives.WriteUInt16BigEndian(jfif.AsSpan(2), 16);
                        payload[..12].CopyTo(jfif.AsSpan(4)); // id, version, units, densities
                        parts.Add(jfif);                       // thumbnail width/height stay 0
                        if (parts.Count == 2)
                        {
                            insertAt = 2;
                        }
                    }

                    break;
                case 0xE1: // APP1: EXIF or XMP; remember the orientation, keep nothing
                    if (payload.StartsWith(ExifId))
                    {
                        exifOrientation = ExifOrientation(payload[ExifId.Length..]);
                    }
                    else if (payload.StartsWith(XmpId))
                    {
                        xmpOrientation = XmpOrientation(payload[XmpId.Length..]);
                    }

                    break;
                case 0xE2:
                    if (payload.StartsWith(IccId))
                    {
                        parts.Add(segment.ToArray());
                    }

                    break;
                case 0xEE:
                    if (payload.StartsWith(AdobeId))
                    {
                        parts.Add(segment.ToArray());
                    }

                    break;
                case (>= 0xE3 and <= 0xEF) or 0xFE:
                    break; // other application segments and comments
                case 0xDA: // start of scan: copy the entropy-coded data up to the next real marker
                    if (!sawFrame)
                    {
                        throw Corrupt();
                    }

                    sawScan = true;
                    parts.Add(segment.ToArray());
                    var end = pos;
                    while (true)
                    {
                        if (end >= input.Length - 1)
                        {
                            throw Corrupt(); // data runs to the end with no end-of-image
                        }

                        if (input[end] == 0xFF && input[end + 1] != 0x00 && input[end + 1] is not (>= 0xD0 and <= 0xD7) and not 0xFF)
                        {
                            break;
                        }

                        end += input[end] == 0xFF && input[end + 1] != 0xFF ? 2 : 1;
                    }

                    parts.Add(input[pos..end].ToArray());
                    pos = end;
                    break;
                default:
                    // Start-of-frame markers: C0-CF except C4 (DHT), C8 (reserved) and CC (DAC).
                    if (marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC)
                    {
                        sawFrame = true;
                    }

                    parts.Add(segment.ToArray());
                    break;
            }
        }

        if (!sawFrame || !sawScan)
        {
            throw Corrupt();
        }

        var orientation = exifOrientation != 0 ? exifOrientation : xmpOrientation;
        if (orientation is >= 2 and <= 8)
        {
            parts.Insert(insertAt, MinimalExif(orientation));
        }

        return Concat(parts);
    }

    /// <summary>The stripped PNG, or null when it must be re-encoded instead (a rotated PNG, compressed
    /// XMP that can't be checked for rotation, or a critical chunk this code doesn't know).</summary>
    public static byte[]? Png(ReadOnlySpan<byte> input)
    {
        if (input.Length < PngSignature.Length || !input.StartsWith(PngSignature))
        {
            throw Corrupt();
        }

        var parts = new List<byte[]> { PngSignature };
        var pos = PngSignature.Length;
        bool sawHeader = false, sawData = false;
        for (var count = 0; ; count++)
        {
            if (count > MaxParts || pos + 12 > input.Length)
            {
                throw Corrupt();
            }

            var length = BinaryPrimitives.ReadUInt32BigEndian(input[pos..]);
            if (length > int.MaxValue || pos + 12L + length > input.Length)
            {
                throw Corrupt();
            }

            var type = input.Slice(pos + 4, 4);
            foreach (var b in type)
            {
                if (b is not ((>= (byte)'A' and <= (byte)'Z') or (>= (byte)'a' and <= (byte)'z')))
                {
                    throw Corrupt();
                }
            }

            var name = Encoding.ASCII.GetString(type);
            var data = input.Slice(pos + 8, (int)length);
            var chunk = input.Slice(pos, 12 + (int)length);
            pos += 12 + (int)length;

            if (!sawHeader && name != "IHDR")
            {
                throw Corrupt();
            }

            sawHeader = true;
            switch (name)
            {
                case "IEND":
                    if (!sawData)
                    {
                        throw Corrupt();
                    }

                    parts.Add(chunk.ToArray());
                    return Concat(parts); // anything after IEND is dropped
                case "IDAT":
                    sawData = true;
                    break;
                case "eXIf":
                    if (ExifOrientation(data) is >= 2 and <= 8)
                    {
                        return null;
                    }

                    continue;
                case "iTXt" when data.StartsWith("XML:com.adobe.xmp\0"u8):
                    // keyword (18 bytes incl. NUL), compression flag, compression method, then the rest
                    if (data.Length < 20 || data[18] != 0 || XmpOrientation(XmpText(data)) is >= 2 and <= 8)
                    {
                        return null; // compressed XMP can't be checked cheaply: re-encode to be safe
                    }

                    continue;
            }

            if (PngKeep.Contains(name))
            {
                parts.Add(chunk.ToArray());
            }
            else if ((type[0] & 0x20) == 0)
            {
                return null; // unknown critical chunk: dropping it could break the image
            }
        }
    }

    /// <summary>EXIF orientation (1-8) from a TIFF-structured block, or 0 if absent or unreadable.</summary>
    internal static int ExifOrientation(ReadOnlySpan<byte> tiff)
    {
        if (tiff.Length < 8)
        {
            return 0;
        }

        bool little;
        if (tiff[0] == 'I' && tiff[1] == 'I')
        {
            little = true;
        }
        else if (tiff[0] == 'M' && tiff[1] == 'M')
        {
            little = false;
        }
        else
        {
            return 0;
        }

        ushort U16(ReadOnlySpan<byte> s) => little ? BinaryPrimitives.ReadUInt16LittleEndian(s) : BinaryPrimitives.ReadUInt16BigEndian(s);
        uint U32(ReadOnlySpan<byte> s) => little ? BinaryPrimitives.ReadUInt32LittleEndian(s) : BinaryPrimitives.ReadUInt32BigEndian(s);

        if (U16(tiff[2..]) != 42)
        {
            return 0;
        }

        var ifd = U32(tiff[4..]);
        if (ifd < 8 || ifd > tiff.Length - 2)
        {
            return 0;
        }

        var entries = U16(tiff[(int)ifd..]);
        for (var i = 0; i < entries; i++)
        {
            var at = (long)ifd + 2 + (12L * i);
            if (at + 12 > tiff.Length)
            {
                return 0;
            }

            var e = tiff.Slice((int)at, 12);
            if (U16(e) == 0x0112 && U16(e[2..]) == 3)
            {
                var v = U16(e[8..]);
                return v is >= 1 and <= 8 ? v : 0;
            }
        }

        return 0;
    }

    /// <summary>tiff:Orientation (1-8) from an XMP packet, or 0.</summary>
    internal static int XmpOrientation(ReadOnlySpan<byte> xmp)
    {
        try
        {
            var m = XmpOrientationPattern.Match(Encoding.UTF8.GetString(xmp));
            return m.Success ? m.Groups[1].Value[0] - '0' : 0;
        }
        catch (RegexMatchTimeoutException)
        {
            return 0;
        }
    }

    // iTXt: keyword\0 compression-flag compression-method language\0 translated-keyword\0 text
    private static ReadOnlySpan<byte> XmpText(ReadOnlySpan<byte> data)
    {
        var rest = data[20..]; // after "XML:com.adobe.xmp\0", flag and method
        for (var skip = 0; skip < 2; skip++)
        {
            var zero = rest.IndexOf((byte)0);
            if (zero < 0)
            {
                return [];
            }

            rest = rest[(zero + 1)..];
        }

        return rest;
    }

    private static byte[] MinimalExif(int orientation)
    {
        // APP1 "Exif\0\0", little-endian TIFF header, IFD0 with one SHORT entry: Orientation.
        var seg = new byte[2 + 2 + 6 + 8 + 2 + 12 + 4];
        seg[0] = 0xFF;
        seg[1] = 0xE1;
        BinaryPrimitives.WriteUInt16BigEndian(seg.AsSpan(2), (ushort)(seg.Length - 2));
        ExifId.CopyTo(seg.AsSpan(4));
        var t = seg.AsSpan(10);
        t[0] = (byte)'I';
        t[1] = (byte)'I';
        BinaryPrimitives.WriteUInt16LittleEndian(t[2..], 42);
        BinaryPrimitives.WriteUInt32LittleEndian(t[4..], 8);
        BinaryPrimitives.WriteUInt16LittleEndian(t[8..], 1);
        BinaryPrimitives.WriteUInt16LittleEndian(t[10..], 0x0112);
        BinaryPrimitives.WriteUInt16LittleEndian(t[12..], 3);
        BinaryPrimitives.WriteUInt32LittleEndian(t[14..], 1);
        BinaryPrimitives.WriteUInt16LittleEndian(t[18..], (ushort)orientation);
        return seg; // next-IFD offset (last 4 bytes) stays 0
    }

    private static byte[] Concat(List<byte[]> parts)
    {
        var result = new byte[parts.Sum(p => p.Length)];
        var at = 0;
        foreach (var p in parts)
        {
            p.CopyTo(result, at);
            at += p.Length;
        }

        return result;
    }

    private static ConversionException Corrupt() => new(ConversionErrorCode.Corrupt);
}

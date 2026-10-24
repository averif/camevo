using System.Buffers.Binary;
using System.Text;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Tools;

namespace WheelConvt.Core.Tests;

/// <summary>
/// Phase 2 T4: the lossless JPEG/PNG metadata rewriter, on hand-built files whose structure is known
/// exactly (pixel-level checks with real images are in Engines.Images.Tests). The input is hostile, so
/// most tests here are about refusing bad structure with a typed error and never anything else.
/// </summary>
public class LosslessStripTests
{
    private static byte[] Seg(byte marker, byte[] payload)
    {
        var s = new byte[4 + payload.Length];
        s[0] = 0xFF;
        s[1] = marker;
        BinaryPrimitives.WriteUInt16BigEndian(s.AsSpan(2), (ushort)(payload.Length + 2));
        payload.CopyTo(s, 4);
        return s;
    }

    private static byte[] Ascii(string s) => Encoding.ASCII.GetBytes(s);

    private static byte[] Cat(params byte[][] parts) => [.. parts.SelectMany(p => p)];

    private static readonly byte[] Soi = [0xFF, 0xD8];
    private static readonly byte[] Eoi = [0xFF, 0xD9];
    private static readonly byte[] Dqt = Seg(0xDB, [0, .. Enumerable.Repeat((byte)1, 64)]);
    private static readonly byte[] Sof = Seg(0xC0, [8, 0, 1, 0, 1, 1, 1, 0x11, 0]);
    private static readonly byte[] Dht = Seg(0xC4, [0, .. new byte[16], 0]);
    private static readonly byte[] Sos = Seg(0xDA, [1, 1, 0, 0, 63, 0]);

    // Entropy data with byte stuffing (FF 00) and a restart marker, which must be copied untouched.
    private static readonly byte[] Scan = [0x12, 0x34, 0xFF, 0x00, 0x56, 0xFF, 0xD0, 0x78];

    private static byte[] Jfif(byte thumbW = 0, byte thumbH = 0) =>
        Seg(0xE0, Cat(Ascii("JFIF\0"), [1, 2, 1, 0, 72, 0, 72, thumbW, thumbH], new byte[thumbW * thumbH * 3]));

    private static byte[] ExifWithOrientation(int orientation, bool bigEndian = false)
    {
        var t = new byte[8 + 2 + 12 + 4];
        if (bigEndian)
        {
            "MM"u8.CopyTo(t);
            BinaryPrimitives.WriteUInt16BigEndian(t.AsSpan(2), 42);
            BinaryPrimitives.WriteUInt32BigEndian(t.AsSpan(4), 8);
            BinaryPrimitives.WriteUInt16BigEndian(t.AsSpan(8), 1);
            BinaryPrimitives.WriteUInt16BigEndian(t.AsSpan(10), 0x0112);
            BinaryPrimitives.WriteUInt16BigEndian(t.AsSpan(12), 3);
            BinaryPrimitives.WriteUInt32BigEndian(t.AsSpan(14), 1);
            BinaryPrimitives.WriteUInt16BigEndian(t.AsSpan(18), (ushort)orientation);
        }
        else
        {
            "II"u8.CopyTo(t);
            BinaryPrimitives.WriteUInt16LittleEndian(t.AsSpan(2), 42);
            BinaryPrimitives.WriteUInt32LittleEndian(t.AsSpan(4), 8);
            BinaryPrimitives.WriteUInt16LittleEndian(t.AsSpan(8), 1);
            BinaryPrimitives.WriteUInt16LittleEndian(t.AsSpan(10), 0x0112);
            BinaryPrimitives.WriteUInt16LittleEndian(t.AsSpan(12), 3);
            BinaryPrimitives.WriteUInt32LittleEndian(t.AsSpan(14), 1);
            BinaryPrimitives.WriteUInt16LittleEndian(t.AsSpan(18), (ushort)orientation);
        }

        return t;
    }

    private static byte[] App1Exif(int orientation) => Seg(0xE1, Cat(Ascii("Exif\0\0"), ExifWithOrientation(orientation)));

    private static byte[] App1Xmp(int orientation) =>
        Seg(0xE1, Cat(Ascii("http://ns.adobe.com/xap/1.0/\0"), Ascii($"<x:xmpmeta><rdf:Description tiff:Orientation=\"{orientation}\" dc:creator=\"Someone\"/></x:xmpmeta>")));

    private static readonly byte[] Icc = Seg(0xE2, Cat(Ascii("ICC_PROFILE\0"), [1, 1, 9, 9, 9]));
    private static readonly byte[] Adobe = Seg(0xEE, Cat(Ascii("Adobe"), [0, 100, 0, 0, 0, 0, 2]));
    private static readonly byte[] Mpf = Seg(0xE2, Cat(Ascii("MPF\0"), [1, 2, 3]));
    private static readonly byte[] Iptc = Seg(0xED, Cat(Ascii("Photoshop 3.0\0"), [8, 8, 8]));
    private static readonly byte[] Comment = Seg(0xFE, Ascii("secret note"));

    private static byte[] Body() => Cat(Dqt, Sof, Dht, Sos, Scan, Eoi);

    /// <summary>The markers of a JPEG in order (APPn identified by their id string).</summary>
    private static List<string> Markers(byte[] jpeg)
    {
        var list = new List<string>();
        var pos = 2;
        while (pos + 1 < jpeg.Length)
        {
            var m = jpeg[pos + 1];
            if (m == 0xD9)
            {
                list.Add("EOI");
                break;
            }

            var len = BinaryPrimitives.ReadUInt16BigEndian(jpeg.AsSpan(pos + 2));
            var payload = jpeg.AsSpan(pos + 4, len - 2);
            list.Add(m switch
            {
                >= 0xE0 and <= 0xEF => $"APP{m - 0xE0}:{Encoding.ASCII.GetString(payload[..Math.Min(4, payload.Length)])}",
                0xFE => "COM",
                _ => $"{m:X2}",
            });
            pos += 2 + len;
            if (m == 0xDA)
            {
                pos = jpeg.AsSpan(pos).IndexOf((byte)0xFF) + pos;
                while (jpeg[pos + 1] is 0x00 or (>= 0xD0 and <= 0xD7))
                {
                    pos = jpeg.AsSpan(pos + 2).IndexOf((byte)0xFF) + pos + 2;
                }
            }
        }

        return list;
    }

    [Fact]
    public void Jpeg_keeps_only_jfif_icc_adobe_and_coding_segments_and_drops_the_tail()
    {
        var input = Cat(Soi, Jfif(), App1Exif(1), App1Xmp(1), Icc, Mpf, Iptc, Comment, Adobe, Body(), Ascii("MOTION-PHOTO-VIDEO"));
        var output = LosslessStrip.Jpeg(input);
        Assert.Equal(["APP0:JFIF", "APP2:ICC_", "APP14:Adob", "DB", "C0", "C4", "DA", "EOI"], Markers(output));
        Assert.EndsWith(Convert.ToHexString(Cat(Sos, Scan, Eoi)), Convert.ToHexString(output), StringComparison.Ordinal); // scan copied byte for byte
        Assert.DoesNotContain("secret", Encoding.ASCII.GetString(output), StringComparison.Ordinal);
        Assert.DoesNotContain("MOTION", Encoding.ASCII.GetString(output), StringComparison.Ordinal);
    }

    [Fact]
    public void Jfif_thumbnail_is_removed()
    {
        var output = LosslessStrip.Jpeg(Cat(Soi, Jfif(4, 3), Body()));
        var len = BinaryPrimitives.ReadUInt16BigEndian(output.AsSpan(4));
        Assert.Equal(16, len); // 14-byte JFIF header, no thumbnail pixels
        Assert.Equal(0, output[4 + 2 + 12]);
        Assert.Equal(0, output[4 + 2 + 13]);
    }

    [Theory]
    [InlineData(6, false, false)]
    [InlineData(8, true, false)]
    [InlineData(3, false, true)] // only XMP says it is rotated
    public void A_rotated_jpeg_keeps_a_minimal_exif_with_only_its_orientation(int orientation, bool bigEndian, bool xmpOnly)
    {
        var exif = xmpOnly ? App1Xmp(orientation) : Seg(0xE1, Cat(Ascii("Exif\0\0"), ExifWithOrientation(orientation, bigEndian)));
        var output = LosslessStrip.Jpeg(Cat(Soi, Jfif(), exif, Body()));
        Assert.Equal(["APP0:JFIF", "APP1:Exif", "DB", "C0", "C4", "DA", "EOI"], Markers(output));
        var app1 = output.AsSpan(2 + 18); // after SOI (2 bytes) and the 18-byte JFIF segment
        Assert.Equal(orientation, LosslessStrip.ExifOrientation(app1[(4 + 6)..]));
        Assert.Equal(34, BinaryPrimitives.ReadUInt16BigEndian(app1[2..])); // nothing but the one entry
    }

    [Fact]
    public void Exif_orientation_wins_over_xmp()
    {
        var output = LosslessStrip.Jpeg(Cat(Soi, App1Exif(1), App1Xmp(6), Body()));
        Assert.DoesNotContain("APP1:Exif", Markers(output)); // EXIF says upright: no EXIF kept at all
    }

    [Fact]
    public void Progressive_scans_with_tables_between_them_are_copied()
    {
        var input = Cat(Soi, Dqt, Sof, Dht, Sos, Scan, Dht, Comment, Sos, Scan, Eoi);
        Assert.Equal(["DB", "C0", "C4", "DA", "C4", "DA", "EOI"], Markers(LosslessStrip.Jpeg(input)));
    }

    public static TheoryData<string, byte[]> BadJpegs() => new()
    {
        { "empty", [] },
        { "no SOI", Cat(Dqt, Sof, Sos, Scan, Eoi) },
        { "no frame", Cat(Soi, Dqt, Dht, Sos, Scan, Eoi) },
        { "no scan", Cat(Soi, Dqt, Sof, Dht, Eoi) },
        { "no end", Cat(Soi, Dqt, Sof, Dht, Sos, Scan) },
        { "length past the end", Cat(Soi, [0xFF, 0xE1, 0x7F, 0xFF, 1, 2]) },
        { "length below 2", Cat(Soi, [0xFF, 0xE1, 0x00, 0x01], Body()) },
        { "second SOI", Cat(Soi, Soi, Body()) },
        { "junk instead of a marker", Cat(Soi, [0x12, 0x34], Body()) },
        { "only fill bytes", Cat(Soi, Enumerable.Repeat((byte)0xFF, 50).ToArray()) },
    };

    [Theory]
    [MemberData(nameof(BadJpegs))]
    public void Bad_jpeg_structure_is_a_typed_error(string name, byte[] input)
    {
        var ex = Assert.Throws<ConversionException>(() => LosslessStrip.Jpeg(input));
        Assert.True(ex.Code == ConversionErrorCode.Corrupt, name);
    }

    // ---------- PNG ----------

    private static byte[] Chunk(string type, byte[] data)
    {
        var c = new byte[12 + data.Length];
        BinaryPrimitives.WriteUInt32BigEndian(c, (uint)data.Length);
        Ascii(type).CopyTo(c, 4);
        data.CopyTo(c, 8);
        return c; // CRC left zero: the rewriter never checks or changes it
    }

    private static readonly byte[] PngSig = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly byte[] Ihdr = Chunk("IHDR", [0, 0, 0, 1, 0, 0, 0, 1, 8, 6, 0, 0, 0]);
    private static readonly byte[] Idat = Chunk("IDAT", [1, 2, 3]);
    private static readonly byte[] Iend = Chunk("IEND", []);

    private static List<string> ChunkNames(byte[] png)
    {
        var names = new List<string>();
        for (var pos = 8; pos + 12 <= png.Length;)
        {
            var len = (int)BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(pos));
            names.Add(Encoding.ASCII.GetString(png, pos + 4, 4));
            pos += 12 + len;
        }

        return names;
    }

    [Fact]
    public void Png_keeps_pixel_and_colour_chunks_and_drops_text_exif_time_and_private_chunks()
    {
        var input = Cat(
            PngSig, Ihdr, Chunk("iCCP", [1, 2]), Chunk("gAMA", [0, 0, 1, 1]), Chunk("tEXt", Ascii("Author\0Someone")),
            Chunk("eXIf", ExifWithOrientation(1)), Chunk("tIME", new byte[7]), Chunk("prVt", Ascii("private")),
            Chunk("iTXt", Cat(Ascii("XML:com.adobe.xmp\0"), [0, 0, 0, 0], Ascii("<x/>"))), Chunk("tRNS", [0]), Idat, Idat, Iend, Ascii("trailing"));
        var output = LosslessStrip.Png(input);
        Assert.NotNull(output);
        Assert.Equal(["IHDR", "iCCP", "gAMA", "tRNS", "IDAT", "IDAT", "IEND"], ChunkNames(output));
        Assert.DoesNotContain("Someone", Encoding.ASCII.GetString(output), StringComparison.Ordinal);
        Assert.EndsWith(Convert.ToHexString(Iend), Convert.ToHexString(output), StringComparison.Ordinal);
    }

    [Fact]
    public void A_rotated_png_or_an_unknown_critical_chunk_needs_a_reencode()
    {
        Assert.Null(LosslessStrip.Png(Cat(PngSig, Ihdr, Chunk("eXIf", ExifWithOrientation(6)), Idat, Iend)));
        Assert.Null(LosslessStrip.Png(Cat(PngSig, Ihdr, Chunk("iTXt", Cat(Ascii("XML:com.adobe.xmp\0"), [0, 0, 0, 0], Ascii("<d tiff:Orientation=\"8\"/>"))), Idat, Iend)));
        Assert.Null(LosslessStrip.Png(Cat(PngSig, Ihdr, Chunk("iTXt", Cat(Ascii("XML:com.adobe.xmp\0"), [1, 0, 0, 0], [0x78, 0x9C])), Idat, Iend))); // compressed XMP
        Assert.Null(LosslessStrip.Png(Cat(PngSig, Ihdr, Chunk("ZZZZ", [1]), Idat, Iend)));
    }

    public static TheoryData<string, byte[]> BadPngs() => new()
    {
        { "empty", [] },
        { "no signature", Cat(Ihdr, Idat, Iend) },
        { "first chunk not IHDR", Cat(PngSig, Idat, Ihdr, Iend) },
        { "no IDAT", Cat(PngSig, Ihdr, Iend) },
        { "no IEND", Cat(PngSig, Ihdr, Idat) },
        { "length past the end", Cat(PngSig, Ihdr, [0x7F, 0xFF, 0xFF, 0xFF], Ascii("IDAT"), [1, 2, 3, 4, 5, 6]) },
        { "huge length", Cat(PngSig, Ihdr, [0xFF, 0xFF, 0xFF, 0xFF], Ascii("IDAT"), new byte[8]) },
        { "non-letter type", Cat(PngSig, Ihdr, Chunk("ID T", [1]), Idat, Iend) },
        { "short eXIf-like XMP keyword", Cat(PngSig, Ihdr, Chunk("iTXt", Ascii("XML:com.adobe.xmp")), Idat) },
    };

    [Theory]
    [MemberData(nameof(BadPngs))]
    public void Bad_png_structure_is_a_typed_error(string name, byte[] input)
    {
        var ex = Assert.Throws<ConversionException>(() => LosslessStrip.Png(input));
        Assert.True(ex.Code == ConversionErrorCode.Corrupt, name);
    }

    [Fact]
    public void Exif_and_xmp_orientation_readers_never_throw_on_junk()
    {
        var random = new Random(1234);
        for (var i = 0; i < 5000; i++)
        {
            var junk = new byte[random.Next(0, 64)];
            random.NextBytes(junk);
            if (junk.Length >= 4 && i % 2 == 0)
            {
                "II*\0"u8.CopyTo(junk);
            }

            Assert.InRange(LosslessStrip.ExifOrientation(junk), 0, 8);
            Assert.InRange(LosslessStrip.XmpOrientation(junk), 0, 8);
        }
    }
}

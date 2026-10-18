using System.Buffers.Binary;
using System.Text;
using NetVips;
using WheelConvt.Core.Formats;

namespace WheelConvt.Engines.Images.Tests;

/// <summary>Hand-crafted hostile inputs. Nothing here is a real attack payload; each one exercises a
/// failure mode (lying headers, cut-off data, garbage, page bombs).</summary>
internal static class Hostile
{
    public static byte[] Truncated(byte[] valid, double keep = 0.5) => valid[..Math.Max(1, (int)(valid.Length * keep))];

    /// <summary>Keeps the first <paramref name="header"/> bytes (so detection still matches) and fills
    /// the rest with deterministic garbage.</summary>
    public static byte[] Garbage(byte[] valid, int header = 16)
    {
        var bytes = (byte[])valid.Clone();
        var rng = new Random(42);
        for (var i = header; i < bytes.Length; i++)
        {
            bytes[i] = (byte)rng.Next(256);
        }

        return bytes;
    }

    // ---- Decompression bombs: tiny files whose headers claim enormous images. ----

    public static byte[] PngBomb(uint width, uint height)
    {
        var ihdr = new byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(ihdr, width);
        BinaryPrimitives.WriteUInt32BigEndian(ihdr.AsSpan(4), height);
        ihdr[8] = 8;  // bit depth
        ihdr[9] = 0;  // greyscale
        var idat = new byte[] { 0x78, 0x9C, 0x63, 0x00, 0x00, 0x00, 0x01, 0x00, 0x01 }; // zlib of one zero byte
        using var ms = new MemoryStream();
        ms.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        Chunk(ms, "IHDR", ihdr);
        Chunk(ms, "IDAT", idat);
        Chunk(ms, "IEND", []);
        return ms.ToArray();
    }

    private static void Chunk(Stream s, string type, byte[] data)
    {
        Span<byte> len = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(len, (uint)data.Length);
        s.Write(len);
        var typeAndData = Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
        s.Write(typeAndData);
        Span<byte> crc = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crc, Crc32(typeAndData));
        s.Write(crc);
    }

    private static uint Crc32(byte[] data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in data)
        {
            crc ^= b;
            for (var k = 0; k < 8; k++)
            {
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
            }
        }

        return ~crc;
    }

    /// <summary>A valid small JPEG whose SOF marker is rewritten to claim width × height.</summary>
    public static byte[] JpegBomb(ushort width, ushort height)
    {
        var jpeg = Fixtures.Quadrants(false).JpegsaveBuffer(q: 80);
        for (var i = 2; i < jpeg.Length - 9; i++)
        {
            if (jpeg[i] == 0xFF && jpeg[i + 1] is 0xC0 or 0xC1 or 0xC2)
            {
                BinaryPrimitives.WriteUInt16BigEndian(jpeg.AsSpan(i + 5), height);
                BinaryPrimitives.WriteUInt16BigEndian(jpeg.AsSpan(i + 7), width);
                return jpeg;
            }
        }

        throw new InvalidOperationException("No SOF marker in fixture.");
    }

    /// <summary>Minimal hand-written greyscale TIFF claiming width × height with 10 bytes of data.</summary>
    public static byte[] TiffBomb(uint width, uint height)
    {
        (ushort Tag, ushort Type, uint Value)[] entries =
        [
            (256, 4, width), (257, 4, height), (258, 3, 8), (259, 3, 1), (262, 3, 1),
            (273, 4, 0), (277, 3, 1), (278, 4, height), (279, 4, 10),
        ];
        var ifdSize = 2 + (entries.Length * 12) + 4;
        var dataOffset = (uint)(8 + ifdSize);
        var bytes = new byte[dataOffset + 10];
        "II*\0"u8.CopyTo(bytes);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4), 8);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(8), (ushort)entries.Length);
        for (var i = 0; i < entries.Length; i++)
        {
            var at = 10 + (i * 12);
            var (tag, type, value) = entries[i];
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(at), tag);
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(at + 2), type);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(at + 4), 1);
            var v = tag == 273 ? dataOffset : value;
            if (type == 3)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(at + 8), (ushort)v);
            }
            else
            {
                BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(at + 8), v);
            }
        }

        return bytes;
    }

    /// <summary>24-bit BMP header claiming width × height with almost no pixel data.</summary>
    public static byte[] BmpBomb(int width, int height)
    {
        var bmp = new byte[54 + 16];
        bmp[0] = (byte)'B';
        bmp[1] = (byte)'M';
        BitConverter.GetBytes(bmp.Length).CopyTo(bmp, 2);
        BitConverter.GetBytes(54).CopyTo(bmp, 10);
        BitConverter.GetBytes(40).CopyTo(bmp, 14);
        BitConverter.GetBytes(width).CopyTo(bmp, 18);
        BitConverter.GetBytes(height).CopyTo(bmp, 22);
        BitConverter.GetBytes((short)1).CopyTo(bmp, 26);
        BitConverter.GetBytes((short)24).CopyTo(bmp, 28);
        return bmp;
    }

    /// <summary>Lossless WebP whose VP8L/VP8X header is rewritten to the maximum 16384×16384 (268 MP).</summary>
    public static byte[] WebPBomb()
    {
        var webp = Fixtures.Quadrants(false).WebpsaveBuffer(lossless: true);
        var chunk = Encoding.ASCII.GetString(webp, 12, 4);
        if (chunk == "VP8L")
        {
            // 0x2F signature at 20, then 14 bits width-1, 14 bits height-1, alpha, 3-bit version.
            var bits = BinaryPrimitives.ReadUInt32LittleEndian(webp.AsSpan(21));
            bits = (bits & 0xF0000000u) | 0x3FFFu | (0x3FFFu << 14);
            BinaryPrimitives.WriteUInt32LittleEndian(webp.AsSpan(21), bits);
        }
        else if (chunk == "VP8X")
        {
            webp[24] = 0xFF;
            webp[25] = 0x3F;
            webp[26] = 0x00; // canvas width-1 = 16383
            webp[27] = 0xFF;
            webp[28] = 0x3F;
            webp[29] = 0x00;
        }
        else
        {
            throw new InvalidOperationException("Unexpected WebP layout: " + chunk);
        }

        return webp;
    }

    /// <summary>A TIFF with more pages than the page limit (each page 4×4).</summary>
    public static byte[] TiffPageBomb(int pages)
    {
        var page = Image.Black(4, 4).Cast(Enums.BandFormat.Uchar);
        var stack = Image.Arrayjoin(Enumerable.Repeat(page, pages).ToArray(), across: 1);
        return stack.Mutate(m => m.Set(GValue.GIntType, "page-height", 4)).TiffsaveBuffer();
    }

    public static IEnumerable<ImageFormat> FixtureFormats() =>
        [ImageFormat.Jpeg, ImageFormat.Png, ImageFormat.WebP, ImageFormat.Tiff, ImageFormat.Avif, ImageFormat.Bmp];
}

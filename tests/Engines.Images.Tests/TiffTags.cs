using System.Buffers.Binary;

namespace WheelConvt.Engines.Images.Tests;

/// <summary>
/// A minimal, independent TIFF tag reader for tests: libvips does not expose a TIFF's EXIF or GPS
/// directory as fields, so "no GPS in a TIFF" is checked by walking the IFDs here. Reads every
/// page's IFD and follows the EXIF (0x8769) and GPS (0x8825) pointers.
/// </summary>
internal static class TiffTags
{
    public const ushort ExifIfd = 0x8769;
    public const ushort GpsIfd = 0x8825;

    /// <summary>All tags found: (directory, tag). Directory is "page", "exif" or "gps".</summary>
    public static List<(string Directory, ushort Tag)> Read(byte[] tiff)
    {
        var little = tiff[0] == (byte)'I';
        ushort U16(int o) => little ? BinaryPrimitives.ReadUInt16LittleEndian(tiff.AsSpan(o)) : BinaryPrimitives.ReadUInt16BigEndian(tiff.AsSpan(o));
        uint U32(int o) => little ? BinaryPrimitives.ReadUInt32LittleEndian(tiff.AsSpan(o)) : BinaryPrimitives.ReadUInt32BigEndian(tiff.AsSpan(o));

        var found = new List<(string, ushort)>();
        var visited = new HashSet<uint>();

        void Walk(uint offset, string directory, bool followNext)
        {
            while (offset != 0 && offset + 2 <= tiff.Length && visited.Add(offset))
            {
                var count = U16((int)offset);
                for (var i = 0; i < count; i++)
                {
                    var entry = (int)offset + 2 + (12 * i);
                    if (entry + 12 > tiff.Length)
                    {
                        return;
                    }

                    var tag = U16(entry);
                    found.Add((directory, tag));
                    if (tag == ExifIfd)
                    {
                        Walk(U32(entry + 8), "exif", false);
                    }
                    else if (tag == GpsIfd)
                    {
                        Walk(U32(entry + 8), "gps", false);
                    }
                }

                var next = (int)offset + 2 + (12 * count);
                offset = followNext && next + 4 <= tiff.Length ? U32(next) : 0;
            }
        }

        Walk(U32(4), "page", true);
        return found;
    }

    public static bool HasGps(byte[] tiff) => Read(tiff).Any(t => t.Tag == GpsIfd || t.Directory == "gps");

    /// <summary>XPosition / YPosition (RATIONAL) of every page, as numerator/denominator values;
    /// a missing tag reads as 0.</summary>
    public static List<(double X, double Y)> PagePositions(byte[] tiff)
    {
        var little = tiff[0] == (byte)'I';
        ushort U16(int o) => little ? BinaryPrimitives.ReadUInt16LittleEndian(tiff.AsSpan(o)) : BinaryPrimitives.ReadUInt16BigEndian(tiff.AsSpan(o));
        uint U32(int o) => little ? BinaryPrimitives.ReadUInt32LittleEndian(tiff.AsSpan(o)) : BinaryPrimitives.ReadUInt32BigEndian(tiff.AsSpan(o));
        double Rational(uint at) => U32((int)at + 4) == 0 ? 0 : (double)U32((int)at) / U32((int)at + 4);

        var pages = new List<(double, double)>();
        for (var ifd = U32(4); ifd != 0 && ifd + 2 <= tiff.Length && pages.Count < 1000;)
        {
            double x = 0, y = 0;
            var count = U16((int)ifd);
            for (var i = 0; i < count; i++)
            {
                var e = (int)ifd + 2 + (12 * i);
                var tag = U16(e);
                if (tag == 0x011E)
                {
                    x = Rational(U32(e + 8));
                }
                else if (tag == 0x011F)
                {
                    y = Rational(U32(e + 8));
                }
            }

            pages.Add((x, y));
            ifd = U32((int)ifd + 2 + (12 * count));
        }

        return pages;
    }

    /// <summary>
    /// A valid, uncompressed RGB TIFF of <paramref name="rgb"/> (width × height × 3 bytes) with a GPS
    /// directory (latitude 51°30' N), written by hand: neither libvips nor ImageMagick writes GPS into
    /// TIFF, so this is the only way to get a TIFF fixture that carries a location.
    /// </summary>
    public static byte[] WithGps(int width, int height, byte[] rgb)
    {
        const int ifd0Entries = 10;
        const int gpsEntries = 3;
        const int ifd0 = 8;
        const int ifd0Size = 2 + (12 * ifd0Entries) + 4;
        const int gps = ifd0 + ifd0Size;
        const int gpsSize = 2 + (12 * gpsEntries) + 4;
        const int bits = gps + gpsSize;          // 3 × SHORT for BitsPerSample
        const int latitude = bits + 6;            // 3 × RATIONAL
        const int pixels = latitude + 24;

        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        void Entry(ushort tag, ushort type, uint count, uint value)
        {
            w.Write(tag);
            w.Write(type);
            w.Write(count);
            w.Write(value);
        }

        w.Write("II"u8.ToArray());
        w.Write((ushort)42);
        w.Write((uint)ifd0);

        // IFD0, tags in ascending order. Types: 1 BYTE, 2 ASCII, 3 SHORT, 4 LONG, 5 RATIONAL.
        w.Write((ushort)ifd0Entries);
        Entry(256, 4, 1, (uint)width);               // ImageWidth
        Entry(257, 4, 1, (uint)height);              // ImageLength
        Entry(258, 3, 3, bits);                      // BitsPerSample 8,8,8
        Entry(259, 3, 1, 1);                         // Compression: none
        Entry(262, 3, 1, 2);                         // Photometric: RGB
        Entry(273, 4, 1, pixels);                    // StripOffsets
        Entry(277, 3, 1, 3);                         // SamplesPerPixel
        Entry(278, 4, 1, (uint)height);              // RowsPerStrip
        Entry(279, 4, 1, (uint)rgb.Length);          // StripByteCounts
        Entry(GpsIfd, 4, 1, gps);                    // GPSInfo
        w.Write(0u);

        // GPS IFD
        w.Write((ushort)gpsEntries);
        Entry(0, 1, 4, 0x00000202);                  // GPSVersionID 2.2.0.0 (inline bytes)
        Entry(1, 2, 2, 'N');                         // GPSLatitudeRef "N" (inline)
        Entry(2, 5, 3, latitude);                    // GPSLatitude
        w.Write(0u);

        w.Write(new ushort[] { 8, 8, 8 }.SelectMany(BitConverter.GetBytes).ToArray());
        foreach (var (num, den) in new[] { (51u, 1u), (30u, 1u), (0u, 1u) })
        {
            w.Write(num);
            w.Write(den);
        }

        w.Write(rgb);
        return ms.ToArray();
    }
}

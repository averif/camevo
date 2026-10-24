using System.Buffers.Binary;
using System.Text;
using ImageMagick;
using NetVips;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Tools;
using static WheelConvt.Engines.Images.Tests.Fixtures;

namespace WheelConvt.Engines.Images.Tests;

/// <summary>Phase 2 T4: Strip metadata on real files, checked with libvips (PHASE2_PLAN.md section 5).</summary>
public partial class ToolEngineTests
{
    private static byte[] Segment(byte marker, byte[] payload)
    {
        var s = new byte[4 + payload.Length];
        s[0] = 0xFF;
        s[1] = marker;
        BinaryPrimitives.WriteUInt16BigEndian(s.AsSpan(2), (ushort)(payload.Length + 2));
        payload.CopyTo(s, 4);
        return s;
    }

    /// <summary>Inserts extra segments right after SOI and appends a trailer after EOI.</summary>
    private static byte[] WithExtraJpegSegments(byte[] jpeg, string trailer, params byte[][] segments) =>
        [.. jpeg[..2], .. segments.SelectMany(x => x), .. jpeg[2..], .. Encoding.ASCII.GetBytes(trailer)];

    private static readonly byte[] XmpSegment = Segment(0xE1, Encoding.ASCII.GetBytes(
        "http://ns.adobe.com/xap/1.0/\0<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"><rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\"><rdf:Description xmlns:dc=\"http://purl.org/dc/elements/1.1/\"><dc:creator>Someone</dc:creator></rdf:Description></rdf:RDF></x:xmpmeta>"));

    private static readonly byte[] IptcSegment = Segment(0xED, [.. Encoding.ASCII.GetBytes("Photoshop 3.0\0"), .. "8BIM"u8.ToArray(), 0x04, 0x04, 0, 0, 0, 0, 0, 5, 0x1C, 0x02, 0x50, 0, 1]);
    private static readonly byte[] CommentSegment = Segment(0xFE, Encoding.ASCII.GetBytes("secret comment"));
    private static readonly byte[] MpfSegment = Segment(0xE2, [.. Encoding.ASCII.GetBytes("MPF\0"), 1, 2, 3, 4]);

    /// <summary>A P3 JPEG (with ICC) carrying EXIF with GPS, XMP, IPTC, a comment, an MPF segment and a
    /// "motion photo" trailer after the end of the image.</summary>
    private static (byte[] Jpeg, byte[] Icc) RichJpeg()
    {
        var p3 = Photo().IccTransform("p3", inputProfile: "srgb", embedded: false);
        var icc = (byte[])p3.Get("icc-profile-data");
        using var image = new MagickImage(p3.JpegsaveBuffer(q: 90));
        var exif = new ExifProfile();
        exif.SetValue(ExifTag.Make, "TestCam");
        exif.SetValue(ExifTag.GPSLatitudeRef, "N");
        exif.SetValue(ExifTag.GPSLatitude, [new Rational(51, 1), new Rational(30, 1), new Rational(0, 1)]);
        image.SetProfile(exif);
        var withExif = image.ToByteArray(MagickFormat.Jpeg);
        return (WithExtraJpegSegments(withExif, "MOTION-PHOTO-VIDEO", XmpSegment, IptcSegment, CommentSegment, MpfSegment), icc);
    }

    /// <summary>The payloads of all segments with this marker before the first scan.</summary>
    private static List<byte[]> AppSegments(byte[] jpeg, byte marker)
    {
        var found = new List<byte[]>();
        for (var pos = 2; pos + 4 <= jpeg.Length && jpeg[pos] == 0xFF && jpeg[pos + 1] != 0xDA;)
        {
            var len = BinaryPrimitives.ReadUInt16BigEndian(jpeg.AsSpan(pos + 2));
            if (jpeg[pos + 1] == marker)
            {
                found.Add(jpeg[(pos + 4)..(pos + 2 + len)]);
            }

            pos += 2 + len;
        }

        return found;
    }

    private static string[] MetadataFields(Image img) =>
        [.. img.GetFields().Where(f => f.StartsWith("exif-", StringComparison.Ordinal) || f is "xmp-data" or "iptc-data" || f.StartsWith("png-comment", StringComparison.Ordinal) || f.StartsWith("jpeg-comment", StringComparison.Ordinal))];

    [Fact]
    public async Task Jpeg_is_stripped_losslessly_and_keeps_its_colour_profile()
    {
        var (source, icc) = RichJpeg();
        var before = Decode(source);
        Assert.Contains("xmp-data", before.GetFields());
        Assert.Contains("iptc-data", before.GetFields());
        Assert.Contains(before.GetFields(), f => f.Contains("GPS", StringComparison.Ordinal));

        var (output, outcome) = await ToolRunner.RunAsync(Strip, source, ImageFormat.Jpeg, new StripMetadataParameters());
        Assert.Null(outcome.Skipped);
        var after = Decode(output);
        Assert.Empty(MetadataFields(after));
        Assert.Equal(icc, (byte[])after.Get("icc-profile-data"));

        // Lossless: the very same pixels (the entropy-coded data was copied, not re-encoded).
        Assert.Equal(0, MeanDifference(Image.NewFromBuffer(output), Image.NewFromBuffer(source)));
        var text = Encoding.ASCII.GetString(output);
        Assert.DoesNotContain("MOTION-PHOTO", text, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", text, StringComparison.Ordinal);
        Assert.DoesNotContain("TestCam", text, StringComparison.Ordinal);
        Assert.True(output.Length < source.Length);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(6)]
    [InlineData(8)]
    public async Task A_rotated_jpeg_keeps_only_its_orientation_and_still_shows_upright(int orientation)
    {
        var source = OrientationTests.Fixture(orientation, ImageFormat.Jpeg, withXmp: true);
        var (output, _) = await ToolRunner.RunAsync(Strip, source, ImageFormat.Jpeg, new StripMetadataParameters());
        var img = Image.NewFromBuffer(output);
        Assert.Equal(orientation, (int)img.Get("orientation"));
        // Checked in the bytes: libvips' EXIF library fills in "mandatory" tags of its own when reading.
        var app1 = AppSegments(output, 0xE1);
        var exif = Assert.Single(app1);
        Assert.Equal(32, exif.Length); // Exif header (6) + TIFF header (8) + one IFD entry (2 + 12) + next-IFD offset (4)
        Assert.Equal(1, BinaryPrimitives.ReadUInt16LittleEndian(exif.AsSpan(6 + 8)));
        Assert.DoesNotContain("xmp-data", img.GetFields());
        Assert.Equal(0, MeanDifference(img, Image.NewFromBuffer(source))); // stored pixels untouched
        AssertQuadrants(img.Autorot(), Identity, false, $"orientation {orientation} after strip");
    }

    [Fact]
    public async Task Cmyk_and_progressive_jpegs_are_stripped_losslessly()
    {
        var cmyk = Quadrants(false).IccTransform("cmyk", inputProfile: "srgb", embedded: false).JpegsaveBuffer(q: 95);
        var progressive = Photo().JpegsaveBuffer(q: 90, interlace: true);
        foreach (var source in new[] { cmyk, progressive })
        {
            var (output, _) = await ToolRunner.RunAsync(Strip, source, ImageFormat.Jpeg, new StripMetadataParameters());
            var a = Image.NewFromBuffer(output);
            var b = Image.NewFromBuffer(source);
            Assert.Equal(b.Bands, a.Bands);
            Assert.Equal(0, MeanDifference(a, b));
        }
    }

    [Fact]
    public async Task Png_is_stripped_losslessly_and_keeps_alpha_and_its_colour_profile()
    {
        var p3 = Quadrants(true).ExtractBand(0, n: 3).IccTransform("p3", inputProfile: "srgb", embedded: false)
            .Bandjoin(Quadrants(true).ExtractBand(3)).Copy(interpretation: Enums.Interpretation.Srgb);
        var xmp = Encoding.UTF8.GetBytes("<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"><rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\"><rdf:Description xmlns:dc=\"http://purl.org/dc/elements/1.1/\"><dc:creator>Someone</dc:creator></rdf:Description></rdf:RDF></x:xmpmeta>");
        var source = p3.Mutate(m => m.Set(GValue.BlobType, "xmp-data", xmp)).PngsaveBuffer();
        Assert.Contains("xmp-data", Decode(source).GetFields());
        var icc = (byte[])Image.NewFromBuffer(source).Get("icc-profile-data");

        var (output, _) = await ToolRunner.RunAsync(Strip, source, ImageFormat.Png, new StripMetadataParameters());
        var after = Image.NewFromBuffer(output);
        Assert.Empty(MetadataFields(after));
        Assert.Equal(icc, (byte[])after.Get("icc-profile-data"));
        Assert.Equal(4, after.Bands);
        Assert.Equal(0, MeanDifference(after, Image.NewFromBuffer(source)));
        Assert.DoesNotContain("Someone", Encoding.ASCII.GetString(output), StringComparison.Ordinal);
    }

    private static uint Crc32(ReadOnlySpan<byte> data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in data)
        {
            crc ^= b;
            for (var k = 0; k < 8; k++)
            {
                crc = (crc & 1) != 0 ? 0xEDB88320u ^ (crc >> 1) : crc >> 1;
            }
        }

        return ~crc;
    }

    /// <summary>Inserts a PNG chunk (with a correct CRC, or libpng drops it) right after IHDR.</summary>
    private static byte[] WithPngChunk(byte[] png, string type, byte[] data)
    {
        var chunk = new byte[12 + data.Length];
        BinaryPrimitives.WriteUInt32BigEndian(chunk, (uint)data.Length);
        Encoding.ASCII.GetBytes(type).CopyTo(chunk, 4);
        data.CopyTo(chunk, 8);
        BinaryPrimitives.WriteUInt32BigEndian(chunk.AsSpan(8 + data.Length), Crc32(chunk.AsSpan(4, 4 + data.Length)));
        const int afterIhdr = 8 + 12 + 13;
        return [.. png[..afterIhdr], .. chunk, .. png[afterIhdr..]];
    }

    /// <summary>A rotated PNG can't be stripped by dropping chunks (the rotation would be lost), so it is
    /// re-encoded upright; PNG is lossless, so no quality is lost.</summary>
    [Fact]
    public async Task A_rotated_png_is_made_upright_and_stripped()
    {
        var exif = new byte[8 + 2 + 12 + 4];
        "II"u8.CopyTo(exif);
        BinaryPrimitives.WriteUInt16LittleEndian(exif.AsSpan(2), 42);
        BinaryPrimitives.WriteUInt32LittleEndian(exif.AsSpan(4), 8);
        BinaryPrimitives.WriteUInt16LittleEndian(exif.AsSpan(8), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(exif.AsSpan(10), 0x0112);
        BinaryPrimitives.WriteUInt16LittleEndian(exif.AsSpan(12), 3);
        BinaryPrimitives.WriteUInt32LittleEndian(exif.AsSpan(14), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(exif.AsSpan(18), 6);
        var source = WithPngChunk(OrientationTests.Stored(6).PngsaveBuffer(), "eXIf", exif);
        Assert.Equal(6, (int)Image.NewFromBuffer(source).Get("orientation")); // fixture really is rotated

        var (output, _) = await ToolRunner.RunAsync(Strip, source, ImageFormat.Png, new StripMetadataParameters());
        var img = Decode(output);
        Assert.Equal((W, H), (img.Width, img.Height));
        AssertQuadrants(img, Identity, false, "rotated png after strip");
        AssertNoRotationRecord(img, "rotated png after strip");
        Assert.Empty(MetadataFields(img));
    }

    [Theory]
    [InlineData(ImageFormat.WebP)]
    [InlineData(ImageFormat.Avif)]
    [InlineData(ImageFormat.Tiff)]
    public async Task Other_formats_lose_all_metadata_through_imagemagick(ImageFormat format)
    {
        var source = WithGps(format);
        var (output, _) = await ToolRunner.RunAsync(Strip, source, format, new StripMetadataParameters());
        if (format == ImageFormat.Tiff)
        {
            Assert.DoesNotContain(TiffTags.Read(output), t => t.Tag is TiffTags.ExifIfd or TiffTags.GpsIfd);
        }
        else
        {
            Assert.Empty(MetadataFields(Decode(output)));
        }
    }

    /// <summary>The rewriter faces hostile files: thousands of random mutations of real JPEG and PNG files
    /// either strip cleanly or fail with the typed "damaged" error. Nothing else, and never bigger than
    /// the input plus the minimal orientation EXIF.</summary>
    [Fact]
    public void The_lossless_rewriter_survives_mutated_real_files()
    {
        var (jpeg, _) = RichJpeg();
        var png = Quadrants(true).Mutate(m => m.Set(GValue.BlobType, "xmp-data", Encoding.UTF8.GetBytes("<x/>"))).PngsaveBuffer();
        var random = new Random(20261024);
        foreach (var (name, original, strip) in new (string, byte[], Func<byte[], byte[]?>)[]
        {
            ("jpeg", jpeg, b => LosslessStrip.Jpeg(b)),
            ("png", png, b => LosslessStrip.Png(b)),
        })
        {
            for (var i = 0; i < 3000; i++)
            {
                var mutated = (byte[])original.Clone();
                var changes = random.Next(1, 6);
                for (var c = 0; c < changes; c++)
                {
                    mutated[random.Next(mutated.Length)] = (byte)random.Next(256);
                }

                if (i % 7 == 0)
                {
                    mutated = mutated[..random.Next(1, mutated.Length)]; // cut off as well
                }

                try
                {
                    var result = strip(mutated);
                    Assert.True(result is null || result.Length <= mutated.Length + 34, $"{name} #{i}: output grew");
                }
                catch (ConversionException ex)
                {
                    Assert.Equal(ConversionErrorCode.Corrupt, ex.Code);
                }
            }
        }
    }
}

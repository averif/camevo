using System.Text;
using NetVips;
using UglyToad.PdfPig;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using static WheelConvt.Engines.Images.Tests.Fixtures;

namespace WheelConvt.Engines.Images.Tests;

/// <summary>
/// Real iPhone-style HEIC files from fixtures-local/heic (license unknown, never committed; see
/// docs/LOCAL_FIXTURES.md). Run by check.ps1 as a separate step only when the files are present.
/// No independent HEVC *pixel* decoder exists on the dev PC, so: libvips reads the HEIC header
/// (upright size, colour profile) and decodes every output; the colour conversion is checked against
/// libvips/LittleCMS. Whether the content is the right way up (not 180°) is a manual check.
/// </summary>
[Trait("Category", "LocalFixtures")]
public class HeicLocalTests
{
    private static readonly ImageFormat[] Targets = [ImageFormat.Jpeg, ImageFormat.Png, ImageFormat.WebP, ImageFormat.Tiff, ImageFormat.Avif, ImageFormat.Pdf];

    internal static string[] Files() =>
        Directory.Exists(Folder) ? Directory.GetFiles(Folder, "*.heic").Order().ToArray() : [];

    private static string Folder => Path.Combine(MatrixDocTests.RepoRoot(), "fixtures-local", "heic");

    public static TheoryData<string, ImageFormat> Cases()
    {
        var data = new TheoryData<string, ImageFormat>();
        foreach (var f in Files())
        {
            foreach (var t in Targets)
            {
                data.Add(Path.GetFileName(f), t);
            }
        }

        return data;
    }

    public static TheoryData<string> Names()
    {
        var data = new TheoryData<string>();
        foreach (var f in Files())
        {
            data.Add(Path.GetFileName(f));
        }

        return data;
    }

    /// <summary>ICC profile bytes as searchable text (descriptions are often UTF-16, so drop NULs).</summary>
    private static string ProfileText(byte[] icc) => Encoding.ASCII.GetString(icc).Replace(((char)0).ToString(), string.Empty, StringComparison.Ordinal);

    private static byte[] Bytes(string name) => File.ReadAllBytes(Path.Combine(Folder, name));

    /// <summary>Upright size and profile as libvips/libheif report them (container transforms applied).</summary>
    private static (int Width, int Height, string Profile, bool HasGps) Header(string name)
    {
        using var img = Image.NewFromFile(Path.Combine(Folder, name), access: Enums.Access.Sequential);
        var profile = img.Contains("icc-profile-data") ? ProfileText((byte[])img.Get("icc-profile-data")) : string.Empty;
        return (img.Width, img.Height, profile, img.GetFields().Any(f => f.StartsWith("exif-ifd3-GPS", StringComparison.Ordinal)));
    }

    [Fact]
    public void Local_fixtures_are_present_and_detected_as_heic()
    {
        var files = Files();
        Assert.True(files.Length > 0, "fixtures-local/heic is empty (this test category only runs when it isn't)");
        foreach (var f in files)
        {
            Assert.Equal(ImageFormat.Heic, FormatDetector.Detect(File.ReadAllBytes(f)).Format);
            var (w, h, profile, _) = Header(Path.GetFileName(f));
            Assert.True(w > 0 && h > 0);
            Assert.Contains("P3", profile, StringComparison.Ordinal); // wide-gamut source: the sRGB check below means something
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Converts_to_every_output_upright_untagged_srgb_without_rotation_metadata(string name, ImageFormat to)
    {
        var (w, h, _, sourceHasGps) = Header(name);
        var (output, _) = await Engine.ConvertAsync(Bytes(name), ImageFormat.Heic, to);
        var where = $"{name} -> {to}";

        if (to == ImageFormat.Pdf)
        {
            using var doc = PdfDocument.Open(output);
            var page = Assert.Single(doc.GetPages());
            Assert.True(page.Height > page.Width == h > w, $"{where}: page orientation doesn't match the upright image");
            var image = Assert.Single(page.GetImages());
            Assert.Equal((w, h), (image.WidthInSamples, image.HeightInSamples));
            return;
        }

        Assert.Equal(to, FormatDetector.Detect(output).Format);
        var img = Decode(output);
        Assert.True((img.Width, img.Height) == (w, h), $"{where}: {img.Width}x{img.Height}, expected upright {w}x{h}");

        var tag = img.Contains("orientation") ? (int)img.Get("orientation") : 1;
        Assert.True(tag == 1, $"{where}: output still says orientation {tag}");
        if (img.Contains("xmp-data"))
        {
            Assert.DoesNotMatch(@"Orientation(=""|>)\s*[2-8]", Encoding.UTF8.GetString((byte[])img.Get("xmp-data")));
        }

        // Default "Convert to sRGB": pixels converted, output untagged (or explicitly sRGB).
        if (img.Contains("icc-profile-data"))
        {
            Assert.DoesNotContain("P3", ProfileText((byte[])img.Get("icc-profile-data")), StringComparison.Ordinal);
        }

        if (sourceHasGps)
        {
            // Location removed by default: no GPS field of any kind (regression: GPSHPositioningError,
            // which Magick.NET has no name for, survived).
            Assert.DoesNotContain(img.GetFields(), f => f.Contains("GPS", StringComparison.Ordinal));
        }

        // Not a flat or broken image: real photo content has spread in every channel.
        for (var b = 0; b < Math.Min(3, img.Bands); b++)
        {
            Assert.True(img.ExtractBand(b).Deviate() > 5, $"{where}: band {b} looks flat");
        }
    }

    /// <summary>The engine's P3→sRGB conversion matches an independent one (libvips + LittleCMS)
    /// applied to the engine's own P3 output, at 25 points across the photo.</summary>
    [Theory]
    [MemberData(nameof(Names))]
    public async Task Display_p3_to_srgb_matches_an_independent_colour_transform(string name)
    {
        var heic = Bytes(name);
        var (srgbTiff, _) = await Engine.ConvertAsync(heic, ImageFormat.Heic, ImageFormat.Tiff);
        var (p3Tiff, _) = await Engine.ConvertAsync(heic, ImageFormat.Heic, ImageFormat.Tiff, ConversionOptions.Default with { ColorHandling = ColorHandling.KeepOriginalProfile });

        var ours = Decode(srgbTiff);
        var p3 = Decode(p3Tiff);
        Assert.Contains("P3", ProfileText((byte[])p3.Get("icc-profile-data")), StringComparison.Ordinal);
        var reference = p3.IccTransform("srgb", embedded: true, intent: Enums.Intent.Relative);
        if (reference.Format == Enums.BandFormat.Ushort)
        {
            reference = (reference / 257).Cast(Enums.BandFormat.Uchar);
        }

        var maxDiff = 0.0;
        var anyGamutShift = false;
        for (var gy = 1; gy <= 5; gy++)
        {
            for (var gx = 1; gx <= 5; gx++)
            {
                var x = ours.Width * gx / 6;
                var y = ours.Height * gy / 6;
                var a = Sample(ours, x, y);
                var r = Sample(reference, x, y);
                var raw = Sample(p3, x, y);
                for (var c = 0; c < 3; c++)
                {
                    maxDiff = Math.Max(maxDiff, Math.Abs(a[c] - r[c]));
                    anyGamutShift |= Math.Abs(a[c] - raw[c]) >= 2;
                }
            }
        }

        Assert.True(maxDiff <= 3, $"{name}: engine sRGB differs from the independent transform by up to {maxDiff:F1} levels");
        Assert.True(anyGamutShift, $"{name}: sRGB output equals the raw P3 numbers: no colour conversion happened");
    }
}

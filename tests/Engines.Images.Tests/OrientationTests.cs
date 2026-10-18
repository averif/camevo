using NetVips;
using UglyToad.PdfPig;
using WheelConvt.Core.Formats;
using static WheelConvt.Engines.Images.Tests.Fixtures;

namespace WheelConvt.Engines.Images.Tests;

/// <summary>
/// SPEC 5.2 "apply EXIF orientation so output is upright", for all 8 EXIF orientation values, from
/// JPEG, TIFF and WebP sources, to every output format. Each fixture stores the four-colour marker
/// pre-transformed so that a correct viewer shows it upright (red top-left, green top-right, blue
/// bottom-left, grey bottom-right, 120×80). Fixtures are verified with libvips' own autorot first,
/// and every output must (a) be 120×80 with the quadrants in place and (b) carry no orientation other
/// than 1, so a viewer does not rotate it a second time.
/// </summary>
public class OrientationTests
{
    public static TheoryData<int, ImageFormat, ImageFormat> Cases()
    {
        var data = new TheoryData<int, ImageFormat, ImageFormat>();
        foreach (var orientation in Enumerable.Range(1, 8))
        {
            foreach (var from in new[] { ImageFormat.Jpeg, ImageFormat.Tiff, ImageFormat.WebP })
            {
                foreach (var to in new[] { ImageFormat.Jpeg, ImageFormat.Png, ImageFormat.WebP, ImageFormat.Tiff, ImageFormat.Avif, ImageFormat.Pdf })
                {
                    if (from != to)
                    {
                        data.Add(orientation, from, to);
                    }
                }
            }
        }

        return data;
    }

    /// <summary>Stored pixels = the inverse of the display transform for <paramref name="orientation"/>.</summary>
    internal static Image Stored(int orientation)
    {
        var upright = Quadrants(false);
        return orientation switch
        {
            1 => upright,
            2 => upright.FlipHor(),                     // display: flip horizontal (self-inverse)
            3 => upright.Rot180(),                      // display: rotate 180 (self-inverse)
            4 => upright.FlipVer(),                     // display: flip vertical (self-inverse)
            5 => upright.Rot90().FlipHor(),             // display: transpose (self-inverse)
            6 => upright.Rot270(),                      // display: rotate 90 CW, so store 90 CCW
            7 => upright.Rot90().FlipVer(),             // display: transverse (self-inverse)
            8 => upright.Rot90(),                       // display: rotate 270 CW, so store 90 CW
            _ => throw new ArgumentOutOfRangeException(nameof(orientation)),
        };
    }

    /// <summary>XMP as Windows / Lightroom / phones write it: tiff:Orientation, attribute or element form.</summary>
    internal static byte[] Xmp(int orientation, bool elementForm) => System.Text.Encoding.UTF8.GetBytes(elementForm
        ? $"<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"><rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\"><rdf:Description xmlns:tiff=\"http://ns.adobe.com/tiff/1.0/\"><tiff:Orientation>{orientation}</tiff:Orientation></rdf:Description></rdf:RDF></x:xmpmeta>"
        : $"<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"><rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\"><rdf:Description xmlns:tiff=\"http://ns.adobe.com/tiff/1.0/\" tiff:Orientation=\"{orientation}\"/></rdf:RDF></x:xmpmeta>");

    internal static byte[] Fixture(int orientation, ImageFormat format, bool withXmp = false, bool xmpElementForm = false)
    {
        var img = Stored(orientation).Mutate(m =>
        {
            m.Set(GValue.GIntType, "orientation", orientation);
            if (withXmp)
            {
                m.Set(GValue.BlobType, "xmp-data", Xmp(orientation, xmpElementForm));
            }
        });
        return format switch
        {
            ImageFormat.Jpeg => img.JpegsaveBuffer(q: 95),
            ImageFormat.Tiff => img.TiffsaveBuffer(),
            ImageFormat.WebP => img.WebpsaveBuffer(lossless: true),
            _ => throw new ArgumentOutOfRangeException(nameof(format)),
        };
    }

    private static void AssertUpright(Image img, string where)
    {
        Assert.True(img.Width == W && img.Height == H, $"{where}: size {img.Width}x{img.Height}, expected {W}x{H}");
        AssertColor(TopLeft, Sample(img, W / 4, H / 4), 35, $"{where} top-left");
        AssertColor(TopRight, Sample(img, 3 * W / 4, H / 4), 35, $"{where} top-right");
        AssertColor(BottomLeft, Sample(img, W / 4, 3 * H / 4), 35, $"{where} bottom-left");
        AssertColor(BottomRight, Sample(img, 3 * W / 4, 3 * H / 4), 35, $"{where} bottom-right");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    public void Fixtures_are_correct_according_to_libvips_autorot(int orientation)
    {
        foreach (var f in new[] { ImageFormat.Jpeg, ImageFormat.Tiff, ImageFormat.WebP })
        {
            var decoded = Image.NewFromBuffer(Fixture(orientation, f));
            Assert.Equal(orientation, decoded.Contains("orientation") ? (int)decoded.Get("orientation") : 1);
            AssertUpright(decoded.Autorot(), $"fixture {f} orientation {orientation}");
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public Task Output_is_upright_and_not_rotated_twice(int orientation, ImageFormat from, ImageFormat to) =>
        Check(Fixture(orientation, from), orientation, from, to, "EXIF");

    /// <summary>Regression (manual test 4): XMP tiff:Orientation survived into outputs whose pixels were
    /// already upright, so XMP-aware viewers rotated them again.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public Task Xmp_orientation_is_reset_too(int orientation, ImageFormat from, ImageFormat to) =>
        Check(Fixture(orientation, from, withXmp: true, xmpElementForm: orientation % 2 == 0), orientation, from, to, "EXIF+XMP");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Xmp_orientation_is_rewritten_in_both_forms_and_other_data_kept(bool elementForm)
    {
        var xmp = System.Text.Encoding.UTF8.GetString(Xmp(6, elementForm)).Replace("</rdf:RDF>", "<rdf:Description xmlns:dc=\"http://purl.org/dc/elements/1.1/\"><dc:creator>Someone</dc:creator></rdf:Description></rdf:RDF>", StringComparison.Ordinal);
        var result = System.Text.Encoding.UTF8.GetString(ImageConverter.ResetXmpOrientation(System.Text.Encoding.UTF8.GetBytes(xmp))!);
        Assert.Matches(elementForm ? "<tiff:Orientation>1</tiff:Orientation>" : "tiff:Orientation=\"1\"", result);
        Assert.DoesNotContain("6", result.Replace("1999/02/22-rdf-syntax-ns", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.Contains("Someone", result, StringComparison.Ordinal);
    }

    private static async Task Check(byte[] input, int orientation, ImageFormat from, ImageFormat to, string kind)
    {
        var (output, _) = await Engine.ConvertAsync(input, from, to);
        var where = $"{kind} orientation {orientation}: {from}->{to}";
        if (to == ImageFormat.Pdf)
        {
            using var doc = PdfDocument.Open(output);
            var page = doc.GetPage(1);
            Assert.True(page.Width > page.Height, $"{where}: PDF page is portrait");
            var image = Assert.Single(page.GetImages());
            var bytes = image.TryGetPng(out var png) ? png : image.RawBytes.ToArray();
            AssertUpright(Image.NewFromBuffer(bytes), where);
            return;
        }

        var img = Decode(output);
        AssertUpright(img, where);
        var tag = img.Contains("orientation") ? (int)img.Get("orientation") : 1;
        Assert.True(tag == 1, $"{where}: output still says orientation {tag}; viewers would rotate it again");
        if (img.Contains("xmp-data"))
        {
            var xmp = System.Text.Encoding.UTF8.GetString((byte[])img.Get("xmp-data"));
            Assert.False(
                System.Text.RegularExpressions.Regex.IsMatch(xmp, @"Orientation(=""|>)\s*[2-8]"),
                $"{where}: output XMP still has a rotation: {xmp}");
        }
    }
}

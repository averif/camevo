using System.Text;
using NetVips;
using WheelConvt.Core.Formats;

namespace WheelConvt.Engines.Images.Tests;

/// <summary>
/// Test inputs produced with libvips (NetVips), i.e. NOT with the engine under test, plus a
/// hand-written BMP encoder and hand-written SVG. Every image is 120×80 with four coloured quadrants
/// so dimensions, orientation and colour can be checked on the output.
/// </summary>
internal static class Fixtures
{
    public const int W = 120;
    public const int H = 80;

    public static readonly (byte R, byte G, byte B) TopLeft = (220, 30, 30);
    public static readonly (byte R, byte G, byte B) TopRight = (30, 200, 30);
    public static readonly (byte R, byte G, byte B) BottomLeft = (30, 30, 220);
    public static readonly (byte R, byte G, byte B) BottomRight = (100, 100, 100); // fully transparent in RGBA fixtures

    public static Image Quadrants(bool alpha)
    {
        var bands = alpha ? 4 : 3;
        var data = new byte[W * H * bands];
        for (var y = 0; y < H; y++)
        {
            for (var x = 0; x < W; x++)
            {
                var (r, g, b) = (x < W / 2, y < H / 2) switch
                {
                    (true, true) => TopLeft,
                    (false, true) => TopRight,
                    (true, false) => BottomLeft,
                    _ => BottomRight,
                };
                var i = ((y * W) + x) * bands;
                data[i] = r;
                data[i + 1] = g;
                data[i + 2] = b;
                if (alpha)
                {
                    data[i + 3] = (byte)(x >= W / 2 && y >= H / 2 ? 0 : 255);
                }
            }
        }

        var img = Image.NewFromMemory(data, W, H, bands, Enums.BandFormat.Uchar)
            .Copy(interpretation: Enums.Interpretation.Srgb, xres: 72 / 25.4, yres: 72 / 25.4);
        return img;
    }

    /// <summary>Whether the fixture for this input format carries transparency.</summary>
    public static bool HasAlpha(ImageFormat f) => f is ImageFormat.Png or ImageFormat.WebP or ImageFormat.Tiff or ImageFormat.Avif or ImageFormat.Svg;

    public static byte[] For(ImageFormat f) => f switch
    {
        ImageFormat.Jpeg => Quadrants(false).JpegsaveBuffer(q: 95),
        ImageFormat.Png => Quadrants(true).PngsaveBuffer(),
        ImageFormat.WebP => Quadrants(true).WebpsaveBuffer(lossless: true),
        ImageFormat.Tiff => Quadrants(true).TiffsaveBuffer(),
        ImageFormat.Avif => Quadrants(true).HeifsaveBuffer(compression: Enums.ForeignHeifCompression.Av1, lossless: true),
        ImageFormat.Bmp => Bmp24(Quadrants(false)),
        ImageFormat.Svg => Encoding.UTF8.GetBytes(Svg),
        _ => throw new ArgumentOutOfRangeException(nameof(f), f, "No fixture (HEIC fixtures come from the owner)."),
    };

    /// <summary>Same four quadrants as vector art; the bottom-right quadrant is empty (transparent).</summary>
    public const string Svg = """
        <?xml version="1.0" encoding="UTF-8"?>
        <svg xmlns="http://www.w3.org/2000/svg" width="120" height="80" viewBox="0 0 120 80">
          <rect x="0" y="0" width="60" height="40" fill="rgb(220,30,30)"/>
          <rect x="60" y="0" width="60" height="40" fill="rgb(30,200,30)"/>
          <rect x="0" y="40" width="60" height="40" fill="rgb(30,30,220)"/>
        </svg>
        """;

    /// <summary>Plain 24-bit bottom-up BMP (BITMAPINFOHEADER), written by hand.</summary>
    public static byte[] Bmp24(Image img)
    {
        var w = img.Width;
        var h = img.Height;
        var rgb = img.ExtractBand(0, n: 3).WriteToMemory<byte>();
        var stride = ((w * 3) + 3) & ~3;
        var pixelBytes = stride * h;
        var bmp = new byte[54 + pixelBytes];
        bmp[0] = (byte)'B';
        bmp[1] = (byte)'M';
        BitConverter.GetBytes(bmp.Length).CopyTo(bmp, 2);
        BitConverter.GetBytes(54).CopyTo(bmp, 10);
        BitConverter.GetBytes(40).CopyTo(bmp, 14);
        BitConverter.GetBytes(w).CopyTo(bmp, 18);
        BitConverter.GetBytes(h).CopyTo(bmp, 22);
        BitConverter.GetBytes((short)1).CopyTo(bmp, 26);
        BitConverter.GetBytes((short)24).CopyTo(bmp, 28);
        BitConverter.GetBytes(pixelBytes).CopyTo(bmp, 34);
        BitConverter.GetBytes(2835).CopyTo(bmp, 38); // 72 dpi
        BitConverter.GetBytes(2835).CopyTo(bmp, 42);
        for (var y = 0; y < h; y++)
        {
            var row = 54 + ((h - 1 - y) * stride);
            for (var x = 0; x < w; x++)
            {
                var s = ((y * w) + x) * 3;
                bmp[row + (x * 3)] = rgb[s + 2];
                bmp[row + (x * 3) + 1] = rgb[s + 1];
                bmp[row + (x * 3) + 2] = rgb[s];
            }
        }

        return bmp;
    }

    /// <summary>Decodes with libvips (independent of ImageMagick) and normalises to 8-bit.</summary>
    public static Image Decode(byte[] bytes)
    {
        var img = Image.NewFromBuffer(bytes, access: Enums.Access.Random);
        if (img.Format == Enums.BandFormat.Ushort)
        {
            img = (img / 257).Cast(Enums.BandFormat.Uchar);
        }

        return img;
    }

    /// <summary>Mean of each band over a 6×6 block centred at (cx, cy).</summary>
    public static double[] Sample(Image img, int cx, int cy)
    {
        var area = img.ExtractArea(cx - 3, cy - 3, 6, 6);
        return [.. Enumerable.Range(0, img.Bands).Select(b => area.ExtractBand(b).Avg())];
    }

    public static void AssertColor((byte R, byte G, byte B) expected, double[] actual, double tolerance, string where)
    {
        Assert.True(
            Math.Abs(actual[0] - expected.R) <= tolerance && Math.Abs(actual[1] - expected.G) <= tolerance && Math.Abs(actual[2] - expected.B) <= tolerance,
            $"{where}: expected ~({expected.R},{expected.G},{expected.B}) ±{tolerance}, got ({actual[0]:F0},{actual[1]:F0},{actual[2]:F0})");
    }
}

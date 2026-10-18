using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace WheelConvt.Engines.Images;

/// <summary>One encoded image (JPEG or PNG bytes) that becomes one PDF page at its native size.</summary>
internal sealed record PdfPage(byte[] EncodedImage, int PixelWidth, int PixelHeight, double Dpi);

internal static class PdfWriter
{
    // Many viewers reject pages larger than 200 inches (14,400 pt) on a side.
    private const double MaxPagePoints = 14_400;

    public static void Write(IReadOnlyList<PdfPage> pages, Stream output)
    {
        using var document = new PdfDocument();
        foreach (var p in pages)
        {
            var (w, h) = PageSize(p);
            var page = document.AddPage();
            page.Width = XUnit.FromPoint(w);
            page.Height = XUnit.FromPoint(h);
            using var gfx = XGraphics.FromPdfPage(page);
            using var imageStream = new MemoryStream(p.EncodedImage, writable: false);
            using var image = XImage.FromStream(imageStream);
            gfx.DrawImage(image, 0, 0, w, h);
        }

        // PDFsharp needs a seekable stream (it reads Position for the xref table); the worker's
        // output is a forward-only pipe, so build the file in memory and copy it out.
        using var buffer = new MemoryStream();
        document.Save(buffer, closeStream: false);
        buffer.Position = 0;
        buffer.CopyTo(output);
    }

    internal static (double Width, double Height) PageSize(PdfPage p)
    {
        var w = p.PixelWidth * 72.0 / p.Dpi;
        var h = p.PixelHeight * 72.0 / p.Dpi;
        var scale = Math.Min(1.0, MaxPagePoints / Math.Max(w, h));
        return (w * scale, h * scale);
    }
}

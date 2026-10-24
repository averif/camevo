using PdfSharp.Drawing;
using PdfSharp.Pdf;
using WheelConvt.Core.Tools;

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

    /// <summary>A4 and US Letter in points (portrait).</summary>
    internal static readonly (double Width, double Height) A4 = (595.276, 841.890);
    internal static readonly (double Width, double Height) Letter = (612, 792);

    /// <summary>10 mm in points.</summary>
    internal const double Margin = 28.3465;

    /// <summary>Images on paper are never drawn larger than at 300 dpi (0.24 pt per pixel).</summary>
    internal const double MaxPointsPerPixel = 72.0 / 300;

    /// <summary>
    /// Where a page's image goes (PHASE2_PLAN.md section 6). Image size: the page is the image, as in
    /// Phase 1. A4/Letter: the page turns to match the image (landscape for a wide image), and the image
    /// is fitted inside a 10 mm margin, centred, aspect kept, never cropped, never enlarged past 300 dpi.
    /// </summary>
    internal static (double PageWidth, double PageHeight, double X, double Y, double Width, double Height) Layout(PdfPage p, PdfPageSize size)
    {
        if (size == PdfPageSize.ImageSize)
        {
            var (w, h) = PageSize(p);
            return (w, h, 0, 0, w, h);
        }

        var (pw, ph) = size == PdfPageSize.A4 ? A4 : Letter;
        if (p.PixelWidth > p.PixelHeight)
        {
            (pw, ph) = (ph, pw);
        }

        var scale = Math.Min(MaxPointsPerPixel, Math.Min((pw - (2 * Margin)) / p.PixelWidth, (ph - (2 * Margin)) / p.PixelHeight));
        var dw = p.PixelWidth * scale;
        var dh = p.PixelHeight * scale;
        return (pw, ph, (pw - dw) / 2, (ph - dh) / 2, dw, dh);
    }

    internal static (double Width, double Height) PageSize(PdfPage p)
    {
        var w = p.PixelWidth * 72.0 / p.Dpi;
        var h = p.PixelHeight * 72.0 / p.Dpi;
        var scale = Math.Min(1.0, MaxPagePoints / Math.Max(w, h));
        return (w * scale, h * scale);
    }
}

/// <summary>
/// Builds a PDF one page at a time (Combine): each image is handed over and released before the next
/// one is decoded. PDFsharp keeps the embedded image data until <see cref="Save"/>, so the caller caps
/// the total embedded bytes.
/// </summary>
internal sealed class PdfBuilder : IDisposable
{
    private readonly PdfDocument _document = new();

    public int PageCount => _document.PageCount;

    public void Add(PdfPage p, PdfPageSize size)
    {
        var (pw, ph, x, y, w, h) = PdfWriter.Layout(p, size);
        var page = _document.AddPage();
        page.Width = XUnit.FromPoint(pw);
        page.Height = XUnit.FromPoint(ph);
        using var gfx = XGraphics.FromPdfPage(page);
        using var imageStream = new MemoryStream(p.EncodedImage, writable: false);
        using var image = XImage.FromStream(imageStream);
        gfx.DrawImage(image, x, y, w, h);
    }

    /// <summary>PDFsharp needs a seekable stream (it reads Position for the cross-reference table).</summary>
    public void Save(Stream seekable) => _document.Save(seekable, closeStream: false);

    public void Dispose() => _document.Dispose();
}

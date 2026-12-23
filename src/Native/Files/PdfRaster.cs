using System.Runtime.InteropServices;
using WheelConvt.Core.Conversion;

namespace WheelConvt.Native.Files;

// Linked into the worker. PDFium borrows the pinned bytes until CloseDocument.
// Each worker executes one request at a time.
internal static partial class PdfRaster
{
    internal static void Render(byte[] bytes, int pages, Action<int, int, byte[]> consume)
    {
        FPDF_InitLibrary();
        var pinned = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        nint document = 0;
        try
        {
            document = FPDF_LoadMemDocument64(pinned.AddrOfPinnedObject(), (nuint)bytes.Length, 0);
            if (document == 0 || FPDF_GetPageCount(document) != pages)
            {
                throw new ConversionException(ConversionErrorCode.Corrupt);
            }

            for (var i = 0; i < pages; i++)
            {
                var page = FPDF_LoadPage(document, i);
                if (page == 0)
                {
                    throw new ConversionException(ConversionErrorCode.Corrupt);
                }

                nint bitmap = 0;
                try
                {
                    var w = Pixels(FPDF_GetPageWidthF(page));
                    var h = Pixels(FPDF_GetPageHeightF(page));
                    if ((long)w * h > 24000000)
                    {
                        throw new ConversionException(ConversionErrorCode.TooLarge);
                    }

                    bitmap = FPDFBitmap_Create(w, h, 0);
                    if (bitmap == 0 || FPDFBitmap_GetStride(bitmap) != w * 4 ||
                        FPDFBitmap_FillRect(bitmap, 0, 0, w, h, uint.MaxValue) == 0)
                    {
                        throw new ConversionException(ConversionErrorCode.OutOfMemory);
                    }

                    FPDF_RenderPageBitmap(bitmap, page, 0, 0, w, h, 0, 1);
                    var pixels = new byte[w * h * 4];
                    Marshal.Copy(FPDFBitmap_GetBuffer(bitmap), pixels, 0, pixels.Length);
                    consume(w, h, pixels);
                }
                finally
                {
                    if (bitmap != 0)
                    {
                        FPDFBitmap_Destroy(bitmap);
                    }

                    FPDF_ClosePage(page);
                }
            }
        }
        finally
        {
            if (document != 0)
            {
                FPDF_CloseDocument(document);
            }

            pinned.Free();
            FPDF_DestroyLibrary();
        }
    }

    private static int Pixels(float points) => points is > 0 and <= 4800 ?
        Math.Max(1, (int)Math.Round(points * 300d / 72)) : throw new ConversionException(ConversionErrorCode.TooLarge);

    [LibraryImport("pdfium")]
    private static partial void FPDF_InitLibrary();
    [LibraryImport("pdfium")]
    private static partial void FPDF_DestroyLibrary();
    [LibraryImport("pdfium")]
    private static partial nint FPDF_LoadMemDocument64(nint data, nuint length, nint password);
    [LibraryImport("pdfium")]
    private static partial void FPDF_CloseDocument(nint doc);
    [LibraryImport("pdfium")]
    private static partial int FPDF_GetPageCount(nint doc);
    [LibraryImport("pdfium")]
    private static partial nint FPDF_LoadPage(nint doc, int index);
    [LibraryImport("pdfium")]
    private static partial void FPDF_ClosePage(nint page);
    [LibraryImport("pdfium")]
    private static partial float FPDF_GetPageWidthF(nint page);
    [LibraryImport("pdfium")]
    private static partial float FPDF_GetPageHeightF(nint page);
    [LibraryImport("pdfium")]
    private static partial nint FPDFBitmap_Create(int width, int height, int alpha);
    [LibraryImport("pdfium")]
    private static partial int FPDFBitmap_GetStride(nint bitmap);
    [LibraryImport("pdfium")]
    private static partial int FPDFBitmap_FillRect(nint bitmap, int x, int y, int width, int height, uint color);
    [LibraryImport("pdfium")]
    private static partial void FPDF_RenderPageBitmap(nint bitmap, nint page, int x, int y, int w, int h, int rotation, int flags);
    [LibraryImport("pdfium")]
    private static partial nint FPDFBitmap_GetBuffer(nint bitmap);
    [LibraryImport("pdfium")]
    private static partial void FPDFBitmap_Destroy(nint bitmap);
}

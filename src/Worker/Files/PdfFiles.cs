using System.Globalization;
using ImageMagick;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Native.Files;
using static WheelConvt.Worker.Packages;

namespace WheelConvt.Worker;

internal static class PdfFiles
{
    private static ConversionException Password() => new(ConversionErrorCode.PdfPassword);
    private static ConversionException Range() => new(ConversionErrorCode.PdfRange);

    private static PdfDocument Open(Stream input, bool modify = false, string? password = null)
    {
        try
        {
            // Modify mode requires the owner password. Once opened with it,
            // PDFsharp resets the output encryption settings for the new copy.
            var doc = PdfReader.Open(input, password, modify ? PdfDocumentOpenMode.Modify : PdfDocumentOpenMode.Import);
            if (doc.SecuritySettings.IsEncrypted && password == null)
            {
                doc.Dispose();
                throw Password();
            }
            if (doc.PageCount is < 1 or > DataFormats.MaxEntries)
            {
                doc.Dispose();
                throw new ConversionException(ConversionErrorCode.TooLarge);
            }
            return doc;
        }
        catch (PdfReaderException e) when (password != null || e.Message.Contains("password", StringComparison.OrdinalIgnoreCase))
        {
            throw Password();
        }
    }

    internal static byte[] Save(PdfDocument doc)
    {
        using var output = new MemoryStream();
        doc.Save(output, false);
        Limit(output.Length > DataFormats.MaxOutput);
        return output.ToArray();
    }

    internal static byte[] Merge(byte[] data)
    {
        using var input = new MemoryStream(data, false);
        using var reader = new BinaryReader(input);
        var count = reader.ReadInt32();
        Limit(count is < 2 or > 64);
        using var result = new PdfDocument();
        for (var i = 0; i < count; i++)
        {
            var length = reader.ReadInt32();
            Limit(length < 5 || length > input.Length - input.Position);
            using var part = new MemoryStream(reader.ReadBytes(length), false);
            using var doc = Open(part);
            Limit(result.PageCount + doc.PageCount > DataFormats.MaxEntries);
            for (var n = 0; n < doc.PageCount; n++)
            {
                result.AddPage(doc.Pages[n]);
            }
        }
        if (input.Position != input.Length)
        {
            throw new ConversionException(ConversionErrorCode.Corrupt);
        }

        return Save(result);
    }

    private static List<int> Pages(string? value, int count)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 2048)
        {
            throw Range();
        }

        var pages = new List<int>();
        foreach (var term in value.Split(','))
        {
            var ends = term.Split('-', StringSplitOptions.TrimEntries);
            if (ends.Length > 2 || !int.TryParse(ends[0], NumberStyles.None, CultureInfo.InvariantCulture, out int first)
                || !int.TryParse(ends[^1], NumberStyles.None, CultureInfo.InvariantCulture, out int last)
                || first < 1 || last > count || first > last)
            {
                throw Range();
            }

            for (int i = first; i <= last; i++)
            {
                if (pages.Contains(i - 1))
                {
                    throw Range();
                }

                pages.Add(i - 1);
            }
        }
        return pages;
    }

    internal static byte[] Run(byte[] bytes, DataJob job)
    {
        using var stream = new MemoryStream(bytes, false);
        var options = job.Options ?? new PdfOptions();
        var security = job.Tool == DataTool.PdfSecurity;
        if (security && (string.IsNullOrEmpty(options.Password) || options.Preset is < 0 or > 1))
        {
            throw Password();
        }

        using var doc = Open(stream, job.Tool is DataTool.PdfRotate or DataTool.PdfSecurity or DataTool.PdfCompress,
            security && options.Preset == 1 ? options.Password : null);
        switch (job.Tool)
        {
            case DataTool.PdfSplit:
                var parts = new List<Part>();
                long size = 0;
                for (var i = 0; i < doc.PageCount; i++)
                {
                    using var one = new PdfDocument();
                    one.AddPage(doc.Pages[i]);
                    var page = Save(one);
                    Limit((size += page.Length) > DataFormats.MaxOutput);
                    parts.Add(new Part($"{i + 1}.pdf", page));
                }
                return Archives.Pack(parts, DataFormat.Unknown, true);
            case DataTool.PdfExtract:
                using (var selected = new PdfDocument())
                {
                    foreach (var i in Pages(options.Pages, doc.PageCount))
                    {
                        selected.AddPage(doc.Pages[i]);
                    }

                    return Save(selected);
                }
            case DataTool.PdfRotate:
                if (options.Preset is < 0 or > 2)
                {
                    throw Range();
                }

                var indexes = string.IsNullOrWhiteSpace(options.Pages) ? Enumerable.Range(0, doc.PageCount) : Pages(options.Pages, doc.PageCount);
                foreach (var i in indexes)
                {
                    doc.Pages[i].Rotate = (doc.Pages[i].Rotate + (options.Preset + 1) * 90) % 360;
                }

                return Save(doc);
            case DataTool.PdfCompress:
                doc.Options.CompressContentStreams = true;
                doc.Options.FlateEncodeMode = PdfFlateEncodeMode.BestCompression;
                // Imported content streams are not recompressed by the writer.
                foreach (PdfPage page in doc.Pages)
                {
                    foreach (PdfSharp.Pdf.Advanced.PdfContent content in page.Contents)
                    {
                        if (!content.Elements.ContainsKey("/Filter") && content.Stream is { Length: > 64 } streamData)
                        {
                            streamData.Zip();
                        }
                    }
                }
                return Save(doc);
            case DataTool.PdfSecurity:
                if (options.Preset == 0)
                {
                    Limit(System.Text.Encoding.UTF8.GetByteCount(options.Password!) > 127);
                    doc.SecuritySettings.UserPassword = options.Password!;
                    doc.SecuritySettings.OwnerPassword = options.Password!;
                    doc.SecurityHandler.SetEncryptionToV5();
                }
                else
                {
                    doc.SecurityHandler.SetEncryptionToNoneAndResetPasswords();
                }

                return Save(doc);
        }

        if (job.To is DataFormat.Png or DataFormat.Jpg or DataFormat.Pptx)
        {
            return Images(bytes, doc.PageCount, job.To);
        }

        using var pig = UglyToad.PdfPig.PdfDocument.Open(bytes);
        if (pig.NumberOfPages != doc.PageCount)
        {
            throw new ConversionException(ConversionErrorCode.Corrupt);
        }

        var texts = new List<string>();
        long total = 0;
        foreach (var page in pig.GetPages())
        {
            var text = ContentOrderTextExtractor.GetText(page).Trim();
            Limit((total += text.Length) > 8000000);
            texts.Add(text);
        }
        if (texts.All(string.IsNullOrWhiteSpace))
        {
            throw new ConversionException(ConversionErrorCode.PdfNoText);
        }

        return job.To == DataFormat.Xlsx ? Sheets.PageText(texts) : Documents.ExportText(string.Join("\n\n", texts), job.To);
    }

    internal static byte[] Images(byte[] bytes, int count, DataFormat format)
    {
        var parts = new List<Part>();
        var sizes = new List<(int Width, int Height)>();
        long total = 0;
        PdfRaster.Render(bytes, count, (w, h, pixels) =>
        {
            using var image = new MagickImage();
            image.ReadPixels(pixels, new PixelReadSettings((uint)w, (uint)h, StorageType.Char, "BGRP"));
            image.Density = new Density(300, 300, DensityUnit.PixelsPerInch);
            image.Quality = 92;
            var encoded = image.ToByteArray(format == DataFormat.Jpg ? MagickFormat.Jpeg : MagickFormat.Png24);
            Limit((total += encoded.Length) > DataFormats.MaxOutput);
            parts.Add(new Part($"{parts.Count + 1}.{format.Extension()}", encoded));
            sizes.Add((w, h));
        });
        return format == DataFormat.Pptx ? Slides.Deck(parts, sizes) : Archives.Pack(parts, DataFormat.Unknown, true);
    }
}

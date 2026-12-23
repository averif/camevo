using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;

namespace WheelConvt.Worker;

internal sealed record DataRequest(DataJob Job, Stream Input, Stream Output);

internal sealed class DataEngine : IConverter<DataPair, DataRequest>
{
    public string Id => "data";
    public IReadOnlyList<DataPair> Pairs => DataFormats.Pairs;

    public Task<ConversionOutcome> ConvertAsync(DataRequest request, IProgress<ConversionProgress> progress, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var data = Archives.Read(request.Input, DataFormats.MaxInput);
        var job = request.Job;
        if (job.Tool == DataTool.PdfMerge && job.From == DataFormat.Pdf && job.To == DataFormat.Pdf)
        {
            request.Output.Write(PdfFiles.Merge(data));
            return Task.FromResult(ConversionOutcome.Plain);
        }
        var format = Detect(data);
        if (job == DataJob.Inspect)
        {
            request.Output.WriteByte((byte)format);
            return Task.FromResult(ConversionOutcome.Plain);
        }

        var allowed = job.Tool switch
        {
            DataTool.PdfCompress or DataTool.PdfExtract or DataTool.PdfRotate or DataTool.PdfSecurity or DataTool.PdfSplit =>
                format == DataFormat.Pdf && job.To == DataFormat.Pdf,
            DataTool.Extract => format.Archive() && job.To == DataFormat.Unknown,
            DataTool.Shift => format.Subtitle() && format == job.To && DataFormats.Shifts.Contains(job.ShiftMs),
            null => Pairs.Contains(new DataPair(format, job.To)) && job.ShiftMs == 0,
            _ => false,
        };
        if (format != job.From || !allowed)
        {
            throw new ConversionException(ConversionErrorCode.UnsupportedFormat);
        }

        var result = format switch
        {
            DataFormat.Pdf => PdfFiles.Run(data, job),
            DataFormat.Ppt or DataFormat.Pptx => Slides.Convert(data, job),
            _ when format.Archive() => Archives.Pack(Archives.Unpack(data, format), job.To, job.Tool == DataTool.Extract),
            _ when format.Subtitle() => Subtitles.Render(Text(data), job),
            DataFormat.Csv or DataFormat.Tsv or DataFormat.Xls or DataFormat.Xlsx or DataFormat.Ods => Sheets.ConvertSheet(data, job),
            _ => Documents.ConvertDocument(data, job),
        };
        if (result.Length > DataFormats.MaxOutput)
        {
            throw new ConversionException(ConversionErrorCode.TooLarge);
        }

        request.Output.Write(result);
        return Task.FromResult(ConversionOutcome.Plain);
    }

    internal static string Text(byte[] data)
    {
        if (data.Length > 8 * 1024 * 1024)
        {
            throw new ConversionException(ConversionErrorCode.TooLarge);
        }

        Encoding encoding = data.AsSpan().StartsWith(Encoding.Unicode.Preamble) ? new UnicodeEncoding(false, true, true)
            : data.AsSpan().StartsWith(Encoding.BigEndianUnicode.Preamble) ? new UnicodeEncoding(true, true, true)
            : new UTF8Encoding(false, true);
        return encoding.GetString(data).TrimStart('\ufeff').ReplaceLineEndings("\n");
    }

    private static DataFormat Detect(byte[] data)
    {
        var bytes = data.AsSpan();
        if (bytes.StartsWith("%PDF-"u8))
        {
            return DataFormat.Pdf;
        }
        if (bytes.StartsWith("PK\x03\x04"u8) || bytes.StartsWith("PK\x05\x06"u8))
        {
            using var zip = new ZipArchive(new MemoryStream(data, false));
            if (zip.GetEntry("ppt/presentation.xml") != null)
            {
                return DataFormat.Pptx;
            }
            if (zip.GetEntry("word/document.xml") != null)
            {
                return DataFormat.Docx;
            }

            if (zip.GetEntry("xl/workbook.xml") != null)
            {
                return DataFormat.Xlsx;
            }

            if (zip.GetEntry("META-INF/container.xml") != null)
            {
                return DataFormat.Epub;
            }

            if (zip.GetEntry("content.xml") != null && zip.GetEntry("mimetype") is { } mime)
            {
                using var stream = mime.Open();
                if (Encoding.ASCII.GetString(Archives.Read(stream, 256)) == "application/vnd.oasis.opendocument.spreadsheet")
                {
                    return DataFormat.Ods;
                }
            }

            if (zip.GetEntry("index.xml") is { } index && index.Length <= 8000000)
            {
                using var stream = index.Open();
                var head = new byte[2048];
                var count = stream.ReadAtLeast(head, head.Length, false);
                if (head.AsSpan(0, count).IndexOf("apple.com/namespaces/sl"u8) >= 0)
                {
                    return DataFormat.Pages;
                }
            }

            if (zip.Entries.Any(e => e.Name.Equals("TXT.rtf", StringComparison.OrdinalIgnoreCase)))
            {
                return DataFormat.Rtfd;
            }

            return DataFormat.Zip;
        }

        if (bytes.StartsWith("Rar!\x1a\x07"u8))
        {
            return DataFormat.Rar;
        }

        if (bytes.StartsWith((ReadOnlySpan<byte>)[31, 139, 8]))
        {
            return DataFormat.Gzip;
        }

        if (Archives.IsTar(bytes))
        {
            return DataFormat.Tar;
        }

        // Standalone BIFF2 worksheet, before the compound XLS container.
        if (bytes.StartsWith((ReadOnlySpan<byte>)[9, 0, 4, 0, 2, 0, 16, 0]))
        {
            return DataFormat.Xls;
        }

        if (bytes.StartsWith((ReadOnlySpan<byte>)[208, 207, 17, 224, 161, 177, 26, 225]))
        {
            if (bytes.IndexOf(Encoding.Unicode.GetBytes("PowerPoint Document\0")) >= 0)
            {
                return DataFormat.Ppt;
            }
            return bytes.IndexOf(Encoding.Unicode.GetBytes("Workbook\0")) >= 0 || bytes.IndexOf(Encoding.Unicode.GetBytes("Book\0")) >= 0
                ? DataFormat.Xls : DataFormat.Unknown;
        }

        if (bytes.StartsWith("{\\rtf"u8))
        {
            return DataFormat.Rtf;
        }

        if (bytes.StartsWith("bplist00"u8) && bytes.IndexOf("public.utf8-plain-text"u8) >= 0)
        {
            return DataFormat.TextClipping;
        }

        var text = Text(data);
        if (string.IsNullOrWhiteSpace(text) || text.Any(c => char.IsControl(c) && c != '\n' && c != '\t'))
        {
            return DataFormat.Unknown;
        }

        if (text.StartsWith("WEBVTT", StringComparison.Ordinal) && Subtitles.HasTiming(text))
        {
            return DataFormat.Vtt;
        }

        if (Subtitles.HasTiming(text))
        {
            return DataFormat.Srt;
        }

        if (text.Contains("<plist", StringComparison.Ordinal) && text.Contains("public.utf8-plain-text", StringComparison.Ordinal))
        {
            return DataFormat.TextClipping;
        }

        if (Regex.IsMatch(text, @"^(#{1,6} |[*+-] |~~~|>\s)|\*\*[^*\n]+\*\*|\[[^\]\n]+\]\(", RegexOptions.Multiline | RegexOptions.NonBacktracking))
        {
            return DataFormat.Md;
        }

        if (Sheets.LooksDelimited(text, '\t'))
        {
            return DataFormat.Tsv;
        }

        if (Sheets.LooksDelimited(text, ','))
        {
            return DataFormat.Csv;
        }

        return DataFormat.Txt;
    }
}

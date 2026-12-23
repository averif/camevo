using System.Globalization;
using System.Text;
using ExcelDataReader;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using static WheelConvt.Worker.Packages;

namespace WheelConvt.Worker;

internal static class Sheets
{
    private sealed record Sheet(string Name, List<string[]> Rows);
    private const int MaxCells = 200000;

    internal static bool LooksDelimited(string text, char sep)
    {
        if (!text.Contains(sep))
        {
            return false;
        }

        try
        {
            var rows = ParseRows(text, sep).Take(5).ToList();
            return rows.Count >= 2 && rows[0].Length > 1 && rows.All(r => r.Length == rows[0].Length);
        }
        catch (ConversionException)
        {
            return false;
        }
    }

    private static IEnumerable<string[]> ParseRows(string text, char sep)
    {
        var field = new StringBuilder();
        var row = new List<string>();
        var quoted = false;
        var count = 0;
        for (var i = 0; i <= text.Length; i++)
        {
            var c = i == text.Length ? '\n' : text[i];
            if (c == '"' && (quoted || field.Length == 0))
            {
                if (quoted && i + 1 < text.Length && text[i + 1] == '"')
                {
                    field.Append('"');
                    i++;
                }
                else
                {
                    quoted = !quoted;
                }
            }
            else if (!quoted && (c == sep || c == '\n'))
            {
                Limit(++count > MaxCells || row.Count >= 16384);
                row.Add(field.ToString());
                field.Clear();
                if (c == '\n')
                {
                    if (row.Count != 1 || row[0].Length != 0)
                    {
                        yield return row.ToArray();
                    }

                    row.Clear();
                }
            }
            else
            {
                field.Append(c);
            }
        }

        if (quoted)
        {
            throw new ConversionException(ConversionErrorCode.Corrupt);
        }
    }

    internal static byte[] ConvertSheet(byte[] data, DataJob job)
    {
        var book = job.From switch
        {
            DataFormat.Csv or DataFormat.Tsv => [new Sheet("Sheet1", ParseRows(DataEngine.Text(data), job.From == DataFormat.Csv ? ',' : '\t').ToList())],
            DataFormat.Ods => ReadOds(data),
            _ => ReadExcel(data, job.From),
        };
        if (book.Count == 0 || book.All(s => s.Rows.Count == 0))
        {
            throw new ConversionException(ConversionErrorCode.Corrupt);
        }

        Limit(book.SelectMany(s => s.Rows).SelectMany(r => r).Sum(v => (long)v.Length) > 8000000);
        return job.To switch
        {
            DataFormat.Csv or DataFormat.Tsv => Delimited(book[0], job.To == DataFormat.Csv ? ',' : '\t'),
            DataFormat.Xlsx => Excel(book),
            DataFormat.Ods => Ods(book),
            DataFormat.Pdf => Pdf(book),
            _ => throw new ConversionException(ConversionErrorCode.UnsupportedFormat),
        };
    }

    private static List<Sheet> ReadExcel(byte[] bytes, DataFormat type)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        if (type == DataFormat.Xlsx)
        {
            _ = Archives.Unpack(bytes, DataFormat.Zip);
        }

        using var stream = new MemoryStream(bytes, false);
        using var reader = type == DataFormat.Xls ? ExcelReaderFactory.CreateBinaryReader(stream) : ExcelReaderFactory.CreateOpenXmlReader(stream);
        var book = new List<Sheet>();
        var cells = 0;
        do
        {
            Limit(book.Count >= 64);
            var sheet = new Sheet(string.IsNullOrWhiteSpace(reader.Name) ? $"Sheet{book.Count + 1}" : reader.Name, []);
            book.Add(sheet);
            while (reader.Read())
            {
                cells += Math.Max(1, reader.FieldCount);
                Limit(cells > MaxCells);
                sheet.Rows.Add(Enumerable.Range(0, reader.FieldCount)
                    .Select(i => Convert.ToString(reader.GetValue(i), CultureInfo.InvariantCulture) ?? "").ToArray());
            }
        } while (reader.NextResult());
        return book;
    }

    private static List<Sheet> ReadOds(byte[] bytes)
    {
        var xml = Parse(Archives.Unpack(bytes, DataFormat.Zip).Single(p => p.Name == "content.xml").Bytes);
        var book = new List<Sheet>();
        var cells = 0;
        foreach (var table in xml.Descendants().Where(e => e.Name.LocalName == "table"))
        {
            Limit(book.Count >= 64);
            var sheet = new Sheet(table.Attributes().FirstOrDefault(a => a.Name.LocalName == "name")?.Value ?? $"Sheet{book.Count + 1}", []);
            book.Add(sheet);
            foreach (var row in table.Descendants().Where(e => e.Name.LocalName == "table-row"))
            {
                var values = new List<string>();
                foreach (var cell in row.Elements().Where(e => e.Name.LocalName is "table-cell" or "covered-table-cell"))
                {
                    var repeat = (int?)cell.Attributes().FirstOrDefault(a => a.Name.LocalName == "number-columns-repeated") ?? 1;
                    var value = string.Join('\n', cell.Elements().Where(e => e.Name.LocalName == "p").Select(p => p.Value));
                    if (value.Length == 0)
                    {
                        value = cell.Attributes().FirstOrDefault(a => a.Name.LocalName is "value" or "date-value" or "string-value")?.Value ?? "";
                    }

                    Limit(repeat < 1 || repeat > 16384 - values.Count);
                    values.AddRange(Enumerable.Repeat(value, repeat));
                }

                var copies = (int?)row.Attributes().FirstOrDefault(a => a.Name.LocalName == "number-rows-repeated") ?? 1;
                if (copies > 1 && values.All(string.IsNullOrEmpty) && !row.ElementsAfterSelf().Any())
                {
                    continue;
                }

                Limit(copies < 1 || (long)copies * Math.Max(1, values.Count) + cells > MaxCells);
                cells += copies * Math.Max(1, values.Count);
                sheet.Rows.AddRange(Enumerable.Repeat(values.ToArray(), copies));
            }
        }

        return book;
    }

    private static byte[] Delimited(Sheet sheet, char sep)
    {
        static string Quote(string value)
        {
            // Avoid active formulas when opened by a spreadsheet application.
            var trimmed = value.TrimStart();
            if (trimmed.Length > 0 && "=+-@".Contains(trimmed[0]) && !decimal.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
            {
                value = "'" + value;
            }

            return "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
        }

        return Encoding.UTF8.GetBytes(string.Concat(sheet.Rows.Select(row => string.Join(sep, row.Select(Quote)) + "\r\n")));
    }

    private static string Column(int index)
    {
        var name = "";
        for (var n = index + 1; n > 0; n = (n - 1) / 26)
        {
            name = (char)('A' + (n - 1) % 26) + name;
        }

        return name;
    }

    internal static byte[] PageText(List<string> pages)
    {
        Limit(pages.Count > 64);
        var book = new List<Sheet>();
        foreach (var page in pages)
        {
            var rows = page.ReplaceLineEndings("\n").Split('\n');
            Limit(rows.Length > 100000 || rows.Any(r => r.Length > 32767));
            book.Add(new Sheet($"Page {book.Count + 1}", rows.Select(r => new[] { r }).ToList()));
        }
        return Excel(book);
    }

    private static byte[] Excel(List<Sheet> book)
    {
        const string ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        const string rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        var workbook = new StringBuilder($"<workbook xmlns=\"{ns}\" xmlns:r=\"{rel}\"><sheets>");
        var links = new StringBuilder("<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">");
        var parts = new List<Part>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var sheet in book)
        {
            var n = parts.Count + 1;
            var name = sheet.Name;
            if (name.Length is 0 or > 31 || name.IndexOfAny("[]:*?/\\".ToCharArray()) >= 0 || !names.Add(name))
            {
                name = $"Sheet{n}";
                while (!names.Add(name))
                {
                    name += "_";
                }
            }

            workbook.Append($"<sheet name=\"{Escape(name)}\" sheetId=\"{n}\" r:id=\"r{n}\"/>");
            links.Append($"<Relationship Id=\"r{n}\" Type=\"{rel}/worksheet\" Target=\"worksheets/sheet{n}.xml\"/>");
            var body = new StringBuilder($"<worksheet xmlns=\"{ns}\"><sheetData>");
            var rowNumber = 0;
            foreach (var row in sheet.Rows)
            {
                body.Append($"<row r=\"{++rowNumber}\">");
                for (var i = 0; i < row.Length; i++)
                {
                    Limit(row[i].Length > 32767);
                    body.Append($"<c r=\"{Column(i)}{rowNumber}\" t=\"inlineStr\"><is><t xml:space=\"preserve\">{Escape(row[i])}</t></is></c>");
                }

                body.Append("</row>");
            }

            parts.Add(Xml($"xl/worksheets/sheet{n}.xml", body.Append("</sheetData></worksheet>").ToString()));
        }

        parts.Add(Xml("xl/_rels/workbook.xml.rels", links.Append("</Relationships>").ToString()));
        return Office("xl/workbook.xml", "spreadsheetml.sheet", workbook.Append("</sheets></workbook>").ToString(), parts);
    }

    private static byte[] Ods(List<Sheet> book)
    {
        const string mime = "application/vnd.oasis.opendocument.spreadsheet";
        var manifest = Xml("META-INF/manifest.xml", $"""
            <manifest:manifest xmlns:manifest="urn:oasis:names:tc:opendocument:xmlns:manifest:1.0" manifest:version="1.2">
            <manifest:file-entry manifest:full-path="/" manifest:media-type="{mime}"/>
            <manifest:file-entry manifest:full-path="content.xml" manifest:media-type="text/xml"/></manifest:manifest>
            """);
        var body = new StringBuilder("""
            <office:document-content xmlns:office="urn:oasis:names:tc:opendocument:xmlns:office:1.0"
            xmlns:table="urn:oasis:names:tc:opendocument:xmlns:table:1.0" xmlns:text="urn:oasis:names:tc:opendocument:xmlns:text:1.0"
            office:version="1.2"><office:body><office:spreadsheet>
            """);
        foreach (var sheet in book)
        {
            body.Append($"<table:table table:name=\"{Escape(sheet.Name)}\">");
            foreach (var row in sheet.Rows)
            {
                body.Append("<table:table-row>");
                foreach (var value in row)
                {
                    body.Append($"<table:table-cell office:value-type=\"string\"><text:p>{Escape(value)}</text:p></table:table-cell>");
                }

                body.Append("</table:table-row>");
            }

            body.Append("</table:table>");
        }

        return Archives.Pack([new Part("mimetype", Encoding.ASCII.GetBytes(mime)), manifest,
            Xml("content.xml", body.Append("</office:spreadsheet></office:body></office:document-content>").ToString())], DataFormat.Zip);
    }

    private static byte[] Pdf(List<Sheet> book)
    {
        GlobalFontSettings.UseWindowsFontsUnderWindows = true;
        using var doc = new PdfDocument();
        var font = new XFont("Arial", 10);
        foreach (var sheet in book)
        {
            var lines = new List<string>();
            foreach (var row in sheet.Rows)
            {
                var line = string.Join("  |  ", row).ReplaceLineEndings(" ");
                var current = new StringBuilder();
                foreach (var rune in line.EnumerateRunes())
                {
                    current.Append(rune.ToString());
                    if (current.Length >= 52)
                    {
                        lines.Add(current.ToString());
                        current.Clear();
                    }
                }

                if (current.Length > 0 || line.Length == 0)
                {
                    lines.Add(current.ToString());
                }
            }

            foreach (var pageLines in lines.Chunk(48))
            {
                Limit(doc.PageCount >= 500);
                var page = doc.AddPage();
                using var gfx = XGraphics.FromPdfPage(page);
                gfx.DrawString(sheet.Name, font, XBrushes.Black, 30, 30);
                var y = 55;
                foreach (var line in pageLines)
                {
                    if (line.Length > 0)
                    {
                        gfx.DrawString(line, font, XBrushes.Black, 30, y);
                    }

                    y += 14;
                }
            }
        }

        using var stream = new MemoryStream();
        doc.Save(stream, false);
        return stream.ToArray();
    }
}

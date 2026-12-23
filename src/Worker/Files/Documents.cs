using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;
using HtmlAgilityPack;
using Markdig;
using RtfPipe;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using static WheelConvt.Worker.Packages;

namespace WheelConvt.Worker;

internal static class Documents
{
    internal static byte[] ConvertDocument(byte[] data, DataJob job)
    {
        var parts = job.From is DataFormat.Docx or DataFormat.Epub or DataFormat.Rtfd or DataFormat.Pages
            ? Archives.Unpack(data, DataFormat.Zip).ToDictionary(p => p.Name, p => p.Bytes) : [];
        var text = job.From switch
        {
            DataFormat.Docx => string.Join('\n', Parse(parts["word/document.xml"]).Descendants()
                .Where(p => p.Name.LocalName == "p")
                .Select(p => string.Concat(p.Descendants().Select(t => t.Name.LocalName switch
                {
                    "t" => t.Value,
                    "tab" => "\t",
                    "br" or "cr" => "\n",
                    _ => "",
                })))),
            DataFormat.Rtf => RtfText(data),
            DataFormat.Rtfd => RtfText(parts.First(p => p.Key.EndsWith("TXT.rtf", StringComparison.OrdinalIgnoreCase)).Value),
            DataFormat.Pages => string.Join('\n', Parse(parts["index.xml"]).Descendants().Where(p => p.Name.LocalName == "p").Select(p => p.Value)),
            DataFormat.Epub => ReadBook(parts),
            DataFormat.TextClipping => Clipping(data),
            DataFormat.Md => Markdown.ToPlainText(DataEngine.Text(data)),
            _ => DataEngine.Text(data),
        };
        return ExportText(text, job.To);
    }

    internal static byte[] ExportText(string text, DataFormat target)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new ConversionException(ConversionErrorCode.UnsupportedFormat);
        }

        Limit(text.Length > 8000000);
        var lines = text.ReplaceLineEndings("\n").Split('\n');
        Limit(lines.Length > 100000);
        var paragraphs = string.Concat(lines.Select(line => "<p>" + Escape(line) + "</p>"));
        return target switch
        {
            DataFormat.Txt => Encoding.UTF8.GetBytes(text),
            DataFormat.Md => Encoding.UTF8.GetBytes(string.Join("  \n", lines.Select(s => Regex.Replace(s, @"([\\*_\x60#<>\[\]~!|])", @"\$1")))),
            DataFormat.Html => Encoding.UTF8.GetBytes("<!doctype html><html><head><meta charset=\"utf-8\"><title>Document</title></head><body>" + paragraphs + "</body></html>"),
            DataFormat.Docx => Office("word/document.xml", "wordprocessingml.document",
                "<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body>" +
                string.Concat(lines.Select(s => "<w:p><w:r><w:t xml:space=\"preserve\">" + Escape(s) + "</w:t></w:r></w:p>")) +
                "</w:body></w:document>", []),
            DataFormat.Epub => Book(paragraphs),
            _ => throw new ConversionException(ConversionErrorCode.UnsupportedFormat),
        };
    }

    private static string RtfText(byte[] data)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        using var input = new MemoryStream(data, false);
        return HtmlText(Rtf.ToHtml(input));
    }

    private static string HtmlText(string html)
    {
        var doc = new HtmlDocument();
        doc.LoadHtml(html);
        foreach (var node in doc.DocumentNode.Descendants().Where(n => n.Name is "style" or "script" or "head").ToList())
        {
            node.Remove();
        }

        var text = new StringBuilder();
        foreach (var node in doc.DocumentNode.Descendants())
        {
            if ((node.Name is "p" or "br" or "li" or "h1" or "h2" or "h3" or "div" or "tr") && text.Length != 0)
            {
                text.Append('\n');
            }

            if (node.NodeType == HtmlNodeType.Text)
            {
                text.Append(HtmlEntity.DeEntitize(node.InnerText));
            }
        }

        return text.ToString().Trim();
    }

    private static string ReadBook(Dictionary<string, byte[]> parts)
    {
        var root = Parse(parts["META-INF/container.xml"]).Descendants().First(n => n.Name.LocalName == "rootfile");
        var name = root.Attribute("full-path")!.Value;
        var package = Parse(parts[name]);
        var items = package.Descendants().Where(n => n.Name.LocalName == "item").ToDictionary(
            n => n.Attribute("id")!.Value, n => n.Attribute("href")!.Value);
        var chapters = new List<string>();
        var total = 0;
        foreach (var item in package.Descendants().Where(n => n.Name.LocalName == "itemref"))
        {
            var href = items[item.Attribute("idref")!.Value];
            var path = name[..(name.LastIndexOf('/') + 1)] + Uri.UnescapeDataString(href.Split('#')[0]);
            var bytes = parts[path];
            Limit(chapters.Count == DataFormats.MaxEntries || (total += bytes.Length) > DataFormats.MaxInput);
            chapters.Add(HtmlText(DataEngine.Text(bytes)));
        }

        return string.Join("\n\n", chapters);
    }

    private static byte[] Book(string paragraphs)
    {
        var container = Xml("META-INF/container.xml", """
            <container version="1.0" xmlns="urn:oasis:names:tc:opendocument:xmlns:container">
            <rootfiles><rootfile full-path="book.opf" media-type="application/oebps-package+xml"/></rootfiles></container>
            """);
        var package = Xml("book.opf", $"""
            <package xmlns="http://www.idpf.org/2007/opf" version="3.0" unique-identifier="id">
            <metadata xmlns:dc="http://purl.org/dc/elements/1.1/"><dc:identifier id="id">urn:uuid:{Guid.NewGuid()}</dc:identifier>
            <dc:title>Document</dc:title><dc:language>und</dc:language><meta property="dcterms:modified">{DateTime.UtcNow:yyyy-MM-ddTHH:mm:ssZ}</meta></metadata>
            <manifest><item id="nav" href="nav.xhtml" media-type="application/xhtml+xml" properties="nav"/>
            <item id="text" href="text.xhtml" media-type="application/xhtml+xml"/></manifest><spine><itemref idref="text"/></spine></package>
            """);
        const string start = "<html xmlns=\"http://www.w3.org/1999/xhtml\"><head><title>Document</title></head><body>";
        var nav = Xml("nav.xhtml", start + """
            <nav xmlns:epub="http://www.idpf.org/2007/ops" epub:type="toc">
            <ol><li><a href="text.xhtml">Document</a></li></ol></nav></body></html>
            """);
        return Archives.Pack([new Part("mimetype", "application/epub+zip"u8.ToArray()), container, package, nav,
            Xml("text.xhtml", start + paragraphs + "</body></html>")], DataFormat.Zip);
    }

    private static string Clipping(byte[] data)
    {
        const string key = "public.utf8-plain-text";
        if (!data.AsSpan().StartsWith("bplist00"u8))
        {
            var value = Parse(data).Descendants("key").First(n => n.Value == key).ElementsAfterSelf().First();
            return value.Name.LocalName == "data" ? DataEngine.Text(Convert.FromBase64String(value.Value)) : value.Value;
        }

        // Follow only dictionary references to the UTF-8 payload. No recursive object decoding.
        int Number(int pos, int width) => width switch
        {
            1 => data[pos],
            2 => BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(pos)),
            4 => BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(pos)),
            8 => checked((int)BinaryPrimitives.ReadInt64BigEndian(data.AsSpan(pos))),
            _ => throw new InvalidDataException(),
        };
        var offsets = Number(data.Length - 8, 8);
        var width = data[^26];
        var reference = data[^25];
        int Offset(int id) => Number(checked(offsets + id * width), width);
        int Length(ref int pos)
        {
            var length = data[pos++] & 15;
            if (length != 15)
            {
                return length;
            }

            var size = 1 << (data[pos++] & 15);
            var count = Number(pos, size);
            pos += size;
            Limit(count < 0 || count > 8000000);
            return count;
        }

        string Value(int id)
        {
            var pos = Offset(id);
            var kind = data[pos] >> 4;
            var length = Length(ref pos);
            return kind switch
            {
                4 or 5 => Encoding.UTF8.GetString(data, pos, length),
                6 => Encoding.BigEndianUnicode.GetString(data, pos, length * 2),
                _ => "",
            };
        }

        var dict = Offset(Number(data.Length - 16, 8));
        if ((data[dict] >> 4) != 13)
        {
            throw new InvalidDataException();
        }

        var entries = Length(ref dict);
        Limit(entries > 256);
        for (var i = 0; i < entries; i++)
        {
            if (Value(Number(dict + i * reference, reference)) == key)
            {
                return Value(Number(dict + (i + entries) * reference, reference));
            }
        }

        throw new InvalidDataException();
    }
}

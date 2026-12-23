using System.Globalization;
using System.Xml.Linq;
using ImageMagick;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using static WheelConvt.Worker.Packages;

namespace WheelConvt.Worker;

internal static class Slides
{
    private const string R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string Ns = "xmlns:p=\"http://schemas.openxmlformats.org/presentationml/2006/main\" xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" xmlns:r=\"" + R + "\"";
    private const string Group = "<p:nvGrpSpPr><p:cNvPr id=\"1\" name=\"\"/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr><p:grpSpPr/>";
    private static string Link(int id, string kind, string target) => $"<Relationship Id=\"rId{id}\" Type=\"{R}/{kind}\" Target=\"{target}\"/>";
    private static Part Links(string name, string xml) => Xml(name, $"<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">{xml}</Relationships>");

    internal static byte[] Deck(List<Part> images, List<(int Width, int Height)> sizes)
    {
        Limit(images.Count > 165);
        var parts = new List<Part>();
        var overrides = new List<string>();
        void Add(string path, string kind, string body)
        {
            parts.Add(Xml(path, body));
            overrides.Add($"<Override PartName=\"/{path}\" ContentType=\"application/vnd.openxmlformats-officedocument.presentationml.{kind}+xml\"/>");
        }
        var aspect = (double)sizes[0].Width / sizes[0].Height;
        var width = (int)Math.Clamp(9144000 * aspect, 914400, 51206400);
        var height = (int)Math.Clamp(width / aspect, 914400, 51206400);
        var ids = new List<string>();
        var rels = new List<string> { Link(1, "slideMaster", "slideMasters/slideMaster1.xml") };
        for (var i = 0; i < images.Count; i++)
        {
            int n = i + 1;
            var scale = Math.Min((double)width / sizes[i].Width, (double)height / sizes[i].Height);
            var w = (int)(sizes[i].Width * scale);
            var h = (int)(sizes[i].Height * scale);
            parts.Add(new Part($"ppt/media/page{n}.png", images[i].Bytes));
            parts.Add(Links($"ppt/slides/_rels/slide{n}.xml.rels", Link(1, "image", $"../media/page{n}.png") + Link(2, "slideLayout", "../slideLayouts/slideLayout1.xml")));
            ids.Add($"<p:sldId id=\"{256 + i}\" r:id=\"rId{n + 1}\"/>");
            rels.Add(Link(n + 1, "slide", $"slides/slide{n}.xml"));
            Add($"ppt/slides/slide{n}.xml", "slide", $"""
                <p:sld {Ns}><p:cSld><p:spTree>{Group}<p:pic>
                <p:nvPicPr><p:cNvPr id="2" name="Page {n}"/><p:cNvPicPr/><p:nvPr/></p:nvPicPr>
                <p:blipFill><a:blip r:embed="rId1"/><a:stretch><a:fillRect/></a:stretch></p:blipFill>
                <p:spPr><a:xfrm><a:off x="{(width - w) / 2}" y="{(height - h) / 2}"/><a:ext cx="{w}" cy="{h}"/></a:xfrm>
                <a:prstGeom prst="rect"><a:avLst/></a:prstGeom></p:spPr></p:pic></p:spTree></p:cSld></p:sld>
                """);
        }
        Add("ppt/presentation.xml", "presentation.main", $"""
            <p:presentation {Ns}><p:sldMasterIdLst><p:sldMasterId id="2147483648" r:id="rId1"/></p:sldMasterIdLst>
            <p:sldIdLst>{string.Concat(ids)}</p:sldIdLst><p:sldSz cx="{width}" cy="{height}"/><p:notesSz cx="6858000" cy="9144000"/></p:presentation>
            """);
        Add("ppt/slideMasters/slideMaster1.xml", "slideMaster", $"""
            <p:sldMaster {Ns}><p:cSld><p:spTree>{Group}</p:spTree></p:cSld>
            <p:clrMap bg1="lt1" tx1="dk1" bg2="lt2" tx2="dk2" accent1="accent1" accent2="accent2" accent3="accent3" accent4="accent4" accent5="accent5" accent6="accent6" hlink="hlink" folHlink="folHlink"/>
            <p:sldLayoutIdLst><p:sldLayoutId id="2147483649" r:id="rId1"/></p:sldLayoutIdLst></p:sldMaster>
            """);
        Add("ppt/slideLayouts/slideLayout1.xml", "slideLayout", $"""<p:sldLayout {Ns} type="blank"><p:cSld><p:spTree>{Group}</p:spTree></p:cSld></p:sldLayout>""");
        parts.Add(Links("ppt/slideLayouts/_rels/slideLayout1.xml.rels", Link(1, "slideMaster", "../slideMasters/slideMaster1.xml")));
        parts.Add(Links("ppt/slideMasters/_rels/slideMaster1.xml.rels", Link(1, "slideLayout", "../slideLayouts/slideLayout1.xml") + Link(2, "theme", "../theme/theme1.xml")));
        parts.Add(Links("_rels/.rels", Link(1, "officeDocument", "ppt/presentation.xml")));
        parts.Add(Links("ppt/_rels/presentation.xml.rels", string.Concat(rels)));
        parts.Add(Xml("[Content_Types].xml", $"""
            <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
            <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
            <Default Extension="xml" ContentType="application/xml"/><Default Extension="png" ContentType="image/png"/>
            <Override PartName="/ppt/theme/theme1.xml" ContentType="application/vnd.openxmlformats-officedocument.theme+xml"/>{string.Concat(overrides)}</Types>
            """));
        var colors = string.Concat(new[] { "dk1", "lt1", "dk2", "lt2", "accent1", "accent2", "accent3", "accent4", "accent5", "accent6", "hlink", "folHlink" }
            .Zip(new[] { "000000", "FFFFFF", "202020", "F2F2F2", "2580AC", "BD4020", "338852", "7755BB", "EEDD22", "238080", "0000CC", "880088" },
            (name, color) => $"<a:{name}><a:srgbClr val=\"{color}\"/></a:{name}>"));
        const string font = "<a:latin typeface=\"Arial\"/><a:ea typeface=\"\"/><a:cs typeface=\"\"/>";
        static string Three(string element) => string.Concat(Enumerable.Repeat(element, 3));
        const string fill = "<a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill>";
        parts.Add(Xml("ppt/theme/theme1.xml", $"""
            <a:theme {Ns} name="Pages"><a:themeElements><a:clrScheme name="Pages">{colors}</a:clrScheme>
            <a:fontScheme name="Pages"><a:majorFont>{font}</a:majorFont><a:minorFont>{font}</a:minorFont></a:fontScheme>
            <a:fmtScheme name="Pages"><a:fillStyleLst>{Three(fill)}</a:fillStyleLst><a:lnStyleLst>{Three("<a:ln>" + fill + "</a:ln>")}</a:lnStyleLst>
            <a:effectStyleLst>{Three("<a:effectStyle><a:effectLst/></a:effectStyle>")}</a:effectStyleLst>
            <a:bgFillStyleLst>{Three(fill)}</a:bgFillStyleLst></a:fmtScheme></a:themeElements></a:theme>
            """));
        return Archives.Pack(parts, DataFormat.Zip);
    }

    internal static byte[] Convert(byte[] bytes, DataJob job)
    {
        GlobalFontSettings.UseWindowsFontsUnderWindows = true;
        using var doc = new PdfDocument();
        if (job.From == DataFormat.Ppt)
        {
            foreach (var text in LegacySlides.Read(bytes))
            {
                using var gfx = Canvas(doc, 720, 540);
                DrawText(gfx, text, 30, 25, 660, 490, 24, XBrushes.Black);
            }
        }
        else
        {
            var files = Archives.Unpack(bytes, DataFormat.Zip).ToDictionary(p => p.Name, p => p.Bytes);
            var deck = Parse(files["ppt/presentation.xml"]);
            var size = deck.Descendants().FirstOrDefault(x => x.Name.LocalName == "sldSz");
            var w = Unit(size, "cx", 720);
            var h = Unit(size, "cy", 540);
            var links = Relationships(files, "ppt/presentation.xml");
            long budget = 0;
            foreach (var slide in deck.Descendants().Where(e => e.Name.LocalName == "sldId"))
            {
                var path = links[slide.Attributes().First(a => a.Name.LocalName == "id" && a.Name.NamespaceName.Length > 0).Value];
                Limit((budget += files[path].Length) > DataFormats.MaxInput);
                var body = Parse(files[path]);
                var images = Relationships(files, path);
                using var gfx = Canvas(doc, w, h);
                if (Color(body.Descendants().FirstOrDefault(e => e.Name.LocalName == "bg")?.Elements().FirstOrDefault(e => e.Name.LocalName == "bgPr")) is { } background)
                {
                    gfx.DrawRectangle(background, 0, 0, w, h);
                }

                double next = 25;
                foreach (var shape in body.Descendants().Where(e => e.Name.LocalName is "sp" or "pic" or "graphicFrame"))
                {
                    var transform = shape.Descendants().FirstOrDefault(e => e.Name.LocalName == "xfrm");
                    var off = transform?.Elements().FirstOrDefault(e => e.Name.LocalName == "off");
                    var ext = transform?.Elements().FirstOrDefault(e => e.Name.LocalName == "ext");
                    var x = Unit(off, "x", 25);
                    var y = Unit(off, "y", next);
                    var width = Unit(ext, "cx", w - 50);
                    var height = Unit(ext, "cy", Math.Max(20, h - y - 20));
                    if (width <= 0 || height <= 0)
                    {
                        continue;
                    }

                    if (shape.Name.LocalName == "pic")
                    {
                        var id = shape.Descendants().Attributes().FirstOrDefault(a => a.Name.LocalName == "embed")?.Value;
                        if (id == null || !images.TryGetValue(id, out var name))
                        {
                            continue;
                        }

                        var data = files[name];
                        Limit((budget += data.Length) > DataFormats.MaxOutput);
                        if (!data.AsSpan().StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) && !data.AsSpan().StartsWith(new byte[] { 255, 216, 255 }))
                        {
                            continue;
                        }

                        using var header = new MagickImageCollection();
                        header.Ping(data, new MagickReadSettings { Format = data[0] == 137 ? MagickFormat.Png : MagickFormat.Jpeg });
                        Limit(header.Count != 1 || (long)header[0].Width * header[0].Height > 24000000);
                        using var buffer = new MemoryStream(data, false);
                        using var image = XImage.FromStream(buffer);
                        gfx.DrawImage(image, x, y, width, height);
                        continue;
                    }
                    var properties = shape.Elements().FirstOrDefault(e => e.Name.LocalName == "spPr");
                    if (Color(properties) is { } brush)
                    {
                        gfx.DrawRectangle(brush, x, y, width, height);
                    }

                    var text = string.Join("\n", shape.Descendants().Where(e => e.Name.LocalName == "p").Select(p => string.Concat(p.Descendants().Where(e => e.Name.LocalName == "t").Select(t => t.Value))));
                    if (string.IsNullOrWhiteSpace(text))
                    {
                        continue;
                    }

                    var run = shape.Descendants().FirstOrDefault(e => e.Name.LocalName == "rPr");
                    var fontSize = ((int?)run?.Attribute("sz") ?? 2000) / 100d;
                    next = y + DrawText(gfx, text, x + 3, y + 3, width - 6, height, fontSize, Color(run) ?? XBrushes.Black) + 12;
                }
            }
        }
        if (doc.PageCount == 0)
        {
            throw new ConversionException(ConversionErrorCode.Corrupt);
        }

        var count = doc.PageCount;
        var pdf = PdfFiles.Save(doc);
        return job.To == DataFormat.Pdf ? pdf : PdfFiles.Images(pdf, count, job.To);
    }

    private static XGraphics Canvas(PdfDocument doc, double w, double h)
    {
        Limit(doc.PageCount >= DataFormats.MaxEntries || w <= 0 || h <= 0 || w > 4800 || h > 4800);
        var page = doc.AddPage();
        page.Width = XUnit.FromPoint(w);
        page.Height = XUnit.FromPoint(h);
        return XGraphics.FromPdfPage(page);
    }

    private static double DrawText(XGraphics gfx, string text, double x, double y, double w, double h, double size, XBrush brush)
    {
        Limit(text.Length > 100000);
        size = Math.Clamp(size, 4, 120);
        string[] lines;
        do
        {
            var length = Math.Max(1, (int)(w / (size * .57)));
            lines = text.ReplaceLineEndings("\n").Split('\n').SelectMany(s => s.Length == 0 ? new[] { "" } : s.EnumerateRunes().Chunk(length).Select(c => string.Concat(c))).ToArray();
            if (lines.Length * size * 1.2 <= h || size <= 4)
            {
                break;
            }

            size = Math.Max(4, size * .85);
        } while (true);
        var font = new XFont("Arial", size);
        double dy = 0;
        foreach (var line in lines)
        {
            if (line.Length > 0)
            {
                gfx.DrawString(line, font, brush, x, y + dy + size);
            }

            dy += size * 1.2;
        }
        return dy;
    }

    private static XBrush? Color(XElement? element)
    {
        var value = element?.Elements().FirstOrDefault(e => e.Name.LocalName == "solidFill")?.Elements().FirstOrDefault(e => e.Name.LocalName == "srgbClr")?.Attribute("val")?.Value;
        return value?.Length == 6 && int.TryParse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb)
            ? new XSolidBrush(XColor.FromArgb(rgb >> 16, (rgb >> 8) & 255, rgb & 255)) : null;
    }

    private static double Unit(XElement? node, string name, double fallback)
    {
        if (node?.Attribute(name) is not { } value)
        {
            return fallback;
        }

        var points = (long)value / 12700d;
        Limit(Math.Abs(points) > 20000);
        return points;
    }

    private static Dictionary<string, string> Relationships(Dictionary<string, byte[]> files, string path)
    {
        var dir = path[..(path.LastIndexOf('/') + 1)];
        if (!files.TryGetValue(dir + "_rels/" + path[dir.Length..] + ".rels", out var bytes))
        {
            return [];
        }

        var result = new Dictionary<string, string>();
        foreach (var rel in Parse(bytes).Root!.Elements())
        {
            if ((string?)rel.Attribute("TargetMode") == "External")
            {
                continue;
            }

            var target = rel.Attribute("Target")!.Value;
            var location = new Uri(new Uri("https://package.invalid/" + path), target);
            if (location.Host == "package.invalid")
            {
                result.Add(rel.Attribute("Id")!.Value, Uri.UnescapeDataString(location.AbsolutePath.TrimStart('/')));
            }
        }
        return result;
    }
}

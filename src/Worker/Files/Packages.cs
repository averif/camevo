using System.Text;
using System.Xml;
using System.Xml.Linq;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;

namespace WheelConvt.Worker;

internal static class Packages
{
    internal static Part Xml(string name, string body) => new(name, Encoding.UTF8.GetBytes("<?xml version=\"1.0\" encoding=\"UTF-8\"?>" + body));
    internal static string Escape(string text) => System.Security.SecurityElement.Escape(XmlConvert.VerifyXmlChars(text))!;
    internal static XDocument Parse(byte[] data)
    {
        using var input = new MemoryStream(data, false);
        using var reader = XmlReader.Create(input, new XmlReaderSettings
        {
            XmlResolver = null,
            DtdProcessing = DtdProcessing.Ignore,
            MaxCharactersInDocument = 12_000_000,
        });
        return XDocument.Load(reader);
    }

    internal static byte[] Office(string main, string contentType, string body, List<Part> extra)
    {
        var overrides = string.Concat(extra.Where(p => p.Name.StartsWith("xl/worksheets/", StringComparison.Ordinal))
            .Select(p => $"<Override PartName=\"/{p.Name}\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>"));
        var types = Xml("[Content_Types].xml", $"""
            <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
            <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
            <Default Extension="xml" ContentType="application/xml"/>
            <Override PartName="/{main}" ContentType="application/vnd.openxmlformats-officedocument.{contentType}.main+xml"/>{overrides}</Types>
            """);
        var rels = Xml("_rels/.rels", $"""
            <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
            <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="{main}"/>
            </Relationships>
            """);
        return Archives.Pack([types, rels, Xml(main, body), .. extra], DataFormat.Zip);
    }

    internal static void Limit(bool exceeded)
    {
        if (exceeded)
        {
            throw new ConversionException(ConversionErrorCode.TooLarge);
        }
    }
}

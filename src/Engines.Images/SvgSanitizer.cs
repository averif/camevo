using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using WheelConvt.Core.Conversion;

namespace WheelConvt.Engines.Images;

/// <summary>
/// Rewrites an untrusted SVG so the renderer can never load anything external and renders at a size
/// we choose. DTDs are ignored (no entity expansion), XInclude/script/foreignObject are dropped,
/// every href/src that is not a local "#id" or an inline data:image URI is removed, and CSS url()
/// references to anything but "#id" become "none". The root gets explicit pixel width/height.
/// </summary>
internal static partial class SvgSanitizer
{
    private const string SvgNs = "http://www.w3.org/2000/svg";
    private const string XIncludeNs = "http://www.w3.org/2001/XInclude";
    private const int MaxSvgChars = 50_000_000;

    private static readonly string[] DroppedElements = ["script", "foreignObject", "iframe", "include", "handler", "listener"];

    internal sealed record Result(byte[] Svg, int Width, int Height, int RemovedReferences);

    public static Result Sanitize(byte[] input, int longSide)
    {
        ArgumentNullException.ThrowIfNull(input);
        XDocument doc;
        try
        {
            using var stream = new MemoryStream(input, writable: false);
            using var reader = XmlReader.Create(stream, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Ignore,
                XmlResolver = null,
                MaxCharactersInDocument = MaxSvgChars,
                MaxCharactersFromEntities = 1,
                IgnoreProcessingInstructions = true,
                IgnoreComments = true,
            });
            doc = XDocument.Load(reader, LoadOptions.None);
        }
        catch (XmlException ex)
        {
            throw new ConversionException(ConversionErrorCode.Corrupt, ex);
        }

        var root = doc.Root;
        if (root is null || root.Name.LocalName != "svg" || (root.Name.NamespaceName.Length > 0 && root.Name.NamespaceName != SvgNs))
        {
            throw new ConversionException(ConversionErrorCode.Corrupt);
        }

        var removed = 0;
        foreach (var el in root.DescendantsAndSelf().Where(IsDropped).ToList())
        {
            el.Remove();
            removed++;
        }

        foreach (var el in root.DescendantsAndSelf())
        {
            foreach (var attr in el.Attributes().ToList())
            {
                var local = attr.Name.LocalName;
                if ((local is "href" or "src") && !IsLocalReference(attr.Value))
                {
                    attr.Remove();
                    removed++;
                    continue;
                }

                if (local.StartsWith("on", StringComparison.OrdinalIgnoreCase))
                {
                    attr.Remove(); // event handlers (script)
                    continue;
                }

                var cleaned = CleanCss(attr.Value, ref removed);
                if (!ReferenceEquals(cleaned, attr.Value))
                {
                    attr.Value = cleaned;
                }
            }

            if (el.Name.LocalName == "style")
            {
                var text = el.Value;
                var cleaned = CleanCss(text, ref removed);
                if (!ReferenceEquals(cleaned, text))
                {
                    el.Value = cleaned;
                }
            }
        }

        var (w, h) = TargetSize(root, longSide);
        root.SetAttributeValue("width", w.ToString(CultureInfo.InvariantCulture));
        root.SetAttributeValue("height", h.ToString(CultureInfo.InvariantCulture));

        using var output = new MemoryStream();
        using (var writer = XmlWriter.Create(output, new XmlWriterSettings { Encoding = new UTF8Encoding(false), OmitXmlDeclaration = false }))
        {
            new XDocument(root).Save(writer); // no DocumentType: the DTD is gone
        }

        return new Result(output.ToArray(), w, h, removed);
    }

    private static bool IsDropped(XElement el) =>
        el.Name.NamespaceName == XIncludeNs || DroppedElements.Contains(el.Name.LocalName, StringComparer.OrdinalIgnoreCase);

    private static bool IsLocalReference(string value)
    {
        var v = value.Trim();
        return v.StartsWith('#') || v.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase);
    }

    // url(...) that is not url(#id) → none; @import anything → removed.
    private static string CleanCss(string value, ref int removed)
    {
        if (value.IndexOf("url", StringComparison.OrdinalIgnoreCase) < 0 && value.IndexOf("@import", StringComparison.OrdinalIgnoreCase) < 0)
        {
            return value;
        }

        var count = 0;
        var result = ExternalUrl().Replace(value, _ =>
        {
            count++;
            return "none";
        });
        result = Import().Replace(result, _ =>
        {
            count++;
            return string.Empty;
        });
        removed += count;
        return count == 0 ? value : result;
    }

    /// <summary>Pixel size with the long side = <paramref name="longSide"/>, keeping the SVG's aspect
    /// ratio (from viewBox, else width/height). Unknown aspect → square.</summary>
    internal static (int Width, int Height) TargetSize(XElement root, int longSide)
    {
        var aspect = AspectFromViewBox(root.Attribute("viewBox")?.Value)
            ?? AspectFromSize(root.Attribute("width")?.Value, root.Attribute("height")?.Value)
            ?? 1.0;
        aspect = Math.Clamp(aspect, 1.0 / longSide, longSide); // degenerate shapes still get ≥1 px
        return aspect >= 1
            ? (longSide, Math.Max(1, (int)Math.Round(longSide / aspect)))
            : (Math.Max(1, (int)Math.Round(longSide * aspect)), longSide);
    }

    private static double? AspectFromViewBox(string? viewBox)
    {
        if (viewBox is null)
        {
            return null;
        }

        var parts = viewBox.Split([' ', ',', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 4
            && double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var w)
            && double.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var h)
            && w > 0 && h > 0 && double.IsFinite(w / h))
        {
            return w / h;
        }

        return null;
    }

    private static double? AspectFromSize(string? width, string? height)
    {
        var w = Length(width);
        var h = Length(height);
        return w is > 0 && h is > 0 && double.IsFinite(w.Value / h.Value) ? w / h : null;
    }

    // Absolute lengths only (px, pt, mm, cm, in, pc or unitless); percentages and em are unknown.
    private static double? Length(string? s)
    {
        if (s is null)
        {
            return null;
        }

        var m = LengthPattern().Match(s.Trim());
        if (!m.Success || !double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v))
        {
            return null;
        }

        return m.Groups[2].Value.ToLowerInvariant() switch
        {
            "" or "px" => v,
            "pt" => v * 96 / 72,
            "pc" => v * 16,
            "mm" => v * 96 / 25.4,
            "cm" => v * 96 / 2.54,
            "in" => v * 96,
            _ => null,
        };
    }

    [GeneratedRegex(@"url\(\s*(?!['""]?\s*#)[^)]*\)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ExternalUrl();

    [GeneratedRegex(@"@import[^;]*;?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Import();

    [GeneratedRegex(@"^([0-9]*\.?[0-9]+(?:[eE][-+]?[0-9]+)?)\s*([a-zA-Z%]*)$", RegexOptions.CultureInvariant)]
    private static partial Regex LengthPattern();
}

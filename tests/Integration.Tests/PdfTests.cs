using System.Text;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using OpenMcdf;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Pipeline;
using WheelConvt.Core.Tools;
using WheelConvt.Core.Wheel;
using WheelConvt.Native.Files;
using static WheelConvt.Core.Formats.DataFormat;

namespace WheelConvt.Integration.Tests;

public class PdfTests
{
    internal static byte[] Legacy()
    {
        static byte[] Record(ushort type, byte[] bytes, ushort flags = 0) =>
            [.. BitConverter.GetBytes(flags), .. BitConverter.GetBytes(type), .. BitConverter.GetBytes(bytes.Length), .. bytes];
        var slide = Record(1006, [], 15);
        var list = Record(4080, [.. Record(1011, BitConverter.GetBytes(2)), .. Record(4000, Encoding.Unicode.GetBytes("Hello"))], 15);
        var doc = Record(1000, list, 15);
        var dir = Record(6002, [.. BitConverter.GetBytes(0x200001), .. BitConverter.GetBytes(0), .. BitConverter.GetBytes(doc.Length)]);
        var edit = Record(4085, [.. new byte[12], .. BitConverter.GetBytes(doc.Length + slide.Length), .. BitConverter.GetBytes(1), .. new byte[8]]);
        var user = Record(4086, [.. new byte[4], .. BitConverter.GetBytes(0xe391c05f), .. BitConverter.GetBytes(doc.Length + slide.Length + dir.Length)]);
        using var data = new MemoryStream();
        using (var root = RootStorage.Create(data))
        {
            using (var current = root.CreateStream("Current User"))
            {
                current.Write(user);
            }

            using var main = root.CreateStream("PowerPoint Document");
            main.Write([.. doc, .. slide, .. dir, .. edit]);
        }
        return data.ToArray();
    }

    internal static List<byte[]> Unpack(byte[] data)
    {
        using var input = new BinaryReader(new MemoryStream(data));
        var pages = new List<byte[]>();
        var count = input.ReadInt32();
        for (var n = 0; n < count; n++)
        {
            input.ReadBytes(input.ReadInt32());
            pages.Add(input.ReadBytes(input.ReadInt32()));
        }
        Assert.Equal(data.Length, input.BaseStream.Position);
        return pages;
    }

    private static byte[] Sample(bool blank = false, bool protectedCopy = false, bool uncompressed = false)
    {
        GlobalFontSettings.UseWindowsFontsUnderWindows = true;
        using var doc = new PdfDocument();
        doc.Options.CompressContentStreams = false;
        foreach (var label in new[] { "First", "Second" })
        {
            var page = doc.AddPage();
            page.Width = XUnit.FromPoint(144);
            page.Height = XUnit.FromPoint(72);
            using var gfx = XGraphics.FromPdfPage(page);
            for (var i = 0; i < (uncompressed ? 500 : 1); i++)
            {
                gfx.DrawRectangle(XBrushes.Red, 0, 0, 20, 20);
            }
            if (!blank)
            {
                gfx.DrawString(label, new XFont("Arial", 12), XBrushes.Black, 24, 35);
            }
        }
        if (protectedCopy)
        {
            doc.SecuritySettings.UserPassword = "reader-123";
            doc.SecuritySettings.OwnerPassword = "owner-123";
        }
        using var bytes = new MemoryStream();
        doc.Save(bytes, false);
        return bytes.ToArray();
    }

    private static async Task<byte[]> Run(IDataRunner pool, byte[] bytes, DataFormat target, DataTool? tool = null, PdfOptions? settings = null, DataFormat from = Pdf)
    {
        using var input = new MemoryStream(bytes, false);
        return await pool.RunDataAsync(new DataJob(from, target, tool, Options: settings), input, CancellationToken.None);
    }

    [Fact]
    public async Task Exports_all_pages_in_order_and_makes_valid_slide_package()
    {
        using var pool = Workers.Pool();
        var bytes = Sample();
        var text = Encoding.UTF8.GetString(await Run(pool, bytes, Txt));
        Assert.Equal("First\n\nSecond", text);
        var deck = await Run(pool, bytes, Pptx);
        using var input = new MemoryStream(deck, false);
        using var office = PresentationDocument.Open(input, false);
        var errors = new OpenXmlValidator().Validate(office).Select(e => e.Description).Take(10).ToArray();
        Assert.True(errors.Length == 0, string.Join("\n", errors));
        Assert.Equal(2, office.PresentationPart!.SlideParts.Count());
        using var roundtrip = UglyToad.PdfPig.PdfDocument.Open(await Run(pool, deck, Pdf, from: Pptx));
        Assert.Equal(2, roundtrip.NumberOfPages);
        var images = Unpack(await Run(pool, bytes, Png));
        Assert.Equal(2, images.Count);
        foreach (var image in images)
        {
            using var decoded = NetVips.Image.NewFromBuffer(image);
            Assert.Equal(600, decoded.Width);
            Assert.Equal(300, decoded.Height);
            Assert.InRange(decoded.Xres * 25.4, 299, 301);
            Assert.True(decoded.Getpoint(10, 10)[0] > 200 && decoded.Getpoint(10, 10)[1] < 50);
        }
        Assert.Equal(ConversionErrorCode.PdfNoText, (await Assert.ThrowsAsync<ConversionException>(() => Run(pool, Sample(true), Txt))).Code);
    }

    [Fact]
    public async Task Range_order_split_rotate_and_compress()
    {
        using var pool = Workers.Pool();
        var bytes = Sample();
        var reversed = await Run(pool, bytes, Pdf, DataTool.PdfExtract, new() { Pages = "2,1" });
        Assert.Equal("Second\n\nFirst", Encoding.UTF8.GetString(await Run(pool, reversed, Txt)));
        var pages = Unpack(await Run(pool, bytes, Pdf, DataTool.PdfSplit));
        Assert.Equal(2, pages.Count);
        Assert.Equal("Second", Encoding.UTF8.GetString(await Run(pool, pages[1], Txt)));
        var rotated = await Run(pool, bytes, Pdf, DataTool.PdfRotate, new() { Pages = "1" });
        using var doc = UglyToad.PdfPig.PdfDocument.Open(rotated);
        Assert.Equal(90, doc.GetPage(1).Rotation.Value);
        Assert.Equal(0, doc.GetPage(2).Rotation.Value);
        var large = Sample(uncompressed: true);
        var compressed = await Run(pool, large, Pdf, DataTool.PdfCompress);
        Assert.True(compressed.Length < large.Length, $"{compressed.Length} vs {large.Length}");
        Assert.Equal("First\n\nSecond", Encoding.UTF8.GetString(await Run(pool, compressed, Txt)));
        foreach (var range in new[] { "", "2-1", "0", "1,1", "1-3" })
        {
            var ex = await Assert.ThrowsAsync<ConversionException>(() => Run(pool, bytes, Pdf, DataTool.PdfExtract, new() { Pages = range }));
            Assert.Equal(ConversionErrorCode.PdfRange, ex.Code);
        }
    }

    [Fact]
    public async Task Protect_and_authorized_unlock()
    {
        using var pool = Workers.Pool();
        var secured = await Run(pool, Sample(), Pdf, DataTool.PdfSecurity, new() { Password = "owner-123" });
        Assert.Equal(ConversionErrorCode.PdfPassword, (await Assert.ThrowsAsync<ConversionException>(() => Run(pool, secured, Txt))).Code);
        foreach (var file in new[] { secured, Sample(protectedCopy: true) })
        {
            var ex = await Assert.ThrowsAsync<ConversionException>(() => Run(pool, file, Pdf, DataTool.PdfSecurity, new() { Password = "reader-123", Preset = 1 }));
            Assert.Equal(ConversionErrorCode.PdfPassword, ex.Code);
            var unlocked = await Run(pool, file, Pdf, DataTool.PdfSecurity, new() { Password = "owner-123", Preset = 1 });
            Assert.Equal("First\n\nSecond", Encoding.UTF8.GetString(await Run(pool, unlocked, Txt)));
        }
    }

    [Fact]
    public async Task Wheel_merge_and_numbered_page_copies()
    {
        using var pool = Workers.Pool();
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var paths = new[] { "a.bin", "b.pdf" }.Select(n => Path.Combine(root.FullName, n)).ToArray();
            var pages = Unpack(await Run(pool, Sample(), Pdf, DataTool.PdfSplit));
            File.WriteAllBytes(paths[0], pages[0]);
            File.WriteAllBytes(paths[1], pages[1]);
            var files = await SelectionInspector.InspectAsync(paths, CancellationToken.None, dataRunner: pool);
            var tools = ToolWheelModel.Build(files, ToolCatalog.Build([]));
            Assert.Equal(7, tools.Items.Count);
            var merge = Assert.Single(tools.Items, t => t.Operation == DataTool.PdfMerge);
            var pipeline = new DataBatchPipeline(pool, new SafeOutputFileFactory(), AlwaysAllowGate.Instance, 2);
            var result = await pipeline.ToolAsync(new ToolChoice(merge with { FileIndexes = [1, 0] }, null), files, OutputLocation.NextToOriginal, null, new Progress<BatchProgress>(), CancellationToken.None);
            var merged = Assert.Single(result.Created).OutputPath!;
            Assert.Equal("Second\n\nFirst", Encoding.UTF8.GetString(await Run(pool, File.ReadAllBytes(merged), Txt)));
            var selection = await SelectionInspector.InspectAsync([merged], CancellationToken.None, dataRunner: pool);
            var wheel = WheelModel.Build(selection, CapabilityMatrix.Build([]));
            Assert.Equal(8, wheel.Items.Count);
            var jpg = Assert.Single(wheel.Items, t => t.DataTarget == Jpg);
            for (int i = 0; i < 2; i++)
            {
                var batch = await pipeline.ConvertAsync(jpg, selection, OutputLocation.NextToOriginal, null, new Progress<BatchProgress>(), CancellationToken.None);
                Assert.Equal(2, batch.Created.Count());
            }
            Assert.Equal(4, root.GetFiles("*.jpg").Length);
            Assert.Equal(pages[0], File.ReadAllBytes(paths[0]));
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public async Task Slide_text_in_presentation_order()
    {
        using var pool = Workers.Pool();
        var pptx = DataWorkerTests.MakeZip(("ppt/presentation.xml", "<presentation xmlns:r='urn:test'><sldIdLst><sldId r:id='b'/><sldId r:id='a'/></sldIdLst></presentation>"),
            ("ppt/_rels/presentation.xml.rels", "<Relationships><Relationship Id='a' Target='slides/slide1.xml'/><Relationship Id='b' Target='slides/slide2.xml'/></Relationships>"),
            ("ppt/slides/slide1.xml", "<sld><sp><p><t>First</t></p></sp></sld>"),
            ("ppt/slides/slide2.xml", "<sld><sp><p><t>Second</t></p></sp></sld>"));
        var pdf = await Run(pool, pptx, Pdf, from: Pptx);
        Assert.Equal("Second\n\nFirst", Encoding.UTF8.GetString(await Run(pool, pdf, Txt)));
        var folder = Environment.GetEnvironmentVariable("WHEELCONVT_SLIDE_SAMPLES");
        if (folder != null)
        {
            foreach (var format in new[] { Ppt, Pptx })
            {
                var sample = File.ReadAllBytes(Path.Combine(folder, "SampleShow." + format.Extension()));
                var exported = await Run(pool, sample, Pdf, from: format);
                using var doc = UglyToad.PdfPig.PdfDocument.Open(exported);
                Assert.Equal(2, doc.NumberOfPages);
                var actual = Encoding.UTF8.GetString(await Run(pool, exported, Txt));
                Assert.Contains("first slide", actual, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("second slide", actual, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("notes of", actual, StringComparison.OrdinalIgnoreCase);
            }
        }
    }
}

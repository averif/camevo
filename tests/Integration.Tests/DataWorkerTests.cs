using System.IO.Compression;
using System.Text;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using static WheelConvt.Core.Formats.DataFormat;

namespace WheelConvt.Integration.Tests;

public class DataWorkerTests
{
    internal static byte[] MakeZip(params (string Name, string Text)[] files)
    {
        using var bytes = new MemoryStream();
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Create, true))
        {
            foreach (var file in files)
            {
                using var entry = zip.CreateEntry(file.Name).Open();
                entry.Write(Encoding.UTF8.GetBytes(file.Text));
            }
        }

        return bytes.ToArray();
    }

    private static async Task<byte[]> Run(IDataRunner runner, DataJob job, byte[] bytes)
    {
        using var stream = new MemoryStream(bytes, false);
        return await runner.RunDataAsync(job, stream, CancellationToken.None);
    }

    [Fact]
    public async Task Every_declared_data_pair_runs_in_the_sandbox()
    {
        using var pool = Workers.Pool();
        var samples = new Dictionary<DataFormat, byte[]>
        {
            [Ppt] = PdfTests.Legacy(),
            [Zip] = MakeZip(("sample.txt", "Hello")),
            // Stored RAR4 with one five-byte member and a standalone two-row BIFF2 sheet.
            [Rar] = Convert.FromHexString("526172211a0700cf907300000d0000000000000027b574008025000500000005000000028289d1f7000021501430050020000000612e74787448656c6c6fc43d7b00400700"),
            [Xls] = Convert.FromHexString("090004000200100000000800000002000000010004000d00000000000000000548656c6c6f04000d00010000000000000548656c6c6f0a000000"),
            [Csv] = "First,Second\nHello,world"u8.ToArray(),
            [Srt] = "1\n00:00:01,250 --> 00:00:03,500\nHello"u8.ToArray(),
            [Txt] = "Hello world"u8.ToArray(),
            [Md] = "# Hello"u8.ToArray(),
            [Rtf] = "{\\rtf1\\ansi Hello}"u8.ToArray(),
            [Rtfd] = MakeZip(("TXT.rtf", "{\\rtf1\\ansi Hello}")),
            [Pages] = MakeZip(("index.xml", "<sl:document xmlns:sl=\"http://developer.apple.com/namespaces/sl\"><sl:p>Hello</sl:p></sl:document>")),
            [TextClipping] = "<plist><dict><key>public.utf8-plain-text</key><string>Hello</string></dict></plist>"u8.ToArray(),
        };
        var failures = new List<string>();
        foreach (var pair in DataFormats.Pairs)
        {
            try
            {
                var input = samples[pair.From];
                Assert.Equal([(byte)pair.From], await Run(pool, DataJob.Inspect, input));
                var output = await Run(pool, new(pair.From, pair.To), input);
                Assert.NotEmpty(output);
                if (pair.To == Pdf)
                {
                    Assert.True(output.AsSpan().StartsWith("%PDF-"u8));
                }
                else if (pair.To is Jpg or Png)
                {
                    var pages = PdfTests.Unpack(output);
                    Assert.NotEmpty(pages);
                    Assert.All(pages, page => Assert.Equal(pair.To == Jpg ? ImageFormat.Jpeg : ImageFormat.Png, FormatDetector.Detect(page).Format));
                }
                else if (pair.To is Html or Txt or Md or Csv or Tsv)
                {
                    Assert.Contains("Hello", Encoding.UTF8.GetString(output), StringComparison.Ordinal);
                }
                else
                {
                    Assert.Equal([(byte)pair.To], await Run(pool, DataJob.Inspect, output));
                }

                samples.TryAdd(pair.To, output);
            }
            catch (Exception ex)
            {
                failures.Add($"{pair.From} to {pair.To} {ex}");
            }
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public async Task Subtitles_preserve_multiline_cues_and_shift_across_minutes()
    {
        using var pool = Workers.Pool();
        var srt = "1\r\n00:00:59,250 --> 00:01:01,500\r\nsecond\r\nline\r\n\r\n2\r\n00:01:05,050 --> 00:01:06,100\r\nend"u8.ToArray();
        var vtt = await Run(pool, new(Srt, Vtt), srt);
        Assert.StartsWith("WEBVTT\n\n1\n00:00:59.250", Encoding.UTF8.GetString(vtt), StringComparison.Ordinal);
        var shifted = await Run(pool, new(Vtt, Vtt, DataTool.Shift, 1000), vtt);
        var back = Encoding.UTF8.GetString(await Run(pool, new(Vtt, Srt), shifted));
        Assert.Contains("00:01:00,250 --> 00:01:02,500", back, StringComparison.Ordinal);
        Assert.Contains("00:01:06,050", back, StringComparison.Ordinal);
        var text = Encoding.UTF8.GetString(await Run(pool, new(Vtt, Txt), vtt)).ReplaceLineEndings("\n");
        Assert.Equal("second\nline\nend\n", text);
        await Assert.ThrowsAsync<ConversionException>(() => Run(pool, new(Srt, Srt, DataTool.Shift, -1000),
            "1\n00:00:00,200 --> 00:00:00,600\ntext"u8.ToArray()));
    }

    [Fact]
    public async Task Workbooks_preserve_quoted_fields_and_export_pdf()
    {
        using var pool = Workers.Pool();
        var csv = "name,value\r\n\"Rita, A\",\"line\nbreak\"\r\nβ,=2+2"u8.ToArray();
        var xlsx = await Run(pool, new(Csv, Xlsx), csv);
        var ods = await Run(pool, new(Xlsx, Ods), xlsx);
        var tsv = await Run(pool, new(Ods, Tsv), ods);
        var back = Encoding.UTF8.GetString(await Run(pool, new(Tsv, Csv), tsv));
        Assert.Contains("\"Rita, A\",\"line\nbreak\"", back, StringComparison.Ordinal);
        Assert.Contains("\"β\",\"'=2+2\"", back, StringComparison.Ordinal);
        var pdf = await Run(pool, new(Xlsx, Pdf), xlsx);
        Assert.True(pdf.AsSpan().StartsWith("%PDF-"u8));
    }

    [Fact]
    public async Task Books_and_documents_keep_text_and_escape_markup()
    {
        using var pool = Workers.Pool();
        var doc = await Run(pool, new(Txt, Docx), "first & last\nsecond <script>alert()</script>\n東京"u8.ToArray());
        var book = await Run(pool, new(Docx, Epub), doc);
        var html = Encoding.UTF8.GetString(await Run(pool, new(Epub, Html), book));
        Assert.Contains("東京", html, StringComparison.Ordinal);
        Assert.Contains("&lt;script&gt;", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<script>", html, StringComparison.Ordinal);
        Assert.Contains("Hello", Encoding.UTF8.GetString(await Run(pool, new(Md, Txt), "# Hello **world**"u8.ToArray())), StringComparison.Ordinal);
        Assert.Contains("Hello", Encoding.UTF8.GetString(await Run(pool, new(Rtf, Txt), "{\\rtf1\\ansi Hello}"u8.ToArray())), StringComparison.Ordinal);
        var rtfd = MakeZip(("doc.rtfd/TXT.rtf", "{\\rtf1\\ansi Hello}"));
        Assert.Contains("Hello", Encoding.UTF8.GetString(await Run(pool, new(Rtfd, Txt), rtfd)), StringComparison.Ordinal);
        var plist = "<plist><dict><key>public.utf8-plain-text</key><data>SGVsbG8=</data></dict></plist>"u8.ToArray();
        Assert.Equal("Hello", Encoding.UTF8.GetString(await Run(pool, new(TextClipping, Txt), plist)));
    }

    [Fact]
    public async Task Archives_round_trip_and_reject_unsafe_members_before_extraction()
    {
        using var pool = Workers.Pool();
        var zip = MakeZip(("folder/a.txt", "hello"), ("b", "other"));
        var tar = await Run(pool, new(Zip, Tar), zip);
        var gz = await Run(pool, new(Tar, Gzip), tar);
        var back = await Run(pool, new(Gzip, Zip), gz);
        using var decoded = new ZipArchive(new MemoryStream(back));
        Assert.Equal(2, decoded.Entries.Count);
        using var reader = new StreamReader(decoded.GetEntry("folder/a.txt")!.Open());
        Assert.Equal("hello", await reader.ReadToEndAsync());
        foreach (var name in new[] { "../outside", @"C:\other", "aux.txt", "safe:file", "/abs", @"a\..\b" })
        {
            var denied = await Assert.ThrowsAsync<ConversionException>(() =>
                Run(pool, new(Zip, Unknown, DataTool.Extract), MakeZip((name, "unsafe"))));
            Assert.Equal(ConversionErrorCode.UnsafeArchive, denied.Code);
        }

        Assert.Equal([(byte)Zip], await Run(pool, DataJob.Inspect, zip));
    }
}

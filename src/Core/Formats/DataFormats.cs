using WheelConvt.Core.Conversion;

namespace WheelConvt.Core.Formats;

public enum DataFormat
{
    Unknown, Zip, Tar, Gzip, Rar, Csv, Tsv, Xlsx, Ods, Xls, Pdf, Srt, Vtt, Txt, Md, Docx, Epub, Html, Rtf, Rtfd, TextClipping, Pages, Jpg, Png, Ppt, Pptx,
}

public enum DataTool { Pack, Extract, Shift, PdfCompress, PdfSplit, PdfMerge, PdfExtract, PdfRotate, PdfSecurity }

public sealed class PdfOptions
{
    public string? Pages { get; init; }
    public string? Password { get; init; }
    public int Preset { get; init; }
    public override string ToString() => "PDF options";
}

public sealed record DataPair(DataFormat From, DataFormat To);

public sealed record DataJob(DataFormat From, DataFormat To, DataTool? Tool = null, int ShiftMs = 0, PdfOptions? Options = null)
{
    public static DataJob Inspect { get; } = new(DataFormat.Unknown, DataFormat.Unknown);
}

public interface IDataRunner
{
    Task<byte[]> RunDataAsync(DataJob job, Stream input, CancellationToken ct);
}

public static class DataFormats
{
    public const int MaxInput = 64 * 1024 * 1024;
    public const int MaxOutput = 128 * 1024 * 1024;
    public const int MaxEntries = 512;
    public static IReadOnlyList<int> Shifts { get; } = [1000, -1000, 500, -500, 2000, -2000];
    public static IReadOnlyList<DataPair> Pairs { get; } = Build();
    public static bool Archive(this DataFormat f) => f is DataFormat.Zip or DataFormat.Tar or DataFormat.Gzip or DataFormat.Rar;
    public static bool Subtitle(this DataFormat f) => f is DataFormat.Srt or DataFormat.Vtt;
    public static string Extension(this DataFormat f) => f == DataFormat.Gzip ? "gz" : f.ToString().ToLowerInvariant();
    public static string Label(this DataFormat f) => f.ToString().ToUpperInvariant();
    public static string Label(this DataTool tool) => UserMessages.Text($"Data_{tool}");
    public static int Count(this DataTool tool) => tool switch
    {
        DataTool.Shift => Shifts.Count,
        DataTool.PdfRotate => 3,
        DataTool.PdfSecurity => 2,
        _ => 1,
    };
    public static string Preset(this DataTool tool, int i) => tool == DataTool.Shift
        ? Shifts[i].ToString("+0;-0;0", System.Globalization.CultureInfo.InvariantCulture) + " ms" : tool switch
        {
            DataTool.PdfRotate => $"{(i + 1) * 90}°",
            DataTool.PdfSecurity => UserMessages.Text(i == 0 ? "Data_Protect" : "Data_Unlock"),
            _ => tool.Label(),
        };

    private static List<DataPair> Build()
    {
        var pairs = new List<DataPair>();
        void Add(DataFormat[] sources, DataFormat[] targets)
        {
            pairs.AddRange(from f in sources from t in targets where t != f select new DataPair(f, t));
        }

        Add([DataFormat.Zip, DataFormat.Tar, DataFormat.Gzip, DataFormat.Rar], [DataFormat.Zip, DataFormat.Tar, DataFormat.Gzip]);
        Add([DataFormat.Csv, DataFormat.Tsv, DataFormat.Xlsx, DataFormat.Ods, DataFormat.Xls],
            [DataFormat.Csv, DataFormat.Tsv, DataFormat.Xlsx, DataFormat.Ods, DataFormat.Pdf]);
        Add([DataFormat.Srt, DataFormat.Vtt], [DataFormat.Srt, DataFormat.Vtt, DataFormat.Txt]);
        Add([DataFormat.Txt, DataFormat.Md, DataFormat.Docx, DataFormat.Epub, DataFormat.Rtf, DataFormat.Rtfd, DataFormat.TextClipping, DataFormat.Pages],
            [DataFormat.Txt, DataFormat.Md, DataFormat.Docx, DataFormat.Epub, DataFormat.Html]);
        Add([DataFormat.Pdf], [DataFormat.Txt, DataFormat.Md, DataFormat.Docx, DataFormat.Epub,
            DataFormat.Xlsx, DataFormat.Pptx, DataFormat.Jpg, DataFormat.Png]);
        Add([DataFormat.Ppt, DataFormat.Pptx], [DataFormat.Pdf, DataFormat.Jpg, DataFormat.Png]);
        return pairs;
    }
}

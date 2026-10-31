using System.Text.Json;
using System.Text.Json.Serialization;
using WheelConvt.Core.Conversion;

namespace WheelConvt.Core.Tools;

/// <summary>
/// The last values used in the Custom dialogs, so the next dialog starts there (PHASE2_PLAN.md section 8,
/// T9 decision B). Not user settings: numbers only, never a file name or path. Anything invalid is
/// dropped on load.
/// </summary>
public sealed record RecentToolValues(
    ResizeParameters? Resize,
    CompressParameters? Compress,
    CropAspect? CropAspect,
    PdfPageSize? CombinePageSize)
{
    public static RecentToolValues None { get; } = new(null, null, null, null);

    /// <summary>The same values with anything out of range removed.</summary>
    public RecentToolValues Normalized() => new(
        Resize is { } r && r.Validate() == ToolParameterError.None ? r : null,
        Compress is { } c && c.Validate() == ToolParameterError.None ? c : null,
        CropAspect is { IsValid: true } a ? a : null,
        CombinePageSize is { } p && Enum.IsDefined(p) ? p : null);
}

/// <summary>Loads and saves <see cref="RecentToolValues"/>. A missing, unreadable or invalid file means
/// "no recent values"; writes go to a temp file, then replace.</summary>
public sealed class RecentToolValuesStore(string path)
{
    /// <summary>Larger than any valid file by far; anything bigger isn't ours.</summary>
    public const int MaxFileBytes = 16 * 1024;

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        MaxDepth = 8,
    };

    public static string DefaultPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WheelConvt", "recent-tools.json");

    public string FilePath { get; } = path;

    public RecentToolValues Load()
    {
        try
        {
            var info = new FileInfo(FilePath);
            if (!info.Exists || info.Length > MaxFileBytes)
            {
                return RecentToolValues.None;
            }

            return JsonSerializer.Deserialize<RecentToolValues>(File.ReadAllText(FilePath), Json)?.Normalized() ?? RecentToolValues.None;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return RecentToolValues.None; // only a convenience: a broken file is ignored and replaced on the next save
        }
    }

    /// <summary>Saves; false if the file couldn't be written (the values are only a convenience).</summary>
    public bool Save(RecentToolValues values)
    {
        ArgumentNullException.ThrowIfNull(values);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            var temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(values.Normalized(), Json));
            File.Move(temp, FilePath, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}

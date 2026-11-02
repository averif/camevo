using System.Text.Json;
using System.Text.Json.Serialization;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Interaction;
using WheelConvt.Core.Pipeline;
using WheelConvt.Core.Tools;

namespace WheelConvt.Core.Settings;

/// <summary>
/// Phase 1 settings. Defaults follow SPEC 5.2 and the approved PHASE1_PLAN.md section 8; do not change
/// a default without the owner's OK. Stored as JSON; the output folder lives only in this file and is
/// never logged.
/// </summary>
public sealed record AppSettings
{
    public static AppSettings Default { get; } = new();

    /// <summary>Conversions wheel: Shift (default) or Ctrl. Alt is excluded until it tests clean (decision log).</summary>
    public ModifierKey WheelKey { get; init; } = ModifierKey.Shift;

    /// <summary>File tools wheel: Ctrl by default, and Shift if the Conversions key is Ctrl; never the
    /// same as <see cref="WheelKey"/> (Phase 2 plan section 8, Q4).</summary>
    public ModifierKey ToolsWheelKey { get; init; } = ModifierKey.Ctrl;

    /// <summary>Used when a file is dropped on Compress itself rather than on one of its presets.</summary>
    public CompressLevel CompressDefault { get; init; } = CompressLevel.Smaller;

    /// <summary>Used when files are dropped on Combine itself rather than on one of its presets.</summary>
    public PdfPageSize CombinePageSize { get; init; } = PdfPageSize.ImageSize;

    public OutputLocation OutputLocation { get; init; } = OutputLocation.NextToOriginal;

    public string? OutputFolder { get; init; }

    public ConversionOptions Conversion { get; init; } = ConversionOptions.Default;

    public bool StartWithWindows { get; init; }

    /// <summary>Opens the wheel for the files selected in File Explorer (T10). On, Ctrl+Alt+Space by
    /// default (PHASE2_PLAN.md section 8).</summary>
    public SelectionHotkeySetting SelectionHotkey { get; init; } = SelectionHotkeySetting.Default;

    /// <summary>Opt-in only: debug logs may contain file names.</summary>
    public bool DebugLogging { get; init; }

    /// <summary>Returns a copy with every value forced into its valid range.</summary>
    public AppSettings Normalized()
    {
        var c = Conversion ?? ConversionOptions.Default;
        var location = OutputLocation == OutputLocation.ChosenFolder && string.IsNullOrWhiteSpace(OutputFolder)
            ? OutputLocation.NextToOriginal
            : OutputLocation;
        var wheelKey = WheelKey is ModifierKey.Shift or ModifierKey.Ctrl ? WheelKey : ModifierKey.Shift;
        var toolsKey = ToolsWheelKey is ModifierKey.Shift or ModifierKey.Ctrl && ToolsWheelKey != wheelKey
            ? ToolsWheelKey
            : wheelKey == ModifierKey.Ctrl ? ModifierKey.Shift : ModifierKey.Ctrl;
        var hotkey = SelectionHotkey ?? SelectionHotkeySetting.Default;
        return this with
        {
            SelectionHotkey = hotkey.Keys.Validate() == HotkeyError.None ? hotkey : hotkey with { Keys = Hotkey.Default },
            WheelKey = wheelKey,
            ToolsWheelKey = toolsKey,
            CompressDefault = Enum.IsDefined(CompressDefault) ? CompressDefault : CompressLevel.Smaller,
            CombinePageSize = Enum.IsDefined(CombinePageSize) ? CombinePageSize : PdfPageSize.ImageSize,
            OutputLocation = Enum.IsDefined(location) ? location : OutputLocation.NextToOriginal,
            OutputFolder = string.IsNullOrWhiteSpace(OutputFolder) ? null : OutputFolder,
            Conversion = c with
            {
                JpegQuality = Math.Clamp(c.JpegQuality, 1, 100),
                WebPQuality = Math.Clamp(c.WebPQuality, 1, 100),
                AvifQuality = Math.Clamp(c.AvifQuality, 1, 100),
                AvifSpeed = Enum.IsDefined(c.AvifSpeed) ? c.AvifSpeed : AvifSpeed.Balanced,
                PngCompressionLevel = Math.Clamp(c.PngCompressionLevel, 0, 9),
                TiffCompression = Enum.IsDefined(c.TiffCompression) ? c.TiffCompression : TiffCompression.Lzw,
                PdfImageMode = Enum.IsDefined(c.PdfImageMode) ? c.PdfImageMode : PdfImageMode.Lossless,
                ColorHandling = Enum.IsDefined(c.ColorHandling) ? c.ColorHandling : ColorHandling.ConvertToSrgb,
                SvgLongSide = Math.Clamp(c.SvgLongSide, 256, 16384),

                // Safety limits are not user settings: always the built-in values.
                Limits = ConversionLimits.Default,
            },
        };
    }
}

public enum SettingsLoadResult
{
    Loaded,
    Missing,

    /// <summary>The file was unreadable or invalid; defaults are used and the file is kept aside.</summary>
    ResetToDefaults,
}

/// <summary>Loads and saves <see cref="AppSettings"/>. Writes go to a temp file, then replace.</summary>
public sealed class SettingsStore(string path)
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        MaxDepth = 16,
    };

    public static string DefaultPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WheelConvt", "settings.json");

    public string FilePath { get; } = path;

    public (AppSettings Settings, SettingsLoadResult Result) Load()
    {
        if (!File.Exists(FilePath))
        {
            return (AppSettings.Default, SettingsLoadResult.Missing);
        }

        try
        {
            var info = new FileInfo(FilePath);
            if (info.Length > 1024 * 1024)
            {
                throw new JsonException("Settings file is too large.");
            }

            var loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Json) ?? throw new JsonException("Empty settings.");
            return (loaded.Normalized(), SettingsLoadResult.Loaded);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            // Keep the broken file for inspection, start from defaults.
            try
            {
                File.Move(FilePath, FilePath + ".broken", overwrite: true);
            }
            catch (IOException)
            {
                // The defaults are used either way; the broken file just stays in place.
            }

            return (AppSettings.Default, SettingsLoadResult.ResetToDefaults);
        }
    }

    public void Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        var temp = FilePath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(settings.Normalized(), Json));
        File.Move(temp, FilePath, overwrite: true);
    }
}

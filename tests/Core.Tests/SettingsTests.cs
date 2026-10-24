using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Interaction;
using WheelConvt.Core.Pipeline;
using WheelConvt.Core.Settings;
using WheelConvt.Core.Wheel;

namespace WheelConvt.Core.Tests;

public sealed class SettingsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wcvt-settings", Guid.NewGuid().ToString("N"));

    public SettingsTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void Defaults_match_spec_and_approved_plan()
    {
        var s = AppSettings.Default;
        Assert.Equal(ModifierKey.Shift, s.WheelKey);
        Assert.Equal(OutputLocation.NextToOriginal, s.OutputLocation);
        Assert.False(s.StartWithWindows);
        Assert.False(s.DebugLogging);
        var c = s.Conversion;
        Assert.Equal(90, c.JpegQuality);
        Assert.Equal(85, c.WebPQuality);
        Assert.False(c.WebPLossless);
        Assert.Equal(60, c.AvifQuality);
        Assert.Equal(AvifSpeed.Balanced, c.AvifSpeed);
        Assert.Equal(6, c.PngCompressionLevel);
        Assert.Equal(TiffCompression.Lzw, c.TiffCompression);
        Assert.Equal(PdfImageMode.Lossless, c.PdfImageMode);
        Assert.True(c.KeepMetadata);
        Assert.True(c.RemoveLocation);
        Assert.Equal(ColorHandling.ConvertToSrgb, c.ColorHandling);
        Assert.Equal(RgbColor.White, c.JpegBackground);
        Assert.Equal(2048, c.SvgLongSide);
    }

    [Fact]
    public void Round_trips_through_json()
    {
        var store = new SettingsStore(Path.Combine(_dir, "s.json"));
        var custom = AppSettings.Default with
        {
            WheelKey = ModifierKey.Ctrl,
            ToolsWheelKey = ModifierKey.Shift, // Phase 2: the two wheel keys always differ
            CompressDefault = WheelConvt.Core.Tools.CompressLevel.Smallest,
            CombinePageSize = WheelConvt.Core.Tools.PdfPageSize.A4,
            OutputLocation = OutputLocation.ChosenFolder,
            OutputFolder = @"D:\Converted",
            Conversion = ConversionOptions.Default with { JpegQuality = 70, RemoveLocation = false, JpegBackground = new RgbColor(10, 20, 30) },
        };
        store.Save(custom);
        var (loaded, result) = store.Load();
        Assert.Equal(SettingsLoadResult.Loaded, result);
        Assert.Equal(custom, loaded);
        Assert.False(File.Exists(store.FilePath + ".tmp"));
    }

    [Fact]
    public void Missing_file_gives_defaults()
    {
        var (s, r) = new SettingsStore(Path.Combine(_dir, "none.json")).Load();
        Assert.Equal(SettingsLoadResult.Missing, r);
        Assert.Equal(AppSettings.Default, s);
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("null")]
    [InlineData("""{"WheelKey":"Banana"}""")]
    public void Broken_file_resets_to_defaults_and_is_kept_aside(string content)
    {
        var path = Path.Combine(_dir, "b.json");
        File.WriteAllText(path, content);
        var (s, r) = new SettingsStore(path).Load();
        Assert.Equal(SettingsLoadResult.ResetToDefaults, r);
        Assert.Equal(AppSettings.Default, s);
        Assert.True(File.Exists(path + ".broken"));
    }

    [Fact]
    public void Out_of_range_values_are_clamped_and_limits_cannot_be_overridden()
    {
        var path = Path.Combine(_dir, "c.json");
        File.WriteAllText(path, """
            {"WheelKey":"Alt","OutputLocation":"ChosenFolder","OutputFolder":"",
             "Conversion":{"JpegQuality":500,"WebPQuality":-3,"PngCompressionLevel":42,"SvgLongSide":99999999,
               "Limits":{"MaxSide":999999999,"MaxPixels":999999999999}}}
            """);
        var (s, _) = new SettingsStore(path).Load();
        Assert.Equal(ModifierKey.Shift, s.WheelKey);                // Alt is not offered
        Assert.Equal(OutputLocation.NextToOriginal, s.OutputLocation); // no folder → next to original
        Assert.Equal(100, s.Conversion.JpegQuality);
        Assert.Equal(1, s.Conversion.WebPQuality);
        Assert.Equal(9, s.Conversion.PngCompressionLevel);
        Assert.Equal(16384, s.Conversion.SvgLongSide);
        Assert.Equal(ConversionLimits.Default, s.Conversion.Limits);
    }
}

public sealed class SelectionInspectorTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wcvt-inspect", Guid.NewGuid().ToString("N"));

    public SelectionInspectorTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public async Task Detects_files_folders_and_missing_paths()
    {
        var png = Path.Combine(_dir, "really-a-png.jpg");
        File.WriteAllBytes(png, [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13]);
        var folder = Path.Combine(_dir, "folder");
        Directory.CreateDirectory(folder);
        var missing = Path.Combine(_dir, "gone.png");

        var result = await SelectionInspector.InspectAsync([png, folder, missing], CancellationToken.None);
        Assert.Equal(ImageFormat.Png, result[0].Detection.Format);
        Assert.True(result[1].IsDirectory);
        Assert.Equal(DetectionOutcome.Unrecognized, result[2].Detection.Outcome);
    }
}

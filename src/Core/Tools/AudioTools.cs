using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Output;

namespace WheelConvt.Core.Tools;

public enum AudioTool
{
    Trim,
    Compress,
    Merge,
    Normalize,
}

public enum AudioPreset
{
    First15, First30, First60,
    Kbps128, Kbps96, Kbps64,
    Order,
    Lufs16, Lufs14, Lufs23,
}

public sealed record AudioEdit(AudioTool Tool, AudioPreset Preset)
{
    public AudioFormat Output => Tool == AudioTool.Compress ? AudioFormat.Mp3 : AudioFormat.Flac;

    public void Validate()
    {
        if (!AudioTools.All.Any(d => d.Tool == Tool && d.Presets.Contains(Preset)))
        {
            throw new ConversionException(ConversionErrorCode.InvalidToolSettings);
        }
    }
}

public sealed record AudioToolDeclaration(AudioTool Tool, IReadOnlyList<AudioPreset> Presets)
{
    public string Label => UserMessages.Text($"Tool_{Tool}");
    public string PresetLabel(int index) => UserMessages.Text($"Audio_{Presets[index]}");
}

public static class AudioTools
{
    public static IReadOnlyList<AudioToolDeclaration> All { get; } =
    [
        new(AudioTool.Trim, [AudioPreset.First15, AudioPreset.First30, AudioPreset.First60]),
        new(AudioTool.Compress, [AudioPreset.Kbps128, AudioPreset.Kbps96, AudioPreset.Kbps64]),
        new(AudioTool.Merge, [AudioPreset.Order]),
        new(AudioTool.Normalize, [AudioPreset.Lufs16, AudioPreset.Lufs14, AudioPreset.Lufs23]),
    ];
}

public interface IAudioEditor
{
    Task<ConversionOutcome> EditAsync(FileStream source, ISafeOutputFile destination, AudioEdit edit,
        IProgress<ConversionProgress> progress, CancellationToken cancellationToken);
}

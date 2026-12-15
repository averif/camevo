using WheelConvt.Core.Conversion;
using WheelConvt.Core.Output;

namespace WheelConvt.Core.Tools;

public enum VideoTool
{
    Compress,
    Trim,
    Crop,
    Resize,
    RemoveAudio,
    ExtractFrame,
    Merge,
}

public enum VideoPreset
{
    Smaller, Smallest,
    First5, First15, First30,
    Square, Landscape, Portrait,
    Half, Quarter, ThreeQuarters,
    Mute,
    Start, Second1, Second5,
    Order,
}

public sealed record VideoEdit(VideoTool Tool, VideoPreset Preset)
{
    public bool IsFrame => Tool == VideoTool.ExtractFrame;

    public void Validate()
    {
        if (!VideoTools.All.Any(d => d.Tool == Tool && d.Presets.Contains(Preset)))
        {
            throw new ConversionException(ConversionErrorCode.InvalidToolSettings);
        }
    }
}

public sealed record VideoToolDeclaration(VideoTool Tool, IReadOnlyList<VideoPreset> Presets)
{
    public string Label => UserMessages.Text($"Tool_{Tool}");
    public string PresetLabel(int index) => UserMessages.Text($"Video_{Presets[index]}");
}

public static class VideoTools
{
    // Each input opens a separate decoder in the same memory-limited job.
    public const int MaxMergeClips = 16;

    public static IReadOnlyList<VideoToolDeclaration> All { get; } =
    [
        new(VideoTool.Compress, [VideoPreset.Smaller, VideoPreset.Smallest]),
        new(VideoTool.Trim, [VideoPreset.First5, VideoPreset.First15, VideoPreset.First30]),
        new(VideoTool.Crop, [VideoPreset.Square, VideoPreset.Landscape, VideoPreset.Portrait]),
        new(VideoTool.Resize, [VideoPreset.Half, VideoPreset.Quarter, VideoPreset.ThreeQuarters]),
        new(VideoTool.RemoveAudio, [VideoPreset.Mute]),
        new(VideoTool.ExtractFrame, [VideoPreset.Start, VideoPreset.Second1, VideoPreset.Second5]),
        new(VideoTool.Merge, [VideoPreset.Order]),
    ];
}

public interface IMediaMerger
{
    Task MergeAsync(IReadOnlyList<FileStream> sources, ISafeOutputFile destination, IProgress<int> inspected,
        CancellationToken cancellationToken);
}

public interface IVideoEditor
{
    Task<ConversionOutcome> EditAsync(FileStream source, ISafeOutputFile destination, VideoEdit edit,
        IProgress<ConversionProgress> progress, CancellationToken cancellationToken);
}

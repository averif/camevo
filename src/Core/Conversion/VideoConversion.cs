using WheelConvt.Core.Formats;
using WheelConvt.Core.Output;

namespace WheelConvt.Core.Conversion;

public enum VideoFormat
{
    Mp4,
    Mov,
    Mkv,
    WebM,
    Gif,
}

public sealed record VideoRequest(FileStream Input, VideoFormat Target, ISafeOutputFile Output);
public sealed record VideoPair(MediaHeader From, VideoFormat To);
public sealed record VideoTracks(int Video, int? Audio);

public static class VideoConversion
{
    public static IReadOnlyList<VideoPair> Pairs { get; } = BuildPairs().ToList().AsReadOnly();

    public static MediaHeader Header(this VideoFormat format) => format switch
    {
        VideoFormat.Mp4 => MediaHeader.Mp4,
        VideoFormat.Mov => MediaHeader.QuickTime,
        VideoFormat.Mkv => MediaHeader.Matroska,
        VideoFormat.WebM => MediaHeader.WebM,
        VideoFormat.Gif => MediaHeader.Gif,
        _ => throw new ConversionException(ConversionErrorCode.UnsupportedFormat),
    };

    private static IEnumerable<VideoPair> BuildPairs()
    {
        var targets = Enum.GetValues<VideoFormat>();
        foreach (var from in targets.Select(t => t.Header()).Append(MediaHeader.Avi).Append(MediaHeader.Asf))
        {
            foreach (var target in targets.Where(t => t.Header() != from))
            {
                yield return new VideoPair(from, target);
            }
        }
    }

    public static VideoTracks SelectTracks(MediaHeader header, MediaInfo info, VideoFormat target)
    {
        if (!Pairs.Contains(new VideoPair(header, target)))
        {
            throw new ConversionException(ConversionErrorCode.UnsupportedFormat);
        }

        var video = info.Streams.FirstOrDefault(s => s.Kind == MediaStreamKind.Video)
            ?? throw new ConversionException(ConversionErrorCode.UnsupportedFormat);
        var audio = info.Streams.FirstOrDefault(s => s.Kind == MediaStreamKind.Audio);
        return new VideoTracks(video.Index, target == VideoFormat.Gif ? null : audio?.Index);
    }
}

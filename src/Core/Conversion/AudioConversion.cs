using WheelConvt.Core.Formats;
using WheelConvt.Core.Output;

namespace WheelConvt.Core.Conversion;

public sealed record AudioRequest(FileStream Input, AudioFormat Target, ISafeOutputFile Output);
public sealed record AudioSource(MediaHeader Header, bool HasVideo, int StreamIndex);
public sealed record AudioPair(MediaHeader From, AudioFormat To, bool HasVideo);

/// <summary>Local engine capabilities. ASF can contain WMA audio alone or a video with audio.</summary>
public static class AudioConversion
{
    public static IReadOnlyList<AudioPair> Pairs { get; } = BuildPairs().ToList().AsReadOnly();

    private static IEnumerable<AudioPair> BuildPairs()
    {
        var targets = Enum.GetValues<AudioFormat>();
        foreach (var from in targets.Select(t => t.Header()).Append(MediaHeader.Asf))
        {
            foreach (var to in targets.Where(t => t.Header() != from))
            {
                yield return new AudioPair(from, to, false);
            }
        }

        foreach (var video in new[] { MediaHeader.Mp4, MediaHeader.QuickTime, MediaHeader.Matroska, MediaHeader.WebM, MediaHeader.Avi, MediaHeader.Asf })
        {
            yield return new AudioPair(video, AudioFormat.Mp3, true);
        }
    }

    /// <summary>Resolve ambiguous containers using the first audio stream, excluding attached pictures.</summary>
    public static AudioSource Resolve(MediaHeader header, MediaInfo info)
    {
        var audio = info.Streams.FirstOrDefault(s => s.Kind == MediaStreamKind.Audio)
            ?? throw new ConversionException(ConversionErrorCode.UnsupportedFormat);
        if (!info.HasVideo)
        {
            header = header switch
            {
                MediaHeader.Id3 when audio.Codec == "mp3" => MediaHeader.Mp3,
                MediaHeader.Id3 when audio.Codec == "flac" => MediaHeader.Flac,
                MediaHeader.Mp4 when audio.Codec is "aac" or "alac" => MediaHeader.M4A,
                MediaHeader.Ogg when audio.Codec == "opus" => MediaHeader.Opus,
                MediaHeader.Asf when !audio.Codec.StartsWith("wma", StringComparison.Ordinal) =>
                    throw new ConversionException(ConversionErrorCode.UnsupportedFormat),
                _ => header,
            };
        }

        if (!Pairs.Any(p => p.From == header && p.HasVideo == info.HasVideo))
        {
            throw new ConversionException(ConversionErrorCode.UnsupportedFormat);
        }

        return new AudioSource(header, info.HasVideo, audio.Index);
    }

    public static int SelectStream(MediaHeader header, MediaInfo info, AudioFormat target)
    {
        var source = Resolve(header, info);
        if (!Pairs.Contains(new AudioPair(source.Header, target, source.HasVideo)))
        {
            throw new ConversionException(ConversionErrorCode.UnsupportedFormat);
        }

        return source.StreamIndex;
    }
}

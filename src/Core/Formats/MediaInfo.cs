using System.Text.Json;
using WheelConvt.Core.Conversion;

namespace WheelConvt.Core.Formats;

public enum MediaStreamKind
{
    Audio,
    Video,
}

public sealed record MediaStreamInfo(int Index, MediaStreamKind Kind, string Codec, int Width, int Height)
{
    public bool SwapsAxes { get; init; }

    public (int Width, int Height) DisplaySize => SwapsAxes ? (Height, Width) : (Width, Height);
}

/// <summary>Stream facts from a probe. Container tags and filenames never cross this boundary.</summary>
public sealed class MediaInfo
{
    public const int MaxStreams = 32;
    public const int MaxReportBytes = 64 * 1024;

    private MediaInfo(List<MediaStreamInfo> streams) => Streams = streams.AsReadOnly();

    public IReadOnlyList<MediaStreamInfo> Streams { get; }

    public double? DurationSeconds { get; private init; }

    public bool HasAudio => Streams.Any(s => s.Kind == MediaStreamKind.Audio);

    public bool HasVideo => Streams.Any(s => s.Kind == MediaStreamKind.Video);

    // A quarter turn changes the canvas shape. FFmpeg handles the actual pixel rotation.
    private static bool SwapsAxes(JsonElement stream)
    {
        if (stream.TryGetProperty("side_data_list", out var data))
        {
            foreach (var item in data.EnumerateArray())
            {
                if (item.TryGetProperty("rotation", out var rotation))
                {
                    return rotation.GetInt32() % 180 is 90 or -90;
                }
            }
        }

        return false;
    }

    public static MediaInfo Parse(ReadOnlyMemory<byte> report)
    {
        if (report.Length > MaxReportBytes)
        {
            throw new ConversionException(ConversionErrorCode.TooLarge);
        }

        try
        {
            using var document = JsonDocument.Parse(report, new JsonDocumentOptions { MaxDepth = 8, AllowDuplicateProperties = false });
            var entries = document.RootElement.GetProperty("streams");
            if (entries.GetArrayLength() > MaxStreams)
            {
                throw new ConversionException(ConversionErrorCode.TooLarge);
            }

            var indexes = new HashSet<int>();
            var streams = new List<MediaStreamInfo>();
            foreach (var entry in entries.EnumerateArray())
            {
                var index = entry.GetProperty("index").GetInt32();
                if (index is < 0 or >= MaxStreams || !indexes.Add(index))
                {
                    throw new ConversionException(ConversionErrorCode.Corrupt);
                }

                var type = entry.GetProperty("codec_type").GetString();
                if (type is "subtitle" or "data" or "attachment" or "unknown")
                {
                    continue;
                }

                if (type is not ("audio" or "video"))
                {
                    throw new ConversionException(ConversionErrorCode.Corrupt);
                }

                if (type == "video")
                {
                    var cover = entry.GetProperty("disposition").GetProperty("attached_pic").GetInt32();
                    if (cover == 1)
                    {
                        continue;
                    }

                    if (cover != 0)
                    {
                        throw new ConversionException(ConversionErrorCode.Corrupt);
                    }
                }

                var codec = entry.GetProperty("codec_name").GetString();
                if (codec is null or "unknown" || codec.Length is 0 or > 64 || codec.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '_'))
                {
                    throw new ConversionException(ConversionErrorCode.UnsupportedFormat);
                }

                if (type == "audio")
                {
                    streams.Add(new(index, MediaStreamKind.Audio, codec, 0, 0));
                    continue;
                }

                var width = entry.GetProperty("width").GetInt32();
                var height = entry.GetProperty("height").GetInt32();
                if (width <= 0 || height <= 0)
                {
                    throw new ConversionException(ConversionErrorCode.Corrupt);
                }

                var limits = ConversionLimits.Default;
                if (width > limits.MaxSide || height > limits.MaxSide || (long)width * height > limits.MaxPixels)
                {
                    throw new ConversionException(ConversionErrorCode.TooLarge);
                }

                streams.Add(new(index, MediaStreamKind.Video, codec, width, height) { SwapsAxes = SwapsAxes(entry) });
            }

            if (streams.Count == 0)
            {
                throw new ConversionException(ConversionErrorCode.UnsupportedFormat);
            }

            double? duration = null;
            if (document.RootElement.TryGetProperty("format", out var format) && format.TryGetProperty("duration", out var value)
                && double.TryParse(value.GetString(), System.Globalization.CultureInfo.InvariantCulture, out var seconds)
                && double.IsFinite(seconds) && seconds > 0)
            {
                duration = seconds;
            }

            return new MediaInfo(streams) { DurationSeconds = duration };
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            // JSON exceptions can include untrusted field values.
            throw new ConversionException(ConversionErrorCode.Corrupt);
        }
    }
}

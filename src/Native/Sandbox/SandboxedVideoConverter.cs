using System.Globalization;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Output;
using WheelConvt.Core.Pipeline;
using WheelConvt.Native.Files;

namespace WheelConvt.Native.Sandbox;

/// <summary>Local video conversions using the same locked input and pending output as audio.</summary>
public sealed class SandboxedVideoConverter : IConverter<VideoPair, VideoRequest>
{
    private readonly SandboxedMediaEncoder _encoder;

    internal SandboxedVideoConverter(string directory, IAllowanceGate gate) =>
        _encoder = new SandboxedMediaEncoder(directory, gate, "WheelConvt.Video");

    public string Id => "video";

    public IReadOnlyList<VideoPair> Pairs => VideoConversion.Pairs;

    public async Task<string> ConvertFileAsync(string path, VideoFormat target, IProgress<ConversionProgress> progress,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath)!;
        await using var source = SourceFile.OpenRead(fullPath);
        using var output = SafeOutputFile.Create(directory);
        await ConvertAsync(new VideoRequest(source, target, output), progress, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return output.Commit(OutputNamer.Candidates(fullPath, directory, target));
    }

    public Task<ConversionOutcome> ConvertAsync(VideoRequest request, IProgress<ConversionProgress> progress,
        CancellationToken cancellationToken) =>
        _encoder.EncodeAsync(request.Input, request.Output, request.Target.Header(),
            (from, info) => Arguments(from, info, request.Target), progress, cancellationToken);

    private static string[] Arguments(MediaHeader from, MediaInfo info, VideoFormat target)
    {
        var tracks = VideoConversion.SelectTracks(from, info, target);
        string[] video = ["-map", "0:" + tracks.Video.ToString(CultureInfo.InvariantCulture)];
        if (target == VideoFormat.Gif)
        {
            // Compute palettes per frame so the filter never buffers the whole movie.
            return [.. video, "-an", "-vf", "split[a][b];[a]palettegen=stats_mode=single[p];[b][p]paletteuse=new=1",
                "-c:v", "gif", "-loop", "0", "-f", "gif"];
        }

        string[] audio = tracks.Audio is int index
            ? ["-map", "0:" + index.ToString(CultureInfo.InvariantCulture), "-c:a", target == VideoFormat.WebM ? "libopus" : "aac", "-b:a", "160k", "-ar", "48000"]
            : ["-an"];
        var frame = info.Streams.Single(s => s.Index == tracks.Video);
        var bitrate = Math.Clamp(4L * frame.Width * frame.Height, 256000, 32000000).ToString(CultureInfo.InvariantCulture);
        string[] codec = target == VideoFormat.WebM
            ? ["-c:v", "libvpx-vp9", "-crf", "30", "-b:v", "0", "-cpu-used", "4", "-row-mt", "1"]
            : ["-c:v", "libopenh264", "-b:v", bitrate];
        var muxer = target switch
        {
            VideoFormat.Mp4 => "mp4",
            VideoFormat.Mov => "mov",
            VideoFormat.Mkv => "matroska",
            VideoFormat.WebM => "webm",
            _ => throw new ConversionException(ConversionErrorCode.UnsupportedFormat),
        };
        return [.. video, .. audio, "-vf", "pad=ceil(iw/2)*2:ceil(ih/2)*2", "-pix_fmt", "yuv420p",
            .. codec, "-threads:v", "4", "-f", muxer];
    }
}

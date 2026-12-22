using System.Globalization;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Output;
using WheelConvt.Core.Pipeline;
using WheelConvt.Core.Tools;
using WheelConvt.Native.Files;

namespace WheelConvt.Native.Sandbox;

/// <summary>Local video conversions using the same locked input and pending output as audio.</summary>
public sealed class SandboxedVideoConverter : IConverter<VideoPair, VideoRequest>, IVideoEditor, IMediaMerger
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

    public async Task<ConversionOutcome> EditAsync(FileStream source, ISafeOutputFile destination, VideoEdit edit,
        IProgress<ConversionProgress> progress, CancellationToken cancellationToken)
    {
        edit.Validate();
        if (edit.Tool == VideoTool.Merge)
        {
            throw new ConversionException(ConversionErrorCode.InvalidToolSettings);
        }

        var result = await _encoder.EncodeAsync(source, destination, edit.IsFrame ? null : MediaHeader.Mp4,
            (from, info) => Arguments(from, info, VideoFormat.Mp4, edit), progress, cancellationToken).ConfigureAwait(false);
        return edit.Tool == VideoTool.Compress && destination.Stream.Length >= source.Length
            ? new ConversionOutcome([], ToolSkip.NotSmaller)
            : result;
    }

    public Task MergeAsync(IReadOnlyList<FileStream> sources, ISafeOutputFile destination, IProgress<int> inspected,
        CancellationToken cancellationToken)
    {
        if (sources.Count is < 2 or > VideoTools.MaxMergeClips)
        {
            throw new ConversionException(ConversionErrorCode.InvalidToolSettings);
        }

        return _encoder.EncodeManyAsync(sources, destination, MediaHeader.Mp4, MergeArguments,
            new Progress<ConversionProgress>(), inspected, cancellationToken);
    }

    private static string[] MergeArguments(IReadOnlyList<(MediaHeader Header, MediaInfo Info)> sources)
    {
        if (sources.Any(s => !s.Info.HasVideo || !VideoConversion.Pairs.Any(p => p.From == s.Header)))
        {
            throw new ConversionException(ConversionErrorCode.UnsupportedFormat);
        }

        var first = sources[0].Info.Streams.First(s => s.Kind == MediaStreamKind.Video).DisplaySize;
        var ratio = Math.Min(1, 1920.0 / Math.Max(first.Width, first.Height));
        var width = Math.Max(2, (int)(first.Width * ratio) / 2 * 2);
        var height = Math.Max(2, (int)(first.Height * ratio) / 2 * 2);
        var sound = sources.Any(s => s.Info.HasAudio);
        var filters = new List<string>();
        var labels = new List<string>();
        for (var i = 0; i < sources.Count; i++)
        {
            var streams = sources[i].Info.Streams;
            var video = streams.First(s => s.Kind == MediaStreamKind.Video);
            var audio = streams.FirstOrDefault(s => s.Kind == MediaStreamKind.Audio);
            // FFmpeg already subtracts the input's common start time. Fill a late track
            // to time zero with the first frame or silence so concat keeps the A/V offset.
            filters.Add(FormattableString.Invariant($"[{i}:{video.Index}]scale={width}:{height}:force_original_aspect_ratio=decrease:force_divisible_by=2:reset_sar=1,pad={width}:{height}:(ow-iw)/2:(oh-ih)/2,format=yuv420p,fps=30:start_time=0[v{i}]"));
            labels.Add(FormattableString.Invariant($"[v{i}]"));
            if (sound)
            {
                // concat pads short audio to each video boundary. apad covers a silent final clip.
                filters.Add(audio is null
                    ? FormattableString.Invariant($"anullsrc=r=48000:cl=stereo:d=0.01[a{i}]")
                    : FormattableString.Invariant($"[{i}:{audio.Index}]aresample=48000:first_pts=0,aformat=channel_layouts=stereo[a{i}]"));
                labels.Add(FormattableString.Invariant($"[a{i}]"));
            }
        }

        filters.Add(string.Concat(labels) + FormattableString.Invariant($"concat=n={sources.Count}:v=1:a={(sound ? 1 : 0)}[out]") + (sound ? "[sound];[sound]apad[audio]" : ""));
        string[] audioArgs = sound ? ["-map", "[audio]", "-c:a", "aac", "-b:a", "160k", "-shortest"] : ["-an"];
        var bitrate = Math.Clamp(4L * width * height, 256000, 12000000).ToString(CultureInfo.InvariantCulture);
        return ["-filter_complex_threads", "2", "-filter_complex", string.Join(";", filters), "-map", "[out]", .. audioArgs,
            "-c:v", "libopenh264", "-threads:v", "4", "-b:v", bitrate, "-f", "mp4"];
    }

    private static string[] Arguments(MediaHeader from, MediaInfo info, VideoFormat target, VideoEdit? edit = null)
    {
        var tracks = edit is null ? VideoConversion.SelectTracks(from, info, target) : EditTracks(from, info, edit);
        string[] video = ["-map", "0:" + tracks.Video.ToString(CultureInfo.InvariantCulture)];
        if (edit is { IsFrame: true })
        {
            var time = edit.Preset switch { VideoPreset.Second1 => "1", VideoPreset.Second5 => "5", _ => "0" };
            return [.. video, "-an", "-ss", time, "-frames:v", "1", "-c:v", "png", "-f", "image2pipe"];
        }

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
        string[] duration = edit?.Tool == VideoTool.Trim
            ? ["-t", edit.Preset switch { VideoPreset.First15 => "15", VideoPreset.First30 => "30", _ => "5" }]
            : [];
        if (edit?.Tool == VideoTool.Compress)
        {
            bitrate = edit.Preset == VideoPreset.Smallest ? "600000" : "1500000";
        }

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
        return [.. video, .. audio, .. duration, "-vf", Filter(edit?.Preset), "-pix_fmt", "yuv420p",
            .. codec, "-threads:v", "4", "-f", muxer];
    }

    private static VideoTracks EditTracks(MediaHeader from, MediaInfo info, VideoEdit edit)
    {
        if (!VideoConversion.Pairs.Any(p => p.From == from) || !info.HasVideo || (edit.Tool == VideoTool.RemoveAudio && !info.HasAudio))
        {
            throw new ConversionException(ConversionErrorCode.UnsupportedFormat);
        }

        var video = info.Streams.First(s => s.Kind == MediaStreamKind.Video);
        var audio = info.Streams.FirstOrDefault(s => s.Kind == MediaStreamKind.Audio);
        return new VideoTracks(video.Index, edit.Tool == VideoTool.RemoveAudio ? null : audio?.Index);
    }

    private static string Filter(VideoPreset? preset)
    {
        // Only fixed expressions reach FFmpeg. Preserve aspect ratio and use even H.264 dimensions.
        var filter = preset switch
        {
            VideoPreset.Smaller => "scale='min(iw,1280)':'min(ih,1280)':force_original_aspect_ratio=decrease:force_divisible_by=2,",
            VideoPreset.Smallest => "scale='min(iw,854)':'min(ih,854)':force_original_aspect_ratio=decrease:force_divisible_by=2,",
            VideoPreset.Square => "crop='min(iw,ih)':'min(iw,ih)',",
            VideoPreset.Landscape => "crop='min(iw,ih*16/9)':'min(ih,iw*9/16)',",
            VideoPreset.Portrait => "crop='min(iw,ih*9/16)':'min(ih,iw*16/9)',",
            VideoPreset.Half => "scale='max(2,trunc(iw/4)*2)':'max(2,trunc(ih/4)*2)',",
            VideoPreset.Quarter => "scale='max(2,trunc(iw/8)*2)':'max(2,trunc(ih/8)*2)',",
            VideoPreset.ThreeQuarters => "scale='max(2,trunc(iw*3/8)*2)':'max(2,trunc(ih*3/8)*2)',",
            _ => "",
        };
        return filter + "pad=ceil(iw/2)*2:ceil(ih/2)*2";
    }
}

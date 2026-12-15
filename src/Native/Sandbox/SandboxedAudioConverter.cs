using System.Globalization;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Output;
using WheelConvt.Core.Pipeline;
using WheelConvt.Core.Tools;
using WheelConvt.Native.Files;

namespace WheelConvt.Native.Sandbox;

/// <summary>Local audio engine. Each probe and encode runs in its own single-process job.</summary>
public sealed class SandboxedAudioConverter : IConverter<AudioPair, AudioRequest>, IAudioEditor, IMediaMerger
{
    private readonly SandboxedMediaEncoder _encoder;

    public SandboxedAudioConverter(string directory, IAllowanceGate gate) =>
        _encoder = new SandboxedMediaEncoder(directory, gate, "WheelConvt.Audio");

    public SandboxedMediaProbe Probe => _encoder.Probe;

    public string Id => "audio";

    public IReadOnlyList<AudioPair> Pairs => AudioConversion.Pairs;

    public async Task<string> ConvertFileAsync(string path, AudioFormat target, IProgress<ConversionProgress> progress,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath)!;
        await using var source = SourceFile.OpenRead(fullPath);
        using var output = SafeOutputFile.Create(directory);
        await ConvertAsync(new AudioRequest(source, target, output), progress, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return output.Commit(OutputNamer.Candidates(fullPath, directory, target));
    }

    public Task<ConversionOutcome> ConvertAsync(AudioRequest request, IProgress<ConversionProgress> progress,
        CancellationToken cancellationToken) =>
        _encoder.EncodeAsync(request.Input, request.Output, request.Target.Header(),
            (from, info) => Arguments(AudioConversion.SelectStream(from, info, request.Target), request.Target),
            progress, cancellationToken);

    public async Task<ConversionOutcome> EditAsync(FileStream source, ISafeOutputFile destination, AudioEdit edit,
        IProgress<ConversionProgress> progress, CancellationToken cancellationToken)
    {
        edit.Validate();
        if (edit.Tool == AudioTool.Merge)
        {
            throw new ConversionException(ConversionErrorCode.InvalidToolSettings);
        }

        var result = await _encoder.EncodeAsync(source, destination, edit.Output.Header(),
            (from, info) => EditArguments(AudioIndex(from, info), edit), progress, cancellationToken).ConfigureAwait(false);
        return edit.Tool == AudioTool.Compress && destination.Stream.Length >= source.Length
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

        return _encoder.EncodeManyAsync(sources, destination, MediaHeader.Flac, MergeArguments,
            new Progress<ConversionProgress>(), inspected, cancellationToken);
    }

    private static int AudioIndex(MediaHeader header, MediaInfo info)
    {
        var source = AudioConversion.Resolve(header, info);
        return source.HasVideo ? throw new ConversionException(ConversionErrorCode.UnsupportedFormat) : source.StreamIndex;
    }

    private static string[] EditArguments(int index, AudioEdit edit)
    {
        string[] options = edit.Preset switch
        {
            AudioPreset.First15 => ["-t", "15"],
            AudioPreset.First30 => ["-t", "30"],
            AudioPreset.First60 => ["-t", "60"],
            AudioPreset.Kbps128 => ["-b:a", "128k"],
            AudioPreset.Kbps96 => ["-b:a", "96k"],
            AudioPreset.Kbps64 => ["-b:a", "64k"],
            AudioPreset.Lufs16 => ["-af", "loudnorm=I=-16:TP=-1.5:LRA=11", "-ar", "48000"],
            AudioPreset.Lufs14 => ["-af", "loudnorm=I=-14:TP=-1.5:LRA=11", "-ar", "48000"],
            AudioPreset.Lufs23 => ["-af", "loudnorm=I=-23:TP=-1.5:LRA=11", "-ar", "48000"],
            _ => throw new ConversionException(ConversionErrorCode.InvalidToolSettings),
        };
        string[] codec = edit.Output == AudioFormat.Mp3
            ? ["-c:a", "libmp3lame", "-f", "mp3"]
            : ["-c:a", "flac", "-f", "flac"];
        return ["-map", "0:" + index.ToString(CultureInfo.InvariantCulture), "-vn", .. options, .. codec];
    }

    private static string[] MergeArguments(IReadOnlyList<(MediaHeader Header, MediaInfo Info)> sources)
    {
        var filters = new List<string>();
        var labels = new List<string>();
        for (var i = 0; i < sources.Count; i++)
        {
            var index = AudioIndex(sources[i].Header, sources[i].Info);
            filters.Add(FormattableString.Invariant($"[{i}:{index}]asetpts=PTS-STARTPTS,aresample=48000,aformat=channel_layouts=stereo[a{i}]"));
            labels.Add(FormattableString.Invariant($"[a{i}]"));
        }

        filters.Add(string.Concat(labels) + FormattableString.Invariant($"concat=n={sources.Count}:v=0:a=1[out]"));
        return ["-filter_complex", string.Join(";", filters), "-map", "[out]", "-vn", "-c:a", "flac", "-f", "flac"];
    }

    private static string[] Arguments(int stream, AudioFormat target)
    {
        string[] profile = target switch
        {
            AudioFormat.Mp3 => ["-c:a", "libmp3lame", "-q:a", "2", "-f", "mp3"],
            AudioFormat.M4A => ["-c:a", "aac", "-b:a", "192k", "-f", "ipod"],
            AudioFormat.Wav => ["-c:a", "pcm_s16le", "-f", "wav"],
            AudioFormat.Flac => ["-c:a", "flac", "-f", "flac"],
            AudioFormat.Ogg => ["-c:a", "libvorbis", "-q:a", "5", "-f", "ogg"],
            AudioFormat.Opus => ["-c:a", "libopus", "-b:a", "128k", "-ar", "48000", "-f", "opus"],
            AudioFormat.Aiff => ["-c:a", "pcm_s16be", "-f", "aiff"],
            _ => throw new ConversionException(ConversionErrorCode.UnsupportedFormat),
        };
        return ["-map", "0:" + stream.ToString(CultureInfo.InvariantCulture), "-vn", .. profile];
    }
}

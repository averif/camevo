using System.Globalization;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Output;
using WheelConvt.Core.Pipeline;
using WheelConvt.Native.Files;

namespace WheelConvt.Native.Sandbox;

/// <summary>Local audio engine. Each probe and encode runs in its own single-process job.</summary>
public sealed class SandboxedAudioConverter : IConverter<AudioPair, AudioRequest>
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

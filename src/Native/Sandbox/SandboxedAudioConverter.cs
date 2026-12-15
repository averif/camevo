using System.ComponentModel;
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
    private const long MaxOutputBytes = 2L * 1024 * 1024 * 1024;
    private static readonly SandboxLimits Limits = new() { CpuTime = TimeSpan.FromMinutes(5) };
    private readonly string _encoder;
    private readonly SandboxedMediaProbe _probe;
    private readonly AppContainerProfile _container;
    private readonly IAllowanceGate _gate;

    public SandboxedAudioConverter(string directory, IAllowanceGate gate)
    {
        ArgumentNullException.ThrowIfNull(gate);
        _gate = gate;
        var fullPath = Path.GetFullPath(directory);
        _encoder = Path.Combine(fullPath, "ffmpeg.exe");
        if (!File.Exists(_encoder))
        {
            throw new FileNotFoundException("Audio encoder missing.");
        }

        _probe = new SandboxedMediaProbe(fullPath);
        _container = AppContainerProfile.CreateOrOpen("WheelConvt.Audio");
        _container.GrantReadExecute(fullPath);
    }

    public SandboxedMediaProbe Probe => _probe;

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

    public async Task<ConversionOutcome> ConvertAsync(AudioRequest request, IProgress<ConversionProgress> progress,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (request.Output is not SafeOutputFile || request.Output.Stream is not FileStream output || output.Length != 0)
        {
            throw new ConversionException(ConversionErrorCode.CannotWriteOutput);
        }

        var source = request.Input;
        if (source.CanWrite || !source.CanSeek || !source.CanRead)
        {
            throw new ConversionException(ConversionErrorCode.SourceUnreadable);
        }

        progress.Report(new ConversionProgress(ConversionStage.Reading, 0));
        var header = new byte[FormatDetector.HeaderLength];
        var count = await RandomAccess.ReadAsync(source.SafeFileHandle, header, 0, cancellationToken).ConfigureAwait(false);
        var from = FormatDetector.Detect(header.AsSpan(0, count)).Media
            ?? throw new ConversionException(ConversionErrorCode.UnsupportedFormat);
        var info = await _probe.ProbeAsync(source, cancellationToken).ConfigureAwait(false);
        var stream = AudioConversion.SelectStream(from, info, request.Target);
        if (!await _gate.TryConsumeAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new ConversionException(ConversionErrorCode.AllowanceExhausted);
        }

        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            using var worker = SandboxedProcess.StartMedia(_container, _encoder, Arguments(stream, request.Target),
                Limits, source, output.SafeFileHandle);
            progress.Report(new ConversionProgress(ConversionStage.Encoding, 0.1));
            await WaitForEncodeAsync(worker, output, cancellationToken).ConfigureAwait(false);
            count = await RandomAccess.ReadAsync(output.SafeFileHandle, header, 0, cancellationToken).ConfigureAwait(false);
            var actual = FormatDetector.Detect(header.AsSpan(0, count)).Media;
            if (actual != request.Target.Header() && !(request.Target == AudioFormat.Mp3 && actual == MediaHeader.Id3))
            {
                throw new ConversionException(ConversionErrorCode.Corrupt);
            }
        }
        catch (Win32Exception)
        {
            throw new ConversionException(ConversionErrorCode.WorkerCrashed);
        }
        catch (IOException)
        {
            throw new ConversionException(ConversionErrorCode.CannotWriteOutput);
        }

        progress.Report(new ConversionProgress(ConversionStage.Writing, 1));
        return ConversionOutcome.Plain;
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
        return [
            "-nostdin", "-v", "quiet", "-xerror", "-abort_on", "empty_output",
            "-protocol_whitelist", "fd", "-format_whitelist", SandboxedMediaProbe.Demuxers,
            "-max_streams", MediaInfo.MaxStreams.ToString(CultureInfo.InvariantCulture), "-i", "fd:",
            "-map", "0:" + stream.ToString(CultureInfo.InvariantCulture), "-vn", "-sn", "-dn",
            "-map_metadata", "-1", "-map_metadata:s:a", "-1", "-map_chapters", "-1",
            // Leave headroom so a successful FFmpeg size cutoff still fails the parent limit.
            "-fs", (MaxOutputBytes + 1024 * 1024).ToString(CultureInfo.InvariantCulture), .. profile, "fd:",
        ];
    }

    private static async Task WaitForEncodeAsync(SandboxedProcess worker, FileStream output, CancellationToken cancellationToken)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(10));
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, cancellationToken);
        using var registration = linked.Token.Register(worker.Kill);
        while (!worker.HasExited)
        {
            if (output.Length >= MaxOutputBytes)
            {
                throw new ConversionException(ConversionErrorCode.TooLarge);
            }

            await Task.Delay(50, CancellationToken.None).ConfigureAwait(false);
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (timeout.IsCancellationRequested || worker.Classify() == SandboxExit.CpuLimit)
        {
            throw new ConversionException(ConversionErrorCode.TimedOut);
        }

        if (worker.MemoryLimitHit)
        {
            throw new ConversionException(ConversionErrorCode.OutOfMemory);
        }

        if (output.Length >= MaxOutputBytes)
        {
            throw new ConversionException(ConversionErrorCode.TooLarge);
        }

        if (worker.ExitCode != 0 || output.Length == 0)
        {
            throw new ConversionException(ConversionErrorCode.Corrupt);
        }
    }
}

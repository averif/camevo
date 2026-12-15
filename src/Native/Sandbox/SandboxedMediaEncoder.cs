using System.ComponentModel;
using System.Globalization;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Output;
using WheelConvt.Core.Pipeline;
using WheelConvt.Native.Files;

namespace WheelConvt.Native.Sandbox;

internal sealed class SandboxedMediaEncoder
{
    private const long MaxOutputBytes = 2L * 1024 * 1024 * 1024;
    private static readonly SandboxLimits Limits = new() { CpuTime = TimeSpan.FromMinutes(5) };
    private readonly string _encoder;
    private readonly SandboxedMediaProbe _probe;
    private readonly AppContainerProfile _container;
    private readonly IAllowanceGate _gate;

    public SandboxedMediaEncoder(string directory, IAllowanceGate gate, string profile)
    {
        ArgumentNullException.ThrowIfNull(gate);
        _gate = gate;
        var fullPath = Path.GetFullPath(directory);
        _encoder = Path.Combine(fullPath, "ffmpeg.exe");
        if (!File.Exists(_encoder))
        {
            throw new FileNotFoundException("Media encoder missing.");
        }

        _probe = new SandboxedMediaProbe(fullPath);
        _container = AppContainerProfile.CreateOrOpen(profile);
        _container.GrantReadExecute(fullPath);
    }

    public SandboxedMediaProbe Probe => _probe;

    public async Task<ConversionOutcome> EncodeAsync(FileStream source, ISafeOutputFile destination, MediaHeader? expected,
        Func<MediaHeader, MediaInfo, string[]> makeProfile, IProgress<ConversionProgress> progress, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (destination is not SafeOutputFile || destination.Stream is not FileStream output || output.Length != 0)
        {
            throw new ConversionException(ConversionErrorCode.CannotWriteOutput);
        }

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
        var profile = makeProfile(from, info);
        if (!await _gate.TryConsumeAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new ConversionException(ConversionErrorCode.AllowanceExhausted);
        }

        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            using var worker = SandboxedProcess.StartMedia(_container, _encoder, Arguments(profile),
                Limits, source, output.SafeFileHandle);
            progress.Report(new ConversionProgress(ConversionStage.Encoding, 0.1));
            try
            {
                await WaitForEncodeAsync(worker, output, cancellationToken).ConfigureAwait(false);
            }
            catch (ConversionException ex) when (expected is null && ex.Code == ConversionErrorCode.Corrupt && output.Length == 0)
            {
                throw new ConversionException(ConversionErrorCode.FrameUnavailable);
            }

            count = await RandomAccess.ReadAsync(output.SafeFileHandle, header, 0, cancellationToken).ConfigureAwait(false);
            var actual = FormatDetector.Detect(header.AsSpan(0, count));
            // Frame extraction is the only image output of the media worker.
            if (expected is null ? actual.Format != ImageFormat.Png :
                actual.Media != expected && !(expected == MediaHeader.Mp3 && actual.Media == MediaHeader.Id3))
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

    private static string[] Arguments(string[] profile) =>
        [
            "-nostdin", "-v", "quiet", "-xerror", "-abort_on", "empty_output",
            "-protocol_whitelist", "fd", "-format_whitelist", SandboxedMediaProbe.Demuxers,
            "-max_streams", MediaInfo.MaxStreams.ToString(CultureInfo.InvariantCulture), "-i", "fd:",
            "-sn", "-dn",
            "-map_metadata", "-1", "-map_metadata:s", "-1", "-map_chapters", "-1",
            // Leave headroom so a successful FFmpeg size cutoff still fails the parent limit.
            "-fs", (MaxOutputBytes + 1024 * 1024).ToString(CultureInfo.InvariantCulture), .. profile, "fd:",
        ];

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

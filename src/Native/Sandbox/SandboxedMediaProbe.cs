using System.ComponentModel;
using System.Globalization;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;

namespace WheelConvt.Native.Sandbox;

/// <summary>One ffprobe process per inspection, with either a bounded prefix or a read-only file descriptor.</summary>
public sealed class SandboxedMediaProbe
{
    public const int MaxInputBytes = 8 * 1024 * 1024;

    internal const string Demuxers = "mp3,mov,mp4,m4a,3gp,3g2,mj2,wav,flac,ogg,aiff,asf,matroska,webm,gif,avi";

    private static string[] Arguments(bool seekable) =>
    [
        "-v", "quiet", "-protocol_whitelist", seekable ? "fd" : "pipe",
        "-format_whitelist", Demuxers,
        "-max_streams", MediaInfo.MaxStreams.ToString(CultureInfo.InvariantCulture),
        "-probesize", MaxInputBytes.ToString(CultureInfo.InvariantCulture),
        "-analyzeduration", "5000000",
        "-show_entries", "stream=index,codec_type,codec_name,width,height:stream_disposition=attached_pic:stream_side_data=rotation:format=duration",
        "-of", "json", "-i", seekable ? "fd:" : "pipe:0",
    ];

    private static readonly SandboxLimits Limits = new() { CpuTime = TimeSpan.FromSeconds(10), MemoryBytes = 512UL * 1024 * 1024 };
    private readonly string _executable;
    private readonly AppContainerProfile _container;

    /// <param name="directory">Dedicated trusted directory containing only the probe runtime.</param>
    public SandboxedMediaProbe(string directory)
    {
        var fullPath = Path.GetFullPath(directory);
        _executable = Path.Combine(fullPath, "ffprobe.exe");
        if (!File.Exists(_executable))
        {
            throw new FileNotFoundException("Media probe missing.");
        }

        _container = AppContainerProfile.CreateOrOpen("WheelConvt.MediaProbe");
        _container.GrantReadExecute(fullPath);
    }

    public Task<MediaInfo> ProbeAsync(ReadOnlyMemory<byte> prefix, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (prefix.IsEmpty || prefix.Length > MaxInputBytes)
        {
            throw new ConversionException(prefix.IsEmpty ? ConversionErrorCode.Corrupt : ConversionErrorCode.TooLarge);
        }

        return RunAsync(null, prefix, cancellationToken);
    }

    public Task<MediaInfo> ProbeAsync(FileStream source, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        cancellationToken.ThrowIfCancellationRequested();
        if (!source.CanRead || !source.CanSeek || source.CanWrite)
        {
            throw new ConversionException(ConversionErrorCode.SourceUnreadable);
        }

        return RunAsync(source, default, cancellationToken);
    }

    private Task<MediaInfo> RunAsync(FileStream? source, ReadOnlyMemory<byte> prefix, CancellationToken cancellationToken)
    {
        return Task.Run(async () =>
        {
            try
            {
                using var process = source is null
                    ? SandboxedProcess.Start(_container, _executable, Arguments(false), Limits)
                    : SandboxedProcess.StartMedia(_container, _executable, Arguments(true), Limits, source);
                return await ExchangeAsync(process, prefix, TimeSpan.FromSeconds(20), cancellationToken).ConfigureAwait(false);
            }
            catch (Win32Exception)
            {
                throw new ConversionException(ConversionErrorCode.WorkerCrashed);
            }
        }, cancellationToken);
    }

    internal static async Task<MediaInfo> ExchangeAsync(SandboxedProcess process, ReadOnlyMemory<byte> prefix,
        TimeSpan deadline, CancellationToken cancellationToken)
    {
        using var timeout = new CancellationTokenSource(deadline);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, cancellationToken);
        // The inherited pipes are synchronous. Killing the process unblocks both ends on cancellation.
        using var registration = linked.Token.Register(process.Kill);
        var write = prefix.IsEmpty ? Task.CompletedTask : Task.Run(() =>
        {
            using var input = process.StandardInput;
            try
            {
                input.Write(prefix.Span);
            }
            catch (IOException)
            {
                // ffprobe can close stdin early once it has identified the streams.
                // Require both a successful exit and a complete, validated report below.
            }
        }, CancellationToken.None);

        var report = new byte[MediaInfo.MaxReportBytes + 1];
        int count;
        try
        {
            count = await process.StandardOutput.ReadAtLeastAsync(report, report.Length, throwOnEndOfStream: false,
                linked.Token).ConfigureAwait(false);
            if (count > MediaInfo.MaxReportBytes)
            {
                throw new ConversionException(ConversionErrorCode.TooLarge);
            }

            while (!process.HasExited)
            {
                await Task.Delay(10, linked.Token).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw new ConversionException(timeout.IsCancellationRequested ? ConversionErrorCode.TimedOut : ConversionErrorCode.WorkerCrashed);
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill();
            }

            await write.ConfigureAwait(false);
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (timeout.IsCancellationRequested || process.Classify() == SandboxExit.CpuLimit)
        {
            throw new ConversionException(ConversionErrorCode.TimedOut);
        }

        if (process.MemoryLimitHit)
        {
            throw new ConversionException(ConversionErrorCode.OutOfMemory);
        }

        if (process.ExitCode != 0)
        {
            throw new ConversionException(process.ExitCode == 1 ? ConversionErrorCode.Corrupt : ConversionErrorCode.WorkerCrashed);
        }

        return MediaInfo.Parse(report.AsMemory(0, count));
    }
}

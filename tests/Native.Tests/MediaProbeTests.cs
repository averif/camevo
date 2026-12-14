using System.Net;
using System.Net.Sockets;
using System.Text;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Output;
using WheelConvt.Native.Sandbox;

namespace WheelConvt.Native.Tests;

public class MediaProbeTests
{
    private static SandboxedProcess Helper(string mode) =>
        SandboxedProcess.Start(SandboxTests.Container(), SandboxTests.Helper, [mode], SandboxLimits.Default);

    [Theory]
    [InlineData("probe-hang", ConversionErrorCode.TimedOut)]
    [InlineData("probe-flood", ConversionErrorCode.TooLarge)]
    [InlineData("probe-failure", ConversionErrorCode.Corrupt)]
    public async Task Rejects_bad_processes_even_when_the_input_pipe_is_blocked(string mode, ConversionErrorCode expected)
    {
        using var process = Helper(mode);
        var deadline = TimeSpan.FromSeconds(mode == "probe-hang" ? 1 : 20);
        var error = await Assert.ThrowsAsync<ConversionException>(() =>
            SandboxedMediaProbe.ExchangeAsync(process, new byte[1024 * 1024], deadline, CancellationToken.None)
                .WaitAsync(TimeSpan.FromSeconds(30)));
        Assert.Equal(expected, error.Code);
    }

    [Fact]
    public async Task Cancellation_releases_both_pipes()
    {
        using var process = Helper("probe-hang");
        using var cancel = new CancellationTokenSource();
        var task = SandboxedMediaProbe.ExchangeAsync(process, new byte[1024 * 1024], TimeSpan.FromSeconds(30), cancel.Token);
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    internal static byte[] Wave()
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write("RIFF"u8);
        writer.Write(8036);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(8000);
        writer.Write(8000);
        writer.Write((short)1);
        writer.Write((short)8);
        writer.Write("data"u8);
        writer.Write(8000);
        writer.Write(new byte[8000]);
        return stream.ToArray();
    }

    internal class LocalProbeFactAttribute : FactAttribute
    {
        public LocalProbeFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("WHEELCONVT_PROBE_DIR")))
            {
                Skip = "Set WHEELCONVT_PROBE_DIR to the verified local ffprobe folder (docs/RUNBOOK.md).";
            }
        }
    }

    [LocalProbeFact]
    [Trait("Category", "LocalFixtures")]
    public async Task Real_probe_identifies_pcm_and_gif_and_rejects_playlists_offline()
    {
        var directory = Environment.GetEnvironmentVariable("WHEELCONVT_PROBE_DIR")!;
        using (var binary = File.OpenRead(Path.Combine(directory, "ffprobe.exe")))
        {
            var digest = await System.Security.Cryptography.SHA256.HashDataAsync(binary);
            Assert.Equal("15BEC270232D737853F3C87667649FA744E7EA6E540F9F7809DBAB6F9264254E", Convert.ToHexString(digest));
        }
        var probe = new SandboxedMediaProbe(directory);
        var oversized = new byte[SandboxedMediaProbe.MaxInputBytes + 1];
        var refused = await Assert.ThrowsAsync<ConversionException>(() => probe.ProbeAsync(oversized, CancellationToken.None));
        Assert.Equal(ConversionErrorCode.TooLarge, refused.Code);
        var audio = await probe.ProbeAsync(Wave(), CancellationToken.None);
        Assert.Equal("pcm_u8", Assert.Single(audio.Streams).Codec);
        Assert.True(audio.HasAudio);
        Assert.False(audio.HasVideo);

        var gif = Convert.FromHexString("47494638396101000100800000000000ffffff2c00000000010001000002024401003b");
        var video = await probe.ProbeAsync(gif, CancellationToken.None);
        Assert.Equal("gif", Assert.Single(video.Streams).Codec);
        Assert.True(video.HasVideo);
        Assert.False(video.HasAudio);

        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var playlist = Encoding.ASCII.GetBytes($"#EXTM3U\n#EXT-X-TARGETDURATION:10\n#EXTINF:10,\nhttp://127.0.0.1:{port}/a.ts\n#EXT-X-ENDLIST\n");
        var rejected = await Assert.ThrowsAsync<ConversionException>(() => probe.ProbeAsync(playlist, CancellationToken.None));
        Assert.Equal(ConversionErrorCode.Corrupt, rejected.Code);
        using var folder = new TempDir();
        var path = Path.Combine(folder.Path, "playlist.mp4");
        File.WriteAllBytes(path, playlist);
        using var source = SourceFile.OpenRead(path);
        var seekable = await Assert.ThrowsAsync<ConversionException>(() => probe.ProbeAsync(source, CancellationToken.None));
        Assert.Equal(ConversionErrorCode.Corrupt, seekable.Code);
        Assert.False(listener.Pending());
        await Assert.ThrowsAsync<ConversionException>(() => probe.ProbeAsync(gif.AsMemory(0, 6), CancellationToken.None));
        Assert.True((await probe.ProbeAsync(Wave(), CancellationToken.None)).HasAudio);
    }
}

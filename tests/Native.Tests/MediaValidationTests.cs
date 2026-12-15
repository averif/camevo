using System.Security.Cryptography;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Output;
using WheelConvt.Core.Pipeline;
using WheelConvt.Core.Tools;
using WheelConvt.Native.Files;
using WheelConvt.Native.Sandbox;
using static WheelConvt.Native.Tests.AudioEngineTests;

namespace WheelConvt.Native.Tests;

[Trait("Category", "LocalFixtures")]
public class MediaValidationTests
{
    private static async Task<MediaInfo> InspectAsync(SandboxedMediaProbe probe, string path)
    {
        using var file = SourceFile.OpenRead(path);
        return await probe.ProbeAsync(file, CancellationToken.None);
    }

    private static byte[] Digest(string path)
    {
        using var file = SourceFile.OpenRead(path);
        return SHA256.HashData(file);
    }

    [LocalAudioFact]
    public async Task First_rotated_phone_clip_sets_portrait_canvas_for_mixed_merge()
    {
        using var folder = new TempDir();
        using var tools = LocalAudioTools.Open(DirectoryPath);
        var video = tools.CreateVideoConverter(AlwaysAllowGate.Instance);
        var landscape = await FixtureAsync(folder, "mp4");
        var mov = await GenerateAsync(folder, landscape, "portrait.mov",
            ["-display_rotation:v:0", "90", "-i", "fd:", "-c", "copy", "-f", "mov"]);
        var webm = await video.ConvertFileAsync(landscape, VideoFormat.WebM, new Progress<ConversionProgress>(), CancellationToken.None);
        var source = await InspectAsync(tools.Converter.Probe, mov);
        Assert.True(Assert.Single(source.Streams, s => s.Kind == MediaStreamKind.Video).SwapsAxes);
        var original = Digest(mov);
        var timestamp = File.GetLastWriteTimeUtc(mov);
        using var a = SourceFile.OpenRead(mov);
        using var b = SourceFile.OpenRead(webm);
        using var output = SafeOutputFile.Create(folder.Path);
        await video.MergeAsync([a, b], output, new Progress<int>(), CancellationToken.None);
        var path = output.Commit([Path.Combine(folder.Path, "joined.mp4")]);
        var result = await InspectAsync(tools.Converter.Probe, path);
        var frame = Assert.Single(result.Streams, s => s.Kind == MediaStreamKind.Video);
        Assert.False(frame.SwapsAxes);
        Assert.Equal((48, 64, "h264"), (frame.Width, frame.Height, frame.Codec));
        Assert.Equal("aac", Assert.Single(result.Streams, s => s.Kind == MediaStreamKind.Audio).Codec);
        Assert.InRange(result.DurationSeconds ?? 0, 1.9, 2.2);
        Assert.Equal(original, Digest(mov));
        Assert.Equal(timestamp, File.GetLastWriteTimeUtc(mov));
    }

    [LocalAudioFact]
    public async Task Long_audio_and_video_keep_their_full_duration()
    {
        using var folder = new TempDir();
        using var tools = LocalAudioTools.Open(DirectoryPath);
        var engine = tools.Converter;
        var seed = Path.Combine(folder.Path, "seed.wav");
        File.WriteAllBytes(seed, MediaProbeTests.Wave());
        var audio = await GenerateAsync(folder, seed, "recording.flac",
            ["-f", "lavfi", "-i", "sine=sample_rate=16000:duration=1800", "-c:a", "flac", "-f", "flac"]);
        var original = Digest(audio);
        var wave = await engine.ConvertFileAsync(audio, AudioFormat.Wav, new Progress<ConversionProgress>(), CancellationToken.None);
        var sound = await InspectAsync(engine.Probe, wave);
        Assert.InRange(sound.DurationSeconds ?? 0, 1799.99, 1800.01);
        Assert.Equal("pcm_s16le", Assert.Single(sound.Streams).Codec);
        Assert.Equal(original, Digest(audio));

        var clip = await GenerateAsync(folder, seed, "recording.mov",
            ["-f", "lavfi", "-i", "testsrc2=size=160x120:rate=10:duration=180",
                "-f", "lavfi", "-i", "sine=duration=180", "-c:v", "mpeg4", "-c:a", "aac", "-f", "mov"]);
        var video = tools.CreateVideoConverter(AlwaysAllowGate.Instance);
        var mp4 = await video.ConvertFileAsync(clip, VideoFormat.Mp4, new Progress<ConversionProgress>(), CancellationToken.None);
        var movie = await InspectAsync(engine.Probe, mp4);
        Assert.True(movie.HasAudio && movie.HasVideo);
        Assert.InRange(movie.DurationSeconds ?? 0, 179.9, 180.2);
    }

    [LocalAudioFact]
    public async Task Both_mergers_accept_sixteen_file_handles_and_reject_seventeen()
    {
        using var folder = new TempDir();
        using var tools = LocalAudioTools.Open(DirectoryPath);
        var clip = await FixtureAsync(folder, "mp4", silent: true);
        var tone = await GenerateAsync(folder, clip, "tone.flac",
            ["-f", "lavfi", "-i", "sine=duration=1", "-c:a", "flac", "-f", "flac"]);
        await VerifyAsync(tools.Converter, tone, "joined.flac", false);
        await VerifyAsync(tools.CreateVideoConverter(AlwaysAllowGate.Instance), clip, "joined.mp4", true);

        async Task VerifyAsync(IMediaMerger merger, string input, string name, bool video)
        {
            var sources = new List<FileStream>();
            try
            {
                for (var i = 0; i < 17; i++)
                {
                    sources.Add(SourceFile.OpenRead(input));
                }

                using var output = SafeOutputFile.Create(folder.Path);
                var progress = new Progress<int>();
                var error = await Assert.ThrowsAsync<ConversionException>(() =>
                    merger.MergeAsync(sources, output, progress, CancellationToken.None));
                Assert.Equal(ConversionErrorCode.InvalidToolSettings, error.Code);
                Assert.Equal(0, output.Stream.Length);
                await merger.MergeAsync(sources.Take(16).ToArray(), output, progress, CancellationToken.None);
                var path = output.Commit([Path.Combine(folder.Path, name)]);
                var info = await InspectAsync(tools.Converter.Probe, path);
                Assert.Equal(video, info.HasVideo);
                Assert.Equal(!video, info.HasAudio);
                Assert.InRange(info.DurationSeconds ?? 0, 15.9, 16.1);
            }
            finally
            {
                foreach (var source in sources)
                {
                    source.Dispose();
                }
            }
        }
    }
}

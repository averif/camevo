using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Output;
using WheelConvt.Core.Pipeline;
using WheelConvt.Native.Files;
using WheelConvt.Native.Sandbox;
using static WheelConvt.Native.Tests.AudioEngineTests;

namespace WheelConvt.Native.Tests;

[Trait("Category", "LocalFixtures")]
public class MediaTimingTests
{
    private static string Seed(TempDir folder)
    {
        var path = Path.Combine(folder.Path, "seed.wav");
        File.WriteAllBytes(path, MediaProbeTests.Wave());
        return path;
    }

    [LocalAudioFact]
    public async Task Short_4K_recording_keeps_resolution_and_decodes_to_the_last_frame()
    {
        using var folder = new TempDir();
        using var tools = LocalAudioTools.Open(DirectoryPath);
        var video = tools.CreateVideoConverter(AlwaysAllowGate.Instance);
        var source = await GenerateAsync(folder, Seed(folder), "uhd.mov",
            ["-f", "lavfi", "-i", "testsrc2=size=3840x2160:rate=12:duration=1",
                "-threads:v", "2", "-c:v", "mpeg4", "-f", "mov"]);
        var result = await video.ConvertFileAsync(source, VideoFormat.Mp4, new Progress<ConversionProgress>(), CancellationToken.None);
        using var movie = SourceFile.OpenRead(result);
        var info = await tools.Converter.Probe.ProbeAsync(movie, CancellationToken.None);
        var frame = Assert.Single(info.Streams);
        Assert.Equal((3840, 2160, "h264"), (frame.Width, frame.Height, frame.Codec));
        Assert.InRange(info.DurationSeconds ?? 0, 0.99, 1.01);
        var decoded = await GenerateAsync(folder, result, "frames.gray",
            ["-xerror", "-threads", "2", "-i", "fd:", "-vf", "scale=2:2", "-pix_fmt", "gray", "-f", "rawvideo"]);
        Assert.Equal(12 * 4, new FileInfo(decoded).Length);
    }

    // Both tracks mark 500 ms on the movie timeline, despite one starting 300 ms late.
    private static Task<string> MarkerAsync(TempDir folder, string seed, bool lateAudio) =>
        GenerateAsync(folder, seed, lateAudio ? "audio-late.mov" : "video-late.mov",
            ["-itsoffset", lateAudio ? "0" : "0.3", "-f", "lavfi", "-i",
                lateAudio ? "color=black:s=160x120:r=30:d=1,drawbox=c=white:t=fill:enable='between(n,15,17)'"
                    : "color=black:s=160x120:r=30:d=0.7,drawbox=c=white:t=fill:enable='between(n,6,8)'",
                "-itsoffset", lateAudio ? "0.3" : "0", "-f", "lavfi", "-i",
                lateAudio ? "sine=sample_rate=48000:duration=0.1,adelay=200:all=1,apad=whole_dur=0.7"
                    : "sine=sample_rate=48000:duration=0.1,adelay=500:all=1,apad=whole_dur=1",
                "-c:v", "mpeg4", "-fps_mode", "passthrough", "-c:a", "pcm_s16le", "-f", "mov"]);

    [LocalAudioFact]
    public async Task Conversion_and_merge_keep_flash_and_tone_together_across_delayed_tracks()
    {
        using var folder = new TempDir();
        using var tools = LocalAudioTools.Open(DirectoryPath);
        var video = tools.CreateVideoConverter(AlwaysAllowGate.Instance);
        var seed = Seed(folder);
        var a = await MarkerAsync(folder, seed, true);
        var b = await MarkerAsync(folder, seed, false);
        await CheckMarkersAsync(folder, a, 1);
        await CheckMarkersAsync(folder, b, 1);
        foreach (var clip in new[] { a, b })
        {
            var copy = await video.ConvertFileAsync(clip, VideoFormat.Mp4, new Progress<ConversionProgress>(), CancellationToken.None);
            await CheckMarkersAsync(folder, copy, 1);
        }

        using var first = SourceFile.OpenRead(a);
        using var second = SourceFile.OpenRead(b);
        using var output = SafeOutputFile.Create(folder.Path);
        await video.MergeAsync([first, second], output, new Progress<int>(), CancellationToken.None);
        var merged = output.Commit([Path.Combine(folder.Path, "merged.mp4")]);
        await CheckMarkersAsync(folder, merged, 2);
    }

    private static async Task CheckMarkersAsync(TempDir folder, string movie, int seconds)
    {
        var name = Path.GetFileName(movie);
        var frames = File.ReadAllBytes(await GenerateAsync(folder, movie, name + ".gray",
            ["-xerror", "-i", "fd:", "-an", "-vf", "fps=30:start_time=0,scale=2:2", "-pix_fmt", "gray", "-f", "rawvideo"]));
        var samples = File.ReadAllBytes(await GenerateAsync(folder, movie, name + ".pcm",
            ["-xerror", "-i", "fd:", "-vn", "-af", "aresample=8000:first_pts=0", "-ac", "1", "-f", "s16le"]));
        // Allow one video frame for rounding and AAC padding.
        Assert.InRange(frames.Length, (seconds * 30 - 1) * 4, (seconds * 30 + 1) * 4);
        Assert.InRange(samples.Length / 2, seconds * 8000 - 267, seconds * 8000 + 267);
        for (var i = 0; i < seconds; i++)
        {
            int flash = -1, tone = -1;
            for (var f = i * 30; f < (i + 1) * 30 && f * 4 < frames.Length; f++)
            {
                if (frames[f * 4] > 160)
                {
                    flash = f;
                    break;
                }
            }

            for (var s = i * 8000; s < (i + 1) * 8000 && s * 2 + 1 < samples.Length; s++)
            {
                if (Math.Abs((int)BitConverter.ToInt16(samples, s * 2)) > 1000)
                {
                    tone = s;
                    break;
                }
            }

            var expected = i + 0.5;
            var tolerance = 1.0 / 30;
            Assert.InRange(flash / 30.0, expected - tolerance, expected + tolerance);
            Assert.InRange(tone / 8000.0, expected - tolerance, expected + tolerance);
            Assert.InRange(Math.Abs(flash / 30.0 - tone / 8000.0), 0, tolerance);
        }
    }
}

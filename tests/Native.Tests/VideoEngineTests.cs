using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Output;
using WheelConvt.Core.Pipeline;
using WheelConvt.Core.Wheel;
using WheelConvt.Native.Files;
using WheelConvt.Native.Sandbox;
using static WheelConvt.Native.Tests.AudioEngineTests;

namespace WheelConvt.Native.Tests;

[Trait("Category", "LocalFixtures")]
public class VideoEngineTests
{
    [LocalAudioFact]
    public async Task Every_output_round_trips_with_its_expected_streams()
    {
        using var folder = new TempDir();
        using var tools = LocalAudioTools.Open(DirectoryPath);
        var engine = tools.CreateVideoConverter(AlwaysAllowGate.Instance);
        var original = await FixtureAsync(folder, "avi");
        var bytes = File.ReadAllBytes(original);
        var input = original;
        foreach (var target in new[] { VideoFormat.Mp4, VideoFormat.Mov, VideoFormat.Mkv, VideoFormat.WebM, VideoFormat.Gif, VideoFormat.Mp4 })
        {
            var path = await engine.ConvertFileAsync(input, target, new Progress<ConversionProgress>(), CancellationToken.None);
            Assert.Equal("." + target.ToString().ToLowerInvariant(), Path.GetExtension(path));
            using var output = SourceFile.OpenRead(path);
            var media = await tools.Converter.Probe.ProbeAsync(output, CancellationToken.None);
            var video = Assert.Single(media.Streams, s => s.Kind == MediaStreamKind.Video);
            Assert.Equal((64, 48), (video.Width, video.Height));
            Assert.Equal(target switch { VideoFormat.Gif => "gif", VideoFormat.WebM => "vp9", _ => "h264" }, video.Codec);
            if (target == VideoFormat.Gif || Path.GetExtension(input) == ".gif")
            {
                Assert.False(media.HasAudio);
            }
            else
            {
                Assert.Equal(target == VideoFormat.WebM ? "opus" : "aac", Assert.Single(media.Streams, s => s.Kind == MediaStreamKind.Audio).Codec);
            }

            input = path;
        }

        Assert.Equal("sample (1).mp4", Path.GetFileName(input));
        Assert.Equal(bytes, File.ReadAllBytes(original));
        Assert.Equal(8, folder.AllFiles().Length);
    }

    [LocalAudioFact]
    public async Task Wheel_batch_converts_silent_and_audible_movies_then_recognizes_the_output_gifs()
    {
        using var folder = new TempDir();
        using var destination = new TempDir();
        using var tools = LocalAudioTools.Open(DirectoryPath);
        var movie = await FixtureAsync(folder, "mov");
        var silent = await FixtureAsync(folder, "mp4", silent: true);
        var broken = Path.Combine(folder.Path, "changed.jpg");
        File.Copy(movie, broken);
        var matrix = CapabilityMatrix.Build([]);
        var files = await SelectionInspector.InspectAsync([movie, silent, broken], CancellationToken.None, tools.Converter.Probe.ProbeAsync);
        var model = WheelModel.Build(files, matrix);
        Assert.Equal([0, 2], Assert.Single(model.Items, i => i.AudioTarget == AudioFormat.Mp3).FileIndexes);
        var gif = Assert.Single(model.Items, i => i.VideoTarget == VideoFormat.Gif);
        Assert.Equal([0, 1, 2], gif.FileIndexes);
        File.WriteAllText(broken, "changed");
        var pipeline = new MediaBatchPipeline(tools.Converter, tools.CreateVideoConverter(AlwaysAllowGate.Instance), new SafeOutputFileFactory(), 2);
        var result = await pipeline.RunAsync(gif, files, OutputLocation.ChosenFolder, destination.Path,
            new Progress<BatchProgress>(), CancellationToken.None);
        Assert.Equal(2, result.Succeeded);
        Assert.Equal(ConversionErrorCode.UnsupportedFormat, result.Files[2].Error);
        Assert.Equal(2, destination.AllFiles().Length);
        Assert.All(result.Created, f =>
        {
            Assert.Equal(destination.Path, Path.GetDirectoryName(f.OutputPath));
            Assert.Equal(new FileInfo(f.OutputPath!).Length, f.OutputLength);
            Assert.Equal(File.GetLastWriteTimeUtc(f.OutputPath!), f.OutputWrittenUtc);
        });

        var gifs = await SelectionInspector.InspectAsync([.. result.Created.Select(f => f.OutputPath!)],
            CancellationToken.None, tools.Converter.Probe.ProbeAsync);
        var menu = WheelModel.Build(gifs, matrix);
        Assert.Equal(4, menu.Items.Count);
        Assert.All(menu.Items, i => Assert.True(i.VideoTarget is not null and not VideoFormat.Gif));
    }

    [LocalAudioFact]
    public async Task Wmv_input_cancellation_and_invalid_inputs_preserve_originals()
    {
        using var folder = new TempDir();
        using var tools = LocalAudioTools.Open(DirectoryPath);
        var engine = tools.CreateVideoConverter(AlwaysAllowGate.Instance);
        var input = await FixtureAsync(folder, "asf", wmv: true);
        var progress = new Progress<ConversionProgress>();
        var path = await engine.ConvertFileAsync(input, VideoFormat.Mkv, progress, CancellationToken.None);
        using var output = SourceFile.OpenRead(path);
        var media = await tools.Converter.Probe.ProbeAsync(output, CancellationToken.None);
        Assert.True(media.HasAudio && media.HasVideo);
        var damaged = Path.Combine(folder.Path, "broken.mov");
        File.WriteAllBytes(damaged, [.. File.ReadAllBytes(path).Take(64)]);
        var before = folder.AllFiles();
        await Assert.ThrowsAsync<ConversionException>(() => engine.ConvertFileAsync(damaged, VideoFormat.WebM, progress, CancellationToken.None));
        using var cancel = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            engine.ConvertFileAsync(input, VideoFormat.WebM, new CancelOnEncode(cancel), cancel.Token));
        await Assert.ThrowsAsync<ConversionException>(() => engine.ConvertFileAsync(path, VideoFormat.Mkv, progress, CancellationToken.None));
        await Assert.ThrowsAsync<ConversionException>(() =>
            engine.ConvertFileAsync(Path.Combine(folder.Path, "tone.wav"), VideoFormat.Mp4, progress, CancellationToken.None));
        Assert.Equal(before, folder.AllFiles());
    }
}

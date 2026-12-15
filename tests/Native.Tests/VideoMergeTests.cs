using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Output;
using WheelConvt.Core.Pipeline;
using WheelConvt.Core.Tools;
using WheelConvt.Core.Wheel;
using WheelConvt.Native.Files;
using WheelConvt.Native.Sandbox;
using static WheelConvt.Native.Tests.AudioEngineTests;

namespace WheelConvt.Native.Tests;

[Trait("Category", "LocalFixtures")]
public class VideoMergeTests
{
    [LocalAudioFact]
    public async Task Ordered_batch_writes_one_silent_output_and_no_partial_on_cancel_or_damage()
    {
        using var folder = new TempDir();
        using var target = new TempDir();
        using var tools = LocalAudioTools.Open(DirectoryPath);
        var video = tools.CreateVideoConverter(AlwaysAllowGate.Instance);
        var pipeline = new MediaBatchPipeline(tools.Converter, video, new SafeOutputFileFactory(), 2);
        var shortClip = await FixtureAsync(folder, "mov", silent: true);
        var longer = await FixtureAsync(folder, "mp4", silent: true, longClip: true);
        var first = Path.Combine(folder.Path, "long & first.mp4");
        File.Copy(longer, first);
        var files = await SelectionInspector.InspectAsync([shortClip, first], CancellationToken.None, tools.Converter.Probe.ProbeAsync);
        var menu = ToolWheelModel.Build(files, ToolCatalog.Build([]));
        var item = Assert.Single(menu.Items, i => i.Video?.Tool == VideoTool.Merge);
        var choice = new ToolChoice(item, null, Edit: new VideoEdit(VideoTool.Merge, VideoPreset.Order));
        var existing = Path.Combine(target.Path, "long & first (merged).mp4");
        File.WriteAllText(existing, "keep");
        Task<BatchSummary> Run(int[] order, CancellationToken token = default) =>
            pipeline.MergeAsync(choice, files, order, OutputLocation.ChosenFolder, target.Path, new Progress<BatchProgress>(), token);

        await Assert.ThrowsAsync<ConversionException>(() => Run([1, 1]));
        var batch = await Run([1, 0]);
        Assert.Equal(2, batch.Succeeded);
        var created = Assert.Single(batch.Created);
        Assert.Equal(1, created.Index);
        Assert.Equal("long & first (merged) (1).mp4", Path.GetFileName(created.OutputPath));
        using var file = SourceFile.OpenRead(created.OutputPath!);
        Assert.Equal(file.Length, created.OutputLength);
        Assert.Equal(File.GetLastWriteTimeUtc(created.OutputPath!), created.OutputWrittenUtc);
        var info = await tools.Converter.Probe.ProbeAsync(file, CancellationToken.None);
        Assert.False(info.HasAudio);
        Assert.Equal(160, Assert.Single(info.Streams).Width);
        Assert.InRange(info.DurationSeconds ?? 0, 7.9, 8.2);
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        Assert.Equal(2, (await Run([0, 1], cancel.Token)).Cancelled);
        File.WriteAllText(first, "damaged");
        Assert.Equal(2, (await Run([0, 1])).Failed);
        Assert.Equal("keep", File.ReadAllText(existing));
        Assert.Equal(2, target.AllFiles().Length);
    }

    [LocalAudioFact]
    public async Task Combines_three_locked_clips_with_silent_ends_and_different_dimensions()
    {
        using var folder = new TempDir();
        using var tools = LocalAudioTools.Open(DirectoryPath);
        var video = tools.CreateVideoConverter(AlwaysAllowGate.Instance);
        var silent = await FixtureAsync(folder, "mov", silent: true, longClip: true);
        var movie = await FixtureAsync(folder, "mp4");
        using var a = SourceFile.OpenRead(silent);
        using var b = SourceFile.OpenRead(movie);
        using var c = SourceFile.OpenRead(silent);
        using var output = SafeOutputFile.Create(folder.Path);
        a.Position = 11;
        await video.MergeAsync([a, b, c], output, new Progress<int>(), CancellationToken.None);
        Assert.Equal(11, a.Position);
        var merged = output.Commit([Path.Combine(folder.Path, "merged.mp4")]);
        using var file = SourceFile.OpenRead(merged);
        var info = await tools.Converter.Probe.ProbeAsync(file, CancellationToken.None);
        Assert.InRange(info.DurationSeconds ?? 0, 14.9, 15.2);
        var frame = Assert.Single(info.Streams, s => s.Kind == MediaStreamKind.Video);
        Assert.Equal((160, 120, "h264"), (frame.Width, frame.Height, frame.Codec));
        Assert.Equal("aac", Assert.Single(info.Streams, s => s.Kind == MediaStreamKind.Audio).Codec);
        using var png = SafeOutputFile.Create(folder.Path);
        await video.EditAsync(file, png, new(VideoTool.ExtractFrame, VideoPreset.Second5),
            new Progress<ConversionProgress>(), CancellationToken.None);
    }
}

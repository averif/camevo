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
public class VideoToolTests
{
    [LocalAudioFact]
    public async Task Wheel_edits_preserve_originals_and_output_expected_tracks_dimensions_and_frames()
    {
        using var folder = new TempDir();
        using var destination = new TempDir();
        using var tools = LocalAudioTools.Open(DirectoryPath);
        var movie = await FixtureAsync(folder, "mp4", longClip: true);
        var bytes = File.ReadAllBytes(movie);
        var video = tools.CreateVideoConverter(AlwaysAllowGate.Instance);
        var pipeline = new MediaBatchPipeline(tools.Converter, video, new SafeOutputFileFactory(), 2);
        var probe = tools.Converter.Probe;
        var files = await SelectionInspector.InspectAsync([movie], CancellationToken.None, probe.ProbeAsync);
        var menu = ToolWheelModel.Build(files, ToolCatalog.Build([]));
        Assert.Equal(6, menu.Items.Count);

        async Task<FileResult> Run(VideoTool tool, VideoPreset preset)
        {
            var item = Assert.Single(menu.Items, i => i.Video?.Tool == tool);
            var choice = new ToolChoice(item, null, Edit: new VideoEdit(tool, preset));
            var result = await pipeline.EditAsync(choice, files, OutputLocation.ChosenFolder, destination.Path,
                new Progress<BatchProgress>(), CancellationToken.None);
            return Assert.Single(result.Files);
        }

        async Task<string> Check(VideoTool tool, VideoPreset preset, int width, int height, bool sound)
        {
            var result = await Run(tool, preset);
            Assert.Null(result.Error);
            Assert.Equal(FileOutcome.Succeeded, result.Outcome);
            using var source = SourceFile.OpenRead(result.OutputPath!);
            var info = await probe.ProbeAsync(source, CancellationToken.None);
            var frame = Assert.Single(info.Streams, s => s.Kind == MediaStreamKind.Video);
            Assert.Equal((width, height, sound), (frame.Width, frame.Height, info.HasAudio));
            return result.OutputPath!;
        }

        await Check(VideoTool.Resize, VideoPreset.Half, 80, 60, true);
        await Check(VideoTool.Crop, VideoPreset.Square, 120, 120, true);
        await Check(VideoTool.RemoveAudio, VideoPreset.Mute, 160, 120, false);
        var trimmed = await Check(VideoTool.Trim, VideoPreset.First5, 160, 120, true);
        var frame = await Run(VideoTool.ExtractFrame, VideoPreset.Second5);
        Assert.Null(frame.Error);
        using (var png = SourceFile.OpenRead(frame.OutputPath!))
        {
            Assert.Equal(ImageFormat.Png, (await FormatDetector.DetectAsync(png, CancellationToken.None)).Format);
        }

        using (var shortClip = SourceFile.OpenRead(trimmed))
        using (var temp = SafeOutputFile.Create(destination.Path))
        {
            var error = await Assert.ThrowsAsync<ConversionException>(() => video.EditAsync(shortClip, temp,
                new VideoEdit(VideoTool.ExtractFrame, VideoPreset.Second5), new Progress<ConversionProgress>(), CancellationToken.None));
            Assert.Equal(ConversionErrorCode.FrameUnavailable, error.Code);
        }

        var compressed = await Run(VideoTool.Compress, VideoPreset.Smallest);
        Assert.Null(compressed.Error);
        if (compressed.Outcome == FileOutcome.Skipped)
        {
            Assert.Equal(ToolSkip.NotSmaller, compressed.ToolSkip);
            Assert.Equal(5, destination.AllFiles().Length);
        }
        else
        {
            Assert.Equal(FileOutcome.Succeeded, compressed.Outcome);
            Assert.InRange(compressed.OutputLength, 1, bytes.Length - 1);
            Assert.Equal(6, destination.AllFiles().Length);
        }

        Assert.Equal(bytes, File.ReadAllBytes(movie));
    }
}

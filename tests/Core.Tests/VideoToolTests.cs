using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Tools;
using WheelConvt.Core.Wheel;

namespace WheelConvt.Core.Tests;

public class VideoToolTests
{
    private static readonly SelectedFile Silent = new("clip", false, DetectionResult.UnsupportedFormat("MP4"), Video: MediaHeader.Mp4);
    private static readonly SelectedFile Movie = Silent with { Audio = new AudioSource(MediaHeader.Mp4, true, 1) };

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    [InlineData(VideoTools.MaxMergeClips, true)]
    [InlineData(VideoTools.MaxMergeClips + 1, false)]
    public void Merge_requires_a_bounded_selection_of_videos(int count, bool available)
    {
        var files = Enumerable.Repeat(Silent, count).Append(new SelectedFile("folder", true, DetectionResult.Unrecognized)).ToList();
        var model = ToolWheelModel.Build(files, ToolCatalog.Build([]));
        var index = model.Items.ToList().FindIndex(item => item.Video?.Tool == VideoTool.Merge);
        Assert.Equal(available, index >= 0);
        if (available)
        {
            var session = new ToolWheelSession();
            session.SetModel(model);
            session.HoverTool(index);
            var choice = session.Apply()!;
            Assert.Equal(new VideoEdit(VideoTool.Merge, VideoPreset.Order), choice.Edit);
            Assert.Equal(count, choice.Item.FileIndexes.Count);
            Assert.Equal(SkipReason.Folder, Assert.Single(choice.Item.Skipped).Reason);
        }
    }

    [Fact]
    public void Mute_requires_audio_and_excludes_silent_clips()
    {
        var catalog = ToolCatalog.Build([]);
        Assert.Equal(5, ToolWheelModel.Build([Silent], catalog).Items.Count);
        var model = ToolWheelModel.Build([Silent, Movie], catalog);
        Assert.Equal(7, model.Items.Count);
        var mute = Assert.Single(model.Items, i => i.Video?.Tool == VideoTool.RemoveAudio);
        Assert.Equal([1], mute.FileIndexes);
        Assert.Equal(new SkippedFile(0, SkipReason.NoAudioTrack), Assert.Single(mute.Skipped));
        var sound = new SelectedFile("song", false, DetectionResult.UnsupportedFormat("WAV"), new AudioSource(MediaHeader.Wav, false, 0));
        Assert.Equal(WheelMessage.NoCommonTarget, ToolWheelModel.Build([Movie, sound], catalog).Message);
    }

    [Fact]
    public void All_video_presets_validate_with_exactly_one_tool_and_have_a_label()
    {
        var model = ToolWheelModel.Build([Movie, Silent], ToolCatalog.Build([]));
        Assert.Equal(Enum.GetValues<VideoPreset>().Length, model.Items.Sum(i => i.ChoiceCount));
        foreach (var item in model.Items)
        {
            Assert.False(item.CustomAvailable);
            Assert.NotEmpty(item.Label);
            Assert.NotEmpty(ToolNaming.Suffix(item.Video!.Tool));
            foreach (var preset in Enum.GetValues<VideoPreset>())
            {
                var edit = new VideoEdit(item.Video.Tool, preset);
                if (item.Video.Presets.Contains(preset))
                {
                    edit.Validate();
                }
                else
                {
                    Assert.Equal(ConversionErrorCode.InvalidToolSettings, Assert.Throws<ConversionException>(edit.Validate).Code);
                }
            }

            for (var i = 0; i < item.ChoiceCount; i++)
            {
                Assert.NotEmpty(item.PresetLabel(i));
            }
        }
    }
}

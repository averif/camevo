using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Tools;
using WheelConvt.Core.Wheel;

namespace WheelConvt.Core.Tests;

public class AudioToolTests
{
    private static readonly SelectedFile Track = new("a.wav", false, DetectionResult.UnsupportedFormat("WAV"), new AudioSource(MediaHeader.Wav, false, 0));

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    [InlineData(16, true)]
    [InlineData(17, false)]
    public void Only_eligible_tracks_count_toward_merge(int count, bool merge)
    {
        var files = Enumerable.Repeat(Track, count).Append(new SelectedFile("folder", true, DetectionResult.Unrecognized)).ToList();
        var menu = ToolWheelModel.Build(files, ToolCatalog.Build([]));
        Assert.Equal(merge, menu.Items.Any(i => i.Audio?.Tool == AudioTool.Merge));
        Assert.All(menu.Items, item =>
        {
            Assert.Equal(count, item.FileIndexes.Count);
            Assert.Equal(SkipReason.Folder, Assert.Single(item.Skipped).Reason);
        });
    }

    [Fact]
    public void Each_preset_belongs_to_one_tool_and_applies_from_the_wheel()
    {
        var menu = ToolWheelModel.Build([Track, Track], ToolCatalog.Build([]));
        Assert.Equal(Enum.GetValues<AudioPreset>().Length, menu.Items.Sum(i => i.ChoiceCount));
        for (int index = 0; index < menu.Items.Count; index++)
        {
            var item = menu.Items[index];
            for (int p = -1; p < item.ChoiceCount; p++)
            {
                var session = new ToolWheelSession();
                session.SetModel(menu);
                session.HoverTool(index);
                if (p >= 0)
                {
                    session.HoverPreset(p);
                }

                var choice = session.Apply()!;
                var edit = Assert.IsType<AudioEdit>(choice.Sound);
                edit.Validate();
                Assert.Equal(p < 0 ? item.DefaultPresetId : item.PresetId(p), choice.PresetId);
                Assert.Equal(edit.Tool == AudioTool.Merge, choice.IsMerge);
                Assert.Equal(edit.Tool == AudioTool.Compress ? AudioFormat.Mp3 : AudioFormat.Flac, edit.Output);
                Assert.False(string.IsNullOrWhiteSpace(item.PresetLabel(Math.Max(0, p))));
                foreach (var other in Enum.GetValues<AudioTool>().Where(t => t != edit.Tool))
                {
                    Assert.Throws<ConversionException>(() => new AudioEdit(other, edit.Preset).Validate());
                }
            }
        }
    }
}

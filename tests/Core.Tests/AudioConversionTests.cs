using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Output;

namespace WheelConvt.Core.Tests;

public class AudioConversionTests
{
    private static readonly MediaInfo Mixed = MediaInfo.Parse("""
        {"streams":[
            {"index":0,"codec_type":"video","codec_name":"h264","width":320,"height":180,"disposition":{"attached_pic":0}},
            {"index":1,"codec_type":"audio","codec_name":"aac"},
            {"index":2,"codec_type":"audio","codec_name":"mp3"}
        ]}
        """u8.ToArray());

    [Fact]
    public void Audio_pairs_are_unique_and_wma_is_input_only()
    {
        var pairs = AudioConversion.Pairs.Where(p => !p.HasVideo).ToArray();
        Assert.Equal(49, pairs.Distinct().Count());
        Assert.Equal(49, pairs.Length);
        Assert.All(pairs, p => Assert.NotEqual(p.From, p.To.Header()));
        Assert.Equal(7, pairs.Count(p => p.From == MediaHeader.Asf));
        Assert.Equal(7, Enum.GetValues<AudioFormat>().Select(f => f.Extension()).Distinct().Count());
    }

    [Fact]
    public void Video_extraction_selects_first_audio_track_and_only_offers_mp3()
    {
        var video = AudioConversion.Pairs.Where(p => p.HasVideo).ToArray();
        Assert.Equal(6, video.Length);
        foreach (var pair in video)
        {
            Assert.Equal(AudioFormat.Mp3, pair.To);
            Assert.Equal(1, AudioConversion.SelectStream(pair.From, Mixed, pair.To));
            Assert.Throws<ConversionException>(() => AudioConversion.SelectStream(pair.From, Mixed, AudioFormat.Wav));
        }
    }

    [Fact]
    public void Audio_only_mp4_is_treated_as_m4a_and_cannot_convert_to_itself()
    {
        var audio = MediaInfo.Parse("""{"streams":[{"index":0,"codec_type":"audio","codec_name":"aac"}]}"""u8.ToArray());
        Assert.Equal(0, AudioConversion.SelectStream(MediaHeader.Mp4, audio, AudioFormat.Flac));
        Assert.Throws<ConversionException>(() => AudioConversion.SelectStream(MediaHeader.Mp4, audio, AudioFormat.M4A));
        Assert.Throws<ConversionException>(() => AudioConversion.SelectStream(MediaHeader.Asf, audio, AudioFormat.Wav));
    }

    [Fact]
    public void Output_naming_avoids_the_source_even_with_a_misleading_extension()
    {
        var folder = Path.GetTempPath();
        Assert.Equal(Path.Combine(folder, "audio.mp3"), OutputNamer.Candidates(Path.Combine(folder, ".wav"), folder, AudioFormat.Mp3).First());
        var original = Path.Combine(folder, "concert.MP3");
        Assert.Equal(Path.Combine(folder, "concert (1).mp3"), OutputNamer.Candidates(original, folder, AudioFormat.Mp3).First());
    }
}

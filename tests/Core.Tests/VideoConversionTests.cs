using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Output;

namespace WheelConvt.Core.Tests;

public class VideoConversionTests
{
    [Fact]
    public void Only_approved_non_identity_pairs_are_declared()
    {
        var pairs = VideoConversion.Pairs;
        Assert.Equal(30, pairs.Count);
        Assert.Equal(30, pairs.Distinct().Count());
        Assert.All(pairs, p => Assert.NotEqual(p.From, p.To.Header()));
        Assert.Equal(5, pairs.Count(p => p.From == MediaHeader.Avi));
        Assert.Equal(5, pairs.Count(p => p.From == MediaHeader.Asf));
        Assert.Equal(5, pairs.Select(p => p.To).Distinct().Count());
        Assert.DoesNotContain(pairs, p => p.To.Header() is MediaHeader.Avi or MediaHeader.Asf);
    }

    [Fact]
    public void First_real_video_and_audio_tracks_are_selected_and_gif_is_silent()
    {
        var info = MediaInfo.Parse("""
            {"streams":[
                {"index":0,"codec_type":"video","disposition":{"attached_pic":1}},
                {"index":1,"codec_type":"audio","codec_name":"aac"},
                {"index":2,"codec_type":"video","codec_name":"h264","width":321,"height":241,"disposition":{"attached_pic":0}},
                {"index":3,"codec_type":"audio","codec_name":"mp3"}
            ]}
            """u8.ToArray());
        Assert.Equal(new VideoTracks(2, 1), VideoConversion.SelectTracks(MediaHeader.QuickTime, info, VideoFormat.WebM));
        Assert.Equal(new VideoTracks(2, null), VideoConversion.SelectTracks(MediaHeader.QuickTime, info, VideoFormat.Gif));
        Assert.Throws<ConversionException>(() => VideoConversion.SelectTracks(MediaHeader.QuickTime, info, VideoFormat.Mov));
    }

    [Fact]
    public void Audio_only_container_and_cover_art_are_not_movies()
    {
        var info = MediaInfo.Parse("""
            {"streams":[{"index":0,"codec_type":"video","disposition":{"attached_pic":1}},
                        {"index":1,"codec_type":"audio","codec_name":"aac"}]}
            """u8.ToArray());
        Assert.Throws<ConversionException>(() => VideoConversion.SelectTracks(MediaHeader.Mp4, info, VideoFormat.Mkv));
        var folder = Path.GetTempPath();
        var original = Path.Combine(folder, "movie.MOV");
        Assert.Equal(Path.Combine(folder, "movie (1).mov"), OutputNamer.Candidates(original, folder, VideoFormat.Mov).First());
    }
}

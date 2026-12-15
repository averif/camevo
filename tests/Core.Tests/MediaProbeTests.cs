using System.Text;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;

namespace WheelConvt.Core.Tests;

public class MediaProbeTests
{
    private const string Audio = """{"index":0,"codec_type":"audio","codec_name":"aac"}""";
    private const string Video = """{"index":1,"codec_type":"video","codec_name":"h264","width":640,"height":360,"disposition":{"attached_pic":0}}""";

    private static MediaInfo Parse(string streams) =>
        MediaInfo.Parse(Encoding.UTF8.GetBytes($$"""{"streams":[{{streams}}]}"""));

    [Theory]
    [InlineData(90, 360, 640)]
    [InlineData(-90, 360, 640)]
    [InlineData(270, 360, 640)]
    [InlineData(180, 640, 360)]
    [InlineData(0, 640, 360)]
    public void Display_size_accounts_for_rotation_without_changing_encoded_size(int angle, int width, int height)
    {
        var stream = Video[..^1] + ",\"side_data_list\":[{},{\"rotation\":" + angle.ToString(System.Globalization.CultureInfo.InvariantCulture) + "}]}";
        var frame = Assert.Single(Parse(stream).Streams);
        Assert.Equal((640, 360), (frame.Width, frame.Height));
        Assert.Equal((width, height), frame.DisplaySize);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[{\"rotation\":\"90\"}]")]
    [InlineData("[{\"rotation\":4294967296}]")]
    public void Malformed_rotation_is_a_typed_error(string data)
    {
        var stream = Video[..^1] + ",\"side_data_list\":" + data + "}";
        Assert.Equal(ConversionErrorCode.Corrupt, Assert.Throws<ConversionException>(() => Parse(stream)).Code);
    }

    [Fact]
    public void Audio_plus_cover_art_is_audio_only()
    {
        var result = Parse(Audio + "," + Video.Replace("pic\":0", "pic\":1", StringComparison.Ordinal));
        Assert.True(result.HasAudio);
        Assert.False(result.HasVideo);
        Assert.Equal("aac", Assert.Single(result.Streams).Codec);
    }

    [Fact]
    public void Silent_video_is_identified_without_an_audio_track()
    {
        var result = Parse(Video);
        Assert.True(result.HasVideo);
        Assert.False(result.HasAudio);
    }

    [Theory]
    [InlineData(30001, 1)]
    [InlineData(20000, 20000)]
    [InlineData(int.MaxValue, int.MaxValue)]
    public void Rejects_excessive_frame_sizes(int width, int height)
    {
        var stream = Video.Replace("640", width.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("360", height.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
        Assert.Equal(ConversionErrorCode.TooLarge, Assert.Throws<ConversionException>(() => Parse(stream)).Code);
    }

    [Fact]
    public void Keeps_audio_and_video_stream_indexes_but_ignores_subtitles()
    {
        var result = Parse(Video + "," + Audio + """,{"index":2,"codec_type":"subtitle"}""");
        Assert.True(result.HasAudio);
        Assert.True(result.HasVideo);
        Assert.Equal(1, result.Streams[0].Index);
        Assert.Equal(640, result.Streams[0].Width);
        Assert.Equal(360, result.Streams[0].Height);
        Assert.Equal(0, result.Streams[1].Index);
        Assert.Equal(2, result.Streams.Count);
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("42")]
    [InlineData(Audio + "," + Audio)]
    [InlineData("""{"index":0,"index":1,"codec_type":"audio","codec_name":"aac"}""")]
    [InlineData("""{"index":0,"codec_type":"audio","codec_name":null}""")]
    [InlineData("""{"index":0,"codec_type":"subtitle"}""")]
    [InlineData("""{"index":2147483648,"codec_type":"audio","codec_name":"aac"}""")]
    [InlineData("""{"index":-1,"codec_type":"audio","codec_name":"aac"}""")]
    [InlineData("""{"index":0,"codec_type":"audio","codec_name":"../a"}""")]
    [InlineData("""{"index":0,"codec_type":"video","codec_name":"h264","width":1,"height":1}""")]
    [InlineData("""{"index":0,"codec_type":"video","codec_name":"h264","width":0,"height":1,"disposition":{"attached_pic":0}}""")]
    [InlineData("""{"index":0,"codec_type":"video","codec_name":"h264","width":1,"height":1,"disposition":{"attached_pic":2}}""")]
    public void Rejects_unusable_or_inconsistent_streams(string streams) =>
        Assert.Throws<ConversionException>(() => Parse(streams));

    [Fact]
    public void Limits_untrusted_output_before_parsing()
    {
        var bytes = new byte[MediaInfo.MaxReportBytes + 1];
        Assert.Equal(ConversionErrorCode.TooLarge, Assert.Throws<ConversionException>(() => MediaInfo.Parse(bytes)).Code);
        Assert.Throws<ConversionException>(() => MediaInfo.Parse("{"u8.ToArray()));
        var many = string.Join(",", Enumerable.Repeat(Audio, MediaInfo.MaxStreams + 1));
        Assert.Equal(ConversionErrorCode.TooLarge, Assert.Throws<ConversionException>(() => Parse(many)).Code);
    }
}

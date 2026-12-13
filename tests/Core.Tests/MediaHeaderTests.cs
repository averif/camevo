using System.Text;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Wheel;

namespace WheelConvt.Core.Tests;

public class MediaHeaderTests
{
    private static byte[] Bytes(string value) => Encoding.Latin1.GetBytes(value);

    [Theory]
    [InlineData("RIFF$\0\0\0WAVEfmt \u0010\0\0\0", MediaHeader.Wav)]
    [InlineData("RIFF$\0\0\0AVI LIST\u0010\0\0\0hdrl", MediaHeader.Avi)]
    [InlineData("FORM\0\0\0*AIFFCOMM\0\0\0\u0012", MediaHeader.Aiff)]
    [InlineData("FORM\0\0\0*AIFCFVER\0\0\0\u0004", MediaHeader.Aiff)]
    [InlineData("fLaC\u0080\0\0\u0022", MediaHeader.Flac)]
    [InlineData("GIF89a", MediaHeader.Gif)]
    [InlineData("GIF87a", MediaHeader.Gif)]
    [InlineData("\0\0\0\u0010ftypM4A \0\0\0\0", MediaHeader.M4A)]
    [InlineData("\0\0\0\u0010ftypqt  \0\0\0\0", MediaHeader.QuickTime)]
    [InlineData("\0\0\0\u0010ftypmp42\0\0\0\0", MediaHeader.Mp4)]
    [InlineData("\0\0\0\u0010ftypisom\0\0\0\0", MediaHeader.Mp4)]
    [InlineData("\u001aE\u00df\u00a3\u008bB\u0082\u0088matroska", MediaHeader.Matroska)]
    [InlineData("\u001aE\u00df\u00a3\u0040\u000bB\u0086\u0081\u0001B\u0082\u0084webm", MediaHeader.WebM)]
    public void Media_is_identified_but_never_routed_as_an_image(string header, MediaHeader expected)
    {
        var result = FormatDetector.Detect(Bytes(header));
        Assert.Equal(expected, result.Media);
        Assert.Equal(DetectionOutcome.Unsupported, result.Outcome);
        Assert.Null(result.Format);
    }

    [Fact]
    public void Asf_header_does_not_guess_audio_or_video()
    {
        var asf = Convert.FromHexString("3026B2758E66CF11A6D900AA0062CE6C");
        Assert.Equal(MediaHeader.Asf, FormatDetector.Detect(asf).Media);
    }

    [Fact]
    public void Ogg_identification_uses_the_first_packet_only()
    {
        byte[] header = [.. "OggS"u8, 0, 2, .. new byte[20], 1, 8];
        Assert.Equal(MediaHeader.Opus, FormatDetector.Detect([.. header, .. "OpusHead"u8]).Media);
        Assert.Equal(MediaHeader.Ogg, FormatDetector.Detect([.. header, .. "12345678OpusHead"u8]).Media);
        header[27] = 1;
        Assert.Equal(MediaHeader.Ogg, FormatDetector.Detect([.. header, .. "OpusHead"u8]).Media);
        header[26] = 255;
        Assert.Null(FormatDetector.Detect(header).Media);
    }

    [Fact]
    public void Layer_three_frames_with_and_without_id3()
    {
        byte[] frame = [0xff, 0xfb, 0x90, 0x64, .. new byte[413]];
        byte[] tag = [.. "ID3"u8, 4, 0, 0, 0, 0, 0, 2, 0, 0];
        Assert.Equal(MediaHeader.Mp3, FormatDetector.Detect([.. frame, .. frame]).Media);
        Assert.Equal(MediaHeader.Mp3, FormatDetector.Detect([.. tag, .. frame, .. frame]).Media);
        Assert.Equal(MediaHeader.Id3, FormatDetector.Detect(tag).Media);
        Assert.Null(FormatDetector.Detect(frame).Media);
        Assert.Null(FormatDetector.Detect([.. frame, 0xff, 0xfb, 0x94, 0]).Media);
    }

    [Theory]
    [InlineData(0xfb, 0x92, 418)]
    [InlineData(0xf3, 0x80, 208)]
    [InlineData(0xe3, 0x80, 417)]
    public void Variable_bitrate_frames_allow_padding_and_lower_sample_rates(byte version, byte rate, int length)
    {
        byte[] stream = [0xff, version, rate, 0, .. new byte[length - 4], 0xff, version, 0xa0, 0];
        Assert.Equal(MediaHeader.Mp3, FormatDetector.Detect(stream).Media);
        for (var count = 0; count < stream.Length; count++)
        {
            Assert.Null(FormatDetector.Detect(stream.AsSpan(0, count)).Media);
        }
    }

    [Fact]
    public async Task Oversized_metadata_never_extends_the_read_window()
    {
        byte[] tag = [.. "ID3"u8, 4, 0, 0, 127, 127, 127, 127];
        using var stream = new MemoryStream([.. tag, .. new byte[FormatDetector.HeaderLength]]);
        var result = await FormatDetector.DetectAsync(stream, CancellationToken.None);
        Assert.Equal(MediaHeader.Id3, result.Media);
        Assert.Equal(FormatDetector.HeaderLength, stream.Position);
    }

    [Theory]
    [InlineData("RIFF$\0\0\0WAVEfmt ")]
    [InlineData("ID3\u0004\0\0\u0080\0\0\0")]
    [InlineData("fLaC\0\0\0\0")]
    [InlineData("\u001aE\u00df\u00a3\u0089\u00ec\u0087B\u0082\u0084webm")]
    [InlineData("\u001aE\u00df\u00a3\u00ffB\u0082\u0084webm")]
    [InlineData("\u001aE\u00df\u00a3\u0087B\u0082\u0088webm")]
    [InlineData("\0\0\0\u0014ftypisom\0\0\0\0avif")]
    [InlineData("\0\0\0\u0014ftypisom\0\0\0\0heic")]
    public void Malformed_headers_and_image_brands_get_no_media_hint(string header) =>
        Assert.Null(FormatDetector.Detect(Bytes(header)).Media);

    [Fact]
    public async Task Selection_uses_content_and_keeps_media_off_the_wheel()
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.jpg");
        try
        {
            await File.WriteAllBytesAsync(path, Bytes("fLaC\0\0\0\u0022"));
            var selection = await SelectionInspector.InspectAsync([path], CancellationToken.None);
            Assert.Equal(MediaHeader.Flac, Assert.Single(selection).Detection.Media);
            var wheel = WheelModel.Build(selection, CapabilityMatrix.Build([]));
            Assert.Equal(SkipReason.UnsupportedFormat, Assert.Single(wheel.Unsupported).Reason);
            Assert.Empty(wheel.Items);
        }
        finally
        {
            File.Delete(path);
        }
    }
}

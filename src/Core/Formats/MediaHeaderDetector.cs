using System.Buffers.Binary;

namespace WheelConvt.Core.Formats;

/// <summary>Header evidence only. A sandboxed probe must confirm the actual streams and codecs.</summary>
public enum MediaHeader
{
    Mp3,
    Id3,
    M4A,
    Wav,
    Flac,
    Ogg,
    Opus,
    Aiff,
    Asf,
    Mp4,
    QuickTime,
    Matroska,
    WebM,
    Gif,
    Avi,
}

/// <summary>Operates only on the bounded prefix supplied by FormatDetector.</summary>
internal static class MediaHeaderDetector
{
    private static readonly byte[] AsfHeader = Convert.FromHexString("3026B2758E66CF11A6D900AA0062CE6C");

    internal static MediaHeader? Detect(ReadOnlySpan<byte> header)
    {
        if (header.StartsWith("GIF87a"u8) || header.StartsWith("GIF89a"u8))
        {
            return MediaHeader.Gif;
        }

        if (header.StartsWith(AsfHeader))
        {
            return MediaHeader.Asf;
        }

        // Require the first chunk header as well as the RIFF/FORM type.
        if (header.Length >= 20 && header.StartsWith("RIFF"u8) && BinaryPrimitives.ReadUInt32LittleEndian(header[4..]) >= 12)
        {
            var form = header[8..12];
            if (form.SequenceEqual("WAVE"u8))
            {
                return MediaHeader.Wav;
            }

            return form.SequenceEqual("AVI "u8) ? MediaHeader.Avi : null;
        }

        if (header.Length >= 20 && header.StartsWith("FORM"u8) && BinaryPrimitives.ReadUInt32BigEndian(header[4..]) >= 12
            && (header[8..12].SequenceEqual("AIFF"u8) || header[8..12].SequenceEqual("AIFC"u8)))
        {
            return MediaHeader.Aiff;
        }

        // FLAC begins with a 34-byte STREAMINFO block. Bit 7 means last metadata block.
        if (header.Length >= 8 && header.StartsWith("fLaC"u8) && (header[4] & 0x7f) == 0 && header[5..8].SequenceEqual((ReadOnlySpan<byte>)[0, 0, 34]))
        {
            return MediaHeader.Flac;
        }

        if (header.StartsWith("OggS"u8))
        {
            // Version zero, beginning of stream. The segment table precedes the first packet.
            if (header.Length < 28 || header[4] != 0 || header[5] != 2 || header[26] == 0 || header.Length < 27 + header[26])
            {
                return null;
            }

            var payload = header[(27 + header[26])..];
            return header[27] >= 8 && payload.StartsWith("OpusHead"u8) ? MediaHeader.Opus : MediaHeader.Ogg;
        }

        if (header.StartsWith((ReadOnlySpan<byte>)[0x1a, 0x45, 0xdf, 0xa3]))
        {
            return DetectEbml(header[4..]);
        }

        return DetectMp3(header);
    }

    private static MediaHeader? DetectMp3(ReadOnlySpan<byte> header)
    {
        MediaHeader? tag = null;
        if (header.StartsWith("ID3"u8))
        {
            if (header.Length < 10 || header[3] is < 2 or > 4 || header[4] == 255 ||
                (header[6] | header[7] | header[8] | header[9]) >= 128)
            {
                return null;
            }

            // ID3 sizes use seven bits per byte. Never follow a tag past the inspection window.
            var size = (header[6] << 21) | (header[7] << 14) | (header[8] << 7) | header[9];
            var offset = size + (header[3] == 4 && (header[5] & 0x10) != 0 ? 20 : 10);
            if (offset >= header.Length)
            {
                return MediaHeader.Id3;
            }

            header = header[offset..];
            tag = MediaHeader.Id3;
        }

        // Two compatible frames avoid treating random sync bytes or AAC as MP3.
        var length = LayerThreeLength(header);
        if (length == 0 || length > header.Length - 4)
        {
            return tag;
        }

        var next = header[length..];
        return LayerThreeLength(next) > 0 && (header[1] & 0xfe) == (next[1] & 0xfe)
            && (header[2] & 0x0c) == (next[2] & 0x0c) ? MediaHeader.Mp3 : tag;
    }

    private static int LayerThreeLength(ReadOnlySpan<byte> frame)
    {
        if (frame.Length < 4 || frame[0] != 0xff || (frame[1] & 0xe6) != 0xe2)
        {
            return 0;
        }

        var version = (frame[1] >> 3) & 3;
        var rateIndex = (frame[2] >> 2) & 3;
        var bitrateIndex = frame[2] >> 4;
        if (version == 1 || rateIndex == 3 || bitrateIndex is 0 or 15 || (frame[3] & 3) == 2)
        {
            return 0;
        }

        ReadOnlySpan<int> rates = [44100, 48000, 32000];
        ReadOnlySpan<int> mpeg1 = [0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320];
        ReadOnlySpan<int> mpeg2 = [0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160];
        var kbps = version == 3 ? mpeg1[bitrateIndex] : mpeg2[bitrateIndex];
        var padding = (frame[2] >> 1) & 1;
        // MPEG-2 halves both the sample rate and samples per frame. MPEG-2.5 halves the rate again.
        return 144000 * kbps / (rates[rateIndex] / (version == 0 ? 2 : 1)) + padding;
    }

    private static MediaHeader? DetectEbml(ReadOnlySpan<byte> data)
    {
        if (!ReadSize(ref data, out var size))
        {
            return null;
        }

        // Walk direct children only. A DocType signature inside a different element is just data.
        data = data[..size];
        while (!data.IsEmpty)
        {
            var idLength = VintWidth(data[0]);
            if (idLength is 0 or > 4 || data.Length < idLength)
            {
                return null;
            }

            var isDocType = data[..idLength].SequenceEqual((ReadOnlySpan<byte>)[0x42, 0x82]);
            data = data[idLength..];
            if (!ReadSize(ref data, out var length))
            {
                return null;
            }

            if (isDocType)
            {
                var name = data[..length];
                if (name.SequenceEqual("webm"u8))
                {
                    return MediaHeader.WebM;
                }

                return name.SequenceEqual("matroska"u8) ? MediaHeader.Matroska : null;
            }

            data = data[length..];
        }

        return null;
    }

    // Width includes the marker bit. Shift the first byte to the top of a 32-bit word.
    private static int VintWidth(byte first) =>
        first == 0 ? 0 : System.Numerics.BitOperations.LeadingZeroCount((uint)first << 24) + 1;

    private static bool ReadSize(ref ReadOnlySpan<byte> data, out int size)
    {
        size = 0;
        var width = data.IsEmpty ? 0 : VintWidth(data[0]);
        if (width == 0 || width > data.Length)
        {
            return false;
        }

        long value = data[0] & (0xff >> width);
        for (var i = 1; i < width; i++)
        {
            value = (value << 8) | data[i];
        }

        data = data[width..];
        if (value > data.Length || value == (1L << (7 * width)) - 1)
        {
            return false;
        }

        size = (int)value;
        return true;
    }
}

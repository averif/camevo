namespace WheelConvt.Core.Formats;

/// <summary>Audio output profiles. WMA is input-only, represented by ASF with a WMA stream.</summary>
public enum AudioFormat
{
    Mp3,
    M4A,
    Wav,
    Flac,
    Ogg,
    Opus,
    Aiff,
}

public static class AudioFormatInfo
{
    public static string Extension(this AudioFormat format) => format.Header().ToString().ToLowerInvariant();

    public static MediaHeader Header(this AudioFormat format) => format switch
    {
        AudioFormat.Mp3 => MediaHeader.Mp3,
        AudioFormat.M4A => MediaHeader.M4A,
        AudioFormat.Wav => MediaHeader.Wav,
        AudioFormat.Flac => MediaHeader.Flac,
        AudioFormat.Ogg => MediaHeader.Ogg,
        AudioFormat.Opus => MediaHeader.Opus,
        AudioFormat.Aiff => MediaHeader.Aiff,
        _ => throw new ArgumentOutOfRangeException(nameof(format)),
    };
}

using WheelConvt.Core.Formats;

namespace WheelConvt.Core.Tools;

/// <summary>Which format a tool writes. Same-format tools keep the input's format unless it can't be
/// written; then they fall back (decision log, Phase 2 Q2) and the notification says so.</summary>
public static class ToolOutput
{
    public static ImageFormat FormatFor(ToolOutputRule rule, ImageFormat input) => rule switch
    {
        ToolOutputRule.Pdf => ImageFormat.Pdf,
        ToolOutputRule.SameFormat => input switch
        {
            ImageFormat.Heic => ImageFormat.Jpeg, // HEIC output is disabled pending a licensing decision
            ImageFormat.Bmp or ImageFormat.Svg => ImageFormat.Png, // input-only formats (SPEC 2.2)
            ImageFormat.Pdf => throw new ArgumentOutOfRangeException(nameof(input), input, "PDF is not an image tool input."),
            _ => input,
        },
        _ => throw new ArgumentOutOfRangeException(nameof(rule), rule, null),
    };

    public static bool FormatChanges(ToolOutputRule rule, ImageFormat input) =>
        rule == ToolOutputRule.SameFormat && FormatFor(rule, input) != input;
}

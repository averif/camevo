using System.Windows.Media;

namespace WheelConvt.App.Wheel;

/// <summary>24-unit line icons. Reuse frozen paths for the lifetime of the wheel.</summary>
internal sealed record WheelGlyph(Geometry Shape, Brush Color)
{
    private const string Photo = "M5 3H19Q21 3 21 5V19Q21 21 19 21H5Q3 21 3 19V5Q3 3 5 3Z M3.6 20.4L13.6 10.4Q15 9 16.4 10.4L21 15 M10 8.5A1.5 1.5 0 1 1 7 8.5A1.5 1.5 0 1 1 10 8.5Z";
    private const string Sheet = "M14 2H6Q4 2 4 4V20Q4 22 6 22H18Q20 22 20 20V8L14 2V6Q14 8 16 8H20 ";
    private const string Picture = Sheet + "M8 22L15 15Q16.5 13.5 18 15L20 17 M11 11A1.8 1.8 0 1 1 7.4 11A1.8 1.8 0 1 1 11 11Z";
    private const string Document = Sheet + "M8 10H11M8 14H16M8 18H16";
    private const string Layers = "M2 7L12 2L22 7L12 12Z M2 12L12 17L22 12 M2 17L12 22L22 17";
    private const string Music = "M9 17V5L21 2V14 M9 17A3.5 3 0 1 1 2 17A3.5 3 0 1 1 9 17Z M21 14A3.5 3 0 1 1 14 14A3.5 3 0 1 1 21 14Z";
    private const string Film = "M4 3H20Q22 3 22 5V19Q22 21 20 21H4Q2 21 2 19V5Q2 3 4 3Z M10 8L16 12L10 16Z";
    private const string Copy = "M10 9H20Q22 9 22 11V20Q22 22 20 22H10Q8 22 8 20V11Q8 9 10 9Z M5 15H4Q2 15 2 13V4Q2 2 4 2H13Q15 2 15 4V6";
    private static readonly string[] Colors = ["#428bf6", "#ff692a", "#17ac81", "#ed5357", "#9669e7", "#e99a20"];

    public static WheelGlyph For(string id, int index)
    {
        var (path, color) = id switch
        {
            "WheelItem_PNG" => (Photo, 0),
            "WheelItem_JPG" => (Picture, 1),
            "WheelItem_WEBP" => (Layers, 2),
            "WheelItem_PDF" => (Document, 3),
            "WheelItem_TIFF" => (Picture, 4),
            "WheelItem_AVIF" => (Photo, 5),
            "WheelItem_MP3" or "WheelItem_WAV" or "WheelItem_FLAC" or "WheelItem_M4A" or "WheelItem_OPUS" or "WheelItem_OGG" or "WheelItem_AIFF" or "WheelItem_AIF" => (Music, index),
            "WheelItem_MP4" or "WheelItem_MOV" or "WheelItem_MKV" or "WheelItem_WEBM" or "WheelItem_GIF" => (Film, index),
            "WheelTool_Compress" or "WheelTool_AudioCompress" or "WheelTool_VideoCompress" or "WheelTool_PdfCompress" =>
                ("M3 3L9 9M3 9H9V3M21 21L15 15M21 15H15V21", index),
            "WheelTool_Resize" or "WheelTool_VideoResize" => ("M3 9V3H9M3 3L10 10M21 15V21H15M21 21L14 14", index),
            "WheelTool_Crop" or "WheelTool_VideoCrop" => ("M6 2V18H22M2 6H18V22", index),
            "WheelTool_RotateFlip" or "WheelTool_PdfRotate" => ("M3 4V10H9M3 10A9 9 0 1 1 5 18", index),
            "WheelTool_StripMetadata" => ("M3 3L21 21M6 6Q1 11 12 22L16 18M10 3Q21 1 18 13", index),
            "WheelTool_Combine" or "WheelTool_PdfMerge" or "WheelTool_VideoMerge" or "WheelTool_AudioMerge" => (Layers, index),
            "WheelTool_VideoExtractFrame" => (Photo, index),
            "WheelTool_PdfSecurity" => ("M5 10H19V21H5Z M8 10V7A4 4 0 1 1 16 7V10M12 14V17", index),
            "WheelTool_Pack" or "WheelTool_Extract" or "WheelItem_ZIP" => ("M3 3H21V8H3Z M5 8V21H19V8 M10 12H14", index),
            "WheelTool_AudioNormalize" => (Music, index),
            "WheelAction_Share" => ("M12 15V2M7 7L12 2L17 7M4 11V20Q4 22 6 22H18Q20 22 20 20V11", index),
            "WheelAction_Copy" => (Copy, index),
            "WheelAction_Float" => (Layers, index),
            "WheelAction_Move" => ("M2 6H10L13 9H22V21H2Z M7 15H17M14 12L17 15L14 18", index),
            "WheelAction_CopyPath" => ("M9 15L15 9M8 11L5 14A4 4 0 0 0 11 20L14 17M16 13L19 10A4 4 0 0 0 13 4L10 7", index),
            "WheelAction_Terminal" => ("M4 5L11 12L4 19M13 19H21", index),
            _ => (Document, index),
        };
        var shape = Geometry.Parse(path);
        shape.Freeze();
        var brush = (SolidColorBrush)new BrushConverter().ConvertFromInvariantString(Colors[color % Colors.Length])!;
        brush.Freeze();
        return new WheelGlyph(shape, brush);
    }
}

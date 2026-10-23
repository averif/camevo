using WheelConvt.Core.Formats;
using WheelConvt.Core.Tools;

namespace WheelConvt.Engines.Images;

/// <summary>
/// The six image tools (SPEC 2.3) as data: inputs, output rule, file counts and presets. The File
/// tools wheel and docs/CONVERSION_MATRIX.md are generated from this (PHASE2_PLAN.md sections 1, 2, 5).
/// </summary>
public static class ImageToolDeclarations
{
    private static readonly ImageFormat[] AllInputs =
        [ImageFormat.Jpeg, ImageFormat.Png, ImageFormat.WebP, ImageFormat.Heic, ImageFormat.Tiff, ImageFormat.Avif, ImageFormat.Svg, ImageFormat.Bmp];

    // SVG is a vector format: rasterizing it can't make it smaller, and its metadata isn't EXIF.
    private static readonly ImageFormat[] RasterInputs =
        [ImageFormat.Jpeg, ImageFormat.Png, ImageFormat.WebP, ImageFormat.Heic, ImageFormat.Tiff, ImageFormat.Avif, ImageFormat.Bmp];

    // BMP has no metadata to strip.
    private static readonly ImageFormat[] MetadataInputs =
        [ImageFormat.Jpeg, ImageFormat.Png, ImageFormat.WebP, ImageFormat.Heic, ImageFormat.Tiff, ImageFormat.Avif];

    /// <summary>Same-format tools have no file-count limit, like conversions.</summary>
    private const int Unlimited = int.MaxValue;

    /// <summary>Combine limit (PHASE2_PLAN.md section 6).</summary>
    public const int MaxCombineImages = 500;

    public static IReadOnlyList<ToolDeclaration> All { get; } =
    [
        new(
            ImageToolId.Compress,
            RasterInputs,
            ToolOutputRule.SameFormat,
            1,
            Unlimited,
            [
                new("smaller", CompressParameters.Level(CompressLevel.Smaller)),
                new("smallest", CompressParameters.Level(CompressLevel.Smallest)),
            ],
            DefaultPresetId: "smaller",
            HasCustom: true,
            CustomSingleFileOnly: false),
        new(
            ImageToolId.Resize,
            AllInputs,
            ToolOutputRule.SameFormat,
            1,
            Unlimited,
            [
                new("50%", ResizeParameters.Percent(50)),
                new("25%", ResizeParameters.Percent(25)),
                new("3840", ResizeParameters.LongEdge(3840)),
                new("1920", ResizeParameters.LongEdge(1920)),
                new("1280", ResizeParameters.LongEdge(1280)),
                new("640", ResizeParameters.LongEdge(640)),
            ],
            DefaultPresetId: "1920",
            HasCustom: true,
            CustomSingleFileOnly: false),
        new(
            ImageToolId.Crop,
            AllInputs,
            ToolOutputRule.SameFormat,
            1,
            Unlimited,
            [
                new("1:1", CropParameters.Aspect(1, 1)),
                new("4:3", CropParameters.Aspect(4, 3)),
                new("3:2", CropParameters.Aspect(3, 2)),
                new("16:9", CropParameters.Aspect(16, 9)),
                new("9:16", CropParameters.Aspect(9, 16)),
            ],
            DefaultPresetId: "1:1",
            HasCustom: true,
            CustomSingleFileOnly: true),
        new(
            ImageToolId.RotateFlip,
            AllInputs,
            ToolOutputRule.SameFormat,
            1,
            Unlimited,
            [
                new("right", new RotateFlipParameters(RotateFlip.Rotate90Clockwise)),
                new("left", new RotateFlipParameters(RotateFlip.Rotate90CounterClockwise)),
                new("180", new RotateFlipParameters(RotateFlip.Rotate180)),
                new("flip-h", new RotateFlipParameters(RotateFlip.FlipHorizontal)),
                new("flip-v", new RotateFlipParameters(RotateFlip.FlipVertical)),
            ],
            DefaultPresetId: "right",
            HasCustom: false,
            CustomSingleFileOnly: false),
        new(
            ImageToolId.StripMetadata,
            MetadataInputs,
            ToolOutputRule.SameFormat,
            1,
            Unlimited,
            [new("strip", new StripMetadataParameters())],
            DefaultPresetId: "strip",
            HasCustom: false,
            CustomSingleFileOnly: false),
        new(
            ImageToolId.Combine,
            AllInputs,
            ToolOutputRule.Pdf,
            2,
            MaxCombineImages,
            [
                new("image", new CombineParameters(PdfPageSize.ImageSize)),
                new("a4", new CombineParameters(PdfPageSize.A4)),
                new("letter", new CombineParameters(PdfPageSize.Letter)),
            ],
            DefaultPresetId: "image",
            HasCustom: true,
            CustomSingleFileOnly: false),
    ];

    public static ToolCatalog Catalog() => ToolCatalog.Build(All);
}

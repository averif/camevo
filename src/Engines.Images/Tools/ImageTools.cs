using WheelConvt.Core.Tools;

namespace WheelConvt.Engines.Images.Tools;

/// <summary>The image tools the engine implements, by id. Combine arrives in slice T6; until then a
/// Combine job is refused as invalid settings.</summary>
public static class ImageTools
{
    public static IReadOnlyDictionary<ImageToolId, IImageTool> Implemented { get; } =
        new IImageTool[] { new CompressTool(), new ResizeTool(), new CropTool(), new RotateFlipTool(), new StripMetadataTool() }
            .ToDictionary(t => t.Declaration.Id);
}

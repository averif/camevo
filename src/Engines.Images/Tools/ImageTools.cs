using WheelConvt.Core.Tools;

namespace WheelConvt.Engines.Images.Tools;

/// <summary>The image tools the engine implements, by id (all six since slice T6).</summary>
public static class ImageTools
{
    public static IReadOnlyDictionary<ImageToolId, IImageTool> Implemented { get; } =
        new IImageTool[] { new CompressTool(), new ResizeTool(), new CropTool(), new RotateFlipTool(), new StripMetadataTool(), new CombineTool() }
            .ToDictionary(t => t.Declaration.Id);
}

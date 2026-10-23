using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Tools;
using WheelConvt.Core.Wheel;

namespace WheelConvt.Engines.Images.Tests;

/// <summary>Phase 2 T1: the real image tool declarations (PHASE2_PLAN.md sections 1, 2, 5).</summary>
public class ToolDeclarationTests
{
    private static readonly ToolCatalog Catalog = ImageToolDeclarations.Catalog();

    [Fact]
    public void All_six_tools_are_declared_in_wheel_order() =>
        Assert.Equal(
            [ImageToolId.Compress, ImageToolId.Resize, ImageToolId.Crop, ImageToolId.RotateFlip, ImageToolId.StripMetadata, ImageToolId.Combine],
            Catalog.Tools.Select(t => t.Id));

    [Fact]
    public void Every_tool_output_is_a_format_the_conversion_matrix_can_write()
    {
        var matrix = MatrixDocTests.Matrix();
        foreach (var tool in Catalog.Tools)
        {
            foreach (var input in tool.Inputs)
            {
                Assert.True(matrix.IsInput(input), $"{tool.Id} accepts {input}, which isn't a conversion input");
                var output = ToolOutput.FormatFor(tool.Output, input);
                Assert.True(
                    matrix.Pairs.Any(p => p.To == output && p.IsEnabled),
                    $"{tool.Id} would write {output} from {input}, which no enabled conversion writes");
            }
        }
    }

    [Fact]
    public void Tools_never_take_pdf_and_only_combine_writes_it()
    {
        Assert.All(Catalog.Tools, t => Assert.DoesNotContain(ImageFormat.Pdf, t.Inputs));
        Assert.Equal([ImageToolId.Combine], Catalog.Tools.Where(t => t.Output == ToolOutputRule.Pdf).Select(t => t.Id));
    }

    [Fact]
    public void Combine_needs_at_least_two_images_and_at_most_the_limit()
    {
        var combine = Catalog.Find(ImageToolId.Combine)!;
        Assert.Equal(2, combine.MinFiles);
        Assert.Equal(ImageToolDeclarations.MaxCombineImages, combine.MaxFiles);
    }

    [Fact]
    public void Crop_custom_is_single_file_only_and_resize_presets_never_upscale()
    {
        Assert.True(Catalog.Find(ImageToolId.Crop)!.CustomSingleFileOnly);
        Assert.All(
            Catalog.Find(ImageToolId.Resize)!.Presets.Select(p => (ResizeParameters)p.Parameters),
            p => Assert.True(p.Mode == ResizeMode.LongEdge || p.Value < 100, $"preset {p} would upscale"));
    }

    [Fact]
    public void A_single_heic_photo_gets_every_tool_except_combine()
    {
        var m = ToolWheelModel.Build([new SelectedFile("p.heic", false, DetectionResult.Of(ImageFormat.Heic))], Catalog);
        Assert.Equal(
            [ImageToolId.Compress, ImageToolId.Resize, ImageToolId.Crop, ImageToolId.RotateFlip, ImageToolId.StripMetadata],
            m.Items.Select(i => i.Tool));
    }

    [Fact]
    public void An_svg_gets_no_compress_or_strip()
    {
        var m = ToolWheelModel.Build([new SelectedFile("a.svg", false, DetectionResult.Of(ImageFormat.Svg))], Catalog);
        Assert.Equal([ImageToolId.Resize, ImageToolId.Crop, ImageToolId.RotateFlip], m.Items.Select(i => i.Tool));
    }

    [Fact]
    public void Every_tool_and_preset_has_a_label_and_a_file_name_suffix()
    {
        foreach (var t in Catalog.Tools)
        {
            Assert.False(string.IsNullOrWhiteSpace(ToolLabels.For(t.Id)));
            foreach (var p in t.Presets)
            {
                Assert.False(string.IsNullOrWhiteSpace(ToolLabels.For(p.Parameters)));
                Assert.StartsWith(" (", ToolNaming.Suffix(p.Parameters), StringComparison.Ordinal);
            }
        }
    }
}

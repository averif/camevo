using System.Buffers.Binary;
using System.Text;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Tools;
using WheelConvt.Engines.Images.Tools;
using static WheelConvt.Engines.Images.Tests.Fixtures;

namespace WheelConvt.Engines.Images.Tests;

/// <summary>
/// Found in Phase 2 T3: after ImageMagick auto-orients some EXIF orientations, the image keeps a
/// "page" (virtual canvas) offset. Pixels are right, but the offset can be written into the file:
/// PNG oFFs / vpAg chunks, TIFF XPosition / YPosition. Viewers that honour them would shift or pad
/// the picture. Every output of every orientation must carry no offset and no larger canvas.
/// Read independently of ImageMagick.
/// </summary>
public class PageOffsetTests
{
    /// <summary>PNG chunks that place the image on a canvas: oFFs (x, y offset) and ImageMagick's vpAg
    /// (virtual page width, height). Returns the problems found.</summary>
    private static List<string> PngCanvasProblems(byte[] png)
    {
        var problems = new List<string>();
        var width = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(16));
        var height = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(20));
        for (var pos = 8; pos + 12 <= png.Length;)
        {
            var len = (int)BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(pos));
            var type = Encoding.ASCII.GetString(png, pos + 4, 4);
            var data = png.AsSpan(pos + 8, len);
            if (type == "oFFs" && (BinaryPrimitives.ReadInt32BigEndian(data) != 0 || BinaryPrimitives.ReadInt32BigEndian(data[4..]) != 0))
            {
                problems.Add($"oFFs {BinaryPrimitives.ReadInt32BigEndian(data)},{BinaryPrimitives.ReadInt32BigEndian(data[4..])}");
            }

            if (type == "vpAg" && (BinaryPrimitives.ReadUInt32BigEndian(data) != width || BinaryPrimitives.ReadUInt32BigEndian(data[4..]) != height))
            {
                problems.Add($"vpAg {BinaryPrimitives.ReadUInt32BigEndian(data)}x{BinaryPrimitives.ReadUInt32BigEndian(data[4..])} for a {width}x{height} image");
            }

            pos += 12 + len;
        }

        return problems;
    }

    private static List<string> Problems(byte[] output, ImageFormat format) => format switch
    {
        ImageFormat.Png => PngCanvasProblems(output),
        ImageFormat.Tiff => [.. TiffTags.PagePositions(output).Where(p => p.X != 0 || p.Y != 0).Select(p => $"XPosition/YPosition {p.X},{p.Y}")],
        _ => [],
    };

    public static TheoryData<int, ImageFormat, ImageFormat> Cases()
    {
        var data = new TheoryData<int, ImageFormat, ImageFormat>();
        foreach (var o in Enumerable.Range(1, 8))
        {
            foreach (var from in new[] { ImageFormat.Jpeg, ImageFormat.Tiff, ImageFormat.WebP })
            {
                foreach (var to in new[] { ImageFormat.Png, ImageFormat.Tiff })
                {
                    if (from != to)
                    {
                        data.Add(o, from, to);
                    }
                }
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Conversions_write_no_page_offset_for_any_orientation(int orientation, ImageFormat from, ImageFormat to)
    {
        var (output, _) = await Engine.ConvertAsync(OrientationTests.Fixture(orientation, from), from, to);
        Assert.Empty(Problems(output, to));
    }

    [Theory]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    public async Task Tools_write_no_page_offset_for_side_swapping_orientations(int orientation)
    {
        foreach (var format in new[] { ImageFormat.Tiff })
        {
            foreach (var (tool, parameters) in new (IImageTool, ToolParameters)[]
            {
                (new RotateFlipTool(), new RotateFlipParameters(RotateFlip.FlipHorizontal)),
                (new ResizeTool(), ResizeParameters.Percent(50)),
                (new CropTool(), CropParameters.Rectangle(0, 0, 10, 10)),
                (new CompressTool(), CompressParameters.Level(CompressLevel.Smaller)),
                (new StripMetadataTool(), new StripMetadataParameters()),
            })
            {
                var (output, outcome) = await ToolRunner.RunAsync(tool, OrientationTests.Fixture(orientation, format), format, parameters);
                if (outcome.Skipped is null)
                {
                    Assert.True(Problems(output, format).Count == 0, $"{tool.Declaration.Id} o{orientation}: {string.Join("; ", Problems(output, format))}");
                }
            }
        }
    }
}

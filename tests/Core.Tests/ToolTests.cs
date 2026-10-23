using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Output;
using WheelConvt.Core.Tools;
using WheelConvt.Core.Wheel;

namespace WheelConvt.Core.Tests;

/// <summary>Phase 2 slice T1: the tool model, catalogue, tools wheel, parameters, naming and order
/// (docs/PHASE2_PLAN.md sections 1, 4, 6).</summary>
public class ToolCatalogTests
{
    private static readonly ImageFormat[] Raster = [ImageFormat.Jpeg, ImageFormat.Png];

    internal static ToolDeclaration Tool(ImageToolId id, ImageFormat[]? inputs = null, int min = 1, int max = 500, bool customSingleFileOnly = false) =>
        new(
            id,
            inputs ?? Raster,
            id == ImageToolId.Combine ? ToolOutputRule.Pdf : ToolOutputRule.SameFormat,
            min,
            max,
            [new ToolPreset("a", Params(id, 0)), new ToolPreset("b", Params(id, 1))],
            DefaultPresetId: "a",
            HasCustom: false,
            CustomSingleFileOnly: customSingleFileOnly);

    /// <summary>Two distinct valid parameter sets of the right type for each tool.</summary>
    internal static ToolParameters Params(ImageToolId id, int variant) => id switch
    {
        ImageToolId.Compress => CompressParameters.Level(variant == 0 ? CompressLevel.Smaller : CompressLevel.Smallest),
        ImageToolId.Resize => ResizeParameters.Percent(variant == 0 ? 50 : 25),
        ImageToolId.Crop => CropParameters.Aspect(variant == 0 ? 1 : 16, variant == 0 ? 1 : 9),
        ImageToolId.RotateFlip => new RotateFlipParameters(variant == 0 ? RotateFlip.Rotate90Clockwise : RotateFlip.FlipHorizontal),
        ImageToolId.StripMetadata => new StripMetadataParameters(),
        ImageToolId.Combine => new CombineParameters(variant == 0 ? PdfPageSize.ImageSize : PdfPageSize.A4),
        _ => throw new ArgumentOutOfRangeException(nameof(id)),
    };

    [Fact]
    public void Duplicate_tool_ids_are_rejected() =>
        Assert.Throws<InvalidOperationException>(() => ToolCatalog.Build([Tool(ImageToolId.RotateFlip), Tool(ImageToolId.RotateFlip)]));

    [Fact]
    public void A_tool_without_inputs_is_rejected() =>
        Assert.Throws<InvalidOperationException>(() => ToolCatalog.Build([Tool(ImageToolId.RotateFlip, inputs: [])]));

    [Fact]
    public void Bad_file_counts_are_rejected()
    {
        Assert.Throws<InvalidOperationException>(() => ToolCatalog.Build([Tool(ImageToolId.RotateFlip, min: 0)]));
        Assert.Throws<InvalidOperationException>(() => ToolCatalog.Build([Tool(ImageToolId.RotateFlip, min: 3, max: 2)]));
    }

    [Fact]
    public void Duplicate_preset_ids_and_a_missing_default_are_rejected()
    {
        var dup = Tool(ImageToolId.RotateFlip) with
        {
            Presets = [new ToolPreset("a", new RotateFlipParameters(RotateFlip.Rotate180)), new ToolPreset("a", new RotateFlipParameters(RotateFlip.FlipVertical))],
        };
        Assert.Throws<InvalidOperationException>(() => ToolCatalog.Build([dup]));
        Assert.Throws<InvalidOperationException>(() => ToolCatalog.Build([Tool(ImageToolId.RotateFlip) with { DefaultPresetId = "zzz" }]));
    }

    [Fact]
    public void A_preset_whose_parameters_belong_to_another_tool_is_rejected()
    {
        var wrong = Tool(ImageToolId.Resize) with { Presets = [new ToolPreset("a", new RotateFlipParameters(RotateFlip.Rotate180))] };
        Assert.Throws<InvalidOperationException>(() => ToolCatalog.Build([wrong]));
    }

    [Fact]
    public void An_invalid_preset_is_rejected()
    {
        var bad = Tool(ImageToolId.Resize) with { Presets = [new ToolPreset("a", ResizeParameters.Percent(0))] };
        Assert.Throws<InvalidOperationException>(() => ToolCatalog.Build([bad]));
    }

    [Fact]
    public void Tools_follow_the_canonical_order_whatever_the_declaration_order()
    {
        var c = ToolCatalog.Build([Tool(ImageToolId.StripMetadata), Tool(ImageToolId.Compress), Tool(ImageToolId.RotateFlip)]);
        Assert.Equal([ImageToolId.Compress, ImageToolId.RotateFlip, ImageToolId.StripMetadata], c.Tools.Select(t => t.Id));
    }
}

public class ToolOutputFormatTests
{
    [Theory]
    [InlineData(ImageFormat.Jpeg, ImageFormat.Jpeg)]
    [InlineData(ImageFormat.Png, ImageFormat.Png)]
    [InlineData(ImageFormat.WebP, ImageFormat.WebP)]
    [InlineData(ImageFormat.Tiff, ImageFormat.Tiff)]
    [InlineData(ImageFormat.Avif, ImageFormat.Avif)]
    [InlineData(ImageFormat.Heic, ImageFormat.Jpeg)] // HEIC can't be written (decision log, Q2)
    [InlineData(ImageFormat.Bmp, ImageFormat.Png)]
    [InlineData(ImageFormat.Svg, ImageFormat.Png)]
    public void Same_format_tools_keep_the_format_or_fall_back_when_it_cannot_be_written(ImageFormat input, ImageFormat expected)
    {
        Assert.Equal(expected, ToolOutput.FormatFor(ToolOutputRule.SameFormat, input));
        Assert.Equal(input != expected, ToolOutput.FormatChanges(ToolOutputRule.SameFormat, input));
    }

    [Fact]
    public void Combine_always_writes_pdf() =>
        Assert.All(ImageFormatInfo.CanonicalOrder.Where(f => f != ImageFormat.Pdf), f => Assert.Equal(ImageFormat.Pdf, ToolOutput.FormatFor(ToolOutputRule.Pdf, f)));
}

public class ToolParameterTests
{
    public static TheoryData<ToolParameters> Valid() => new()
    {
        CompressParameters.Level(CompressLevel.Smaller),
        CompressParameters.Level(CompressLevel.Smallest),
        CompressParameters.TargetSize(200 * 1024),
        ResizeParameters.Percent(50),
        ResizeParameters.Percent(400),
        ResizeParameters.LongEdge(1920),
        ResizeParameters.Exact(800, 600),
        ResizeParameters.Exact(30_000, 8_000),
        CropParameters.Aspect(16, 9),
        CropParameters.Rectangle(0, 0, 1, 1),
        new RotateFlipParameters(RotateFlip.Rotate90CounterClockwise),
        new StripMetadataParameters(),
        new CombineParameters(PdfPageSize.ImageSize),
        new CombineParameters(PdfPageSize.A4),
    };

    public static TheoryData<ToolParameters> Invalid() => new()
    {
        CompressParameters.TargetSize(0),
        CompressParameters.TargetSize(9 * 1024), // below 10 KB
        CompressParameters.TargetSize(2L * 1024 * 1024 * 1024), // above 1 GB
        new CompressParameters((CompressLevel)99, null),
        ResizeParameters.Percent(0),
        ResizeParameters.Percent(401),
        ResizeParameters.LongEdge(0),
        ResizeParameters.LongEdge(30_001),
        ResizeParameters.Exact(0, 10),
        ResizeParameters.Exact(30_001, 10),
        ResizeParameters.Exact(20_000, 20_000), // 400 MP > 250 MP
        CropParameters.Aspect(0, 9),
        CropParameters.Aspect(101, 1),
        CropParameters.Rectangle(-1, 0, 10, 10),
        CropParameters.Rectangle(0, 0, 0, 10),
        CropParameters.Rectangle(29_999, 0, 2, 10), // ends past the side limit
        new RotateFlipParameters((RotateFlip)42),
        new CombineParameters((PdfPageSize)7),
    };

    [Theory]
    [MemberData(nameof(Valid))]
    public void Valid_parameters_pass(ToolParameters p) => Assert.Equal(ToolParameterError.None, p.Validate());

    [Theory]
    [MemberData(nameof(Invalid))]
    public void Out_of_range_parameters_fail_with_a_typed_error(ToolParameters p) => Assert.NotEqual(ToolParameterError.None, p.Validate());

    [Fact]
    public void Every_tool_has_exactly_one_parameter_type()
    {
        Assert.Equal(ImageToolId.Compress, CompressParameters.Level(CompressLevel.Smaller).Tool);
        Assert.Equal(ImageToolId.Resize, ResizeParameters.Percent(50).Tool);
        Assert.Equal(ImageToolId.Crop, CropParameters.Aspect(1, 1).Tool);
        Assert.Equal(ImageToolId.RotateFlip, new RotateFlipParameters(RotateFlip.Rotate180).Tool);
        Assert.Equal(ImageToolId.StripMetadata, new StripMetadataParameters().Tool);
        Assert.Equal(ImageToolId.Combine, new CombineParameters(PdfPageSize.Letter).Tool);
    }
}

public class ToolWheelModelTests
{
    private static SelectedFile File(string name, ImageFormat f) => new($@"C:\x\{name}", false, DetectionResult.Of(f));

    private static ToolCatalog Catalog() => ToolCatalog.Build(
    [
        ToolCatalogTests.Tool(ImageToolId.Compress, [ImageFormat.Jpeg, ImageFormat.Png]),
        ToolCatalogTests.Tool(ImageToolId.Crop, [ImageFormat.Jpeg, ImageFormat.Png, ImageFormat.Svg], customSingleFileOnly: true) with { HasCustom = true },
        ToolCatalogTests.Tool(ImageToolId.Combine, [ImageFormat.Jpeg, ImageFormat.Png, ImageFormat.Svg], min: 2),
    ]);

    [Fact]
    public void A_single_jpg_gets_every_tool_whose_inputs_and_count_fit()
    {
        var m = ToolWheelModel.Build([File("a.jpg", ImageFormat.Jpeg)], Catalog());
        Assert.Equal([ImageToolId.Compress, ImageToolId.Crop], m.Items.Select(i => i.Tool)); // Combine needs 2
        Assert.Equal(WheelMessage.None, m.Message);
        Assert.True(m.Items.Single(i => i.Tool == ImageToolId.Crop).CustomAvailable);
    }

    [Fact]
    public void A_tool_shows_only_if_every_eligible_file_is_a_valid_input()
    {
        var m = ToolWheelModel.Build([File("a.jpg", ImageFormat.Jpeg), File("b.svg", ImageFormat.Svg)], Catalog());
        Assert.Equal([ImageToolId.Crop, ImageToolId.Combine], m.Items.Select(i => i.Tool)); // Compress doesn't take SVG
        Assert.All(m.Items, i => Assert.Equal([0, 1], i.FileIndexes));
    }

    [Fact]
    public void Custom_for_single_file_tools_is_hidden_for_several_files()
    {
        var m = ToolWheelModel.Build([File("a.jpg", ImageFormat.Jpeg), File("b.png", ImageFormat.Png)], Catalog());
        var crop = m.Items.Single(i => i.Tool == ImageToolId.Crop);
        Assert.False(crop.CustomAvailable);
        Assert.Equal(["a", "b"], crop.Presets.Select(p => p.Id)); // presets stay available
    }

    [Fact]
    public void Unsupported_files_and_folders_are_skipped_and_reported()
    {
        var files = new[]
        {
            File("a.jpg", ImageFormat.Jpeg),
            new SelectedFile(@"C:\x\dir", true, DetectionResult.Unrecognized),
            new SelectedFile(@"C:\x\b.gif", false, DetectionResult.UnsupportedFormat("GIF")),
            File("c.png", ImageFormat.Png),
        };
        var m = ToolWheelModel.Build(files, Catalog());
        var combine = m.Items.Single(i => i.Tool == ImageToolId.Combine);
        Assert.Equal([0, 3], combine.FileIndexes);
        Assert.Equal([SkipReason.Folder, SkipReason.UnsupportedFormat], combine.Skipped.Select(s => s.Reason));
    }

    [Fact]
    public void Messages_match_the_conversions_wheel()
    {
        Assert.Equal(WheelMessage.NoFilesInDrag, ToolWheelModel.Build([], Catalog()).Message);
        Assert.Equal(WheelMessage.FoldersNotSupported, ToolWheelModel.Build([new SelectedFile(@"C:\x\d", true, DetectionResult.Unrecognized)], Catalog()).Message);
        Assert.Equal(WheelMessage.NoSupportedFiles, ToolWheelModel.Build([new SelectedFile(@"C:\x\b.gif", false, DetectionResult.UnsupportedFormat("GIF"))], Catalog()).Message);
    }

    [Fact]
    public void Too_many_files_hide_a_tool()
    {
        var c = ToolCatalog.Build([ToolCatalogTests.Tool(ImageToolId.Compress, max: 2)]);
        var three = new[] { File("a.jpg", ImageFormat.Jpeg), File("b.jpg", ImageFormat.Jpeg), File("c.jpg", ImageFormat.Jpeg) };
        var m = ToolWheelModel.Build(three, c);
        Assert.Empty(m.Items);
        Assert.Equal(WheelMessage.NoSupportedFiles, m.Message);
    }
}

public class ToolNamingTests
{
    private static readonly string Dir = Path.Combine(Path.GetTempPath(), "wcvt-names");

    private static string In(string name) => Path.Combine(Dir, name);

    [Theory]
    [InlineData(ImageToolId.Compress, "photo (compressed).jpg")]
    [InlineData(ImageToolId.Crop, "photo (cropped).jpg")]
    [InlineData(ImageToolId.StripMetadata, "photo (no metadata).jpg")]
    public void Fixed_suffixes(ImageToolId tool, string expected)
    {
        ToolParameters p = tool switch
        {
            ImageToolId.Compress => CompressParameters.Level(CompressLevel.Smaller),
            ImageToolId.Crop => CropParameters.Aspect(1, 1),
            _ => new StripMetadataParameters(),
        };
        Assert.Equal(expected, Path.GetFileName(ToolNaming.Candidates([In("photo.jpg")], Dir, ImageFormat.Jpeg, p).First()));
    }

    [Theory]
    [InlineData(50, 0, 0, 0, "photo (50%).jpg")]
    [InlineData(0, 1920, 0, 0, "photo (1920 px).jpg")]
    [InlineData(0, 0, 800, 600, "photo (800×600).jpg")]
    public void Resize_suffix_names_the_size(int percent, int longEdge, int w, int h, string expected)
    {
        var p = percent > 0 ? ResizeParameters.Percent(percent) : longEdge > 0 ? ResizeParameters.LongEdge(longEdge) : ResizeParameters.Exact(w, h);
        Assert.Equal(expected, Path.GetFileName(ToolNaming.Candidates([In("photo.jpg")], Dir, ImageFormat.Jpeg, p).First()));
    }

    [Theory]
    [InlineData(RotateFlip.Rotate90Clockwise, "photo (rotated).png")]
    [InlineData(RotateFlip.Rotate180, "photo (rotated).png")]
    [InlineData(RotateFlip.FlipHorizontal, "photo (flipped).png")]
    [InlineData(RotateFlip.FlipVertical, "photo (flipped).png")]
    public void Rotate_and_flip_suffixes(RotateFlip t, string expected) =>
        Assert.Equal(expected, Path.GetFileName(ToolNaming.Candidates([In("photo.png")], Dir, ImageFormat.Png, new RotateFlipParameters(t)).First()));

    [Fact]
    public void Collisions_are_numbered_after_the_suffix()
    {
        var names = ToolNaming.Candidates([In("photo.jpg")], Dir, ImageFormat.Jpeg, CompressParameters.Level(CompressLevel.Smaller))
            .Take(3).Select(Path.GetFileName);
        Assert.Equal(["photo (compressed).jpg", "photo (compressed) (1).jpg", "photo (compressed) (2).jpg"], names);
    }

    [Fact]
    public void A_candidate_never_equals_any_input_path()
    {
        // An input already named like the plain output must never be offered as the output.
        string[] inputs = [In("photo.jpg"), In("photo (compressed).jpg")];
        var first = ToolNaming.Candidates(inputs, Dir, ImageFormat.Jpeg, CompressParameters.Level(CompressLevel.Smaller)).First();
        Assert.Equal(In("photo (compressed) (1).jpg"), first);
    }

    [Fact]
    public void Combine_is_named_after_the_first_file_in_order_and_avoids_every_input()
    {
        string[] inputs = [In("scan 2.png"), In("scan 10.png"), In("scan 1.png"), In("scan 1 (combined).pdf")];
        var ordered = CombineOrder.Sort(inputs.Take(3).ToList());
        Assert.Equal([In("scan 1.png"), In("scan 2.png"), In("scan 10.png")], ordered);
        var first = ToolNaming.Candidates([.. ordered, inputs[3]], Dir, ImageFormat.Pdf, new CombineParameters(PdfPageSize.ImageSize)).First();
        Assert.Equal(In("scan 1 (combined) (1).pdf"), first);
    }

    [Fact]
    public void Long_names_are_trimmed_but_keep_suffix_and_extension()
    {
        var input = In(new string('a', 250) + ".jpg");
        var name = Path.GetFileName(ToolNaming.Candidates([input], Dir, ImageFormat.Jpeg, CompressParameters.Level(CompressLevel.Smaller)).First());
        Assert.True(name.Length <= 255);
        Assert.EndsWith(" (compressed).jpg", name, StringComparison.Ordinal);
    }

    [Fact]
    public void A_suffix_too_long_for_any_name_is_a_clear_error_not_a_crash()
    {
        var huge = " (" + new string('x', 300) + ")";
        Assert.Throws<ArgumentException>(() => OutputNamer.Candidates(In("a.jpg"), Dir, ImageFormat.Jpeg, huge, [In("a.jpg")]).First());
    }

    [Fact]
    public void Suffixes_stay_short()
    {
        var p = ResizeParameters.Exact(30_000, 8_000);
        Assert.True(ToolNaming.Suffix(p).Length <= ToolNaming.MaxSuffixText + 3);
    }

    [Fact]
    public void Suffix_contains_no_characters_windows_forbids_in_file_names()
    {
        ToolParameters[] all =
        [
            CompressParameters.Level(CompressLevel.Smallest), CompressParameters.TargetSize(1_000_000),
            ResizeParameters.Percent(25), ResizeParameters.LongEdge(640), ResizeParameters.Exact(1, 1),
            CropParameters.Aspect(16, 9), CropParameters.Rectangle(1, 2, 3, 4),
            new RotateFlipParameters(RotateFlip.Rotate90CounterClockwise), new StripMetadataParameters(), new CombineParameters(PdfPageSize.A4),
        ];
        Assert.All(all, p => Assert.DoesNotContain(ToolNaming.Suffix(p), c => "<>:\"/\\|?*".Contains(c, StringComparison.Ordinal) || char.IsControl(c)));
    }
}

public class NaturalOrderTests
{
    [Fact]
    public void Numbers_sort_by_value_and_letters_ignore_case()
    {
        string[] input = ["img10.jpg", "IMG2.jpg", "img1.jpg", "img02.jpg", "a.jpg", "img 3.jpg", "Img1.jpg"];
        var sorted = input.Order(NaturalStringComparer.Instance).ToArray();
        Assert.Equal(["a.jpg", "img 3.jpg", "Img1.jpg", "img1.jpg", "IMG2.jpg", "img02.jpg", "img10.jpg"], sorted); // ties: ordinal
    }

    [Fact]
    public void Very_long_digit_runs_do_not_overflow()
    {
        var big = "x" + new string('9', 400) + ".png";
        var bigger = "x1" + new string('0', 400) + ".png";
        Assert.True(NaturalStringComparer.Instance.Compare(big, bigger) < 0);
    }

    [Fact]
    public void Combine_order_sorts_by_file_name_then_full_path()
    {
        var root = Path.GetTempPath();
        string P(string dir, string name) => Path.Combine(root, dir, name);
        var sorted = CombineOrder.Sort([P("b", "p 1.png"), P("a", "p 1.png"), P("a", "p 0.png")]);
        Assert.Equal([P("a", "p 0.png"), P("a", "p 1.png"), P("b", "p 1.png")], sorted);
    }

    [Fact]
    public void Comparer_is_a_total_order_on_tricky_inputs()
    {
        string[] tricky = ["", "0", "00", "a0", "a00", "a", "A", "1a", "01a", "x9", "x10", "é", "e", "z"];
        foreach (var a in tricky)
        {
            Assert.Equal(0, NaturalStringComparer.Instance.Compare(a, a));
            foreach (var b in tricky)
            {
                Assert.Equal(-Math.Sign(NaturalStringComparer.Instance.Compare(b, a)), Math.Sign(NaturalStringComparer.Instance.Compare(a, b)));
            }
        }
    }
}

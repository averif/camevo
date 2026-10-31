using NetVips;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Pipeline;
using WheelConvt.Core.Tools;
using WheelConvt.Engines.Images;
using WheelConvt.Engines.Images.Tests;
using WheelConvt.Native.Files;

namespace WheelConvt.Integration.Tests;

/// <summary>
/// Phase 2 T9 end to end: values from the Custom dialogs through the real pipeline, safe output files and
/// sandboxed worker: Fit (decision A), a crop rectangle in upright pixels of a sideways photo, an exact
/// size over the 4× limit refused per file, and Combine in the order the user set.
/// </summary>
public sealed class CustomValuesTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wcvt-int", Guid.NewGuid().ToString("N"));

    public CustomValuesTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
            // A just-killed worker can hold a handle for a moment; it's only %TEMP%.
        }
    }

    private static ToolBatchPipeline Pipeline(IToolRunner runner) =>
        new(runner, new SafeOutputFileFactory(), AlwaysAllowGate.Instance, ImageToolDeclarations.Catalog(), 2);

    private string Write(string name, byte[] bytes)
    {
        var p = Path.Combine(_dir, name);
        File.WriteAllBytes(p, bytes);
        return p;
    }

    private static Task<BatchSummary> Run(Native.Sandbox.SandboxedWorkerPool pool, IReadOnlyList<string> inputs, ToolParameters parameters, bool keepOrder = false) =>
        Pipeline(pool).RunAsync(new ToolBatchRequest(inputs, parameters, ConversionOptions.Default, KeepGivenOrder: keepOrder), new Progress<BatchProgress>(), CancellationToken.None);

    [Fact]
    public async Task Fit_writes_a_named_output_inside_the_box()
    {
        var input = Write("photo.png", Fixtures.For(Core.Formats.ImageFormat.Png)); // 120 × 80
        using var pool = Workers.Pool();
        var summary = await Run(pool, [input], ResizeParameters.Fit(0, 40));
        var output = Assert.Single(summary.Created).OutputPath!;
        Assert.Equal(Path.Combine(_dir, "photo (40 px high).png"), output);
        using var img = Image.NewFromFile(output);
        Assert.Equal((60, 40), (img.Width, img.Height));
    }

    [Fact]
    public async Task A_crop_rectangle_cuts_the_upright_area_of_a_sideways_photo()
    {
        // Stored sideways with EXIF orientation 6, shown upright as 120 × 80 with red top-left.
        var sideways = Fixtures.Quadrants(false).Rot270().Mutate(m => m.Set(GValue.GIntType, "orientation", 6)).JpegsaveBuffer(q: 95);
        var input = Write("phone.jpg", sideways);
        using var pool = Workers.Pool();
        var summary = await Run(pool, [input], CropParameters.Rectangle(4, 4, 50, 30)); // inside the red quadrant
        var output = Assert.Single(summary.Created).OutputPath!;
        Assert.Equal(Path.Combine(_dir, "phone (cropped).jpg"), output);
        var img = Fixtures.Decode(File.ReadAllBytes(output));
        Assert.Equal((50, 30), (img.Width, img.Height));
        Fixtures.AssertColor(Fixtures.TopLeft, Fixtures.Sample(img, 25, 15), 14, "crop centre");
    }

    [Fact]
    public async Task An_exact_size_over_4x_fails_that_file_and_writes_nothing()
    {
        var input = Write("small.png", Fixtures.For(Core.Formats.ImageFormat.Png)); // 120 × 80
        using var pool = Workers.Pool();
        var summary = await Run(pool, [input], ResizeParameters.Exact(1000, 80));
        Assert.Equal(ConversionErrorCode.InvalidToolSettings, summary.Files[0].Error);
        Assert.Empty(summary.Created);
        Assert.Equal(["small.png"], Directory.GetFiles(_dir).Select(Path.GetFileName));
    }

    [Fact]
    public async Task Combine_keeps_the_order_set_in_the_dialog()
    {
        var red = Write("a.png", Image.Black(40, 20, bands: 3).NewFromImage(220, 30, 30).Copy(interpretation: Enums.Interpretation.Srgb).PngsaveBuffer());
        var blue = Write("b.png", Image.Black(20, 40, bands: 3).NewFromImage(30, 30, 220).Copy(interpretation: Enums.Interpretation.Srgb).PngsaveBuffer());
        using var pool = Workers.Pool();
        var summary = await Run(pool, [blue, red], new CombineParameters(PdfPageSize.ImageSize), keepOrder: true);
        var pdf = Assert.Single(summary.Created).OutputPath!;
        Assert.Equal(Path.Combine(_dir, "b (combined).pdf"), pdf); // named after the first page the user chose

        // Page sizes in order: the 20 × 40 (portrait) image first, then the 40 × 20 one.
        var text = System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(pdf));
        var boxes = System.Text.RegularExpressions.Regex.Matches(text, @"/MediaBox\s*\[\s*0\s+0\s+([\d.]+)\s+([\d.]+)\s*\]")
            .Select(m => double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) < double.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture))
            .ToList();
        Assert.Equal([true, false], boxes);
    }
}

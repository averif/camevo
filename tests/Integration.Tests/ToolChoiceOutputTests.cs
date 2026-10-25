using System.Globalization;
using System.Text.RegularExpressions;
using NetVips;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Pipeline;
using WheelConvt.Core.Tools;
using WheelConvt.Engines.Images;
using WheelConvt.Native.Files;

namespace WheelConvt.Integration.Tests;

/// <summary>
/// The owner's Crop bug follow-up (2026-10-25): dropping on any choice of any tool must produce the right
/// output name and size. Every choice in the catalogue runs on a real 4100×3000 photo (an odd shape, so
/// no crop is a no-op) through the real sandboxed worker and safe output files; names are checked against
/// the English text written out here, sizes are read back with libvips (not the engine under test).
/// A choice added to the catalogue without an expectation here fails the test.
/// </summary>
public sealed partial class ToolChoiceOutputTests : IDisposable
{
    private const int W = 4100;
    private const int H = 3000;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wcvt-int", Guid.NewGuid().ToString("N"));

    public ToolChoiceOutputTests() => Directory.CreateDirectory(_dir);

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

    /// <summary>A smooth photo-like JPEG at high quality (so "Compress" can make it smaller).</summary>
    private static byte[] Photo()
    {
        var x = Image.Xyz(W, H);
        var gradient = (x[0] * 255.0 / W).Bandjoin(x[1] * 255.0 / H, (x[0] + x[1]) * 255.0 / (W + H));
        var noise = Image.Gaussnoise(W, H, mean: 0, sigma: 6);
        return (gradient + noise).Cast(Enums.BandFormat.Uchar).Copy(interpretation: Enums.Interpretation.Srgb).JpegsaveBuffer(q: 97);
    }

    /// <summary>Expected file name and pixel size for each same-format choice, by tool and choice id.</summary>
    private static readonly Dictionary<(ImageToolId, string), (string Name, int Width, int Height)> Expected = new()
    {
        [(ImageToolId.Compress, "smaller")] = ("photo (compressed).jpg", W, H),
        [(ImageToolId.Compress, "smallest")] = ("photo (compressed).jpg", W, H),
        [(ImageToolId.Resize, "50%")] = ("photo (50%).jpg", 2050, 1500),
        [(ImageToolId.Resize, "25%")] = ("photo (25%).jpg", 1025, 750),
        [(ImageToolId.Resize, "3840")] = ("photo (3840 px).jpg", 3840, 2810),
        [(ImageToolId.Resize, "1920")] = ("photo (1920 px).jpg", 1920, 1405),
        [(ImageToolId.Resize, "1280")] = ("photo (1280 px).jpg", 1280, 937),
        [(ImageToolId.Resize, "640")] = ("photo (640 px).jpg", 640, 468),
        [(ImageToolId.Crop, "1:1")] = ("photo (cropped).jpg", 3000, 3000),
        [(ImageToolId.Crop, "4:3")] = ("photo (cropped).jpg", 4000, 3000),
        [(ImageToolId.Crop, "3:2")] = ("photo (cropped).jpg", 4100, 2733),
        [(ImageToolId.Crop, "16:9")] = ("photo (cropped).jpg", 4100, 2306),
        [(ImageToolId.Crop, "9:16")] = ("photo (cropped).jpg", 1688, 3000),
        [(ImageToolId.RotateFlip, "right")] = ("photo (rotated).jpg", H, W),
        [(ImageToolId.RotateFlip, "left")] = ("photo (rotated).jpg", H, W),
        [(ImageToolId.RotateFlip, "180")] = ("photo (rotated).jpg", W, H),
        [(ImageToolId.RotateFlip, "flip-h")] = ("photo (flipped).jpg", W, H),
        [(ImageToolId.RotateFlip, "flip-v")] = ("photo (flipped).jpg", W, H),
        [(ImageToolId.StripMetadata, "strip")] = ("photo (no metadata).jpg", W, H),
    };

    /// <summary>Combine: the PDF's page size in points (the photo is wide, so paper turns landscape).</summary>
    private static readonly Dictionary<string, (double Width, double Height)?> CombinePages = new()
    {
        ["image"] = null, // the image's own shape
        ["a4"] = (841.890, 595.276),
        ["letter"] = (792, 612),
    };

    private static ToolBatchPipeline Pipeline(IToolRunner runner) =>
        new(runner, new SafeOutputFileFactory(), AlwaysAllowGate.Instance, ImageToolDeclarations.Catalog(), 2);

    [Fact]
    public async Task Every_choice_of_every_tool_writes_the_right_name_and_size()
    {
        var photo = Photo();
        var source = Path.Combine(_dir, "source", "photo.jpg");
        Directory.CreateDirectory(Path.GetDirectoryName(source)!);
        File.WriteAllBytes(source, photo);
        var second = Path.Combine(_dir, "source", "second.jpg");
        File.WriteAllBytes(second, photo);
        using var pool = Workers.Pool();
        var problems = new List<string>();
        var checkedChoices = 0;

        foreach (var tool in ImageToolDeclarations.All)
        {
            foreach (var preset in tool.Presets)
            {
                // Each choice in its own folder, so every output gets its plain (unnumbered) name.
                var folder = Path.Combine(_dir, tool.Id + "-" + preset.Id.Replace(':', '_').Replace('%', 'p'));
                Directory.CreateDirectory(folder);
                var input = Path.Combine(folder, "photo.jpg");
                File.Copy(source, input);
                string[] inputs = [input];
                if (tool.Id == ImageToolId.Combine)
                {
                    inputs = [input, Path.Combine(folder, "second.jpg")];
                    File.Copy(second, inputs[1]);
                }

                var summary = await Pipeline(pool).RunAsync(new ToolBatchRequest(inputs, preset.Parameters, ConversionOptions.Default), new Progress<BatchProgress>(), CancellationToken.None);
                var name = $"{tool.Id}/{preset.Id}";
                checkedChoices++;
                if (summary.Created.SingleOrDefault()?.OutputPath is not { } output)
                {
                    problems.Add($"{name}: no single output (failed {summary.Failed}, skip {summary.Files[0].ToolSkip})");
                    continue;
                }

                if (tool.Id == ImageToolId.Combine)
                {
                    CheckPdf(name, output, Path.Combine(folder, "photo (combined).pdf"), CombinePages[preset.Id], problems);
                    continue;
                }

                if (!Expected.TryGetValue((tool.Id, preset.Id), out var expected))
                {
                    problems.Add($"{name}: no expectation in this test for a new choice");
                    continue;
                }

                if (output != Path.Combine(folder, expected.Name))
                {
                    problems.Add($"{name}: wrote \"{Path.GetFileName(output)}\", expected \"{expected.Name}\"");
                }

                using var image = Image.NewFromFile(output);
                if (Math.Abs(image.Width - expected.Width) > 1 || Math.Abs(image.Height - expected.Height) > 1)
                {
                    problems.Add($"{name}: {image.Width}×{image.Height}, expected {expected.Width}×{expected.Height}");
                }

                if (tool.Id == ImageToolId.Compress && new FileInfo(output).Length >= photo.Length)
                {
                    problems.Add($"{name}: not smaller");
                }
            }
        }

        Assert.Empty(problems);
        Assert.Equal(Expected.Count + CombinePages.Count, checkedChoices);
    }

    private static void CheckPdf(string name, string output, string expectedPath, (double Width, double Height)? page, List<string> problems)
    {
        if (output != expectedPath)
        {
            problems.Add($"{name}: wrote \"{Path.GetFileName(output)}\", expected \"{Path.GetFileName(expectedPath)}\"");
        }

        // PDFsharp writes page dictionaries uncompressed; read the MediaBox of each page.
        var text = System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(output));
        var boxes = MediaBox().Matches(text).Select(m => (
            Width: double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture) - double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture),
            Height: double.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture) - double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture))).ToList();
        if (boxes.Count != 2)
        {
            problems.Add($"{name}: {boxes.Count} pages, expected 2");
            return;
        }

        foreach (var box in boxes)
        {
            var ok = page is { } p
                ? Math.Abs(box.Width - p.Width) < 0.5 && Math.Abs(box.Height - p.Height) < 0.5
                : Math.Abs((box.Width / box.Height) - ((double)W / H)) < 0.01;
            if (!ok)
            {
                problems.Add($"{name}: page {box.Width:F1}×{box.Height:F1}");
            }
        }
    }

    [GeneratedRegex(@"/MediaBox\s*\[\s*([-\d.]+)\s+([-\d.]+)\s+([-\d.]+)\s+([-\d.]+)\s*\]")]
    private static partial Regex MediaBox();
}

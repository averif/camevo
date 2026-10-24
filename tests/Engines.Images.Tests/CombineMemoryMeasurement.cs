using System.Diagnostics;
using NetVips;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Tools;
using WheelConvt.Engines.Images.Tools;
using Xunit.Abstractions;

namespace WheelConvt.Engines.Images.Tests;

/// <summary>
/// Risk R2 measurement (PHASE2_PLAN.md): how much memory Combine needs relative to the embedded image
/// data that PDFsharp keeps until saving. A measurement, not a check: it runs only with
/// MEASURE_COMBINE_MEMORY=1 and prints its numbers. The resulting cap is in CombineTool and the report.
/// </summary>
public class CombineMemoryMeasurement(ITestOutputHelper output)
{
    [Fact]
    public async Task Measure()
    {
        if (Environment.GetEnvironmentVariable("MEASURE_COMBINE_MEMORY") != "1")
        {
            return;
        }

        var tool = new CombineTool(maxEmbeddedBytes: long.MaxValue);
        foreach (var (count, format) in new[] { (30, ImageFormat.Jpeg), (30, ImageFormat.Png) })
        {
            var inputs = Enumerable.Range(0, count).Select(i =>
            {
                var noise = Image.Gaussnoise(2000, 1500, mean: 128, sigma: 40).Cast(Enums.BandFormat.Uchar);
                var photo = noise.Bandjoin([noise.Rot180().Resize(1), noise.Flip(Enums.Direction.Horizontal)]).Copy(interpretation: Enums.Interpretation.Srgb);
                return (format == ImageFormat.Jpeg ? photo.JpegsaveBuffer(q: 90) : photo.PngsaveBuffer(compression: 6), format);
            }).ToList();
            var inputBytes = inputs.Sum(i => (long)i.Item1.Length);

            GC.Collect();
            GC.WaitForPendingFinalizers();
            var process = Process.GetCurrentProcess();
            process.Refresh();
            var before = process.PrivateMemorySize64;
            var peak = before;
            using var cts = new CancellationTokenSource();
            var sampler = Task.Run(async () =>
            {
                while (!cts.IsCancellationRequested)
                {
                    process.Refresh();
                    peak = Math.Max(peak, process.PrivateMemorySize64);
                    await Task.Delay(20);
                }
            });

            var sw = Stopwatch.StartNew();
            var (pdf, _) = await ToolRunner.RunManyAsync(tool, inputs, new CombineParameters(PdfPageSize.A4));
            sw.Stop();
            await cts.CancelAsync();
            await sampler;

            output.WriteLine($"{format} x{count}: input {inputBytes / 1048576.0:F0} MB, PDF {pdf.Length / 1048576.0:F0} MB, peak extra private memory {(peak - before) / 1048576.0:F0} MB ({(double)(peak - before) / pdf.Length:F2}x the PDF), {sw.Elapsed.TotalSeconds:F1} s");
        }
    }
}

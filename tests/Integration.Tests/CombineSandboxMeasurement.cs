using System.Diagnostics;
using NetVips;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Tools;
using Xunit.Abstractions;

namespace WheelConvt.Integration.Tests;

/// <summary>
/// Risk R2 measurement in the real sandbox (2 GB job-object cap, streamed pipes): which total embedded
/// sizes Combine survives. A measurement, not a check: runs only with MEASURE_COMBINE_MEMORY=1.
/// </summary>
public class CombineSandboxMeasurement(ITestOutputHelper output)
{
    [Fact]
    public async Task Measure()
    {
        if (Environment.GetEnvironmentVariable("MEASURE_COMBINE_MEMORY") != "1")
        {
            return;
        }

        // Every page different: PDFsharp stores identical images only once (found while measuring).
        var photos = Enumerable.Range(0, 75).Select(_ =>
        {
            var noise = Image.Gaussnoise(2000, 1500, mean: 128, sigma: 40).Cast(Enums.BandFormat.Uchar);
            return noise.Bandjoin([noise.Rot180(), noise.Flip(Enums.Direction.Horizontal)]).Copy(interpretation: Enums.Interpretation.Srgb).PngsaveBuffer(compression: 6);
        }).ToList();
        using var pool = Workers.Pool(o => o with { MaxWorkers = 1, MaxWallClock = TimeSpan.FromMinutes(10) });
        foreach (var count in new[] { 25, 50, 75 })
        {
            var inputs = photos.Take(count).Select(p => (p, ImageFormat.Png)).ToList();
            var sw = Stopwatch.StartNew();
            try
            {
                var (pdf, _) = await ToolWorkers.RunAsync(pool, new CombineParameters(PdfPageSize.A4), inputs);
                output.WriteLine($"{count} pages: OK, PDF {pdf.Length / 1048576.0:F0} MB, {sw.Elapsed.TotalSeconds:F0} s");
            }
            catch (ConversionException ex)
            {
                output.WriteLine($"{count} pages: {ex.Code} after {sw.Elapsed.TotalSeconds:F0} s (about {photos.Take(count).Sum(p => (long)p.Length) / 1048576.0:F0} MB embedded)");
            }
        }
    }
}

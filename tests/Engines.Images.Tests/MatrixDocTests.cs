using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;

namespace WheelConvt.Engines.Images.Tests;

public class MatrixDocTests
{
    // The real registered converters.
    internal static CapabilityMatrix Matrix() => CapabilityMatrix.Build([new ImageConverter()]);

    [Fact]
    public void Image_matrix_has_50_pairs_and_43_enabled()
    {
        var m = Matrix();
        Assert.Equal(50, m.Pairs.Count);
        Assert.Equal(43, m.EnabledCount);
        Assert.All(m.Pairs.Where(p => p.To == ImageFormat.Heic), p => Assert.False(p.IsEnabled));
        Assert.DoesNotContain(m.Pairs, p => p.From is ImageFormat.Pdf);
        Assert.DoesNotContain(m.Pairs, p => p.To is ImageFormat.Svg or ImageFormat.Bmp);
    }

    [Fact]
    public void MatrixDoc_is_up_to_date()
    {
        var expected = MatrixDocument.Render(Matrix(), ImageToolDeclarations.Catalog()) + MatrixDocument.RenderAudio() + MatrixDocument.RenderVideo() + MatrixDocument.RenderData();
        var path = Path.Combine(RepoRoot(), "docs", "CONVERSION_MATRIX.md");

        if (Environment.GetEnvironmentVariable("UPDATE_MATRIX_DOC") == "1")
        {
            File.WriteAllText(path, expected.Replace("\n", "\r\n", StringComparison.Ordinal));
            return;
        }

        Assert.True(File.Exists(path), "docs/CONVERSION_MATRIX.md is missing. Run with UPDATE_MATRIX_DOC=1.");
        var actual = File.ReadAllText(path).Replace("\r\n", "\n", StringComparison.Ordinal);
        Assert.True(
            actual == expected,
            "docs/CONVERSION_MATRIX.md is out of date. Run: dotnet test tests/Engines.Images.Tests --filter MatrixDoc -e UPDATE_MATRIX_DOC=1");
    }

    /// <summary>Phase 2 regression guard: the conversion matrix (and so the Conversions wheel, which is
    /// generated from it) is exactly what Phase 1 shipped. The snapshot is the Phase 1 doc, frozen.</summary>
    [Fact]
    public void Conversion_matrix_is_unchanged_since_phase_1()
    {
        var snapshot = File.ReadAllText(Path.Combine(RepoRoot(), "tests", "Engines.Images.Tests", "Snapshots", "conversion-matrix-phase1.md"))
            .Replace("\r\n", "\n", StringComparison.Ordinal);
        Assert.Equal(snapshot, MatrixDocument.Render(Matrix()));
    }

    internal static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "WheelConvt.sln")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("Repository root (WheelConvt.sln) not found.");
    }
}

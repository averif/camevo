using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;

namespace WheelConvt.Engines.Images.Tests;

public class MatrixDocTests
{
    // Declaration-only stand-in until the real converter exists (slice 4 swaps this for it).
    private sealed class Declared : IConverter
    {
        public string Id => "images";

        public IReadOnlyList<ConversionPair> Pairs => ImagePairs.All;

        public Task<ConversionOutcome> ConvertAsync(ConversionRequest request, IProgress<ConversionProgress> progress, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    internal static CapabilityMatrix Matrix() => CapabilityMatrix.Build([new Declared()]);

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
        var expected = MatrixDocument.Render(Matrix());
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

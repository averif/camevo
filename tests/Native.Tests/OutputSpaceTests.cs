using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Output;
using WheelConvt.Core.Pipeline;
using WheelConvt.Native.Files;
using WheelConvt.Native.Sandbox;
using static WheelConvt.Native.Tests.AudioEngineTests;

namespace WheelConvt.Native.Tests;

public class OutputSpaceTests
{
    [Theory]
    [InlineData(39, ConversionErrorCode.DiskFull)]
    [InlineData(112, ConversionErrorCode.DiskFull)]
    [InlineData(5, ConversionErrorCode.CannotWriteOutput)]
    public void Maps_native_and_managed_write_errors(int code, ConversionErrorCode expected)
    {
        Assert.Equal(expected, OutputSpace.Failure(code).Code);
        Assert.Equal(expected, OutputSpace.Failure(new IOException("write", unchecked((int)0x80070000) | code)).Code);
    }

    [Fact]
    public void Size_checks_use_64_bit_lengths()
    {
        const long limit = 2147483648L;
        SandboxedMediaEncoder.CheckSize(limit - 1, limit);
        foreach (var size in new[] { limit, limit + 1, long.MaxValue })
        {
            Assert.Equal(ConversionErrorCode.MediaOutputTooLarge,
                Assert.Throws<ConversionException>(() => SandboxedMediaEncoder.CheckSize(size, limit)).Code);
        }
    }

    [LocalAudioFact]
    [Trait("Category", "LocalFixtures")]
    public async Task Exhausted_budget_discards_pending_output_and_preserves_original()
    {
        using var tools = LocalAudioTools.Open(DirectoryPath);
        using var folder = new TempDir();
        Assert.True(OutputSpace.Available(folder.Path) is > 0 and < long.MaxValue);
        var path = Path.Combine(folder.Path, "original.wav");
        var bytes = MediaProbeTests.Wave();
        File.WriteAllBytes(path, bytes);
        using var source = SourceFile.OpenRead(path);
        foreach (var limit in new long[] { 0, 128 })
        {
            var encoder = new SandboxedMediaEncoder(DirectoryPath, AlwaysAllowGate.Instance, "WheelConvt.Audio", _ => limit);
            using (var temp = SafeOutputFile.Create(folder.Path))
            {
                var error = await Assert.ThrowsAsync<ConversionException>(() => encoder.EncodeAsync(source, temp, MediaHeader.Flac,
                    (_, _) => ["-c:a", "flac", "-f", "flac"], new Progress<ConversionProgress>(), CancellationToken.None));
                Assert.Equal(ConversionErrorCode.DiskFull, error.Code);
                Assert.Equal(limit == 0, temp.Stream.Length == 0);
            }

            Assert.Equal(["original.wav"], folder.AllFiles());
            Assert.Equal(bytes, File.ReadAllBytes(path));
        }
    }
}

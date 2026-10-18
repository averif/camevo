using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;

namespace WheelConvt.Engines.Images.Tests;

internal static class Engine
{
    public static readonly ImageConverter Converter = new();

    public static async Task<(byte[] Output, ConversionOutcome Outcome)> ConvertAsync(byte[] input, ImageFormat from, ImageFormat to, ConversionOptions? options = null)
    {
        using var source = new MemoryStream(input, writable: false);
        using var output = new MemoryStream();
        var outcome = await Converter.ConvertAsync(
            new ConversionRequest(source, from, to, options ?? ConversionOptions.Default, output),
            new Progress<ConversionProgress>(),
            CancellationToken.None);
        return (output.ToArray(), outcome);
    }

    public static async Task<ConversionErrorCode> FailureAsync(byte[] input, ImageFormat from, ImageFormat to, ConversionOptions? options = null)
    {
        var ex = await Assert.ThrowsAsync<ConversionException>(() => ConvertAsync(input, from, to, options));
        return ex.Code;
    }
}

using WheelConvt.Core.Conversion;
using WheelConvt.Engines.Images;

namespace WheelConvt.App;

/// <summary>
/// The app process only needs the converters' *declarations* to build the capability matrix and the
/// wheel. It never decodes: every conversion goes to the sandboxed worker via IConversionRunner.
/// </summary>
internal sealed class DeclaredImageConverter : IConverter
{
    public string Id => "images";

    public IReadOnlyList<ConversionPair> Pairs => ImagePairs.All;

    public Task<ConversionOutcome> ConvertAsync(ConversionRequest request, IProgress<ConversionProgress> progress, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("Conversions run only in the sandboxed worker process.");

    public static CapabilityMatrix Matrix() => CapabilityMatrix.Build([new DeclaredImageConverter()]);
}

using WheelConvt.Core.Formats;

namespace WheelConvt.Core.Conversion;

public sealed record ConversionJob(ImageFormat From, ImageFormat To, ConversionOptions Options);

/// <summary>
/// Runs one conversion somewhere safe. The production implementation sends the bytes to a sandboxed
/// worker process; the main app never decodes untrusted images itself. Throws
/// <see cref="ConversionException"/> for every expected failure.
/// </summary>
public interface IConversionRunner
{
    Task<ConversionOutcome> RunAsync(ConversionJob job, Stream input, Stream output, IProgress<ConversionProgress> progress, CancellationToken cancellationToken);
}

using WheelConvt.Core.Formats;

namespace WheelConvt.Core.Conversion;

public enum PairStatus
{
    Enabled,

    /// <summary>Declared so it is counted and documented, but not offered (e.g. HEIC output).</summary>
    DisabledPendingDecision,
}

public sealed record ConversionPair(ImageFormat From, ImageFormat To, PairStatus Status = PairStatus.Enabled, string? DisabledReason = null)
{
    public bool IsEnabled => Status == PairStatus.Enabled;
}

/// <summary>Every converter declares the pairs it supports as data; the wheel and the docs are
/// generated from these declarations, never from hard-coded lists.</summary>
public interface IConverter
{
    string Id { get; }

    IReadOnlyList<ConversionPair> Pairs { get; }

    /// <summary>Reads <see cref="ConversionRequest.Input"/> and writes the result to
    /// <see cref="ConversionRequest.Output"/>. Never touches file paths. Throws
    /// <see cref="ConversionException"/> for every expected failure.</summary>
    Task<ConversionOutcome> ConvertAsync(ConversionRequest request, IProgress<ConversionProgress> progress, CancellationToken cancellationToken);
}

public sealed record ConversionRequest(Stream Input, ImageFormat From, ImageFormat To, ConversionOptions Options, Stream Output);

public enum ConversionNote
{
    /// <summary>The source had several frames or pages; only the first was converted.</summary>
    FirstFrameOnly,

    /// <summary>An SVG referred to other files or web addresses; those parts were not loaded.</summary>
    ExternalContentSkipped,
}

public sealed record ConversionOutcome(IReadOnlyList<ConversionNote> Notes)
{
    public static ConversionOutcome Plain { get; } = new([]);
}

public readonly record struct ConversionProgress(ConversionStage Stage, double Fraction);

public enum ConversionStage
{
    Reading,
    Decoding,
    Encoding,
    Writing,
}

public enum ConversionErrorCode
{
    UnsupportedFormat,
    Corrupt,
    Truncated,
    TooLarge,
    TimedOut,
    OutOfMemory,
    WorkerCrashed,
    Cancelled,
    CannotWriteOutput,
    SourceUnreadable,
    Internal,

    /// <summary>The conversion allowance is used up (Phase 7; the Phase 1 gate always allows).</summary>
    AllowanceExhausted,
}

/// <summary>Typed failure. The message is for developers only; users see the text mapped from
/// <see cref="Code"/>. Never put file names or paths in it.</summary>
public sealed class ConversionException : Exception
{
    public ConversionException(ConversionErrorCode code)
        : base(code.ToString()) => Code = code;

    public ConversionException(ConversionErrorCode code, Exception inner)
        : base(code.ToString(), inner) => Code = code;

    public ConversionErrorCode Code { get; }
}

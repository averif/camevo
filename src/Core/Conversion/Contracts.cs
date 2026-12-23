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
public interface IConverter<TPair, in TRequest>
{
    string Id { get; }

    IReadOnlyList<TPair> Pairs { get; }

    /// <summary>Reads the input and writes an uncommitted output. Throws ConversionException for expected failures.</summary>
    Task<ConversionOutcome> ConvertAsync(TRequest request, IProgress<ConversionProgress> progress, CancellationToken cancellationToken);
}

public interface IConverter : IConverter<ConversionPair, ConversionRequest>;

public sealed record ConversionRequest(Stream Input, ImageFormat From, ImageFormat To, ConversionOptions Options, Stream Output);

public enum ConversionNote
{
    /// <summary>The source had several frames or pages; only the first was converted.</summary>
    FirstFrameOnly,

    /// <summary>An SVG referred to other files or web addresses; those parts were not loaded.</summary>
    ExternalContentSkipped,

    /// <summary>A tool saved in another format because the original's can't be written (HEIC to JPG,
    /// BMP and SVG to PNG; Phase 2 Q2).</summary>
    OutputFormatChanged,

    /// <summary>Compress to a target size: the smallest result still exceeds the target (it is kept
    /// because it is smaller than the original).</summary>
    TargetSizeNotReached,
    DataTextOnly,
    SheetValues,
    FirstSheet,
    FlatExtraction,
    SlideLayout,
    PdfText,
    PdfSlides,
}

/// <summary>Why a tool wrote nothing for a file (reported as skipped, not failed).</summary>
public enum ToolSkip
{
    /// <summary>Resize: the image is already no larger than the chosen size (presets never upscale).</summary>
    AlreadySmallEnough,

    /// <summary>Compress: the result wasn't smaller than the original (Phase 2 Q9).</summary>
    NotSmaller,

    /// <summary>Crop: the image already has the chosen shape, so there is nothing to cut away.</summary>
    NothingToCrop,

    /// <summary>Combine: fewer than two usable images were left.</summary>
    NotEnoughImages,
}

/// <summary>One input of a multi-input job (Combine) that was left out, and why.</summary>
public sealed record InputFailure(int Index, ConversionErrorCode Code)
{
    /// <summary>Problems with one image that leave the rest of a Combine job usable (owner decision
    /// 2026-10-24: skip a damaged image, combine the rest, report it).</summary>
    public static bool IsPerImage(ConversionErrorCode code) =>
        code is ConversionErrorCode.Corrupt or ConversionErrorCode.Truncated or ConversionErrorCode.UnsupportedFormat or ConversionErrorCode.TooLarge;
}

/// <summary>The result of one conversion or tool job. When <see cref="Skipped"/> is set, nothing was
/// written and the output must be discarded. <see cref="FailedInputs"/> lists inputs a multi-input job
/// (Combine) left out.</summary>
public sealed record ConversionOutcome(IReadOnlyList<ConversionNote> Notes, ToolSkip? Skipped = null, IReadOnlyList<InputFailure>? FailedInputs = null)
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

    /// <summary>A tool's settings can't be used (out of range, wrong tool, or more than 4× upscaling).</summary>
    InvalidToolSettings,

    /// <summary>A crop rectangle reaches outside the image or one of its pages (T9 decision C).</summary>
    CropOutsideImage,
    FrameUnavailable,
    DiskFull,
    MediaOutputTooLarge,
    UnsafeArchive,
    PdfPassword,
    PdfNoText,
    PdfRange,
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

using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;

namespace WheelConvt.Core.Tools;

/// <summary>The image tools (SPEC 2.3), in the order they appear on the File tools wheel.</summary>
public enum ImageToolId
{
    Compress,
    Resize,
    Crop,
    RotateFlip,
    StripMetadata,
    Combine,
}

public enum ToolOutputRule
{
    /// <summary>Same format as the input, or a fallback when that format can't be written (<see cref="ToolOutput"/>).</summary>
    SameFormat,

    /// <summary>One PDF for all inputs (Combine).</summary>
    Pdf,
}

/// <summary>A choice on the tool's preset ring. The label is generated from the parameters.</summary>
public sealed record ToolPreset(string Id, ToolParameters Parameters);

/// <summary>
/// What a tool accepts and offers, as data. The File tools wheel and the docs are generated from
/// these declarations, never from hard-coded lists (CLAUDE.md, PHASE2_PLAN.md section 1).
/// </summary>
public sealed record ToolDeclaration(
    ImageToolId Id,
    IReadOnlyList<ImageFormat> Inputs,
    ToolOutputRule Output,
    int MinFiles,
    int MaxFiles,
    IReadOnlyList<ToolPreset> Presets,
    string DefaultPresetId,
    bool HasCustom,
    bool CustomSingleFileOnly)
{
    public ToolPreset DefaultPreset => Presets.Single(p => p.Id == DefaultPresetId);
}

/// <summary>One input of a tool job: the bytes and the format detected from them.</summary>
public sealed record ToolInput(Stream Content, ImageFormat Format);

/// <summary>A tool job. Combine has many inputs and one output; every other tool has one of each.</summary>
public sealed record ToolRequest(IReadOnlyList<ToolInput> Inputs, ToolParameters Parameters, ConversionOptions Options, Stream Output);

/// <summary>
/// Every image tool implements this and declares itself as data. Like <see cref="IConverter"/>, it never
/// touches file paths and throws <see cref="ConversionException"/> for every expected failure.
/// </summary>
public interface IImageTool
{
    ToolDeclaration Declaration { get; }

    Task<ConversionOutcome> RunAsync(ToolRequest request, IProgress<ConversionProgress> progress, CancellationToken cancellationToken);
}

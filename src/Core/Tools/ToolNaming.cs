using System.Globalization;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Output;

namespace WheelConvt.Core.Tools;

/// <summary>
/// Output names for tools (PHASE2_PLAN.md section 4): <c>photo (compressed).jpg</c>, then
/// <c>photo (compressed) (1).jpg</c>, … The suffix text comes from the resources, so it can be
/// translated. A candidate never equals any of the job's input paths.
/// </summary>
public static class ToolNaming
{
    /// <summary>Longest suffix text kept (a careless translation can't eat the whole file name).</summary>
    public const int MaxSuffixText = 40;

    private const string Forbidden = "<>:\"/\\|?*";

    /// <summary>The suffix including its leading space and brackets, e.g. " (1920 px)".</summary>
    public static string Suffix(ToolParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        var text = parameters switch
        {
            CompressParameters => UserMessages.Text("Suffix_Compress"),
            ResizeParameters { Mode: ResizeMode.Percent } r => Format("Suffix_ResizePercent", r.Value),
            ResizeParameters { Mode: ResizeMode.LongEdge } r => Format("Suffix_ResizeLongEdge", r.Value),
            ResizeParameters { Mode: ResizeMode.Fit, Height: 0 } r => Format("Suffix_ResizeFitWidth", r.Width),
            ResizeParameters { Mode: ResizeMode.Fit, Width: 0 } r => Format("Suffix_ResizeFitHeight", r.Height),
            ResizeParameters { Mode: ResizeMode.Fit } r => Format("Suffix_ResizeFit", r.Width, r.Height),
            ResizeParameters r => Format("Suffix_ResizeExact", r.Width, r.Height),
            CropParameters => UserMessages.Text("Suffix_Crop"),
            RotateFlipParameters { IsFlip: true } => UserMessages.Text("Suffix_Flip"),
            RotateFlipParameters => UserMessages.Text("Suffix_Rotate"),
            StripMetadataParameters => UserMessages.Text("Suffix_StripMetadata"),
            CombineParameters => UserMessages.Text("Suffix_Combine"),
            _ => throw new ArgumentOutOfRangeException(nameof(parameters)),
        };

        return SafeSuffix(text);
    }

    public static string Suffix(AudioTool tool) => SafeSuffix(UserMessages.Text($"Suffix_{tool}"));

    public static string Suffix(VideoTool tool) => SafeSuffix(UserMessages.Text($"Suffix_{tool}"));

    private static string SafeSuffix(string text)
    {
        // A translation must never be able to produce an invalid or path-changing file name, or a
        // suffix so long that no room is left for the original name.
        var safe = new string([.. text.Select(c => Forbidden.Contains(c, StringComparison.Ordinal) || char.IsControl(c) ? '_' : c)]);
        if (safe.Length > MaxSuffixText)
        {
            safe = safe[..MaxSuffixText];
            if (char.IsHighSurrogate(safe[^1]))
            {
                safe = safe[..^1];
            }
        }

        return " (" + safe + ")";
    }

    /// <summary>Candidate output paths. The name comes from <paramref name="inputs"/>[0] (for Combine,
    /// the first file in page order); every input path is avoided.</summary>
    public static IEnumerable<string> Candidates(IReadOnlyList<string> inputs, string outputDirectory, ImageFormat target, ToolParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        if (inputs.Count == 0)
        {
            throw new ArgumentException("At least one input is needed.", nameof(inputs));
        }

        return OutputNamer.Candidates(inputs[0], outputDirectory, target, Suffix(parameters), inputs);
    }

    private static string Format(string key, params object[] args) =>
        string.Format(CultureInfo.InvariantCulture, UserMessages.Text(key), args);
}

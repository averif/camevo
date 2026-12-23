using System.Text;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Tools;

namespace WheelConvt.Core.Conversion;

/// <summary>Renders docs/CONVERSION_MATRIX.md from a <see cref="CapabilityMatrix"/> (and, from Phase 2, the
/// <see cref="ToolCatalog"/>), so the documented counts are always the real ones.</summary>
public static class MatrixDocument
{
    public static string Render(CapabilityMatrix matrix, ToolCatalog? tools = null)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        var sb = new StringBuilder();
        var total = matrix.Pairs.Count;
        var enabled = matrix.EnabledCount;

        sb.Append("# Conversion matrix\n\n");
        sb.Append("> Generated from the code by `MatrixDocTests`. Do not edit by hand.\n");
        sb.Append("> Regenerate: `dotnet test tests/Engines.Images.Tests --filter MatrixDoc -e UPDATE_MATRIX_DOC=1`\n\n");
        sb.Append($"**{enabled} enabled** conversion pairs, {total - enabled} declared but disabled, {total} total.\n\n");
        sb.Append("Legend: ✓ enabled · ○ declared but disabled (see notes) · blank = not declared · — same format\n\n");

        sb.Append("| From \\ To |");
        foreach (var o in matrix.Outputs)
        {
            sb.Append($" {o.Label()} |");
        }

        sb.Append('\n');
        sb.Append("|---|");
        foreach (var _ in matrix.Outputs)
        {
            sb.Append(":---:|");
        }

        sb.Append('\n');
        foreach (var i in matrix.Inputs)
        {
            sb.Append($"| **{i.Label()}** |");
            foreach (var o in matrix.Outputs)
            {
                var cell = i == o ? "—" : matrix.Find(i, o) switch
                {
                    null => " ",
                    { IsEnabled: true } => "✓",
                    _ => "○",
                };
                sb.Append($" {cell} |");
            }

            sb.Append('\n');
        }

        var reasons = matrix.Pairs.Where(p => !p.IsEnabled)
            .GroupBy(p => p.DisabledReason ?? "No reason given.")
            .ToList();
        if (reasons.Count > 0)
        {
            sb.Append("\n## Disabled pairs\n\n");
            foreach (var g in reasons)
            {
                var list = string.Join(", ", g.Select(p => $"{p.From.Label()}→{p.To.Label()}"));
                sb.Append($"- {list}: {g.Key}\n");
            }
        }

        sb.Append($"\nInputs: {string.Join(", ", matrix.Inputs.Select(f => f.Label()))}.\n");
        sb.Append($"Outputs: {string.Join(", ", matrix.Outputs.Select(f => f.Label()))}.\n");
        if (tools is not null)
        {
            RenderTools(sb, tools);
        }

        return sb.ToString();
    }

    public static string RenderAudio()
    {
        var pairs = AudioConversion.Pairs;
        var sb = new StringBuilder("\n## Local audio wheel (Windows x64, opt-in)\n\n");
        sb.Append($"{pairs.Count(p => !p.HasVideo)} audio conversions and {pairs.Count(p => p.HasVideo)} video extractions require verified local tools.\n\n");
        sb.Append("| Input | Outputs |\n|---|---|\n");
        foreach (var group in pairs.GroupBy(p => (p.From, p.HasVideo)))
        {
            var name = MediaName(group.Key.From, group.Key.HasVideo);
            var targets = group.Select(p => p.To.Extension().ToUpperInvariant());
            sb.Append($"| {name} | {string.Join(", ", targets)} |\n");
        }

        sb.Append($"\n### Audio tools\n\nMerge accepts 2–{VideoTools.MaxMergeClips} tracks and writes one FLAC in the chosen order.\n\n");
        sb.Append("| Tool | Output | Presets (default first) |\n|---|---|---|\n");
        foreach (var tool in AudioTools.All)
        {
            var presets = Enumerable.Range(0, tool.Presets.Count).Select(tool.PresetLabel);
            var output = new AudioEdit(tool.Tool, tool.Presets[0]).Output.Extension().ToUpperInvariant();
            sb.Append($"| {tool.Label} | {output} | {string.Join(", ", presets)} |\n");
        }

        return sb.ToString();
    }

    public static string RenderVideo()
    {
        var pairs = VideoConversion.Pairs;
        var sb = new StringBuilder("\n## Local video wheel (Windows x64, opt-in)\n\n");
        sb.Append($"{pairs.Count} video conversions require verified local tools. GIF output is silent.\n\n");
        sb.Append("| Input | Outputs |\n|---|---|\n");
        foreach (var group in pairs.GroupBy(p => p.From))
        {
            var targets = group.Select(p => p.To.ToString().ToUpperInvariant());
            sb.Append($"| {MediaName(group.Key, true)} | {string.Join(", ", targets)} |\n");
        }

        sb.Append($"\n### Video tools\n\nMerge accepts 2–{VideoTools.MaxMergeClips} clips and writes one MP4 in the chosen order.\n\n");
        sb.Append("| Tool | Output | Presets (default first) |\n|---|---|---|\n");
        foreach (var tool in VideoTools.All)
        {
            var presets = Enumerable.Range(0, tool.Presets.Count).Select(tool.PresetLabel);
            var output = tool.Tool == VideoTool.ExtractFrame ? "PNG" : "MP4";
            sb.Append($"| {tool.Label} | {output} | {string.Join(", ", presets)} |\n");
        }

        return sb.ToString();
    }

    public static string RenderData()
    {
        var sb = new StringBuilder("\n## Documents, spreadsheets, subtitles, archives, PDF and slides\n\n");
        sb.Append($"{DataFormats.Pairs.Count} conversion pairs. Multi-file GZIP output contains a TAR archive.\n\n");
        sb.Append("| Input | Outputs |\n|---|---|\n");
        foreach (var group in DataFormats.Pairs.GroupBy(p => p.From))
        {
            sb.Append($"| {group.Key.Label()} | {string.Join(", ", group.Select(p => p.To.Label()))} |\n");
        }

        sb.Append("\nTools include " + string.Join(", ", Enum.GetValues<DataTool>().Select(t => t.Label())) + ".\n");
        return sb.ToString();
    }

    private static string MediaName(MediaHeader header, bool video) => header switch
    {
        MediaHeader.Asf => video ? "WMV" : "WMA",
        MediaHeader.QuickTime => "MOV",
        MediaHeader.Matroska => "MKV",
        _ => header.ToString().ToUpperInvariant(),
    };

    // The File tools wheel's source data (PHASE2_PLAN.md section 1): tool × input format, output, file
    // count and presets, so the documented tools are always the declared ones.
    private static void RenderTools(StringBuilder sb, ToolCatalog tools)
    {
        var formats = ImageFormatInfo.CanonicalOrder.Where(f => tools.Tools.Any(t => t.Inputs.Contains(f))).ToList();
        sb.Append($"\n## File tools\n\n**{tools.Tools.Count} image tools.** ✓ = accepted input · blank = not offered.\n\n");
        sb.Append("| Tool |");
        foreach (var f in formats)
        {
            sb.Append($" {f.Label()} |");
        }

        sb.Append(" Output | Files | Presets (default first) | Custom |\n|---|");
        foreach (var _ in formats)
        {
            sb.Append(":---:|");
        }

        sb.Append("---|---|---|---|\n");
        foreach (var t in tools.Tools)
        {
            sb.Append($"| **{ToolLabels.For(t.Id)}** |");
            foreach (var f in formats)
            {
                sb.Append(t.Inputs.Contains(f) ? " ✓ |" : "   |");
            }

            var output = t.Output == ToolOutputRule.Pdf
                ? "PDF"
                : "Same format" + string.Concat(t.Inputs.Where(f => ToolOutput.FormatChanges(t.Output, f)).Select(f => $"; {f.Label()}→{ToolOutput.FormatFor(t.Output, f).Label()}"));
            var files = t.MaxFiles == int.MaxValue ? $"{t.MinFiles}+" : $"{t.MinFiles}–{t.MaxFiles}";
            var presets = string.Join(", ", new[] { t.DefaultPreset }.Concat(t.Presets.Where(p => p != t.DefaultPreset)).Select(p => ToolLabels.For(p.Parameters)));
            var custom = !t.HasCustom ? "—" : t.CustomSingleFileOnly ? "Yes (one file)" : "Yes";
            sb.Append($" {output} | {files} | {presets} | {custom} |\n");
        }
    }
}

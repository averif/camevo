using System.Text;
using WheelConvt.Core.Formats;

namespace WheelConvt.Core.Conversion;

/// <summary>Renders docs/CONVERSION_MATRIX.md from a <see cref="CapabilityMatrix"/>, so the documented
/// count is always the real one.</summary>
public static class MatrixDocument
{
    public static string Render(CapabilityMatrix matrix)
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
        return sb.ToString();
    }
}

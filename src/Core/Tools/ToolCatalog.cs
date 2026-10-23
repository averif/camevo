namespace WheelConvt.Core.Tools;

/// <summary>The single source of truth for which tools exist and what they accept, the File tools
/// counterpart of <see cref="Conversion.CapabilityMatrix"/>. Built from tool declarations.</summary>
public sealed class ToolCatalog
{
    private ToolCatalog(IReadOnlyList<ToolDeclaration> tools) => Tools = tools;

    /// <summary>All declared tools in wheel order (<see cref="ImageToolId"/> order).</summary>
    public IReadOnlyList<ToolDeclaration> Tools { get; }

    public static ToolCatalog Build(IEnumerable<ToolDeclaration> declarations)
    {
        ArgumentNullException.ThrowIfNull(declarations);
        var seen = new HashSet<ImageToolId>();
        var list = new List<ToolDeclaration>();
        foreach (var d in declarations)
        {
            Check(d);
            if (!seen.Add(d.Id))
            {
                throw new InvalidOperationException($"Tool '{d.Id}' is declared more than once.");
            }

            list.Add(d);
        }

        return new ToolCatalog([.. list.OrderBy(d => d.Id)]);
    }

    public ToolDeclaration? Find(ImageToolId id) => Tools.FirstOrDefault(t => t.Id == id);

    private static void Check(ToolDeclaration d)
    {
        if (!Enum.IsDefined(d.Id))
        {
            throw new InvalidOperationException($"Unknown tool id {(int)d.Id}.");
        }

        if (d.Inputs.Count == 0 || d.Inputs.Distinct().Count() != d.Inputs.Count)
        {
            throw new InvalidOperationException($"Tool '{d.Id}' needs a non-empty list of distinct inputs.");
        }

        if (d.MinFiles < 1 || d.MaxFiles < d.MinFiles)
        {
            throw new InvalidOperationException($"Tool '{d.Id}' has an invalid file count {d.MinFiles}..{d.MaxFiles}.");
        }

        if (d.Presets.Count == 0 || d.Presets.Select(p => p.Id).Distinct(StringComparer.Ordinal).Count() != d.Presets.Count)
        {
            throw new InvalidOperationException($"Tool '{d.Id}' needs presets with distinct ids.");
        }

        if (!d.Presets.Any(p => p.Id == d.DefaultPresetId))
        {
            throw new InvalidOperationException($"Tool '{d.Id}' has no preset '{d.DefaultPresetId}' to use as its default.");
        }

        foreach (var p in d.Presets)
        {
            if (p.Parameters.Tool != d.Id)
            {
                throw new InvalidOperationException($"Preset '{p.Id}' of tool '{d.Id}' has parameters for '{p.Parameters.Tool}'.");
            }

            if (p.Parameters.Validate() is var error and not ToolParameterError.None)
            {
                throw new InvalidOperationException($"Preset '{p.Id}' of tool '{d.Id}' is invalid: {error}.");
            }
        }
    }
}

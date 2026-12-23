namespace WheelConvt.Core.Wheel;

public static class ActionPaths
{
    public static string[] Normalize(IEnumerable<string> paths)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in paths)
        {
            if (!Path.IsPathFullyQualified(path) || path.IndexOfAny(['\0', '*', '?', '"', '\r', '\n']) >= 0 ||
                path.StartsWith(@"\\.\", StringComparison.Ordinal) || path[Path.GetPathRoot(path)!.Length..].Contains(':'))
            {
                throw new ArgumentException(nameof(paths));
            }
            var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            if (seen.Add(full))
            {
                result.Add(full);
            }
        }
        return result.Count == 0 ? throw new ArgumentException(nameof(paths)) : result.ToArray();
    }

    public static string ClipboardText(IEnumerable<string> paths) => string.Join(Environment.NewLine, Normalize(paths));

    // Full paths only. A parent and its child cannot be transferred independently.
    public static bool ValidDestination(IReadOnlyList<string> sources, string destination, bool move)
    {
        var selected = sources.ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (selected.Count != sources.Count || selected.Count == 0 || Inside(destination, selected))
        {
            return false;
        }
        foreach (var source in sources)
        {
            var parent = Path.GetDirectoryName(source);
            if (parent == null || Inside(parent, selected) ||
                (move && string.Equals(destination, parent, StringComparison.OrdinalIgnoreCase)))
            {
                return false;
            }
        }
        return true;
    }

    private static bool Inside(string? path, HashSet<string> selected)
    {
        while (path != null)
        {
            if (selected.Contains(path))
            {
                return true;
            }
            path = Path.GetDirectoryName(path);
        }
        return false;
    }
}

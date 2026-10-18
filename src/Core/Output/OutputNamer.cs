using WheelConvt.Core.Formats;

namespace WheelConvt.Core.Output;

/// <summary>
/// Pure naming rules for outputs: <c>&lt;name&gt;.&lt;ext&gt;</c>, then <c>&lt;name&gt; (1).&lt;ext&gt;</c>,
/// <c>&lt;name&gt; (2).&lt;ext&gt;</c>, … The caller claims a name atomically (rename without
/// replace) and asks for the next candidate on collision. A candidate never equals the input path.
/// </summary>
public static class OutputNamer
{
    /// <summary>Maximum attempts before giving up (prevents an endless loop on a full folder).</summary>
    public const int MaxAttempts = 10_000;

    // NTFS limit for one path component, in UTF-16 code units.
    private const int MaxComponentLength = 255;

    /// <summary>Lazily yields candidate full paths in order. The first is the plain name.</summary>
    public static IEnumerable<string> Candidates(string inputPath, string outputDirectory, ImageFormat target)
    {
        ArgumentException.ThrowIfNullOrEmpty(inputPath);
        ArgumentException.ThrowIfNullOrEmpty(outputDirectory);
        var baseName = Path.GetFileNameWithoutExtension(inputPath);
        if (string.IsNullOrWhiteSpace(baseName))
        {
            baseName = "image"; // e.g. a file named ".png"
        }

        var ext = "." + target.Extension();
        var input = Path.GetFullPath(inputPath);
        for (var n = 0; n < MaxAttempts; n++)
        {
            var suffix = n == 0 ? string.Empty : $" ({n})";
            var name = Fit(baseName, suffix + ext);
            var candidate = Path.GetFullPath(Path.Combine(outputDirectory, name));
            if (string.Equals(candidate, input, StringComparison.OrdinalIgnoreCase))
            {
                continue; // never offer the original's own path
            }

            yield return candidate;
        }
    }

    // Trims the base name (not the suffix or extension) so the file name fits one path component.
    private static string Fit(string baseName, string tail)
    {
        var room = MaxComponentLength - tail.Length;
        if (baseName.Length > room)
        {
            baseName = baseName[..room];
            if (char.IsHighSurrogate(baseName[^1]))
            {
                baseName = baseName[..^1]; // don't split a surrogate pair
            }
        }

        return baseName + tail;
    }
}

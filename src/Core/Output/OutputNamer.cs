using WheelConvt.Core.Conversion;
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
    public static IEnumerable<string> Candidates(string inputPath, string outputDirectory, ImageFormat target) =>
        Candidates(inputPath, outputDirectory, target, string.Empty, [inputPath]);

    /// <summary>As above, with <paramref name="suffix"/> after the base name (e.g. " (compressed)") and
    /// never any of the <paramref name="avoid"/> paths (all of a tool job's inputs).</summary>
    public static IEnumerable<string> Candidates(string inputPath, string outputDirectory, ImageFormat target, string suffix, IEnumerable<string> avoid)
    {
        ArgumentException.ThrowIfNullOrEmpty(inputPath);
        ArgumentException.ThrowIfNullOrEmpty(outputDirectory);
        ArgumentNullException.ThrowIfNull(suffix);
        ArgumentNullException.ThrowIfNull(avoid);
        return Generate(inputPath, outputDirectory, target.Extension(), "image", suffix, avoid.Select(Path.GetFullPath).ToHashSet(StringComparer.OrdinalIgnoreCase));
    }

    public static IEnumerable<string> Candidates(string inputPath, string outputDirectory, AudioFormat target, string suffix = "") =>
        Generate(inputPath, outputDirectory, target.Extension(), "audio", suffix, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Path.GetFullPath(inputPath) });

    public static IEnumerable<string> Candidates(string inputPath, string outputDirectory, VideoFormat target, string suffix = "") =>
        Generate(inputPath, outputDirectory, target.ToString().ToLowerInvariant(), "video", suffix, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Path.GetFullPath(inputPath) });

    public static IEnumerable<string> Candidates(string inputPath, string outputDirectory, DataFormat target, string suffix = "") =>
        Generate(inputPath, outputDirectory, target == DataFormat.Gzip ? "tar.gz" : target.Extension(), "file", suffix,
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Path.GetFullPath(inputPath) });

    public static IEnumerable<string> Extracted(string entry, string directory)
    {
        // Deliberately flatten paths. The worker cannot redirect writes through a subfolder or junction.
        var name = Path.GetFileName(ArchiveNames.Validate(entry));
        var stem = Path.GetFileNameWithoutExtension(name);
        var ext = Path.GetExtension(name);
        if (stem.Length == 0)
        {
            stem = name;
            ext = "";
        }

        for (var i = 0; i < MaxAttempts; i++)
        {
            var suffix = i == 0 ? "" : $" ({i})";
            yield return Path.Combine(directory, Fit(stem, suffix + ext));
        }
    }

    private static IEnumerable<string> Generate(string inputPath, string outputDirectory, string extension, string fallback, string suffix, HashSet<string> avoid)
    {
        var baseName = Path.GetFileNameWithoutExtension(inputPath);
        if (string.IsNullOrWhiteSpace(baseName))
        {
            baseName = fallback;
        }

        var ext = "." + extension;
        for (var n = 0; n < MaxAttempts; n++)
        {
            var number = n == 0 ? string.Empty : $" ({n})";
            var name = Fit(baseName, suffix + number + ext);
            var candidate = Path.GetFullPath(Path.Combine(outputDirectory, name));
            if (avoid.Contains(candidate))
            {
                continue; // never offer an input's own path
            }

            yield return candidate;
        }
    }

    // Trims the base name (not the suffix or extension) so the file name fits one path component.
    private static string Fit(string baseName, string tail)
    {
        var room = MaxComponentLength - tail.Length;
        if (room < 1)
        {
            throw new ArgumentException("The suffix and extension leave no room for a file name.", nameof(tail));
        }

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

namespace WheelConvt.Core.Tools;

/// <summary>
/// "Natural" order as people expect in file lists: digit runs compare by value ("img2" before
/// "img10"), letters ignore case. Exact ties are broken ordinally, so the order is total and
/// stable. Pure and cross-platform (not Windows' StrCmpLogicalW, which this only approximates).
/// </summary>
public sealed class NaturalStringComparer : IComparer<string?>
{
    public static NaturalStringComparer Instance { get; } = new();

    public int Compare(string? x, string? y)
    {
        if (ReferenceEquals(x, y))
        {
            return 0;
        }

        if (x is null)
        {
            return -1;
        }

        if (y is null)
        {
            return 1;
        }

        var natural = CompareNatural(x, y);
        return natural != 0 ? natural : Math.Sign(string.CompareOrdinal(x, y));
    }

    private static int CompareNatural(string x, string y)
    {
        int i = 0, j = 0;
        while (i < x.Length && j < y.Length)
        {
            if (char.IsAsciiDigit(x[i]) && char.IsAsciiDigit(y[j]))
            {
                var (xs, xe) = DigitRun(x, i);
                var (ys, ye) = DigitRun(y, j);

                // Compare by value without parsing (runs can be any length): fewer significant digits
                // is smaller; equal lengths compare digit by digit.
                var lengths = (xe - xs).CompareTo(ye - ys);
                if (lengths != 0)
                {
                    return Math.Sign(lengths);
                }

                for (int a = xs, b = ys; a < xe; a++, b++)
                {
                    if (x[a] != y[b])
                    {
                        return x[a] < y[b] ? -1 : 1;
                    }
                }

                i = xe;
                j = ye;
                continue;
            }

            var cx = char.ToUpperInvariant(x[i]);
            var cy = char.ToUpperInvariant(y[j]);
            if (cx != cy)
            {
                return cx < cy ? -1 : 1;
            }

            i++;
            j++;
        }

        return Math.Sign((x.Length - i).CompareTo(y.Length - j));
    }

    // The significant part of the digit run starting at start (leading zeros skipped, at least one
    // digit kept) and the index of the first non-digit after it.
    private static (int Start, int End) DigitRun(string s, int start)
    {
        var end = start;
        while (end < s.Length && char.IsAsciiDigit(s[end]))
        {
            end++;
        }

        var significant = start;
        while (significant < end - 1 && s[significant] == '0')
        {
            significant++;
        }

        return (significant, end);
    }
}

/// <summary>Combine's page order (PHASE2_PLAN.md section 6): natural file-name order, then the full
/// path, because the order inside a drag isn't reliable.</summary>
public static class CombineOrder
{
    public static IReadOnlyList<string> Sort(IReadOnlyList<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        return [.. paths
            .OrderBy(Path.GetFileName, NaturalStringComparer.Instance)
            .ThenBy(p => p, NaturalStringComparer.Instance)];
    }
}

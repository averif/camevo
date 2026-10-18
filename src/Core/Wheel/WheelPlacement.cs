namespace WheelConvt.Core.Wheel;

public readonly record struct PixelPoint(int X, int Y);

/// <summary>Rectangle in physical screen pixels; Right and Bottom are exclusive (like Win32 RECT).</summary>
public readonly record struct PixelRect(int Left, int Top, int Right, int Bottom)
{
    public int Width => Right - Left;

    public int Height => Bottom - Top;
}

public static class WheelPlacement
{
    /// <summary>
    /// Returns the wheel center closest to <paramref name="cursor"/> that keeps a circle of
    /// <paramref name="radius"/> fully inside <paramref name="workArea"/> (the work area of the monitor
    /// under the cursor). If the work area is smaller than the wheel on an axis, the wheel is centered
    /// on that axis.
    /// </summary>
    public static PixelPoint Clamp(PixelPoint cursor, int radius, PixelRect workArea)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(radius);
        return new PixelPoint(
            ClampAxis(cursor.X, radius, workArea.Left, workArea.Right),
            ClampAxis(cursor.Y, radius, workArea.Top, workArea.Bottom));
    }

    private static int ClampAxis(int value, int radius, int min, int maxExclusive)
    {
        long lo = (long)min + radius;
        long hi = (long)maxExclusive - radius;
        if (lo > hi)
        {
            return (int)(((long)min + maxExclusive) / 2);
        }

        return (int)Math.Clamp(value, lo, hi);
    }
}

namespace WheelConvt.Core.Interaction;

public enum WheelHitKind
{
    Outside,
    Hub,
    Segment,
}

public readonly record struct WheelHit(WheelHitKind Kind, int Index)
{
    public static readonly WheelHit Outside = new(WheelHitKind.Outside, -1);
    public static readonly WheelHit Hub = new(WheelHitKind.Hub, -1);
}

/// <summary>
/// A ring split into equal segments. Segment 0 is centered at 12 o'clock and indices go
/// clockwise. Coordinates are relative to the wheel center with y pointing down (screen space),
/// in any consistent unit.
/// </summary>
public sealed class WheelGeometry
{
    public WheelGeometry(int segmentCount, double innerRadius, double outerRadius)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(segmentCount);
        ArgumentOutOfRangeException.ThrowIfNegative(innerRadius);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(outerRadius, innerRadius);
        SegmentCount = segmentCount;
        InnerRadius = innerRadius;
        OuterRadius = outerRadius;
    }

    public int SegmentCount { get; }

    public double InnerRadius { get; }

    public double OuterRadius { get; }

    public double SegmentSweepRadians => SegmentCount == 0 ? 0 : 2 * Math.PI / SegmentCount;

    public WheelHit HitTest(double dx, double dy)
    {
        if (double.IsNaN(dx) || double.IsNaN(dy))
        {
            return WheelHit.Outside;
        }

        var r = Math.Sqrt((dx * dx) + (dy * dy));
        if (r > OuterRadius)
        {
            return WheelHit.Outside;
        }

        if (r < InnerRadius || SegmentCount == 0)
        {
            return WheelHit.Hub;
        }

        var index = (int)Math.Floor(NormalizedAngle(dx, dy) / SegmentSweepRadians + 0.5) % SegmentCount;
        return new WheelHit(WheelHitKind.Segment, index);
    }

    /// <summary>Clockwise angle from 12 o'clock to the middle of segment <paramref name="index"/>.</summary>
    public double SegmentCenterRadians(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, SegmentCount);
        return index * SegmentSweepRadians;
    }

    // 0 at 12 o'clock, increasing clockwise, in [0, 2π).
    private static double NormalizedAngle(double dx, double dy)
    {
        var a = Math.Atan2(dx, -dy);
        return a < 0 ? a + (2 * Math.PI) : a;
    }
}

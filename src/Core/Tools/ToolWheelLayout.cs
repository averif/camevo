namespace WheelConvt.Core.Tools;

/// <summary>What the pointer is over on the File tools wheel, as an instruction for the session.</summary>
public enum ToolHitKind
{
    /// <summary>Hub or outside: nothing highlighted, ring closed.</summary>
    Clear,

    /// <summary>Change nothing (the small gap between the rings).</summary>
    Keep,

    /// <summary>Keep the highlighted tool and its ring, but no choice highlighted (sticky band beside
    /// the fan, or a neighbouring slice in the outer half of the tool band).</summary>
    KeepTool,

    /// <summary>This tool (switching to it if it is another one).</summary>
    Tool,

    /// <summary>This choice of the highlighted tool's fan.</summary>
    Preset,
}

public readonly record struct ToolHit(ToolHitKind Kind, int Index)
{
    public static readonly ToolHit Clear = new(ToolHitKind.Clear, -1);
    public static readonly ToolHit Keep = new(ToolHitKind.Keep, -1);
    public static readonly ToolHit KeepTool = new(ToolHitKind.KeepTool, -1);

    public static ToolHit ForTool(int index) => new(ToolHitKind.Tool, index);

    public static ToolHit ForPreset(int index) => new(ToolHitKind.Preset, index);
}

/// <summary>
/// Geometry of the File tools wheel (owner-approved design A, 2026-10-25). Tools sit on an inner ring;
/// the highlighted tool's choices sit on an arc (a "fan") in the outer band, centred on that tool's
/// slice, so every choice is reached by moving outward from the tool and sliding sideways. While a fan
/// is open, the gap, the outer band and the outer half of the tool band keep the current tool, so a
/// diagonal path never switches tools by accident; switching happens in the inner half, near the hub.
/// Angles are clockwise from 12 o'clock; coordinates are relative to the centre, y down, in DIPs.
/// </summary>
public sealed class ToolWheelLayout(int toolCount)
{
    public const double HubRadius = 54;
    public const double ToolOuterRadius = 104;
    public const double PresetInnerRadius = 108;
    public const double OuterRadius = 140;

    /// <summary>Inside this radius (the inner half of the tool band) the pointer can switch tools.</summary>
    public const double SwitchRadius = (HubRadius + ToolOuterRadius) / 2;

    /// <summary>Widest choice segment, and the most of the circle a fan may cover.</summary>
    public static readonly double MaxPresetSweep = Math.PI / 3;          // 60°
    public static readonly double MaxFanSweep = 5 * Math.PI / 3;         // 300°

    public int ToolCount { get; } = Math.Max(0, toolCount);

    public double ToolSweep => ToolCount == 0 ? 0 : 2 * Math.PI / ToolCount;

    public double ToolCenter(int tool) => tool * ToolSweep;

    /// <summary>Angular width of each choice when a tool has <paramref name="presetCount"/> of them.</summary>
    public static double PresetSweep(int presetCount) =>
        presetCount <= 0 ? 0 : Math.Min(MaxPresetSweep, MaxFanSweep / presetCount);

    /// <summary>Centre angle of choice <paramref name="preset"/> in tool <paramref name="tool"/>'s fan.</summary>
    public double PresetCenter(int tool, int preset, int presetCount) =>
        Normalize(ToolCenter(tool) + ((preset - ((presetCount - 1) / 2.0)) * PresetSweep(presetCount)));

    /// <summary>The hit for a pointer at (<paramref name="dx"/>, <paramref name="dy"/>) given which tool
    /// is highlighted (its fan is open when it has choices).</summary>
    public ToolHit HitTest(double dx, double dy, int highlightedTool, int presetCount)
    {
        if (ToolCount == 0 || double.IsNaN(dx) || double.IsNaN(dy))
        {
            return ToolHit.Clear;
        }

        var r = Math.Sqrt((dx * dx) + (dy * dy));
        if (r < HubRadius || r > OuterRadius)
        {
            return ToolHit.Clear;
        }

        var angle = Angle(dx, dy);
        var slice = (int)Math.Floor((angle / ToolSweep) + 0.5) % ToolCount;
        var fanOpen = highlightedTool >= 0 && highlightedTool < ToolCount && presetCount > 0;
        if (!fanOpen)
        {
            return r <= ToolOuterRadius ? ToolHit.ForTool(slice) : ToolHit.Clear;
        }

        if (r < SwitchRadius)
        {
            return ToolHit.ForTool(slice); // inner half: free to switch tools
        }

        if (r <= ToolOuterRadius)
        {
            // Outer half of the tool band: sticky. Over the tool's own slice it is "the tool itself".
            return slice == highlightedTool ? ToolHit.ForTool(highlightedTool) : ToolHit.KeepTool;
        }

        if (r < PresetInnerRadius)
        {
            return ToolHit.Keep; // the gap between the rings
        }

        // Outer band: the fan, centred on the highlighted tool.
        var sweep = PresetSweep(presetCount);
        var fromFanCenter = Signed(angle - ToolCenter(highlightedTool));
        var index = (int)Math.Floor((fromFanCenter / sweep) + (presetCount / 2.0));
        return index >= 0 && index < presetCount ? ToolHit.ForPreset(index) : ToolHit.KeepTool;
    }

    /// <summary>Clockwise angle from 12 o'clock in [0, 2π).</summary>
    public static double Angle(double dx, double dy) => Normalize(Math.Atan2(dx, -dy));

    private static double Normalize(double a)
    {
        a %= 2 * Math.PI;
        return a < 0 ? a + (2 * Math.PI) : a;
    }

    // In (-π, π].
    private static double Signed(double a)
    {
        a = Normalize(a);
        return a > Math.PI ? a - (2 * Math.PI) : a;
    }
}

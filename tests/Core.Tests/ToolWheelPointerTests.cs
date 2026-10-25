using WheelConvt.Core.Tools;
using WheelConvt.Core.Wheel;

namespace WheelConvt.Core.Tests;

/// <summary>
/// The File tools wheel by pointer (owner-reported bug, 2026-10-25: only the choice in line with a
/// tool could be reached). Simulates the path a hand takes: from the hub, into the tool's slice,
/// outward, then sideways along the choices band, for every choice of every tool, with tool and
/// choice counts like the real wheel (5 or 6 tools; 1, 2, 3, 5 and 6 choices).
/// </summary>
public class ToolWheelPointerTests
{
    private static readonly ImageToolId[] Ids = Enum.GetValues<ImageToolId>();

    /// <summary>A wheel with these choice counts per tool (in order).</summary>
    private static (ToolWheelSession Session, ToolWheelLayout Layout) Wheel(params int[] presetCounts)
    {
        var items = presetCounts.Select((n, t) => new ToolWheelItem(
            Ids[t],
            [0],
            [],
            [.. Enumerable.Range(0, n).Select(p => new ToolPreset($"t{t}p{p}", ToolCatalogTests.Params(Ids[t], 0)))],
            "t" + t + "p0",
            false)).ToList();
        var session = new ToolWheelSession();
        session.SetModel(new ToolWheelModel(items, WheelMessage.None, []));
        return (session, new ToolWheelLayout(items.Count));
    }

    private static (double X, double Y) At(double radius, double angle) => (radius * Math.Sin(angle), -radius * Math.Cos(angle));

    private static void Move(ToolWheelSession s, ToolWheelLayout layout, double radius, double angle)
    {
        var (x, y) = At(radius, angle);
        var presets = s.HighlightedItem?.Presets.Count ?? 0;
        s.ApplyHit(layout.HitTest(x, y, s.HighlightedTool, presets));
    }

    /// <summary>Hub → tool slice → outward → along the band to the choice, checking the tool never
    /// changes on the way. Returns the highlighted choice index at the end.</summary>
    private static int PathTo(ToolWheelSession s, ToolWheelLayout layout, int tool, int preset)
    {
        var toolAngle = layout.ToolCenter(tool);
        for (var r = 20.0; r <= 124; r += 2)
        {
            Move(s, layout, r, toolAngle);
            if (r > ToolWheelLayout.HubRadius + 1) // one step past the hub edge (float rounding at the boundary)
            {
                Assert.Equal(tool, s.HighlightedTool);
            }
        }

        var target = layout.PresetCenter(tool, preset, s.HighlightedItem!.Presets.Count);
        var delta = target - toolAngle;
        delta = Math.Atan2(Math.Sin(delta), Math.Cos(delta)); // shortest way round
        var steps = Math.Max(1, (int)Math.Ceiling(Math.Abs(delta) / (Math.PI / 180)));
        for (var i = 1; i <= steps; i++)
        {
            Move(s, layout, 124, toolAngle + (delta * i / steps));
            Assert.True(s.HighlightedTool == tool, $"tool {tool} switched to {s.HighlightedTool} on the way to choice {preset}");
        }

        return s.HighlightedPreset;
    }

    public static TheoryData<int[]> Wheels() => new()
    {
        new[] { 2, 6, 5, 5, 1 },        // one file: Compress, Resize, Crop, Rotate/Flip, Strip
        new[] { 2, 6, 5, 5, 1, 3 },     // several files: + Combine
        new[] { 6, 5, 3 },              // an SVG: Resize, Crop, Rotate/Flip (counts varied)
        new[] { 3, 2 },
    };

    [Theory]
    [MemberData(nameof(Wheels))]
    public void Every_choice_of_every_tool_is_reachable_and_dropping_there_applies_it(int[] presetCounts)
    {
        for (var tool = 0; tool < presetCounts.Length; tool++)
        {
            for (var preset = 0; preset < presetCounts[tool]; preset++)
            {
                var (s, layout) = Wheel(presetCounts);
                Assert.Equal(preset, PathTo(s, layout, tool, preset));
                var choice = s.Apply();
                Assert.Equal($"t{tool}p{preset}", choice!.Preset!.Id);
            }
        }
    }

    /// <summary>Choices within 90° of their tool are reached in one straight move from the tool's slice,
    /// and the tool never switches on the way. (A straight line to a far choice cuts through the inner
    /// half near the hub, where switching tools is the approved design; those are reached by the
    /// out-then-sideways path above.)</summary>
    [Theory]
    [MemberData(nameof(Wheels))]
    public void A_straight_move_to_a_nearby_choice_keeps_the_tool_and_reaches_it(int[] presetCounts)
    {
        for (var tool = 0; tool < presetCounts.Length; tool++)
        {
            var n = presetCounts[tool];
            for (var preset = 0; preset < n; preset++)
            {
                var (s, layout) = Wheel(presetCounts);
                var offset = layout.PresetCenter(tool, preset, n) - layout.ToolCenter(tool);
                if (Math.Abs(Math.Atan2(Math.Sin(offset), Math.Cos(offset))) > Math.PI / 2)
                {
                    continue;
                }

                Move(s, layout, 90, layout.ToolCenter(tool));
                Assert.Equal(tool, s.HighlightedTool);
                var (fromX, fromY) = At(90, layout.ToolCenter(tool));
                var (toX, toY) = At(124, layout.PresetCenter(tool, preset, n));
                for (var i = 1; i <= 50; i++)
                {
                    var t = i / 50.0;
                    s.ApplyHit(layout.HitTest(fromX + ((toX - fromX) * t), fromY + ((toY - fromY) * t), s.HighlightedTool, n));
                    Assert.True(s.HighlightedTool == tool, $"tool {tool} switched to {s.HighlightedTool} on the way to choice {preset}");
                }

                Assert.Equal(preset, s.HighlightedPreset);
            }
        }
    }

    [Fact]
    public void The_fan_is_centred_on_its_tool_and_never_wraps_into_itself()
    {
        var layout = new ToolWheelLayout(5);
        foreach (var n in new[] { 1, 2, 3, 5, 6, 10 })
        {
            var sweep = ToolWheelLayout.PresetSweep(n);
            Assert.True(sweep * n <= ToolWheelLayout.MaxFanSweep + 1e-9);
            var first = layout.PresetCenter(2, 0, n);
            var last = layout.PresetCenter(2, n - 1, n);
            var mid = (first + last) / 2;
            if (Math.Abs(last - first) < Math.PI)
            {
                Assert.Equal(layout.ToolCenter(2), mid, 6); // centred on Crop's slice
            }
        }

        Assert.Equal(layout.ToolCenter(2), layout.PresetCenter(2, 0, 1), 6); // a single choice sits in line
    }

    [Fact]
    public void Switching_tools_happens_in_the_inner_half_and_the_outer_half_is_sticky()
    {
        var (s, layout) = Wheel(2, 6, 5, 5, 1);
        Move(s, layout, 90, layout.ToolCenter(2));   // Crop
        Assert.Equal(2, s.HighlightedTool);
        Move(s, layout, 95, layout.ToolCenter(1));   // outer half of Resize's slice
        Assert.Equal(2, s.HighlightedTool);           // still Crop
        Move(s, layout, 70, layout.ToolCenter(1));   // inner half
        Assert.Equal(1, s.HighlightedTool);           // now Resize
    }

    [Fact]
    public void Beside_the_fan_the_tool_stays_but_no_choice_is_highlighted()
    {
        var (s, layout) = Wheel(2, 6, 5, 5, 1);
        PathTo(s, layout, 0, 1);                      // Compress, second choice
        Move(s, layout, 124, layout.ToolCenter(0) + Math.PI); // the far side: outside a 2-choice fan
        Assert.Equal(0, s.HighlightedTool);
        Assert.Equal(-1, s.HighlightedPreset);
        Assert.Null(s.Apply()!.Preset);               // dropping there means the tool itself (its default)
    }

    [Fact]
    public void The_hub_and_outside_clear_and_the_gap_changes_nothing()
    {
        var (s, layout) = Wheel(2, 6, 5, 5, 1);
        PathTo(s, layout, 1, 3);
        Move(s, layout, 106, layout.ToolCenter(1) + 0.4); // gap
        Assert.Equal((1, 3), (s.HighlightedTool, s.HighlightedPreset));
        Move(s, layout, 10, 0);                        // hub
        Assert.Null(s.HighlightedItem);
        PathTo(s, layout, 1, 3);
        Move(s, layout, 150, layout.ToolCenter(1));   // outside the wheel
        Assert.Null(s.HighlightedItem);
    }
}

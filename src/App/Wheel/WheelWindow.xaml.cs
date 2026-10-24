using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using WheelConvt.App.Resources;
using WheelConvt.Core;
using WheelConvt.Core.Interaction;
using WheelConvt.Core.Tools;
using WheelConvt.Core.Wheel;
using WheelConvt.Native.Interaction;

namespace WheelConvt.App.Wheel;

/// <summary>
/// The ring under the cursor. Renders a <see cref="WheelSession"/> (Conversions) or a
/// <see cref="ToolWheelSession"/> (File tools: tools on an inner ring, the highlighted tool's presets on
/// an outer ring); owns no logic. Transparent, topmost, non-activating (never takes focus). Respects
/// high contrast; uses no animation (reduced motion).
/// </summary>
internal sealed partial class WheelWindow : Window
{
    public const double DipSize = 300;
    public const double OuterRadius = 140;
    public const double InnerRadius = 54;
    private const double Center = 150;

    /// <summary>File tools wheel: tools from <see cref="InnerRadius"/> to here, then a small gap, then
    /// the preset ring to <see cref="OuterRadius"/>.</summary>
    private const double ToolOuterRadius = 104;
    private const double PresetInnerRadius = 108;

    private readonly List<WheelSegment> _segments = [];
    private readonly List<WheelSegment> _presetSegments = [];
    private WheelGeometry _presetGeometry = new(0, PresetInnerRadius, OuterRadius);
    private bool _toolsShown;
    private string _toolsKey = string.Empty;
    private readonly TextBlock _hub = new();
    private Brush _fill = Brushes.Transparent;
    private Brush _highlight = Brushes.Transparent;
    private Brush _text = Brushes.White;
    private Pen? _stroke;
    private WheelGeometry _geometry = new(0, InnerRadius, OuterRadius);

    public WheelWindow()
    {
        InitializeComponent();
        Title = Strings.WheelName;
        AutomationProperties.SetName(this, Strings.WheelName);
        AutomationProperties.SetAutomationId(this, "Wheel");
        Handle = new WindowInteropHelper(this).EnsureHandle();
    }

    public nint Handle { get; }

    public IReadOnlyList<string> ItemNames => [.. _segments.Select(s => AutomationProperties.GetName(s))];

    public IReadOnlyList<string> PresetNames => [.. _presetSegments.Select(s => AutomationProperties.GetName(s))];

    public string HubText => _hub.Text;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        OverlayWindow.MakeNonActivating(hwnd);
        HwndSource.FromHwnd(hwnd)?.AddHook(WndProc);
    }

    private static nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        // Belt and braces with WS_EX_NOACTIVATE: a click on the wheel never takes focus.
        if (msg == OverlayWindow.WmMouseActivate)
        {
            handled = true;
            return OverlayWindow.MaNoActivate;
        }

        return 0;
    }

    /// <summary>Shows the wheel centered at a physical-pixel point without activating it.</summary>
    public void ShowAt(PixelPoint center, double scale)
    {
        Opacity = 0;
        if (!IsVisible)
        {
            Show();
        }

        OverlayWindow.CenterAt(Handle, center, (int)Math.Round(DipSize * scale));
        Opacity = 1;
    }

    /// <summary>Redraws everything from the session (call after any state change).</summary>
    public void Render(WheelSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        SetWheelName(Strings.WheelName);
        var itemCount = session.State is WheelSessionState.Ready or WheelSessionState.Applied ? session.ItemCount : 0;
        if (_toolsShown || itemCount != _segments.Count || !SameItems(session))
        {
            _toolsShown = false;
            Rebuild(session);
        }

        for (var i = 0; i < _segments.Count; i++)
        {
            var on = i == session.Highlighted;
            _segments[i].SetFill(on ? _highlight : _fill, on);
        }

        _hub.Text = HubTextFor(session);
    }

    /// <summary>Redraws the File tools wheel from its session (call after any state change).</summary>
    public void Render(ToolWheelSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        SetWheelName(Strings.ToolsWheelName);
        var ready = session.State is WheelSessionState.Ready or WheelSessionState.Applied;
        IReadOnlyList<ToolWheelItem> tools = ready ? session.Model?.Items ?? [] : [];
        var ring = session.HighlightedItem;
        var key = $"{ready}|{string.Join(',', tools.Select(t => t.Tool))}|{ring?.Tool}";
        if (!_toolsShown || key != _toolsKey)
        {
            _toolsShown = true;
            _toolsKey = key;
            RebuildTools(tools, ring);
        }

        for (var i = 0; i < _segments.Count; i++)
        {
            var on = i == session.HighlightedTool;
            _segments[i].SetFill(on ? _highlight : _fill, on);
        }

        for (var i = 0; i < _presetSegments.Count; i++)
        {
            var on = i == session.HighlightedPreset;
            _presetSegments[i].SetFill(on ? _highlight : _fill, on);
        }

        _hub.Text = session.State switch
        {
            WheelSessionState.Loading => Strings.WheelLoading,
            WheelSessionState.Applied => Strings.WheelWorking,
            _ when session.HighlightedPresetValue is { } p => ToolLabels.For(p.Parameters),
            _ when session.HighlightedItem is { } t => ToolLabels.For(t.Tool),
            _ when session.Model is { Message: not WheelMessage.None } m => UserMessages.For(m.Message),
            _ when session.Model is { Items.Count: > 0 } m => FileCount(m.Items.Max(i => i.FileIndexes.Count)),
            _ => string.Empty,
        };
    }

    /// <summary>What is under a physical-pixel screen point on the File tools wheel.</summary>
    public ToolHit ToolHitAt(int screenX, int screenY)
    {
        if (!IsVisible || !_toolsShown || _segments.Count == 0)
        {
            return ToolHit.Clear;
        }

        var p = Root.PointFromScreen(new Point(screenX, screenY));
        var (dx, dy) = (p.X - Center, p.Y - Center);
        var r = Math.Sqrt((dx * dx) + (dy * dy));
        if (r > ToolOuterRadius && r < PresetInnerRadius)
        {
            return ToolHit.Keep; // the gap between the rings: keep the tool so its ring stays reachable
        }

        if (r >= PresetInnerRadius)
        {
            var preset = _presetGeometry.HitTest(dx, dy);
            return preset.Kind == WheelHitKind.Segment && _presetSegments.Count > 0 ? ToolHit.ForPreset(preset.Index) : ToolHit.Clear;
        }

        var tool = _geometry.HitTest(dx, dy);
        return tool.Kind == WheelHitKind.Segment ? ToolHit.ForTool(tool.Index) : ToolHit.Clear;
    }

    private void SetWheelName(string name)
    {
        if (Title != name)
        {
            Title = name;
            AutomationProperties.SetName(this, name);
        }
    }

    private void RebuildTools(IReadOnlyList<ToolWheelItem> tools, ToolWheelItem? ring)
    {
        ApplyTheme();
        Root.Children.Clear();
        _segments.Clear();
        _presetSegments.Clear();
        _geometry = new WheelGeometry(tools.Count, InnerRadius, ToolOuterRadius);
        _presetGeometry = new WheelGeometry(ring?.Presets.Count ?? 0, PresetInnerRadius, OuterRadius);

        if (tools.Count == 0)
        {
            var empty = new System.Windows.Shapes.Ellipse { Width = OuterRadius * 2, Height = OuterRadius * 2, Fill = _fill, Stroke = _stroke?.Brush, IsHitTestVisible = true };
            Canvas.SetLeft(empty, Center - OuterRadius);
            Canvas.SetTop(empty, Center - OuterRadius);
            Root.Children.Add(empty);
        }
        else
        {
            // A faint backing for the preset ring area keeps the whole wheel droppable (layered windows
            // pass fully transparent pixels through) and shows where the presets appear.
            var backing = new System.Windows.Shapes.Path { Data = Annulus(PresetInnerRadius, OuterRadius), Fill = Frozen(Color.FromArgb(0x40, 0x1C, 0x26, 0x33)) };
            if (SystemParameters.HighContrast)
            {
                backing.Fill = SystemColors.WindowBrush;
            }

            Root.Children.Add(backing);
        }

        AddRing(tools.Select(t => (ToolLabels.For(t.Tool), ToolLabels.For(t.Tool), "WheelTool_" + t.Tool)).ToList(), _geometry, InnerRadius + 4, ToolOuterRadius, _segments, 11);
        if (ring is not null)
        {
            var toolName = ToolLabels.For(ring.Tool);
            AddRing(ring.Presets.Select(p => (ToolLabels.For(p.Parameters), Strings.Format(Strings.WheelPresetItemName, toolName, ToolLabels.For(p.Parameters)), "WheelPreset_" + p.Id)).ToList(), _presetGeometry, PresetInnerRadius, OuterRadius, _presetSegments, 10);
        }

        AddHub();
    }

    private void AddRing(IReadOnlyList<(string Label, string Name, string Id)> items, WheelGeometry geometry, double inner, double outer, List<WheelSegment> into, double fontSize)
    {
        var sweep = geometry.SegmentSweepRadians;
        for (var i = 0; i < items.Count; i++)
        {
            var mid = geometry.SegmentCenterRadians(i);
            var gap = items.Count > 1 ? 0.03 : 0;
            var shape = items.Count == 1 ? Annulus(inner, outer) : Sector(mid - (sweep / 2) + gap, mid + (sweep / 2) - gap, inner, outer);
            var labelAt = OnCircle((inner + outer) / 2, mid);
            var maxWidth = Math.Max(30, Math.Min((outer - inner) * 2.2, sweep * (inner + outer) / 2 * 0.9));
            var segment = new WheelSegment(shape, _fill, _stroke, items[i].Label, labelAt, _text, items[i].Name, items[i].Id, fontSize, maxWidth);
            into.Add(segment);
            Root.Children.Add(segment);
        }
    }

    /// <summary>Index of the segment under a physical-pixel screen point, or -1 for hub/outside.</summary>
    public int SegmentAt(int screenX, int screenY)
    {
        if (!IsVisible || _segments.Count == 0)
        {
            return -1;
        }

        var p = Root.PointFromScreen(new Point(screenX, screenY));
        var hit = _geometry.HitTest(p.X - Center, p.Y - Center);
        return hit.Kind == WheelHitKind.Segment ? hit.Index : -1;
    }

    private bool SameItems(WheelSession session) =>
        session.Model is { } m && m.Items.Count == _segments.Count
        && m.Items.Select(i => Strings.Format(Strings.WheelItemName, i.Label)).SequenceEqual(ItemNames);

    private static string HubTextFor(WheelSession session) => session.State switch
    {
        WheelSessionState.Loading => Strings.WheelLoading,
        WheelSessionState.Applied => Strings.WheelConverting,
        _ when session.HighlightedItem is { } item => item.Label,
        _ when session.Model is { Message: not WheelMessage.None } m => UserMessages.For(m.Message),
        _ when session.Model is { Items.Count: > 0 } m => FileCount(m.Items.Max(i => i.FileIndexes.Count)),
        _ => string.Empty,
    };

    private static string FileCount(int n) => n == 1 ? Strings.WheelOneFile : Strings.Format(Strings.WheelFileCount, n);

    private void Rebuild(WheelSession session)
    {
        ApplyTheme();
        Root.Children.Clear();
        _segments.Clear();
        _presetSegments.Clear();
        var items = session.State is WheelSessionState.Ready or WheelSessionState.Applied ? session.Model?.Items ?? [] : [];
        _geometry = new WheelGeometry(items.Count, InnerRadius, OuterRadius);

        // An empty ring (loading / message) still paints so it can receive the drag and show text.
        if (items.Count == 0)
        {
            var ring = new System.Windows.Shapes.Ellipse { Width = OuterRadius * 2, Height = OuterRadius * 2, Fill = _fill, Stroke = _stroke?.Brush, IsHitTestVisible = true };
            Canvas.SetLeft(ring, Center - OuterRadius);
            Canvas.SetTop(ring, Center - OuterRadius);
            Root.Children.Add(ring);
        }

        var sweep = _geometry.SegmentSweepRadians;
        for (var i = 0; i < items.Count; i++)
        {
            var mid = _geometry.SegmentCenterRadians(i);
            var gap = items.Count > 1 ? 0.03 : 0;
            var a0 = mid - (sweep / 2) + gap;
            var a1 = mid + (sweep / 2) - gap;
            var geometry = items.Count == 1 ? Annulus(InnerRadius + 4, OuterRadius) : Sector(a0, a1, InnerRadius + 4, OuterRadius);
            var labelAt = OnCircle((OuterRadius + InnerRadius) / 2, mid);
            var segment = new WheelSegment(geometry, _fill, _stroke, items[i].Label, labelAt, _text, Strings.Format(Strings.WheelItemName, items[i].Label), "WheelItem_" + items[i].Label);
            _segments.Add(segment);
            Root.Children.Add(segment);
        }

        AddHub();
    }

    private void AddHub()
    {
        var hub = new System.Windows.Shapes.Ellipse { Width = InnerRadius * 2, Height = InnerRadius * 2, Fill = _fill, Stroke = _stroke?.Brush };
        Canvas.SetLeft(hub, Center - InnerRadius);
        Canvas.SetTop(hub, Center - InnerRadius);
        Root.Children.Add(hub);

        _hub.Foreground = _text;
        _hub.FontSize = 13;
        _hub.Width = (InnerRadius * 2) - 8;
        _hub.TextAlignment = TextAlignment.Center;
        _hub.TextWrapping = TextWrapping.Wrap;
        _hub.IsHitTestVisible = false;
        AutomationProperties.SetAutomationId(_hub, "WheelHub");
        AutomationProperties.SetLiveSetting(_hub, AutomationLiveSetting.Polite);
        Canvas.SetLeft(_hub, Center - InnerRadius + 4);
        Canvas.SetTop(_hub, Center - 26);
        Root.Children.Add(_hub);
    }

    private void ApplyTheme()
    {
        // High contrast: system colours and visible outlines. Otherwise our own palette.
        if (SystemParameters.HighContrast)
        {
            _fill = SystemColors.WindowBrush;
            _highlight = SystemColors.HighlightBrush;
            _text = SystemColors.WindowTextBrush;
            _stroke = new Pen(SystemColors.WindowTextBrush, 2);
        }
        else
        {
            _fill = Frozen(Color.FromArgb(0xEB, 0x1C, 0x26, 0x33));
            _highlight = Frozen(Color.FromArgb(0xF5, 0x2B, 0x8C, 0x7E));
            _text = Brushes.White;
            _stroke = null;
        }
    }

    private static SolidColorBrush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private static Point OnCircle(double radius, double angle) =>
        new(Center + (radius * Math.Sin(angle)), Center - (radius * Math.Cos(angle)));

    private static Geometry Sector(double a0, double a1, double inner, double outer)
    {
        var figure = new PathFigure { StartPoint = OnCircle(outer, a0), IsClosed = true };
        var large = a1 - a0 > Math.PI;
        figure.Segments.Add(new ArcSegment(OnCircle(outer, a1), new Size(outer, outer), 0, large, SweepDirection.Clockwise, true));
        figure.Segments.Add(new LineSegment(OnCircle(inner, a1), true));
        figure.Segments.Add(new ArcSegment(OnCircle(inner, a0), new Size(inner, inner), 0, large, SweepDirection.Counterclockwise, true));
        var g = new PathGeometry([figure]);
        g.Freeze();
        return g;
    }

    private static Geometry Annulus(double inner, double outer)
    {
        var g = new CombinedGeometry(
            GeometryCombineMode.Exclude,
            new EllipseGeometry(new Point(Center, Center), outer, outer),
            new EllipseGeometry(new Point(Center, Center), inner, inner));
        g.Freeze();
        return g;
    }
}

/// <summary>What the pointer is over on the File tools wheel.</summary>
internal readonly record struct ToolHit(ToolHitKind Kind, int Index)
{
    public static readonly ToolHit Clear = new(ToolHitKind.Clear, -1);
    public static readonly ToolHit Keep = new(ToolHitKind.Keep, -1);

    public static ToolHit ForTool(int index) => new(ToolHitKind.Tool, index);

    public static ToolHit ForPreset(int index) => new(ToolHitKind.Preset, index);
}

internal enum ToolHitKind
{
    /// <summary>Hub, outside, or the preset ring with no tool highlighted: nothing highlighted.</summary>
    Clear,

    /// <summary>The gap between the rings: leave the highlight as it is.</summary>
    Keep,
    Tool,
    Preset,
}

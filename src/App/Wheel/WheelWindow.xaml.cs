using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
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
/// an outer ring); owns no logic. Transparent, topmost, non-activating (never takes focus), except in
/// focus mode: the selection hotkey's wheel takes focus like a context menu (Q7) and reports the
/// pointer itself, as there is no drag. Respects high contrast; uses no animation (reduced motion).
/// </summary>
internal sealed partial class WheelWindow : Window
{
    public const double DipSize = 336;
    public const double OuterRadius = 140;
    public const double InnerRadius = 54;
    private const double FaceRadius = 135.5;
    internal static readonly Pen Edge = new(Frozen(Color.FromArgb(70, 99, 106, 114)), 0.7);
    private const double Center = 150;

    private const double ToolOuterRadius = ToolWheelLayout.ToolOuterRadius;
    private const double PresetInnerRadius = ToolWheelLayout.PresetInnerRadius;

    private readonly List<WheelSegment> _segments = [];
    private readonly List<WheelSegment> _presetSegments = [];
    private ToolWheelLayout _toolLayout = new(0);
    private bool _toolsShown;
    private string _toolsKey = string.Empty;
    private readonly TextBlock _hub = new();
    private readonly Grid _hubBox = new();
    private readonly Border _pill = new()
    {
        CornerRadius = new CornerRadius(18),
        MinHeight = 36,
        VerticalAlignment = VerticalAlignment.Center,
        IsHitTestVisible = false,
    };
    private Brush _fill = Brushes.Transparent;
    private Brush _highlight = Brushes.Transparent;
    private Brush _text = Brushes.White;
    private Pen? _stroke;
    private WheelGeometry _geometry = new(0, InnerRadius, OuterRadius);
    private bool _focusMode;

    public WheelWindow()
    {
        InitializeComponent();
        _hubBox.Children.Add(_pill);
        _hubBox.Children.Add(new Viewbox
        {
            Child = _hub,
            StretchDirection = StretchDirection.DownOnly,
            Margin = new Thickness(5, 3, 5, 3),
        });
        Title = Strings.WheelName;
        AutomationProperties.SetName(this, Strings.WheelName);
        AutomationProperties.SetAutomationId(this, "Wheel");
        Handle = new WindowInteropHelper(this).EnsureHandle();
    }

    public nint Handle { get; }

    public IReadOnlyList<string> ItemNames => [.. _segments.Select(s => AutomationProperties.GetName(s))];

    public IReadOnlyList<string> PresetNames => [.. _presetSegments.Select(s => AutomationProperties.GetName(s))];

    public string HubText => _hub.Text;

    /// <summary>Focus mode only: the pointer moved over the wheel (physical-pixel screen point).</summary>
    public event Action<int, int>? PointerMoved;

    /// <summary>Focus mode only: a click on the wheel (physical-pixel screen point).</summary>
    public event Action<int, int>? PointerClicked;

    /// <summary>Focus mode only: another window took the focus (a click elsewhere, Alt+Tab).</summary>
    public event EventHandler? FocusLost;

    /// <summary>The selection hotkey's wheel: takes focus, so arrows, Enter and Esc go to it and not to
    /// File Explorer (Q7). Undone by <see cref="LeaveFocusMode"/> when the wheel closes.</summary>
    public void EnterFocusMode()
    {
        _focusMode = true;
        OverlayWindow.SetActivatable(Handle, true);
        Focusable = true;
        Activate();
        Focus();
    }

    public void LeaveFocusMode()
    {
        if (!_focusMode)
        {
            return;
        }

        _focusMode = false;
        Focusable = false;
        OverlayWindow.SetActivatable(Handle, false);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_focusMode)
        {
            var (x, y) = ScreenPoint(e);
            PointerMoved?.Invoke(x, y);
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_focusMode)
        {
            var (x, y) = ScreenPoint(e);
            PointerClicked?.Invoke(x, y);
        }
    }

    protected override void OnDeactivated(EventArgs e)
    {
        base.OnDeactivated(e);
        if (_focusMode)
        {
            FocusLost?.Invoke(this, EventArgs.Empty);
        }
    }

    private (int X, int Y) ScreenPoint(MouseEventArgs e)
    {
        var p = PointToScreen(e.GetPosition(this));
        return ((int)Math.Round(p.X), (int)Math.Round(p.Y));
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        OverlayWindow.MakeNonActivating(hwnd);
        HwndSource.FromHwnd(hwnd)?.AddHook(WndProc);
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        // Belt and braces with WS_EX_NOACTIVATE: a click on the wheel never takes focus (except in
        // focus mode, where the wheel already has it).
        if (msg == OverlayWindow.WmMouseActivate && !_focusMode)
        {
            handled = true;
            return OverlayWindow.MaNoActivate;
        }

        return 0;
    }

    /// <summary>Shows the wheel centered at a physical-pixel point without activating it.</summary>
    public void ShowAt(PixelPoint center, double scale, int size)
    {
        Width = Height = size / scale;
        Opacity = 0;
        if (!IsVisible)
        {
            Show();
        }

        OverlayWindow.CenterAt(Handle, center, size);
        Opacity = 1;
    }

    /// <summary>Redraws everything from the session (call after any state change).</summary>
    public void Render(WheelSession session, string? source)
    {
        ArgumentNullException.ThrowIfNull(session);
        SetWheelName(session.Model?.Items.FirstOrDefault()?.Action != null ? Strings.ActionsName : Strings.WheelName);
        var itemCount = session.State is WheelSessionState.Ready or WheelSessionState.Applied ? session.ItemCount : 0;
        if (Root.Children.Count == 0 || _toolsShown || itemCount != _segments.Count || !SameItems(session))
        {
            _toolsShown = false;
            Rebuild(session);
        }

        for (var i = 0; i < _segments.Count; i++)
        {
            var on = i == session.Highlighted;
            _segments[i].SetFill(on ? _highlight : _fill, on);
        }

        var target = HubTextFor(session);
        _hub.Text = source != null && session.State == WheelSessionState.Ready ? $"{source} → {target}" : target;
    }

    /// <summary>Redraws the File tools wheel from its session (call after any state change).</summary>
    public void Render(ToolWheelSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        SetWheelName(Strings.ToolsWheelName);
        var ready = session.State is WheelSessionState.Ready or WheelSessionState.Applied;
        IReadOnlyList<ToolWheelItem> tools = ready ? session.Model?.Items ?? [] : [];
        var ring = session.HighlightedItem;
        var key = $"{ready}|{string.Join(',', tools.Select(t => t.Id))}|{ring?.Id}";
        if (!_toolsShown || key != _toolsKey)
        {
            _toolsShown = true;
            _toolsKey = key;
            RebuildTools(tools, ring, session.HighlightedTool);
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
            _ when session.HighlightedItem is { } item && session.HighlightedPreset >= 0 && !item.IsCustom(session.HighlightedPreset) => item.PresetLabel(session.HighlightedPreset),
            _ when session.HighlightedItem is { } t && t.IsCustom(session.HighlightedPreset) => ToolLabels.Custom,
            _ when session.HighlightedItem is { } t => t.Label,
            _ when session.Model is { Message: not WheelMessage.None } m => UserMessages.For(m.Message),
            _ when session.Model is { Items.Count: > 0 } m => FileCount(m.Items.Max(i => i.FileIndexes.Count)),
            _ => string.Empty,
        };
    }

    /// <summary>What is under a physical-pixel screen point on the File tools wheel (rules in
    /// <see cref="ToolWheelLayout.HitTest"/>).</summary>
    public ToolHit ToolHitAt(int screenX, int screenY, ToolWheelSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (!IsVisible || !_toolsShown || _toolLayout.ToolCount == 0)
        {
            return ToolHit.Clear;
        }

        var p = Root.PointFromScreen(new Point(screenX, screenY));
        return _toolLayout.HitTest(p.X - Center, p.Y - Center, session.HighlightedTool, session.HighlightedItem?.ChoiceCount ?? 0);
    }

    /// <summary>The physical-pixel screen point at an offset in DIPs from the wheel's centre (tests use it
    /// to trace pointer paths through the real window, scaling and placement).</summary>
    public (int X, int Y) ScreenPointFor(double dx, double dy)
    {
        var p = Root.PointToScreen(new Point(Center + dx, Center + dy));
        return ((int)Math.Round(p.X), (int)Math.Round(p.Y));
    }

    private void SetWheelName(string name)
    {
        if (Title != name)
        {
            Title = name;
            AutomationProperties.SetName(this, name);
        }
    }

    private void RebuildTools(IReadOnlyList<ToolWheelItem> tools, ToolWheelItem? ring, int ringTool)
    {
        ApplyTheme();
        Root.Children.Clear();
        _segments.Clear();
        _presetSegments.Clear();
        _toolLayout = new ToolWheelLayout(tools.Count);
        _geometry = new WheelGeometry(tools.Count, ToolWheelLayout.HubRadius, ToolOuterRadius);

        AddBacking();
        AddRing(tools.Select(t => (t.Label, t.Label, "WheelTool_" + t.Id)).ToList(), _geometry, ToolWheelLayout.HubRadius + 2, ToolOuterRadius, _segments, 9);

        // The highlighted tool's choices: a fan on the outer band centred on its slice (design A).
        if (ring is not null && ringTool >= 0)
        {
            var toolName = ring.Label;
            var count = ring.ChoiceCount; // the presets, then "Custom…" when the tool has it
            var sweep = ToolWheelLayout.PresetSweep(count);
            for (var j = 0; j < count; j++)
            {
                var mid = _toolLayout.PresetCenter(ringTool, j, count);
                var gap = 0.01;
                var shape = Sector(mid - (sweep / 2) + gap, mid + (sweep / 2) - gap, PresetInnerRadius, FaceRadius);
                var labelAt = OnCircle((PresetInnerRadius + FaceRadius) / 2, mid);
                var maxWidth = Math.Min(74, sweep * PresetInnerRadius * 0.88);
                var custom = ring.IsCustom(j);
                var label = custom ? ToolLabels.Custom : ring.PresetLabel(j);
                var id = "WheelPreset_" + (custom ? "custom" : ring.PresetId(j));
                var segment = new WheelSegment(shape, _fill, _stroke, label, labelAt, _text, Strings.Format(Strings.WheelPresetItemName, toolName, label), id, 9, maxWidth, rotation: Math.IEEERemainder(mid * 180 / Math.PI, 180));
                _presetSegments.Add(segment);
                Root.Children.Add(segment);
            }
        }

        AddHub();
    }

    /// <summary>
    /// A solid disc behind the whole wheel. A layered window lets fully transparent pixels fall through
    /// to the window underneath, so without it the gaps between segments and rings make OLE report
    /// "drag left the wheel", which cleared the highlight (found with the owner's Crop bug, 2026-10-25).
    /// </summary>
    private void AddBacking()
    {
        if (!SystemParameters.HighContrast)
        {
            // Keep the shadow within the transparent window margins, even at fractional DPI.
            var shadow = new RadialGradientBrush();
            shadow.GradientStops.Add(new GradientStop(Color.FromArgb(45, 83, 53, 30), 0.93));
            shadow.GradientStops.Add(new GradientStop(Color.FromArgb(0, 83, 53, 30), 1));
            shadow.Freeze();
            AddDisc(147, shadow, 3);
        }
        AddDisc(OuterRadius, _fill, 0);
        if (!SystemParameters.HighContrast)
        {
            var well = new RadialGradientBrush(Colors.White, Color.FromRgb(242, 244, 246));
            well.Freeze();
            AddDisc(FaceRadius, well, 0);
        }
    }

    private void AddDisc(double radius, Brush brush, double offset)
    {
        var backing = new System.Windows.Shapes.Ellipse
        {
            Width = radius * 2,
            Height = radius * 2,
            Fill = brush,
            Stroke = _stroke?.Brush,
            IsHitTestVisible = true,
        };
        Canvas.SetLeft(backing, Center - radius);
        Canvas.SetTop(backing, Center - radius + offset);
        Root.Children.Add(backing);
    }

    private void AddRing(IReadOnlyList<(string Label, string Name, string Id)> items, WheelGeometry geometry, double inner, double outer, List<WheelSegment> into, double fontSize)
    {
        var sweep = geometry.SegmentSweepRadians;
        for (var i = 0; i < items.Count; i++)
        {
            var mid = geometry.SegmentCenterRadians(i);
            var gap = items.Count > 1 ? 0.014 : 0;
            var shape = items.Count == 1 ? Annulus(inner, outer) : Sector(mid - (sweep / 2) + gap, mid + (sweep / 2) - gap, inner, outer);
            var labelAt = OnCircle((inner + outer) / 2, mid);
            var maxWidth = Math.Min(53, sweep * inner * 0.9);
            var segment = new WheelSegment(shape, _fill, _stroke, items[i].Label, labelAt, _text, items[i].Name, items[i].Id, fontSize, maxWidth, WheelGlyph.For(items[i].Id, i), compact: true);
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
        && m.Items.Select(ItemName).SequenceEqual(ItemNames);

    private static string ItemName(WheelItem item) => item.Action != null ? item.Label : Strings.Format(Strings.WheelItemName, item.Label);

    private static string HubTextFor(WheelSession session) => session.State switch
    {
        WheelSessionState.Loading => Strings.WheelLoading,
        WheelSessionState.Applied => session.HighlightedItem?.Action != null ? Strings.WheelWorking : Strings.WheelConverting,
        _ when session.HighlightedItem is { } item => item.Label,
        _ when session.Model?.Items.FirstOrDefault() is { Action: not null } action =>
            action.FileIndexes.Count == 1 ? Strings.ActionOne : Strings.Format(Strings.ActionMany, action.FileIndexes.Count),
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

        AddBacking();

        var sweep = _geometry.SegmentSweepRadians;
        for (var i = 0; i < items.Count; i++)
        {
            var mid = _geometry.SegmentCenterRadians(i);
            var shape = items.Count switch
            {
                1 => Annulus(InnerRadius, FaceRadius),
                _ => Sector(mid - (sweep / 2) + 0.011, mid + (sweep / 2) - 0.011, InnerRadius, FaceRadius),
            };
            var item = items[i];
            var id = item.Action is { } action ? "WheelAction_" + action : "WheelItem_" + item.Label;
            var fontSize = items.Count > 9 ? 11 : 14.5;
            var glyph = item.Action != null ? WheelGlyph.For(id, i) : null;
            var maxWidth = Math.Min(60, sweep * 78);
            var segment = new WheelSegment(shape, _fill, _stroke, item.Label, OnCircle((FaceRadius + InnerRadius) / 2, mid),
                _text, ItemName(item), id, fontSize, maxWidth, glyph);
            _segments.Add(segment);
            Root.Children.Add(segment);
        }

        AddHub();
    }

    private void AddHub()
    {
        var radius = _toolsShown ? ToolWheelLayout.HubRadius : InnerRadius;
        _hub.Foreground = _text;
        _hub.FontSize = 13;
        _hub.FontFamily = WheelSegment.LabelFont;
        _hub.FontWeight = FontWeights.Bold;
        _hub.MaxWidth = 130;
        _pill.Background = SystemParameters.HighContrast ? _fill : Brushes.White;
        _pill.Effect = SystemParameters.HighContrast ? null : new System.Windows.Media.Effects.DropShadowEffect
        {
            BlurRadius = 9,
            ShadowDepth = 1,
            Color = Color.FromRgb(32, 38, 46),
            Opacity = 0.12,
        };
        _hub.TextAlignment = TextAlignment.Center;
        _hub.TextWrapping = TextWrapping.Wrap;
        _hub.IsHitTestVisible = false;
        AutomationProperties.SetAutomationId(_hub, "WheelHub");
        AutomationProperties.SetLiveSetting(_hub, AutomationLiveSetting.Polite);
        _hubBox.Width = (radius * 2) - 14;
        _hubBox.Height = radius * 1.5;
        _hub.VerticalAlignment = VerticalAlignment.Center;
        Canvas.SetLeft(_hubBox, Center - (_hubBox.Width / 2));
        Canvas.SetTop(_hubBox, Center - (_hubBox.Height / 2));
        Root.Children.Add(_hubBox);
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
            _fill = new LinearGradientBrush(Color.FromRgb(247, 248, 249), Color.FromRgb(233, 236, 238), 90);
            _fill.Freeze();
            _highlight = Frozen(Color.FromRgb(250, 78, 10));
            _text = Frozen(Color.FromRgb(32, 31, 29));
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
        double corner = Math.Min(11, (a1 - a0) * inner / 4);
        var figure = new PathFigure { StartPoint = OnCircle(outer, a0 + (corner / outer)), IsClosed = true };
        var large = a1 - a0 > Math.PI;
        figure.Segments.Add(new ArcSegment(OnCircle(outer, a1 - (corner / outer)), new Size(outer, outer), 0, large, SweepDirection.Clockwise, true));
        figure.Segments.Add(new QuadraticBezierSegment(OnCircle(outer, a1), OnCircle(outer - corner, a1), true));
        figure.Segments.Add(new LineSegment(OnCircle(inner + corner, a1), true));
        figure.Segments.Add(new QuadraticBezierSegment(OnCircle(inner, a1), OnCircle(inner, a1 - (corner / inner)), true));
        figure.Segments.Add(new ArcSegment(OnCircle(inner, a0 + (corner / inner)), new Size(inner, inner), 0, large, SweepDirection.Counterclockwise, true));
        figure.Segments.Add(new QuadraticBezierSegment(OnCircle(inner, a0), OnCircle(inner + corner, a0), true));
        figure.Segments.Add(new LineSegment(OnCircle(outer - corner, a0), true));
        figure.Segments.Add(new QuadraticBezierSegment(OnCircle(outer, a0), figure.StartPoint, true));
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

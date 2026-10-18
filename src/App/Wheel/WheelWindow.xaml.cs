using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using WheelConvt.App.Resources;
using WheelConvt.Core;
using WheelConvt.Core.Interaction;
using WheelConvt.Core.Wheel;
using WheelConvt.Native.Interaction;

namespace WheelConvt.App.Wheel;

/// <summary>
/// The ring under the cursor. Renders a <see cref="WheelSession"/>; owns no logic. Transparent, topmost,
/// non-activating (never takes focus). Respects high contrast; uses no animation (reduced motion).
/// </summary>
internal sealed partial class WheelWindow : Window
{
    public const double DipSize = 300;
    public const double OuterRadius = 140;
    public const double InnerRadius = 54;
    private const double Center = 150;

    private readonly List<WheelSegment> _segments = [];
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
        var itemCount = session.State is WheelSessionState.Ready or WheelSessionState.Applied ? session.ItemCount : 0;
        if (itemCount != _segments.Count || !SameItems(session))
        {
            Rebuild(session);
        }

        for (var i = 0; i < _segments.Count; i++)
        {
            var on = i == session.Highlighted;
            _segments[i].SetFill(on ? _highlight : _fill, on);
        }

        _hub.Text = HubTextFor(session);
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
            var geometry = items.Count == 1 ? Annulus() : Sector(a0, a1);
            var labelAt = OnCircle((OuterRadius + InnerRadius) / 2, mid);
            var segment = new WheelSegment(geometry, _fill, _stroke, items[i].Label, labelAt, _text, Strings.Format(Strings.WheelItemName, items[i].Label), "WheelItem_" + items[i].Label);
            _segments.Add(segment);
            Root.Children.Add(segment);
        }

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

    private static Geometry Sector(double a0, double a1)
    {
        var figure = new PathFigure { StartPoint = OnCircle(OuterRadius, a0), IsClosed = true };
        var large = a1 - a0 > Math.PI;
        figure.Segments.Add(new ArcSegment(OnCircle(OuterRadius, a1), new Size(OuterRadius, OuterRadius), 0, large, SweepDirection.Clockwise, true));
        figure.Segments.Add(new LineSegment(OnCircle(InnerRadius + 4, a1), true));
        figure.Segments.Add(new ArcSegment(OnCircle(InnerRadius + 4, a0), new Size(InnerRadius + 4, InnerRadius + 4), 0, large, SweepDirection.Counterclockwise, true));
        var g = new PathGeometry([figure]);
        g.Freeze();
        return g;
    }

    private static Geometry Annulus()
    {
        var g = new CombinedGeometry(
            GeometryCombineMode.Exclude,
            new EllipseGeometry(new Point(Center, Center), OuterRadius, OuterRadius),
            new EllipseGeometry(new Point(Center, Center), InnerRadius + 4, InnerRadius + 4));
        g.Freeze();
        return g;
    }
}

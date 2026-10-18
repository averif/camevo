using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using Spike.Logic;
using static Spike.App.Native.NativeMethods;

namespace Spike.App;

public sealed class WheelDropEventArgs(string? target, IReadOnlyList<string> files, IReadOnlyList<string> formats) : EventArgs
{
    /// <summary>Label of the segment the files were dropped on, or null for the hub / no segment.</summary>
    public string? Target { get; } = target;

    public IReadOnlyList<string> Files { get; } = files;

    /// <summary>Clipboard format names offered by the drag source (never file names).</summary>
    public IReadOnlyList<string> Formats { get; } = formats;
}

/// <summary>
/// Transparent, topmost, non-activating ring under the cursor. It is a normal WPF drop target
/// (WPF registers the HWND with OLE's RegisterDragDrop when AllowDrop is true), so the drag
/// source's IDataObject arrives here and CF_HDROP is read as DataFormats.FileDrop.
/// </summary>
public sealed partial class WheelOverlay : Window
{
    private const double Center = 150;
    private const double OuterRadius = 140;
    private const double InnerRadius = 54;
    private const double DipSize = 300;

    // Spike only: a fixed demo set. Phase 1 generates this from the capability matrix.
    private static readonly string[] DemoTargets = ["JPG", "PNG", "WEBP", "TIFF", "AVIF", "PDF"];

    private readonly WheelGeometry _geometry = new(DemoTargets.Length, InnerRadius, OuterRadius);
    private readonly Path[] _segments = new Path[DemoTargets.Length];
    private readonly TextBlock _hubText = new();
    private readonly Brush _segmentFill;
    private readonly Brush _segmentHover;
    private readonly Brush _foreground;
    private int _hover = -1;
    private string[] _files = [];

    public WheelOverlay()
    {
        InitializeComponent();
        var highContrast = SystemParameters.HighContrast;
        _segmentFill = highContrast ? SystemColors.WindowBrush : Frozen(Color.FromArgb(0xE6, 0x1F, 0x2A, 0x3A));
        _segmentHover = highContrast ? SystemColors.HighlightBrush : Frozen(Color.FromArgb(0xF2, 0x2B, 0x8C, 0x7E));
        _foreground = highContrast ? SystemColors.WindowTextBrush : Brushes.White;
        BuildVisuals(highContrast);
        Handle = new WindowInteropHelper(this).EnsureHandle();
    }

    public event EventHandler<WheelDropEventArgs>? Dropped;

    /// <summary>Raised on the UI thread for log lines. Never contains file names or paths.</summary>
    public event EventHandler<string>? Diagnostic;

    public nint Handle { get; }

    public bool HasDragEntered { get; private set; }

    /// <summary>Center the wheel on a physical-pixel screen point without activating it.</summary>
    public void ShowAt(int x, int y)
    {
        ResetState();
        var monitor = MonitorFromPoint(new POINT { X = x, Y = y }, MONITOR_DEFAULTTONEAREST);
        var scale = GetDpiForMonitor(monitor, MDT_EFFECTIVE_DPI, out var dpi, out _) == 0 ? dpi / 96.0 : 1.0;
        var size = (int)Math.Round(DipSize * scale);

        Opacity = 0;
        if (!IsVisible)
        {
            Show();
        }

        if (!SetWindowPos(Handle, HWND_TOPMOST, x - (size / 2), y - (size / 2), size, size, SWP_NOACTIVATE))
        {
            Diagnostic?.Invoke(this, $"SetWindowPos failed: {Marshal.GetLastPInvokeError()}");
        }

        // Crossing into a monitor with another DPI makes WPF resize the window (WM_DPICHANGED);
        // re-center using the size it actually ended up with.
        if (GetWindowRect(Handle, out var r))
        {
            var w = r.Right - r.Left;
            var h = r.Bottom - r.Top;
            if (r.Left != x - (w / 2) || r.Top != y - (h / 2))
            {
                SetWindowPos(Handle, HWND_TOPMOST, x - (w / 2), y - (h / 2), 0, 0, SWP_NOACTIVATE | SWP_NOSIZE);
            }
        }

        Opacity = 1;
    }

    public void HideWheel()
    {
        ResetState();
        Hide();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        var ex = GetWindowLong(hwnd, GWL_EXSTYLE);
        SetWindowLong(hwnd, GWL_EXSTYLE, ex | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TOPMOST);
        HwndSource.FromHwnd(hwnd)?.AddHook(WndProc);
    }

    private static nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        // Belt and braces with WS_EX_NOACTIVATE: a click on the wheel must never take focus.
        if (msg == WM_MOUSEACTIVATE)
        {
            handled = true;
            return MA_NOACTIVATE;
        }

        return 0;
    }

    private static SolidColorBrush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private static Point OnCircle(double radius, double angle) =>
        new(Center + (radius * Math.Sin(angle)), Center - (radius * Math.Cos(angle)));

    private void BuildVisuals(bool highContrast)
    {
        var sweep = _geometry.SegmentSweepRadians;
        var gap = 0.03;
        for (var i = 0; i < DemoTargets.Length; i++)
        {
            var mid = _geometry.SegmentCenterRadians(i);
            var a0 = mid - (sweep / 2) + gap;
            var a1 = mid + (sweep / 2) - gap;
            var figure = new PathFigure { StartPoint = OnCircle(OuterRadius, a0), IsClosed = true };
            figure.Segments.Add(new ArcSegment(OnCircle(OuterRadius, a1), new Size(OuterRadius, OuterRadius), 0, false, SweepDirection.Clockwise, true));
            figure.Segments.Add(new LineSegment(OnCircle(InnerRadius + 4, a1), true));
            figure.Segments.Add(new ArcSegment(OnCircle(InnerRadius + 4, a0), new Size(InnerRadius + 4, InnerRadius + 4), 0, false, SweepDirection.Counterclockwise, true));
            var geometry = new PathGeometry([figure]);
            geometry.Freeze();

            var path = new Path
            {
                Data = geometry,
                Fill = _segmentFill,
                Stroke = highContrast ? SystemColors.WindowTextBrush : null,
                StrokeThickness = highContrast ? 1 : 0,
            };
            AutomationProperties.SetName(path, $"Convert to {DemoTargets[i]}");
            _segments[i] = path;
            Root.Children.Add(path);

            var labelPos = OnCircle((OuterRadius + InnerRadius) / 2, mid);
            var label = new TextBlock
            {
                Text = DemoTargets[i],
                Foreground = _foreground,
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                Width = 70,
                TextAlignment = TextAlignment.Center,
                IsHitTestVisible = false,
            };
            Canvas.SetLeft(label, labelPos.X - 35);
            Canvas.SetTop(label, labelPos.Y - 10);
            Root.Children.Add(label);
        }

        var hub = new Ellipse
        {
            Width = InnerRadius * 2,
            Height = InnerRadius * 2,
            Fill = _segmentFill,
            Stroke = highContrast ? SystemColors.WindowTextBrush : null,
        };
        Canvas.SetLeft(hub, Center - InnerRadius);
        Canvas.SetTop(hub, Center - InnerRadius);
        Root.Children.Add(hub);

        _hubText.Foreground = _foreground;
        _hubText.FontSize = 13;
        _hubText.Width = InnerRadius * 2 - 8;
        _hubText.TextAlignment = TextAlignment.Center;
        _hubText.TextWrapping = TextWrapping.Wrap;
        _hubText.IsHitTestVisible = false;
        Canvas.SetLeft(_hubText, Center - InnerRadius + 4);
        Canvas.SetTop(_hubText, Center - 18);
        Root.Children.Add(_hubText);
    }

    private void ResetState()
    {
        _files = [];
        HasDragEntered = false;
        SetHover(-1, force: true);
    }

    private void SetHover(int index, bool force = false)
    {
        if (_hover == index && !force)
        {
            return;
        }

        if (_hover >= 0)
        {
            _segments[_hover].Fill = _segmentFill;
        }

        _hover = index;
        if (_hover >= 0)
        {
            _segments[_hover].Fill = _segmentHover;
        }

        _hubText.Text = _hover >= 0
            ? DemoTargets[_hover]
            : _files.Length switch
            {
                0 when HasDragEntered => "No files",
                0 => "…",
                1 => "1 file",
                var n => $"{n} files",
            };
    }

    private WheelHit HitTest(DragEventArgs e)
    {
        var p = e.GetPosition(Root);
        return _geometry.HitTest(p.X - Center, p.Y - Center);
    }

    private DragDropEffects EffectFor(WheelHit hit, DragEventArgs e) =>
        // Only ever Copy. Returning Move would let Explorer delete the user's original file.
        hit.Kind == WheelHitKind.Segment && _files.Length > 0
            ? e.AllowedEffects & DragDropEffects.Copy
            : DragDropEffects.None;

    private string[] ReadFiles(IDataObject data)
    {
        try
        {
            return data.GetDataPresent(DataFormats.FileDrop) && data.GetData(DataFormats.FileDrop) is string[] files
                ? files
                : [];
        }
        catch (COMException ex)
        {
            Diagnostic?.Invoke(this, $"Reading FileDrop failed: 0x{ex.HResult:X8}");
            return [];
        }
    }

    private string[] ReadFormats(IDataObject data)
    {
        try
        {
            return data.GetFormats(false);
        }
        catch (COMException ex)
        {
            Diagnostic?.Invoke(this, $"Reading formats failed: 0x{ex.HResult:X8}");
            return [];
        }
    }

    private void OnDragEnter(object sender, DragEventArgs e)
    {
        var first = !HasDragEntered;
        HasDragEntered = true;
        _files = ReadFiles(e.Data);
        if (first)
        {
            Diagnostic?.Invoke(this, $"DragEnter: {_files.Length} file(s); formats: {string.Join(", ", ReadFormats(e.Data))}; allowed effects: {e.AllowedEffects}");
        }

        var hit = HitTest(e);
        SetHover(hit.Kind == WheelHitKind.Segment ? hit.Index : -1, force: true);
        e.Effects = EffectFor(hit, e);
        e.Handled = true;
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        var hit = HitTest(e);
        SetHover(hit.Kind == WheelHitKind.Segment ? hit.Index : -1);
        e.Effects = EffectFor(hit, e);
        e.Handled = true;
    }

    private void OnDragLeave(object sender, DragEventArgs e)
    {
        // The wheel stays open when the pointer leaves it; only drop, Esc, or button-up close it.
        SetHover(-1);
        e.Handled = true;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        var hit = HitTest(e);
        var files = ReadFiles(e.Data);
        _files = files;
        e.Effects = EffectFor(hit, e);
        e.Handled = true;
        var target = hit.Kind == WheelHitKind.Segment ? DemoTargets[hit.Index] : null;
        Dropped?.Invoke(this, new WheelDropEventArgs(target, files, ReadFormats(e.Data)));
    }
}

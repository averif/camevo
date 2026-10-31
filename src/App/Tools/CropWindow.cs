using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using WheelConvt.App.Resources;
using WheelConvt.Core.Tools;

namespace WheelConvt.App.Tools;

/// <summary>
/// Crop "Custom…" (PHASE2_PLAN.md section 2, T9): pick an area on a preview, for one file. The preview's
/// pixels come from the sandboxed worker as raw BGRA (<see cref="ImagePreview"/>); this window only copies
/// them into a <see cref="WriteableBitmap"/> and never decodes an image. All rectangle logic lives in
/// <see cref="CropSelection"/>, in upright source pixels; this window only draws it and turns mouse and
/// keys into its calls. Takes focus (decision E); no animation; system colours in high contrast.
/// </summary>
internal sealed class CropWindow : Window
{
    private const double HandleSize = 9;

    private readonly Size _maxImage;
    private readonly IReadOnlyList<CropAspect> _aspects;
    private readonly CropAspect? _initialAspect;
    private readonly Grid _stage = new();
    private readonly Canvas _overlay = new() { Focusable = true, Background = Brushes.Transparent, Cursor = Cursors.Cross };
    private readonly System.Windows.Shapes.Path _dim = new() { IsHitTestVisible = false };
    private readonly Rectangle _frame = new() { IsHitTestVisible = false, StrokeThickness = 2 };
    private readonly Rectangle _frameInner = new() { IsHitTestVisible = false, StrokeThickness = 1, StrokeDashArray = [4, 3] };
    private readonly Rectangle[] _handles = [.. Enumerable.Range(0, 4).Select(_ => new Rectangle { Width = HandleSize, Height = HandleSize, IsHitTestVisible = false, StrokeThickness = 1 })];
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
    private readonly TextBlock _error = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
    private readonly ComboBox _shape = new() { MinWidth = 90, Margin = new Thickness(4, 0, 12, 0) };
    private readonly TextBox _x = Box(Strings.CropX, "CropX");
    private readonly TextBox _y = Box(Strings.CropY, "CropY");
    private readonly TextBox _w = Box(Strings.CropWidth, "CropW");
    private readonly TextBox _h = Box(Strings.CropHeight, "CropH");
    private readonly Button _ok = new() { Content = Strings.CustomOk, IsDefault = true, MinWidth = 80, Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(0, 0, 8, 0), IsEnabled = false };
    private CropSelection? _selection;
    private ImagePreview? _preview;
    private double _displayW;
    private double _displayH;
    private Drag _drag;
    private bool _updatingBoxes;

    /// <param name="aspects">The shape locks offered (the Crop presets), after "Free".</param>
    /// <param name="maxImage">The largest size the picture may take on screen, in DIPs (decision E: the
    /// window stays within 80% of the monitor).</param>
    public CropWindow(IReadOnlyList<CropAspect> aspects, CropAspect? initialAspect, Size maxImage)
    {
        _aspects = aspects;
        _initialAspect = initialAspect;
        _maxImage = new Size(Math.Max(200, maxImage.Width), Math.Max(150, maxImage.Height));
        Title = Strings.CropTitle;
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = System.Windows.ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen; // the monitor with the mouse: where the drop was
        AutomationProperties.SetAutomationId(this, "CropWindow");

        var hc = SystemParameters.HighContrast;
        _dim.Fill = hc ? null : new SolidColorBrush(Color.FromArgb(0x90, 0, 0, 0));
        _frame.Stroke = hc ? SystemColors.HighlightBrush : Brushes.White;
        _frameInner.Stroke = hc ? SystemColors.WindowTextBrush : Brushes.Black;
        foreach (var handle in _handles)
        {
            handle.Fill = hc ? SystemColors.HighlightBrush : Brushes.White;
            handle.Stroke = hc ? SystemColors.WindowTextBrush : Brushes.Black;
        }

        _error.Foreground = hc ? SystemColors.WindowTextBrush : Brushes.Firebrick;
        AutomationProperties.SetAutomationId(_error, "CropError");
        AutomationProperties.SetLiveSetting(_error, AutomationLiveSetting.Assertive);
        AutomationProperties.SetAutomationId(_status, "CropStatus");
        AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite);
        AutomationProperties.SetAutomationId(_overlay, "CropArea");
        AutomationProperties.SetName(_overlay, Strings.CropArea);
        AutomationProperties.SetHelpText(_overlay, Strings.CropHelp);
        AutomationProperties.SetAutomationId(_shape, "CropShape");
        AutomationProperties.SetName(_shape, Strings.CropShape);
        AutomationProperties.SetAutomationId(_ok, "CropOk");

        _shape.Items.Add(Strings.CropFree);
        foreach (var a in aspects)
        {
            _shape.Items.Add(string.Create(CultureInfo.CurrentCulture, $"{a.Width}:{a.Height}"));
        }

        _shape.SelectedIndex = initialAspect is { } ia && aspects.ToList().IndexOf(ia) is var i and >= 0 ? i + 1 : 0;
        _shape.IsEnabled = false;
        _shape.SelectionChanged += (_, _) =>
        {
            if (_selection is not null)
            {
                _selection.SetAspect(ChosenAspect);
                Redraw();
            }
        };

        foreach (var box in new[] { _x, _y, _w, _h })
        {
            box.IsEnabled = false;
            var isPosition = box == _x || box == _y; // the value just typed wins (CropSelection.Set)
            box.LostKeyboardFocus += (_, _) => ApplyBoxes(showErrors: true, keepPosition: isPosition);
        }

        _overlay.Children.Add(_dim);
        _overlay.Children.Add(_frame);
        _overlay.Children.Add(_frameInner);
        foreach (var handle in _handles)
        {
            _overlay.Children.Add(handle);
        }

        _overlay.MouseLeftButtonDown += OnDown;
        _overlay.MouseMove += OnMove;
        _overlay.MouseLeftButtonUp += (_, _) => EndDrag();
        _overlay.LostMouseCapture += (_, _) => _drag = default;
        _overlay.KeyDown += OnKey;

        _stage.Children.Add(new TextBlock { Text = Strings.CropLoading, Margin = new Thickness(40), HorizontalAlignment = HorizontalAlignment.Center });
        _status.Text = Strings.CropLoading;

        _ok.Click += (_, _) =>
        {
            if (Accept())
            {
                DialogResult = true;
            }
        };
        var cancel = new Button { Content = Strings.SettingsCancel, IsCancel = true, MinWidth = 80, Padding = new Thickness(12, 3, 12, 3) };
        AutomationProperties.SetAutomationId(cancel, "CropCancel");

        var fields = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        fields.Children.Add(Label(Strings.CropShape));
        fields.Children.Add(_shape);
        foreach (var (label, box) in new[] { (Strings.CropX, _x), (Strings.CropY, _y), (Strings.CropWidth, _w), (Strings.CropHeight, _h) })
        {
            fields.Children.Add(Label(label));
            fields.Children.Add(box);
        }

        Content = new StackPanel
        {
            Margin = new Thickness(12),
            Children =
            {
                _stage,
                fields,
                _status,
                new TextBlock { Text = Strings.CropHelp, TextWrapping = TextWrapping.Wrap, MaxWidth = 520, HorizontalAlignment = HorizontalAlignment.Left, Foreground = SystemColors.GrayTextBrush, Margin = new Thickness(0, 4, 0, 0) },
                _error,
                new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0), Children = { _ok, cancel } },
            },
        };
    }

    private enum DragKind
    {
        None,
        Draw,
        Move,
        Corner,
    }

    /// <summary>The area to crop, in upright source pixels, after OK.</summary>
    public CropParameters? Result { get; private set; }

    /// <summary>The shape lock in use (remembered for next time), or null for free.</summary>
    public CropAspect? ChosenAspect => _shape.SelectedIndex > 0 ? _aspects[_shape.SelectedIndex - 1] : null;

    /// <summary>The worker's preview arrived (already checked by the pool). Shows it at a size that fits
    /// the screen; small pictures are enlarged a little so they can be worked on.</summary>
    public void ShowPreview(ImagePreview preview)
    {
        ArgumentNullException.ThrowIfNull(preview);
        _preview = preview;
        var bitmap = new WriteableBitmap(preview.Width, preview.Height, 96, 96, PixelFormats.Bgra32, null);
        bitmap.WritePixels(new Int32Rect(0, 0, preview.Width, preview.Height), preview.Bgra, preview.Width * 4, 0);
        bitmap.Freeze();

        var scale = Math.Min(Math.Min(_maxImage.Width / preview.Width, _maxImage.Height / preview.Height), Math.Max(1, 320.0 / Math.Max(preview.Width, preview.Height)));
        _displayW = preview.Width * scale;
        _displayH = preview.Height * scale;
        var image = new Image { Source = bitmap, Width = _displayW, Height = _displayH, Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        AutomationProperties.SetName(image, Strings.CropArea);
        _overlay.Width = _displayW;
        _overlay.Height = _displayH;
        _stage.Children.Clear();
        _stage.Children.Add(image);
        _stage.Children.Add(_overlay);

        _selection = new CropSelection(preview.SourceWidth, preview.SourceHeight);
        _selection.SetAspect(_initialAspect is { } a && _aspects.Contains(a) ? a : null);
        foreach (var c in new Control[] { _shape, _x, _y, _w, _h, _ok })
        {
            c.IsEnabled = true;
        }

        Redraw();
        _overlay.Focus();
    }

    /// <summary>The preview couldn't be made: say why; only Cancel is left.</summary>
    public void ShowFailure(string reason)
    {
        _stage.Children.Clear();
        _stage.Children.Add(new TextBlock { Text = Strings.Format(Strings.CropFailed, reason), TextWrapping = TextWrapping.Wrap, MaxWidth = 420, Margin = new Thickness(24) });
        _status.Text = string.Empty;
        SetError(Strings.Format(Strings.CropFailed, reason));
    }

    private static TextBox Box(string label, string id)
    {
        var box = new TextBox { Width = 70, Margin = new Thickness(4, 0, 12, 0), VerticalContentAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(box, label);
        AutomationProperties.SetAutomationId(box, id);
        return box;
    }

    private static TextBlock Label(string text) => new() { Text = text, VerticalAlignment = VerticalAlignment.Center };

    private bool Accept()
    {
        if (_selection is null || !ApplyBoxes(showErrors: true))
        {
            return false;
        }

        if (_selection.IsWholeImage)
        {
            SetError(Strings.CropWholeImage);
            return false;
        }

        Result = _selection.ToParameters();
        return true;
    }

    /// <summary>Takes the four boxes into the selection (clamped into the image; see
    /// <see cref="CropSelection.Set"/> for which value wins).</summary>
    private bool ApplyBoxes(bool showErrors, bool keepPosition = false)
    {
        if (_selection is null || _updatingBoxes)
        {
            return _selection is not null;
        }

        static int? Read(TextBox b) => int.TryParse(b.Text.Trim(), NumberStyles.Integer | NumberStyles.AllowThousands, CultureInfo.CurrentCulture, out var v) ? v : null;
        if (Read(_x) is not { } x || Read(_y) is not { } y || Read(_w) is not { } w || Read(_h) is not { } h)
        {
            if (showErrors)
            {
                SetError(Strings.CropNotANumber);
            }

            return false;
        }

        if ((x, y, w, h) != (_selection.X, _selection.Y, _selection.Width, _selection.Height))
        {
            _selection.Set(x, y, w, h, keepPosition);
        }

        Redraw();
        return true;
    }

    private void SetError(string text)
    {
        _error.Text = text;
        AutomationProperties.SetName(_error, text);
    }

    // ---- Drawing ----

    private Point ToScreen(double sx, double sy) =>
        new(sx * _displayW / _selection!.ImageWidth, sy * _displayH / _selection.ImageHeight);

    private (double X, double Y) ToSource(Point p) =>
        (p.X * _selection!.ImageWidth / _displayW, p.Y * _selection.ImageHeight / _displayH);

    private void Redraw()
    {
        if (_selection is not { } s)
        {
            return;
        }

        var tl = ToScreen(s.X, s.Y);
        var br = ToScreen(s.X + s.Width, s.Y + s.Height);
        var rect = new Rect(tl, br);
        _dim.Data = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new Rect(0, 0, _displayW, _displayH)), new RectangleGeometry(rect));
        foreach (var frame in new[] { _frame, _frameInner })
        {
            Canvas.SetLeft(frame, rect.X);
            Canvas.SetTop(frame, rect.Y);
            frame.Width = Math.Max(1, rect.Width);
            frame.Height = Math.Max(1, rect.Height);
        }

        var corners = new[] { rect.TopLeft, rect.TopRight, rect.BottomLeft, rect.BottomRight };
        for (var i = 0; i < 4; i++)
        {
            Canvas.SetLeft(_handles[i], corners[i].X - (HandleSize / 2));
            Canvas.SetTop(_handles[i], corners[i].Y - (HandleSize / 2));
        }

        _updatingBoxes = true;
        _x.Text = s.X.ToString(CultureInfo.CurrentCulture);
        _y.Text = s.Y.ToString(CultureInfo.CurrentCulture);
        _w.Text = s.Width.ToString(CultureInfo.CurrentCulture);
        _h.Text = s.Height.ToString(CultureInfo.CurrentCulture);
        _updatingBoxes = false;
        var status = Strings.Format(Strings.CropSize, s.Width, s.Height, s.ImageWidth, s.ImageHeight);
        _status.Text = status;
        AutomationProperties.SetName(_status, status);
        AutomationProperties.SetItemStatus(_overlay, status);
        SetError(string.Empty);
    }

    // ---- Mouse ----

    private void OnDown(object sender, MouseButtonEventArgs e)
    {
        if (_selection is not { } s)
        {
            return;
        }

        _overlay.Focus();
        var p = e.GetPosition(_overlay);
        var tl = ToScreen(s.X, s.Y);
        var br = ToScreen(s.X + s.Width, s.Y + s.Height);
        var corners = new[] { (tl, br), (new Point(br.X, tl.Y), new Point(tl.X, br.Y)), (new Point(tl.X, br.Y), new Point(br.X, tl.Y)), (br, tl) };
        foreach (var (corner, opposite) in corners)
        {
            if (Math.Abs(p.X - corner.X) <= HandleSize && Math.Abs(p.Y - corner.Y) <= HandleSize)
            {
                var anchor = ToSource(opposite);
                _drag = new Drag(DragKind.Corner, anchor.X, anchor.Y, 0, 0);
                _overlay.CaptureMouse();
                return;
            }
        }

        var (sx, sy) = ToSource(p);
        _drag = new Rect(tl, br).Contains(p)
            ? new Drag(DragKind.Move, sx, sy, s.X, s.Y)
            : new Drag(DragKind.Draw, sx, sy, 0, 0);
        _overlay.CaptureMouse();
        e.Handled = true;
    }

    private void OnMove(object sender, MouseEventArgs e)
    {
        if (_selection is not { } s || _drag.Kind == DragKind.None || e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        var (px, py) = ToSource(e.GetPosition(_overlay));
        switch (_drag.Kind)
        {
            case DragKind.Draw:
            case DragKind.Corner:
                s.Draw(_drag.X, _drag.Y, px, py);
                break;
            case DragKind.Move:
                var targetX = _drag.StartX + (int)Math.Round(px - _drag.X);
                var targetY = _drag.StartY + (int)Math.Round(py - _drag.Y);
                s.MoveBy(targetX - s.X, targetY - s.Y);
                break;
        }

        Redraw();
    }

    private void EndDrag()
    {
        _drag = default;
        if (_overlay.IsMouseCaptured)
        {
            _overlay.ReleaseMouseCapture();
        }
    }

    // ---- Keys: arrows move by one screen pixel's worth, Shift+arrows resize ----

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (_selection is not { } s || e.Key is not (Key.Left or Key.Right or Key.Up or Key.Down))
        {
            return;
        }

        var step = Math.Max(1, (int)Math.Round(s.ImageWidth / _displayW));
        var (dx, dy) = e.Key switch
        {
            Key.Left => (-step, 0),
            Key.Right => (step, 0),
            Key.Up => (0, -step),
            _ => (0, step),
        };
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            s.ResizeBy(dx, dy);
        }
        else
        {
            s.MoveBy(dx, dy);
        }

        Redraw();
        e.Handled = true;
    }

    private readonly record struct Drag(DragKind Kind, double X, double Y, int StartX, int StartY);
}

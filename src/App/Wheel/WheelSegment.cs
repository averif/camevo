using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Media;

namespace WheelConvt.App.Wheel;

/// <summary>One ring segment. Draws its geometry and shows up to UI Automation as a list item named
/// "Convert to PNG" (screen readers, FlaUI). Not focusable: the overlay never takes focus.</summary>
internal sealed class WheelSegment : FrameworkElement
{
    private readonly Geometry _geometry;
    private readonly Pen? _stroke;
    private readonly string _label;
    private readonly Point _labelCenter;
    private readonly Brush _text;
    private readonly double _fontSize;
    private readonly double _maxTextWidth;
    private readonly WheelGlyph? _glyph;
    private readonly double _rotation;
    private readonly bool _compact;
    private Brush _fill;

    public WheelSegment(Geometry geometry, Brush fill, Pen? stroke, string label, Point labelCenter, Brush text, string automationName, string automationId, double fontSize = 15, double maxTextWidth = 0, WheelGlyph? glyph = null, double rotation = 0, bool compact = false)
    {
        _fontSize = fontSize;
        _maxTextWidth = maxTextWidth;
        _geometry = geometry;
        _fill = fill;
        _stroke = stroke;
        _glyph = glyph;
        _rotation = rotation;
        _compact = compact;
        _label = label == "WEBP" ? "WebP" : label;
        _labelCenter = labelCenter;
        _text = text;
        AutomationProperties.SetName(this, automationName);
        AutomationProperties.SetAutomationId(this, automationId);
        Focusable = false;
    }

    public bool IsHighlighted { get; private set; }

    public void SetFill(Brush fill, bool highlighted)
    {
        if (_fill == fill && highlighted == IsHighlighted)
        {
            return;
        }
        _fill = fill;
        IsHighlighted = highlighted;
        InvalidateVisual();
        AutomationProperties.SetItemStatus(this, highlighted ? "Highlighted" : string.Empty);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        var ink = IsHighlighted ? (_stroke != null ? SystemColors.HighlightTextBrush : Brushes.White) : _text;
        if (_stroke == null)
        {
            drawingContext.PushTransform(new TranslateTransform(0, 0.7));
            drawingContext.DrawGeometry(WheelWindow.Edge, new Pen(WheelWindow.Edge, 0.9), _geometry);
            drawingContext.Pop();
        }
        drawingContext.DrawGeometry(_fill, _stroke, _geometry);

        // The label is drawn here (not as a separate TextBlock) so assistive tech sees one item per
        // segment, named "Convert to PNG", without a duplicate "PNG" text element.
        var text = new FormattedText(
            _label,
            System.Globalization.CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            new Typeface(SystemFonts.MessageFontFamily, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
            _fontSize,
            ink,
            VisualTreeHelper.GetDpi(this).PixelsPerDip);
        if (_maxTextWidth > 0)
        {
            // Long tool names wrap inside their segment, centred in a box of this width.
            text.MaxTextWidth = _maxTextWidth;
            text.TextAlignment = TextAlignment.Center;
        }
        double size = _compact ? 14 : Math.Min(22, _fontSize * 2);
        var y = _labelCenter.Y;
        var rotate = new RotateTransform(_rotation, _labelCenter.X, y);
        drawingContext.PushTransform(rotate);
        // Fit the combined label and glyph within curved edges, including diagonal tools.
        var height = text.Height + (_glyph == null ? 0 : size + 3);
        var width = Math.Max(text.Width, _glyph == null ? 0 : size);
        double scale = 1;
        while (scale > 0.5 && !Fits(rotate, width * scale, height * scale))
        {
            scale -= 0.05;
        }
        drawingContext.PushTransform(new ScaleTransform(scale, scale, _labelCenter.X, y));
        if (_glyph != null)
        {
            var iconInk = IsHighlighted || _stroke != null ? ink : _glyph.Color;
            var pen = new Pen(iconInk, 1.8)
            {
                LineJoin = PenLineJoin.Round,
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round,
            };
            var top = y - ((size + 3 + text.Height) / 2);
            drawingContext.PushTransform(new TranslateTransform(_labelCenter.X - (size / 2), top));
            drawingContext.PushTransform(new ScaleTransform(size / 24, size / 24));
            drawingContext.DrawGeometry(null, pen, _glyph.Shape);
            drawingContext.Pop();
            drawingContext.Pop();
            y = top + size + 3 + (text.Height / 2);
        }
        var left = _maxTextWidth > 0 ? _labelCenter.X - (_maxTextWidth / 2) : _labelCenter.X - (text.Width / 2);
        drawingContext.DrawText(text, new Point(left, y - (text.Height / 2)));
        drawingContext.Pop();
        drawingContext.Pop();
    }

    private bool Fits(RotateTransform rotation, double width, double height)
    {
        var bounds = new Rect(_labelCenter.X - (width / 2), _labelCenter.Y - (height / 2), width, height);
        return _geometry.FillContains(rotation.Transform(bounds.TopLeft))
            && _geometry.FillContains(rotation.Transform(bounds.TopRight))
            && _geometry.FillContains(rotation.Transform(bounds.BottomRight))
            && _geometry.FillContains(rotation.Transform(bounds.BottomLeft));
    }

    protected override HitTestResult? HitTestCore(PointHitTestParameters hitTestParameters) =>
        _geometry.FillContains(hitTestParameters.HitPoint) ? new PointHitTestResult(this, hitTestParameters.HitPoint) : null;

    protected override AutomationPeer OnCreateAutomationPeer() => new SegmentPeer(this);

    private sealed class SegmentPeer(WheelSegment owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.ListItem;

        protected override string GetClassNameCore() => nameof(WheelSegment);

        protected override bool IsContentElementCore() => true;

        protected override bool IsControlElementCore() => true;
    }
}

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
    private Brush _fill;

    public WheelSegment(Geometry geometry, Brush fill, Pen? stroke, string label, Point labelCenter, Brush text, string automationName, string automationId, double fontSize = 15, double maxTextWidth = 0)
    {
        _fontSize = fontSize;
        _maxTextWidth = maxTextWidth;
        _geometry = geometry;
        _fill = fill;
        _stroke = stroke;
        _label = label;
        _labelCenter = labelCenter;
        _text = text;
        AutomationProperties.SetName(this, automationName);
        AutomationProperties.SetAutomationId(this, automationId);
        Focusable = false;
    }

    public bool IsHighlighted { get; private set; }

    public void SetFill(Brush fill, bool highlighted)
    {
        _fill = fill;
        IsHighlighted = highlighted;
        InvalidateVisual();
        AutomationProperties.SetItemStatus(this, highlighted ? "Highlighted" : string.Empty);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        drawingContext.DrawGeometry(_fill, _stroke, _geometry);

        // The label is drawn here (not as a separate TextBlock) so assistive tech sees one item per
        // segment, named "Convert to PNG", without a duplicate "PNG" text element.
        var text = new FormattedText(
            _label,
            System.Globalization.CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            new Typeface(SystemFonts.MessageFontFamily, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
            _fontSize,
            _text,
            VisualTreeHelper.GetDpi(this).PixelsPerDip);
        if (_maxTextWidth > 0)
        {
            // Long tool names wrap inside their segment, centred in a box of this width.
            text.MaxTextWidth = _maxTextWidth;
            text.TextAlignment = TextAlignment.Center;
        }
        var left = _maxTextWidth > 0 ? _labelCenter.X - (_maxTextWidth / 2) : _labelCenter.X - (text.Width / 2);
        drawingContext.DrawText(text, new Point(left, _labelCenter.Y - (text.Height / 2)));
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

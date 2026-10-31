using System.Globalization;
using System.Windows.Controls;
using WheelConvt.App.Resources;
using WheelConvt.Core.Tools;
using ToolResizeMode = WheelConvt.Core.Tools.ResizeMode;

namespace WheelConvt.App.Tools;

/// <summary>Resize "Custom…" (T9): a percent, a longest side, or a width and height that either fit
/// (keep aspect ratio, decision A) or are exact.</summary>
internal sealed class ResizeDialog : CustomDialog
{
    private readonly RadioButton _percent = Choice(Strings.ResizePercent, "ResizePercent", "resize");
    private readonly RadioButton _longEdge = Choice(Strings.ResizeLongEdge, "ResizeLongEdge", "resize");
    private readonly RadioButton _box = Choice(Strings.ResizeBox, "ResizeBox", "resize");
    private readonly TextBox _percentText = NumberBox(Strings.ResizePercent, "ResizePercentValue");
    private readonly TextBox _longEdgeText = NumberBox(Strings.ResizeLongEdge, "ResizeLongEdgeValue");
    private readonly TextBox _width = NumberBox(Strings.ResizeWidth, "ResizeWidthValue");
    private readonly TextBox _height = NumberBox(Strings.ResizeHeight, "ResizeHeightValue");
    private readonly CheckBox _keepAspect = new() { Content = Strings.ResizeKeepAspect, IsChecked = true, Margin = new System.Windows.Thickness(20, 4, 0, 0) };

    public ResizeDialog(ResizeParameters? recent)
        : base(Strings.ResizeTitle, "ResizeDialog")
    {
        System.Windows.Automation.AutomationProperties.SetAutomationId(_keepAspect, "ResizeKeepAspect");
        Body.Children.Add(_percent);
        Body.Children.Add(Row(_percentText, Label(Strings.UnitPercent)));
        Body.Children.Add(_longEdge);
        Body.Children.Add(Row(_longEdgeText, Label(Strings.UnitPixels)));
        Body.Children.Add(_box);
        Body.Children.Add(Row(Label(Strings.ResizeWidth), _width, Label(Strings.ResizeHeight), _height));
        Body.Children.Add(_keepAspect);
        Body.Children.Add(Note(Strings.ResizeKeepAspectHelp));

        // Typing in a box picks its option.
        _percentText.GotKeyboardFocus += (_, _) => _percent.IsChecked = true;
        _longEdgeText.GotKeyboardFocus += (_, _) => _longEdge.IsChecked = true;
        _width.GotKeyboardFocus += (_, _) => _box.IsChecked = true;
        _height.GotKeyboardFocus += (_, _) => _box.IsChecked = true;

        static string N(int v) => v.ToString(CultureInfo.CurrentCulture);
        switch (recent)
        {
            case { Mode: ToolResizeMode.Percent } r:
                _percent.IsChecked = true;
                _percentText.Text = N(r.Value);
                break;
            case { Mode: ToolResizeMode.Fit or ToolResizeMode.Exact } r:
                _box.IsChecked = true;
                _width.Text = r.Width > 0 ? N(r.Width) : string.Empty;
                _height.Text = r.Height > 0 ? N(r.Height) : string.Empty;
                _keepAspect.IsChecked = r.Mode == ToolResizeMode.Fit;
                break;
            default:
                _longEdge.IsChecked = true;
                _longEdgeText.Text = N(recent is { Mode: ToolResizeMode.LongEdge } l ? l.Value : 1920);
                break;
        }

        Loaded += (_, _) => (_percent.IsChecked == true ? _percentText : _longEdge.IsChecked == true ? _longEdgeText : _width).Focus();
    }

    public ResizeParameters? Result { get; private set; }

    protected override bool Accept()
    {
        var choice = _percent.IsChecked == true ? ResizeChoice.Percent : _longEdge.IsChecked == true ? ResizeChoice.LongEdge : ResizeChoice.Box;
        var (value, error) = CustomInput.Resize(choice, _percentText.Text, _longEdgeText.Text, _width.Text, _height.Text, _keepAspect.IsChecked == true);
        if (value is null)
        {
            ShowError(CustomInput.Message(error), choice switch
            {
                ResizeChoice.Percent => _percentText,
                ResizeChoice.LongEdge => _longEdgeText,
                _ => _width,
            });
            return false;
        }

        Result = value;
        return true;
    }
}

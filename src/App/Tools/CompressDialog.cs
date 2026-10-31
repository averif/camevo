using System.Globalization;
using System.Windows.Controls;
using WheelConvt.App.Resources;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Tools;

namespace WheelConvt.App.Tools;

/// <summary>Compress "Custom…" (T9): a level, or a target file size. The target is greyed out, with a
/// note, when any selected file is saved as PNG or TIFF (decision D).</summary>
internal sealed class CompressDialog : CustomDialog
{
    private readonly RadioButton _smaller = Choice(ToolLabels.For(CompressParameters.Level(CompressLevel.Smaller)), "CompressSmaller", "compress");
    private readonly RadioButton _smallest = Choice(ToolLabels.For(CompressParameters.Level(CompressLevel.Smallest)), "CompressSmallest", "compress");
    private readonly RadioButton _target = Choice(Strings.CompressTarget, "CompressTarget", "compress");
    private readonly TextBox _size = NumberBox(Strings.CompressTarget, "CompressTargetValue");
    private readonly ComboBox _unit = new() { Margin = new System.Windows.Thickness(4, 0, 0, 0), MinWidth = 60 };
    private readonly IReadOnlyList<ImageFormat> _formats;

    public CompressDialog(CompressParameters? recent, IReadOnlyList<ImageFormat> formats)
        : base(Strings.CompressTitle, "CompressDialog")
    {
        _formats = formats;
        System.Windows.Automation.AutomationProperties.SetAutomationId(_unit, "CompressTargetUnit");
        System.Windows.Automation.AutomationProperties.SetName(_unit, Strings.UnitKilobytes + " / " + Strings.UnitMegabytes);
        _unit.Items.Add(Strings.UnitKilobytes);
        _unit.Items.Add(Strings.UnitMegabytes);
        _unit.SelectedIndex = 0;

        Body.Children.Add(_smaller);
        Body.Children.Add(_smallest);
        Body.Children.Add(_target);
        Body.Children.Add(Row(_size, _unit));
        _size.GotKeyboardFocus += (_, _) => _target.IsChecked = true;

        var targetAllowed = CustomInput.TargetAllowed(formats);
        if (!targetAllowed)
        {
            _target.IsEnabled = false;
            _size.IsEnabled = false;
            _unit.IsEnabled = false;
            var note = Note(CustomInput.Message(CustomInputError.TargetNotForLossless));
            System.Windows.Automation.AutomationProperties.SetAutomationId(note, "CompressTargetNote");
            Body.Children.Add(note);
        }

        switch (recent)
        {
            case { TargetBytes: { } bytes } when targetAllowed:
                _target.IsChecked = true;
                var mb = bytes >= 1024 * 1024 && bytes % (1024 * 1024) == 0;
                _unit.SelectedIndex = mb ? 1 : 0;
                _size.Text = (mb ? bytes / (1024 * 1024) : bytes / 1024).ToString(CultureInfo.CurrentCulture);
                break;
            case { CompressionLevel: CompressLevel.Smallest, TargetBytes: null }:
                _smallest.IsChecked = true;
                break;
            default:
                _smaller.IsChecked = true;
                break;
        }

        Loaded += (_, _) => (_target.IsChecked == true ? (System.Windows.UIElement)_size : _smaller.IsChecked == true ? _smaller : _smallest).Focus();
    }

    public CompressParameters? Result { get; private set; }

    protected override bool Accept()
    {
        var level = _smallest.IsChecked == true ? CompressLevel.Smallest : CompressLevel.Smaller;
        var unit = _unit.SelectedIndex == 1 ? SizeUnit.Megabytes : SizeUnit.Kilobytes;
        var (value, error) = CustomInput.Compress(level, _target.IsChecked == true, _size.Text, unit, _formats);
        if (value is null)
        {
            ShowError(CustomInput.Message(error), _size);
            return false;
        }

        Result = value;
        return true;
    }
}

using System.Windows.Automation;
using System.Windows.Controls;
using WheelConvt.App.Resources;
using WheelConvt.Core.Formats;

namespace WheelConvt.App.Tools;

internal sealed class PdfDialog : CustomDialog
{
    private readonly TextBox _pages = NumberBox(Strings.PdfPages, "PageRange", 320);
    private readonly PasswordBox _password = new();
    private readonly PasswordBox _repeat = new();
    private readonly DataTool _tool;
    private readonly int _preset;
    public PdfOptions? Options { get; private set; }

    public PdfDialog(DataTool tool, int preset) : base(tool == DataTool.PdfExtract ? tool.Label() : tool.Label() + "   " + tool.Preset(preset), "PdfOptions")
    {
        _tool = tool;
        _preset = preset;
        if (tool == DataTool.PdfSecurity)
        {
            AddPassword(_password, preset == 0 ? Strings.PdfNew : Strings.PdfOwner);
            if (preset == 0)
            {
                AddPassword(_repeat, Strings.PdfRepeat);
            }

            Loaded += (_, _) => _password.Focus();
        }
        else
        {
            _pages.MaxLength = 2048;
            Body.Children.Add(Label(Strings.PdfPages));
            Body.Children.Add(_pages);
            if (tool == DataTool.PdfRotate)
            {
                Body.Children.Add(Note(Strings.PdfAll));
            }

            Loaded += (_, _) => _pages.Focus();
        }
    }

    private void AddPassword(PasswordBox box, string label)
    {
        AutomationProperties.SetName(box, label);
        Body.Children.Add(Label(label));
        Body.Children.Add(box);
    }

    protected override bool Accept()
    {
        if (_tool == DataTool.PdfSecurity)
        {
            var password = _password.Password;
            if (_preset == 0 && (password.Length < 8 || password != _repeat.Password || System.Text.Encoding.UTF8.GetByteCount(password) > 127))
            {
                ShowError(Strings.PdfInvalid, _password);
                return false;
            }
            if (password.Length == 0)
            {
                ShowError(Strings.PdfMissing, _password);
                return false;
            }
            Options = new PdfOptions { Password = password, Preset = _preset };
            _password.Clear();
            _repeat.Clear();
        }
        else
        {
            if (_tool == DataTool.PdfExtract && string.IsNullOrWhiteSpace(_pages.Text))
            {
                ShowError(Strings.PdfEmpty, _pages);
                return false;
            }
            Options = new PdfOptions { Pages = _pages.Text, Preset = _preset };
        }
        return true;
    }
}

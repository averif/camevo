using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using WheelConvt.App.Resources;

namespace WheelConvt.App.Tools;

/// <summary>
/// Shared frame of the Custom dialogs (PHASE2_PLAN.md section 2, T9): opened after the drop, so they may
/// take focus. Standard window chrome and system colours (high contrast works), no animation, OK as the
/// default button (Enter) and Cancel as the cancel button (Esc), and an error line screen readers
/// announce. A subclass fills <see cref="Body"/> and checks its input in <see cref="Accept"/>.
/// </summary>
internal abstract class CustomDialog : Window
{
    private readonly TextBlock _error;

    protected CustomDialog(string title, string automationId)
    {
        Title = title;
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen; // the monitor with the mouse: where the drop was
        ShowInTaskbar = true;
        AutomationProperties.SetAutomationId(this, automationId);

        Body = new StackPanel { MinWidth = 340, MaxWidth = 460 };
        _error = new TextBlock
        {
            Foreground = SystemParameters.HighContrast ? SystemColors.WindowTextBrush : Brushes.Firebrick,
            FontWeight = SystemParameters.HighContrast ? FontWeights.Bold : FontWeights.Normal,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 460,
            Margin = new Thickness(0, 8, 0, 0),
        };
        AutomationProperties.SetAutomationId(_error, "CustomError");
        AutomationProperties.SetLiveSetting(_error, AutomationLiveSetting.Assertive);

        var ok = new Button { Content = Strings.CustomOk, IsDefault = true, MinWidth = 80, Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(0, 0, 8, 0) };
        AutomationProperties.SetAutomationId(ok, "CustomOk");
        ok.Click += (_, _) =>
        {
            if (Accept())
            {
                DialogResult = true;
            }
        };
        var cancel = new Button { Content = Strings.SettingsCancel, IsCancel = true, MinWidth = 80, Padding = new Thickness(12, 3, 12, 3) };
        AutomationProperties.SetAutomationId(cancel, "CustomCancel");

        Content = new StackPanel
        {
            Margin = new Thickness(16),
            Children =
            {
                Body,
                _error,
                new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0), Children = { ok, cancel } },
            },
        };
    }

    protected StackPanel Body { get; }

    /// <summary>Checks the input; on success stores the result and returns true, otherwise shows an
    /// error (<see cref="ShowError"/>) and returns false.</summary>
    protected abstract bool Accept();

    protected void ShowError(string message, UIElement? focus = null)
    {
        _error.Text = message;
        AutomationProperties.SetName(_error, message);
        focus?.Focus();
    }

    protected static TextBox NumberBox(string label, string automationId, double width = 80)
    {
        var box = new TextBox { Width = width, Margin = new Thickness(4, 0, 4, 0), VerticalContentAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(box, label);
        AutomationProperties.SetAutomationId(box, automationId);
        return box;
    }

    protected static RadioButton Choice(string text, string automationId, string group)
    {
        var radio = new RadioButton { Content = text, GroupName = group, Margin = new Thickness(0, 6, 0, 2) };
        AutomationProperties.SetAutomationId(radio, automationId);
        return radio;
    }

    protected static TextBlock Note(string text) =>
        new() { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(20, 2, 0, 4), Foreground = SystemColors.GrayTextBrush };

    protected static StackPanel Row(params UIElement[] children)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(20, 2, 0, 2) };
        foreach (var c in children)
        {
            row.Children.Add(c);
        }

        return row;
    }

    protected static TextBlock Label(string text) => new() { Text = text, VerticalAlignment = VerticalAlignment.Center };
}

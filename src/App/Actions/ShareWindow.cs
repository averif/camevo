using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using WheelConvt.App.Resources;
using WheelConvt.Native.Shell;

namespace WheelConvt.App.Actions;

internal sealed class ShareWindow : Window
{
    private readonly CancellationTokenSource _closed = new();
    private DesktopShare? _share;

    public ShareWindow(string[] paths)
    {
        Title = Strings.ShareTitle;
        AutomationProperties.SetAutomationId(this, "ShareWindow");
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Width = 440;
        Height = 320;
        var panel = new DockPanel { Margin = new Thickness(18) };
        var help = new TextBlock { Text = Strings.ShareHelp, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) };
        AutomationProperties.SetLiveSetting(help, AutomationLiveSetting.Assertive);
        DockPanel.SetDock(help, Dock.Top);
        panel.Children.Add(help);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        var share = new Button { Content = Strings.ShareOpen, Padding = new Thickness(18, 6, 18, 6), IsDefault = true };
        var close = new Button { Content = Strings.DismissAction, Padding = new Thickness(18, 6, 18, 6), Margin = new Thickness(8, 0, 0, 0) };
        buttons.Children.Add(share);
        buttons.Children.Add(close);
        DockPanel.SetDock(buttons, Dock.Bottom);
        panel.Children.Add(buttons);
        panel.Children.Add(new ListBox { ItemsSource = paths });
        Content = panel;
        close.Click += (_, _) => Close();
        share.Click += (_, _) => _ = OpenAsync(paths, share, help);
        Closed += (_, _) =>
        {
            _closed.Cancel();
            _share?.Dispose();
            _closed.Dispose();
        };
    }

    private async Task OpenAsync(string[] paths, Button button, TextBlock help)
    {
        button.IsEnabled = false;
        try
        {
            _share ??= new DesktopShare(new WindowInteropHelper(this).Handle);
            await _share.ShowAsync(paths, Strings.Format(Strings.ShareCount, paths.Length), _closed.Token);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            help.Text = Strings.ShareFailed;
        }
        finally { button.IsEnabled = true; }
    }
}

using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using WheelConvt.App.Resources;
using WheelConvt.Core.Wheel;

namespace WheelConvt.App.Actions;

internal sealed class ShelfWindow : Window
{
    private readonly ListBox _files = new() { SelectionMode = SelectionMode.Extended };
    private readonly HashSet<string> _paths = new(StringComparer.OrdinalIgnoreCase);
    private readonly Action<PixelPoint> _convert;
    private readonly Action<string> _notify;
    private Point? _start;
    private long _time;

    public ShelfWindow(Action<PixelPoint> convert, Action<string> notify)
    {
        _convert = convert;
        _notify = notify;
        Topmost = true;
        Title = Strings.ShelfTitle;
        Width = 340;
        Height = 245;
        MinWidth = 270;
        MinHeight = 180;
        AutomationProperties.SetAutomationId(this, "Shelf");
        AutomationProperties.SetName(_files, Strings.ShelfTitle);
        var panel = new DockPanel { Margin = new Thickness(12) };
        var help = new TextBlock { Text = Strings.ShelfHelp, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(help, Dock.Top);
        panel.Children.Add(help);
        var remove = new Button { Content = Strings.ShelfRemove, HorizontalAlignment = HorizontalAlignment.Right, Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 8, 0, 0) };
        DockPanel.SetDock(remove, Dock.Bottom);
        panel.Children.Add(remove);
        panel.Children.Add(_files);
        Content = panel;
        remove.Click += (_, _) => Remove();
        _files.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Delete)
            {
                Remove();
            }
        };
        _files.PreviewMouseLeftButtonDown += (_, e) =>
        {
            _start = ItemsControl.ContainerFromElement(_files, (DependencyObject)e.OriginalSource) is ListBoxItem ? e.GetPosition(_files) : null;
            _time = Stopwatch.GetTimestamp();
        };
        _files.PreviewMouseLeftButtonUp += (_, _) => _start = null;
        _files.PreviewMouseMove += Drag;
        _files.PreviewTouchDown += (_, e) =>
        {
            if (ItemsControl.ContainerFromElement(_files, (DependencyObject)e.OriginalSource) is ListBoxItem item)
            {
                _files.SelectedItem = item;
                _start = e.GetTouchPoint(_files).Position;
                _time = Stopwatch.GetTimestamp();
            }
        };
        Stylus.SetIsPressAndHoldEnabled(_files, false);
    }

    public void Add(IEnumerable<string> paths)
    {
        foreach (var path in paths)
        {
            if (!_paths.Add(path))
            {
                continue;
            }

            var name = Path.GetFileName(path);
            var item = new ListBoxItem { Content = name.Length == 0 ? path : name, Tag = path, ToolTip = path, Padding = new Thickness(5, 7, 5, 7) };
            AutomationProperties.SetName(item, path);
            _files.Items.Add(item);
        }
    }

    private ListBoxItem[] Selected() => _files.SelectedItems.Cast<ListBoxItem>().ToArray();

    private void Remove()
    {
        foreach (var item in Selected())
        {
            _paths.Remove((string)item.Tag);
            _files.Items.Remove(item);
        }
        if (_files.Items.Count == 0)
        {
            Close();
        }
    }

    private void Drag(object sender, MouseEventArgs e)
    {
        if (_start is not { } origin || e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        var point = e.GetPosition(_files);
        if (Math.Abs(point.X - origin.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(point.Y - origin.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        _start = null;
        var paths = Selected().Select(i => (string)i.Tag).ToArray();
        if (paths.Length == 0)
        {
            return;
        }

        try
        {
            var screen = _files.PointToScreen(point);
            if (Stopwatch.GetElapsedTime(_time) >= TimeSpan.FromMilliseconds(400))
            {
                _convert(new PixelPoint((int)screen.X, (int)screen.Y));
            }

            DragDrop.DoDragDrop(_files, new DataObject(DataFormats.FileDrop, paths), DragDropEffects.Copy);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _notify(Strings.ActionFailed);
        }
    }
}

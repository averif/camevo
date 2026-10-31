using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using WheelConvt.App.Resources;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Tools;

namespace WheelConvt.App.Tools;

/// <summary>Combine "Custom…" (T9): the page size and the page order. The list starts in the order
/// Combine would use anyway (natural name order) and shows file names only on screen.</summary>
internal sealed class CombineDialog : CustomDialog
{
    private readonly ComboBox _pageSize = new() { Margin = new Thickness(0, 2, 0, 8) };
    private readonly ListBox _pages = new() { Height = 220, MinWidth = 340 };
    private readonly List<(int FileIndex, string Name)> _order;

    /// <param name="files">File index and file name of each image, in the starting order.</param>
    public CombineDialog(PdfPageSize? recentPageSize, IReadOnlyList<(int FileIndex, string Name)> files)
        : base(Strings.CombineTitle, "CombineDialog")
    {
        _order = [.. files];
        AutomationProperties.SetAutomationId(_pageSize, "CombinePageSize");
        AutomationProperties.SetName(_pageSize, Strings.CombinePageSize);
        AutomationProperties.SetAutomationId(_pages, "CombineOrder");
        AutomationProperties.SetName(_pages, Strings.CombineOrder);
        foreach (var size in Enum.GetValues<PdfPageSize>())
        {
            _pageSize.Items.Add(new ComboBoxItem { Content = ToolLabels.For(new CombineParameters(size)), Tag = size });
        }

        _pageSize.SelectedIndex = Array.IndexOf(Enum.GetValues<PdfPageSize>(), recentPageSize ?? PdfPageSize.ImageSize);

        var up = new Button { Content = Strings.CombineMoveUp, Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(0, 0, 0, 6) };
        var down = new Button { Content = Strings.CombineMoveDown, Padding = new Thickness(10, 2, 10, 2) };
        AutomationProperties.SetAutomationId(up, "CombineMoveUp");
        AutomationProperties.SetAutomationId(down, "CombineMoveDown");
        up.Click += (_, _) => Move(-1);
        down.Click += (_, _) => Move(1);
        _pages.PreviewKeyDown += (_, e) =>
        {
            if (Keyboard.Modifiers == ModifierKeys.Control && e.Key is Key.Up or Key.Down)
            {
                Move(e.Key == Key.Up ? -1 : 1);
                e.Handled = true;
            }
        };

        Body.Children.Add(Label(Strings.CombinePageSize));
        Body.Children.Add(_pageSize);
        Body.Children.Add(Label(Strings.CombineOrder));
        var list = new DockPanel { Margin = new Thickness(0, 2, 0, 0) };
        var buttons = new StackPanel { Margin = new Thickness(8, 0, 0, 0), Children = { up, down } };
        DockPanel.SetDock(buttons, Dock.Right);
        list.Children.Add(buttons);
        list.Children.Add(_pages);
        Body.Children.Add(list);
        Body.Children.Add(Note(Strings.CombineOrderHelp));
        Refill(0);
        Loaded += (_, _) => _pages.Focus();
    }

    public CombineParameters? Result { get; private set; }

    /// <summary>The file indexes in the chosen page order.</summary>
    public IReadOnlyList<int> Order => [.. _order.Select(o => o.FileIndex)];

    protected override bool Accept()
    {
        Result = new CombineParameters(_pageSize.SelectedItem is ComboBoxItem { Tag: PdfPageSize size } ? size : PdfPageSize.ImageSize);
        return true;
    }

    private void Move(int step)
    {
        var i = _pages.SelectedIndex;
        var j = i + step;
        if (i < 0 || j < 0 || j >= _order.Count)
        {
            return;
        }

        (_order[i], _order[j]) = (_order[j], _order[i]);
        Refill(j);
    }

    private void Refill(int selected)
    {
        _pages.Items.Clear();
        for (var i = 0; i < _order.Count; i++)
        {
            var item = new ListBoxItem { Content = $"{i + 1}. {_order[i].Name}" };
            AutomationProperties.SetName(item, $"{i + 1}. {_order[i].Name}");
            _pages.Items.Add(item);
        }

        _pages.SelectedIndex = Math.Clamp(selected, 0, _order.Count - 1);
        if (_pages.SelectedItem is ListBoxItem current)
        {
            current.Focus();
        }
    }
}

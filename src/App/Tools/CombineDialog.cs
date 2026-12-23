using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using WheelConvt.App.Resources;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Tools;
using WheelConvt.Core.Wheel;

namespace WheelConvt.App.Tools;

/// <summary>Reorder images, audio or videos. Only PDF jobs offer a page size.</summary>
internal sealed class CombineDialog : CustomDialog
{
    private readonly ComboBox _pageSize = new() { Margin = new Thickness(0, 2, 0, 8) };
    private readonly ListBox _pages = new() { Height = 220, MinWidth = 340 };
    private readonly List<(int FileIndex, string Name)> _order;

    public static CombineDialog ForMedia(IReadOnlyList<int> indexes, IReadOnlyList<SelectedFile> files, bool audio, bool pdf = false)
    {
        var names = indexes.OrderBy(i => System.IO.Path.GetFileName(files[i].Path), NaturalStringComparer.Instance)
            .ThenBy(i => files[i].Path, NaturalStringComparer.Instance)
            .Select(i => (i, System.IO.Path.GetFileName(files[i].Path))).ToList();
        return new CombineDialog(null, names, true, audio, pdf);
    }

    public CombineDialog(PdfPageSize? recentPageSize, IReadOnlyList<(int FileIndex, string Name)> files)
        : this(recentPageSize, files, false)
    {
    }

    private CombineDialog(PdfPageSize? recentPageSize, IReadOnlyList<(int FileIndex, string Name)> files, bool media, bool audio = false, bool pdf = false)
        : base(pdf ? Strings.PdfMerge : audio ? Strings.AudioMergeTitle : media ? Strings.MergeTitle : Strings.CombineTitle, media ? "MergeDialog" : "CombineDialog")
    {
        _order = [.. files];
        AutomationProperties.SetAutomationId(_pageSize, "CombinePageSize");
        AutomationProperties.SetName(_pageSize, Strings.CombinePageSize);
        AutomationProperties.SetAutomationId(_pages, "CombineOrder");
        AutomationProperties.SetName(_pages, pdf ? Strings.PdfOrder : audio ? Strings.AudioMergeOrder : media ? Strings.MergeOrder : Strings.CombineOrder);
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

        if (!media)
        {
            Body.Children.Add(Label(Strings.CombinePageSize));
            Body.Children.Add(_pageSize);
        }

        Body.Children.Add(Label(pdf ? Strings.PdfOrder : audio ? Strings.AudioMergeOrder : media ? Strings.MergeOrder : Strings.CombineOrder));
        var list = new DockPanel { Margin = new Thickness(0, 2, 0, 0) };
        var buttons = new StackPanel { Margin = new Thickness(8, 0, 0, 0), Children = { up, down } };
        DockPanel.SetDock(buttons, Dock.Right);
        list.Children.Add(buttons);
        list.Children.Add(_pages);
        Body.Children.Add(list);
        Body.Children.Add(Note(pdf ? Strings.CombineOrderHelp : audio ? Strings.AudioMergeHelp : media ? Strings.MergeHelp : Strings.CombineOrderHelp));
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

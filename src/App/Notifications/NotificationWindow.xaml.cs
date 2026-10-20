using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using WheelConvt.App.Resources;
using WheelConvt.Core;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Pipeline;
using WheelConvt.Native.Interaction;

namespace WheelConvt.App.Notifications;

/// <summary>Progress, result summary, Show in folder, Undo and Cancel. Sits above the notification area;
/// never takes focus from the app the user is working in (clicks still work).</summary>
internal sealed partial class NotificationWindow : Window
{
    private readonly DispatcherTimer _autoClose;
    private string? _firstOutput;

    public NotificationWindow()
    {
        InitializeComponent();
        _autoClose = new DispatcherTimer { Interval = TimeSpan.FromSeconds(12) };
        _autoClose.Tick += (_, _) =>
        {
            if (!IsMouseOver)
            {
                _autoClose.Stop();
                Hide();
            }
        };
    }

    public event EventHandler? CancelRequested;

    public event EventHandler? UndoRequested;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        OverlayWindow.MakeNonActivating(new WindowInteropHelper(this).Handle);
    }

    public void ShowProgress(int completed, int total)
    {
        _autoClose.Stop();
        Headline.Text = Strings.Format(Strings.NotifyConverting, Math.Min(completed + 1, total), total);
        Details.Text = string.Empty;
        Progress.Visibility = Visibility.Visible;
        Progress.Value = total == 0 ? 0 : (double)completed / total;
        ShowInFolderButton.Visibility = Visibility.Collapsed;
        UndoButton.Visibility = Visibility.Collapsed;
        CancelButton.Visibility = Visibility.Visible;
        Present();
    }

    public void ShowSummary(BatchSummary summary, ImageFormat target)
    {
        _firstOutput = summary.Created.FirstOrDefault()?.OutputPath;
        Headline.Text = summary.Succeeded switch
        {
            0 => Strings.NotifyNothingConverted,
            1 => Strings.Format(Strings.NotifyDoneOne, target.Label()),
            var n => Strings.Format(Strings.NotifyDoneMany, n, target.Label()),
        };

        var details = new List<string>();
        if (summary.Skipped > 0)
        {
            details.Add(Strings.Format(Strings.NotifySkipped, summary.Skipped));
        }

        if (summary.Cancelled > 0)
        {
            details.Add(Strings.Format(Strings.NotifyCancelled, summary.Cancelled));
        }

        foreach (var group in summary.Files.Where(f => f.Outcome == FileOutcome.Failed && f.Error is not null).GroupBy(f => f.Error!.Value))
        {
            details.Add($"{Strings.Format(Strings.NotifyFailed, group.Count())}: {UserMessages.For(group.Key)}");
        }

        foreach (var note in summary.Created.SelectMany(f => f.Notes ?? []).Distinct())
        {
            details.Add(UserMessages.For(note));
        }

        Details.Text = string.Join(Environment.NewLine, details);
        Progress.Visibility = Visibility.Collapsed;
        CancelButton.Visibility = Visibility.Collapsed;
        ShowInFolderButton.Visibility = _firstOutput is null ? Visibility.Collapsed : Visibility.Visible;
        UndoButton.Visibility = summary.Succeeded > 0 ? Visibility.Visible : Visibility.Collapsed;
        Present();
        _autoClose.Start();
    }

    public void ShowMessage(string headline, string details = "")
    {
        Headline.Text = headline;
        Details.Text = details;
        Progress.Visibility = Visibility.Collapsed;
        CancelButton.Visibility = Visibility.Collapsed;
        ShowInFolderButton.Visibility = Visibility.Collapsed;
        UndoButton.Visibility = Visibility.Collapsed;
        Present();
        _autoClose.Start();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Escape)
        {
            Hide();
        }
    }

    private void Present()
    {
        if (!IsVisible)
        {
            Show();
        }

        UpdateLayout();
        var area = SystemParameters.WorkArea; // primary monitor, in DIPs
        Left = area.Right - ActualWidth - 12;
        Top = area.Bottom - ActualHeight - 12;
    }

    private void OnShowInFolder(object sender, RoutedEventArgs e)
    {
        if (_firstOutput is not null && File.Exists(_firstOutput))
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe")
            {
                ArgumentList = { "/select,", _firstOutput },
                UseShellExecute = false,
            })?.Dispose();
        }
    }

    private void OnUndo(object sender, RoutedEventArgs e) => UndoRequested?.Invoke(this, EventArgs.Empty);

    private void OnCancel(object sender, RoutedEventArgs e) => CancelRequested?.Invoke(this, EventArgs.Empty);

    private void OnClose(object sender, RoutedEventArgs e)
    {
        _autoClose.Stop();
        Hide();
    }
}

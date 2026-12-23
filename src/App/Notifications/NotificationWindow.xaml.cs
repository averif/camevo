using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using WheelConvt.App.Resources;
using WheelConvt.Core;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Pipeline;
using WheelConvt.Core.Tools;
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

    public void ShowProgress(int completed, int total, bool merging = false)
    {
        _autoClose.Stop();
        Headline.Text = merging
            ? completed < total - 1
                ? Strings.Format(Strings.NotifyCheckingClips, completed + 1, total - 1)
                : Strings.Format(Strings.NotifyMerging, total - 1)
            : Strings.Format(Strings.NotifyConverting, Math.Min(completed + 1, total), total);
        Details.Text = string.Empty;
        Progress.Visibility = Visibility.Visible;
        Progress.Value = total == 0 ? 0 : (double)completed / total;
        ShowInFolderButton.Visibility = Visibility.Collapsed;
        UndoButton.Visibility = Visibility.Collapsed;
        CancelButton.Visibility = Visibility.Visible;
        Present();
    }

    /// <summary>A conversion batch: "Converted to PNG." / "3 converted to PNG."</summary>
    public void ShowSummary(BatchSummary summary, ImageFormat target) => ShowConversionSummary(summary, target.Label());

    public void ShowConversionSummary(BatchSummary summary, string label) =>
        ShowSummary(summary, summary.Succeeded switch
        {
            0 => Strings.NotifyNothingConverted,
            1 => Strings.Format(Strings.NotifyDoneOne, label),
            var n => Strings.Format(Strings.NotifyDoneMany, n, label),
        });

    /// <summary>A tool batch: "Compress: 3 files done." / "Combined 4 images into a PDF."</summary>
    public void ShowToolSummary(BatchSummary summary, ImageToolId tool) =>
        ShowSummary(summary, summary.Created.Any() switch
        {
            false => Strings.NotifyNothingChanged,
            true when tool == ImageToolId.Combine => Strings.Format(Strings.NotifyCombined, summary.Succeeded),
            true when summary.Succeeded == 1 => Strings.Format(Strings.NotifyToolDoneOne, ToolLabels.For(tool)),
            _ => Strings.Format(Strings.NotifyToolDoneMany, ToolLabels.For(tool), summary.Succeeded),
        });

    public void ShowMergeSummary(BatchSummary summary, bool audio) =>
        ShowSummary(summary, summary.Created.Any() ? Strings.Format(audio ? Strings.NotifyAudioMerged : Strings.NotifyMerged, summary.Succeeded) : Strings.NotifyNothingChanged);

    public void ShowMediaToolSummary(BatchSummary summary, string label) =>
        ShowSummary(summary, summary.Succeeded switch
        {
            0 => Strings.NotifyNothingChanged,
            1 => Strings.Format(Strings.NotifyToolDoneOne, label),
            var n => Strings.Format(Strings.NotifyToolDoneMany, label, n),
        });

    internal bool StorageError { get; set; }

    private void ShowSummary(BatchSummary summary, string headline)
    {
        _firstOutput = summary.Created.FirstOrDefault()?.OutputPath;
        Headline.Text = headline;

        var details = new List<string>();

        // Skips a tool explains ("Already as small as possible") get their reason; others are counted.
        foreach (var group in summary.Files.Where(f => f.Outcome == FileOutcome.Skipped && f.ToolSkip is not null).GroupBy(f => f.ToolSkip!.Value))
        {
            details.Add($"{Strings.Format(Strings.NotifySkipped, group.Count())}: {UserMessages.For(group.Key)}");
        }

        foreach (var group in summary.Files.Where(f => f.Outcome == FileOutcome.Skipped && f.MediaSkip is not null).GroupBy(f => f.MediaSkip!.Value))
        {
            details.Add($"{Strings.Format(Strings.NotifySkipped, group.Count())}: {UserMessages.For(group.Key)}");
        }

        if (StorageError)
        {
            details.Add(Strings.PlanStorageError);
        }
        else if (summary.Files.Any(f => f.Error == ConversionErrorCode.AllowanceExhausted))
        {
            details.Add(Strings.PlanLimit);
        }
        var plainSkips = summary.Files.Count(f => f.Error != ConversionErrorCode.AllowanceExhausted && f.Outcome == FileOutcome.Skipped && f.ToolSkip is null && f.MediaSkip is null);
        if (plainSkips > 0)
        {
            details.Add(Strings.Format(Strings.NotifySkipped, plainSkips));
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
        UndoButton.Visibility = summary.Created.Any() ? Visibility.Visible : Visibility.Collapsed;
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

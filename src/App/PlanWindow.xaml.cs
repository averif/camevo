using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using WheelConvt.App.Resources;
using WheelConvt.Core.Pipeline;

namespace WheelConvt.App;

internal partial class PlanWindow : Window
{
    private readonly StorePlan? _plan;

    internal PlanWindow(StorePlan? plan)
    {
        InitializeComponent();
        _plan = plan;
        Rules.Text = plan == null ? Strings.PlanPreviewInfo : Strings.PlanRules;
        UpdateCount();
        if (plan != null)
        {
            Controls.Visibility = Visibility.Visible;
            Loaded += (_, _) => _ = CheckAsync(false, false);
            Activated += (_, _) => UpdateCount();
        }
    }

    internal void UpdateCount()
    {
        var meter = _plan?.Meter;
        Heading.Text = meter == null ? Strings.PlanPreview :
            meter.IsPro ? Strings.PlanPro :
            meter.Remaining() is int left ? Strings.Format(Strings.PlanFree, left, MonthlyAllowance.Limit) : Strings.PlanStorageError;
    }

    private void Restore(object sender, RoutedEventArgs args) => _ = CheckAsync(false, true);

    private void Buy(object sender, RoutedEventArgs args) => _ = CheckAsync(true, false);

    private async Task CheckAsync(bool purchase, bool restore)
    {
        if (_plan == null || !Controls.IsEnabled)
        {
            return;
        }
        Controls.IsEnabled = false;
        Status.Text = Strings.PlanLoading;
        Purchase.Visibility = Visibility.Collapsed;
        try
        {
            var owner = new WindowInteropHelper(this).Handle;
            if (purchase)
            {
                Status.Text = await _plan.Client.PurchaseAsync(owner) ? Strings.PlanPending : Strings.PlanCancelled;
            }
            else
            {
                Status.Text = restore ? Strings.PlanRestored : "";
            }
            if (!await _plan.RefreshAsync())
            {
                Status.Text = Strings.PlanUnavailable;
                return;
            }
            if (_plan.Meter.IsPro)
            {
                Status.Text = "";
                return;
            }
            if (purchase && Status.Text == Strings.PlanPending)
            {
                return;
            }
            var price = await _plan.Client.PriceAsync(owner);
            if (string.IsNullOrWhiteSpace(price))
            {
                Status.Text = Strings.PlanUnavailable;
                return;
            }
            Purchase.Content = Strings.Format(Strings.PlanBuy, price);
            Purchase.Visibility = Visibility.Visible;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Status.Text = Strings.PlanUnavailable;
        }
        finally
        {
            UpdateCount();
            Controls.IsEnabled = true;
        }
    }

    private void Updates(object sender, RoutedEventArgs args) => Open("ms-windows-store://downloadsandupdates");

    private void Legal(object sender, RoutedEventArgs args) =>
        Open(Path.Combine(AppContext.BaseDirectory, "legal", ((Button)sender).Tag + ".html"));

    private void Open(string target)
    {
        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Status.Text = Strings.PlanOpenError;
        }
    }
}

using WheelConvt.Core.Pipeline;
using Windows.ApplicationModel;
using Windows.Services.Store;

namespace WheelConvt.App;

internal interface IStoreClient
{
    Task<bool> HasProAsync();
    Task<string?> PriceAsync(nint owner);
    Task<bool> PurchaseAsync(nint owner);
}

internal sealed class MicrosoftStoreClient : IStoreClient
{
    private string? _productId;

    private static StoreContext ForWindow(nint owner)
    {
        var store = StoreContext.GetDefault();
        WinRT.Interop.InitializeWithWindow.Initialize(store, owner);
        return store;
    }

    public async Task<bool> HasProAsync()
    {
        var license = await StoreContext.GetDefault().GetAppLicenseAsync();
        return license.IsActive && license.AddOnLicenses.Values.Any(x => x.IsActive && x.InAppOfferToken == StorePlan.Offer);
    }

    public async Task<string?> PriceAsync(nint owner)
    {
        var products = await ForWindow(owner).GetAssociatedStoreProductsAsync(["Durable"]);
        var offer = products.Products.Values.SingleOrDefault(p => p.InAppOfferToken == StorePlan.Offer);
        _productId = offer?.StoreId;
        return offer?.Price.FormattedPrice;
    }

    public async Task<bool> PurchaseAsync(nint owner)
    {
        var result = await ForWindow(owner).RequestPurchaseAsync(_productId ?? throw new InvalidOperationException());
        return result.Status != StorePurchaseStatus.NotPurchased;
    }
}

internal sealed class StorePlan(IStoreClient client, MonthlyAllowance meter)
{
    public const string Offer = "wheelconvt_pro";

    public MonthlyAllowance Meter { get; } = meter;
    public IStoreClient Client { get; } = client;
    private int _generation;

    public static StorePlan? Create()
    {
#if STORE_BUILD
        return new StorePlan(new MicrosoftStoreClient(), new MonthlyAllowance(Path.Combine(
            Windows.Storage.ApplicationData.Current.LocalFolder.Path, "allowance.csv"), TimeProvider.System));
#else
        return null;
#endif
    }

    public async Task<bool> RefreshAsync()
    {
        try
        {
            int generation = ++_generation;
            bool pro = await Client.HasProAsync();
            if (generation == _generation)
            {
                Meter.IsPro = pro;
            }
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Retain the last verified entitlement for this session on a transient failure.
            return false;
        }
    }

    public static async Task<bool> StartupAsync(bool enabled)
    {
        try
        {
            var task = await StartupTask.GetAsync("WheelConvtStartup");
            if (!enabled)
            {
                task.Disable();
                return task.State is StartupTaskState.Disabled or StartupTaskState.DisabledByUser;
            }
            return await task.RequestEnableAsync() == StartupTaskState.Enabled;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return false;
        }
    }
}

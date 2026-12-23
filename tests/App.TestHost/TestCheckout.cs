using WheelConvt.App;

namespace WheelConvt.App.TestHost;

internal sealed class TestCheckout : IStoreClient
{
    private int _checks;
    public Task<bool> HasProAsync() => Task.FromResult(++_checks >= 3);
    public Task<string?> PriceAsync(nint owner) => Task.FromResult<string?>("USD 9.99");
    public Task<bool> PurchaseAsync(nint owner) => Task.FromResult(true);
}

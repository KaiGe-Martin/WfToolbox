using WfToolbox.App.Services;

namespace WfToolbox.App.Views;

public partial class MainWindow
{
    private (MarketItemEntry Item, MarketPriceResult? Price)? _pendingScreenMarketQuote;
    private (MarketItemEntry Item, MarketPriceResult? Price)? _pendingScreenSidebarQuote;

    internal void RememberScreenQuote(MarketItemEntry item, MarketPriceResult? price)
    {
        _pendingScreenMarketQuote = _pendingScreenSidebarQuote = (item, price);
        ApplyPendingScreenMarketQuote();
        ApplyPendingScreenSidebarQuote();
    }

    private void ApplyPendingScreenMarketQuote()
    {
        if (!Page3.IsVisible || _pendingScreenMarketQuote is not { } quote) return;
        _pendingScreenMarketQuote = null;
        OrderManager.OpenSellers(quote.Item, quote.Price);
    }

    private void ApplyPendingScreenSidebarQuote()
    {
        if (!SidePanelMarket.IsVisible || _pendingScreenSidebarQuote is not { } quote) return;
        _ = OpenItemInRightMarketDrawerAsync(quote.Item, capturedQuote: quote.Price);
    }
}

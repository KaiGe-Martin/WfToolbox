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

    internal async Task<(bool Ok, string Message)> QuickSellAtFloorFromScreenAsync(MarketItemEntry item, int floorPrice)
    {
        if (string.IsNullOrWhiteSpace(item.Slug) || floorPrice is < 1 or > 900000)
            return (false, "当前物品无有效底价，无法上架。");

        if (!OrderManager.Connected)
            return (false, "请先在「主设置 → 账号与交易」登录 WFM 账号。");

        var account = OrderManager.AccountName;
        var status = await OrderManager.ReadPresenceAsync();
        if (status == null || !OrderManager.Connected || account != OrderManager.AccountName)
            return (false, "无法确认当前 WFM 账号状态，请稍后重试。");

        var (ok, msg) = await OrderManager.QuickPostOrderAsync(item, "sell", floorPrice, quantity: 1, rank: 0);
        if (!ok) return (false, msg);

        return status == "invisible"
            ? (true, $"已按底价 {floorPrice}p 上架 ×1（当前隐身，未改在线状态）")
            : (true, $"已按底价 {floorPrice}p 上架 ×1");
    }
}

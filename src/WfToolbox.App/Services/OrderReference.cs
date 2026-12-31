using System.Text.Json;

namespace WfToolbox.App.Services;

internal sealed record OrderReference(string Player, int Price, int Quantity, int Size, bool Own = false)
{
    internal string WhisperCommand { get; init; } = "";
    public string DisplayPlayer => Own ? "★ 我" : Player;
    public decimal UnitPrice => (decimal)Price / Size;
    public string Description => $"每笔 {Size} 件，共 {Price} 白金";
    // 只带入恰好能换算为整数白金的价格，避免舍入后错误挂单。
    public int? ForBatch(int count) => Price * count % Size == 0 ? Price * count / Size : null;

    internal static (OrderReference[] Sell, OrderReference[] Buy) Parse(
        string json, MarketWatchItem spec, string orderId, string account)
    {
        using var doc = JsonDocument.Parse(json);
        var sell = new List<OrderReference>();
        var buy = new List<OrderReference>();
        foreach (var raw in doc.RootElement.GetProperty("data").EnumerateArray())
        {
            if (!raw.TryGetProperty("user", out var user) || user.ValueKind != JsonValueKind.Object ||
                !user.TryGetProperty("status", out var status) || status.GetString() is not ("ingame" or "online") ||
                !raw.TryGetProperty("visible", out var visible) || !visible.GetBoolean()) continue;
            var type = raw.GetProperty("type").GetString();
            if (type is not ("sell" or "buy")) continue;
            var order = MarketService.ParseOrderElement(raw, spec.Name, type == "sell");
            if (order == null || string.IsNullOrWhiteSpace(order.SellerName) ||
                order.PerTrade is < 1 or > 6 || order.Quantity < order.PerTrade || !spec.MatchesAttributes(order)) continue;
            (type == "sell" ? sell : buy).Add(new(order.SellerName, order.Platinum, order.Quantity, order.PerTrade,
                order.Id == orderId || order.SellerName.Equals(account, StringComparison.OrdinalIgnoreCase))
                { WhisperCommand = order.WhisperCommand });
        }
        return (sell.OrderBy(x => x.UnitPrice).Take(5).ToArray(),
            buy.OrderByDescending(x => x.UnitPrice).Take(5).ToArray());
    }
}

using WfToolbox.App.Models;
using WfToolbox.App.Services;

namespace WfToolbox.App.Views;

public partial class MarketOrdersView
{
    private DateTime _ordersReadUtc;
    private DateTime _lastDojoUtc;
    private TradeStock? _tradeStock;

    internal async Task SyncDojoAsync(DojoTrade trade, string player, AppSettings settings, EeLogWatcherService log,
        LocalInventoryService inventory, Action<string> status)
    {
        bool SameAccount() => settings.InventorySyncEnabled && settings.SyncMarketTrades && Connected &&
            player.Length > 0 && player.Equals(log.PlayerName, StringComparison.OrdinalIgnoreCase) &&
            LocalAvatarLoadout.PlayerKey(AccountName).Equals(player, StringComparison.OrdinalIgnoreCase);
        if (!SameAccount() || _market == null || trade.Utc <= _lastDojoUtc ||
            (DateTime.UtcNow - trade.Utc).TotalSeconds is < -3 or > 60 || trade.Resolve(_market) is not { } item) return;

        // The next snapshot can already contain this trade. Never apply its difference twice.
        _lastDojoUtc = trade.Utc;
        ResetTradeSync();
        string detail = $"{(trade.Sold ? "售出" : "买入")} {trade.Name} ×{trade.Quantity} · {trade.Platinum}p";
        bool newerSnapshot = inventory.SyncedAt >= trade.Utc;
        bool applied = inventory.ApplyDojoTrade(trade, item);
        string stock = applied ? "库存已暂记" : "库存以最新快照为准";
        if (!synchronized || !IsEnabled || newerSnapshot || _ordersReadUtc >= trade.Utc ||
            !bySlug.TryGetValue(item.Slug, out var catalog) ||
            trade.Match(_ownRows.Select(row => row.Order), catalog.Id) is not { } order)
        {
            status($"{detail} · {stock}。挂单未唯一匹配或已变动，请核对。");
            return;
        }
        var expected = _ownRows.Select(r => r.Order).ToList();
        var source = _ownRows;
        bool Current() => SameAccount() && _lastDojoUtc == trade.Utc && ReferenceEquals(source, _ownRows) && synchronized;
        await RunAsync(async () =>
        {
            bool closed;
            try { closed = await account.CloseMatchedOrderAsync(order, trade.Quantity, Current, expected); }
            catch
            {
                synchronized = false;
                status($"{detail} · 登记结果不明，请刷新挂单核对，不会重试。");
                throw;
            }
            status(closed ? $"{detail} · {stock} · WFM 已登记，剩余 {order.Quantity - trade.Quantity} 件。" :
                $"{detail} · 挂单已变化，未重复登记。");
            if (SameAccount()) await RefreshAsync();
        });
    }

    private readonly HashSet<string> _changedOrders = [];

    internal void ResetTradeSync()
    {
        _tradeStock = null;
        _changedOrders.Clear();
    }

    internal async Task SyncTradeAsync(TradeStock? current, AppSettings settings, EeLogWatcherService log, Action<string> status)
    {
        bool SameAccount() => Connected && AccountName.Length > 0 && settings.InventorySyncEnabled &&
            settings.SyncMarketTrades && LocalAvatarLoadout.PlayerKey(AccountName)
                .Equals(log.PlayerName, StringComparison.OrdinalIgnoreCase);

        if (current == null || !SameAccount() || !synchronized || !IsEnabled)
        {
            ResetTradeSync();
            if (settings.SyncMarketTrades)
                status(!SameAccount() ? "请确认游戏与 WFM 已登录同一账号，并开启库存同步。" : "等待下一次完整库存同步建立对照。");
            return;
        }
        if (current.Time <= _lastDojoUtc) return;
        var previous = _tradeStock;
        if (previous != null && current.Time <= previous.Time) return;
        _tradeStock = current;
        if (previous == null)
        {
            status("库存对照已建立，等待下一次同步。");
            return;
        }
        var changed = _changedOrders.ToHashSet();
        _changedOrders.Clear();
        if (current.Platinum == previous.Platinum) return;

        var items = bySlug.Values.ToDictionary(item => item.Id);
        var orders = _ownRows.Select(r => (r.Order, Slug: items.GetValueOrDefault(r.Order.ItemId)?.Slug ?? "")).ToList();
        bool StillCurrent() => SameAccount() && ReferenceEquals(_tradeStock, current);
        string previousStatus = StatusMessage;
        await RunAsync(async () =>
        {
            status("正在核对库存与挂单组合。");
            var sets = new Dictionary<string, Dictionary<InventoryQuoteKey, int>>();
            var direction = current.Platinum > previous.Platinum ? "sell" : "buy";
            try
            {
                foreach (var (order, slug) in orders)
                {
                    if (order.Type != direction || order.Platinum > Math.Abs(current.Platinum - previous.Platinum)) continue;
                    if (slug.Length == 0) throw new InvalidOperationException("未找到挂单物品。");
                    if (slug.EndsWith("_set", StringComparison.Ordinal)) sets[slug] = await account.SetPartsAsync(slug);
                    if (!StillCurrent()) { StatusMessage = previousStatus; return; }
                }
            }
            catch
            {
                status("无法完整核对挂单或套装清单，本次未自动登记。");
                throw;
            }
            var trades = current.Match(previous, orders, sets);
            if (trades == null || trades.Any(t => changed.Contains(t.Order.Id)))
            {
                StatusMessage = previousStatus;
                status("未找到唯一且未改动的挂单组合，未自动登记。");
                return;
            }

            var expected = orders.Select(o => o.Order).ToList();
            var completed = new List<string>();
            foreach (var (order, quantity) in trades)
            {
                string name = _ownRows.First(r => r.Order.Id == order.Id).Name;
                string progress = completed.Count == 0 ? "" : $"已登记 {string.Join("、", completed)}。";
                bool closed;
                try
                {
                    closed = await account.CloseMatchedOrderAsync(order, quantity, StillCurrent, expected);
                }
                catch
                {
                    synchronized = false;
                    status($"{progress}「{name}」结果未确认，已停止登记，请刷新挂单核对，不会自动重试。");
                    throw;
                }
                if (!closed)
                {
                    status($"{progress}挂单或账号发生变化，已停止登记，请核对剩余挂单。");
                    if (SameAccount()) await RefreshAsync();
                    return;
                }
                int left = order.Quantity - quantity;
                completed.Add($"{name} ×{quantity}（剩余 {left}）");
                expected.Remove(order);
                if (left > 0) expected.Add(order with { Quantity = left });
            }

            status($"{DateTime.Now:HH:mm}　已{(direction == "sell" ? "售出" : "购买")} {string.Join("、", completed)}。");
            await RefreshAsync();
            foreach (var trade in trades) _changedOrders.Remove(trade.Order.Id);
        });
    }
}

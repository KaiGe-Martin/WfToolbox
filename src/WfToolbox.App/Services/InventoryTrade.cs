namespace WfToolbox.App.Services;

internal sealed record TradeStock(DateTimeOffset Time, long Platinum, Dictionary<InventoryQuoteKey, long> Counts)
{
    internal List<(PersonalOrder Order, int Quantity)>? Match(TradeStock old,
        IEnumerable<(PersonalOrder Order, string Slug)> orders,
        Dictionary<string, Dictionary<InventoryQuoteKey, int>>? sets = null)
    {
        if (Time <= old.Time || Platinum == old.Platinum) return null;
        long payment = Math.Abs(Platinum - old.Platinum);
        bool selling = Platinum > old.Platinum;
        var remaining = new Dictionary<InventoryQuoteKey, long>();
        var candidates = new List<(PersonalOrder Order, Dictionary<InventoryQuoteKey, int> Parts, bool Set)>();
        foreach (var (order, slug) in orders)
        {
            if (slug.Length == 0 || order.Type != (selling ? "sell" : "buy") || order.Platinum < 1 ||
                order.Platinum > payment || order.PerTrade is < 1 or > 6 || order.Quantity < 1 ||
                order.Charges != null || order.AmberStars != null || order.CyanStars != null) continue;
            bool set = slug.EndsWith("_set", StringComparison.Ordinal);
            var parts = set ? sets?.GetValueOrDefault(slug)
                : new Dictionary<InventoryQuoteKey, int> { [new(slug, order.Rank, order.Subtype)] = 1 };
            if (parts == null || parts.Count == 0 || parts.Values.Any(n => n < 1)) return null;
            foreach (var key in parts.Keys)
            {
                long delta = Counts.GetValueOrDefault(key) - old.Counts.GetValueOrDefault(key);
                remaining[key] = selling ? -delta : delta;
            }
            if (parts.All(p => remaining[p.Key] >= p.Value)) candidates.Add((order, parts, set));
        }

        // 先分配整套，再用散件消耗余量。未选中的物品允许有与交易无关的变化。
        candidates.Sort((a, b) => b.Set.CompareTo(a.Set));
        var selected = new List<(int Index, int Quantity)>();
        List<(PersonalOrder Order, int Quantity)>? result = null;
        // 极端情况下若无法穷尽搜索，就不能确认唯一性。
        int budget = 50000;
        bool ambiguous = false;
        void Search(int start, long unpaid)
        {
            if (--budget < 0) return;
            if (unpaid == 0)
            {
                if (selected.Any(t => candidates[t.Index].Parts.Keys.Any(k => remaining[k] != 0))) return;
                if (result != null) ambiguous = true;
                else result = selected.Select(t => (candidates[t.Index].Order, t.Quantity)).ToList();
                return;
            }
            for (int i = start; i < candidates.Count && !ambiguous && budget > 0; i++)
            {
                var (order, parts, set) = candidates[i];
                int batch = order.PerTrade ?? 1;
                long available = parts.Min(p => remaining[p.Key] / p.Value);
                long limit = Math.Min(available, Math.Min(order.Quantity, 9999));
                limit = Math.Min(limit, unpaid / order.Platinum * batch);
                for (long qty = set ? batch : available; qty > 0 && qty <= limit && !ambiguous && budget > 0; qty += batch)
                {
                    if (qty % batch != 0) break;
                    foreach (var (key, count) in parts) remaining[key] -= count * qty;
                    selected.Add((i, (int)qty));
                    Search(i + 1, unpaid - qty / batch * order.Platinum);
                    selected.RemoveAt(selected.Count - 1);
                    foreach (var (key, count) in parts) remaining[key] += count * qty;
                }
            }
        }
        Search(0, payment);
        return ambiguous || budget <= 0 ? null : result;
    }
}

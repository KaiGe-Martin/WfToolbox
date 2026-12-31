using System.Text.RegularExpressions;

namespace WfToolbox.App.Services;

internal sealed record DojoTrade(string Name, bool Sold, int Quantity, int Platinum, DateTime Utc)
{
    // Only exact, unranked single-item trades. Never infer an item from platinum alone.
    internal MarketItemEntry? Resolve(MarketService market)
    {
        var matches = market.Items.Where(i => i.NameZh == Name || i.NameEn == Name).Take(2).ToList();
        if (matches.Count != 1) return null;
        var item = matches[0];
        return !item.MaxRank.HasValue && !item.IsRelic && !LocalInventoryService.IsModOrArcane(item)
            && !item.Slug.EndsWith("_set", StringComparison.Ordinal) && item.GameRef.Length > 0
            && (item.Tags.Contains("component") || item.Tags.Contains("blueprint")) ? item : null;
    }

    internal PersonalOrder? Match(IEnumerable<PersonalOrder> orders, string id)
    {
        var candidates = orders.Where(o => o.ItemId == id && o.Type == (Sold ? "sell" : "buy") &&
            o.Visible && o.Quantity >= Quantity && o.Rank == null && o.Charges == null &&
            o.AmberStars == null && o.CyanStars == null && o.Subtype == null &&
            (o.PerTrade ?? 1) > 0 && Quantity % (o.PerTrade ?? 1) == 0 &&
            (long)o.Platinum * Quantity == (long)Platinum * (o.PerTrade ?? 1)).Take(2).ToList();
        return candidates.Count == 1 ? candidates[0] : null;
    }
}

internal sealed class DojoTradeReader
{
    private DateTime _start;
    private int _step;
    private string _given = "";
    private string _received = "";
    private DateTime _lastSuccess;

    internal void Reset() { _step = 0; _given = _received = ""; }

    internal DojoTrade? Observe(string line, DateTime utc, bool replay)
    {
        if (replay) { Reset(); return null; }
        if (line.Contains("Dialog.lua: Dialog::CreateOkCancel(description=确定接受这项交易？你提供的道具是：", StringComparison.Ordinal))
        {
            Reset();
            _start = utc;
            if (utc != default) _step = 1;
            return null;
        }
        if (_step == 0) return null;
        string text = line.Trim();
        if (text.Length == 0) return null;
        if (_step == 1) { _given = text; _step++; return null; }
        if (_step == 2)
        {
            if (text.StartsWith("而你将会从", StringComparison.Ordinal) && text.EndsWith("处收到：", StringComparison.Ordinal)) _step++;
            else Reset();
            return null;
        }
        if (_step == 3)
        {
            int i = text.IndexOf(", title= leftItem=/Menu/Confirm_Item_Ok, rightItem=/Menu/Confirm_Item_Cancel)", StringComparison.Ordinal);
            if (i <= 0) { Reset(); return null; }
            _received = text[..i].Trim();
            _step++;
            return null;
        }
        if (line.Contains("Dialog.lua: Dialog::CreateOk(description=交易成功！,", StringComparison.Ordinal))
        {
            var given = _given;
            var received = _received;
            Reset();
            if (utc <= _lastSuccess || utc < _start || utc - _start > TimeSpan.FromMinutes(2)) return null;
            _lastSuccess = utc;
            var sold = received.StartsWith("白金 × ", StringComparison.Ordinal);
            var money = sold ? received : given;
            var goods = sold ? given : received;
            if (!money.StartsWith("白金 × ", StringComparison.Ordinal) || !int.TryParse(money[5..], out int platinum) || platinum < 1) return null;
            var match = Regex.Match(goods, @"^([^\r\n×]+?)(?: × (\d+))?$");
            int count = 1;
            if (!match.Success || match.Groups[1].Value == "白金" || (match.Groups[2].Success &&
                (!int.TryParse(match.Groups[2].Value, out count) || count < 1))) return null;
            return new(match.Groups[1].Value, sold, count, platinum, utc);
        }
        if (line.Contains("Trade.lua: DBG: HudVis") || line.Contains("Dialog.lua: Dialog::Create") ||
            line.Contains("Current time:") || utc - _start > TimeSpan.FromMinutes(2)) Reset();
        return null;
    }
}

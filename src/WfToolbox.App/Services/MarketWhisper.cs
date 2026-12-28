using System.Text.RegularExpressions;

namespace WfToolbox.App.Services;

internal sealed record MarketWhisper(MarketItemEntry Item, string Label, int? Rank, int Quantity, int Platinum, bool Buying)
{
    // 仅处理用户粘贴或框选的文字，不读取剪贴板或发送私聊。
    internal static bool TryParse(string text, MarketService market, out MarketWhisper? result)
    {
        result = null;
        if (!text.Contains("want to", StringComparison.OrdinalIgnoreCase)) return false;
        text = Regex.Replace(text, @"\s+", " ");
        var matches = Regex.Matches(text, @"\bI want to (buy|sell)(?: your| my)?\s*:?\s+(.+?)\s+for\s+(\d+)\s*(?:platinum|p)\b", RegexOptions.IgnoreCase);
        if (matches.Count == 0) return text.Contains("I want to buy", StringComparison.OrdinalIgnoreCase)
            || text.Contains("I want to sell", StringComparison.OrdinalIgnoreCase);
        if (matches.Count != 1) return true;
        var match = matches[0];
        if (!int.TryParse(match.Groups[3].Value, out int price) || price < 1) return true;
        var name = match.Groups[2].Value.Trim(' ', '"', '“', '”', '[', ']');
        var qty = Regex.Match(name, @"^(\d+)\s*[x×]\s*|\s+[x×]\s*(\d+)$", RegexOptions.IgnoreCase);
        int count = 1;
        if (qty.Success)
        {
            if (!int.TryParse(qty.Groups[1].Success ? qty.Groups[1].Value : qty.Groups[2].Value, out count)
                || count is < 1 or > 9999) return true;
            name = name.Remove(qty.Index, qty.Length).Trim(' ', '"', '“', '”', '[', ']');
        }
        var rank = Regex.Match(name, @"\s+\(rank\s+(\d+)\)$", RegexOptions.IgnoreCase);
        int? level = null;
        if (rank.Success && int.TryParse(rank.Groups[1].Value, out int r))
        {
            name = name[..rank.Index].TrimEnd('"', ']', ' ');
            level = r;
        }
        var item = market.FindByEnglishName(name);
        if (item != null && (!level.HasValue || level <= item.MaxRank))
        {
            bool buying = match.Groups[1].Value.Equals("buy", StringComparison.OrdinalIgnoreCase);
            var action = buying ? "对方想买" : "对方想卖";
            var quantity = $" ×{count}";
            result = new(item, $"{action}{quantity} · 消息报价 {match.Groups[3].Value}p" + (level.HasValue ? $" · R{level}" : ""), level, count, price, buying);
        }
        return true;
    }
}

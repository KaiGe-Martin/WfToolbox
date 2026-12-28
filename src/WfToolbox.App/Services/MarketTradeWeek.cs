using System.Text.Json;

namespace WfToolbox.App.Services;

public sealed record TradeDay(DateTime Date, int Volume, double Price);

public static class MarketTradeWeek
{
    // 使用最近指定数量的已结束的 UTC 日期，和 Market 的 90days 日线时间戳对齐。
    public static List<TradeDay> Parse(string json, DateTime utcToday, MarketSellOrder? offer, int dayCount = 7)
    {
        using var doc = JsonDocument.Parse(json);
        var rows = doc.RootElement.GetProperty("payload").GetProperty("statistics_closed").GetProperty("90days");
        var result = new List<TradeDay>();
        foreach (var row in rows.EnumerateArray())
        {
            var date = row.GetProperty("datetime").GetDateTimeOffset().UtcDateTime.Date;
            if (date < utcToday.Date.AddDays(-dayCount) || date >= utcToday.Date) continue;
            int? Number(string key) => row.TryGetProperty(key, out var n) && n.TryGetInt32(out int value) ? value : null;
            var subtype = row.TryGetProperty("subtype", out var type) ? type.GetString() : null;
            if ((subtype ?? "regular") != (offer?.Subtype ?? "regular") ||
                Number("amber_stars") != offer?.AmberStars || Number("cyan_stars") != offer?.CyanStars ||
                Number("charges") != offer?.Charges) continue;
            int? rowRank = row.TryGetProperty("mod_rank", out var level) && level.TryGetInt32(out int r) ? r : null;
            if (rowRank != offer?.Rank) continue;
            int volume = row.GetProperty("volume").GetInt32();
            if (volume > 0 && row.TryGetProperty("wa_price", out var price) && price.TryGetDouble(out double value) && value > 0)
                result.Add(new TradeDay(date, volume, value));
        }
        return result.OrderBy(x => x.Date).ToList();
    }

    public static double Average(IReadOnlyList<TradeDay> days) =>
        days.Sum(x => x.Volume * x.Price) / days.Sum(x => (long)x.Volume);
}

namespace WfToolbox.App.Services;

public sealed record RelicNodeRow(string Place, string Context, string Chance)
{
    private double Probability => double.TryParse(Chance.Trim().TrimEnd('%'),System.Globalization.NumberStyles.Float,
        System.Globalization.CultureInfo.InvariantCulture,out var p) ? p : -1;
    public static List<RelicNodeRow> ForRelic(RelicInfoEntry relic, DropCodexService codex, bool resurgence, int? aya = null)
    {
        if (resurgence)
            return [new("瓦奇娅", "火星 · 玛鲁市集 / 游戏内商店 · Prime 重生", aya.HasValue ? $"{aya} 阿耶精华" : "兑换")];

        if (relic.Vaulted) return [new("已入库，无法掉落", "仍可开启库存遗物或向玩家购买。", "")];
        var entry = codex.FindExact(relic.FullNameEn + " Relic");
        if (entry?.Sources.Count > 0)
            return entry.Sources.Select(s => FromSource(s.Where, s.Kind, s.Detail)).Distinct().OrderByDescending(s=>s.Probability).ToList();
        if (relic.DropSources.Count > 0)
            return relic.DropSources.Select(s => FromSource(s.Place, "", $"{s.Chance:0.##}%")).Distinct().OrderByDescending(s=>s.Probability).ToList();
        return [new("暂无节点记录", "本地掉落表尚未收录该遗物的刷取节点。", "")];
    }

    private static RelicNodeRow FromSource(string where, string kind, string chance)
    {
        string place = where, rotation = "", region = "";
        int suffix = place.LastIndexOf(" (", StringComparison.Ordinal);
        if (suffix >= 0 && place.EndsWith(')'))
        {
            rotation = place[(suffix + 2)..^1];
            place = place[..suffix];
            if (rotation.Contains("储藏箱") && place.EndsWith(" (Caches)", StringComparison.OrdinalIgnoreCase))
                place = place[..^" (Caches)".Length];
        }
        int dash = place.IndexOf(" - ", StringComparison.Ordinal);
        if (dash > 0) { region = place[..dash]; place = place[(dash + 3)..]; }
        var context = string.Join(" · ", new[] { region, rotation.Length > 0 ? rotation : kind }.Where(s => s.Length > 0));
        return new(place, context, chance);
    }
}

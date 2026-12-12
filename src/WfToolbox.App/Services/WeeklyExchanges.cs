namespace WfToolbox.App.Services;

internal sealed record WeeklyExchangeLine(string Title, string Detail, string Vendor, string Location, DateTime Start, string Key)
    : TaskLine(Title, Detail, Mode: "exchange", Start: Start, End: Start.AddDays(7), Key: Key);

internal static class WeeklyExchanges
{
    // 2026-12-07（UTC 周一）实测为 Zaw 裂罅 MOD，按中继站八周轮换推算。
    private static readonly DateTime RotationAnchor = new(2026,12,7,0,0,0,DateTimeKind.Utc);
    private static readonly (string Name,int Cost)[] TeshinRotation =
    [
        ("裂罅 MOD",75), ("30,000 内融核心",150), ("裂罅 MOD",75),
        ("裂罅 MOD",75), ("Umbra Forma 蓝图",150), ("50,000 赤毒",55),
        ("裂罅 MOD",75), ("Forma ×3",75)
    ];

    internal static DateTime WeekStart(DateTime utc) => utc.Date.AddDays(-((int)utc.DayOfWeek + 6) % 7);

    public static TaskSection ForWeek(DateTime utcNow, int ayaCount = 0)
    {
        var start = WeekStart(utcNow);
        int week = (int)((start-RotationAnchor).TotalDays/7);
        var (weeklyItem,cost) = TeshinRotation[(week%8 + 8)%8];
        var teshin = (Vendor: "泰辛", Location: "中继站");
        var palladino = (Vendor: "Palladino", Location: "地球 · 钢铁守望");
        var acrithis = (Vendor: "言录使", Location: "居住舱");
        TaskLine Item((string Vendor, string Location) seller, string id, string title, string details) =>
            new WeeklyExchangeLine(title, details, seller.Vendor, seller.Location, start, $"{start:yyyy-MM-dd}/{id}");
        TaskLine Aya(int amount) => Item(("卡图拉斯特", "佩里塔 · 播世绿洲"), $"catulast/aya-{amount}",
            $"阿耶精华 ×{amount}", $"{15 * amount} 提纯拉沙利 · " +
            (ayaCount == 0 ? "每周限兑 1 次" : $"本周日志共 {ayaCount}/3 笔"));
        return new("每周物品兑换",
        [
            Item(teshin, "teshin/rotation", weeklyItem, $"每周轮换 · {cost} 钢铁精华"),
            Item(teshin, "teshin/cipher", "裂罅破解器", "每周 1 个 · 20 钢铁精华"),
            Item(palladino, "palladino/riven-1", "裂罅 MOD ①", "10 裂罅碎块"),
            Item(palladino, "palladino/riven-2", "裂罅 MOD ②", "10 裂罅碎块"),
            Item(palladino, "palladino/kuva", "35,000 赤毒", "10 裂罅碎块"),
            Item(palladino, "palladino/cipher", "裂罅破解器", "10 裂罅碎块"),
            Item(palladino, "palladino/endo", "6,000 内融核心", "10 裂罅碎块"),
            Item(acrithis, "acrithis/riven", "裂罅 MOD", "本周轮到时 · 常规 15 / 同伴 20 苦栓"),
            Item(acrithis, "acrithis/forma", "Forma 蓝图", "本周轮到时 · 10 苦栓"),
            Item(acrithis, "acrithis/kuva", "10,000 赤毒", "本周轮到时 · 10 苦栓"),
            Item(acrithis, "acrithis/husks-kuva", "14,000 赤毒", "每周最多 3 份 · 25 急行蛛外壳 / 份"),
            Item(("鸟三", "解剖圣所"), "bird3/shard", "执刑官源力石", "每周 1 颗 · 30,000 卡维亚声望"),
            Aya(5), Aya(10), Aya(15)
        ]);
    }
}

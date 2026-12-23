namespace WfToolbox.App.Services;

internal sealed record WeeklyExchangeLine(string Title, string Detail, string Vendor, string Location, DateTime Start, string Key)
    : TaskLine(Title, Detail, Mode: "exchange", Start: Start, End: Start.AddDays(7), Key: Key);

internal static class WeeklyExchanges
{
    internal sealed record RewardIcon(string Name, string Icon);
    internal static readonly RewardIcon[] NatahgasaRewards =
    [
        new("Umbra Forma", "pack://application:,,,/WfToolbox;component/Assets/CodexIcons/NataFormaUmbra.png"),
        new("全能 Forma", "pack://application:,,,/WfToolbox;component/Assets/CodexIcons/NataFormaOmega.png"),
        new("裂罅熔接器", "pack://application:,,,/WfToolbox;component/Assets/CodexIcons/NataRivenSplicer.png"),
        new("裂罅破解器", "pack://application:,,,/WfToolbox;component/Assets/CodexIcons/NataRivenIdentifier.png"),
        new("曲翼枪械赋能槽连接器", "pack://application:,,,/WfToolbox;component/Assets/CodexIcons/NataWeaponArchGunArcaneUnlocker.png"),
        new("武器特殊功能槽连接器", "pack://application:,,,/WfToolbox;component/Assets/CodexIcons/NataWeaponUtilityUnlocker.png"),
        new("蔚蓝 Tau 融造源力石", "pack://application:,,,/WfToolbox;component/Assets/CodexIcons/NataArchonCrystalBorealMythic.png"),
        new("琥珀 Tau 融造源力石", "pack://application:,,,/WfToolbox;component/Assets/CodexIcons/NataArchonCrystalNiraMythic.png"),
        new("紫晶执刑官源力石", "pack://application:,,,/WfToolbox;component/Assets/CodexIcons/NataArchonCrystalViolet.png"),
        new("黄玉执刑官源力石", "pack://application:,,,/WfToolbox;component/Assets/CodexIcons/NataArchonCrystalOrange.png"),
        new("荧尘 200 × 5", "pack://application:,,,/WfToolbox;component/Assets/CodexIcons/NataDistillPoints.png"),
        new("赤毒 20,000 × 5", "pack://application:,,,/WfToolbox;component/Assets/CodexIcons/NataKuva.png"),
        new("3 天 MOD 掉落几率加成", "pack://application:,,,/WfToolbox;component/Assets/CodexIcons/NataModDropChanceBooster3DayStoreItem.png"),
        new("3 天经验加成", "pack://application:,,,/WfToolbox;component/Assets/CodexIcons/NataAffinityBooster3DayStoreItem.png"),
    ];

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
            Item(acrithis, "acrithis/reminder", "每周商店提醒", "查看苦栓商品与急行蛛外壳兑换"),
            Item(("鸟三", "解剖圣所"), "bird3/shard", "执刑官源力石", "每周 1 颗 · 30,000 卡维亚声望"),
            Aya(5), Aya(10), Aya(15),
            Item(("娜塔喀萨", "Tau 星系"), "natahgasa/reminder", "每周珍稀兑换",
                "熔城联盟 5 级解锁 · 以下为往周出现过的奖励，本周商品及限购数量以游戏内为准")
        ]);
    }
}

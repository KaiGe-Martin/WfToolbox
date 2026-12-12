using System.Text.Json;

namespace WfToolbox.App.Services;

internal sealed record StandingTarget(string Tag, string Name, string? DailyField, int? MaxRank = 5);
internal sealed record StandingRow(string Tag, string Name, string Rank, string Today, string Balance);
public sealed record StandingAffiliation(int Rank, int Standing);
public sealed record KahlMission(int Week, int Index, bool Completed);
public sealed record StandingSnapshot(DateTime ReadUtc, Dictionary<string, StandingAffiliation> Affiliations,
    Dictionary<string, int> DailyRemaining, int? AnalyzedMushrooms, int? KahlStock, KahlMission[] KahlMissions)
{
    internal static StandingTarget[] Targets { get; } =
    [
        new("CetusSyndicate", "Ostron", "DailyAffiliationCetus"),
        new("QuillsSyndicate", "夜羽", "DailyAffiliationQuills"),
        new("SolarisSyndicate", "索拉里斯联盟", "DailyAffiliationSolaris"),
        new("VoxSyndicate", "索拉里斯之声", "DailyAffiliationVox"),
        new("VentKidsSyndicate", "通风小子", "DailyAffiliationVentkids"),
        new("NightcapJournalSyndicate", "夜帽 · 野植图鉴", null),
        new("EntratiSyndicate", "英择谛", "DailyAffiliationEntrati"),
        new("NecraloidSyndicate", "殁世械灵", "DailyAffiliationNecraloid", 3),
        new("EntratiLabSyndicate", "卡维亚", "DailyAffiliationCavia"),
        new("ZarimanSyndicate", "坚守者", "DailyAffiliationZariman"),
        new("LibrarySyndicate", "中枢 Simaris", "DailyAffiliationLibrary", null),
        new("HexSyndicate", "六人组", "DailyAffiliationHex"),
        new("TauFornaxSyndicate", "熔城（TAU）", "DailyAffiliationTaufornax"),
        new("HighMoonSyndicate", "佩里塔（TAU）", "DailyAffiliationGlaive"),
        new("KahlSyndicate", "卡尔驻军 · 切片哥", null)
    ];

    private const string StockType = "/Lotus/Types/Items/MiscItems/KahlCreds";
    private const string MushroomPrefix = "/Lotus/Types/Items/MushroomJournal/";
    private static readonly DateTime KahlEpoch = new(2014, 2, 10, 0, 0, 0, DateTimeKind.Utc);
    private static readonly int[] RankThresholds = [0, 5000, 27000, 71000, 141000, 240000, 372000];
    // Total samples for all three analysis stages, keyed by the game's journal entry type.
    private static readonly Dictionary<string, int> MushroomTotals = new()
    {
        ["Plain"] = 4,
        ["Cold"] = 18, ["Electric"] = 18, ["Heat"] = 18, ["Impact"] = 18,
        ["Puncture"] = 18, ["Slash"] = 18, ["Toxin"] = 18,
        ["Blast"] = 24, ["Corrosive"] = 24, ["Gas"] = 24,
        ["Magnetic"] = 24, ["Radiation"] = 24, ["Viral"] = 24,
        ["Tau"] = 30, ["Void"] = 30
    };

    internal static StandingSnapshot? Read(JsonElement root, DateTime readUtc)
    {
        if (Prop(root, "Affiliations").ValueKind != JsonValueKind.Array) return null;
        var affiliations = new Dictionary<string, StandingAffiliation>();
        KahlMission[] kahl = [];
        foreach (var row in Rows(root, "Affiliations"))
        {
            var tag = Prop(row, "Tag").ToString();
            if (!Targets.Any(t => t.Tag == tag)) continue;
            affiliations[tag] = new(Number(row, "Title") ?? 0, Number(row, "Standing") ?? 0);
            if (tag == "KahlSyndicate")
                kahl = Rows(row, "WeeklyMissions")
                    .Where(m => Number(m, "WeekCount") is >= 0 && Number(m, "MissionIndex") is >= 0)
                    .Select(m => new KahlMission(Number(m, "WeekCount")!.Value, Number(m, "MissionIndex")!.Value,
                        Prop(m, "CompletedMission").ValueKind == JsonValueKind.True)).ToArray();
        }

        var daily = new Dictionary<string, int>();
        foreach (var target in Targets)
            if (target.DailyField is { } field && Number(root, field) is >= 0 and int remaining)
                daily[target.Tag] = remaining;

        var colony = Prop(root, "NokkoColony");
        int? mushrooms = Prop(colony, "JournalEntries").ValueKind == JsonValueKind.Array
            ? Rows(colony, "JournalEntries").Where(MushroomAnalyzed).Select(e => Prop(e, "EntryType").ToString()).Distinct().Count()
            : null;
        int? stock = Prop(root, "MiscItems").ValueKind == JsonValueKind.Array
            ? Rows(root, "MiscItems").Where(e => Prop(e, "ItemType").ToString() == StockType).Sum(e => Number(e, "ItemCount") ?? 0)
            : null;
        return new(readUtc, affiliations, daily, mushrooms, stock, kahl);
    }

    internal static StandingRow[] DisplayRows(StandingSnapshot? profile, StandingSnapshot? inventory, DateTime nowUtc)
    {
        var latest = profile != null && (inventory == null || profile.ReadUtc >= inventory.ReadUtc) ? profile : inventory;
        return Targets.Select(t =>
        {
            var progress = latest?.Affiliations.GetValueOrDefault(t.Tag);
            var rank = t.MaxRank is int maxRank
                ? $"{(progress == null ? "—" : progress.Rank.ToString())} / {maxRank}" : "无等级";
            string balance = "待同步";
            if (t.Tag == "NightcapJournalSyndicate")
            {
                var count = inventory?.AnalyzedMushrooms ?? (progress?.Rank == 5 ? 16 : (int?)null);
                balance = $"{(count is int value ? value.ToString() : "—")} / 16 种";
            }
            else if (t.Tag == "KahlSyndicate")
                balance = inventory?.KahlStock is int stock ? $"{stock:N0} 存货储备" : "待同步库存";
            else if (progress is { } p && p.Rank is >= 0 and <= 5)
            {
                int floor = t.MaxRank == null ? 0 : RankThresholds[p.Rank];
                int ceiling = t.MaxRank == null ? 125000 : RankThresholds[p.Rank + 1] - floor;
                balance = $"{Math.Max(0, p.Standing - floor):N0} / {ceiling:N0}";
            }

            var today = t.DailyField == null ? "—" : latest != null && latest.ReadUtc.Date == nowUtc.Date &&
                latest.DailyRemaining.TryGetValue(t.Tag, out var remaining) ? $"{remaining:N0}" : "待同步";
            return new StandingRow(t.Tag, t.Name, rank, today, balance);
        }).ToArray();
    }

    internal (bool? Done, string? Mission) KahlWeek(DateTime weekStartUtc)
    {
        int week = (int)((weekStartUtc - KahlEpoch).TotalDays / 7);
        var mission = KahlMissions.Where(m => !m.Completed && m.Week <= week).MaxBy(m => m.Week);
        var name = mission == null ? null : (mission.Index % 3) switch
        {
            0 => "隐蔽破坏", 1 => "垃圾回收", _ => "越狱"
        };
        if (ReadUtc < weekStartUtc || KahlMissions.Length == 0) return (null, name);
        bool done = KahlMissions.Any(m => m.Completed && m.Week == week) ||
            KahlMissions.Any(m => !m.Completed && m.Week == week + 1) && KahlMissions.Any(m => m.Completed && m.Week <= week);
        return (done, name);
    }

    private static bool MushroomAnalyzed(JsonElement entry)
    {
        string path = Prop(entry, "EntryType").ToString();
        const string suffix = "MushroomJournalItem";
        return path.StartsWith(MushroomPrefix, StringComparison.Ordinal) && path.EndsWith(suffix, StringComparison.Ordinal) &&
            path.Length > MushroomPrefix.Length + suffix.Length &&
            MushroomTotals.TryGetValue(path[MushroomPrefix.Length..^suffix.Length], out int count) &&
            Number(entry, "Progress") >= count;
    }

    private static JsonElement Prop(JsonElement obj, string key) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(key, out var value) ? value : default;
    private static int? Number(JsonElement obj, string key) =>
        Prop(obj, key) is { ValueKind: JsonValueKind.Number } value && value.TryGetInt32(out int n) ? n : null;
    private static IEnumerable<JsonElement> Rows(JsonElement obj, string key) =>
        Prop(obj, key) is { ValueKind: JsonValueKind.Array } value ? value.EnumerateArray() : [];
}


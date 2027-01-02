using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WfToolbox.App.Services;

internal sealed record FarmingGoal(string Name, string English, string Category, int Target = 1,
    int Priority = 1, string Note = "", int? Manual = null, bool Collected = false, int? Rank = null)
{
    public string Key => Category == "自定义" ? "custom:" + Name : English.Length > 0 ? "item:" + English : "zh:" + Name;
    public static int Copies(int rank) => (rank + 1) * (rank + 2) / 2;

    public long? Stock(LocalInventoryService inventory, MarketItemEntry? item)
    {
        if (Manual.HasValue || Category == "自定义") return Manual;
        if (!inventory.HasSnapshot) return null;
        if (item?.Tags.Contains("arcane_enhancement") == true)
            return inventory.HasUpgradeInventory
                ? inventory.ModsAndArcanes.Where(u => u.Slug == item.Slug)
                    .Sum(u => (long)u.Count * Copies(u.Rank)) : null;
        if (item != null) return inventory.ScreenOwned(item);
        return inventory.CodexOwned(new DropCodexEntry { NameEn = English, NameZh = Name });
    }
}

internal sealed class FarmingGoalStore(string path)
{
    private readonly object _gate = new();
    private List<FarmingGoal>? _cached;
    private DateTime _cachedWriteUtc;
    private long _cachedLength = -1;

    public List<FarmingGoal> Read()
    {
        lock (_gate)
        {
            var info = new FileInfo(path);
            if (!info.Exists)
            {
                _cached = [];
                _cachedWriteUtc = default;
                _cachedLength = -1;
                return [];
            }
            if (_cached != null && _cachedWriteUtc == info.LastWriteTimeUtc && _cachedLength == info.Length)
                return [.. _cached];

            var goals = JsonSerializer.Deserialize<List<FarmingGoal>>(File.ReadAllText(path));
            if (goals == null || goals.Any(g => g is null || string.IsNullOrWhiteSpace(g.Name) ||
                g.Note == null || g.English == null || g.Category == null || g.Priority is < 0 or > 2 || g.Target < 1 || g.Manual < 0))
                throw new InvalidDataException("目标文件格式异常，已保留原文件。");
            _cached = [.. goals];
            _cachedWriteUtc = info.LastWriteTimeUtc;
            _cachedLength = info.Length;
            return goals;
        }
    }

    public void Save(FarmingGoal goal, bool remove = false, FarmingGoal? replaceCustom = null)
    {
        lock (_gate)
        {
            var goals = Read();
            if (replaceCustom != null)
            {
                if (replaceCustom.Category != "自定义" || replaceCustom.Name != goal.Name || !goals.Remove(replaceCustom) ||
                    goals.Any(g => g.Key.Equals(goal.Key, StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidDataException("目标已变更，请重新打开后再关联。");
            }
            goals.RemoveAll(x => StringComparer.OrdinalIgnoreCase.Equals(x.Key, goal.Key));
            if (!remove) goals.Add(goal);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(goals));
            File.Move(temp, path, true);
            var info = new FileInfo(path);
            _cached = [.. goals];
            _cachedWriteUtc = info.Exists ? info.LastWriteTimeUtc : default;
            _cachedLength = info.Exists ? info.Length : -1;
        }
    }
}

internal sealed record FarmingNeed(string Name, string English, long Missing, int Priority, string Reason, bool Unverified = false)
{
    public string Key => string.IsNullOrEmpty(English) ? "zh:" + Name : English;
    public string Amount => Unverified ? $"目标 {Missing:N0}（库存待核）" : $"缺 {Missing:N0}";
}
internal sealed record FarmDrop(FarmingNeed Need, string Detail);
internal enum FarmSource { Other, Direct, Relic }
internal sealed record FarmRoute(string Place, FarmDrop[] Drops, FarmSource Source)
{
    public int Hits => Drops.Length;
    public string Detail => string.Join("\n", Drops.Select(d => d.Detail));
}

internal static class FarmingRoutes
{
    public static List<FarmingNeed> Combine(IEnumerable<FarmingNeed> needs) =>
        needs.Where(n => n.Missing > 0)
            .GroupBy(n => n.Key, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First() with
            {
                Missing = group.Max(n => n.Missing),
                Priority = group.Max(n => n.Priority),
                Unverified = group.Any(n => n.Unverified),
                Reason = string.Join("、", group.Select(n => n.Reason).Distinct())
            }).ToList();

    internal static bool Usable(DropSourceRecord source) =>
        !string.IsNullOrWhiteSpace(source.Where) && source.Kind is not
            ("入库状态" or "内含奖励" or "制作费用" or "制作材料" or "轮换说明" or "战甲强化" or "武器强化");

    private static string Describe(DropSourceRecord source, string node)
    {
        if (source.Kind == "星图资源" && source.Where.Contains('、'))
            return $"星图资源  {source.Detail}".TrimEnd();
        return $"{source.Kind} {source.Where[node.Length..]} {source.Detail}".Trim();
    }

    public static List<FarmRoute> Build(IEnumerable<FarmingNeed> needs, Func<FarmingNeed, IEnumerable<DropSourceRecord>> lookup,
        IReadOnlyList<FarmingNeed>? focus = null)
    {
        var keys = focus?.Select(n => n.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        bool Selected(FarmingNeed need) => keys == null || keys.Contains(need.Key);
        // 当前目标用自身缺口，其余目标用合并缺口。已完成的目标只在主动选中时查出处。
        var combined = Combine(needs);
        if (focus != null)
        {
            combined.RemoveAll(Selected);
            combined.InsertRange(0, focus.DistinctBy(n => n.Key, StringComparer.OrdinalIgnoreCase));
        }
        static FarmSource SourceType(DropSourceRecord source) => source.Kind switch
        {
            "虚空遗物" or "开遗物" => FarmSource.Relic,
            "星图资源" or "主要来源" or "任务推荐" or "高收益节点" or "采集" or "采集节点" => FarmSource.Direct,
            _ => FarmSource.Other
        };
        var hits = from need in combined
                   from source in lookup(need)
                   where Usable(source)
                   from place in source.Kind == "星图资源" ? source.Where.Split('、') : new[] { source.Where }
                   let node = source.Kind == "任务轮次" ? Regex.Replace(place, @"\s*[(（][^()（）]*轮[)）]$", "") : place
                   where node.Length > 0
                   select (need, source, node);
        return hits.GroupBy(x => x.node.Trim()).Where(g => g.Any(x => Selected(x.need))).Select(group =>
        {
            var drops = group.GroupBy(x => x.need)
                .OrderByDescending(g => Selected(g.Key)).ThenByDescending(g => g.Key.Priority)
                .Select(t => new FarmDrop(t.Key, string.Join(" / ", t.Select(x => Describe(x.source, x.node)).Distinct())))
                .ToArray();
            return new FarmRoute(group.Key, drops, group.Where(x => Selected(x.need)).Max(x => SourceType(x.source)));
        }).OrderByDescending(r => r.Source).ThenByDescending(r => r.Hits)
          .ThenByDescending(r => r.Drops.Max(d => d.Need.Priority)).ToList();
    }
}

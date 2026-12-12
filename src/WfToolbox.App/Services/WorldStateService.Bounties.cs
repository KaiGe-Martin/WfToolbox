using System.Globalization;
using System.Text.Json;
using WfToolbox.App.Models;

namespace WfToolbox.App.Services;

public partial class WorldStateService
{
    internal static IReadOnlyDictionary<string, string> BountyRegions { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["CetusSyndicate"] = "夜灵平野",
        ["SolarisSyndicate"] = "奥布山谷",
        ["EntratiSyndicate"] = "魔胎之境",
        ["ZarimanSyndicate"] = "扎里曼号",
        ["EntratiLabSyndicate"] = "解剖圣所",
        ["HexSyndicate"] = "霍瓦尼亚",
        ["TauFornaxSyndicate"] = "熔城（TAU）"
    };

    internal static string[] BountyMissionTypes { get; } =
    [
        "歼灭", "捕获", "破坏", "生存", "刺杀", "防御", "移动防御", "镜像防御", "间谍", "救援",
        "挖掘", "中断", "元素转换", "虚空覆涌", "虚空洪流", "虚空决战", "传承种收割",
        "作乱", "黑产", "资源回收", "净化", "夺取资源", "搜寻储藏箱", "伏击"
    ];

    internal static IReadOnlyDictionary<string, string> BountyTiers { get; } = new Dictionary<string, string>
    {
        ["1"] = "等级 1", ["2"] = "等级 2", ["3"] = "等级 3", ["4"] = "等级 4", ["5"] = "等级 5",
        ["6"] = "等级 6", ["7"] = "等级 7 · 抗病毒", ["steel"] = "等级 6 · 钢铁专属", ["narmer"] = "合一众"
    };

    private readonly HashSet<(string Map, string Slot, string Mission, DateTime Expiry)> _seenBounties = [];
    public event Action<BountyJobItem>? WatchedBountySpawned;

    internal static bool MatchesBountyWatch(BountyJobItem bounty, BountyWatchFilter filter) =>
        filter.MissionTypes.Contains(bounty.MissionTypeZh) &&
        filter.Regions.Contains(bounty.RegionKey) && filter.Tiers.Contains(bounty.TierKey) &&
        BountyCanOccur(bounty.RegionKey, bounty.TierKey, bounty.MissionTypeZh);

    private DateTime? ReadBounties(JsonElement root, string? hubJson, DateTime now)
    {
        DateTime? cetusExpiry = null;
        var bounties = new List<BountyJobItem>();
        foreach (var region in Rows(root, "SyndicateMissions"))
        {
            var tag = Str(region, "Tag");
            if (!BountyRegions.TryGetValue(tag, out var name)) continue;
            var expiry = Stamp(region, "Expiry");
            if (Stamp(region, "Activation") > now || expiry <= now) continue;
            if (tag == "CetusSyndicate") cetusExpiry = expiry;

            foreach (var job in Rows(region, "Jobs"))
            {
                string jobType = Str(job, "jobType");
                bool vault = Prop(job, "isVault").ValueKind == JsonValueKind.True;
                int min = Prop(job, "minEnemyLevel").ValueKind == JsonValueKind.Number
                    && Prop(job, "minEnemyLevel").TryGetInt32(out int low) ? low : 0;
                int max = Prop(job, "maxEnemyLevel").ValueKind == JsonValueKind.Number
                    && Prop(job, "maxEnemyLevel").TryGetInt32(out int high) ? high : 0;
                string type = vault ? "隔离库" : LandscapeMissionType(jobType);
                string title = vault ? "隔离库赏金" : ResolveBountyJobTitle(jobType);
                string tier = LandscapeTier(tag, jobType, vault, min, max);
                string levels = max == 0 ? "" : min == max ? $"Lv.{max}" : $"Lv.{min}–{max}";
                bounties.Add(new BountyJobItem
                {
                    RegionKey = tag, RegionZh = name, MissionTypeZh = type, TierKey = tier,
                    RotationMissionKey = vault ? type : jobType, TitleZh = title, LevelText = levels, ExpiryUtc = expiry,
                    IsExterminateHighlight = _settings.FissureWatch.HighlightExterminateBounties &&
                        (type == "歼灭" || title.Contains("歼灭") || title.Contains("清剿"))
                });
            }
        }

        if (!string.IsNullOrWhiteSpace(hubJson))
        {
            try
            {
                using var doc = JsonDocument.Parse(hubJson);
                var expiry = Prop(doc.RootElement, "expiry");
                if (expiry.ValueKind == JsonValueKind.Number && expiry.TryGetInt64(out var milliseconds) &&
                    milliseconds > new DateTimeOffset(now).ToUnixTimeMilliseconds() && milliseconds <= 253402300799999 &&
                    Prop(doc.RootElement, "bounties") is { ValueKind: JsonValueKind.Object } regions)
                {
                    var end = DateTimeOffset.FromUnixTimeMilliseconds(milliseconds).UtcDateTime;
                    foreach (var tag in new[] { "ZarimanSyndicate", "EntratiLabSyndicate", "HexSyndicate", "TauFornaxSyndicate" })
                    {
                        var region = BountyRegions[tag];
                        // The hub feed orders slots by bounty tier. Keep the slot even when the node is unknown.
                        int rank = 0;
                        foreach (var job in Rows(regions, tag))
                        {
                            string tier = (++rank).ToString(CultureInfo.InvariantCulture);
                            string node = Str(job, "node");
                            if (node.Length == 0) continue;

                            string challenge = Str(job, "challenge");
                            _nodes.TryGetValue(node, out var info);
                            _challenges.TryGetValue(challenge, out var condition);
                            string type = FissureMissionKey(info?.MissionZh ?? "");
                            string displayTitle = info?.NodeZh ?? node;
                            bounties.Add(new BountyJobItem
                            {
                                RegionKey = tag, RegionZh = region, MissionTypeZh = type, TierKey = tier,
                                RotationMissionKey = $"{node}/{challenge}", ExpiryUtc = end,
                                TitleZh = type.Length == 0 || type == displayTitle ? displayTitle : $"{type} · {displayTitle}",
                                LevelText = BountyTiers.GetValueOrDefault(tier, $"等级 {tier}"),
                                SubDetailZh = condition?.NameZh ?? (challenge.Length == 0 ? "" : "附加条件待确认"),
                                IsExterminateHighlight = _settings.FissureWatch.HighlightExterminateBounties && type == "歼灭"
                            });
                        }
                    }
                }
            }
            catch (JsonException) { }
        }

        Bounties = bounties.OrderByDescending(job => job.IsExterminateHighlight).ToList();
        _seenBounties.RemoveWhere(key => key.Expiry <= now);
        foreach (var job in Bounties)
        {
            if (!_seenBounties.Add((job.RegionKey, job.TierKey, job.RotationMissionKey, job.ExpiryUtc))) continue;
            if (!_firstFetch && MatchesBountyWatch(job, _settings.BountyWatch)) WatchedBountySpawned?.Invoke(job);
        }
        return cetusExpiry;
    }

    private static string LandscapeTier(string tag, string job, bool vault, int min, int max)
    {
        if (vault) return min switch { 30 => "1", 40 => "2", 50 => "3", _ => "" };
        if (job.Contains("/Narmer/", StringComparison.OrdinalIgnoreCase)) return "narmer";
        if (min == 100 && max == 100) return "steel";

        // Deimos reward table letters are not ordered by the difficulty shown on its bounty board.
        return (tag == "EntratiSyndicate", min, max) switch
        {
            (_, 5, 15) => "1",
            (false, 10, 30) or (true, 15, 25) => "2",
            (false, 20, 40) or (true, 25, 30) => "3",
            (false, 30, 50) or (true, 30, 40) => "4",
            (_, 40, 60) => "5",
            _ => ""
        };
    }

    private static string LandscapeMissionType(string path)
    {
        string job = path[(path.LastIndexOf('/') + 1)..];
        // The landscape path identifies the featured objective of a multi-stage bounty.
        return job switch
        {
            "DeimosAssassinateBounty" => "刺杀",
            "DeimosAreaDefenseBounty" or "DeimosEndlessAreaDefenseBounty" => "防御",
            "DeimosExcavateBounty" or "DeimosEndlessExcavateBounty" => "挖掘",
            "DeimosPurifyBounty" or "DeimosEndlessPurifyBounty" => "净化",
            "DeimosKeyPiecesBounty" or "DeimosCrpSurvivorBounty" or "DeimosGrnSurvivorBounty" => "资源回收",
            _ when job.EndsWith("Ext") || job.EndsWith("Exterminate") => "歼灭",
            _ when job.EndsWith("Cap") || job.EndsWith("CapOne") || job.EndsWith("CapTwo") => "捕获",
            _ when job.EndsWith("Sab") => "破坏",
            _ when job.EndsWith("Ass") || job.EndsWith("Assassinate") => "刺杀",
            _ when job.EndsWith("Lib") || job.EndsWith("Defense") => "防御",
            _ when job.EndsWith("Spy") => "间谍",
            _ when job.EndsWith("Resc") => "救援",
            _ when job.EndsWith("Excavation") => "挖掘",
            _ when job.EndsWith("Cache") || job.EndsWith("Caches") => "搜寻储藏箱",
            _ when job.EndsWith("Theft") => "夺取资源",
            _ when job.EndsWith("Resource") || job.EndsWith("Recovery") => "资源回收",
            _ when job.EndsWith("Ambush") => "伏击",
            _ => ""
        };
    }
}


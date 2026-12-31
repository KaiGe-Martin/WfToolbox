using WfToolbox.App.Models;

namespace WfToolbox.App.Services;

public partial class WorldStateService
{
    // The location and hub manifests define the possible jobs, independently of the live rotation.
    // https://github.com/calamity-inc/wf.browse.oracle/tree/senpai/data
    private static readonly Dictionary<(string Region, string Tier), string[]> BountyRules = BuildBountyRules();

    private static Dictionary<(string Region, string Tier), string[]> BuildBountyRules()
    {
        var rules = new Dictionary<(string Region, string Tier), string[]>();
        string[] landscapeTiers = ["1", "2", "3", "4", "5", "steel"];
        string[] hubTiers = ["1", "2", "3", "4", "5"];

        void Add(string region, string[] tiers, string[] types)
        {
            foreach (var tier in tiers) rules.Add((region, tier), types);
        }

        Add("CetusSyndicate", landscapeTiers, ["歼灭", "捕获", "破坏", "刺杀", "防御", "救援", "夺取资源", "搜寻储藏箱"]);
        Add("CetusSyndicate", ["narmer"], ["歼灭", "刺杀", "防御", "夺取资源"]);
        Add("SolarisSyndicate", landscapeTiers, ["歼灭", "刺杀", "防御", "间谍", "挖掘", "资源回收", "搜寻储藏箱", "伏击"]);
        Add("SolarisSyndicate", ["narmer"], ["歼灭", "刺杀", "防御", "挖掘"]);

        string[] deimosField = ["防御", "刺杀", "挖掘", "资源回收", "净化"];
        Add("EntratiSyndicate", ["1", "2", "4", "5", "steel"], deimosField);
        Add("EntratiSyndicate", ["3"], ["防御", "挖掘", "净化"]);

        Add("ZarimanSyndicate", hubTiers, ["歼灭", "移动防御", "虚空覆涌", "虚空洪流", "虚空决战"]);
        Add("EntratiLabSyndicate", hubTiers, ["歼灭", "生存", "刺杀", "镜像防御", "中断", "元素转换"]);
        Add("HexSyndicate", [..hubTiers, "6"], ["歼灭", "生存", "刺杀", "防御", "传承种收割"]);
        Add("HexSyndicate", ["7"], ["歼灭", "生存", "传承种收割"]);
        Add("TauFornaxSyndicate", hubTiers, ["刺杀", "虚空覆涌", "作乱", "生存", "间谍", "黑产"]);
        return rules;
    }

    internal static bool BountyCanOccur(string region, string tier, string type) =>
        BountyRules.TryGetValue((region, tier), out var types) && types.Contains(type);

    internal static bool CanSelectBountyRegion(string region, BountyWatchFilter filter) =>
        BountyRules.Any(rule => rule.Key.Region == region &&
            (filter.MissionTypes.Count == 0 || rule.Value.Any(filter.MissionTypes.Contains)));

    internal static bool CanSelectBountyTier(string tier, BountyWatchFilter filter) =>
        BountyRules.Any(rule => rule.Key.Tier == tier &&
            (filter.Regions.Count == 0 || filter.Regions.Contains(rule.Key.Region)) &&
            (filter.MissionTypes.Count == 0 || rule.Value.Any(filter.MissionTypes.Contains)));
}


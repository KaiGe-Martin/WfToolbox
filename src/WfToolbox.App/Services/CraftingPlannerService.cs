using System.IO;
using System.Text.Json;
using WfToolbox.App.Models;

namespace WfToolbox.App.Services;

public sealed class RecipeSubIngredientDef
{
    public string ItemType { get; set; } = "";
    public string NameZh { get; set; } = "";
    public string NameEn { get; set; } = "";
    public int Count { get; set; } = 1;
    public string? MarketSlug { get; set; }
    public bool IsResource { get; set; }
}

public sealed class RecipeIngredientDef
{
    public string ItemType { get; set; } = "";
    public string? BpItemType { get; set; }
    public string NameZh { get; set; } = "";
    public string NameEn { get; set; } = "";
    public int Count { get; set; } = 1;
    public string? MarketSlug { get; set; }
    public bool IsComponent { get; set; }
    public bool IsResource { get; set; }
    public List<RecipeSubIngredientDef>? SubIngredients { get; set; }
}

public sealed class EquipmentRecipeDef
{
    public string BpItemType { get; set; } = "";
    public string BpNameZh { get; set; } = "";
    public string BpNameEn { get; set; } = "";
    public string? BpMarketSlug { get; set; }
    public int BuildPrice { get; set; }
    public List<RecipeIngredientDef> Ingredients { get; set; } = new();
}

public sealed record PlannerMaterialDemand(
    string Key,
    string ItemType,
    string NameZh,
    string NameEn,
    string? MarketSlug,
    bool IsResource,
    int OwnedCount,
    int RequiredCount);

public sealed record PlannerPartCardDemand(
    string Key,
    string ItemType,
    string NameZh,
    string NameEn,
    string? MarketSlug,
    int OwnedCount,
    int RequiredCount,
    List<PlannerMaterialDemand> SubMaterials);

public sealed record PlannerGoalSummary(
    MasteryCatalogItem Equipment,
    string? SetSlug,
    bool IsOwnedBuilt,
    int MissingMaterialTypes,
    int TotalMaterialTypes,
    List<PlannerMaterialDemand> Demands,
    List<PlannerPartCardDemand>? Parts = null,
    bool IsPrimeOrVaultable = false,
    bool IsVaulted = false);

public sealed record AggregatedPlannerMaterial(
    string Key,
    string ItemType,
    string NameZh,
    string NameEn,
    string? MarketSlug,
    bool IsResource,
    int OwnedCount,
    int TotalRequired,
    int MissingCount,
    double ProgressRatio,
    List<string> GoalNamesZh,
    bool IsComplete);

public sealed record AggregatedPlannerPart(
    string Key,
    string ItemType,
    string NameZh,
    string NameEn,
    string? MarketSlug,
    int OwnedCount,
    int TotalRequired,
    int MissingCount,
    double ProgressRatio,
    List<string> GoalNamesZh,
    List<PlannerMaterialDemand> SubMaterials,
    bool IsPartComplete,
    bool HasMissingMaterials,
    bool IsComplete);

/// <summary>
/// 铸造「规划」核心服务：
/// 解析官方完整铸造配方（assets/data/crafting_recipes_zh.json），结合本地库存快照（LocalInventoryService）
/// 计算所有收藏装备的部件与基础材料缺口，并按材料跨目标合并统计。
/// </summary>
public sealed class CraftingPlannerService
{
    private readonly LocalInventoryService _inventory;
    private readonly AccountMasteryService _mastery;
    private readonly MarketService _market;
    private readonly Dictionary<string, EquipmentRecipeDef> _recipes = new(StringComparer.OrdinalIgnoreCase);

    public int RecipeCount => _recipes.Count;

    public CraftingPlannerService(
        LocalInventoryService inventory,
        AccountMasteryService mastery,
        MarketService market,
        string? customRecipePath = null)
    {
        _inventory = inventory;
        _mastery = mastery;
        _market = market;
        LoadRecipes(customRecipePath ?? Path.Combine(AppPaths.DataDir, "crafting_recipes_zh.json"));
    }

    private void LoadRecipes(string path)
    {
        if (!File.Exists(path)) return;
        try
        {
            var opts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
            var loaded = JsonSerializer.Deserialize<Dictionary<string, EquipmentRecipeDef>>(File.ReadAllText(path), opts);
            if (loaded == null) return;
            foreach (var (k, v) in loaded)
                _recipes[k] = v;
        }
        catch { }
    }

    public PlannerGoalSummary BuildGoalSummary(MasteryCatalogItem equip, HashSet<string>? manualCheckedKeys = null)
    {
        bool isBuilt = _inventory.IsEquipmentOwnedBuilt(equip.UniqueName);
        var setEntry = _market.FindByEnglishName(equip.NameEn + " Set");
        var profile = _inventory.BuildFullComponentProfile(equip);
        var demands = new List<PlannerMaterialDemand>();
        var parts = new List<PlannerPartCardDemand>();

        if (_recipes.TryGetValue(equip.UniqueName, out var recipe))
        {
            var directResources = new List<PlannerMaterialDemand>();

            // 1. 先收集主配方直属资源材料（如奥罗金电池、或单蓝图武器的全部材料），嵌入主蓝图卡片内
            foreach (var ing in recipe.Ingredients)
            {
                if (ing.Count <= 0 || !ing.IsResource) continue;
                int owned = isBuilt ? ing.Count : CountOwned(ing.ItemType, ing.MarketSlug, manualCheckedKeys);
                var resDemand = new PlannerMaterialDemand(
                    Key: NormalizeKey(ing.ItemType, ing.NameEn),
                    ItemType: ing.ItemType,
                    NameZh: ing.NameZh,
                    NameEn: ing.NameEn,
                    MarketSlug: ing.MarketSlug,
                    IsResource: true,
                    OwnedCount: owned,
                    RequiredCount: ing.Count);
                directResources.Add(resDemand);
                demands.Add(resDemand);
            }

            // 2. 主蓝图卡片（嵌入直属资源材料）
            if (!string.IsNullOrWhiteSpace(recipe.BpItemType))
            {
                int bpOwned = isBuilt ? 1 : CountOwned(recipe.BpItemType, recipe.BpMarketSlug, manualCheckedKeys);
                var bpKey = NormalizeKey(recipe.BpItemType, recipe.BpNameEn);
                string bpZh = string.IsNullOrWhiteSpace(recipe.BpNameZh) ? $"{equip.NameZh} 蓝图" : recipe.BpNameZh;
                string bpEn = string.IsNullOrWhiteSpace(recipe.BpNameEn) ? $"{equip.NameEn} Blueprint" : recipe.BpNameEn;
                demands.Add(new PlannerMaterialDemand(
                    Key: bpKey,
                    ItemType: recipe.BpItemType,
                    NameZh: bpZh,
                    NameEn: bpEn,
                    MarketSlug: recipe.BpMarketSlug,
                    IsResource: false,
                    OwnedCount: bpOwned,
                    RequiredCount: 1));
                parts.Add(new PlannerPartCardDemand(
                    Key: bpKey,
                    ItemType: recipe.BpItemType,
                    NameZh: bpZh,
                    NameEn: bpEn,
                    MarketSlug: recipe.BpMarketSlug,
                    OwnedCount: bpOwned,
                    RequiredCount: 1,
                    SubMaterials: directResources));
            }

            // 3. 各部件（每个组件卡片内嵌其制造所需的子材料）
            foreach (var ing in recipe.Ingredients)
            {
                if (ing.Count <= 0 || ing.IsResource) continue;

                if (ing.IsComponent && !string.IsNullOrWhiteSpace(ing.BpItemType))
                {
                    int craftedComp = isBuilt
                        ? ing.Count
                        : Math.Max(_inventory.GetRawItemCount(ing.ItemType),
                            _inventory.GetCraftedComponentCountByBp(ing.BpItemType))
                          + _inventory.GetFoundryItemCount(ing.BpItemType);

                    int unbuiltCount = Math.Max(0, ing.Count - craftedComp);
                    var compKey = NormalizeKey(ing.BpItemType, ing.NameEn);
                    if (unbuiltCount <= 0)
                    {
                        demands.Add(new PlannerMaterialDemand(
                            Key: compKey,
                            ItemType: ing.BpItemType,
                            NameZh: ing.NameZh,
                            NameEn: ing.NameEn,
                            MarketSlug: ing.MarketSlug,
                            IsResource: false,
                            OwnedCount: ing.Count,
                            RequiredCount: ing.Count));
                        parts.Add(new PlannerPartCardDemand(
                            Key: compKey,
                            ItemType: ing.BpItemType,
                            NameZh: ing.NameZh,
                            NameEn: ing.NameEn,
                            MarketSlug: ing.MarketSlug,
                            OwnedCount: ing.Count,
                            RequiredCount: ing.Count,
                            SubMaterials: new List<PlannerMaterialDemand>()));
                        continue;
                    }

                    int bpOwned = craftedComp + CountOwned(ing.BpItemType, ing.MarketSlug, manualCheckedKeys);
                    demands.Add(new PlannerMaterialDemand(
                        Key: compKey,
                        ItemType: ing.BpItemType,
                        NameZh: ing.NameZh,
                        NameEn: ing.NameEn,
                        MarketSlug: ing.MarketSlug,
                        IsResource: false,
                        OwnedCount: bpOwned,
                        RequiredCount: ing.Count));

                    var subList = new List<PlannerMaterialDemand>();
                    if (ing.SubIngredients != null)
                    {
                        foreach (var sub in ing.SubIngredients)
                        {
                            if (sub.Count <= 0) continue;
                            int subReq = sub.Count * unbuiltCount;
                            int subOwned = isBuilt ? subReq : CountOwned(sub.ItemType, sub.MarketSlug, manualCheckedKeys);
                            var subDemand = new PlannerMaterialDemand(
                                Key: NormalizeKey(sub.ItemType, sub.NameEn),
                                ItemType: sub.ItemType,
                                NameZh: sub.NameZh,
                                NameEn: sub.NameEn,
                                MarketSlug: sub.MarketSlug,
                                IsResource: sub.IsResource,
                                OwnedCount: subOwned,
                                RequiredCount: subReq);
                            subList.Add(subDemand);
                            demands.Add(subDemand);
                        }
                    }

                    parts.Add(new PlannerPartCardDemand(
                        Key: compKey,
                        ItemType: ing.BpItemType,
                        NameZh: ing.NameZh,
                        NameEn: ing.NameEn,
                        MarketSlug: ing.MarketSlug,
                        OwnedCount: bpOwned,
                        RequiredCount: ing.Count,
                        SubMaterials: subList));
                }
                else
                {
                    int owned = isBuilt ? ing.Count : CountOwned(ing.ItemType, ing.MarketSlug, manualCheckedKeys);
                    var partKey = NormalizeKey(ing.ItemType, ing.NameEn);
                    demands.Add(new PlannerMaterialDemand(
                        Key: partKey,
                        ItemType: ing.ItemType,
                        NameZh: ing.NameZh,
                        NameEn: ing.NameEn,
                        MarketSlug: ing.MarketSlug,
                        IsResource: false,
                        OwnedCount: owned,
                        RequiredCount: ing.Count));
                    parts.Add(new PlannerPartCardDemand(
                        Key: partKey,
                        ItemType: ing.ItemType,
                        NameZh: ing.NameZh,
                        NameEn: ing.NameEn,
                        MarketSlug: ing.MarketSlug,
                        OwnedCount: owned,
                        RequiredCount: ing.Count,
                        SubMaterials: new List<PlannerMaterialDemand>()));
                }
            }

            // 极少数无主蓝图但有直属材料的配方，挂到首个部件下
            if (string.IsNullOrWhiteSpace(recipe.BpItemType) && directResources.Count > 0 && parts.Count > 0)
            {
                parts[0] = parts[0] with { SubMaterials = parts[0].SubMaterials.Concat(directResources).ToList() };
            }
        }
        else
        {
            // 回退到 LocalInventoryService.BuildFullComponentProfile
            var resSlots = new List<PlannerMaterialDemand>();
            foreach (var slot in profile.Slots)
            {
                string key = NormalizeKey(slot.PartSlug ?? "", slot.PartNameEn);
                int owned = isBuilt ? slot.RequiredCount : slot.OwnedTotalForCraft;
                if (!_inventory.HasSnapshot && manualCheckedKeys != null && manualCheckedKeys.Contains(key))
                    owned = Math.Max(owned, slot.RequiredCount);
                var d = new PlannerMaterialDemand(
                    Key: key,
                    ItemType: slot.PartSlug ?? "",
                    NameZh: slot.PartNameZh,
                    NameEn: slot.PartNameEn,
                    MarketSlug: slot.PartSlug,
                    IsResource: slot.IsResource,
                    OwnedCount: owned,
                    RequiredCount: slot.RequiredCount);
                demands.Add(d);
                if (slot.IsResource)
                    resSlots.Add(d);
                else
                    parts.Add(new PlannerPartCardDemand(key, slot.PartSlug ?? "", slot.PartNameZh, slot.PartNameEn, slot.PartSlug, owned, slot.RequiredCount, new List<PlannerMaterialDemand>()));
            }
            if (resSlots.Count > 0 && parts.Count > 0)
                parts[0] = parts[0] with { SubMaterials = resSlots };
        }

        // 合并同一装备内的重复材料（例如战甲头部与机体都需要氩结晶）
        var merged = demands
            .GroupBy(d => d.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var first = g.First();
                int req = g.Sum(x => x.RequiredCount);
                return first with { RequiredCount = req };
            })
            .ToList();

        int missingTypes = merged.Count(d => d.OwnedCount < d.RequiredCount);
        return new PlannerGoalSummary(
            Equipment: equip,
            SetSlug: setEntry?.Slug ?? profile.SetSlug,
            IsOwnedBuilt: isBuilt,
            MissingMaterialTypes: missingTypes,
            TotalMaterialTypes: merged.Count,
            Demands: merged,
            Parts: parts,
            IsPrimeOrVaultable: profile.IsPrimeOrVaultable,
            IsVaulted: profile.Vaulted);
    }

    /// <summary>
    /// 聚合多个收藏目标的部件卡片，每个部件内嵌其对应制造材料（材料不再作为独立卡片出现）。
    /// </summary>
    public static List<AggregatedPlannerPart> AggregatePartCards(IEnumerable<PlannerGoalSummary> goals)
    {
        var order = new List<string>();
        var map = new Dictionary<string, (PlannerPartCardDemand Sample, int TotalReq, HashSet<string> Goals, Dictionary<string, PlannerMaterialDemand> Subs)>(StringComparer.OrdinalIgnoreCase);

        foreach (var goal in goals)
        {
            var goalParts = goal.Parts ?? new List<PlannerPartCardDemand>();
            foreach (var p in goalParts)
            {
                if (!map.TryGetValue(p.Key, out var cur))
                {
                    var subMap = new Dictionary<string, PlannerMaterialDemand>(StringComparer.OrdinalIgnoreCase);
                    foreach (var s in p.SubMaterials)
                    {
                        if (subMap.TryGetValue(s.Key, out var ex))
                            subMap[s.Key] = ex with { RequiredCount = ex.RequiredCount + s.RequiredCount };
                        else
                            subMap[s.Key] = s;
                    }
                    map[p.Key] = (p, p.RequiredCount, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { goal.Equipment.NameZh }, subMap);
                    order.Add(p.Key);
                }
                else
                {
                    cur.Goals.Add(goal.Equipment.NameZh);
                    foreach (var s in p.SubMaterials)
                    {
                        if (cur.Subs.TryGetValue(s.Key, out var ex))
                            cur.Subs[s.Key] = ex with { RequiredCount = ex.RequiredCount + s.RequiredCount };
                        else
                            cur.Subs[s.Key] = s;
                    }
                    map[p.Key] = (cur.Sample, cur.TotalReq + p.RequiredCount, cur.Goals, cur.Subs);
                }
            }
        }

        var result = new List<AggregatedPlannerPart>(order.Count);
        foreach (var key in order)
        {
            var (sample, totalReq, goalSet, subMap) = map[key];
            int owned = Math.Max(0, sample.OwnedCount);
            int missing = Math.Max(0, totalReq - owned);
            double ratio = totalReq > 0 ? Math.Clamp((double)owned / totalReq, 0.0, 1.0) : 1.0;
            var subs = subMap.Values
                .OrderBy(s => s.OwnedCount >= s.RequiredCount ? 1 : 0)
                .ThenBy(s => s.NameZh, StringComparer.Ordinal)
                .ToList();
            bool partComplete = missing == 0;
            bool hasMissingMats = subs.Any(s => s.OwnedCount < s.RequiredCount);
            result.Add(new AggregatedPlannerPart(
                Key: sample.Key,
                ItemType: sample.ItemType,
                NameZh: sample.NameZh,
                NameEn: sample.NameEn,
                MarketSlug: sample.MarketSlug,
                OwnedCount: owned,
                TotalRequired: totalReq,
                MissingCount: missing,
                ProgressRatio: ratio,
                GoalNamesZh: goalSet.OrderBy(x => x, StringComparer.Ordinal).ToList(),
                SubMaterials: subs,
                IsPartComplete: partComplete,
                HasMissingMaterials: hasMissingMats,
                IsComplete: partComplete && !hasMissingMats));
        }

        return result;
    }

    /// <summary>
    /// 聚合多个收藏目标的全部材料与部件需求，同种材料自动累加所需总数并记录关联目标列表
    /// </summary>
    public static List<AggregatedPlannerMaterial> AggregateGoals(IEnumerable<PlannerGoalSummary> goals)
    {
        var map = new Dictionary<string, (PlannerMaterialDemand Sample, int TotalReq, HashSet<string> Goals)>(StringComparer.OrdinalIgnoreCase);

        foreach (var goal in goals)
        {
            foreach (var d in goal.Demands)
            {
                if (!map.TryGetValue(d.Key, out var cur))
                {
                    map[d.Key] = (d, d.RequiredCount, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { goal.Equipment.NameZh });
                }
                else
                {
                    cur.Goals.Add(goal.Equipment.NameZh);
                    map[d.Key] = (cur.Sample, cur.TotalReq + d.RequiredCount, cur.Goals);
                }
            }
        }

        var result = new List<AggregatedPlannerMaterial>(map.Count);
        foreach (var (_, (sample, totalReq, goalSet)) in map)
        {
            int owned = Math.Max(0, sample.OwnedCount);
            int missing = Math.Max(0, totalReq - owned);
            double ratio = totalReq > 0 ? Math.Clamp((double)owned / totalReq, 0.0, 1.0) : 1.0;
            result.Add(new AggregatedPlannerMaterial(
                Key: sample.Key,
                ItemType: sample.ItemType,
                NameZh: sample.NameZh,
                NameEn: sample.NameEn,
                MarketSlug: sample.MarketSlug,
                IsResource: sample.IsResource,
                OwnedCount: owned,
                TotalRequired: totalReq,
                MissingCount: missing,
                ProgressRatio: ratio,
                GoalNamesZh: goalSet.OrderBy(x => x, StringComparer.Ordinal).ToList(),
                IsComplete: missing == 0));
        }

        return result;
    }

    private int CountOwned(string itemType, string? marketSlug, HashSet<string>? manualCheckedKeys)
    {
        if (!_inventory.HasSnapshot)
        {
            if (manualCheckedKeys != null && manualCheckedKeys.Contains(NormalizeKey(itemType, "")))
                return 999999;
            return 0;
        }

        int count = _inventory.GetRawItemCount(itemType)
                    + _inventory.GetBuiltWeaponCount(itemType)
                    + _inventory.GetFoundryItemCount(itemType);
        if (!string.IsNullOrWhiteSpace(marketSlug))
            count += _inventory.GetLocalDeltaBySlug(marketSlug);
        return Math.Max(0, count);
    }

    private static string NormalizeKey(string itemType, string fallbackEn) =>
        !string.IsNullOrWhiteSpace(itemType) ? itemType.Trim() : fallbackEn.Trim();
}

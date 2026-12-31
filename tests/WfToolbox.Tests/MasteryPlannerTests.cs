using System.IO;
using WfToolbox.App.Models;
using WfToolbox.App.Services;
using Xunit;

namespace WfToolbox.Tests;

public class MasteryPlannerTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 2500)]
    [InlineData(10, 250000)]
    [InlineData(30, 2250000)]
    [InlineData(31, 2397500)]
    [InlineData(34, 2840000)]
    public void MasteryRankThreshold_MatchesOfficialWarframeFormula(int rank, long expectedXp)
    {
        Assert.Equal(expectedXp, AccountMasteryService.GetRankThresholdXp(rank));
    }

    [Fact]
    public void PlatinumQuote_CalculatesOnlyMissingParts_AndComparesSetPrice()
    {
        var market = new MarketService();
        var tmpSnap = Path.Combine(Path.GetTempPath(), $"wfm_snap_{Guid.NewGuid():N}.json");
        try
        {
            var snap = new WfmPriceSnapshotService(market, tmpSnap);
            snap.RecordPrice("mirage_prime_blueprint", 10);
            snap.RecordPrice("mirage_prime_neuroptics_blueprint", 2);
            snap.RecordPrice("mirage_prime_chassis_blueprint", 2);
            snap.RecordPrice("mirage_prime_systems_blueprint", 5);
            snap.RecordPrice("mirage_prime_set", 15);

            var equip = new MasteryCatalogItem { NameEn = "Mirage Prime", NameZh = "Mirage Prime", Category = "战甲" };

            // 1. 仅缺 1 个 2p 铜件 → 总价 2p
            var slotsMissingOne = new List<EquipmentPartSlotInfo>
            {
                new() { PartSlug = "mirage_prime_blueprint", PartNameZh = "蓝图", OwnedTotalForCraft = 1, RequiredCount = 1 },
                new() { PartSlug = "mirage_prime_neuroptics_blueprint", PartNameZh = "头部", OwnedTotalForCraft = 0, RequiredCount = 1 },
                new() { PartSlug = "mirage_prime_chassis_blueprint", PartNameZh = "机体", OwnedTotalForCraft = 1, RequiredCount = 1 },
                new() { PartSlug = "mirage_prime_systems_blueprint", PartNameZh = "系统", OwnedTotalForCraft = 1, RequiredCount = 1 },
                new() { PartNameZh = "奥罗金电池", OwnedTotalForCraft = 0, RequiredCount = 5, IsResource = true }
            };
            var q1 = snap.EvaluateEquipment(equip, "mirage_prime_set", slotsMissingOne, isOwnedBuilt: false);
            Assert.True(q1.IsBuyableWithPlatinum);
            Assert.Equal(2, q1.EstimatedPlatinum);
            Assert.Equal("补齐 2p", q1.BadgeText);

            // 2. 缺 2 个 2p 铜件 → 总价 4p
            var slotsMissingTwo = new List<EquipmentPartSlotInfo>
            {
                new() { PartSlug = "mirage_prime_blueprint", PartNameZh = "蓝图", OwnedTotalForCraft = 1, RequiredCount = 1 },
                new() { PartSlug = "mirage_prime_neuroptics_blueprint", PartNameZh = "头部", OwnedTotalForCraft = 0, RequiredCount = 1 },
                new() { PartSlug = "mirage_prime_chassis_blueprint", PartNameZh = "机体", OwnedTotalForCraft = 0, RequiredCount = 1 },
                new() { PartSlug = "mirage_prime_systems_blueprint", PartNameZh = "系统", OwnedTotalForCraft = 1, RequiredCount = 1 }
            };
            var q2 = snap.EvaluateEquipment(equip, "mirage_prime_set", slotsMissingTwo, isOwnedBuilt: false);
            Assert.Equal(4, q2.EstimatedPlatinum);
            Assert.True(q1.EstimatedPlatinum < q2.EstimatedPlatinum);

            // 3. 全部部件缺失 → 散件 19p vs 整套 15p，自动选更便宜的整套 15p
            var slotsMissingAll = new List<EquipmentPartSlotInfo>
            {
                new() { PartSlug = "mirage_prime_blueprint", PartNameZh = "蓝图", OwnedTotalForCraft = 0, RequiredCount = 1 },
                new() { PartSlug = "mirage_prime_neuroptics_blueprint", PartNameZh = "头部", OwnedTotalForCraft = 0, RequiredCount = 1 },
                new() { PartSlug = "mirage_prime_chassis_blueprint", PartNameZh = "机体", OwnedTotalForCraft = 0, RequiredCount = 1 },
                new() { PartSlug = "mirage_prime_systems_blueprint", PartNameZh = "系统", OwnedTotalForCraft = 0, RequiredCount = 1 }
            };
            var qAll = snap.EvaluateEquipment(equip, "mirage_prime_set", slotsMissingAll, isOwnedBuilt: false);
            Assert.Equal(15, qAll.EstimatedPlatinum);
            Assert.True(qAll.UsedSetPrice);
            Assert.Equal("整套 15p", qAll.BadgeText);
        }
        finally
        {
            if (File.Exists(tmpSnap)) File.Delete(tmpSnap);
        }
    }

    [Fact]
    public void CraftingPlanner_AggregatesSharedMaterialsAcrossMultipleGoals()
    {
        var g1 = new PlannerGoalSummary(
            Equipment: new MasteryCatalogItem { UniqueName = "/A", NameZh = "螺钉步枪 Prime", NameEn = "Boltor Prime" },
            SetSlug: "boltor_prime_set",
            IsOwnedBuilt: false,
            MissingMaterialTypes: 2,
            TotalMaterialTypes: 2,
            Demands:
            [
                new PlannerMaterialDemand("/Res/Argon", "/Res/Argon", "氩结晶", "Argon Crystal", null, true, 1, 2),
                new PlannerMaterialDemand("/Parts/Barrel", "/Parts/Barrel", "螺钉步枪 Prime 枪管", "Boltor Prime Barrel", "boltor_prime_barrel", false, 0, 1)
            ]);

        var g2 = new PlannerGoalSummary(
            Equipment: new MasteryCatalogItem { UniqueName = "/B", NameZh = "幻影 Prime", NameEn = "Mirage Prime" },
            SetSlug: "mirage_prime_set",
            IsOwnedBuilt: false,
            MissingMaterialTypes: 1,
            TotalMaterialTypes: 1,
            Demands:
            [
                new PlannerMaterialDemand("/Res/Argon", "/Res/Argon", "氩结晶", "Argon Crystal", null, true, 1, 2)
            ]);

        var agg = CraftingPlannerService.AggregateGoals([g1, g2]);
        var argon = Assert.Single(agg, x => x.NameEn == "Argon Crystal");
        Assert.Equal(4, argon.TotalRequired);
        Assert.Equal(1, argon.OwnedCount);
        Assert.Equal(3, argon.MissingCount);
        Assert.Equal(2, argon.GoalNamesZh.Count);
        Assert.False(argon.IsComplete);
    }

    [Fact]
    public void MultiPartNonPrimeWeapon_ShowsAllComponentSlotsInMastery()
    {
        var settings = AppSettings.CreateDefault();
        var market = new MarketService();
        var mastery = new AccountMasteryService(settings);
        var inv = new LocalInventoryService(settings, market, mastery,
            Path.Combine(Path.GetTempPath(), $"inv_{Guid.NewGuid():N}.dat"));

        var cyngas = mastery.FindCatalogByEnglishName("Cyngas");
        Assert.NotNull(cyngas);
        var profile = inv.BuildFullComponentProfile(cyngas!);
        // 合成燃气炮应包含：蓝图 + 枪管 + 枪机 + 枪托（4 个部件槽）
        Assert.True(profile.Slots.Count(s => !s.IsResource) >= 4);
        Assert.Contains(profile.Slots, s => s.PartSlug == "cyngas_barrel");
        Assert.Contains(profile.Slots, s => s.PartSlug == "cyngas_receiver");
        Assert.Contains(profile.Slots, s => s.PartSlug == "cyngas_stock");
    }

    [Fact]
    public void TauPrimeSearch_MatchesWithOrWithoutSpace()
    {
        var settings = AppSettings.CreateDefault();
        var mastery = new AccountMasteryService(settings);
        var market = new MarketService();

        Assert.Contains(mastery.QueryProgress("全部", "锐铁 prime", "全部"), x => x.Item.NameEn == "Rauta Prime");
        Assert.Contains(mastery.QueryProgress("全部", "锐铁prime", "全部"), x => x.Item.NameEn == "Rauta Prime");
        Assert.Contains(market.SearchItems("锐铁prime"), x => x.Slug == "rauta_prime_set");

        var kullervo = mastery.FindCatalogByEnglishName("Kullervo Prime");
        Assert.NotNull(kullervo);
        Assert.True(kullervo!.IsSuitXpCurve);
        Assert.Equal(30, kullervo.MaxRank);
    }

    [Fact]
    public void HostOmniaFissure_TriggersOnlyOnGotRewardsWith4PlayerCount()
    {
        using var watcher = new EeLogWatcherService("unused");
        watcher.ProcessLine("6334.000 Sys [Info]: Created /Lotus/Interface/ProjectionRewardChoice.swf");
        watcher.ProcessLine("6334.964 Script [Info]: ProjectionRewardChoice.lua: Pause countdown done");
        // Pause countdown done 发生在奖励到达前，绝不可提前触发
        Assert.False(watcher.IsRelicRewardOpen);

        watcher.ProcessLine("6335.319 Sys [Info]: VoidProjections: Host got reward info from p1");
        watcher.ProcessLine("6335.337 Sys [Info]: VoidProjections: Host got reward info from p2");
        watcher.ProcessLine("6336.189 Sys [Info]: VoidProjections: Host got reward info from p3");
        watcher.ProcessLine("6338.104 Sys [Info]: VoidProjections: Host got reward info from p4");
        watcher.ProcessLine("6338.104 Sys [Info]: VoidProjections: Host has reward info for all players now!");
        Assert.Equal(4, watcher.RelicRewardCount);

        watcher.ProcessLine("6338.104 Script [Info]: ProjectionRewardChoice.lua: Got rewards");
        Assert.True(watcher.IsRelicRewardOpen);
    }

    [Fact]
    public void MasteryCatalog_ExcludesNonMasteryModularSubPartsAndFixesCategories()
    {
        var mastery = new AccountMasteryService(AppSettings.CreateDefault());
        var catalog = mastery.QueryProgress("全部", "", "全部").Select(x => x.Item).ToList();

        // 绝不包含非精通模块化子部件（支架/曲柄/恐鸟核心陀螺仪脚架/猎犬核心稳定器脚架/Zaw握柄配重/组合枪握把填弹器/滑板非板面）
        Assert.DoesNotContain(catalog, c => c.UniqueName.Contains("OperatorAmplifiers", StringComparison.OrdinalIgnoreCase)
            && (c.UniqueName.Contains("/Chassis/", StringComparison.OrdinalIgnoreCase) || c.UniqueName.Contains("/Grip/", StringComparison.OrdinalIgnoreCase)));
        Assert.DoesNotContain(catalog, c => c.UniqueName.Contains("MoaPetParts", StringComparison.OrdinalIgnoreCase)
            && !c.UniqueName.Contains("MoaPetHead", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(catalog, c => c.UniqueName.Contains("ZanukaPetParts", StringComparison.OrdinalIgnoreCase)
            && !c.UniqueName.Contains("ZanukaPetPartHead", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(catalog, c => c.UniqueName.Contains("HoverboardParts", StringComparison.OrdinalIgnoreCase)
            && !c.UniqueName.EndsWith("Deck", StringComparison.OrdinalIgnoreCase));

        // 真实精通模块分类与经验曲线校验
        var prism = catalog.FirstOrDefault(c => c.NameZh == "克拉莫阿棱镜");
        Assert.NotNull(prism);
        Assert.Equal("增幅器与滑板", prism!.Category);

        var sirocco = catalog.FirstOrDefault(c => c.NameZh == "赤风");
        Assert.NotNull(sirocco);
        Assert.Equal("增幅器与滑板", sirocco!.Category);

        var moa = catalog.FirstOrDefault(c => c.NameZh == "帕拉恐鸟");
        Assert.NotNull(moa);
        Assert.Equal("同伴与守护", moa!.Category);
        Assert.True(moa.IsSuitXpCurve);

        var hound = catalog.FirstOrDefault(c => c.NameZh == "拜拉猎犬");
        Assert.NotNull(hound);
        Assert.Equal("同伴与守护", hound!.Category);
        Assert.True(hound.IsSuitXpCurve);

        var zaw = catalog.FirstOrDefault(c => c.NameZh == "多克拉姆");
        Assert.NotNull(zaw);
        Assert.Equal("近战武器", zaw!.Category);

        Assert.Contains(catalog, c => c.NameZh == "巴托腾" && c.Category == "同伴与守护");
        Assert.Contains(catalog, c => c.NameZh == "莱斯腾" && c.Category == "同伴与守护");
        Assert.Contains(catalog, c => c.NameZh == "阿卡腾" && c.Category == "同伴与守护");
        // 双子战甲仅保留正式记经验的 SiriusSuit，绝不保留 excludeFromCodex 的重复形态 OrionSuit
        Assert.Contains(catalog, c => c.UniqueName == "/Lotus/Powersuits/SiriusOrion/SiriusSuit");
        Assert.DoesNotContain(catalog, c => c.UniqueName == "/Lotus/Powersuits/SiriusOrion/OrionSuit");
    }

    [Fact]
    public void CraftingRecipes_ClanTechResourcesAreNamedAndMarkedAsResources()
    {
        var json = File.ReadAllText(Path.Combine(AppPaths.DataDir, "crafting_recipes_zh.json"));
        Assert.DoesNotContain("部件 蓝图", json);

        var settings = AppSettings.CreateDefault();
        var mastery = new AccountMasteryService(settings);
        var inv = new LocalInventoryService(
            settings,
            new MarketService(),
            mastery,
            Path.Combine(Path.GetTempPath(), $"inv_{Guid.NewGuid():N}.dat"));

        var pupacyst = mastery.FindCatalogByEnglishName("Pupacyst");
        Assert.NotNull(pupacyst);
        var profile = inv.BuildFullComponentProfile(pupacyst!);
        // 毒囊骨茧的突变原聚合物是氏族材料而非武器部件，不应作为武器组件槽显示
        Assert.DoesNotContain(profile.Slots, s => s.PartNameZh.Contains("部件", StringComparison.Ordinal));
    }

    [Fact]
    public void CraftingPlanner_EmbedsSubMaterialsInsidePartCardsAndCollapsesRelicsByWidth()
    {
        var settings = AppSettings.CreateDefault();
        var market = new MarketService();
        var mastery = new AccountMasteryService(settings);
        var inv = new LocalInventoryService(settings, market, mastery,
            Path.Combine(Path.GetTempPath(), $"inv_{Guid.NewGuid():N}.dat"));
        var planner = new CraftingPlannerService(inv, mastery, market);

        var voruna = mastery.FindCatalogByEnglishName("Voruna Prime");
        Assert.NotNull(voruna);
        var vorunaGoal = planner.BuildGoalSummary(voruna!);
        Assert.True(vorunaGoal.IsPrimeOrVaultable);
        Assert.NotNull(vorunaGoal.Parts);
        // 4 个部件卡片（总图+头+体+系统），普通材料全部内嵌在各自卡片内，不再出现独立材料卡片
        Assert.Equal(4, vorunaGoal.Parts!.Count);
        var bp = vorunaGoal.Parts.Single(p => p.NameZh == "Voruna Prime 蓝图");
        Assert.Contains(bp.SubMaterials, m => m.NameEn == "Orokin Cell");
        var sys = vorunaGoal.Parts.Single(p => p.NameZh == "Voruna Prime 系统 蓝图");
        Assert.Contains(sys.SubMaterials, m => m.NameEn == "Argon Crystal");
        Assert.Contains(sys.SubMaterials, m => m.NameEn == "Cryotic");

        var agg = CraftingPlannerService.AggregatePartCards([vorunaGoal]);
        Assert.Equal(4, agg.Count);
        Assert.DoesNotContain(agg, p => p.NameEn == "Alloy Plate" || p.NameEn == "Orokin Cell");

        // 宽度动态折叠遗物校验
        var relics = Enumerable.Range(1, 5).Select(i => new WfToolbox.App.Views.PlannerRelicChipVm { RelicNameZh = $"后纪 V{i}" }).ToList();
        var row = new WfToolbox.App.Views.PlannerMaterialRowVm { AllRelics = relics };
        row.ApplyMaxVisibleRelics(3);
        Assert.Equal(2, row.VisibleRelics.Count);
        Assert.Equal("+3 更多 ›", row.MoreRelicsText);
        Assert.Equal(System.Windows.Visibility.Visible, row.HasMoreRelicsVisibility);

        row.ApplyMaxVisibleRelics(5);
        Assert.Equal(5, row.VisibleRelics.Count);
        Assert.Equal(System.Windows.Visibility.Collapsed, row.HasMoreRelicsVisibility);
    }
}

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
}

using System.IO;
using WfToolbox.App.Services;
using Xunit;

namespace WfToolbox.Tests;

public class FarmingGoalsTests
{
    [Fact]
    public void NewGoalsStaySeparateFromCraftDataAndSurviveReload()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var legacy = Path.Combine(dir.FullName, "settings.json");
            const string before = """{"MasteryFavorites":["A"],"ManualCraftCheckedKeys":["B"]}""";
            File.WriteAllText(legacy, before);
            var file = Path.Combine(dir.FullName, "farming_goals.json");
            var store = new FarmingGoalStore(file);
            var goal = new FarmingGoal("测试", "Test", "MOD");
            store.Save(goal);
            store.Save(goal with { English = "Test Prime" });
            store.Save(goal with { Target = 5, Manual = 2, Note = "测试" });
            var list = new FarmingGoalStore(file).Read();
            Assert.Equal(2, list.Count);
            Assert.Equal(2, list.Single(t => t.Target == 5).Manual);
            store.Save(goal, true);
            Assert.Equal("Test Prime", Assert.Single(store.Read()).English);
            File.WriteAllText(file, "{");
            Assert.Throws<System.Text.Json.JsonException>(() => store.Save(goal));
            Assert.Equal("{", File.ReadAllText(file));
            Assert.Equal(before, File.ReadAllText(legacy));
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void ConfirmedLinkReplacesOnlyMatchingCustomGoalAndRejectsStaleProgress()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var store = new FarmingGoalStore(Path.Combine(dir.FullName, "goals.json"));
            var custom = new FarmingGoal("成长之力", "", "自定义", 10, 2, "备用", Manual: 7);
            var mod = custom with { Category = "MOD", English = "Growing Power" };
            var other = new FarmingGoal("其他", "", "自定义", Manual: 1);
            store.Save(other);
            store.Save(custom);
            Assert.Throws<InvalidDataException>(() => store.Save(mod, replaceCustom: custom with { Manual = 6 }));
            Assert.Equal(new[] { other, custom }, store.Read());
            store.Save(mod, replaceCustom: custom);
            store.Save(mod with { English = "GROWING POWER" });
            Assert.Equal(new[] { other, mod with { English = "GROWING POWER" } }, store.Read());
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void SharedStockIsDeductedOnlyOnce()
    {
        PlannerGoalSummary Craft(string name) => new(new MasteryCatalogItem { NameZh = name }, null, false, 1, 1,
            [new PlannerMaterialDemand("A", "A", "材料", "Material", null, true, 4, 6)]);
        var demand = Assert.Single(CraftingPlannerService.AggregateGoals([Craft("甲"), Craft("乙")]));
        Assert.Equal(8, demand.MissingCount);
        var result = Assert.Single(FarmingRoutes.Combine([
            new("材料","Material",demand.MissingCount,1,"制作"),
            new("材料","Material",6,2,"收集"), new("齐全","Done",0,1,"收集")]));
        Assert.Equal(8, result.Missing);
        Assert.Equal(2, result.Priority);
    }

    [Fact]
    public void RoutesKeepRotationsAndNeverTreatRelicContentsAsDrops()
    {
        var routes = FarmingRoutes.Build([new("甲","A",1,1,"制作"), new("乙","B",2,1,"收集")],
            n => [new() { Kind="任务轮次", Where=$"测试 (防御 · {n.English}轮)", Detail="5%" },
                new() { Kind="内含奖励", Where="错误来源" }, new() { Kind="敌人掉落", Where=n.Name }]);
        Assert.Equal(3, routes.Count);
        Assert.Equal(2, routes[0].Hits);
        Assert.Contains("A轮", routes[0].Detail);
        Assert.Contains("B轮", routes[0].Detail);
        Assert.DoesNotContain("10%", routes[0].Detail);
    }

    [Fact]
    public void SelectedRoutesKeepSharedSourcesFirstAndExcludeUnrelatedGoals()
    {
        FarmingNeed a = new("同名", "A", 1, 1, "收集");
        FarmingNeed b = new("同名", "B", 2, 2, "制作");
        var routes = FarmingRoutes.Build([a, b], n => [
            new() { Kind = "任务轮次", Where = "共同 (防御 · C轮)", Detail = "4%" },
            new() { Kind = "敌人掉落", Where = n.English },
            new() { Kind = "入库状态", Where = "已入库" }], [a]);
        Assert.Equal(new[] { "共同", "A" }, routes.Select(x => x.Place));
        Assert.Equal(2, routes[0].Hits);
        Assert.Equal("A", routes[0].Drops[0].Need.English);
        Assert.Equal(2, routes[0].Drops[1].Need.Missing);
    }

    [Fact]
    public void PlanetSourcesRetainFarmingHintsAndIgnoreCompletedSideGoals()
    {
        FarmingNeed target = new("材料", "Mat", 2, 1, "收集");
        var routes = FarmingRoutes.Build([target, new("完成", "B", 0, 2, "收集")], _ =>
            [new() { Kind = "星图资源", Where = "土星、天王星", Detail = "建议生存任务" }], [target]);
        Assert.Equal(2, routes.Count);
        Assert.All(routes, route => { Assert.Equal(1, route.Hits); Assert.Contains("建议生存任务", route.Detail); });
    }

    [Fact]
    public void DirectSourcesShowBeforeIncidentalDropsAndCompletedSelectionRemainsQueryable()
    {
        FarmingNeed done = new("已完成", "Complete", 0, 1, "收集");
        var routes = FarmingRoutes.Build([new("旁支", "Other", 1, 2, "制作")], n =>
            [new() { Kind = "任务轮次", Where = "共同", Detail = "0.25%" },
             new() { Kind = "星图资源", Where = n.Name }], [done]);
        Assert.Equal(new[] { "已完成", "共同" }, routes.Select(x => x.Place));
        Assert.Equal("已完成", routes[1].Drops[0].Need.Name);
    }

    [Fact]
    public void SingleCraftShowsItsOwnShortageAlongsideOtherGoals()
    {
        FarmingNeed selected = new("甲", "A", 2, 1, "战甲");
        var route = Assert.Single(FarmingRoutes.Build(
            [selected with { Missing = 50 }, new("乙", "B", 3, 2, "武器")],
            _ => [new() { Kind = "星图资源", Where = "土星" }], [selected]));
        Assert.Equal(new long[] { 2, 3 }, route.Drops.Select(d => d.Need.Missing));
    }

    [Theory]
    [InlineData(0,1)]
    [InlineData(3,10)]
    [InlineData(5,21)]
    public void ArcaneRankUsesBaseCopies(int rank, int expected) => Assert.Equal(expected, FarmingGoal.Copies(rank));
}

using System.Drawing;
using System.Text.Json;
using WfToolbox.App.Models;
using WfToolbox.App.Services;
using Xunit;

namespace WfToolbox.Tests;

public class MarketAndInventoryRegressionTests
{
    [Fact]
    public void RelativeChatAreaHandlesSecondScreenAndResolutionChange()
    {
        var region = WhisperVision.Normalize(new Rectangle(-1920, 100, 1920, 1080), new Rectangle(-960, 370, 720, 270));
        Assert.NotNull(region);
        Assert.Equal(new Rectangle(1280, 360, 960, 360), WhisperVision.Region(new Size(2560, 1440), region));
        Assert.Null(WhisperVision.Normalize(new Rectangle(0,0,1920,1080), new Rectangle(-800,20,400,200)));
        Assert.Equal(new Rectangle(0,893,1408,547), WhisperVision.Region(new Size(2560,1440), null));
    }

    [Fact]
    public void AxiWithoutMissionFilterIncludesAllModes()
    {
        var f = AppSettings.CreateDefault().FissureWatch;
        f.WatchedModes = ["普通","钢铁","风暴"];
        f.WatchedTiers = ["后纪"];
        f.WatchedMissionTypes.Clear();
        f.ExtraCustomTypes = "";
        Assert.True(WorldStateService.HasFissureWatchSelection(f));
        foreach (var mode in f.WatchedModes)
        {
            var item = new FissureItem { TierZh="后纪", MissionTypeZh="防御", IsStorm=mode=="风暴", IsSteelPath=mode=="钢铁" };
            Assert.True(WorldStateService.MatchesWatchFilter(item, f));
            item.TierZh = "中纪";
            Assert.False(WorldStateService.MatchesWatchFilter(item, f));
        }
        f.ExtraCustomTypes = "捕获";
        Assert.False(WorldStateService.MatchesWatchFilter(new FissureItem { TierZh="后纪", MissionTypeZh="防御" }, f));
    }

    [Fact]
    public void RelicGradesAreIndependentOfDucats()
    {
        var market = new MarketService();
        foreach (var slug in new[] { "fang_prime_blueprint", "boar_prime_blueprint" })
            Assert.Equal(25, market.FindBySlug(slug)!.Ducats);
        Assert.Contains("铜", market.GradesFor("fang_prime_blueprint"));
        Assert.Contains("金", market.GradesFor("garuda_prime_systems_blueprint"));
        Assert.Contains("银", market.GradesFor("garuda_prime_systems_blueprint"));
    }

    [Fact]
    public void EquipmentRecipeAndXpAliasesKeepBlueprintsSeparateFromEquipment()
    {
        var settings = AppSettings.CreateDefault();
        const string alias = AccountMasteryService.SunMoonAlias;
        settings.MasteryFavorites = [alias, alias+"Weapon"];
        var mastery = new AccountMasteryService(settings);
        Assert.Single(settings.MasteryFavorites);
        Assert.Single(mastery.Catalog, x=>x.NameEn=="Sun & Moon");
        var xp = new[] { new { ItemType=alias, XP=900000 }, new { ItemType=alias+"Weapon", XP=1500 } };
        Assert.True(mastery.ParseProfileJson(JsonSerializer.Serialize(new { Results = new[] { new { LoadOutInventory = new { XPInfo=xp } } } })));
        Assert.Equal(900000, Assert.Single(mastery.QueryProgress("", "Sun & Moon", "")).CurrentXp);
        Assert.Equal(alias+"Weapon", mastery.FindCatalogByUniqueName(alias)!.UniqueName);
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            using var inv = new LocalInventoryService(settings, new MarketService(), mastery, Path.Combine(dir.FullName,"cache.dat"));
            const string root = "/Lotus/Types/Recipes/WarframeRecipes/";
            foreach (var (name, prefix) in new[] { ("Mesa","Gunslinger"), ("Inaros","Mummy"), ("Cyte-09","Cyte09") })
            {
                inv.ApplyInventoryJson(JsonSerializer.Serialize(new {
                    Recipes = new[] { new { ItemType=root+prefix+"Blueprint", ItemCount=1 },
                        new { ItemType=root+prefix+"HelmetBlueprint", ItemCount=1 },
                        new { ItemType="/Lotus/Types/Recipes/Weapons/DuviriDualSwordsBlueprint", ItemCount=1 } },
                    MiscItems = new[] { new { ItemType=root+prefix+"ChassisComponent", ItemCount=1 } },
                    Melee = new[] { new { ItemType=alias } }
                }), DateTime.UtcNow, "Test");
                var equip = mastery.FindCatalogByEnglishName(name)!;
                var slots = inv.BuildFullComponentProfile(equip).Slots;
                Assert.False(inv.IsEquipmentOwnedBuilt(equip.UniqueName));
                Assert.Equal(3, slots.Count(x=>x.IsComplete));
                Assert.Contains(slots, x=>x.ComponentStock=="蓝图 ×1 · 已制作 ×0");
                Assert.Contains(slots, x=>x.ComponentStock=="蓝图 ×0 · 已制作 ×1");
                Assert.All(slots, x=>Assert.InRange(x.OwnedTotalForCraft,0,1));
                Assert.True(inv.IsEquipmentOwnedBuilt(alias+"Weapon"));
                Assert.True(inv.BuildFullComponentProfile(mastery.FindCatalogByUniqueName(alias)!).Slots[0].IsComplete);
            }
        }
        finally { dir.Delete(true); }
    }
}

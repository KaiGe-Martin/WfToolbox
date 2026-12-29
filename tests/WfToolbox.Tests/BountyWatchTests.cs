using System.Text.Json;
using WfToolbox.App.Models;
using WfToolbox.App.Services;
using WfToolbox.App.Views;
using Xunit;

namespace WfToolbox.Tests;

public class BountyWatchTests
{
    [Theory]
    [InlineData(102, "刺杀")]
    [InlineData(104, "虚空覆涌")]
    [InlineData(112, "作乱")]
    [InlineData(120, "黑产")]
    [InlineData(122, "间谍")]
    [InlineData(124, "生存")]
    public void FornaxUsesActualMissionAndNotifiesOnce(int number, string type)
    {
        var settings = AppSettings.CreateDefault();
        settings.BountyWatch.MissionTypes = [type];
        settings.BountyWatch.Regions = ["TauFornaxSyndicate"];
        settings.BountyWatch.Tiers = ["1"];
        using var world = new WorldStateService(settings);
        var notices = new List<BountyJobItem>();
        world.WatchedBountySpawned += notices.Add;
        string Hub(int minutes) => JsonSerializer.Serialize(new
        {
            expiry = DateTimeOffset.UtcNow.AddMinutes(minutes).ToUnixTimeMilliseconds(),
            bounties = new
            {
                TauFornaxSyndicate = new[] { new { node = $"TauNode{number}", challenge = "unknown" } },
                ZarimanSyndicate = new[] { new { node = "SolNode231", challenge = "/Lotus/Types/Challenges/Zariman/ZarimanFindMelicaCacheChallenge" } }
            }
        });
        world.ParseOfficialWorldState("{}", Hub(5));
        var next = Hub(30);
        world.ParseOfficialWorldState("{}", next);
        world.ParseOfficialWorldState("{}", next);
        var match = Assert.Single(notices);
        Assert.Equal(type, match.TitleZh);
        Assert.Equal("附加条件待确认", match.SubDetailZh);
        Assert.Contains(world.Bounties, b => b.SubDetailZh == "给梅利卡加油打气");
    }

    [Fact]
    public void ZarimanExterminateMatchesOnlyTierFiveAndAlertsOncePerRotation()
    {
        var settings = AppSettings.CreateDefault();
        settings.BountyWatch.MissionTypes = ["歼灭"];
        settings.BountyWatch.Regions = ["ZarimanSyndicate"];
        using var world = new WorldStateService(settings);
        var now = DateTime.UtcNow;
        var first = now.AddMinutes(24);
        var second = now.AddMinutes(45);
        var notices = new List<BountyJobItem>();
        world.WatchedBountySpawned += notices.Add;

        string HubBounties(DateTime expiry) => JsonSerializer.Serialize(new
        {
            expiry = new DateTimeOffset(expiry).ToUnixTimeMilliseconds(),
            bounties = new
            {
                // Unknown or omitted nodes must not move other bounties into a different tier.
                ZarimanSyndicate = new[]
                {
                    new { node = "SolNode232" }, new { node = "unknown" }, new { node = "" },
                    new { node = "SolNode231" }, new { node = "SolNode231" }
                },
                EntratiLabSyndicate = new[]
                {
                    new { node = "SolNode715" }, new { node = "SolNode717" }, new { node = "SolNode718" },
                    new { node = "SolNode719" }, new { node = "SolNode716" }
                }
            }
        });

        world.ParseOfficialWorldState("{}", HubBounties(first));
        Assert.Empty(notices);
        Assert.All(world.Bounties, job => Assert.False(job.IsWatchedHighlight));
        Assert.DoesNotContain(MainWindow.BuildWorldSidebar(world, settings, now).Groups, group => group.Title == "关注的赏金");

        settings.BountyWatch.Tiers = ["5"];
        world.ReapplyFilterLocally();
        Assert.Equal("5", Assert.Single(world.Bounties, job => job.IsWatchedHighlight).TierKey);
        Assert.Equal("5", MainWindow.FilterBounties(world.Bounties, "全部")[0].TierKey);
        Assert.Equal("5", MainWindow.FilterBounties(world.Bounties, "扎里曼号")[0].TierKey);
        Assert.Equal("5", Assert.Single(MainWindow.FilterBounties(world.Bounties, "全部", watchedOnly: true)).TierKey);
        Assert.Empty(MainWindow.FilterBounties(world.Bounties, "解剖圣所", watchedOnly: true));
        Assert.Empty(notices);
        settings.BountyWatch.Tiers.Clear();
        world.ReapplyFilterLocally();
        Assert.All(world.Bounties, job => Assert.False(job.IsWatchedHighlight));
        Assert.Equal("1", MainWindow.FilterBounties(world.Bounties, "扎里曼号")[0].TierKey);
        Assert.Empty(MainWindow.FilterBounties(world.Bounties, "全部", watchedOnly: true));
        settings.BountyWatch.Tiers = ["5"];
        var active = MainWindow.BuildWorldSidebar(world, settings, now);
        var group = Assert.Single(active.Groups, g => g.Title == "关注的赏金");
        var row = Assert.IsType<WorldSidebarRow>(Assert.Single(group.Rows));
        Assert.Contains("歼灭", row.Title);
        Assert.Equal("扎里曼号 · 等级 5", row.Detail);
        Assert.True((first - row.Clock!.End).Duration() < TimeSpan.FromMilliseconds(1));

        world.ParseOfficialWorldState("{}", HubBounties(first));
        Assert.Empty(notices);
        world.ParseOfficialWorldState("{}", HubBounties(second));
        world.ParseOfficialWorldState("{}", "{");
        world.ParseOfficialWorldState("{}", HubBounties(second));
        var matching = Assert.Single(notices);
        Assert.True(matching.IsWatchedHighlight);
        Assert.Equal(("ZarimanSyndicate", "歼灭", "5"), (matching.RegionKey, matching.MissionTypeZh, matching.TierKey));
        Assert.DoesNotContain(MainWindow.BuildWorldSidebar(world, settings, second.AddSeconds(1)).Groups, item => item.Title == "关注的赏金");
    }

    [Theory]
    [InlineData("ZarimanSyndicate", "5", "歼灭", true)]
    [InlineData("ZarimanSyndicate", "6", "歼灭", false)]
    [InlineData("EntratiLabSyndicate", "5", "中断", true)]
    [InlineData("EntratiLabSyndicate", "steel", "歼灭", false)]
    [InlineData("HexSyndicate", "6", "刺杀", true)]
    [InlineData("HexSyndicate", "7", "刺杀", false)]
    [InlineData("HexSyndicate", "7", "传承种收割", true)]
    [InlineData("HexSyndicate", "7", "防御", false)]
    [InlineData("CetusSyndicate", "narmer", "歼灭", true)]
    [InlineData("SolarisSyndicate", "narmer", "挖掘", true)]
    [InlineData("CetusSyndicate", "narmer", "挖掘", false)]
    [InlineData("EntratiSyndicate", "narmer", "歼灭", false)]
    [InlineData("CetusSyndicate", "steel", "歼灭", true)]
    [InlineData("EntratiSyndicate", "3", "挖掘", true)]
    [InlineData("EntratiSyndicate", "3", "刺杀", false)]
    [InlineData("EntratiSyndicate", "3", "隔离库", false)]
    [InlineData("EntratiSyndicate", "4", "隔离库", false)]
    public void RuleRequiresAValidMapTierAndMissionType(string map, string tier, string type, bool supported)
    {
        Assert.Equal(supported, WorldStateService.BountyCanOccur(map, tier, type));
        var watch = new BountyWatchFilter { Regions = [map], Tiers = [tier], MissionTypes = [type] };
        Assert.Equal(supported, WorldStateService.CanSelectBountyTier(tier, watch));
        var candidate = new BountyJobItem { RegionKey = map, TierKey = tier, MissionTypeZh = type };
        Assert.Equal(supported, WorldStateService.MatchesBountyWatch(candidate, watch));
    }

    [Fact]
    public void ExcavationAndMayhemUnlockOnlyTheirOwnMapsAndTiers()
    {
        var filter = new BountyWatchFilter { MissionTypes = ["挖掘"], Regions = ["SolarisSyndicate"], Tiers = ["narmer"] };
        string[] Maps() => WorldStateService.BountyRegions.Keys.Where(map => WorldStateService.CanSelectBountyRegion(map, filter)).ToArray();
        Assert.Equal(new[] { "SolarisSyndicate", "EntratiSyndicate" }, Maps());
        filter.MissionTypes.Add("作乱");
        Assert.Equal(new[] { "SolarisSyndicate", "EntratiSyndicate", "TauFornaxSyndicate" }, Maps());
        filter.Regions.Add("TauFornaxSyndicate");
        Assert.True(WorldStateService.CanSelectBountyTier("narmer", filter));
        Assert.False(WorldStateService.CanSelectBountyTier("6", filter));
        filter.MissionTypes.Remove("挖掘");
        Assert.Equal("TauFornaxSyndicate", Assert.Single(Maps()));
        Assert.False(WorldStateService.CanSelectBountyTier("narmer", filter));
        Assert.True(WorldStateService.CanSelectBountyTier("5", filter));
        filter.MissionTypes.Clear();
        Assert.Equal(WorldStateService.BountyRegions.Count, Maps().Length);
    }

    [Fact]
    public void HexSixthAndAntivirusAreDistinctAndOnlyHexHasTheseSlots()
    {
        foreach (string tier in new[] { "6", "7" })
            Assert.Equal("HexSyndicate", Assert.Single(WorldStateService.BountyRegions.Keys,
                map => WorldStateService.BountyCanOccur(map, tier, "生存")));
        Assert.Equal("杀毒MOD赏金", WorldStateService.BountyTiers["7"]);
        using var world = new WorldStateService(AppSettings.CreateDefault());
        world.ParseOfficialWorldState("{}", JsonSerializer.Serialize(new
        {
            expiry = DateTimeOffset.UtcNow.AddMinutes(30).ToUnixTimeMilliseconds(),
            bounties = new { HexSyndicate = new[] { "856", "854", "858", "850", "852", "851", "854" }
                .Select(id => new { node = "SolNode" + id }) }
        }));
        Assert.Equal("生存", Assert.Single(world.Bounties, b => b.TierKey == "6").MissionTypeZh);
        Assert.Equal("霍瓦尼亚 · 杀毒MOD赏金", Assert.Single(world.Bounties, b => b.TierKey == "7").WatchDetail);
    }

    [Fact]
    public void MixedChoicesKeepValidCombinationsWithoutMatchingInvalidCrossPairs()
    {
        var filter = new BountyWatchFilter
        {
            Regions = ["CetusSyndicate", "HexSyndicate"],
            Tiers = ["narmer", "7"],
            MissionTypes = ["歼灭", "刺杀"]
        };

        Assert.True(WorldStateService.CanSelectBountyTier("narmer", filter));
        Assert.True(WorldStateService.CanSelectBountyTier("7", filter));
        Assert.True(WorldStateService.MatchesBountyWatch(new() { RegionKey = "CetusSyndicate", TierKey = "narmer", MissionTypeZh = "刺杀" }, filter));
        Assert.True(WorldStateService.MatchesBountyWatch(new() { RegionKey = "HexSyndicate", TierKey = "7", MissionTypeZh = "歼灭" }, filter));
        Assert.False(WorldStateService.MatchesBountyWatch(new() { RegionKey = "HexSyndicate", TierKey = "7", MissionTypeZh = "刺杀" }, filter));
        Assert.False(WorldStateService.MatchesBountyWatch(new() { RegionKey = "HexSyndicate", TierKey = "narmer", MissionTypeZh = "歼灭" }, filter));
    }

    [Fact]
    public void LandscapeTierUsesTheBountyBoardDifficultyAndKeepsSpecialBountiesSeparate()
    {
        using var world = new WorldStateService(AppSettings.CreateDefault());
        var now = DateTime.UtcNow;
        object Stamp(DateTime time) => new Dictionary<string, object>
        {
            ["$date"] = new Dictionary<string, string> { ["$numberLong"] = new DateTimeOffset(time).ToUnixTimeMilliseconds().ToString() }
        };
        world.ParseOfficialWorldState(JsonSerializer.Serialize(new
        {
            SyndicateMissions = new[] { new
            {
                Tag = "EntratiSyndicate", Activation = Stamp(now.AddHours(-1)), Expiry = Stamp(now.AddHours(1)),
                Jobs = new[]
                {
                    new { jobType = "DeimosPurifyBounty", minEnemyLevel = 100, maxEnemyLevel = 100, isVault = false },
                    new { jobType = "DeimosKeyPiecesBounty", minEnemyLevel = 15, maxEnemyLevel = 25, isVault = false },
                    new { jobType = "DeimosEndlessPurifyBounty", minEnemyLevel = 25, maxEnemyLevel = 30, isVault = false },
                    new { jobType = "", minEnemyLevel = 30, maxEnemyLevel = 40, isVault = true }
                }
            } }
        }));
        Assert.Equal(new[] { "steel", "2", "3", "1" }, world.Bounties.Select(b => b.TierKey));
        Assert.Equal(new[] { "净化", "资源回收", "净化", "隔离库" }, world.Bounties.Select(b => b.MissionTypeZh));
        Assert.Equal("魔胎之境 · 等级 2 · Lv.15–25", world.Bounties[1].WatchDetail);
    }
}

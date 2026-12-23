using WfToolbox.App.Services;
using Xunit;

namespace WfToolbox.Tests;

public class KuvaHuntTests
{
    const string Ready = "SyncAutoPopulatedConsumables for mission MT_CAPTURE with location SolNode70";
    const string Spawn = "OnAgentCreated /Npc/KuvaLarvlingFemaleAgent65";
    const string Manifest = "ResourceLoader 1 (/Lotus/Types/Game/Nemesis/KuvaLich/KuvaLichManifestVersionSeven)";
    const string Finish = "GiveMissionRewards. success=true";
    static string Load(string name) => $"ResourceLoader 2 (/Lotus/StoreItems/Weapons/Grineer/{name})";

    [Theory]
    [InlineData("KuvaLich/HeavyWeapons/Grattler/KuvaGrattler")]
    [InlineData("Bows/GrnBow/GrnBowWeapon")]
    [InlineData("HeavyWeapons/GrnHeavyGrenadeLauncher")]
    public void CountOnlyOnceAfterSuccess(string path)
    {
        var log = new KuvaHuntLog();
        List<HuntEvent> events = [];
        log.Changed += events.Add;
        foreach (var line in new[] { Ready, Manifest, Load(path), Spawn, Spawn, Load(path), Manifest,
                     Load("LongGuns/Fake"), Load(path), Load(path), Finish, Finish })
            log.Observe(line);
        Assert.Equal(new[] { HuntStage.Ready, HuntStage.Spawn, HuntStage.Complete, HuntStage.Close },
            events.Select(x => x.Stage));
        Assert.Equal("/Lotus/Weapons/Grineer/" + path, events[2].Weapon);
    }

    [Fact]
    public void ReplayAndAbortDoNotAdvance()
    {
        var watcher = new EeLogWatcherService("unused");
        List<HuntStage> stages = [];
        watcher.Hunt.Changed += e => stages.Add(e.Stage);
        foreach (var line in new[] { Ready, Spawn, Manifest, Load("KuvaLich/Secondaries/Brakk/KuvaBrakk"), Finish })
            watcher.ProcessLine(line, isReplay: true);
        foreach (var line in new[] { Ready, "OnAgentCreated /Npc/KuvaLarvlingAgent52", Manifest,
                     Load("KuvaLich/Secondaries/Brakk/KuvaBrakk"), "TopMenu.lua: Abort:", Finish, Ready, Finish })
            watcher.ProcessLine(line);
        Assert.Equal(new[] { HuntStage.Ready, HuntStage.Spawn, HuntStage.Close, HuntStage.Ready, HuntStage.Close }, stages);
    }

    [Fact]
    public void RestoreOnlyExecutedWeaponAndInstalledCardsWithoutAlerts()
    {
        var watcher = new EeLogWatcherService("unused");
        watcher.Hunt.Changed += _ => throw new Exception("replay alert");
        foreach (var line in new[] { Ready, Spawn, Manifest, Load("KuvaLich/HeavyWeapons/Grattler/KuvaGrattler") })
            watcher.ProcessLine(line, true);
        Assert.Null(watcher.Hunt.CreatedWeapon);
        watcher.ProcessLine("KuvaLichFinisher.lua: creating kuva lich from KuvaLarvlingFemaleAvatar7121", true);
        watcher.ProcessLine(Finish, true);
        Assert.EndsWith("/KuvaGrattler", watcher.Hunt.CreatedWeapon);
        const string prefix = "DiegeticUpgradeCards.lua: mod: ";
        const string suffix = " (/Lotus/Upgrades/Mods/Immortal/ImmortalSevenMod)";
        watcher.ProcessLine(prefix + "Netra - installed: true" + suffix, true);
        watcher.ProcessLine(prefix + "Netra - installed: true" + suffix, true);
        Assert.Equal(new[] { "Netra" }, watcher.EquippedRequiems);
        watcher.ProcessLine(prefix + "Netra - installed: false" + suffix);
        Assert.Empty(watcher.EquippedRequiems);
    }

    [Fact]
    public void AdviceUsesWildcardForUnknownAndPreservesKnownPositions()
    {
        List<string[]> orders = [["Ris","Netra","Fass"], ["Ris","Netra","Xata"], ["Ris","Netra","Vome"]];
        var held = new[] { "Ris", "Netra", "Xata" };
        Assert.Equal(new[] { "Ris", "Netra", "Oull" }, WfToolbox.App.Views.LichView.NextOrder(orders, true, held));
        Assert.Equal(new[] { "Ris", "Netra", "Xata" }, WfToolbox.App.Views.LichView.NextOrder(orders, false, held));
        Assert.Equal(orders[0], WfToolbox.App.Views.LichView.NextOrder([orders[0]], true, held));
    }

    [Fact]
    public void BalanceSavesOullUnlessARevealedCardIsMissing()
    {
        List<string[]> orders = [["Ris","Netra","Fass"], ["Netra","Fass","Ris"], ["Fass","Ris","Netra"]];
        string[] held = ["Ris","Netra","Fass"];
        Assert.DoesNotContain("Oull", WfToolbox.App.Views.LichView.NextOrder(orders, true, held, true));
        var fallback = WfToolbox.App.Views.LichView.NextOrder(orders, true, ["Netra","Ris"], true);
        Assert.Contains("Oull", fallback);
        Assert.DoesNotContain("Fass", fallback);
        Assert.DoesNotContain("Oull", WfToolbox.App.Views.LichView.NextOrder(orders, false, held, true));
    }

    [Fact]
    public void BalanceCountsOnlyUnusedCharges()
    {
        Assert.Equal(9, WfToolbox.App.Views.LichView.OullCharges([
            new() { Slug = "oull", Count = 2, Rank = 0 },
            new() { NameEn = "Oull", Count = 1, Rank = 1 },
            new() { NameEn = "Oull", Count = 1, Rank = 2 },
            new() { NameEn = "Oull", Count = 1, Rank = 3 },
            new() { NameEn = "Ris", Count = 2, Rank = 0 }]));
    }

    [Fact]
    public void FireIsIndependentOfCommunityAdvice()
    {
        Assert.Equal("火焰", KuvaHuntLog.Element("Uriel"));
        Assert.Equal("磁力", WeaponElement.For("Kuva Grattler")?.Element);
        Assert.Null(KuvaHuntLog.Element(null));
    }
}

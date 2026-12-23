using WfToolbox.App.Services;
using Xunit;

namespace WfToolbox.Tests;

public class LichIntroTests
{
    [Theory]
    [InlineData("Techrot", 2)]
    [InlineData("Corpus", 1)]
    [InlineData("Grineer", 0)]
    public void OnlyLivePersonalPopupTriggersOnce(string faction, int mode)
    {
        using var watcher = new EeLogWatcherService("unused");
        var events = new List<int>();
        watcher.LichIntro += events.Add;
        const string personal = "15302.775 Script [Info]: NemesisShipTransmissions.lua: personal";
        const string popup = "15302.778 Sys [Info]: Created /Lotus/Interface/NemesisPopup.swf";
        string setup = $"15303.092 Script [Info]: SetupNemesis.lua: mission, faction, ally; false, {faction}, false";
        foreach (var line in new[] { personal, popup, setup }) watcher.ProcessLine(line, true);
        foreach (var line in new[] { popup, setup, personal, setup, personal, popup, setup.Replace("15303", "15324") })
            watcher.ProcessLine(line);
        Assert.Empty(events);
        foreach (var line in new[] { personal, popup, setup, setup, popup, setup }) watcher.ProcessLine(line);
        Assert.Equal(mode, Assert.Single(events));
    }

    [Fact]
    public void ActiveScreenOpensOnceAndReplayIsSilent()
    {
        using var watcher = new EeLogWatcherService("unused");
        var screens = new List<int>();
        int closed = 0;
        watcher.LichIntro += _ => Assert.Fail("Unexpected birth prompt");
        watcher.LichScreenOpened += screens.Add;
        watcher.LichScreenClosed += () => closed++;
        string[] lines = [
            "4843.600 Sys [Info]: Created /Lotus/Interface/Test/NemesisTest.swf",
            "4843.920 Sys [Info]: Created /Lotus/Interface/NemesisPopup.swf",
            "4843.938 Script [Info]: SetupNemesis.lua: mission, faction, ally; false, Techrot, false",
            "4843.939 Script [Info]: SetupNemesis.lua: mission, faction, ally; false, Techrot, false",
            "4874.120 Script [Info]: NemesisTest.lua: DBG: HudVis 0"
        ];
        foreach (var line in lines) watcher.ProcessLine(line, true);
        Assert.Empty(screens);
        Assert.Equal(0, closed);
        foreach (var line in lines) watcher.ProcessLine(line);
        Assert.Equal(2, Assert.Single(screens));
        Assert.Equal(1, closed);
    }

    [Fact]
    public void AntivirusUsesOnlyExplicitInstallChanges()
    {
        using var watcher = new EeLogWatcherService("unused");
        int changes = 0;
        watcher.AntivirusChanged += () => changes++;
        void Mod(string number, string action, bool replay = false) => watcher.ProcessLine(
            $"4313.182 Script [Info]: DiegeticUpgradeCards.lua: mod: Test - installed: {action} (/Lotus/Upgrades/Mods/Immortal/Antivirus{number}Mod)", replay);
        foreach (var id in new[] { "Two", "Three", "Seven" }) Mod(id, "true", true);
        Assert.Equal(new[] { 1, 2, 6 }, watcher.EquippedAntivirus);
        Assert.Equal(0, changes);
        foreach (var id in new[] { "Two", "Three", "Seven" }) Mod(id, "false");
        foreach (var id in new[] { "Four", "Six", "One", "One", "Nine" }) Mod(id, "true");
        watcher.ProcessLine("4902.581 Game [Info]: /Lotus/Upgrades/Mods/Immortal/AntivirusTwoMod");
        Assert.Equal(new[] { 3, 5, 0 }, watcher.EquippedAntivirus);
        Assert.Equal(6, changes);
    }
}

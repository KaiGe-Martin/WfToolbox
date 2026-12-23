using WfToolbox.App.Services;
using Xunit;

namespace WfToolbox.Tests;

public class AvatarEvidenceTests
{
    private static EeLogWatcherService Spawn(string actor, string? suit = null)
    {
        var watcher = new EeLogWatcherService("unused");
        watcher.ProcessLine("Sys [Info]: Logged in Local");
        if (suit != null)
        {
            watcher.ProcessLine("Game [Info]: Server::LoadClient: Context objects:");
            watcher.ProcessLine($"Game [Info]: /Lotus/Powersuits/{suit}");
        }
        watcher.ProcessLine($"Game [Info]: Local - new avatar: {actor}");
        return watcher;
    }

    [Fact]
    public void BryskoDoesNotBecomeInarosDuringMissionOrOnReturn()
    {
        using var w = Spawn("TennoAvatar12", "Brysko/Brysko");
        var changes = new List<string?>();
        w.DetectionRaised += e => { if (e.Kind == "LocalAvatarSuit") changes.Add(e.FolderCode); };
        w.ProcessLine("135.804 Sys [Info]: Created /Lotus/Interface/PowerSuitCustomHuds/BryskoCustomHud.swf");
        w.ProcessLine("135.841 Game [Info]: TennoAvatar12 - set damage controller: /Lotus/Powersuits/Sandman/SandmanDamageController");
        w.ProcessLine("1423.578 Sys [Info]: RegionMgrImpl::SetLevel /Lotus/Levels/Proc/TheNewWar/PartTwo/TNWDrifterCampMain/Example.lp");
        w.ProcessLine("1426.880 Game [Info]: Local - new avatar: TennoShipAvatar625");
        w.ProcessLine("1429.011 Game [Info]: TennoShipAvatar625 - set damage controller: /Lotus/Powersuits/Sandman/SandmanDamageController");
        w.ProcessLine("1429.585 Game [Info]: TennoShipAvatar625 - set damage controller: /Lotus/Powersuits/Sandman/SandmanDamageController");
        Assert.Equal(new[] { "Brysko" }, changes);
        Assert.Equal("Brysko", w.LastConfirmedWarframe?.NameEn);
    }

    [Fact]
    public void InvisibilityRecipientDoesNotIdentifyTheCaster()
    {
        using var w = Spawn("TennoAvatar12");
        w.ProcessLine("Game [Info]: TennoAvatar12 - set damage controller: /Lotus/Powersuits/Sandman/SandmanDamageController");
        w.ProcessLine("Game [Info]: TennoAvatar120 removing invis request from /Lotus/Powersuits/MonkeyKing/Abilities/MonkeyCloud.lua");
        w.ProcessLine("Game [Info]: TennoAvatar9 affected TennoAvatar12 from /Lotus/Powersuits/Loki/Abilities/Invisibility.lua");
        Assert.Null(w.ConfirmedWarframeFamily);
        w.ProcessLine("Game [Info]: TennoAvatar12 removing invis request from /Lotus/Powersuits/MonkeyKing/Abilities/MonkeyCloud.lua");
        Assert.Null(w.ConfirmedWarframeFamily);
    }

    [Fact]
    public void ClientSpawnHudSurvivesTeammateCloudAndReturnToShip()
    {
        using var w = new EeLogWatcherService("unused");
        w.ProcessLine("Sys [Info]: Logged in Local");
        w.ProcessLine("6868.474 Game [Info]: Other - new avatar: TennoAvatar1724");
        w.ProcessLine("6868.488 Game [Info]: Local - new avatar: TennoAvatar1718");
        w.ProcessLine("6868.500 Sys [Info]: Created /Lotus/Interface/PowerSuitCustomHuds/BryskoCustomHud.swf");
        Assert.Equal("Brysko", w.ConfirmedWarframeFamily);
        w.ProcessLine("6982.466 Game [Info]: TennoAvatar1718 removing invis request from /Lotus/Powersuits/MonkeyKing/Abilities/MonkeyCloud.lua");
        w.ProcessLine("7178.204 Sys [Info]: RegionMgrImpl::SetLevel /Lotus/Levels/Orbiter/Ship.lp");
        w.ProcessLine("7182.462 Game [Info]: Local - new avatar: TennoShipAvatar2850");
        Assert.Equal("Brysko", w.ConfirmedWarframeFamily);
    }

    [Fact]
    public void ControllerRetainsPrimeAndPreviewDoesNotDiscardActor()
    {
        using var w = Spawn("TennoAvatar12", "Garuda/GarudaPrime");
        w.ProcessLine("Game [Info]: TennoAvatar12 - changing anim controller to GarudaAnimController");
        Assert.Equal("Garuda Prime", w.LastConfirmedWarframe?.NameEn);
        w.ProcessLine("Sys [Info]: RegionMgrImpl::SetLevel /Lotus/Levels/Lore/AccessoryPreview.level");
        w.ProcessLine("Sys [Info]: RegionMgrImpl::SetLevel /Lotus/Levels/Lore/RandomWarframe.level");
        Assert.Equal("Garuda", w.ConfirmedWarframeFamily);
        w.ProcessLine("Sys [Info]: RegionMgrImpl::SetLevel /Lotus/Levels/Orbiter/Ship.lp");
        w.ProcessLine("Game [Info]: Local - new avatar: TennoShipAvatar42");
        Assert.Equal("Garuda Prime", w.LastConfirmedWarframe?.NameEn);
        Assert.Equal("Garuda", w.ConfirmedWarframeFamily);
        w.ProcessLine("Game [Info]: TennoShipAvatar42 - changing anim controller to SandmanAnimController");
        Assert.Equal("Inaros", w.LastConfirmedWarframe?.NameEn);
    }

    [Fact]
    public void ArsenalChangeCannotReuseOldVariantOrTransferToNextLogin()
    {
        using var w = Spawn("TennoAvatar12", "Garuda/GarudaPrime");
        w.ProcessLine("Script [Info]: LoadOutRedux.lua: Background::ScreenOpened(screenName=LoadOut)");
        w.ProcessLine("Script [Info]: LoadOutRedux.lua: Background::GoToPreviousScreen(skipScreens=1)");
        w.ProcessLine("Game [Info]: TennoAvatar12 - changing anim controller to GarudaAnimController");
        Assert.Equal("Garuda", w.LastConfirmedWarframe?.NameEn);
        w.ProcessLine("Sys [Info]: Logged in Other");
        w.ProcessLine("Game [Info]: Other - new avatar: TennoShipAvatar99");
        Assert.Null(w.LastConfirmedWarframe);
    }
}

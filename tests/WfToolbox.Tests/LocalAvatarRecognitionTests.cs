using System.IO;
using WfToolbox.App.Models;
using WfToolbox.App.Services;
using Xunit;

namespace WfToolbox.Tests;

public class LocalAvatarRecognitionTests
{
    [Fact]
    public void KayaControllerOnTheLocalActorResolvesNovaFamily()
    {
        using var watcher = new EeLogWatcherService("unused");
        var matches = new List<string?>();
        watcher.DetectionRaised += e => { if (e.Kind == "LocalAvatarSuit") matches.Add(e.FolderCode); };
        watcher.ProcessLine("Sys [Info]: Logged in Local");
        watcher.ProcessLine("Game [Info]: Local\uE000 - new avatar: TennoShipAvatar6536");
        watcher.ProcessLine("Game [Info]: TennoShipAvatar6536 - changing anim controller to KhoraAnimController");
        watcher.ProcessLine("Sys [Info]: RegionMgrImpl::SetLevel /Lotus/Levels/Proc/Corpus/CorpusShipDefense/Example.lp");
        watcher.ProcessLine("Game [Info]: Local\uE000 - new avatar: TennoAvatar6546");
        watcher.ProcessLine("Game [Info]: TennoAvatar6546 - changing anim controller to KayaAnimController");
        watcher.ProcessLine("Game [Info]: Teammate - new avatar: TennoAvatar6577");
        watcher.ProcessLine("Game [Info]: TennoAvatar6577 - changing anim controller to WraithAnimController");
        Assert.Equal(new[] { "Khora", "AntiMatter" }, matches);
        Assert.Equal("Nova", new WarframeCatalog().ResolveControllerFamily(matches[^1]!)?.NameEn);
    }

    [Fact]
    public void LocalFrameIgnoresRemoteActorsAndArsenalPreviews()
    {
        using var watcher = new EeLogWatcherService("unused");
        var results = new List<LogDetectionEvent>();
        watcher.DetectionRaised += e => { if (e.Kind == "LocalAvatarSuit") results.Add(e); };
        watcher.ProcessLine("Sys [Info]: Logged in Player One");
        watcher.ProcessLine("Game [Info]: Player One\uE000 - new avatar: TennoAvatarHubTown12");
        watcher.ProcessLine("Game [Info]: Player OneX - new avatar: TennoAvatar13");
        watcher.ProcessLine("Game [Info]: TennoAvatar13 - changing anim controller to DemonFrameAnimController");
        watcher.ProcessLine("Script [Info]: LoadOutRedux.lua: Background::ScreenOpened(screenName=LoadOut)");
        watcher.ProcessLine("Game [Info]: TennoAvatarArsenal19 - changing anim controller to KhoraAnimController");
        Assert.Empty(results);
        watcher.ProcessLine("Script [Info]: LoadOutRedux.lua: Background::GoToPreviousScreen(skipScreens=1)");
        watcher.ProcessLine("Game [Info]: TennoAvatarHubTown12 - changing anim controller to KhoraAnimController");
        Assert.Equal("Khora", Assert.Single(results).FolderCode);
    }

    [Theory]
    [InlineData("Amir", "Volt")]
    [InlineData("Arthur", "Excalibur")]
    [InlineData("Eleanor", "Nyx")]
    [InlineData("Kaya", "Nova")]
    [InlineData("Marie", "Wisp")]
    [InlineData("Minerva", "Saryn")]
    [InlineData("Quincy", "Cyte-09")]
    [InlineData("Roathe", "Uriel")]
    public void ObservedGeminiControllerMapsToWarframeFamily(string code, string expected)
    {
        var catalog = new WarframeCatalog();
        using var watcher = new EeLogWatcherService("unused", catalog);
        watcher.ProcessLine("Sys [Info]: Logged in Local");
        watcher.ProcessLine("Game [Info]: Local - new avatar: TennoAvatar14");
        watcher.ProcessLine($"Game [Info]: TennoAvatar14 - changing anim controller to {code}AnimController");
        Assert.Equal(expected, catalog.ResolveControllerFamily(watcher.ConfirmedWarframeFamily!)?.NameEn);
    }

    [Fact]
    public void NyxFolderAndJadeDisplayNameDoNotShareMacroBindings()
    {
        var catalog = new WarframeCatalog();
        var nyx = catalog.ResolveControllerFamily("Eleanor")!;
        var jade = catalog.ResolveControllerFamily("Choir")!;
        Assert.Equal("Nyx", nyx.NameEn);
        Assert.Equal("Jade", jade.NameEn);
        Assert.True(catalog.MatchesBinding(nyx, ["Jade", "Nyx"]));
        Assert.True(catalog.MatchesBinding(jade, ["Choir", "Jade"]));
        Assert.False(catalog.MatchesBinding(nyx, ["Choir", "Jade"]));
        Assert.False(catalog.MatchesBinding(jade, ["Jade", "Nyx"]));
        Assert.False(catalog.MatchesBinding(nyx, ["Jade"]));
        Assert.False(catalog.MatchesBinding(jade, ["Jade"]));
    }

    [Fact]
    public void AuxiliaryLevelsAndGenericControllersPreserveTheOwnedActor()
    {
        using var watcher = new EeLogWatcherService("unused");
        var matches = new List<string?>();
        watcher.DetectionRaised += e => { if (e.Kind == "LocalAvatarSuit") matches.Add(e.FolderCode); };
        watcher.ProcessLine("Sys [Info]: Logged in Local");
        watcher.ProcessLine("Game [Info]: Local - new avatar: TennoShipAvatar6423");
        watcher.ProcessLine("Sys [Info]: RegionMgrImpl::SetLevel /Lotus/Levels/Episodes/MissionEndA.level");
        watcher.ProcessLine("Game [Info]: TennoShipAvatar6423 - changing anim controller to KhoraAnimController");
        watcher.ProcessLine("Sys [Info]: RegionMgrImpl::SetLevel /Lotus/Levels/Hub/SolarMap.level");
        watcher.ProcessLine("Sys [Info]: RegionMgrImpl::SetLevel /Lotus/Levels/Lore/TeshinPostNewWarPortrait.level");
        watcher.ProcessLine("Game [Info]: TennoShipAvatar6423 - changing anim controller to TennoShipAnimController");
        Assert.Equal("Khora", watcher.ConfirmedWarframeFamily);
        watcher.ProcessLine("Game [Info]: TennoShipAvatar6423 - changing anim controller to KayaAnimController");
        Assert.Equal(new[] { "Khora", "AntiMatter" }, matches);
    }

    [Fact]
    public void LocalActorChangesAndSceneChangesInvalidatePriorBinding()
    {
        using var watcher = new EeLogWatcherService("unused");
        var matches = new List<string?>();
        watcher.DetectionRaised += e => { if (e.Kind == "LocalAvatarSuit") matches.Add(e.FolderCode); };
        watcher.ProcessLine("Sys [Info]: Logged in Local");
        watcher.ProcessLine("Game [Info]: Local - new avatar: TennoAvatar1");
        watcher.ProcessLine("Game [Info]: Local - new avatar: AdultOperatorAvatar2");
        watcher.ProcessLine("Game [Info]: TennoAvatar1 - changing anim controller to DemonFrameAnimController");
        watcher.ProcessLine("Game [Info]: Local - new avatar: TennoAvatar1");
        watcher.ProcessLine("Game [Info]: TennoAvatar1 - changing anim controller to RunnerAnimController");
        watcher.ProcessLine("Sys [Info]: RegionMgrImpl::SetLevel /Lotus/Levels/Other");
        watcher.ProcessLine("Game [Info]: TennoAvatar1 - changing anim controller to KhoraAnimController");
        Assert.Equal(new[] { "Runner" }, matches);
    }

    [Theory]
    [InlineData(false, false, "Caliban")]
    [InlineData(true, false, "Caliban Prime")]
    [InlineData(true, true, "Caliban")]
    public void RailjackUsesOwnedHudAndOnlyUnambiguousVariantsOfItsFamily(bool host, bool mixedVariants, string expected)
    {
        var catalog = new WarframeCatalog();
        var settings = AppSettings.CreateDefault();
        using var watcher = new EeLogWatcherService("unused", catalog);
        var detector = new WarframeDetector(settings, catalog, watcher, new LocalOcrService());

        watcher.ProcessLine("23.854 Sys [Info]: Logged in Local");
        watcher.ProcessLine("475.982 Sys [Info]: RegionMgrImpl::SetLevel /Lotus/Levels/SpaceBattles/TRSabotage/Example.lp");
        if (host)
        {
            watcher.ProcessLine("475.983 Game [Info]: Server::LoadClient: Context objects:");
            watcher.ProcessLine("475.983 Game [Info]: /Lotus/Powersuits/Operator/ChildOperatorSuitRemaster");
            watcher.ProcessLine("475.983 Game [Info]: /Lotus/Powersuits/Sentient/CalibanPrime");
            watcher.ProcessLine("475.983 Game [Info]: /Lotus/Powersuits/Sentient/SentientWhirlwindAugmentCard");
            if (mixedVariants)
                watcher.ProcessLine("475.983 Game [Info]: /Lotus/Powersuits/Sentient/Sentient");
            watcher.ProcessLine("475.983 Game [Info]: /Lotus/Powersuits/Duelist/Duelist");
            watcher.ProcessLine("475.983 Game [Info]: Level=/Lotus/Levels/SpaceBattles/TRSabotage/Example.lp");
        }

        watcher.ProcessLine("477.126 Sys [Info]: RegionMgrImpl::SetLevel /Lotus/Levels/Episodes/LisetInFlight.level");
        watcher.ProcessLine("479.900 Game [Info]: Teammate - new avatar: SpaceTennoAvatar39");
        watcher.ProcessLine("479.901 Sys [Info]: Created /Lotus/Interface/PowerSuitCustomHuds/WraithCustomHud.swf");
        watcher.ProcessLine("479.902 Game [Info]: TennoDioramaAvatar38 - changing anim controller to DuelistAnimController");
        Assert.Null(detector.CurrentWarframe);

        watcher.ProcessLine("479.985 Game [Info]: Local - new avatar: SpaceTennoAvatar40");
        watcher.ProcessLine("479.999 Sys [Info]: Created /Lotus/Interface/PowerSuitCustomHuds/SentientCustomHud.swf");
        watcher.ProcessLine("480.030 Game [Info]: SpaceTennoAvatar40 - changing anim controller to SpaceMoveAnimController");
        watcher.ProcessLine("480.100 Sys [Info]: Created /Lotus/Interface/PowerSuitCustomHuds/WraithCustomHud.swf");

        Assert.Equal(expected, detector.CurrentWarframeLabel);
        Assert.Equal("Sentient", watcher.ConfirmedWarframeFamily);
        Assert.StartsWith(expected, watcher.FormatMiniBarScene());
    }

    [Fact]
    public void RailjackHudRequiresLocalSpaceSpawnAndCannotReplaceOrdinaryWarframeRecognition()
    {
        using var watcher = new EeLogWatcherService("unused");
        watcher.ProcessLine("Sys [Info]: Logged in Local");
        watcher.ProcessLine("Sys [Info]: RegionMgrImpl::SetLevel /Lotus/Levels/Proc/Example.lp");
        watcher.ProcessLine("Game [Info]: Local - new avatar: TennoAvatar76");
        watcher.ProcessLine("Sys [Info]: Created /Lotus/Interface/PowerSuitCustomHuds/SentientCustomHud.swf");
        Assert.Null(watcher.ConfirmedWarframeFamily);
        watcher.ProcessLine("Game [Info]: TennoAvatar76 - changing anim controller to GarudaAnimController");
        Assert.Equal("Garuda", watcher.ConfirmedWarframeFamily);

        watcher.ProcessLine("Sys [Info]: RegionMgrImpl::SetLevel /Lotus/Levels/SpaceBattles/TRSabotage/Example.lp");
        watcher.ProcessLine("Game [Info]: Local - new avatar: SpaceTennoAvatar77");
        watcher.ProcessLine("Game [Info]: SpaceTennoAvatar77 - changing anim controller to SpaceMoveAnimController");
        watcher.ProcessLine("Sys [Info]: Created /Lotus/Interface/PowerSuitCustomHuds/SentientCustomHud.swf");
        Assert.Null(watcher.ConfirmedWarframeFamily);
    }

    [Fact]
    public void StartupRestoresIdentityBeforeOldTailAndPublishesOnlyFinalFrame()
    {
        var path = Path.GetTempFileName();
        try
        {
            using (var writer = File.CreateText(path))
            {
                writer.WriteLine("Sys [Info]: Logged in Local");
                writer.WriteLine("Game [Info]: Local - new avatar: TennoAvatarHubTown12");
                writer.WriteLine("Game [Info]: TennoAvatarHubTown12 - changing anim controller to RunnerAnimController");
                for (int i = 0; i < 2200; i++) writer.WriteLine(new string('x', 1000));
                writer.WriteLine("Game [Info]: TennoAvatarHubTown12 - changing anim controller to KhoraAnimController");
            }
            using var watcher = new EeLogWatcherService(path);
            var frames = new List<string?>();
            watcher.DetectionRaised += e => { if (e.Kind == "LocalAvatarSuit") frames.Add(e.FolderCode); };
            watcher.Start();
            Assert.Equal("Local", watcher.PlayerName);
            Assert.Equal(new[] { "Khora" }, frames);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void StandardControllerWarframeLikeWukongConfirmsFromContextHudAbilityAndSurvivesReturnToShip()
    {
        var catalog = new WarframeCatalog();
        using var watcher = new EeLogWatcherService("unused", catalog);
        var events = new List<LogDetectionEvent>();
        watcher.DetectionRaised += e => { if (e.Kind == "LocalAvatarSuit") events.Add(e); };

        watcher.ProcessLine("Sys [Info]: Logged in Evelyn-Amelia");
        watcher.ProcessLine("Sys [Info]: RegionMgrImpl::SetLevel /Lotus/Levels/Proc/Corpus/CorpusOutpostCapture/Example.lp");
        watcher.ProcessLine("Game [Info]: Server::LoadClient: Context objects:");
        watcher.ProcessLine("Game [Info]: /Lotus/Powersuits/Operator/ChildOperatorSuitRemaster");
        watcher.ProcessLine("Game [Info]: /Lotus/Powersuits/MonkeyKing/WukongPrime");
        watcher.ProcessLine("Game [Info]: Level=/Lotus/Levels/Proc/Corpus/CorpusOutpostCapture/Example.lp");
        watcher.ProcessLine("Game [Info]: Evelyn-Amelia\uE000 - new avatar: TennoAvatar2312");
        watcher.ProcessLine("Sys [Info]: Created /Lotus/Interface/PowerSuitCustomHuds/WukongCustomHud.swf");

        Assert.Equal("MonkeyKing", watcher.ConfirmedWarframeFamily);
        Assert.Equal("Wukong Prime", watcher.LastConfirmedWarframe?.NameEn);

        // Return to orbiter without opening arsenal keeps standard-controller frame confirmed on ship avatar spawn.
        watcher.ProcessLine("Sys [Info]: RegionMgrImpl::SetLevel /Lotus/Levels/Proc/TheNewWar/PartTwo/TNWDrifterCampMain/BoC8ACA.lp");
        watcher.ProcessLine("Game [Info]: Evelyn-Amelia\uE000 - new avatar: TennoShipAvatar2366");
        Assert.Equal("MonkeyKing", watcher.ConfirmedWarframeFamily);

        // Client join without Context objects still confirms from local actor ability log.
        watcher.ProcessLine("Script [Info]: LoadOutRedux.lua: Background::ScreenOpened(screenName=LoadOut)");
        watcher.ProcessLine("Script [Info]: LoadOutRedux.lua: Background::GoToPreviousScreen(skipScreens=1)");
        watcher.ProcessLine("Sys [Info]: RegionMgrImpl::SetLevel /Lotus/Levels/Proc/Corpus/CorpusOutpostCapture/Example2.lp");
        watcher.ProcessLine("Game [Info]: Evelyn-Amelia\uE000 - new avatar: TennoAvatar2400");
        Assert.Null(watcher.ConfirmedWarframeFamily);
        watcher.ProcessLine("Game [Info]: TennoAvatar2400 removing invis request from /Lotus/Powersuits/MonkeyKing/Abilities/MonkeyCloud.lua");
        Assert.Equal("MonkeyKing", watcher.ConfirmedWarframeFamily);
    }
}

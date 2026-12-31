using System.Drawing;
using System.IO;
using WfToolbox.App.Models;
using WfToolbox.App.Services;
using Xunit;

namespace WfToolbox.Tests;

public class CoreVerificationTests
{
    [Theory]
    [InlineData("咀嚼金杖", "+ 220 · 5 ％ 暴击几冫 〈 （ 重击", 220.5)]
    [InlineData("恶狼战锤", "+21.3% 暴击几率（重击", 21.3)]
    public void WrappedHeavyAttackCritPreservesSeparateStats(string weapon, string crit, double value)
    {
        var analyzer = new RivenAnalyzerService();
        var report = analyzer.AnalyzeRivenLines([weapon, crit, "时 x2)", "+13.5% 触发时间", "+0.2 攻击范围", "-9.2% 暴击伤害"]);
        Assert.NotNull(report);
        Assert.Equal(4, report.Stats.Count);
        Assert.Equal(value, report.Stats.Single(x => x.AttrSlug == "critical_chance").RawValue);
        Assert.True(report.Stats.Single(x => x.AttrSlug == "critical_damage").IsCurse);
    }

    [Fact]
    public void RelicRewards_PrepareDuringFissureAndCloseAfterSelection()
    {
        using var watcher = new EeLogWatcherService("unused");
        var detections = new List<string>();
        var visibility = new List<bool>();
        watcher.DetectionRaised += evt => detections.Add(evt.Kind);
        watcher.StateUpdated += () => visibility.Add(watcher.IsRelicRewardOpen);

        watcher.ProcessLine("    \"descText\" : \"Neo Fissure\",");
        watcher.ProcessLine("25950.018 Sys [Info]: Created /Lotus/Interface/ProjectionRewardChoice.swf");
        Assert.Equal(["FissureStarted", "RelicRewardPreparing"], detections);
        Assert.False(watcher.IsRelicRewardOpen);

        foreach (string player in new[] { "one", "two", "two", "three", "four" })
            watcher.ProcessLine($"25950.582 Sys [Info]: VoidProjections: Client got reward info from {player}");
        watcher.ProcessLine("25950.582 Sys [Info]: VoidProjections: Client has reward info for all players now");
        watcher.ProcessLine("25950.584 Script [Info]: ProjectionsCountdown.lua: Relic timer closed");
        watcher.ProcessLine("25950.584 Script [Info]: ProjectionRewardChoice.lua: Got rewards");
        watcher.ProcessLine("25950.584 Script [Info]: ProjectionRewardChoice.lua: Got rewards");
        Assert.Equal(4, watcher.RelicRewardCount);
        Assert.Equal([true], visibility);

        watcher.ProcessLine("25965.588 Script [Info]: ProjectionRewardChoice.lua: Selection countdown done");
        Assert.Equal([true, false], visibility);
        watcher.ProcessLine("25966.018 Sys [Info]: Created /Lotus/Interface/ProjectionRewardChoice.swf");
        Assert.Equal(0, watcher.RelicRewardCount);
    }

    [Fact]
    public void Resurgence_UsesOnlyActiveLimitedTimeRelicsAndTheOfficialExpiry()
    {
        using var data = System.Text.Json.JsonDocument.Parse("""
            {"PrimeVaultTraders":[{"Activation":{"$date":{"$numberLong":"1000"}},"Expiry":{"$date":{"$numberLong":"9000"}},
            "Manifest":[{"ItemType":"/Lotus/StoreItems/Types/Game/Projections/T4Sample","RegularPrice":1},{"ItemType":"/Lotus/Packages/DualPack"}],
            "EvergreenManifest":[{"ItemType":"/Lotus/StoreItems/Types/Game/Projections/T1Permanent"}]}]}
            """);
        var start = DateTimeOffset.FromUnixTimeMilliseconds(1000).UtcDateTime;
        var end = DateTimeOffset.FromUnixTimeMilliseconds(9000).UtcDateTime;
        Assert.Null(ResurgenceRotation.Read(data.RootElement, start.AddTicks(-1)));
        var active = ResurgenceRotation.Read(data.RootElement, start)!;
        Assert.Equal(end, active.ExpiryUtc);
        Assert.Equal(new ResurgenceOffer("T4Sample", 1), Assert.Single(active.Offers));
        Assert.Null(ResurgenceRotation.Read(data.RootElement, end));
    }

    [Fact]
    public void DefaultSettings_UsesUpdatedGlobalHotkeysAndRelicSwitch()
    {
        var def = AppSettings.CreateDefault();
        Assert.Equal("Ctrl+Alt+Q", def.ScreenOcrHotkey);
        Assert.Equal("Ctrl+Alt+G", def.DropSearchHotkey);
        Assert.True(def.EnableRelicAutoOverlay);
    }

    [Theory]
    [InlineData(false, 3)]
    [InlineData(true, 4)]
    public void RivenPreviewUsesValidMaxRankSampleStats(bool strongRoll, int expectedStats)
    {
        var report = new RivenAnalyzerService().CreatePreviewReport(strongRoll);
        Assert.Equal(8, report.DetectedRank);
        Assert.Equal(expectedStats, report.Stats.Count);
        Assert.Empty(report.UnrecognizedLines);
        Assert.NotEqual("待核", report.OverallGrade);
        Assert.All(report.Stats, stat =>
        {
            Assert.True(stat.HasRange);
            Assert.NotEqual("待核", stat.Grade);
            Assert.InRange(Math.Abs(stat.MaxRankValue), Math.Abs(stat.MinRange), Math.Abs(stat.MaxRange));
        });
    }

    [Fact]
    public void RivenOverlaySettings_RestoreScaleAndIndependentPanelPositions()
    {
        var settings = System.Text.Json.JsonSerializer.Deserialize<AppSettings>("{}")!;
        Assert.Equal(100, settings.RivenOverlayScalePercent);
        Assert.Null(settings.RivenSinglePosition);
        settings.RivenOverlayScalePercent = 130;
        settings.RivenSinglePosition = new(0.18, 0.24);
        settings.RivenOldPosition = new(0.08, 0.7);
        settings.RivenNewPosition = new(0.83, 0.32);
        var saved = System.Text.Json.JsonSerializer.Serialize(settings);
        var loaded = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(saved)!;
        Assert.Equal(130, loaded.RivenOverlayScalePercent);
        Assert.Equal(settings.RivenSinglePosition, loaded.RivenSinglePosition);
        Assert.Equal(settings.RivenOldPosition, loaded.RivenOldPosition);
        Assert.Equal(settings.RivenNewPosition, loaded.RivenNewPosition);
    }

    [Fact]
    public void MiniBarWorlds_PreserveLegacyDefaultsAndRespectAnEmptySelection()
    {
        var settings = System.Text.Json.JsonSerializer.Deserialize<AppSettings>("{}")!;
        using var world = new WorldStateService(settings);
        Assert.Contains(world.GetMiniBarCycles(), c => c.Zone == "夜灵平野");
        Assert.Contains(world.GetMiniBarCycles(), c => c.Zone == "双衍王境");
        Assert.DoesNotContain(world.GetMiniBarCycles(), c => c.Zone == "奥布山谷");
        Assert.DoesNotContain(world.GetMiniBarCycles(), c => c.Zone == "魔胎之境");

        settings.MiniBarWorlds.Clear();
        Assert.Empty(world.GetMiniBarCycles());
        var saved = System.Text.Json.JsonSerializer.Serialize(settings);
        Assert.Empty(System.Text.Json.JsonSerializer.Deserialize<AppSettings>(saved)!.MiniBarWorlds);

        foreach (var cycle in world.Cycles)
        {
            settings.MiniBarWorlds.Add(cycle.Zone);
            Assert.Same(cycle, Assert.Single(world.GetMiniBarCycles()));
            settings.MiniBarWorlds.Clear();
        }
    }

    [Fact]
    public void HostAndClientEeLog_DetectsMissionAndWarframeAccurately()
    {
        var settings = AppSettings.CreateDefault();
        var catalog = new WarframeCatalog();
        var watcher = new EeLogWatcherService("non_existent.log");
        var ocr = new LocalOcrService();
        var detector = new WarframeDetector(settings, catalog, watcher, ocr);

        watcher.ProcessLine("21.579 Sys [Info]: Logged in Test-Tenno\uE000");
        watcher.ProcessLine("20.132 Sys [Info]: ===[ Game successfully connected to: /Lotus/Levels/Proc/TheNewWar/PartTwo/TNWDrifterCampMain/BoC8ACA.lp ]===");
        Assert.Equal("Test-Tenno", watcher.PlayerName);
        Assert.Equal(GameScene.Orbiter, watcher.CurrentScene);

        watcher.ProcessLine("364.511 Script [Info]: ThemedSquadOverlay.lua: Mission name: 福尔图娜 (金星)");
        watcher.ProcessLine("364.710 Game [Info]: Test-Tenno - new avatar: TennoAvatar14");
        watcher.ProcessLine("364.740 Game [Info]: TennoAvatar14 - changing anim controller to GarudaAnimController");
        watcher.ProcessLine("364.775 Game [Info]: Server::LoadClient: Context objects:");
        watcher.ProcessLine("364.775 Game [Info]: /Lotus/Powersuits/Operator/ChildOperatorSuitRemaster");
        watcher.ProcessLine("364.775 Game [Info]: /Lotus/Powersuits/Garuda/GarudaPrime");
        watcher.ProcessLine("369.081 Sys [Info]: ===[ Game successfully connected to: /Lotus/Levels/Proc/TheNewWar/PartTwo/PostWarFortuna/DgA.lp ]===");

        Assert.Equal(GameScene.InMission, watcher.CurrentScene);
        Assert.Equal("Garuda", detector.CurrentWarframe?.NameEn);

        watcher.ProcessLine("419.279 Sys [Info]: RegionMgrImpl::SetLevel /Lotus/Levels/Proc/TheNewWar/PartTwo/TNWDrifterCampMain/BoC8ACA.lp");
        watcher.ProcessLine("421.000 Net [Info]: MatchingService::EndSession");
        watcher.ProcessLine("425.104 Sys [Info]: ===[ Game successfully connected to: /Lotus/Levels/Proc/TheNewWar/PartTwo/TNWDrifterCampMain/BoC8ACA.lp ]===");
        Assert.Null(detector.CurrentWarframe);
        watcher.ProcessLine("425.115 Game [Info]: Test-Tenno - new avatar: TennoShipAvatar20");
        watcher.ProcessLine("425.131 Game [Info]: TennoShipAvatar20 - changing anim controller to GarudaAnimController");
        Assert.Equal("Garuda", detector.CurrentWarframe?.NameEn);

        // 验证飞船打开 MOD 台加载强化卡不误触发换甲
        watcher.ProcessLine("887.014 Sys [Info]: Spot-loading /Lotus/Powersuits/Wraith/Abilities/WraithReap.lua (root-type: /Lotus/Powersuits/Wraith/WraithReapAugmentCard)");
        Assert.Equal("Garuda", detector.CurrentWarframe?.NameEn);

        watcher.ProcessLine("910.100 Sys [Info]: Spot-loading /Lotus/Powersuits/Wraith/WraithPassive.lua during batch loading!");
        Assert.Equal("Garuda", detector.CurrentWarframe?.NameEn);
        watcher.ProcessLine("910.200 Sys [Info]: Created /Lotus/Interface/PowerSuitCustomHuds/WraithCustomHud.swf");
        Assert.Equal("Garuda", detector.CurrentWarframe?.NameEn);

        watcher.ProcessLine("211.900 Sys [Info]: RegionMgrImpl::SetLevel /Lotus/Levels/Proc/Corpus/CorpusGasCitySurvival/test.lp");
        watcher.ProcessLine("212.739 Script [Info]: ThemedSquadOverlay.lua: Mission name: Elara (木星) - 钢铁之路");
        watcher.ProcessLine("218.734 Sys [Info]: SyncAutoPopulatedConsumables for mission MT_SURVIVAL with location SolNode100");
        watcher.ProcessLine("222.113 Sys [Info]: Created /Lotus/Interface/PowerSuitCustomHuds/RangerCustomHud.swf");
        watcher.ProcessLine("222.888 Sys [Info]: ===[ Game successfully connected to: /Lotus/Levels/Proc/Corpus/CorpusGasCitySurvival/test.lp ]===");
        Assert.Null(detector.CurrentWarframe);
        watcher.ProcessLine("222.900 Game [Info]: Test-Tenno - new avatar: TennoAvatar22");
        watcher.ProcessLine("222.920 Game [Info]: TennoAvatar22 - changing anim controller to RangerAnimController");

        Assert.Equal("Ivara", detector.CurrentWarframe?.NameEn);
    }

    [Fact]
    public void MiniBarKeepsLastConfirmedWarframeThroughMissionAndReturnLoading()
    {
        using var watcher = new EeLogWatcherService("nonexistent.log");
        Assert.Equal("待机", watcher.FormatMiniBarScene());

        watcher.ProcessLine("Sys [Info]: Logged in Local");
        watcher.ProcessLine("Sys [Info]: ===[ Game successfully connected to: /Lotus/Levels/Orbiter/Test.lp ]===");
        Assert.Equal("飞船", watcher.FormatMiniBarScene());

        watcher.ProcessLine("Game [Info]: Local - new avatar: TennoShipAvatar14");
        watcher.ProcessLine("Game [Info]: TennoShipAvatar14 - changing anim controller to GarudaAnimController");
        Assert.Equal("Garuda (飞船)", watcher.FormatMiniBarScene());

        watcher.ProcessLine("Sys [Info]: RegionMgrImpl::SetLevel /Lotus/Levels/Proc/Test.lp");
        watcher.ProcessLine("Script [Info]: ThemedSquadOverlay.lua: Mission name: Elara (木星)");
        watcher.ProcessLine("Sys [Info]: ===[ Game successfully connected to: /Lotus/Levels/Proc/Test.lp ]===");
        watcher.ProcessLine("Game [Info]: Remote - new avatar: TennoAvatar21");
        watcher.ProcessLine("Game [Info]: TennoAvatar21 - changing anim controller to WraithAnimController");
        Assert.Null(watcher.ConfirmedWarframeFamily);
        Assert.Equal("Garuda · Elara (木星)", watcher.FormatMiniBarScene());

        watcher.ProcessLine("Game [Info]: Local - new avatar: TennoAvatar22");
        watcher.ProcessLine("Game [Info]: TennoAvatar22 - changing anim controller to RangerAnimController");
        Assert.Equal("Ivara · Elara (木星)", watcher.FormatMiniBarScene());

        watcher.ProcessLine("Net [Info]: MatchingService::EndSession");
        watcher.ProcessLine("Sys [Info]: RegionMgrImpl::SetLevel /Lotus/Levels/Orbiter/Test.lp");
        watcher.ProcessLine("Sys [Info]: ===[ Game successfully connected to: /Lotus/Levels/Orbiter/Test.lp ]===");
        Assert.Null(watcher.ConfirmedWarframeFamily);
        Assert.Equal("Ivara (飞船)", watcher.FormatMiniBarScene());

        watcher.ProcessLine("Sys [Info]: Main Shutdown Complete");
        Assert.Equal("待机", watcher.FormatMiniBarScene());
    }

    [Fact]
    public void MixedContextAndCustomHud_DoNotConfirmWarframeWithoutLocalActor()
    {
        var settings = AppSettings.CreateDefault();
        var catalog = new WarframeCatalog();
        using var watcher = new EeLogWatcherService("nonexistent.log");
        var detector = new WarframeDetector(settings, catalog, watcher, new LocalOcrService());

        watcher.ProcessLine("Game [Info]: Server::LoadClient: Context objects:");
        watcher.ProcessLine("Game [Info]: /Lotus/Powersuits/DemonFrame/DemonFrame");
        watcher.ProcessLine("Game [Info]: /Lotus/Powersuits/Wraith/WraithReapAugmentCard");
        // 实测多人的清单中，自己的战甲可以排在第 140 项以后。
        for (int i = 0; i < 150; i++)
            watcher.ProcessLine("Game [Info]: /Lotus/Types/Items/Ships/NoraShip");
        watcher.ProcessLine("Game [Info]: /Lotus/Powersuits/PaxDuviricus/PaxDuviricus");
        watcher.ProcessLine("Sys [Info]: ===[ Game successfully connected to: /Lotus/Levels/Proc/Test.lp ]===");
        Assert.Null(detector.CurrentWarframe);
        watcher.ProcessLine("Sys [Info]: Created /Lotus/Interface/PowerSuitCustomHuds/KullervoCustomHud.swf");
        Assert.Null(detector.CurrentWarframe);
        Assert.Contains(detector.GetDiagnosticsSnapshot(), line => line.Contains("Kullervo"));
        Assert.DoesNotContain(detector.GetDiagnosticsSnapshot(), line => line.Contains("Uriel") || line.Contains("Sevagoth"));

        watcher.ProcessLine("Game [Info]: Server::LoadClient: Context objects:");
        watcher.ProcessLine("Game [Info]: /Lotus/Powersuits/DemonFrame/DemonFrame");
        watcher.ProcessLine("Net [Info]: remote client connected");
        watcher.ProcessLine("Sys [Info]: ===[ Game successfully connected to: /Lotus/Levels/Proc/Test.lp ]===");
        Assert.Null(detector.CurrentWarframeLabel);
    }

    [Fact]
    public void OwnedWarframeFamilyIgnoresPrimeResourcesAndConflictingHud()
    {
        var settings = AppSettings.CreateDefault();
        using var watcher = new EeLogWatcherService("nonexistent.log");
        var detector = new WarframeDetector(settings, new WarframeCatalog(), watcher, new LocalOcrService());
        watcher.ProcessLine("Sys [Info]: Logged in Local");
        watcher.ProcessLine("Game [Info]: Local - new avatar: TennoAvatar14");
        watcher.ProcessLine("Game [Info]: TennoAvatar14 - changing anim controller to GarudaAnimController");
        watcher.ProcessLine("Game [Info]: Server::LoadClient: Context objects:");
        watcher.ProcessLine("Game [Info]: /Lotus/Powersuits/Garuda/GarudaPrime");
        watcher.ProcessLine("Game [Info]: /Lotus/Powersuits/Volt/ShockAugmentCard");
        watcher.ProcessLine("Sys [Info]: ===[ Game successfully connected to: /Lotus/Levels/Proc/Test.lp ]===");
        watcher.ProcessLine("Sys [Info]: Created /Lotus/Interface/PowerSuitCustomHuds/GarudaCustomHud.swf");
        Assert.Equal("Garuda", detector.CurrentWarframeLabel);
        watcher.ProcessLine("Sys [Info]: Created /Lotus/Interface/PowerSuitCustomHuds/WraithCustomHud.swf");
        Assert.Equal("Garuda", detector.CurrentWarframeLabel);
        Assert.DoesNotContain(detector.GetDiagnosticsSnapshot(), line => line.Contains("Volt") || line.Contains("Sevagoth"));
    }

    [Fact]
    public void WarframeFamilyNormalizesVersionsForDisplay()
    {
        var settings = AppSettings.CreateDefault();
        var catalog = new WarframeCatalog();
        using var watcher = new EeLogWatcherService("nonexistent.log", catalog);
        var detector = new WarframeDetector(settings, catalog, watcher, new LocalOcrService());

        var garudaPrime = catalog.ResolveByDisplayOrCode("Garuda Prime")!;
        Assert.Equal("Garuda", catalog.ResolveControllerFamily(garudaPrime.FolderCode)?.NameEn);
        watcher.ProcessLine("Sys [Info]: Logged in Local");
        watcher.ProcessLine("Game [Info]: Local - new avatar: TennoAvatar14");
        watcher.ProcessLine("Game [Info]: TennoAvatar14 - changing anim controller to GarudaAnimController");
        Assert.Equal("Garuda", detector.CurrentWarframeLabel);
        Assert.True(catalog.MatchesBinding(detector.CurrentWarframe!, ["Garuda Prime"]));
        Assert.True(catalog.MatchesBinding(detector.CurrentWarframe!, ["GarudaPrime"]));
        Assert.False(catalog.MatchesBinding(detector.CurrentWarframe!, ["Sevagoth Prime"]));

        var umbra = catalog.ResolveByDisplayOrCode("Excalibur Umbra")!;
        Assert.Equal("Excalibur", catalog.ResolveControllerFamily(umbra.FolderCode)?.NameEn);
        watcher.ProcessLine("Game [Info]: TennoAvatar14 - changing anim controller to ArthurAnimController");
        Assert.Equal("Excalibur", detector.CurrentWarframeLabel);
        Assert.True(catalog.MatchesBinding(detector.CurrentWarframe!, ["Excalibur Umbra"]));
    }

    [Fact]
    public void WorldState_UsesOfficialSimplifiedChinese_StripsFaction_AndExcludesRelaySyndicates()
    {
        var settings = AppSettings.CreateDefault();
        settings.FissureWatch.WatchedModes = new List<string> { "钢铁" };
        settings.FissureWatch.WatchedTiers = new List<string> { "前纪" };
        settings.FissureWatch.WatchedMissionTypes = new List<string> { "歼灭" };

        using var ws = new WorldStateService(settings);
        long futureMs = DateTimeOffset.UtcNow.AddMinutes(35).ToUnixTimeMilliseconds();
        string sampleWorldState = $$"""
        {
          "ActiveMissions": [
            {
              "_id": { "$oid": "6b0fc6de820961fa07074d01" },
              "Node": "SolNode100",
              "MissionType": "MT_EXTERMINATION",
              "Modifier": "VoidT2",
              "Hard": true,
              "Expiry": { "$date": { "$numberLong": "{{futureMs}}" } }
            }
          ],
          "SyndicateMissions": [
            {
              "Tag": "CephalonSudaSyndicate",
              "Expiry": { "$date": { "$numberLong": "{{futureMs}}" } },
              "Nodes": ["SolNode1"]
            },
            {
              "Tag": "CetusSyndicate",
              "Expiry": { "$date": { "$numberLong": "{{futureMs}}" } },
              "Jobs": [
                {
                  "jobType": "/Lotus/Types/Gameplay/Eidolon/Jobs/AssassinateBountyAss",
                  "minEnemyLevel": 20,
                  "maxEnemyLevel": 40
                }
              ]
            }
          ]
        }
        """;

        ws.ParseOfficialWorldState(sampleWorldState);

        // 1. 验证双衍王境心情严格属于国际服简中五心情
        var duviri = ws.Cycles.First(c => c.Zone == "双衍王境");
        string[] validMoods = { "喜悦", "愤怒", "嫉妒", "悲伤", "恐惧" };
        Assert.Contains(validMoods, m => duviri.StateLabel.Contains(m));

        // 2. 验证裂隙格式不含派系、星球为国际服简中“木星”、且点选标签命中置顶
        Assert.Single(ws.Fissures);
        var f = ws.Fissures[0];
        Assert.True(f.IsWatchedHighlight);
        Assert.Contains("Elara - 木星", f.DisplayLine);
        Assert.DoesNotContain("Corpus", f.DisplayLine);
        Assert.DoesNotContain("Grineer", f.DisplayLine);

        // 3. 验证中枢苏达常规集团任务被彻底排除，仅保留夜灵平野赏金
        Assert.Single(ws.Bounties);
        Assert.Contains("夜灵平野", ws.Bounties[0].RegionZh);
    }

    [Fact]
    public void FissureOptionsUseParsedNamesAndKeepLegacySelectionsRemovable()
    {
        var settings = AppSettings.CreateDefault();
        var watch = settings.FissureWatch;
        watch.WatchedMissionTypes = ["虚空级联"];
        watch.ExtraCustomTypes = "间谍、旧类型、虚空覆涌";
        using var world = new WorldStateService(settings);
        world.Fissures.Add(new FissureItem { MissionTypeZh = "新轮换类型" });
        var choices = world.FissureMissionOptions(watch).ToArray();
        Assert.Single(choices, type => type == "虚空覆涌");
        Assert.DoesNotContain("虚空级联", choices);
        Assert.Contains("新轮换类型", choices);
        Assert.Contains("旧类型", choices);
        Assert.Contains("护送", choices);
        Assert.Contains("前哨战", choices);
        Assert.Contains("爆发", choices);
        Assert.True(WorldStateService.WatchesFissureMission(watch, "间谍"));
        WorldStateService.ToggleFissureMission(watch, "旧类型");
        Assert.DoesNotContain("旧类型", world.FissureMissionOptions(watch));
        Assert.True(WorldStateService.WatchesFissureMission(watch, "虚空覆涌"));
    }

    [Fact]
    public void FissureNotificationsRequireAllSelectionsAndOnlyReportNewMatchingMissions()
    {
        var settings = AppSettings.CreateDefault();
        var watch = settings.FissureWatch;
        watch.WatchedModes.Clear();
        watch.WatchedTiers.Clear();
        watch.WatchedMissionTypes.Clear();
        var notices = new List<string>();
        using var world = new WorldStateService(settings);
        world.WatchedFissureSpawned += item => notices.Add(item.Id);
        long expiry = DateTimeOffset.UtcNow.AddMinutes(35).ToUnixTimeMilliseconds();
        string Fissure(string id, string mode = "true", string tier = "VoidT2", string mission = "MT_DEFENSE") =>
            $$"""{"_id":{"$oid":"{{id}}"},"Node":"SolNode100","MissionType":"{{mission}}","Modifier":"{{tier}}","Hard":{{mode}},"Expiry":{"$date":{"$numberLong":"{{expiry}}"} } }""";
        void Update(params string[] fissures) =>
            world.ParseOfficialWorldState("{\"ActiveMissions\":[" + string.Join(",", fissures) + "]}");

        Update(Fissure("existing"));
        Update(Fissure("existing"), Fissure("while-disabled"));
        Assert.Empty(notices);
        Assert.All(world.Fissures, item => Assert.False(item.IsWatchedHighlight));

        watch.WatchedModes.Add("钢铁");
        watch.WatchedTiers.Add("前纪");
        watch.ExtraCustomTypes = "防御、虚空级联";
        Update(Fissure("existing"), Fissure("while-disabled"), Fissure("new"),
            Fissure("normal", mode: "false"), Fissure("other-tier", tier: "VoidT1"),
            Fissure("mobile-defense", mission: "MT_MOBILE_DEFENSE"),
            Fissure("cascade", mission: "MT_VOID_CASCADE"));
        Assert.Equal(new[] { "new", "cascade" }, notices);
        Assert.False(world.Fissures.Single(item => item.Id == "mobile-defense").IsWatchedHighlight);

        watch.WatchedTiers.Clear();
        world.ReapplyFilterLocally();
        Assert.All(world.Fissures, item => Assert.False(item.IsWatchedHighlight));
        Update(Fissure("disabled-again"));
        Assert.Equal(2, notices.Count);

        watch.WatchedMissionTypes.Add("虚空级联");
        WorldStateService.ToggleFissureMission(watch, "虚空覆涌");
        Assert.False(WorldStateService.WatchesFissureMission(watch, "虚空级联"));
        Assert.Equal("防御", watch.ExtraCustomTypes);
        WorldStateService.ToggleFissureMission(watch, "防御");
        Assert.False(WorldStateService.WatchesFissureMission(watch, "防御"));
        WorldStateService.ToggleFissureMission(watch, "防御");
        Assert.True(WorldStateService.WatchesFissureMission(watch, "防御"));
        Assert.False(WorldStateService.WatchesFissureMission(watch, "移动防御"));
    }

    [Fact]
    public void CodexLinks_ResolveThroughSummonRecipeAndHarvest()
    {
        var codex = new DropCodexService();
        var mod = codex.Search("成长之力").First();
        var specter = codex.FindExact(mod.Sources.First(s => s.Where == "无赖魅影").Target)!;
        var potion = codex.FindExact(specter.Sources.First(s => s.Kind == "召唤").Target)!;
        Assert.Equal("夜幕药剂", potion.NameZh);
        var ingredient = potion.Sources.Single(s => s.Where == "月光龙百合");
        Assert.Equal("×6", ingredient.Detail);
        var plant = codex.FindExact(ingredient.Target)!;
        Assert.Contains(plant.Sources, s => s.Where.Contains("森林夜间"));
        Assert.Contains(plant.Sources, s => codex.FindExact(s.Target)?.NameEn == "Earth / Mantle");
        Assert.Contains(codex.Entries, e => e.Sources.Count > 25);
        foreach (var source in codex.Entries.SelectMany(e => e.Sources).Where(s => s.Target != null))
        {
            Assert.NotNull(codex.FindExact(source.Target));
            Assert.Contains(source.LinkText ?? source.Where, source.Where);
        }
    }

    [Fact]
    public void DropCodex_FindsMagmaChamberFromPyrCaptainInVeilProxima()
    {
        var market = new MarketService();
        var codex = new DropCodexService(loadSynchronously: true, market: market);
        Assert.True(codex.Entries.Count > 2000);

        var hits = codex.Search("熔岩弹膛", category: "MOD");
        Assert.NotEmpty(hits);
        var mc = hits[0];
        Assert.Equal("熔岩弹膛", mc.NameZh);
        Assert.Equal("MOD", mc.Category);
        Assert.Contains(mc.Sources, s => s.Where.Contains("Pyr 舰长") && s.Where.Contains("弗雷莎") && s.Detail.Contains("20"));

        Assert.NotEmpty(codex.Search("", maxResults: 10, category: "赋能"));
        Assert.NotEmpty(codex.Search("", maxResults: 10, category: "虚空遗物"));
        Assert.NotEmpty(codex.Search("", maxResults: 10, category: "星图与敌人"));
    }

    [Fact]
    public void AccountMastery_ParsesUserGidFileAndDistinguishes30Vs40Cap()
    {
        if (!File.Exists(AppPaths.DefaultGidProfileFile)) return;

        var settings = AppSettings.CreateDefault();
        var mastery = new AccountMasteryService(settings);

        Assert.Matches("^[0-9a-fA-F]{24}$", mastery.AccountGid);
        Assert.False(string.IsNullOrWhiteSpace(mastery.DisplayName));
        Assert.True(mastery.TotalMasteredCount > 250, $"Expected >250 mastered items, got {mastery.TotalMasteredCount}");

        // Garuda Prime 与 Sevagoth Prime 已满级精通
        Assert.True(mastery.IsEquipmentMasteredForPart("Garuda Prime Systems Blueprint"));
        Assert.True(mastery.IsEquipmentMasteredForPart("Sevagoth Prime Chassis Blueprint"));

        // CodaHema 在玩家GID.txt 中为 450,000 XP (30级)，但双尾武器上限为 40级 -> 应判定为升级中而非满级！
        var codaProg = mastery.QueryProgress("全部", "Coda Hema", "全部")
                              .Concat(mastery.QueryProgress("全部", "双尾", "全部"))
                              .FirstOrDefault(x => x.Item.UniqueName.EndsWith("CodaHema"));
        if (codaProg != null)
        {
            Assert.Equal(40, codaProg.Item.MaxRank);
            Assert.Equal(30, codaProg.CurrentRank);
            Assert.False(codaProg.IsMastered);
        }
    }

    [Fact]
    public void HudGradientDescriptor_IsInvariantToUiThemeColorTint()
    {
        using var cyanIcon = new Bitmap(18, 18);
        using var goldIcon = new Bitmap(18, 18);
        using (var g1 = Graphics.FromImage(cyanIcon))
        using (var g2 = Graphics.FromImage(goldIcon))
        {
            g1.Clear(Color.FromArgb(12, 18, 28));
            g2.Clear(Color.FromArgb(25, 20, 10));
            using var p1 = new Pen(Color.FromArgb(56, 189, 248), 2f);
            using var p2 = new Pen(Color.FromArgb(245, 190, 70), 2f);
            g1.DrawEllipse(p1, 3, 3, 11, 11);
            g2.DrawEllipse(p2, 3, 3, 11, 11);
        }

        float sim = WarframeDetector.CosineSimilarity(
            WarframeDetector.ComputeGradientDescriptor(cyanIcon),
            WarframeDetector.ComputeGradientDescriptor(goldIcon));
        Assert.True(sim > 0.95f);
    }

    [Fact]
    public void RivenImport_RecoversSignedZoomFromTheSameCardRow()
    {
        var analyzer = new RivenAnalyzerService();
        var row = new OcrLineItem { Text = "巧 0 ． 5 ％ 变焦", Bounds = new Rectangle(115, 418, 150, 25) };
        var same = new OcrLineItem { Text = "-50.5%", Bounds = new Rectangle(114, 418, 86, 24) };
        var other = new OcrLineItem { Text = "+100.8%", Bounds = new Rectangle(61, 387, 112, 24) };
        var repaired = RivenAnalyzerService.ReadBilingualStatLine(row, new[] { other, same });
        var report = analyzer.AnalyzeRivenLines(new[] { "信条 · 典客 Cali-", "critatox", "+ 174 ． 4 ％ 暴击几率",
            "+ 108 ， 6 ％ 毒气伤害", "+ 100 ． 8 ％ ． 毒素伤害", repaired });
        Assert.NotNull(report);
        Assert.Equal("tenet_envoy", report!.Weapon.Slug);
        Assert.Equal(new[] { 174.4, 108.6, 100.8, -50.5 }, report.Stats.Select(x => x.RawValue));
        Assert.Equal("zoom", report.Stats[3].AttrSlug);
        Assert.True(report.Stats[3].IsCurse);
        Assert.Equal(RivenAnalyzerService.NormalizeCardLine(row.Text),
            RivenAnalyzerService.ReadBilingualStatLine(row, new[] { other }));
        var legacy = new OcrLineItem { Text = "· 42 · 1 ％ 变隹", Bounds = row.Bounds };
        same.Text = "--42.10/0";
        Assert.Equal("-42.1% 变焦", RivenAnalyzerService.ReadBilingualStatLine(legacy, new[] { same }));
        same.Text = "-58.1%";
        Assert.Equal(RivenAnalyzerService.NormalizeCardLine(row.Text),
            RivenAnalyzerService.ReadBilingualStatLine(row, new[] { same }));
    }

    [Fact]
    public void RivenSingleRerollVerifiesFactionMultiplierAgainstTheSameRowAndWeaponLabel()
    {
        var analyzer = new RivenAnalyzerService();
        var row = new OcrLineItem { Text = "xl ， 52 对 Corpus 的伤害", Bounds = new Rectangle(10, 90, 220, 22) };
        var same = new OcrLineItem { Text = "x1.52 Corpus", Bounds = row.Bounds };
        var wrongFaction = new OcrLineItem { Text = "x1.52 Grineer", Bounds = row.Bounds };
        var wrongValue = new OcrLineItem { Text = "x1.42 Corpus", Bounds = row.Bounds };
        var differentRow = new OcrLineItem { Text = "x1.52 Corpus", Bounds = new Rectangle(10, 120, 220, 22) };
        var repaired = RivenAnalyzerService.ReadBilingualStatLine(row, new[] { same, differentRow, wrongFaction, wrongValue });
        var weapon = analyzer.FindExactWeaponLabel(["适用于", "苏普拉"]);
        Assert.NotNull(weapon);
        var report = analyzer.AnalyzeRivenLines([repaired, "+106% 冰冻伤害"], weapon)!;
        Assert.True(RivenAnalyzerService.IsConfidentCard(report));
        Assert.Equal("supra", report.Weapon.Slug);
        Assert.Equal(52, report.Stats.Single(s => s.AttrSlug == "damage_vs_corpus").RawValue);
        Assert.Equal(RivenAnalyzerService.NormalizeCardLine(row.Text),
            RivenAnalyzerService.ReadBilingualStatLine(row, new[] { differentRow, wrongFaction, wrongValue }));
        Assert.Null(analyzer.FindExactWeaponLabel(["苏普"]));
    }

    [Fact]
    public void RivenComparisonReadsDimFactionAndArabicOcrDecimalWithoutGuessingAnUnknownFaction()
    {
        var analyzer = new RivenAnalyzerService();
        var faded = new OcrLineItem { Text = "× L38 对 Grineer 的伤害", Bounds = new Rectangle(12, 86, 214, 22) };
        var corroborating = new OcrLineItem { Text = "Grin eer", Bounds = new Rectangle(70, 87, 99, 20) };
        var oldFaction = RivenAnalyzerService.ReadBilingualStatLine(faded, [corroborating]);
        var oldCard = analyzer.AnalyzeRivenLines(["龙之侍刃 Pura-visicon", "x1.42 对 Infested 的伤害",
            oldFaction, "+147 ، 1 ％ 近战伤害"])!;
        Assert.Equal(new[] { 42.0, 38.0, 147.1 }, oldCard.Stats.Select(stat => stat.RawValue));
        Assert.Equal("damage_vs_grineer", oldCard.Stats[1].AttrSlug);
        Assert.Empty(oldCard.UnrecognizedLines);
        Assert.NotEqual("待核", oldCard.OverallGrade);

        var badCard = analyzer.AnalyzeRivenLines(["龙之侍刃 Toxi-puratio", "x1.43 对 Infe 的伤害",
            "+88.2% 毒素伤害", "+82.9% 电击伤害"])!;
        Assert.Equal(2, badCard.Stats.Count);
        Assert.Single(badCard.UnrecognizedLines);
    }

    [Fact]
    public void RivenParserRecognizesTonkorStatusChanceWhenOcrDropsOneCharacter()
    {
        var analyzer = new RivenAnalyzerService();
        var report = analyzer.AnalyzeRivenLines(["征服榴炮 Ampidex", "+132% 触发率", "+73.9% 弹药最大值", "-89% 伤害"]);
        Assert.True(RivenAnalyzerService.IsConfidentCard(report));
        Assert.Equal("tonkor", report!.Weapon.Slug);
        Assert.Equal(new[] { 132d, 73.9, -89 }, report.Stats.Select(s => s.RawValue));
        Assert.Equal("status_chance", report.Stats[0].AttrSlug);
        Assert.True(report.Stats[2].IsCurse);
    }

    [Fact]
    public void RivenAnalyzer_ComputesAccurateOfflinePercentileAndGrades()
    {
        var riven = new RivenAnalyzerService();
        var torid = riven.SearchWeapons("托里德", 1).FirstOrDefault() ?? riven.SearchWeapons("Torid", 1).First();

        double disp = torid.Disposition;
        double critMax = Math.Round(150.0 * disp * 1.2375 * 1.095, 1);
        double multiMax = Math.Round(90.0 * disp * 1.2375 * 1.090, 1);
        double curseMild = -Math.Round(59.99 * disp * 0.495 * 0.91, 1);

        var report = riven.AnalyzeRivenLines(new[]
        {
            torid.NameZh,
            $"+{critMax}% 暴击几率",
            $"+{multiMax}% 多重射击",
            $"{curseMild}% 变焦"
        });

        Assert.NotNull(report);
        Assert.True(report!.AverageQuality >= 90.0);
    }

    [Theory]
    [InlineData("+203.1% 伤害", "+109.7% 多重射击", "+99.9% 毒素伤害", null, true, "待核")]
    [InlineData("+203.1% 伤害", "+109.7% 多重射击", "+99.9% 毒素伤害", "-50.5% 变焦", false, "A")]
    [InlineData("+150.0% 伤害", "+80.0% 多重射击", "+82.0% 毒素伤害", null, false, "B")]
    [InlineData("+230.0% 伤害", "+109.7% 多重射击", "+99.9% 毒素伤害", null, false, "待核")]
    public void RivenAnalyzer_ReportsMissingVerglasNegativeOnlyWhenThePositiveRangesSupportIt(
        string damage, string multishot, string toxin, string? negative, bool missingNegative, string grade)
    {
        var riven = new RivenAnalyzerService();
        var lines = new List<string> { "冰凇", damage, multishot, toxin };
        if (negative != null) lines.Add(negative);

        var report = riven.AnalyzeRivenLines(lines)!;

        Assert.Equal("verglas", report.Weapon.Slug);
        Assert.Equal(8, report.DetectedRank);
        Assert.Equal(negative == null ? 3 : 4, report.Stats.Count);
        Assert.Equal(missingNegative, report.LikelyMissingNegative);
        Assert.Equal(grade, report.OverallGrade);
    }

    [Fact]
    public void RivenAnalyzer_CoversAllAttributesAcrossAllWeaponTypesAndGradesShotgunZoom()
    {
        var riven = new RivenAnalyzerService();
        Assert.NotEmpty(riven.Attributes);

        string[] allTypes = ["rifle", "shotgun", "pistol", "kitgun", "melee", "zaw", "archgun"];
        foreach (var attr in riven.Attributes)
        {
            var types = attr.ExclusiveTo.Length > 0 ? attr.ExclusiveTo : allTypes;
            foreach (var rivenType in types)
            {
                double baseVal = RivenAnalyzerService.LookupBaseStat(rivenType, attr.Slug);
                Assert.True(baseVal > 0, $"Missing base stat for {rivenType}/{attr.Slug} ({attr.NameZh})");
            }
        }

        var report = riven.AnalyzeRivenLines(["弧电离子枪", "+84.9% 触发几率", "+2.4 穿透", "+35.8% 变焦"])!;
        Assert.Equal("arca_plasmor", report.Weapon.Slug);
        Assert.Equal(8, report.DetectedRank);
        Assert.All(report.Stats, s => Assert.NotEqual("待核", s.Grade));
        Assert.NotEqual("待核", report.OverallGrade);
        Assert.Equal("+2.4", RivenAnalyzerService.FormatStatValue("punch_through", 2.4));
        Assert.Equal("+8.1秒", RivenAnalyzerService.FormatStatValue("combo_duration", 8.1));
        Assert.Equal("×1.45", RivenAnalyzerService.FormatStatValue("damage_to_orokin", 45.0));

        var glaiveReport = riven.AnalyzeRivenLines(["战刃", "+165% 暴击几率", "+82% 暴击伤害", "+22 初始连击"])!;
        var glaiveRecs = RivenAnalyzerService.GetRecommendedRolls(glaiveReport);
        Assert.Contains("critical_chance", glaiveRecs.MandatorySlugs);
        Assert.Contains(glaiveRecs.Optional, o => o.NameZh.Contains("初始连击") && o.Matched);
    }

    [Fact]
    public void DropCodex_CoversAllMasteryEquipment_SyndicateAugments_AndVaultedRelics()
    {
        var codex = new DropCodexService(loadSynchronously: true);
        Assert.True(codex.Entries.Count >= 5200);

        // 1. 之前缺失的信条/赤毒/终幕对手武器、集团武器、道场/签到武器现已 100% 收录
        Assert.NotEmpty(codex.Search("信条·弧电离子枪"));
        Assert.NotEmpty(codex.Search("终幕·低音爆囊"));
        Assert.NotEmpty(codex.Search("保障·潘塔"));
        Assert.NotEmpty(codex.Search("太始弓"));

        // 2. 集团战甲强化 MOD 与历史入库遗物可精确查到兑换集团与内含奖励
        var augment = codex.Search("削弱连接").FirstOrDefault() ?? codex.FindExact("Abating Link");
        Assert.NotNull(augment);
        Assert.Contains(augment!.Sources, s => s.Kind == "集团声望兑换");

        var relic = codex.FindExact("Lith A1 Relic");
        Assert.NotNull(relic);
        Assert.Contains(relic!.Sources, s => s.Kind == "内含奖励");
    }

    [Fact]
    public void RivenFusedRecommendations_DistinguishesDevouringAttrition_Glaive_AndFiltersOutlierToyPrices()
    {
        var riven = new RivenAnalyzerService();
        Assert.True(RivenAnalyzerService.WeaponProfiles.Value.Count >= 400);

        // 1. 灵化生机武器（灵神 Phenmor）：推荐 -暴击几率 作为极品负面，且不把暴击几率列为必选正面
        var phenmor = riven.SearchWeapons("灵神", 1).FirstOrDefault() ?? riven.SearchWeapons("Phenmor", 1).First();
        var phenmorRep = riven.AnalyzeRivenLines([phenmor.NameZh, "+120% 多重射击", "+180% 伤害", "-65% 暴击几率"])!;
        var phenmorRecs = RivenAnalyzerService.GetRecommendedRolls(phenmorRep);
        Assert.Contains(phenmorRecs.BestNegatives, n => n.NameZh.Contains("暴击几率") && n.Matched);
        Assert.DoesNotContain(phenmorRecs.Mandatory, m => m.NameZh == "暴击几率");

        // 2. 投掷回旋刃（战刃 Glaive）：包含初始连击与 -攻击范围（投掷爆炸无伤）
        var glaive = riven.SearchWeapons("战刃", 5).First(w => w.Slug == "glaive");
        var glaiveRep = riven.AnalyzeRivenLines([glaive.NameZh, "+180% 暴击几率", "+95% 暴击伤害", "-1.1 攻击范围"])!;
        var glaiveRecs = RivenAnalyzerService.GetRecommendedRolls(glaiveRep);
        Assert.Contains(glaiveRecs.Optional, o => o.NameZh.Contains("初始连击"));
        Assert.Contains(glaiveRecs.BestNegatives, n => n.NameZh.Contains("攻击范围") && n.Matched);

        // 3. IQR 抗离群值测试：恶意挂 99999p 的玩具垃圾词条（弹药最大值）绝不会被采信为热门词条
        var mockListings = new List<RivenAuctionListing>();
        for (int i = 0; i < 14; i++)
        {
            mockListings.Add(new RivenAuctionListing
            {
                BuyoutPrice = 150 + i * 25,
                ParsedAttrs = [new("multishot", "+100% 多重射击", true, "+100"), new("toxin_damage", "+90% 毒素伤害", true, "+90")]
            });
        }
        // 混入 2 单刻意挂天价 88888p 的玩具垃圾词条
        for (int i = 0; i < 2; i++)
        {
            mockListings.Add(new RivenAuctionListing
            {
                BuyoutPrice = 88888,
                ParsedAttrs = [new("ammo_maximum", "+90% 弹药最大值", true, "+90"), new("magazine_capacity", "+50% 弹匣容量", true, "+50")]
            });
        }
        var hot = RivenAnalyzerService.ExtractAntiOutlierMarketHotStats(mockListings);
        Assert.Contains("toxin_damage", hot);
        Assert.DoesNotContain("ammo_maximum", hot);
        Assert.DoesNotContain("magazine_capacity", hot);
    }
}

using System.IO;
using System.Text;
using System.Text.Json;
using WfToolbox.App.Models;
using WfToolbox.App.Services;
using Xunit;

namespace WfToolbox.Tests;

public class LocalInventoryAndWhisperTests
{
    [Fact]
    public void AlecaDetectionRequiresInstalledExtensionEvenWithOldCache()
    {
        var temp = Directory.CreateTempSubdirectory();
        try
        {
            var root = temp.FullName;
            File.WriteAllText(Path.Combine(root, "lastData.dat"), "old");
            Assert.False(AlecaClient.HasExtension(root));
            var version = Directory.CreateDirectory(Path.Combine(root, "Overwolf", "Extensions",
                "afmcagbpgggkpdkokjhjkllpegnadmkignlonpjm", "3.0.7"));
            Assert.False(AlecaClient.HasExtension(root));
            var manifest = Path.Combine(version.FullName, "manifest.json");
            File.WriteAllText(manifest, "{}");
            Assert.True(AlecaClient.HasExtension(root));
            File.Delete(manifest);
            Assert.False(AlecaClient.HasExtension(root));
        }
        finally { temp.Delete(true); }
    }

    [Fact]
    public void GeneralChimeIsSynthesizedAndDistinctFromPrivateWhisper()
    {
        byte[] notice = WhisperAlertService.BuildChimeWav(523.25,392.0);
        byte[] whisper = WhisperAlertService.BuildTwoToneChimeWav();
        Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(notice,0,4));
        Assert.Equal("WAVE", System.Text.Encoding.ASCII.GetString(notice,8,4));
        Assert.NotEqual(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(whisper)),
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(notice)));
    }

    [Fact]
    public void RelicSourceRowsKeepEveryNodeAndUseExchangeForResurgence()
    {
        var market = new MarketService();
        var codex = new DropCodexService();
        var relic = market.Relics.Single(r => r.FullNameEn == "Neo V9");
        var nodes = RelicNodeRow.ForRelic(relic, codex, false);
        Assert.True(nodes.Count > 5);
        Assert.Contains(new RelicNodeRow("Flexa", "面纱比邻星域 · 储藏箱 · B轮", "6.52%"), nodes);
        Assert.Contains(new RelicNodeRow("Flexa", "面纱比邻星域 · 储藏箱 · A轮", "4.8%"), nodes);
        var shop = Assert.Single(RelicNodeRow.ForRelic(relic, codex, true, 1));
        Assert.Equal("瓦奇娅", shop.Place);
        Assert.Equal("1 阿耶精华", shop.Chance);
    }

    [Theory]
    [InlineData(4.9, "#F87171")]
    [InlineData(5.0, "#FBB061")]
    [InlineData(10.0, "#FBB061")]
    [InlineData(10.1, "#34D399")]
    public void RelicOverlayColorsRatioThresholdsAndStatusesIndependently(double ratio, string expected)
    {
        var card = new WfToolbox.App.Views.RelicOverlayCardVm { Ratio = ratio, IsVaulted = true, IsMastered = true };
        Assert.Equal(expected, card.RatioColor);
        Assert.Equal("已入库", card.VaultText);
        Assert.Equal("#F87171", card.VaultColor);
        Assert.Equal("已精通", card.MasteryText);
        Assert.Equal("#34D399", card.MasteryColor);
        Assert.Equal("出库", new WfToolbox.App.Views.RelicOverlayCardVm().VaultText);
        Assert.Equal("未精通", new WfToolbox.App.Views.RelicOverlayCardVm().MasteryText);
    }

    [Fact]
    public void RelicPreviewChoosesHighestNumericDropChance()
    {
        var relic=new RelicInfoEntry { EraEn="测试",Code="X",DropSources=[
            new() { Place="A",Chance=9.9 },new() { Place="B",Chance=15.86 },new() { Place="C",Chance=10 }] };
        var rows=RelicNodeRow.ForRelic(relic,new DropCodexService(),false);
        Assert.Equal(new[]{"B","C","A"},rows.Select(r=>r.Place));
    }

    [Fact]
    public void VaultedRelicHidesHistoricalDropsUnlessOfferedByVarzia()
    {
        var relic = new RelicInfoEntry { EraEn="Lith", Code="O3", Vaulted=true,
            DropSources=[new RelicDropSource { Place="旧节点", Chance=10 }] };
        var codex = new DropCodexService();
        Assert.Equal("已入库，无法掉落",Assert.Single(RelicNodeRow.ForRelic(relic,codex,false)).Place);
        Assert.Equal("瓦奇娅",Assert.Single(RelicNodeRow.ForRelic(relic,codex,true,1)).Place);
    }

    [Fact]
    public void DefaultSettings_AutoSyncDisabledAndHotkeysParseCleanly()
    {
        var def = AppSettings.CreateDefault();
        Assert.False(def.AutoInventorySyncEnabled);
        Assert.Equal(30, def.AutoInventorySyncMinutes);
        Assert.True(def.EnableWhisperAlert);
        Assert.Null(def.WhisperChatRegion);

        Assert.True(HotkeyHelper.TryParse(def.WikiHotkey, out uint mods, out uint vk, out string norm));
        Assert.Equal(HotkeyHelper.MOD_CONTROL | HotkeyHelper.MOD_ALT, mods);
        Assert.Equal((uint)0x47, vk);
        Assert.Equal("Ctrl+Alt+G", norm);

        Assert.True(HotkeyHelper.TryParse("f8", out uint fMods, out uint fVk, out string fNorm));
        Assert.Equal(0u, fMods);
        Assert.Equal((uint)0x77, fVk);
        Assert.Equal("F8", fNorm);

        // 单字母无修饰键拒绝注册为全局热键，防止吞打字输入
        Assert.False(HotkeyHelper.TryParse("S", out _, out _, out _));
    }

    [Fact]
    public void ManualSyncDoesNotTreatTheExistingCacheAsFreshOrStartFromPassivePolling()
    {
        var dir = Directory.CreateTempSubdirectory("wf-inventory-stale-");
        try
        {
            var settings = AppSettings.CreateDefault();
            settings.InventorySyncEnabled = true;
            settings.AlecaLastDataPath = Path.Combine(dir.FullName, "lastData.dat");
            settings.OverwolfLauncherPath = Path.Combine(dir.FullName, "OverwolfLauncher.exe");
            File.WriteAllText(settings.OverwolfLauncherPath, string.Empty);
            File.WriteAllText(settings.AlecaLastDataPath, "{\"PremiumCredits\":37}" + new string(' ', 300));
            int launches = 0;
            using var service = new LocalInventoryService(settings, new MarketService(),
                new AccountMasteryService(settings), Path.Combine(dir.FullName, "cache.dat"),
                _ => { launches++; return true; }, () => false);
            service.OnPollTick();
            Assert.Equal(0, launches);
            Assert.Equal(37, service.Platinum);
            Assert.True(service.RequestManualSync().Started);
            service.OnPollTick();
            Assert.True(service.IsWaitingForLanding);
            Assert.Equal(1, launches);
        }
        finally { dir.Delete(recursive: true); }
    }

    [Theory]
    [InlineData(false, "snapshot")]
    [InlineData(true, "snapshot")]
    [InlineData(false, "cancel")]
    [InlineData(false, "failure")]
    [InlineData(false, "disabled")]
    public void ManualInventorySyncStartsImmediatelyOrReusesAleca(bool running, string outcome)
    {
        var dir = Directory.CreateTempSubdirectory("wf-manual-inventory-");
        try
        {
            var settings = AppSettings.CreateDefault();
            settings.InventorySyncEnabled = outcome != "disabled";
            settings.OverwolfLauncherPath = Path.Combine(dir.FullName, "OverwolfLauncher.exe");
            File.WriteAllText(settings.OverwolfLauncherPath, string.Empty);
            settings.AlecaLastDataPath = Path.Combine(dir.FullName, "AlecaFrame", "lastData.dat");
            int launches = 0;
            using var service = new LocalInventoryService(settings, new MarketService(),
                new AccountMasteryService(settings), Path.Combine(dir.FullName, "inventory-cache.dat"),
                _ => { launches++; return outcome != "failure"; }, () => running);
            bool expected = outcome is "snapshot" or "cancel";
            Assert.Equal(expected, service.RequestManualSync().Started);
            Assert.Equal(expected, service.IsWaitingForLanding);
            Assert.False(service.IsWaitingForBackgroundLaunch);
            int expectedLaunches = running || outcome == "disabled" ? 0 : 1;
            Assert.Equal(expectedLaunches, launches);
            if (!expected) return;

            Assert.True(service.RequestManualSync().Started);
            service.OnPollTick();
            Assert.Equal(expectedLaunches, launches);
            if (outcome == "cancel")
                service.CancelPendingSync();
            else
            {
                Directory.CreateDirectory(Path.GetDirectoryName(settings.AlecaLastDataPath)!);
                File.WriteAllText(settings.AlecaLastDataPath, "{\"PremiumCredits\":23}" + new string(' ', 300));
                service.OnPollTick();
                service.OnPollTick();
                Assert.Equal(23, service.Platinum);
            }
            Assert.False(service.IsWaitingForLanding);
        }
        finally { dir.Delete(recursive: true); }
    }

    [Fact]
    public void ManualSnapshotImportWorksWhenRealtimeSyncIsDisabledWithoutAleca()
    {
        var dir = Directory.CreateTempSubdirectory("wf-offline-import-");
        try
        {
            var settings = AppSettings.CreateDefault();
            settings.InventorySyncEnabled = false;
            settings.AlecaLastDataPath = Path.Combine(dir.FullName, "lastData.dat");
            var market = new MarketService();
            var mastery = new AccountMasteryService(settings);
            var bratonBarrel = market.ResolvePartItem("Braton Prime Barrel")!;

            var snapshotPath = Path.Combine(dir.FullName, "inventory.json");
            File.WriteAllText(snapshotPath, JsonSerializer.Serialize(new
            {
                PremiumCredits = 456,
                MiscItems = new[] { new { ItemType = bratonBarrel.GameRef, ItemCount = 2 } }
            }));

            int launches = 0;
            using var service = new LocalInventoryService(settings, market, mastery,
                Path.Combine(dir.FullName, "cache.dat"),
                _ => { launches++; return true; }, () => false);

            // 关闭实时同步时，手动触发 AlecaFrame 同步与后台轮询保持禁用
            Assert.False(service.RequestManualSync().Started);
            File.WriteAllText(settings.AlecaLastDataPath, "{\"PremiumCredits\":999}" + new string(' ', 300));
            service.OnPollTick();
            Assert.False(service.HasSnapshot);
            Assert.Equal(0, launches);

            // 后台 live 写入在关闭时仍被拦截
            service.ApplyInventoryJson("{\"PremiumCredits\":888}", DateTime.UtcNow, "live-test", live: true);
            Assert.False(service.HasSnapshot);

            // 手动导入标准 inventory.json 无需开启实时同步或安装 AlecaFrame
            Assert.True(service.ImportFromFile(snapshotPath, out var importMsg), importMsg);
            Assert.True(service.HasSnapshot);
            Assert.Equal(456, service.Platinum);
            Assert.Equal(2, Assert.Single(service.PrimeParts, p => p.Slug == bratonBarrel.Slug).TradableCount);
            Assert.Equal(importMsg, service.SyncStateText);

            // 手动重读本机现有缓存同样可用
            Assert.True(service.ReloadLocalCacheNow(out var reloadMsg), reloadMsg);
            Assert.Equal(999, service.Platinum);
            Assert.Equal(0, launches);
        }
        finally { dir.Delete(recursive: true); }
    }

    [Fact]
    public void InventoryPartsUseRelicAvailabilityEvenWhenMarketFlagDisagrees()
    {
        var directory = Directory.CreateTempSubdirectory("wf-part-availability-");
        try
        {
            var settings = AppSettings.CreateDefault();
            var market = new MarketService();
            var larkspurBarrel = market.FindBySlug("larkspur_prime_barrel")!;
            var lexBarrel = market.FindBySlug("lex_prime_barrel")!;
            Assert.False(larkspurBarrel.Vaulted);
            Assert.True(market.IsPartVaulted(new MarketItemEntry { Slug = "uncataloged_part", Vaulted = true }));

            var snapshotPath = Path.Combine(directory.FullName, "inventory.json");
            var snapshot = new
            {
                MiscItems = new[] { larkspurBarrel, lexBarrel }.Select(part => new { ItemType = part.GameRef, ItemCount = 1 })
            };
            File.WriteAllText(snapshotPath, JsonSerializer.Serialize(snapshot));
            using var inventory = new LocalInventoryService(settings, market, new AccountMasteryService(settings),
                Path.Combine(directory.FullName, "cache.dat"));

            Assert.True(inventory.ImportFromFile(snapshotPath, out var message), message);
            Assert.True(Assert.Single(inventory.PrimeParts, p => p.Slug == larkspurBarrel.Slug).Vaulted);
            Assert.False(Assert.Single(inventory.PrimeParts, p => p.Slug == lexBarrel.Slug).Vaulted);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void DecryptsAesLastData_ComputesPrimeSetsRelicsUpgradesAndPersistsCache()
    {
        var tempDir = Directory.CreateTempSubdirectory("wf-local-inv-test-");
        try
        {
            var settings = AppSettings.CreateDefault();
            var market = new MarketService();
            var mastery = new AccountMasteryService(settings);

            // 查找真实目录词条以确保与国际服简中词库 100% 对齐
            var ashBp = market.ResolvePartItem("Ash Prime Blueprint")!;
            var ashChassis = market.ResolvePartItem("Ash Prime Chassis")!;
            var ashNeuro = market.ResolvePartItem("Ash Prime Neuroptics")!;
            var ashSys = market.ResolvePartItem("Ash Prime Systems")!;

            var bratonBp = market.ResolvePartItem("Braton Prime Blueprint")!;
            var bratonBarrel = market.ResolvePartItem("Braton Prime Barrel")!;
            var bratonReceiver = market.ResolvePartItem("Braton Prime Receiver")!;
            var bratonStock = market.ResolvePartItem("Braton Prime Stock")!;

            var requiem4 = market.Items.First(i => i.NameEn == "Requiem IV Relic");
            var sampleMod = market.Items.First(i => i.Tags.Contains("mod") && !string.IsNullOrEmpty(i.GameRef));

            // 构造模拟库存：
            // 1. Braton Prime 四件齐全 -> 可售整套 ×1
            // 2. Ash Prime 拥有总图、机体、头部，唯独缺系统 -> 差 1 件凑套，且 Ash Prime Systems 触发开核桃急需提示！
            // 3. 安魂 IV 遗物：完整 ×3，光辉 ×5
            var innerInventoryObj = new
            {
                PremiumCredits = 1280,
                RegularCredits = 5500000,
                FusionPoints = 42000,
                LastInventorySync = new Dictionary<string, string> { ["$oid"] = "6b1054dbfee557a30d0f6eef" },
                MiscItems = new object[]
                {
                    new { ItemType = bratonBarrel.GameRef, ItemCount = 2 },
                    new { ItemType = bratonReceiver.GameRef, ItemCount = 1 },
                    new { ItemType = bratonStock.GameRef, ItemCount = 1 },
                    new { ItemType = requiem4.GameRef + "Bronze", ItemCount = 3 },
                    new { ItemType = requiem4.GameRef + "Platinum", ItemCount = 5 }
                },
                Recipes = new object[]
                {
                    new { ItemType = bratonBp.GameRef, ItemCount = 1 },
                    new { ItemType = ashBp.GameRef, ItemCount = 1 },
                    new { ItemType = ashChassis.GameRef, ItemCount = 1 },
                    new { ItemType = ashNeuro.GameRef, ItemCount = 1 }
                },
                Upgrades = new object[]
                {
                    new { ItemType = sampleMod.GameRef, UpgradeFingerprint = "{\"lvl\":5}" }
                }
            };

            var outerEnvelope = JsonSerializer.Serialize(new
            {
                InventoryJson = JsonSerializer.Serialize(innerInventoryObj)
            });

            var encryptedDat = LocalInventoryService.EncryptForTest(outerEnvelope);
            var datPath = Path.Combine(tempDir.FullName, "lastData.dat");
            var cachePath = Path.Combine(tempDir.FullName, "cache.dat");
            File.WriteAllBytes(datPath, encryptedDat);

            using var svc = new LocalInventoryService(settings, market, mastery, cachePath);
            Assert.True(svc.ImportFromFile(datPath, out var msg), msg);
            Assert.True(svc.HasSnapshot);
            Assert.Equal(1280, svc.Platinum);
            Assert.Equal(42000, svc.Endo);

            // 验证遗物完整/光辉聚合
            var reqRow = Assert.Single(svc.Relics, r => r.Era == "Requiem" && r.Code == "IV");
            Assert.Equal(3, reqRow.Intact);
            Assert.Equal(5, reqRow.Radiant);
            Assert.Equal(8, reqRow.Total);
            Assert.Equal("库存:8", svc.GetScreenQuoteDetails(requiem4));

            // 验证 Braton Prime 已凑齐整套，Ash Prime 差 1 件且开核桃提示命中 Ash Prime Systems
            var bratonSet = Assert.Single(svc.PrimeSets, s => s.EquipmentEn == "Braton Prime");
            var rewards = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Braton Prime Blueprint", "Atlas Prime Systems" };
            Assert.Same(bratonSet, Assert.Single(svc.GetGuideSets("武器", false, rewards)));
            Assert.Empty(svc.GetGuideSets("战甲", false, rewards));
            Assert.Equal("Atlas Prime", Assert.Single(svc.GetGuideSets("战甲", true, rewards)).EquipmentEn);
            rewards.Add("Nautilus Prime Blueprint");
            Assert.Equal("Nautilus Prime", Assert.Single(svc.GetGuideSets("其他", true, rewards)).EquipmentEn);
            Assert.DoesNotContain(svc.GetGuideSets("武器", true, rewards), set => set.EquipmentEn == "Nautilus Prime");
            Assert.Equal(1, bratonSet.TradableSetCount);
            Assert.Equal(0, bratonSet.MissingForTradableSet);

            var ashSet = Assert.Single(svc.PrimeSets, s => s.EquipmentEn == "Ash Prime");
            Assert.Equal(0, ashSet.TradableSetCount);
            Assert.Equal(1, ashSet.MissingForTradableSet);

            var sysHint = svc.GetOverlayHint(ashSys);
            Assert.Equal(0, sysHint.TradableOwned);
            Assert.NotNull(sysHint.UrgentSetHint);
            Assert.Contains("Ash Prime", sysHint.UrgentSetHint);

            // 验证本地选奖 +1 微调后 Ash Prime 立即凑齐整套，且重开缓存持久化生效
            svc.AdjustLocalPartDelta(ashSys.Slug, +1);
            Assert.Equal(1, Assert.Single(svc.PrimeSets, s => s.EquipmentEn == "Ash Prime").TradableSetCount);

            using var reloaded = new LocalInventoryService(settings, market, mastery, cachePath);
            Assert.True(reloaded.HasSnapshot);
            Assert.Equal(1, Assert.Single(reloaded.PrimeSets, s => s.EquipmentEn == "Ash Prime").TradableSetCount);
            Assert.Contains(reloaded.ModsAndArcanes, u => u.Slug == sampleMod.Slug && u.Rank == 5);
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    [Fact]
    public void EeLogWatcher_DetectsLiveWhisperTab_IgnoresReplayAndBuildsValidWav()
    {
        var watcher = new EeLogWatcherService("nonexistent.log");
        var received = new List<string>();
        watcher.DetectionRaised += ev =>
        {
            if (ev.Kind == "WhisperTabAdded")
                received.Add(ev.Detail);
        };

        const string whisperLine = "2145.102 Script [Info]: ChatRedux.lua: ChatRedux::AddTab: Adding tab with channel name: FMarketBuyerPrime#482\uE000 to index 7";
        const string regionLine = "2145.200 Script [Info]: ChatRedux.lua: ChatRedux::AddTab: Adding tab with channel name: T_ZH to index 6";

        // 启动回放阶段不触发旧私聊提醒
        watcher.ProcessLine(whisperLine, isReplay: true);
        Assert.Empty(received);

        // 公共交易频道不误判为私聊
        watcher.ProcessLine(regionLine, isReplay: false);
        Assert.Empty(received);

        // 实时收到新私聊会话准确提取买家名并剔除跨平台图标控制符
        watcher.ProcessLine(whisperLine, isReplay: false);
        Assert.Equal("MarketBuyerPrime#482", Assert.Single(received));

        // 校验双音水晶提示音 WAV 头部合法性
        var wav = WhisperAlertService.BuildTwoToneChimeWav();
        Assert.True(wav.Length > 1000);
        Assert.Equal("RIFF", Encoding.ASCII.GetString(wav, 0, 4));
        Assert.Equal("WAVE", Encoding.ASCII.GetString(wav, 8, 4));
    }

    [Fact]
    public void RealLocalLastDataFile_ParsesCleanlyWhenPresentOnMachine()
    {
        var realDat = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AlecaFrame",
            "lastData.dat");
        if (!File.Exists(realDat))
            return;

        var tempDir = Directory.CreateTempSubdirectory("wf-real-smoke-");
        try
        {
            var settings = AppSettings.CreateDefault();
            var market = new MarketService();
            var mastery = new AccountMasteryService(settings);
            var cacheFile = Path.Combine(tempDir.FullName, "smoke.dat");

            using var svc = new LocalInventoryService(settings, market, mastery, cacheFile);
            Assert.True(svc.ReloadLocalCacheNow(out var msg), msg);
            Assert.True(svc.HasSnapshot);
            Assert.NotEmpty(svc.Relics);
            Assert.NotEmpty(svc.PrimeParts);
            Assert.NotEmpty(svc.PrimeSets);
            Assert.NotEmpty(svc.ModsAndArcanes);
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    [Fact]
    public void MarketTopOrders_ParsesBothSellAndBuyQuotesAndMasteryGroupStats()
    {
        var item = new MarketItemEntry
        {
            Slug = "gauss_prime_chassis_blueprint",
            NameEn = "Gauss Prime Chassis Blueprint",
            NameZh = "Gauss Prime 机体 蓝图",
            Ducats = 15
        };

        const string sampleJson = """
        {
          "data": {
            "sell": [
              { "platinum": 6, "quantity": 2, "user": { "ingameName": "SellerOne", "status": "ingame", "reputation": 12 } },
              { "platinum": 8, "quantity": 1, "user": { "ingameName": "SellerTwo", "status": "online", "reputation": 5 } }
            ],
            "buy": [
              { "platinum": 5, "quantity": 1, "user": { "ingameName": "BuyerTop", "status": "ingame", "reputation": 20 } },
              { "platinum": 4, "quantity": 3, "user": { "ingameName": "BuyerLow", "status": "ingame", "reputation": 3 } }
            ]
          }
        }
        """;

        var res = MarketService.ParseTopOrdersJson(item, sampleJson);
        Assert.Equal(6, res.LowestPlatinum);
        Assert.Equal(5, res.HighestBuyPlatinum);
        Assert.Contains("want to buy:", res.TopOrders[0].WhisperCommand);
        Assert.Contains("want to sell:", res.TopBuyOrders[0].WhisperCommand);

        var mastery = new AccountMasteryService(AppSettings.CreateDefault());
        var weaponStats = mastery.GetGroupStats("主武器", "副武器", "近战武器");
        Assert.True(weaponStats.Total > 100);
    }

    [Fact]
    public void PackagedArtwork_SeparatesEquipmentAndComponentsWithoutUsingMarketThumbnails()
    {
        var assembly = typeof(ItemVisualService).Assembly;
        using var index = assembly.GetManifestResourceStream("WfToolbox.ItemIcons.json")!;
        var files = JsonSerializer.Deserialize<Dictionary<string, string>>(index)!;
        Assert.Equal("SevagothPrime.png", files["Sevagoth Prime"]);
        Assert.Equal("blueprint.png", files["Sevagoth Prime Blueprint"]);
        Assert.Equal("GenericWarframePrimeChassis.png", files["Sevagoth Prime Chassis Blueprint"]);
        Assert.Equal("GenericWarframePrimeHelmet.png", files["Nautilus Prime Cerebrum"]);
        Assert.Equal("GenericWarframePrimeSystem.png", files["Nautilus Prime Systems"]);
        Assert.Equal("GenericGunPrimeReceiver.png", files["Epitaph Prime Receiver"]);
        Assert.Equal("GenericGunPrimeBarrel.png", files["Epitaph Prime Barrel"]);
        using var catalog = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppPaths.DataDir, "mastery_catalog_zh.json")));
        foreach (var item in catalog.RootElement.EnumerateArray())
            Assert.True(files.ContainsKey(item.GetProperty("nameEn").GetString()!));
        Assert.Equal("Braton.png", files["Braton"]);
        Assert.Equal("Lato.png", files["Lato"]);
        Assert.Equal(files["Forma"], files["Forma Blueprint"]);
        Assert.Equal(files["Forma"], files["2X Forma Blueprint"]);
        Assert.Equal(files["Forma"], ItemVisualService.ResolveLocalIconFile("Forma Blueprint"));
        Assert.Equal(files["Forma"], ItemVisualService.ResolveLocalIconFile("2X Forma Blueprint"));
        Assert.Equal(files["Forma"], ItemVisualService.ResolveLocalIconFile("3X Forma Blueprint"));
        var market = new MarketService();
        foreach (var reward in market.Relics.SelectMany(r => r.Rewards)
                     .Where(w => w.PartEn.Contains("Forma", StringComparison.OrdinalIgnoreCase)))
            Assert.Equal(files["Forma"], ItemVisualService.ResolveLocalIconFile(reward.PartEn));
        using var remoteStream = assembly.GetManifestResourceStream("WfToolbox.CodexIconUrls.json")!;
        var remoteUrls = new Dictionary<string, string>(
            JsonSerializer.Deserialize<Dictionary<string, string>>(remoteStream)!,
            StringComparer.OrdinalIgnoreCase);
        using var packed = new System.Resources.ResourceReader(assembly.GetManifestResourceStream("WfToolbox.g.resources")!);
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var entries = packed.GetEnumerator();
        while (entries.MoveNext()) keys.Add((string)entries.Key);
        foreach (var file in files.Values.Append("platinum.png").Append("ducats.png").Distinct())
            Assert.True(keys.Contains("assets/codexicons/" + file) || remoteUrls.ContainsKey(file),
                $"Missing bundled or DE PublicExport mapping for {file}");
    }

    [Fact]
    public void ComponentProfileAndIcons_CoversBothPrimeAndRegularWarframeSlots()
    {
        var settings = AppSettings.CreateDefault();
        var market = new MarketService();
        var mastery = new AccountMasteryService(settings);
        var tempDir = Directory.CreateTempSubdirectory("wf-slots-test-");

        try
        {
            using var inv = new LocalInventoryService(settings, market, mastery, Path.Combine(tempDir.FullName, "c.dat"));
            var bansheeBp = market.ResolvePartItem("Banshee Prime Blueprint")!;
            var sampleJson = JsonSerializer.Serialize(new
            {
                MiscItems = new object[]
                {
                    new { ItemType = "/Lotus/Types/Items/MiscItems/OrokinCell", ItemCount = 85 }
                },
                Recipes = new object[]
                {
                    new { ItemType = bansheeBp.GameRef, ItemCount = 1 },
                    new { ItemType = "/Lotus/Types/Recipes/WarframeRecipes/AtlasChassisBlueprint", ItemCount = 1 }
                }
            });
            inv.ApplyInventoryJson(sampleJson, DateTime.UtcNow, "Test");
            Assert.Equal(85, inv.OrokinCells);

            var bansheeCat = mastery.FindCatalogByEnglishName("Banshee Prime")!;
            var bProfile = inv.BuildFullComponentProfile(bansheeCat);
            Assert.True(bProfile.IsPrimeOrVaultable);
            Assert.Contains(bProfile.Slots, s => s.PartNameEn.Contains("Blueprint") && s.IsComplete);
            Assert.Contains(bProfile.Slots, s => s.PartNameEn.Contains("Chassis") && !s.IsComplete);
            Assert.Contains(bProfile.Slots, s => s.IsResource && s.OwnedTotalForCraft == 85 && s.IsComplete);

            var atlasCat = mastery.FindCatalogByEnglishName("Atlas")!;
            var aProfile = inv.BuildFullComponentProfile(atlasCat);
            Assert.Equal(5, aProfile.Slots.Count);
            Assert.Contains(aProfile.Slots, s => s.ShortNameZh == "机体" && s.IsComplete);
            Assert.Contains(aProfile.Slots, s => s.ShortNameZh == "系统" && !s.IsComplete);

            Assert.Equal("IconPartChassis", ItemVisualService.ResolveVectorKey("Banshee Prime Chassis Blueprint"));
            Assert.Equal("IconOrokinCell", ItemVisualService.ResolveVectorKey("Orokin Cell"));
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    [Fact]
    public void ModStationOpenStateFollowsTheActualConsoleAndSurvivesLogReplay()
    {
        const string station = "8237.023 Script [Info]: DiegeticArtifactCards.lua: DBG: HudVis 1";
        const string close = "8331.496 Script [Info]: DiegeticArtifactCards.lua: DBG: HudVis 0";
        const string reroll = "8274.778 Sys [Info]: Created /Lotus/Interface/OmegaRerollSelection.swf";
        using var watcher = new EeLogWatcherService("nonexistent.log");
        var events = new List<string>();
        watcher.DetectionRaised += ev => events.Add(ev.Kind);

        watcher.ProcessLine("301.10 Sys [Info]: ===[ Game successfully connected to: /Lotus/Levels/Liset/Liset/GA.lp ]===");
        Assert.Equal(GameScene.Orbiter, watcher.CurrentScene);
        Assert.False(watcher.IsModStationOpen);
        watcher.ProcessLine(station, isReplay: true);
        Assert.True(watcher.IsModStationOpen);
        watcher.ProcessLine(close, isReplay: true);
        Assert.False(watcher.IsModStationOpen);
        Assert.DoesNotContain("RivenRerollClosed", events);

        watcher.ProcessLine(station);
        Assert.True(watcher.IsModStationOpen);
        watcher.ProcessLine(reroll);
        Assert.True(watcher.IsModStationOpen);
        Assert.True(watcher.IsRivenRerollScreenOpen);
        watcher.ProcessLine(close);
        Assert.False(watcher.IsModStationOpen);
        Assert.False(watcher.IsRivenRerollScreenOpen);
        Assert.Contains("RivenRerollClosed", events);

        watcher.ProcessLine(reroll, isReplay: true);
        Assert.True(watcher.IsModStationOpen);
        watcher.ProcessLine("9000.00 Sys [Info]: ===[ Game successfully connected to: /Lotus/Levels/Episodes/MissionStartA.level ]===");
        Assert.False(watcher.IsModStationOpen);
    }

    [Fact]
    public void RivenSinglePageMergesVisualEntryAndLogAndAllowsReentry()
    {
        var entry = new RivenSinglePageEntry();
        Assert.True(entry.FromFrame(true));
        Assert.False(entry.FromLog()); // Late EE.log cannot restart the already visible card.
        Assert.False(entry.FromFrame(true));
        Assert.False(entry.FromFrame(false));
        Assert.True(entry.IsVisible);
        Assert.False(entry.FromFrame(false));
        Assert.False(entry.IsVisible);
        Assert.True(entry.FromFrame(true));

        entry.Reset();
        Assert.True(entry.FromLog());
        Assert.False(entry.FromFrame(true)); // Log may still arrive first.
        Assert.True(entry.IsVisible);
    }

    [Fact]
    public void RivenSinglePageClosesOnModListAndDoesNotReopenFromDelayedLog()
    {
        var entry = new RivenSinglePageEntry();
        Assert.True(entry.FromFrame(true));

        entry.FromModList();
        Assert.False(entry.IsVisible);
        Assert.True(entry.IsModListVisible);
        Assert.False(entry.FromLog());

        Assert.True(entry.FromFrame(true)); // The next card does not wait for EE.log.
        Assert.False(entry.IsModListVisible);
        Assert.False(entry.FromLog());

        entry.FromModList();
        Assert.False(entry.FromFrame(false));
        Assert.False(entry.FromFrame(false));
        Assert.True(entry.FromLog()); // Unsupported layouts keep the log fallback.
    }

    [Fact]
    public void RivenOverlayStartsOnActualScreenCreationAndScansAgainForAnotherCard()
    {
        using var watcher = new EeLogWatcherService("nonexistent.log");
        var events = new List<string>();
        watcher.DetectionRaised += ev => events.Add(ev.Kind);
        watcher.ProcessLine("4793.925 Sys [Info]: Created /Lotus/Interface/OmegaRerollSelection.swf");
        Assert.Equal(new[] { "RivenRerollOpened" }, events);
        watcher.ProcessLine("4794.581 Script [Info]: OmegaRerollSelection.lua: Diorama setup");
        Assert.Single(events);

        watcher.ProcessLine("4935.728 Sys [Info]: Created /Lotus/Interface/OmegaRerollSelection.swf");
        watcher.ProcessLine("4936.383 Script [Info]: OmegaRerollSelection.lua: Diorama setup");
        Assert.Equal(new[] { "RivenRerollOpened", "RivenRerollOpened" }, events);
    }

    [Fact]
    public void RivenOverlayStateMachine_DetectsChatLinkAndRerollConfirm_AndScoresSimilarity()
    {
        var watcher = new EeLogWatcherService("nonexistent.log");
        var events = new List<string>();
        watcher.DetectionRaised += ev => events.Add(ev.Kind);

        watcher.ProcessLine("120.1 Script [Info]: ThemedDetailedPurchaseDialog.lua: PopulateInfo->/Lotus/StoreItems/Upgrades/Mods/Randomized/LotusRifleRandomModRare");
        watcher.ProcessLine("122.4 Script [Info]: ThemedDetailedPurchaseDialog.lua: DBG: HudVis 0");
        watcher.ProcessLine("129.9 Script [Info]: Creating script instance for /Lotus/Interface/OmegaRerollSelection.swf");
        watcher.ProcessLine("130.0 Script [Info]: OmegaRerollSelection.lua: Diorama setup");
        watcher.ProcessLine("131.0 Script [Info]: Dialog.lua: Dialog::CreateOkCancel(description=离开小队？, title=)");
        watcher.ProcessLine("131.1 Script [Info]: Dialog.lua: Dialog::SendResult(4)");
        watcher.ProcessLine("132.0 Script [Info]: Dialog.lua: Dialog::CreateOkCancel(description=消耗赤毒循环选定的裂罅 Mod？, title=)");
        watcher.ProcessLine("132.1 Script [Info]: Dialog.lua: Dialog::SendResult(1)");
        watcher.ProcessLine("132.2 Script [Info]: Dialog.lua: Dialog::SendResult(4)");
        watcher.ProcessLine("135.0 Script [Info]: Dialog.lua: Dialog::CreateOkCancel(description=消耗赤毒循环选定的裂罅 Mod？, title= leftItem=/Menu/Confirm_Item_Ok)");
        watcher.ProcessLine("136.1 Script [Info]: Dialog.lua: Dialog::SendResult(4)");
        watcher.ProcessLine("150.0 Script [Info]: DiegeticArtifactCards.lua: DBG: HudVis 0");

        Assert.Equal(
            new[] { "ChatRivenOpened", "ChatRivenClosed", "RivenRerollOpened", "RivenRerollConfirmed", "RivenRerollClosed" },
            events);

        var riven = new RivenAnalyzerService();
        var torid = riven.SearchWeapons("托里德", 1).First();
        var rep = riven.AnalyzeRivenLines(new[]
        {
            "托里德",
            "+165.0% 暴击几率",
            "+132.0% 暴击伤害",
            "x0.58 对 Corpus 伤害"
        }, torid)!;

        Assert.Equal(3, rep.Stats.Count);
        Assert.Contains(rep.Stats, s => s.IsCurse && s.AttrSlug == "damage_vs_corpus");

        var recs = RivenAnalyzerService.GetRecommendedRolls(rep);
        Assert.Contains(recs.Mandatory, m => m.NameZh == "暴击几率" && m.Matched);
        Assert.Contains(recs.Mandatory, m => m.NameZh == "暴击伤害" && m.Matched);

        var auctions = new List<RivenAuctionListing>
        {
            new()
            {
                Seller = "LowSim",
                BuyoutPrice = 100,
                ParsedAttrs = new() { new("reload_speed", "+50% 装填速度", true, "+50") }
            },
            new()
            {
                Seller = "HighSim",
                BuyoutPrice = 800,
                ParsedAttrs = new()
                {
                    new("critical_chance", "+160% 暴击几率", true, "+160"),
                    new("critical_damage", "+128% 暴击伤害", true, "+128"),
                    new("damage_vs_corpus", "-40% 对 Corpus 伤害", false, "-40")
                }
            }
        };

        var ranked = RivenAnalyzerService.RankSimilarAuctions(rep, auctions);
        Assert.Equal("HighSim", ranked[0].Listing.Seller);
        Assert.Equal(100, ranked[0].SimilarityPercent);
    }
}

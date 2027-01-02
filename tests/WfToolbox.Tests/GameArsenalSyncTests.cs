using WfToolbox.App.Services;
using Xunit;

namespace WfToolbox.Tests;

internal static class WpfUiTestRunner
{
    private static readonly object Gate = new();
    private static System.Windows.Threading.Dispatcher? _dispatcher;

    public static void Run(Action action)
    {
        EnsureDispatcher();
        Exception? failure = null;
        _dispatcher!.Invoke(() =>
        {
            try { action(); }
            catch (Exception ex) { failure = ex; }
        });
        Assert.Null(failure);
    }

    private static void EnsureDispatcher()
    {
        lock (Gate)
        {
            if (_dispatcher != null) return;
            using var ready = new ManualResetEventSlim();
            var thread = new Thread(() =>
            {
                if (System.Windows.Application.Current == null)
                {
                    var app = new System.Windows.Application
                    {
                        ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown
                    };
                    app.Resources.MergedDictionaries.Add(new System.Windows.ResourceDictionary
                    {
                        Source = new Uri("pack://application:,,,/WfToolbox;component/Views/Themes/Theme.Linear.xaml", UriKind.Absolute)
                    });
                    app.Resources.MergedDictionaries.Add(new System.Windows.ResourceDictionary
                    {
                        Source = new Uri("pack://application:,,,/WfToolbox;component/Views/Theme.xaml", UriKind.Absolute)
                    });
                }
                _dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
                ready.Set();
                System.Windows.Threading.Dispatcher.Run();
            })
            {
                IsBackground = true
            };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            ready.Wait();
        }
    }
}

[Collection("WpfUi")]
public class GameArsenalSyncTests
{
    private const string SyntheticInventoryJson = """
    {
      "Upgrades": [
        { "ItemId": { "$oid": "u_umbra_c" }, "ItemType": "/Lotus/Upgrades/Mods/Sets/Umbra/WarframeUmbraModC", "UpgradeFingerprint": "{\"lvl\":10}" },
        { "ItemId": { "$oid": "u_aura" }, "ItemType": "/Lotus/Upgrades/Mods/Aura/PlayerMeleeAuraMod", "UpgradeFingerprint": "{\"lvl\":5}" },
        { "ItemId": { "$oid": "u_arcane1" }, "ItemType": "/Lotus/Upgrades/CosmeticEnhancers/Utility/GolemArcaneRadialEnergyOnEnergyPickup", "UpgradeFingerprint": "{\"lvl\":5}" },
        { "ItemId": { "$oid": "u_serration" }, "ItemType": "/Lotus/Upgrades/Mods/Rifle/WeaponDamageAmountMod", "UpgradeFingerprint": "{\"lvl\":10}" },
        { "ItemId": { "$oid": "u_vigilante" }, "ItemType": "/Lotus/Upgrades/Mods/Sets/Vigilante/PrimaryVigilanteSuppliesMod", "UpgradeFingerprint": "{\"lvl\":4}" },
        { "ItemId": { "$oid": "u_riven" }, "ItemType": "/Lotus/Upgrades/Mods/Randomized/LotusRifleRandomModRare", "UpgradeFingerprint": "{\"compat\":\"/Lotus/Weapons/ClanTech/Bio/BioWeapon\",\"lvl\":8,\"lvlReq\":14,\"pol\":\"AP_ATTACK\",\"buffs\":[{\"Tag\":\"WeaponCritChanceMod\",\"Value\":100},{\"Tag\":\"WeaponCritDamageMod\",\"Value\":100},{\"Tag\":\"WeaponFireIterationsMod\",\"Value\":100}],\"curses\":[{\"Tag\":\"WeaponZoomFovMod\",\"Value\":100}]}" },
        { "ItemId": { "$oid": "u_primed_merciless" }, "ItemType": "/Lotus/Upgrades/CosmeticEnhancers/Offensive/PrimaryDamageOnKill", "UpgradeFingerprint": "{\"lvl\":5}" },
        { "ItemId": { "$oid": "u_beast_vac" }, "ItemType": "/Lotus/Types/Sentinels/SentinelPrecepts/BeastUniversalVacuum", "UpgradeFingerprint": "{\"lvl\":5}" },
        { "ItemId": { "$oid": "u_beast_stance" }, "ItemType": "/Lotus/Types/Friendly/Pets/BeastWeapons/Stances/BeastVIPStance", "UpgradeFingerprint": "{\"lvl\":3}" },
        { "ItemId": { "$oid": "u_rj_battle" }, "ItemType": "/Lotus/Upgrades/Mods/Railjack/Abilities/CrewShipEMPAbilityCard", "UpgradeFingerprint": "{\"lvl\":8}" },
        { "ItemId": { "$oid": "u_rj_int" }, "ItemType": "/Lotus/Upgrades/Mods/Railjack/Gunnery/VidarGunnerWeaponDamage", "UpgradeFingerprint": "{\"lvl\":5}" },
        { "ItemId": { "$oid": "u_rj_aura" }, "ItemType": "/Lotus/Upgrades/Mods/Railjack/Engineering/VidarDefensiveMatrix", "UpgradeFingerprint": "{\"lvl\":5}" }
      ],
      "Suits": [
        {
          "ItemId": { "$oid": "eq_valkyr" },
          "ItemType": "/Lotus/Powersuits/Berserker/ValkyrPrime",
          "Polarized": 6,
          "Polarity": [
            { "Slot": 0, "Value": "AP_UMBRA" },
            { "Slot": 8, "Value": "AP_ATTACK" },
            { "Slot": 9, "Value": "AP_UNIVERSAL" }
          ],
          "ArchonCrystalUpgrades": [
            { "Color": "ACC_PURPLE_MYTHIC", "UpgradeType": "/Lotus/Upgrades/Invigorations/ArchonCrystalUpgrades/ArchonCrystalUpgradeWarframeCritDamageBoostMythic" },
            { "Color": "ACC_YELLOW", "UpgradeType": "/Lotus/Upgrades/Invigorations/ArchonCrystalUpgrades/ArchonCrystalUpgradeWarframeCastingSpeed" }
          ],
          "Configs": [
            {
              "Name": "钢铁近战",
              "AbilityOverride": { "Ability": "/Lotus/Powersuits/Devourer/Abilities/DevourerConsumeAbility", "Index": 2 },
              "Upgrades": [
                "u_umbra_c", "", "", "", "", "", "", "",
                "u_aura",
                "/Lotus/Powersuits/Berserker/GrappleAugmentCard",
                "u_arcane1",
                ""
              ]
            },
            {
              "Upgrades": [ "", "", "", "", "", "", "", "", "u_aura" ]
            }
          ]
        }
      ],
      "SpecialItems": [
        {
          "ItemId": { "$oid": "eq_valkyr_claws" },
          "ItemType": "/Lotus/Powersuits/Berserker/BerserkerMeleePrime",
          "Polarized": 4,
          "Polarity": [{ "Slot": 0, "Value": "AP_ATTACK" }],
          "Configs": [
            {
              "Upgrades": [ "u_umbra_c", "", "", "", "", "", "", "", "", "", "" ]
            }
          ]
        },
        {
          "ItemId": { "$oid": "eq_panzer_claws" },
          "ItemType": "/Lotus/Types/Friendly/Pets/BeastWeapons/PanzerVulpaphylaPetWeapon",
          "Polarized": 2,
          "Configs": [
            {
              "Upgrades": [ "", "", "", "", "", "", "", "", "u_beast_stance" ]
            }
          ]
        }
      ],
      "LongGuns": [
        {
          "ItemId": { "$oid": "eq_torid" },
          "ItemType": "/Lotus/Weapons/ClanTech/Bio/BioWeapon",
          "Polarized": 5,
          "SkillTree": "02120",
          "Polarity": [
            { "Slot": 0, "Value": "AP_ATTACK" },
            { "Slot": 8, "Value": "AP_TACTIC" }
          ],
          "Configs": [
            {
              "Upgrades": [ "u_serration", "u_riven", "", "", "", "", "", "", "u_vigilante", "u_primed_merciless" ]
            }
          ]
        }
      ],
      "KubrowPets": [
        {
          "ItemId": { "$oid": "eq_panzer" },
          "ItemType": "/Lotus/Types/Friendly/Pets/CreaturePets/ArmoredInfestedCatbrowPetPowerSuit",
          "Polarized": 3,
          "Polarity": [{ "Slot": 8, "Value": "AP_TACTIC" }],
          "Configs": [
            {
              "Upgrades": [ "u_beast_vac", "", "", "", "", "", "", "", "u_beast_vac", "" ]
            }
          ]
        }
      ],
      "CrewShipHarnesses": [
        {
          "ItemId": { "$oid": "eq_plexus" },
          "ItemType": "/Lotus/Types/Game/CrewShip/RailJack/DefaultHarness",
          "Configs": [
            {
              "Upgrades": [ "u_rj_battle", "", "", "", "", "", "u_rj_int", "", "", "", "", "", "", "", "u_rj_aura" ]
            }
          ]
        }
      ],
      "LoadOutPresets": {
        "NORMAL": [
          {
            "ItemId": { "$oid": "preset_active" },
            "n": "狂战单刷",
            "s": { "ItemId": { "$oid": "eq_valkyr" }, "mod": 0 },
            "l": { "ItemId": { "$oid": "eq_torid" }, "mod": 0 }
          }
        ],
        "SENTINEL": [
          {
            "ItemId": { "$oid": "preset_active" },
            "s": { "ItemId": { "$oid": "eq_panzer" }, "mod": 0 },
            "b": { "ItemId": { "$oid": "eq_panzer_claws" }, "mod": 0 }
          }
        ]
      },
      "CurrentLoadOutIds": [
        { "$oid": "preset_active" }
      ]
    }
    """;

    [Fact]
    public void BuildModCatalogResolvesUniqueNameForModsArcanesAndAvionics()
    {
        var umbra = BuildModCatalog.FindByUniqueName("/Lotus/Upgrades/Mods/Sets/Umbra/WarframeUmbraModC");
        Assert.NotNull(umbra);
        Assert.False(string.IsNullOrWhiteSpace(umbra!.Name));

        var energize = BuildModCatalog.FindByUniqueName("/Lotus/Upgrades/CosmeticEnhancers/Utility/GolemArcaneRadialEnergyOnEnergyPickup");
        Assert.NotNull(energize);
        Assert.Equal("ARCANE", energize!.Type);

        var rjAura = BuildModCatalog.FindByUniqueName("/Lotus/Upgrades/Mods/Railjack/Engineering/VidarDefensiveMatrix");
        Assert.NotNull(rjAura);
    }

    [Fact]
    public void ParseSyntheticInventoryMapsPresetsExaltedPolaritiesAndRiven()
    {
        var snapshot = GameArsenalSyncService.Parse(SyntheticInventoryJson, DateTimeOffset.UtcNow, "测试快照");

        Assert.Single(snapshot.Presets);
        var preset = snapshot.Presets[0];
        Assert.True(preset.IsActive);
        Assert.Equal("狂战单刷", preset.Name);

        // 战甲 + 自动关联显赫 + 同伴 + 利爪 + 主武器 = 5 件
        Assert.Equal(5, preset.Members.Count);
        Assert.Contains(preset.Members, m => m.RoleGroup == "warframe" && m.Equipment.UniqueName.EndsWith("ValkyrPrime"));
        Assert.Contains(preset.Members, m => m.RoleGroup == "exalted" && m.Equipment.UniqueName.EndsWith("BerserkerMeleePrime"));
        Assert.Contains(preset.Members, m => m.RoleGroup == "companion" && m.Equipment.UniqueName.EndsWith("ArmoredInfestedCatbrowPetPowerSuit"));
        Assert.Contains(preset.Members, m => m.RoleGroup == "companion" && m.Equipment.UniqueName.EndsWith("PanzerVulpaphylaPetWeapon"));
        Assert.Contains(preset.Members, m => m.RoleGroup == "weapon" && m.Equipment.UniqueName.EndsWith("BioWeapon"));

        // 检查战甲配置 A 槽位与极性、0 级卡、移植技能、源力石
        var valkyr = preset.Members.First(m => m.RoleGroup == "warframe").Equipment;
        Assert.Equal(2, valkyr.ArchonShards.Length);
        var cfgA = valkyr.Configs[0];
        Assert.Equal("钢铁近战", cfgA.CustomName);
        Assert.Equal("Umbra", cfgA.Slots[0].Socket);
        Assert.Equal(10, cfgA.Slots[0].Rank);
        Assert.Equal("V", cfgA.Slots[8].Socket);
        Assert.Equal(5, cfgA.Slots[8].Rank);
        Assert.Equal("通用", cfgA.Slots[9].Socket);
        Assert.Equal(0, cfgA.Slots[9].Rank); // RAW path -> 0 级
        Assert.Equal(5, cfgA.Slots[10].Rank); // Arcane 1
        Assert.Contains("消化滋养", cfgA.HelminthNote);
        Assert.Contains("3 技能", cfgA.HelminthNote);

        // 检查主武器（槽 8 Exilus -> pos 9、槽 9 Arcane -> pos 10、紫卡 3 正 1 负、灵化进化）
        var torid = preset.Members.First(m => m.RoleGroup == "weapon").Equipment;
        Assert.Equal("灵化进化 2-1-2", torid.IncarnonTree);
        var toridCfg = torid.Configs[0];
        Assert.Equal("V", toridCfg.Slots[0].Socket);
        Assert.Equal("—", toridCfg.Slots[9].Socket);
        Assert.False(string.IsNullOrWhiteSpace(toridCfg.Slots[9].Name));
        Assert.False(string.IsNullOrWhiteSpace(toridCfg.Slots[10].Name));
        Assert.True(toridCfg.Slots[1].IsRiven);
        Assert.Equal(8, toridCfg.Slots[1].Rank);
        Assert.Equal("V", toridCfg.Slots[1].CardPolarity);
        Assert.NotNull(toridCfg.RivenSpec);
        Assert.Equal("3正1负：+暴击率 / +暴击伤害 / +多重射击 / -变焦", toridCfg.RivenSpec!.FormatCanonical());

        // 检查同伴 5x2 第 9 槽映射到 Position 12
        var panzer = preset.Members.First(m => m.Equipment.UniqueName.EndsWith("ArmoredInfestedCatbrowPetPowerSuit")).Equipment;
        Assert.Equal("—", panzer.Configs[0].Slots[12].Socket);
        Assert.False(string.IsNullOrWhiteSpace(panzer.Configs[0].Slots[12].Name));
    }

    [Fact]
    public void SelectiveBuildSavedBuildAssignsPerSheetStructuredFieldsAndPersistsCleanly()
    {
        var snapshot = GameArsenalSyncService.Parse(SyntheticInventoryJson, DateTimeOffset.UtcNow, "测试快照");
        var preset = snapshot.Presets[0];

        // 挑选 战甲 + 显赫 + 宠物 + 主武器（验证各装备独立承载源力石/移植/紫卡/灵化，不堆进备注）
        var picks = preset.Members
            .Select(m => new ArsenalImportSelection(m.Equipment, m.DefaultConfigIndex, m.RoleLabel))
            .ToList();

        var saved = GameArsenalSyncService.BuildSavedBuild("狂战方案B验证", picks, includeExtraNotes: true);

        Assert.Equal("狂战方案B验证", saved.Name);
        Assert.Equal("从游戏同步", saved.SourceTag);
        Assert.Equal(BuildLayoutKind.Warframe, saved.Layout);
        Assert.Equal(picks.Count, saved.Sheets.Count());

        var wfSheet = saved.Sheets.First(s => s.Role == "战甲");
        Assert.Contains("消化滋养", wfSheet.Helminth);
        Assert.NotNull(wfSheet.ArchonShards);
        Assert.Equal(2, wfSheet.ArchonShards!.Length);
        Assert.Equal("", wfSheet.Riven);

        var weaponSheet = saved.Sheets.First(s => s.Role == "主武器");
        Assert.Equal("3正1负：+暴击率 / +暴击伤害 / +多重射击 / -变焦", weaponSheet.Riven);
        Assert.Equal("灵化进化 2-1-2", weaponSheet.IncarnonTree);
        Assert.Equal("", saved.Notes); // 源力石/移植/紫卡/灵化不再污染底部玩法说明备注

        // BuildLibrary 持久化与重新读取往返
        var tempDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "wftb-planb-" + Guid.NewGuid().ToString("N"));
        try
        {
            var lib = new BuildLibrary(tempDir);
            var stored = lib.Import(saved);
            var loaded = lib.Load(out int unreadable);
            Assert.Equal(0, unreadable);
            var one = Assert.Single(loaded);
            Assert.Equal(stored.Id, one.Id);
            Assert.Equal(picks.Count, one.Sheets.Count());
            Assert.Equal(2, one.SheetArchonShards!.Length);
            Assert.Contains("消化滋养", one.SheetHelminth);
            var loadedWeapon = one.Sheets.First(s => s.Role == "主武器");
            Assert.Equal("3正1负：+暴击率 / +暴击伤害 / +多重射击 / -变焦", loadedWeapon.Riven);
            Assert.Equal("灵化进化 2-1-2", loadedWeapon.IncarnonTree);
        }
        finally
        {
            if (System.IO.Directory.Exists(tempDir))
                System.IO.Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void RailjackHarnessMapsIntegratedAndAuraAndNotesBattleTactical()
    {
        var snapshot = GameArsenalSyncService.Parse(SyntheticInventoryJson, DateTimeOffset.UtcNow, "测试快照");
        var plexus = snapshot.AllEquipment.First(e => e.Layout == BuildLayoutKind.Railjack);
        var cfg = plexus.Configs[0];
        Assert.False(string.IsNullOrWhiteSpace(cfg.Slots[0].Name));
        Assert.False(string.IsNullOrWhiteSpace(cfg.Slots[8].Name));
        Assert.Contains("战斗:", cfg.ExtraNotes);
    }

    [Fact]
    public void BuildArsenalSyncWindowAndPlanBSheetViewConstructAndAcceptWithoutCrashing()
    {
        WpfUiTestRunner.Run(() =>
        {
            var owner = new System.Windows.Window
            {
                Width = 100, Height = 100, Left = -20000, Top = -20000,
                WindowStyle = System.Windows.WindowStyle.None, ShowInTaskbar = false, ShowActivated = false
            };
            owner.Show();
            var win = new WfToolbox.App.Views.BuildArsenalSyncWindow(null, null) { Owner = owner, ShowActivated = false };
            win.ApplyRawJson(SyntheticInventoryJson, DateTimeOffset.UtcNow, "单元测试快照", autoPreselect: true);
            Assert.True(win.ConfirmImportBtn.IsEnabled);
            Assert.Equal("已选 4 组", win.SelectedCountBadge.Text);

            // 验证通过 ShowSecondary + ConfirmImport_Click（调用 this.Accept()）不会因 DialogResult 闪退
            var task = WfToolbox.App.Views.SecondaryWindow.ShowSecondary(win);
            win.ConfirmImportBtn.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Assert.True(task.IsCompletedSuccessfully);
            Assert.True(task.Result);
            Assert.NotNull(win.ImportedBuild);

            // 验证方案 B 的 BuildLibraryView 与 BuildSheetView 下方选择器直接可见并精确回显游戏同步数据
            var libView = new WfToolbox.App.Views.BuildLibraryView();
            var sheetView = new WfToolbox.App.Views.BuildSheetView(win.ImportedBuild!.Id);
            var firstSheet = win.ImportedBuild.Sheets.First();
            sheetView.BindSheetHeaderAndContext(firstSheet, BuildLayout.Find(firstSheet.Layout), hasImage: false);
            Assert.Equal(System.Windows.Visibility.Collapsed, sheetView.Original.Visibility);
            Assert.Equal(System.Windows.Visibility.Visible, sheetView.BottomContextCard.Visibility);
            Assert.Equal(System.Windows.Visibility.Visible, sheetView.WarframeContextSection.Visibility);
            Assert.Equal(System.Windows.Visibility.Collapsed, sheetView.WeaponContextSection.Visibility);
            Assert.Equal("消化滋养", sheetView.HelminthSearchBox.Text);
            Assert.Equal(3, sheetView.HelminthSlotBox.SelectedIndex);
            Assert.Equal("2 / 5", sheetView.ShardsCountText.Text);

            // 通过下方选择器添加第 3 颗执刑官源力石并验证精简单字色规范格式联动回传
            string? editedHelminth = null;
            string[]? editedShards = null;
            sheetView.ContextEdited += (h, sh, _, _) => { editedHelminth = h; editedShards = sh; };
            sheetView.ShardColorBox.SelectedIndex = 1; // 黄
            sheetView.ShardTauToggle.IsChecked = true;
            sheetView.AddShardBtn.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Assert.Equal("3 / 5", sheetView.ShardsCountText.Text);
            Assert.Equal("消化滋养（替换 3 技能）", editedHelminth);
            Assert.NotNull(editedShards);
            Assert.Equal(3, editedShards!.Length);
            Assert.StartsWith("陶黄·", editedShards[2]);

            // 绑定武器组：直接显示紫卡与灵化进化档位选择器，并回显游戏同步的灵化进化与支持点选修改
            var weaponSheet = new BuildSheet(Guid.NewGuid(), "托里德", BuildLayoutKind.Weapon, BuildSlot.Empty(), Role: "主武器", IncarnonTree: "灵化进化 1-2-1");
            var wepView = new WfToolbox.App.Views.BuildSheetView(weaponSheet.Id);
            wepView.BindSheetHeaderAndContext(weaponSheet, BuildLayout.Find(weaponSheet.Layout), hasImage: false);
            Assert.Equal(System.Windows.Visibility.Visible, wepView.BottomContextCard.Visibility);
            Assert.Equal(System.Windows.Visibility.Visible, wepView.WeaponContextSection.Visibility);
            Assert.Equal(System.Windows.Visibility.Collapsed, wepView.WarframeContextSection.Visibility);
            Assert.Equal(1, wepView.IncarnonTier1Box.SelectedIndex);
            Assert.Equal(2, wepView.IncarnonTier2Box.SelectedIndex);
            Assert.Equal(1, wepView.IncarnonTier3Box.SelectedIndex);
            string? editedIncarnon = null;
            wepView.ContextEdited += (_, _, inc, _) => editedIncarnon = inc;
            wepView.IncarnonTier1Box.SelectedIndex = 2;
            wepView.IncarnonTier2Box.SelectedIndex = 1;
            wepView.IncarnonTier3Box.SelectedIndex = 3;
            Assert.Equal("灵化进化 2-1-3", editedIncarnon);

            // 验证 BuildSlotWindow 仅在缺失卡时显示内联出处与添加规划按钮，已拥有卡保持收起
            var ownedSlot = new BuildSlot(0, "华彩刀剑") { MissingFromInventory = false };
            var ownedWin = new WfToolbox.App.Views.BuildSlotWindow(ownedSlot, edit: true);
            Assert.Equal(System.Windows.Visibility.Collapsed, ownedWin.MissingSourcesCard.Visibility);
            Assert.Equal(System.Windows.Visibility.Collapsed, ownedWin.MissingActions.Visibility);
            ownedWin.Close();

            var missingSlot = new BuildSlot(0, "华彩刀剑") { MissingFromInventory = true };
            var fakeSources = new List<DropSourceRecord>
            {
                new() { Kind = "集团兑换", Where = "钢铁防线 / 均衡仲裁者", Detail = "25,000 声望" }
            };
            var missingWin = new WfToolbox.App.Views.BuildSlotWindow(missingSlot, edit: true, missingSources: fakeSources, canPurchase: true, canAddGoal: true);
            Assert.Equal(System.Windows.Visibility.Visible, missingWin.MissingSourcesCard.Visibility);
            Assert.Equal(System.Windows.Visibility.Visible, missingWin.MissingActions.Visibility);
            Assert.Equal(System.Windows.Visibility.Visible, missingWin.AddGoalBtn.Visibility);
            Assert.Equal("共 1 条途径", missingWin.MissingSourcesCountText.Text);
            missingWin.AddGoalBtn.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Assert.True(missingWin.OpenAddGoal);

            owner.Close();
        });
    }

    [Fact]
    public void ArcaneWatermarkIconsAndUntradableUmbralModInventoryDetectionWork()
    {
        // 1. 赋能卡返回内置 64x64 透明投影水印 URI，普通 MOD 返回极性水印 URI
        var arcaneSlot = new BuildSlot(10, "赋能·充沛", Rank: 5);
        Assert.True(arcaneSlot.IsArcane);
        Assert.NotNull(arcaneSlot.WatermarkIcon);
        Assert.Contains("/Assets/Arcanes/", arcaneSlot.WatermarkIcon);
        Assert.True(arcaneSlot.WatermarkOpacity > 0.06);

        var moltSlot = new BuildSlot(11, "蜕化·升腾", Rank: 5);
        Assert.NotNull(moltSlot.WatermarkIcon);
        Assert.Contains("/Assets/Arcanes/", moltSlot.WatermarkIcon);

        var modSlot = new BuildSlot(0, "暗影 聚精会神", Rank: 10);
        Assert.False(modSlot.IsArcane);
        Assert.Contains("/Assets/Polarities/Umbra.png", modSlot.WatermarkIcon);

        // 2. 不可交易的暗影 MOD（不在 WFM market_items 中）也能通过全量 UniqueName 准确识别拥有/缺失
        var umbralIntensify = BuildModCatalog.Find("暗影 聚精会神");
        Assert.NotNull(umbralIntensify);
        Assert.False(string.IsNullOrWhiteSpace(umbralIntensify!.UniqueName));

        var tempCache = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "wftb-inv-umbra-" + Guid.NewGuid().ToString("N") + ".dat");
        var tempJson = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "wftb-inv-umbra-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var settings = new WfToolbox.App.Models.AppSettings { InventorySyncEnabled = true };
            var market = new MarketService();
            var mastery = new AccountMasteryService(settings);
            using var inv = new LocalInventoryService(settings, market, mastery, customCacheFile: tempCache);
            string json = $$"""
            {
              "RawUpgrades": [],
              "Upgrades": [
                { "ItemType": "{{umbralIntensify.UniqueName}}", "UpgradeFingerprint": "{\"lvl\":10}" }
              ]
            }
            """;
            System.IO.File.WriteAllText(tempJson, json);
            Assert.True(inv.ImportFromFile(tempJson, out string msg), msg);
            Assert.True(inv.HasFullUpgradeUniqueNames);
            Assert.True(inv.OwnsUpgradeByUniqueName(umbralIntensify.UniqueName));

            bool checkedOwned = WfToolbox.App.Views.BuildLibraryView.CheckCardStock(
                inv, null, [], "暗影 聚精会神", isArcane: false, isRiven: false, review: false,
                out var stockOwned, out bool owned);
            Assert.True(checkedOwned);
            Assert.True(owned);
            Assert.Null(stockOwned);

            bool checkedMissing = WfToolbox.App.Views.BuildLibraryView.CheckCardStock(
                inv, null, [], "暗影 生命力", isArcane: false, isRiven: false, review: false,
                out var stockMissing, out bool ownedMissing);
            Assert.True(checkedMissing);
            Assert.False(ownedMissing);
            Assert.Null(stockMissing);
        }
        finally
        {
            if (System.IO.File.Exists(tempCache)) System.IO.File.Delete(tempCache);
            if (System.IO.File.Exists(tempJson)) System.IO.File.Delete(tempJson);
        }
    }

    [Fact]
    public void BuildContextCatalogRoundTripsHelminthShardsAndIncarnonAcrossAllFlows()
    {
        // 1. Helminth 官方游戏类名 -> 官方中文 -> 昵称检索闭环
        Assert.Equal("消化滋养（替换 3 技能）", BuildContextCatalog.FormatHelminthFromGame("/Lotus/Powersuits/Devourer/Abilities/DevourerConsumeAbility", 2));
        Assert.Equal("热能抽离（替换 1 技能）", BuildContextCatalog.FormatHelminthFromGame("/Lotus/Powersuits/Runner/Abilities/RunnerTransferAbility", 0));
        Assert.Equal("蜕皮（替换 2 技能）", BuildContextCatalog.FormatHelminthFromGame("/Lotus/Powersuits/Saryn/Abilities/ShedAbility", 1));
        Assert.Equal("亮帽菇（替换 1 技能）", BuildContextCatalog.FormatHelminthFromGame("/Lotus/Powersuits/Nokko/Abilities/NokkoPowerShroomAbility", 0));
        Assert.Equal("暴怒突进（替换 4 技能）", BuildContextCatalog.FormatHelminthFromGame("/Lotus/Powersuits/PaxDuviricus/Abilities/PaxTeleportAbility", 3));
        Assert.Equal("充沛军需", BuildContextCatalog.FormatHelminthFromGame("/Lotus/Powersuits/PowersuitAbilities/HelminthEfficiencyAbility", -1));

        // 昵称与简称模糊检索
        Assert.Equal("消化滋养", BuildContextCatalog.FilterHelminthAbilities("消化")[0].NameZh);
        Assert.Equal("消化滋养", BuildContextCatalog.FilterHelminthAbilities("滋养")[0].NameZh);
        Assert.Equal("暴怒突进", BuildContextCatalog.FilterHelminthAbilities("刀哥")[0].NameZh);
        Assert.Equal("热能抽离", BuildContextCatalog.FilterHelminthAbilities("拍手")[0].NameZh);
        Assert.Equal("战吼", BuildContextCatalog.FilterHelminthAbilities("牛吼")[0].NameZh);
        Assert.Equal("洞察力", BuildContextCatalog.FilterHelminthAbilities("破译")[0].NameZh);

        // 旧简写自动归一官方名
        BuildContextCatalog.ParseHelminth("滋养（替换 3 技能）", out string ab, out int slotNum);
        Assert.Equal("消化滋养", ab);
        Assert.Equal(3, slotNum);

        // 2. 执刑官源力石 单字色 + 陶 + 全量游戏路径覆盖
        Assert.Equal("陶红·技能强度", BuildContextCatalog.FormatArchonShardFromGame("ACC_RED_MYTHIC", "/Lotus/Upgrades/Invigorations/ArchonCrystalUpgrades/ArchonCrystalUpgradeWarframeAbilityStrengthMythic"));
        Assert.Equal("黄·施放速度", BuildContextCatalog.FormatArchonShardFromGame("ACC_YELLOW", "/Lotus/Upgrades/Invigorations/ArchonCrystalUpgrades/ArchonCrystalUpgradeWarframeCastingSpeed"));
        Assert.Equal("陶绿·毒素伤", BuildContextCatalog.FormatArchonShardFromGame("ACC_GREEN_MYTHIC", "/Lotus/Upgrades/Invigorations/ArchonCrystalUpgrades/ArchonCrystalUpgradeWarframeToxinDamageMythic"));
        Assert.Equal("绿·腐蚀上限", BuildContextCatalog.FormatArchonShardFromGame("ACC_GREEN", "/Lotus/Upgrades/Invigorations/ArchonCrystalUpgrades/ArchonCrystalUpgradeWarframeCorrosiveStack"));
        Assert.Equal("陶橙·副武暴率", BuildContextCatalog.FormatArchonShardFromGame("ACC_ORANGE_MYTHIC", "/Lotus/Upgrades/Invigorations/ArchonCrystalUpgrades/ArchonCrystalUpgradeWeaponCritBoostFromHeatMythic"));

        // 旧全称自动精简归一
        Assert.Equal("陶黄·施放速度", BuildContextCatalog.NormalizeArchonShard("陶融琥珀·施放速度"));
        Assert.Equal("绿·腐蚀上限", BuildContextCatalog.NormalizeArchonShard("翡翠·腐蚀叠层上限"));

        // 3. 灵化进化 SkillTree 真实格式解析与档位往返
        Assert.Equal("", BuildContextCatalog.FormatIncarnonFromGameSkillTree("0"));
        Assert.Equal("灵化进化 2-1-2", BuildContextCatalog.FormatIncarnonFromGameSkillTree("02120"));
        Assert.Equal("灵化进化 2-2-1-2", BuildContextCatalog.FormatIncarnonFromGameSkillTree("02212"));
        Assert.True(BuildContextCatalog.TryParseIncarnonTiers("灵化进化 2-1-3", out var tiers));
        Assert.Equal([2, 1, 3, 0], tiers);
    }
}

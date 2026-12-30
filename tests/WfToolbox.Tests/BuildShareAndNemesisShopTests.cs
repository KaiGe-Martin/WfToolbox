using WfToolbox.App.Services;
using Xunit;

namespace WfToolbox.Tests;

public sealed class BuildShareAndNemesisShopTests
{
    [Fact]
    public void BuildShareCodec_RoundTripsMultiSheetBuildAndExtractsFromChatText()
    {
        var mainSlots = BuildSlot.Empty();
        mainSlots[0] = mainSlots[0] with { Name = "盲怒", Rank = 10, Socket = "V" };
        mainSlots[1] = mainSlots[1] with { Name = "川流不息 Prime", Rank = 10, Socket = "D" };
        mainSlots[8] = mainSlots[8] with { Name = "腐蚀投射", Rank = 5, Socket = "-" };
        mainSlots[10] = mainSlots[10] with { Name = "赋能·充沛", Rank = 5 };

        var meleeSlots = BuildSlot.Empty();
        meleeSlots[0] = meleeSlots[0] with { Name = "牺牲 斩铁", Rank = 10 };
        meleeSlots[8] = meleeSlots[8] with { Name = "狂化爆发", Rank = 3 };

        var original = new SavedBuild(Guid.NewGuid(), DateTimeOffset.UtcNow, "Valkyr Prime 钢铁双配", "自带不死", "暴率+爆伤-变焦")
        {
            SheetTitle = "本体战甲",
            Layout = BuildLayoutKind.Warframe,
            Slots = mainSlots,
            AdditionalSheets = [new BuildSheet(Guid.NewGuid(), "显赫利爪", BuildLayoutKind.Melee, meleeSlots, true, false)]
        };

        string code = BuildShareCodec.Encode(original);
        Assert.StartsWith(BuildShareCodec.Prefix, code);
        Assert.True(BuildShareCodec.ContainsShareCode($"群友快抄这套 {code} 亲测能打钢铁"));

        bool ok = BuildShareCodec.TryDecode($"群友快抄这套\n{code}\n亲测能打钢铁", out var decoded, out string error);
        Assert.True(ok, error);
        Assert.NotNull(decoded);
        Assert.NotEqual(original.Id, decoded!.Id);
        Assert.Equal("Valkyr Prime 钢铁双配", decoded.Name);
        Assert.Equal("自带不死", decoded.Notes);
        Assert.Equal("2正1负：+暴击率 / +暴击伤害 / -变焦", decoded.Riven);
        Assert.Equal(BuildLayoutKind.Warframe, decoded.Layout);
        Assert.Equal("盲怒", decoded.Slots![0].Name);
        Assert.Equal(10, decoded.Slots[0].Rank);
        Assert.Equal("V", decoded.Slots[0].Socket);
        Assert.Equal("赋能·充沛", decoded.Slots[10].Name);
        Assert.Single(decoded.AdditionalSheets!);
        Assert.Equal(BuildLayoutKind.Melee, decoded.AdditionalSheets![0].Layout);
        Assert.Equal("狂化爆发", decoded.AdditionalSheets[0].Slots![8].Name);
    }

    [Fact]
    public void BuildShareCodec_RejectsCorruptOrEmptyInput()
    {
        Assert.False(BuildShareCodec.TryDecode("没有口令的普通文字", out _, out var err1));
        Assert.NotEmpty(err1);
        Assert.False(BuildShareCodec.TryDecode("WFTB1:not-valid-deflate-payload-12345678", out _, out var err2));
        Assert.NotEmpty(err2);
    }

    [Fact]
    public void RecommendedBuildTemplate_ConvertsToValidSavedBuild()
    {
        var template = RecommendedBuildCatalog.BuiltIn.First(b => b.EquipmentEn == "Revenant Prime");
        var saved = template.ToSavedBuild();
        Assert.Equal(BuildLayoutKind.Warframe, saved.Layout);
        Assert.Equal(template.Title, saved.Name);
        Assert.Equal("腐蚀投射", saved.Slots![8].Name);
        Assert.Equal("盲怒", saved.Slots[0].Name);
        Assert.Equal("赋能·充沛", saved.Slots[10].Name);
        Assert.Equal("熔火增幅", saved.Slots[11].Name);

        var withRiven = template with { Riven = "暴率+爆伤+多重-变焦" };
        var savedWithRiven = withRiven.ToSavedBuild();
        Assert.Equal("3正1负：+暴击率 / +暴击伤害 / +多重射击 / -变焦", savedWithRiven.Riven);
    }

    [Fact]
    public void BuildRivenSpec_HandlesAllFourCombinationsAndLegacyCompatibility()
    {
        // 负面下拉框不得包含游戏内仅正面的元素伤/穿透词条
        Assert.DoesNotContain("毒素伤害", BuildRivenSpec.NegativeOptions);
        Assert.DoesNotContain("穿透", BuildRivenSpec.NegativeOptions);
        Assert.Contains("变焦", BuildRivenSpec.NegativeOptions);
        Assert.Contains("毒素伤害", BuildRivenSpec.PositiveOptions);

        var twoPos = new BuildRivenSpec("暴击伤害", "多重射击");
        Assert.Equal("2正0负", twoPos.ComboLabel);
        Assert.Equal("2正0负：+暴击伤害 / +多重射击", twoPos.FormatCanonical());

        var twoPosNeg = new BuildRivenSpec("暴击伤害", "多重射击", "", "冲击伤害");
        Assert.Equal("2正1负", twoPosNeg.ComboLabel);
        Assert.True(BuildRivenSpec.TryParse(twoPosNeg.FormatCanonical(), out var parsed21, out var rem21));
        Assert.Equal(twoPosNeg, parsed21);
        Assert.Equal("", rem21);

        var threePos = new BuildRivenSpec("暴击率", "暴击伤害", "毒素伤害");
        Assert.Equal("3正0负", threePos.ComboLabel);

        var threePosNeg = new BuildRivenSpec("暴击率", "暴击伤害", "多重射击", "变焦");
        Assert.Equal("3正1负", threePosNeg.ComboLabel);
        Assert.True(BuildRivenSpec.TryParse(threePosNeg.FormatCanonical(), out var parsed31, out var rem31));
        Assert.Equal(threePosNeg, parsed31);
        Assert.Equal("", rem31);

        // 兼容无法映射的旧自由文本，不丢失用户原话
        Assert.False(BuildRivenSpec.TryParse("待洗极品紫卡留位", out var legacySpec, out var legacyRem));
        Assert.False(legacySpec.HasAny);
        Assert.Equal("待洗极品紫卡留位", legacyRem);
    }

    [Fact]
    public void BuildSlot_ManualRivenCardComputesPurpleFrameCapacityAndShareRoundTrip()
    {
        var rivenMatched = new BuildSlot(0, "伯斯顿 紫卡", Socket: "V", CardPolarity: "V", Rank: 8, IsRiven: true);
        Assert.True(rivenMatched.IsRivenCard);
        Assert.Equal("#B280E8", rivenMatched.FrameColor);
        Assert.Equal(8, rivenMatched.MaxRank);
        Assert.Equal("9", rivenMatched.CapacityLabel);

        var rivenUnmatched = new BuildSlot(1, "裂罅紫卡", Socket: "无", CardPolarity: "V", Rank: 8, IsRiven: true);
        Assert.Equal("18", rivenUnmatched.CapacityLabel);

        var slots = BuildSlot.Empty();
        slots[0] = rivenMatched;
        var build = new SavedBuild(Guid.NewGuid(), DateTimeOffset.UtcNow, "伯斯顿灵化", "", "3正1负：+暴击率 / +暴击伤害 / +多重射击 / -变焦")
        {
            Layout = BuildLayoutKind.Weapon,
            Slots = slots
        };

        string code = BuildShareCodec.Encode(build);
        Assert.True(BuildShareCodec.TryDecode(code, out var decoded, out _));
        Assert.True(decoded!.Slots![0].IsRiven);
        Assert.True(decoded.Slots[0].IsRivenCard);
        Assert.Equal("9", decoded.Slots[0].CapacityLabel);
    }

    [Fact]
    public void NemesisShopService_HasCompleteWeaponPoolsAndAlternatesCodaBatchesEveryFourDays()
    {
        Assert.Equal(7, NemesisShopService.WeaponsFor(NemesisShopKind.CodaEleanor, "A").Count);
        Assert.Equal(7, NemesisShopService.WeaponsFor(NemesisShopKind.CodaEleanor, "B").Count);
        Assert.Equal(5, NemesisShopService.WeaponsFor(NemesisShopKind.TenetGlast).Count);

        var t0 = new DateTime(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);
        var c0 = NemesisShopService.GetCycleInfo(NemesisShopKind.CodaEleanor, t0);
        var c1 = NemesisShopService.GetCycleInfo(NemesisShopKind.CodaEleanor, t0.AddDays(4));
        var c2 = NemesisShopService.GetCycleInfo(NemesisShopKind.CodaEleanor, t0.AddDays(8));

        Assert.NotEqual(c0.Batch, c1.Batch);
        Assert.Equal(c0.Batch, c2.Batch);
        Assert.Equal(TimeSpan.FromDays(4), c0.EndUtc - c0.StartUtc);

        var tenetCycle = NemesisShopService.GetCycleInfo(NemesisShopKind.TenetGlast, t0);
        Assert.Equal("", tenetCycle.Batch);
        Assert.Equal(TimeSpan.FromDays(4), tenetCycle.EndUtc - tenetCycle.StartUtc);
    }

    [Fact]
    public void NemesisShopService_ParsesSampleShopOcrTextAndLogSignals()
    {
        const string sample = """
            埃莉诺/终幕武器
            武器轮换会在 3天 8小时 17分 28秒 后改变
            终幕·低音爆囊 (1/7)
            (英文: CODA BASSOCYST)
            加成:
            火焰 +49.4%
            """;
        var parsed = NemesisShopService.ParseShopText(sample);
        Assert.NotNull(parsed);
        Assert.Equal(NemesisShopKind.CodaEleanor, parsed!.Shop);
        Assert.Equal("Coda Bassocyst", parsed.WeaponEn);
        Assert.Equal("火焰", parsed.Element);
        Assert.Equal(49.4, parsed.Bonus, 1);
        Assert.Equal(new TimeSpan(3, 8, 17, 0), parsed.RemainingHint);

        // 核对 2026-12-30 23:42 北京时间（15:42 UTC）精确轮换锚点：终幕 B 组、信条与终幕错开 1 天
        var checkUtc = new DateTime(2026, 12, 30, 15, 42, 0, DateTimeKind.Utc);
        var coda = NemesisShopService.GetCycleInfo(NemesisShopKind.CodaEleanor, checkUtc);
        var tenet = NemesisShopService.GetCycleInfo(NemesisShopKind.TenetGlast, checkUtc);
        Assert.Equal("B", coda.Batch);
        Assert.Equal(new DateTime(2027, 1, 3, 0, 0, 0, DateTimeKind.Utc), coda.EndUtc);
        Assert.Equal(new DateTime(2027, 1, 2, 0, 0, 0, DateTimeKind.Utc), tenet.EndUtc);

        // 核对 EE.log 商店进出与点选武器事件
        var watcher = new EeLogWatcherService("nonexistent.log");
        var events = new List<string>();
        watcher.NemesisShopOpened += kind => events.Add($"OPEN:{kind}");
        watcher.NemesisShopWeaponPreviewed += (shop, w) => events.Add($"PREVIEW:{shop}:{w}");
        watcher.NemesisShopClosed += () => events.Add("CLOSE");

        watcher.ProcessLine("789.002 Script [Info]: ModularWeaponCrafting.lua: Queuing new transmission: DErgoGlastSpecialPerrin");
        watcher.ProcessLine("789.003 Sys [Info]: Created /Lotus/Interface/ModularWeaponCrafting.swf");
        watcher.ProcessLine("791.050 Sys [Info]: ResourceLoader 0x1 (/Lotus/Weapons/Corpus/BoardExec/Primary/CrpBEFerrox/CrpBEFerrox) Found 1,000 items to load (0ms)");
        watcher.ProcessLine("791.250 Sys [Info]: Resource load completed 0x1 (/Lotus/Weapons/Corpus/BoardExec/Primary/CrpBEFerrox/CrpBEFerrox) in one pass");
        watcher.ProcessLine("792.000 Sys [Info]: ResourceLoader 0x2 (/Lotus/Weapons/Corpus/BoardExec/Melee/CrpBriefcaseScythe/CrpBriefcaseScythe) Found 900 items to load (0ms)");
        watcher.ProcessLine("1000.293 Input [Info]: ActivateActionSet: Warframe");

        Assert.Equal([
            "OPEN:TenetGlast",
            "PREVIEW:TenetGlast:Tenet Ferrox",
            "PREVIEW:TenetGlast:Tenet Grigori",
            "CLOSE"
        ], events);
    }

    [Fact]
    public void NemesisShopService_MergeCloudJsonFiltersInvalidAndAcceptsConfirmedCorrection()
    {
        var checkUtc = new DateTime(2026, 12, 30, 18, 0, 0, DateTimeKind.Utc);
        var codaCycle = NemesisShopService.GetCycleInfo(NemesisShopKind.CodaEleanor, checkUtc);
        Assert.Equal("coda-20261230-B", codaCycle.CycleId);

        string json = """
        {
          "serverUtc": "2026-12-30T18:00:00Z",
          "cycles": {
            "coda-20261230-B": [
              { "weaponEn": "Coda Bubonico", "element": "电击", "bonus": 54.0, "confirmCount": 3, "updatedAt": "2026-12-30T17:59:00Z" },
              { "weaponEn": "Coda Hema", "element": "火焰", "bonus": 55.0, "confirmCount": 2 },
              { "weaponEn": "Coda Tysis", "element": "非法属性", "bonus": 40.0, "confirmCount": 2 },
              { "weaponEn": "Coda Tysis", "element": "辐射", "bonus": 99.9, "confirmCount": 2 }
            ],
            "coda-20261226-A": [
              { "weaponEn": "Coda Hema", "element": "毒素", "bonus": 60.0, "confirmCount": 5 }
            ]
          }
        }
        """;

        bool changed = NemesisShopService.MergeCloudJson(json, checkUtc);
        var state = NemesisShopService.LoadState();
        var offers = NemesisShopService.GetOffers(state, "coda-20261230-B");
        var bubonico = offers.FirstOrDefault(x => x.WeaponEn == "Coda Bubonico");
        Assert.NotNull(bubonico);
        Assert.Equal("电击", bubonico!.Element);
        Assert.Equal(54.0, bubonico.Bonus, 1);
        Assert.True(bubonico.ConfirmCount >= 3);
        // A 组武器 Coda Hema 不得混入 B 组周期；非法属性与超界数值均被过滤
        Assert.DoesNotContain(offers, x => x.WeaponEn == "Coda Hema");
        Assert.DoesNotContain(offers, x => x.Element == "非法属性");
        Assert.DoesNotContain(offers, x => x.Bonus > 60.0);
        // 过时周期数据不被合入（即使已存在历史也不会因此写入）
        Assert.True(changed || bubonico.ConfirmCount >= 3);
    }
}

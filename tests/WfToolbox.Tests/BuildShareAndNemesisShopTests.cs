using WfToolbox.App.Services;
using Xunit;

namespace WfToolbox.Tests;

public sealed class BuildShareAndNemesisShopTests
{
    [Fact]
    public void BuildRivenSpec_HandlesAllFourCombinationsAndLegacyCompatibility()
    {
        Assert.DoesNotContain("毒素伤害", BuildRivenSpec.NegativeOptions);
        Assert.DoesNotContain("穿透", BuildRivenSpec.NegativeOptions);
        Assert.Contains("变焦", BuildRivenSpec.NegativeOptions);
        Assert.Contains("毒素伤害", BuildRivenSpec.PositiveOptions);

        var twoPosNeg = new BuildRivenSpec("暴击伤害", "多重射击", "", "冲击伤害");
        Assert.Equal("2正1负", twoPosNeg.ComboLabel);
        Assert.True(BuildRivenSpec.TryParse(twoPosNeg.FormatCanonical(), out var parsed21, out var rem21));
        Assert.Equal(twoPosNeg, parsed21);
        Assert.Equal("", rem21);

        var threePosNeg = new BuildRivenSpec("暴击率", "暴击伤害", "多重射击", "变焦");
        Assert.Equal("3正1负", threePosNeg.ComboLabel);
        Assert.True(BuildRivenSpec.TryParse(threePosNeg.FormatCanonical(), out var parsed31, out var rem31));
        Assert.Equal(threePosNeg, parsed31);
        Assert.Equal("", rem31);

        Assert.False(BuildRivenSpec.TryParse("待洗极品紫卡留位", out var legacySpec, out var legacyRem));
        Assert.False(legacySpec.HasAny);
        Assert.Equal("待洗极品紫卡留位", legacyRem);
    }

    [Fact]
    public void BuildSlot_ManualRivenCardComputesPurpleFrameCapacity()
    {
        var rivenMatched = new BuildSlot(0, "伯斯顿 紫卡", Socket: "V", CardPolarity: "V", Rank: 8, IsRiven: true);
        Assert.True(rivenMatched.IsRivenCard);
        Assert.Equal("#B280E8", rivenMatched.FrameColor);
        Assert.Equal(8, rivenMatched.MaxRank);
        Assert.Equal("9", rivenMatched.CapacityLabel);

        var rivenUnmatched = new BuildSlot(1, "裂罅紫卡", Socket: "无", CardPolarity: "V", Rank: 8, IsRiven: true);
        Assert.Equal("18", rivenUnmatched.CapacityLabel);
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

        var checkUtc = new DateTime(2026, 12, 30, 15, 42, 0, DateTimeKind.Utc);
        var coda = NemesisShopService.GetCycleInfo(NemesisShopKind.CodaEleanor, checkUtc);
        var tenet = NemesisShopService.GetCycleInfo(NemesisShopKind.TenetGlast, checkUtc);
        Assert.Equal("B", coda.Batch);
        Assert.Equal(new DateTime(2027, 1, 3, 0, 0, 0, DateTimeKind.Utc), coda.EndUtc);
        Assert.Equal(new DateTime(2027, 1, 2, 0, 0, 0, DateTimeKind.Utc), tenet.EndUtc);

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
        Assert.DoesNotContain(offers, x => x.WeaponEn == "Coda Hema");
        Assert.DoesNotContain(offers, x => x.Element == "非法属性");
        Assert.DoesNotContain(offers, x => x.Bonus > 60.0);
        Assert.True(changed || bubonico.ConfirmCount >= 3);
    }
}

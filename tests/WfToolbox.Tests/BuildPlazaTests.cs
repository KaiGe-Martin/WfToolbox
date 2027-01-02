using WfToolbox.App.Services;
using Xunit;

namespace WfToolbox.Tests;

[Collection("WpfUi")]
public sealed class BuildPlazaTests
{
    private static SavedBuild MakeValidBuild(string name = "托里德 钢铁病毒流", int cardCount = 6)
    {
        var slots = BuildSlot.Empty();
        string[] sampleMods = ["镀层 分裂膛室", "关键延迟", "弱点感应", "猎人 战备", "低温弹头 Prime", "致命火力", "卑劣加速", "镀层 步枪才能"];
        for (int i = 0; i < Math.Min(cardCount, sampleMods.Length); i++)
            slots[i] = slots[i] with { Name = sampleMods[i], Rank = 5, Socket = "V" };
        slots[10] = slots[10] with { Name = "主要·无情", Rank = 5 };

        return new SavedBuild(Guid.NewGuid(), DateTimeOffset.UtcNow, name, "一枪充能灵化清图", "3正1负：+暴击率 / +暴击伤害 / +多重射击 / -变焦")
        {
            Layout = BuildLayoutKind.Weapon,
            Slots = slots,
            HasReadCardDetails = true
        };
    }

    [Fact]
    public void BuiltInFeatured_AllEntriesHaveStructuredSheetsAndLosslessRoundTrip()
    {
        var builtIn = BuildPlazaService.BuiltInFeatured;
        Assert.True(builtIn.Count >= 12);
        Assert.All(builtIn, entry =>
        {
            Assert.True(entry.IsFeatured);
            Assert.True(entry.IsBuiltIn);
            Assert.NotNull(entry.Sheets);
            Assert.NotEmpty(entry.Sheets!);
            Assert.NotEmpty(entry.MainMods);

            var saved = entry.ToSavedBuild();
            Assert.Equal(entry.Title, saved.Name);
            Assert.True(BuildPlazaService.CountFilledCards(saved) >= 8);

            // 硬性断言：所有内置精选的 MOD / 光环 / 架势 / 特殊槽必须 100% 命中当前国际服简体中文 BuildModCatalog
            foreach (string mod in entry.MainMods)
                Assert.True(BuildModCatalog.Find(mod) != null, $"精选「{entry.Title}」的 MOD「{mod}」未命中 BuildModCatalog（疑似非国际服简中名）");
            if (!string.IsNullOrWhiteSpace(entry.AuraOrStance))
                Assert.True(BuildModCatalog.Find(entry.AuraOrStance) != null, $"精选「{entry.Title}」的光环/架势「{entry.AuraOrStance}」未命中 BuildModCatalog");
            if (!string.IsNullOrWhiteSpace(entry.Exilus))
                Assert.True(BuildModCatalog.Find(entry.Exilus) != null, $"精选「{entry.Title}」的特殊槽「{entry.Exilus}」未命中 BuildModCatalog");
        });

        // 核对国际服简中赋能名（绝不残留国服旧译如「熔火增幅」）
        var rev = builtIn.First(b => b.EquipmentEn == "Revenant Prime");
        Assert.Contains("蜕化·升腾", rev.Arcanes);
        Assert.DoesNotContain("熔火增幅", rev.Arcanes);

        var torid = builtIn.First(b => b.EquipmentEn == "Torid");
        var savedTorid = torid.ToSavedBuild();
        Assert.Contains("暴击率", savedTorid.Riven);
        Assert.Equal("主要·无情", savedTorid.Slots![10].Name);
    }

    [Fact]
    public void ValidateForPublish_AcceptsValidRouteBBuildAndEnforcesQualityAndSpamRules()
    {
        var validBuild = MakeValidBuild();
        var ok = BuildPlazaService.ValidateForPublish(
            "托里德 灵化 · 钢铁病毒",
            "主武器",
            ["钢铁之路", "清图速刷", "高波耐力", "0极化"],
            "1技能移植咆哮后直接横扫钢铁生存，零爆头压力。",
            "小肥鱼",
            validBuild);

        Assert.True(ok.IsValid, ok.Error);
        Assert.Equal(3, ok.NormalizedTags.Length); // 超过 3 个自动截断
        Assert.Equal("小肥鱼", ok.NormalizedAuthor);

        // 留空署名自动填充匿名天诺
        var anon = BuildPlazaService.ValidateForPublish("托里德 灵化", "主武器", [], "", "", validBuild);
        Assert.True(anon.IsValid, anon.Error);
        Assert.Equal("匿名天诺", anon.NormalizedAuthor);

        // 少于 4 张卡拒绝（Slots 仅填 2 张 + 1 赋能 = 3 张）
        var sparseBuild = MakeValidBuild(cardCount: 2);
        var tooFew = BuildPlazaService.ValidateForPublish("测试配装", "主武器", [], "随便填的", "", sparseBuild);
        Assert.False(tooFew.IsValid);
        Assert.Contains("至少需要填写", tooFew.Error);

        // 网址链接拦截
        var withUrl = BuildPlazaService.ValidateForPublish("托里德配装", "主武器", [], "视频教程见 https://example.com/abc", "", validBuild);
        Assert.False(withUrl.IsValid);
        Assert.Contains("网址", withUrl.Error);

        // QQ/微信/引流关键词拦截
        var withSpam = BuildPlazaService.ValidateForPublish("托里德配装", "主武器", [], "加微信领白金代练", "", validBuild);
        Assert.False(withSpam.IsValid);

        // 7位以上群号数字拦截
        var withGroupNum = BuildPlazaService.ValidateForPublish("托里德配装", "主武器", [], "交流群 123456789 欢迎加入", "", validBuild);
        Assert.False(withGroupNum.IsValid);

        // 超长思路拦截
        var tooLong = BuildPlazaService.ValidateForPublish("托里德配装", "主武器", [], new string('甲', 165), "", validBuild);
        Assert.False(tooLong.IsValid);
        Assert.Contains("160", tooLong.Error);
    }

    [Fact]
    public void Query_FiltersByFeaturedCategoryTagSearchAndSortsProperly()
    {
        var now = new DateTimeOffset(2026, 12, 31, 0, 0, 0, TimeSpan.Zero);
        var community = new PlazaBuildEntry
        {
            Id = "comm-001",
            EquipmentEn = "Burston Prime",
            EquipmentZh = "伯斯顿 Prime",
            Title = "伯斯顿灵化 · 钢铁火毒高射速",
            Category = "主武器",
            Tags = ["钢铁之路", "清图速刷", "高波耐力"],
            IsFeatured = false,
            Summary = "配合紫卡暴击爆伤多重极速融化高波",
            AuthorName = "测试作者",
            MainMods = ["镀层 分裂膛室", "关键延迟", "镀层 步枪才能", "猎人 战备"],
            Arcanes = ["主要·无情"],
            Riven = "3正1负：+暴击率 / +暴击伤害 / +多重射击 / -变焦",
            SheetCount = 2,
            SaveCount = 220,
            UpdatedAt = now,
            IsMine = true
        };

        var merged = BuildPlazaService.MergeBuilds([community], BuildPlazaService.BuiltInFeatured);

        var featuredOnly = BuildPlazaService.Query(merged, new PlazaQueryOptions(ScopeFilter: "featured"), now);
        Assert.All(featuredOnly, b => Assert.True(b.IsFeatured));
        Assert.DoesNotContain(featuredOnly, b => b.Id == "comm-001");

        var mineOnly = BuildPlazaService.Query(merged, new PlazaQueryOptions(ScopeFilter: "mine"), now);
        Assert.Single(mineOnly);
        Assert.Equal("comm-001", mineOnly[0].Id);

        var multiOnly = BuildPlazaService.Query(merged, new PlazaQueryOptions(ScopeFilter: "multi"), now);
        Assert.NotEmpty(multiOnly);
        Assert.All(multiOnly, b => Assert.True(b.IsMultiSheet));
        Assert.Contains(multiOnly, b => b.Id == "comm-001");

        // 叠加筛选：主武器 + 不含紫卡（应排除 Torid 和 comm-001，保留太始弓与海克）
        var primaryNoRiven = BuildPlazaService.Query(merged, new PlazaQueryOptions(CategoryFilter: "主武器", RivenFilter: "no_riven"), now);
        Assert.NotEmpty(primaryNoRiven);
        Assert.All(primaryNoRiven, b =>
        {
            Assert.Equal("主武器", b.Category);
            Assert.False(b.HasRiven);
        });
        Assert.DoesNotContain(primaryNoRiven, b => b.Id == "comm-001");
        Assert.DoesNotContain(primaryNoRiven, b => b.Id == "builtin-torid-steel");

        // 叠加筛选：含紫卡（命中 Torid + comm-001）
        var withRiven = BuildPlazaService.Query(merged, new PlazaQueryOptions(RivenFilter: "with_riven"), now);
        Assert.Equal(2, withRiven.Count);

        var byTag = BuildPlazaService.Query(merged, new PlazaQueryOptions(TagFilter: "0极化"), now);
        Assert.NotEmpty(byTag);
        Assert.All(byTag, b => Assert.Contains("0极化", b.Tags));

        var bySearchMod = BuildPlazaService.Query(merged, new PlazaQueryOptions(SearchText: "伯斯顿"), now);
        Assert.Single(bySearchMod);

        // 综合热门下精选优先；按收藏最多时 220 收藏的社区配装排第一
        var byHot = BuildPlazaService.Query(merged, new PlazaQueryOptions(SortBy: "hot"), now);
        Assert.True(byHot[0].IsFeatured);

        var bySaves = BuildPlazaService.Query(merged, new PlazaQueryOptions(SortBy: "saves"), now);
        Assert.Equal("comm-001", bySaves[0].Id);

        // 被本机举报的配装自动屏蔽
        var afterReport = BuildPlazaService.MergeBuilds([community], BuildPlazaService.BuiltInFeatured, reportedIds: ["comm-001"]);
        Assert.DoesNotContain(afterReport, b => b.Id == "comm-001");
    }

    [Fact]
    public void ParseCloudListJson_ParsesWorkerEnvelopeAndMarksNonBuiltIn()
    {
        string json = """
        {
          "serverUtc": "2026-12-31T00:00:00Z",
          "builds": [
            {
              "id": "b123456789ab",
              "equipmentEn": "Saryn Prime",
              "equipmentZh": "剧毒之触 Prime",
              "title": "毒妈 · 钢铁毒孢核弹流",
              "category": "战甲",
              "tags": ["钢铁之路", "暴力清图"],
              "isFeatured": true,
              "summary": "高范围叠加孢子配合猛毒鞭苔清全图",
              "authorName": "小肥鱼",
              "mainMods": ["延伸", "过度延展", "盲怒", "川流不息 Prime"],
              "arcanes": ["赋能·充沛", "熔火增幅"],
              "saveCount": 42,
              "isMine": true
            }
          ]
        }
        """;

        var list = BuildPlazaService.ParseCloudListJson(json);
        Assert.Single(list);
        Assert.Equal("b123456789ab", list[0].Id);
        Assert.True(list[0].IsFeatured);
        Assert.True(list[0].IsMine);
        Assert.False(list[0].IsBuiltIn);
        Assert.Equal(42, list[0].SaveCount);
    }

    [Fact]
    public void FilterEquipmentMatchesCategoryEnglishPrefixAndCommunityAlias()
    {
        var warframes = BuildPlazaService.FilterEquipment("战甲", null);
        Assert.NotEmpty(warframes);
        Assert.All(warframes, item => Assert.Equal("战甲", item.Category));

        var companions = BuildPlazaService.FilterEquipment("同伴", null);
        Assert.NotEmpty(companions);
        Assert.All(companions, item => Assert.Equal("同伴", item.Category));

        var byEn = BuildPlazaService.FilterEquipment("战甲", "mira");
        Assert.Contains(byEn, item => item.NameEn == "Mirage");
        Assert.Contains(byEn, item => item.NameEn == "Mirage Prime");
        Assert.All(byEn, item => Assert.Equal("战甲", item.Category));

        var byAlias = BuildPlazaService.FilterEquipment("战甲", "小丑");
        Assert.Contains(byAlias, item => item.NameEn == "Mirage");
        Assert.Contains(byAlias, item => item.NameEn == "Mirage Prime");

        // 切换到主武器分类时，不会出现战甲 Mirage
        var primaryMira = BuildPlazaService.FilterEquipment("主武器", "mira");
        Assert.DoesNotContain(primaryMira, item => item.NameEn == "Mirage");
    }

    [Fact]
    public void QuerySearchesSecondarySheetsEquipmentModsHelminthAndRivens()
    {
        var warframeSlots = BuildSlot.Empty();
        warframeSlots[0] = new BuildSlot(0, "盲怒", Rank: 10);
        var exaltedSlots = BuildSlot.Empty();
        exaltedSlots[0] = new BuildSlot(0, "牺牲 斩铁", Rank: 10);
        var petSlots = BuildSlot.Empty();
        petSlots[0] = new BuildSlot(0, "咬碎", Rank: 10);

        var multiEntry = new PlazaBuildEntry
        {
            Id = "multi-search-test",
            EquipmentEn = "Excalibur Umbra",
            EquipmentZh = "圣剑 Umbra",
            Title = "圣剑 · 显赫刀剑与同伴联动套",
            Category = "战甲",
            MainMods = ["盲怒"],
            SheetCount = 3,
            Sheets =
            [
                new BuildSheet(Guid.NewGuid(), "圣剑 Umbra", BuildLayoutKind.Warframe, warframeSlots, Role: "战甲", ConfigLabel: "配置 A", Helminth: "怒吼（替换 3 技能）", ArchonShards: ["tau红·技能强度", "黄·施法速度"]),
                new BuildSheet(Guid.NewGuid(), "显赫刀剑", BuildLayoutKind.Melee, exaltedSlots, Role: "显赫", Riven: "3正1负：+暴击率 / +暴击伤害 / +攻击速度 / -触发时间"),
                new BuildSheet(Guid.NewGuid(), "铁甲库狛", BuildLayoutKind.Companion, petSlots, Role: "同伴", IncarnonTree: "进化 II: 幻影强化")
            ]
        };

        var source = new[] { multiEntry };
        Assert.Single(BuildPlazaService.Query(source, new PlazaQueryOptions(SearchText: "牺牲 斩铁")));
        Assert.Single(BuildPlazaService.Query(source, new PlazaQueryOptions(SearchText: "咬碎")));
        Assert.Single(BuildPlazaService.Query(source, new PlazaQueryOptions(SearchText: "铁甲库狛")));
        Assert.Single(BuildPlazaService.Query(source, new PlazaQueryOptions(SearchText: "怒吼")));
        Assert.Single(BuildPlazaService.Query(source, new PlazaQueryOptions(SearchText: "tau红")));
        Assert.Single(BuildPlazaService.Query(source, new PlazaQueryOptions(SearchText: "幻影强化")));
        Assert.Single(BuildPlazaService.Query(source, new PlazaQueryOptions(SearchText: "攻击速度")));
        Assert.Empty(BuildPlazaService.Query(source, new PlazaQueryOptions(SearchText: "完全不存在的词条")));
    }

    [Fact]
    public void BuildPlazaDetailWindow_RendersMultiSheetPlanBContextWithoutDuplicateFooterRiven()
    {
        WpfUiTestRunner.Run(() =>
        {
            var wfSlots = BuildSlot.Empty();
            wfSlots[0] = new BuildSlot(0, "盲怒", Rank: 10);
            wfSlots[10] = new BuildSlot(10, "赋能·充沛", Rank: 5);
            var wep1Slots = BuildSlot.Empty();
            wep1Slots[0] = new BuildSlot(0, "镀层 分裂膛室", Rank: 10);
            var wep2Slots = BuildSlot.Empty();
            wep2Slots[0] = new BuildSlot(0, "镀层 扩散", Rank: 10);

            var entry = new PlazaBuildEntry
            {
                Id = "detail-planb-test",
                EquipmentEn = "Mirage Prime",
                EquipmentZh = "Mirage Prime",
                Title = "小丑 · 钢铁整套联动",
                Category = "战甲",
                Summary = "多件整套测试",
                Riven = "3正1负：+暴击率 / +暴击伤害 / +多重射击 / -变焦",
                SheetCount = 3,
                Sheets =
                [
                    new BuildSheet(Guid.NewGuid(), "Mirage Prime", BuildLayoutKind.Warframe, wfSlots, Role: "战甲", ConfigLabel: "配置 A", Helminth: "掠夺（替换 4 技能）", ArchonShards: ["tau红·技能强度", "tau黄·施法速度"]),
                    new BuildSheet(Guid.NewGuid(), "托里德", BuildLayoutKind.Weapon, wep1Slots, Role: "主武器", IncarnonTree: "进化 II: 最终复仇", Riven: "3正1负：+暴击率 / +暴击伤害 / +多重射击 / -变焦"),
                    new BuildSheet(Guid.NewGuid(), "悦音 Prime", BuildLayoutKind.Weapon, wep2Slots, Role: "副武器", Riven: "2正1负：+多重射击 / +暴击伤害 / -装填速度")
                ]
            };

            var win = new WfToolbox.App.Views.BuildPlazaDetailWindow(
                entry,
                equipmentImage: null,
                inventory: null,
                dropCodex: null,
                stockByName: null,
                onSaveToMine: _ => { },
                openMarket: null,
                addToPlanner: null,
                onWithdraw: _ => Task.FromResult((true, "")),
                onReport: (_, _) => Task.FromResult((true, "")));

            Assert.Equal(3, win.SheetsControl.Items.Count);
            // 因为武器卡片内已各自展示了独立紫卡，底部 FooterCard 不再重复展示 RivenRow
            Assert.Equal(System.Windows.Visibility.Collapsed, win.RivenRow.Visibility);
            Assert.Equal(System.Windows.Visibility.Visible, win.SummaryRow.Visibility);
            win.Close();
        });
    }
}

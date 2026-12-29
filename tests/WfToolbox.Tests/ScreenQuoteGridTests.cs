using System.Drawing;
using System.IO;
using System.Text.Json;
using WfToolbox.App.Models;
using WfToolbox.App.Services;
using WfToolbox.App.Views;
using Xunit;

namespace WfToolbox.Tests;

public class ScreenQuoteGridTests
{
    [Fact]
    public void ScreenQuoteUsesInventoryBucketsAndRanksRelicSourcesAcrossTheCatalog()
    {
        var dir = Directory.CreateTempSubdirectory("wf-quote-");
        try
        {
            var market = new MarketService();
            var settings = AppSettings.CreateDefault();
            settings.InventorySyncEnabled = true;
            using var inventory = new LocalInventoryService(settings, market, new AccountMasteryService(settings),
                Path.Combine(dir.FullName, "demo.dat"));
            MarketItemEntry Item(string slug) => market.FindBySlug(slug)!;
            var part = Item("banshee_prime_neuroptics_blueprint");
            Assert.Null(inventory.ScreenOwned(part));
            Assert.All(inventory.ScreenRelicSources(part), source => Assert.Null(source.Stock));
            var barrel = Item("vectis_prime_barrel");
            var relic = Item("axi_h5_relic");
            var mod = Item("serration");
            var arcane = Item("arcane_energize");
            inventory.ApplyInventoryJson(JsonSerializer.Serialize(new
            {
                MiscItems = new[] {
                    new { ItemType = part.GameRef.Replace("Blueprint", "Component"), ItemCount = 1 },
                    new { ItemType = barrel.GameRef, ItemCount = 2 },
                    new { ItemType = relic.GameRef + "Bronze", ItemCount = 3 },
                    new { ItemType = relic.GameRef + "Platinum", ItemCount = 4 },
                    new { ItemType = "/Lotus/Types/Items/MiscItems/OrokinCell", ItemCount = 5 }
                },
                Recipes = new[] { new { ItemType = Item("ash_prime_blueprint").GameRef, ItemCount = 2 } },
                RawUpgrades = new[] { new { ItemType = mod.GameRef, ItemCount = 3 }, new { ItemType = arcane.GameRef, ItemCount = 5 } },
                Upgrades = new[] { new { ItemType = mod.GameRef, UpgradeFingerprint = "{\"lvl\":3}" } }
            }), DateTime.UtcNow, "test");
            Assert.Equal("库存:1（成品1，蓝图0）", inventory.ScreenStockText(part));
            Assert.Equal(0, inventory.GetOverlayHint(part).TradableOwned);
            Assert.Equal(2, inventory.ScreenOwned(Item("ash_prime_blueprint")));
            Assert.Equal(2, inventory.ScreenOwned(barrel));
            Assert.Equal(4, inventory.ScreenOwned(mod));
            Assert.Equal(5, inventory.ScreenOwned(arcane));
            Assert.Equal(7, inventory.ScreenOwned(relic));
            Assert.Equal(5, inventory.CodexOwned(new DropCodexEntry { NameEn = "Orokin Cell" }));
            Assert.Equal(7, inventory.ScreenRelicSources(part).First().Stock);
            Assert.Empty(inventory.ScreenRelicSources(mod));
            var wiki = new DropCodexService(market: market);
            Assert.Equal("虚空遗物", wiki.FindMarketItem(part, market)!.Sources[0].Kind);
            foreach (var item in market.Items.Where(i => i.IsDucatPrimeEquipmentPart))
            {
                var all = market.Relics.Where(r => r.Rewards.Any(p => market.ResolvePartItem(p.PartEn)?.Slug == item.Slug)).ToList();
                var shown = inventory.ScreenRelicSources(item);
                Assert.Equal(Math.Min(2, all.Count), shown.Length);
                Assert.Equal(Math.Min(2, all.Count(r => !r.Vaulted)), shown.Count(r => !r.Vaulted));
                Assert.Equal(shown.OrderBy(r => r.Vaulted).ThenByDescending(r => r.Stock), shown);
            }
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void FindsCitrineBlueprintByItsRelicRewardName()
    {
        var market = new MarketService();
        var codex = new DropCodexService(market: market);
        var part = market.FindBySlug("citrine_prime_neuroptics_blueprint")!;
        var entry = codex.FindMarketItem(part, market);
        Assert.NotNull(entry);
        Assert.Contains(entry.Sources, s => s.Where.Contains("后纪 C12"));
    }

    [Fact]
    public void MultiQuoteSharesRewardRatiosButOnlyRelicRewardsGetRecommendations()
    {
        var part = new MarketItemEntry { Ducats = 65 };
        var price = new MarketPriceResult { Item = part, LowestPlatinum = 30, Top5AvgPlatinum = 31.8 };
        var hit = new RelicOverlayService.RewardQuote(part, price, false, true, null);
        var pending = hit with { Price = null, PricePending = true };
        var loading = RelicOverlayService.BuildOverlayCards([hit, pending], gridQuote: true);
        Assert.DoesNotContain("推荐", loading[0].RecommendBadge);
        Assert.Null(loading[1].Ratio);
        var cards = RelicOverlayService.BuildOverlayCards([hit, hit with { Price = new MarketPriceResult() }], gridQuote: true);
        Assert.True(cards[0].IsGridQuote);
        Assert.All(cards, card => Assert.DoesNotContain("推荐", card.RecommendBadge));
        Assert.Contains("最高白金", RelicOverlayService.BuildOverlayCards([hit])[0].RecommendBadge);
        Assert.Equal(2.2, cards[0].Ratio);
        Assert.Equal("均价 31.8p", cards[0].AveragePriceText);
        Assert.Null(cards[1].Ratio);
        Assert.False(RelicOverlayService.BuildOverlayCards([hit])[0].IsGridQuote);
    }

    [Fact]
    public void ArcaneGridHandlesClientNamesWithoutCountingQuoteOverlays()
    {
        var market = new MarketService();
        var rows = new[] { Line("库存:16", 17, 10), Line("次要·英勇", 17, 46), Line("最低白金", 17, 82),
            Line("次要·英勇", 68, 179, 143), Line("霰弹·逆转", 319, 179, 149),
            Line("近战·灾祸", 574, 179, 145), Line("赋能·转化", 827, 179, 145) };
        var hits = ScreenQuoteGrid.Match(rows, market);
        Assert.Equal(new[] { "secondary_dauntless", "shotgun_chipflip", "melee_scourge", "arcane_transposition" },
            hits.Select(h => h.Item.Slug));
        Assert.Equal("shotgun_chipflip", market.MatchFromOcrText("霰弹枪逆转")?.Slug);
        Assert.Equal("arcane_transposition", market.MatchFromOcrText("赋能·转化")?.Slug);
        var screen = new Rectangle(0, 0, 2560, 1440);
        var boxes = ScreenQuoteGridWindow.Layout(hits.Select(h => h with
            { Bounds = new Rectangle(h.Bounds.X, 200, h.Bounds.Width, 68) }).ToList(), screen, screen);
        Assert.All(boxes, b => Assert.InRange(b.Width, 150, 210));
    }

    private static OcrLineItem Line(string text, int x, int y, int width = 210) =>
        new() { Text = text, Bounds = new Rectangle(x, y, width, 36) };

    [Fact]
    public void PairsWrappedNamesWithinTheirOwnColumnAndKeepsDuplicates()
    {
        var rows = new[] {
            Line("Citrine Prime头", 25, 200), Line("Ember Prime 蓝", 305, 200),
            Line("图", 390, 228, 40), Line("部神经光元蓝图", 24, 230),
            Line("Ember Prime蓝图", 305, 524), Line("2", 14, 316, 30),
            Line("Sevagoth PrimeVauban Prime 系", 600, 200, 500)
        };
        var hits = ScreenQuoteGrid.Match(rows, new MarketService());
        Assert.Equal(new[] { "citrine_prime_neuroptics_blueprint", "ember_prime_blueprint", "ember_prime_blueprint" },
            hits.Select(h => h.Item.Slug));
        Assert.Equal(266, hits[0].Bounds.Bottom);
        Assert.Equal(264, hits[1].Bounds.Bottom);
        Assert.Equal(524, hits[2].Bounds.Top);
    }

    [Fact]
    public void GridUsesPhysicalScreenOffsetAndAlignsShortAndLongNames()
    {
        var screen = new Rectangle(-1920, 0, 1920, 1080);
        var selection = new Rectangle(-1750, 10, 1550, 900);
        var hits = Enumerable.Range(0, 18).Select(i => new ScreenQuoteHit(new MarketItemEntry(),
            new Rectangle(15 + i % 6 * 255, 220 + i / 6 * 280 - i % 2 * 30, 212, 36 + i % 2 * 30))).ToList();
        var boxes = ScreenQuoteGridWindow.Layout(hits, selection, screen);
        Assert.Equal(3, boxes.Select(b => b.Top).Distinct().Count());
        for (int i = 0; i < hits.Count; i++)
        {
            Assert.True(screen.Contains(boxes[i]));
            Assert.Single(boxes, b => b.IntersectsWith(boxes[i]));
            Assert.Equal(selection.X + hits[i].Bounds.X + 106, boxes[i].X + boxes[i].Width / 2);
            Assert.True(boxes[i].Bottom < selection.Y + hits[i].Bounds.Top);
        }
    }

    [Fact]
    public void MatchesThreeLineNamesSingleCharInflatedSecondLineCraftedPartsAndUniqueSuffixDrop()
    {
        var rows = new[] {
            // 3 行折行：Mirage Prime / 头部神经光元蓝 / 图
            new OcrLineItem { Text = "Mirage Prime", Bounds = new Rectangle(326, 164, 197, 32) },
            new OcrLineItem { Text = "头部神经光元蓝", Bounds = new Rectangle(311, 188, 227, 39) },
            new OcrLineItem { Text = "图", Bounds = new Rectangle(401, 212, 48, 48) },
            // 单字膨胀行（Top 差仅 19px，单字框高 55px）：瓦斯托 Prime 枪 / 机
            new OcrLineItem { Text = "瓦斯托 Prime 枪", Bounds = new Rectangle(310, 492, 223, 35) },
            new OcrLineItem { Text = "机", Bounds = new Rectangle(393, 511, 56, 55) },
            // 杜卡德亭已制作战甲部件（无“蓝图”后缀）：Atlas Prime 机 / 体、Banshee Prime / 头部神经光元
            new OcrLineItem { Text = "Atlas Prime 机", Bounds = new Rectangle(600, 182, 207, 38) },
            new OcrLineItem { Text = "体", Bounds = new Rectangle(679, 205, 51, 50) },
            new OcrLineItem { Text = "Banshee Prime", Bounds = new Rectangle(900, 188, 222, 35) },
            new OcrLineItem { Text = "头部神经光元", Bounds = new Rectangle(914, 213, 193, 39) },
            // 末尾单字漏识别（唯一命中）：沙罗之牙 Prime / 刀 -> 沙罗之牙 Prime 刀刃
            new OcrLineItem { Text = "沙罗之牙 Prime", Bounds = new Rectangle(600, 488, 220, 35) },
            new OcrLineItem { Text = "刀", Bounds = new Rectangle(670, 515, 77, 41) },
            // 歧义前缀（枪管/枪机/枪托 3 个候选）：绝不可误配
            new OcrLineItem { Text = "布莱顿 Prime 枪", Bounds = new Rectangle(900, 488, 224, 36) },
        };
        var hits = ScreenQuoteGrid.Match(rows, new MarketService());
        Assert.Equal(
            new[] {
                "mirage_prime_neuroptics_blueprint",
                "atlas_prime_chassis_blueprint",
                "banshee_prime_neuroptics_blueprint",
                "sarofang_prime_blade",
                "vasto_prime_receiver",
            },
            hits.Select(h => h.Item.Slug));
    }
}

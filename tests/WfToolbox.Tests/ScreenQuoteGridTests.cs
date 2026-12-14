using System.Drawing;
using WfToolbox.App.Services;
using WfToolbox.App.Views;
using Xunit;

namespace WfToolbox.Tests;

public class ScreenQuoteGridTests
{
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
}

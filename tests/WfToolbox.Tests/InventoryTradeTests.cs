using System.IO;
using System.Text.Json;
using WfToolbox.App.Models;
using WfToolbox.App.Services;
using WfToolbox.App.Views;
using Xunit;

namespace WfToolbox.Tests;

public class InventoryTradeTests
{
    private static PersonalOrder Order(string type = "sell") =>
        new("order", "item", type, 12, 5, true, null, null, null, null, null, null);

    private static TradeStock Stock(int time, int balance, long count) =>
        new(DateTimeOffset.UnixEpoch.AddSeconds(time), balance, new() { [new("part")] = count });

    [Fact]
    public void OnlyFreshCompleteLiveInventoryCanTriggerTradeSync()
    {
        var dir = Directory.CreateTempSubdirectory("wf-trade-");
        try
        {
            var settings = AppSettings.CreateDefault();
            settings.InventorySyncEnabled = settings.SyncMarketTrades = true;
            var market = new MarketService();
            var part = market.FindBySlug("lex_prime_barrel")!;
            using var inventory = new LocalInventoryService(settings, market, new AccountMasteryService(settings),
                Path.Combine(dir.FullName, "cache.dat"));
            var events = new List<TradeStock?>();
            inventory.TradeStockChanged += events.Add;
            var now = DateTimeOffset.UtcNow;
            string Snapshot(string id) => JsonSerializer.Serialize(new
            {
                LastInventorySync = new Dictionary<string, string> { ["$oid"] = id },
                PremiumCredits = 100, Recipes = Array.Empty<int>(), Upgrades = Array.Empty<int>(),
                RawUpgrades = Array.Empty<int>(), MiscItems = new[] { new { ItemType = part.GameRef, ItemCount = 10 } }
            });
            string Id(DateTimeOffset t) => t.ToUnixTimeSeconds().ToString("x8") + new string('0', 16);
            inventory.ApplyInventoryJson(Snapshot(Id(now)), DateTime.UtcNow, "file");
            inventory.ApplyInventoryJson(Snapshot(Id(now.AddHours(-1))), DateTime.UtcNow, "test", true);
            inventory.ApplyInventoryJson(Snapshot(new string('z', 24)), DateTime.UtcNow, "test", true);
            inventory.ApplyInventoryJson(Snapshot(Id(now)), DateTime.UtcNow, "test", true);
            Assert.Equal(4, events.Count);
            Assert.All(events.Take(3), item => Assert.Null(item));
            Assert.Equal(10, events.Last()!.Counts[new(part.Slug)]);
        }
        finally { dir.Delete(true); }
    }

    [Theory]
    [InlineData("sell", 9, 112, 1)]
    [InlineData("sell", 5, 160, 5)]
    [InlineData("buy", 12, 76, 2)]
    [InlineData("sell", 9, 100, 0)]
    [InlineData("sell", 9, 111, 0)]
    [InlineData("sell", 9, 88, 0)]
    [InlineData("sell", 4, 172, 0)]
    [InlineData("buy", 12, 100, 0)]
    [InlineData("buy", 9, 88, 0)]
    public void RequiresMatchingStockPaymentDirectionAndRemainingQuantity(string type, int count, int balance, int quantity)
    {
        var result = Stock(2, balance, count).Match(Stock(1, 100, 10), [(Order(type), "part")]);
        Assert.Equal(quantity, result?.Single().Quantity ?? 0);
    }

    [Fact]
    public void RejectsDuplicateSnapshotsAndAmbiguousMatches()
    {
        var old = Stock(1, 100, 10);
        var next = Stock(2, 112, 9);
        Assert.Null(next.Match(old with { Time = next.Time }, [(Order(), "part")]));
        Assert.Null(next.Match(old, [(Order(), "part"), (Order() with { Id = "second" }, "part")]));
        Assert.Null(next.Match(old, [(Order() with { Rank = 1 }, "part")]));
        Assert.Null(next.Match(old, [(Order() with { Charges = 2 }, "part")]));
    }

    [Fact]
    public void RequiresExactRelicRefinementAndWholeBatches()
    {
        var old = Stock(1, 100, 10);
        old.Counts[new("relic", Subtype: "radiant")] = 3;
        var next = Stock(2, 112, 10);
        var order = Order() with { PerTrade = 3, Quantity = 6, Subtype = "radiant" };
        Assert.Equal(3, next.Match(old, [(order, "relic")])?.Single().Quantity);
        Assert.Null(next.Match(old, [(order with { Subtype = "intact" }, "relic")]));
        next.Counts[new("relic", Subtype: "radiant")] = 1;
        Assert.Null(next.Match(old, [(order, "relic")]));
    }

    [Theory]
    [InlineData("sell", 112, 124)]
    [InlineData("buy", 88, 76)]
    public void SetRequiresEveryComponentInBothDirections(string side, int one, int two)
    {
        var sets = new Dictionary<string, Dictionary<InventoryQuoteKey, int>>
            { ["demo_set"] = new() { [new("part")] = 1, [new("other")] = 2 } };
        var old = Stock(1, 100, 10);
        int sign = side == "sell" ? -1 : 1;
        var next = Stock(2, one, 10 + sign);
        var order = Order(side);
        Assert.Null(next.Match(old, [(order, "demo_set")], sets));
        old.Counts[new("other")] = 4;
        next.Counts[new("other")] = 4 + sign * 2;
        Assert.Equal(1, next.Match(old, [(order, "demo_set")], sets)?.Single().Quantity);
        next = Stock(2, two, 10 + sign * 2);
        next.Counts[new("other")] = 4 + sign * 4;
        Assert.Equal(2, next.Match(old, [(order, "demo_set")], sets)?.Single().Quantity);
    }

    [Theory]
    [InlineData("sell", 131, -1)]
    [InlineData("buy", 69, 1)]
    public void UniqueBasketOnlyIncludingCompetingSingleAndMultipleOrders(string side, int balance, int sign)
    {
        var old = Stock(1, 100, 10);
        var next = Stock(2, balance, 10 + 2 * sign);
        var a = Order(side);
        var b = a with { Id = "b", Platinum = 7 };
        var c = a with { Id = "c", Platinum = 31 };
        foreach (var slug in new[] { "b", "c" })
        {
            old.Counts[new(slug)] = 1;
            next.Counts[new(slug)] = 1 + sign;
        }
        var result = next.Match(old, [(a, "part"), (b, "b")]);
        Assert.Contains((a, 2), result!);
        Assert.Contains((b, 1), result!);
        Assert.Null(next.Match(old, [(a, "part"), (b, "b"), (c, "c")]));
        Assert.Null(next.Match(old, [(a, "part"), (b, "b"), (c with { Platinum = 7 }, "c")]));
    }

    [Fact]
    public void SetAndLoosePartsCannotSpendTheSameInventoryTwice()
    {
        var sets = new Dictionary<string, Dictionary<InventoryQuoteKey, int>>
            { ["demo_set"] = new() { [new("part")] = 1, [new("other")] = 2 } };
        var old = Stock(1, 100, 10);
        old.Counts[new("other")] = 2;
        var set = Order();
        var part = set with { Id = "p", Platinum = 6 };
        var other = set with { Id = "o", Platinum = 3 };
        Assert.Null(Stock(2, 112, 9).Match(old, [(set, "demo_set"), (part, "part"), (other, "other")], sets));
        Assert.Null(Stock(2, 118, 9).Match(old, [(set, "demo_set"), (part, "part")], sets));
        Assert.Equal(2, Stock(2, 118, 8).Match(old, [(set, "demo_set"), (part, "part")], sets)?.Count);
    }

    [Fact]
    public void FrozenCropUsesOriginalPixelsOnNegativeOriginDesktop()
    {
        using var frame = new System.Drawing.Bitmap(120, 80);
        frame.SetPixel(24, 13, System.Drawing.Color.Purple);
        using var crop = ScreenSelectionWindow.CropFrozen(frame, new(-80, -20, 120, 80), new(-56, -7, 35, 25));
        frame.SetPixel(24, 13, System.Drawing.Color.Blue);
        Assert.Equal(new System.Drawing.Size(35, 25), crop.Size);
        Assert.Equal(System.Drawing.Color.Purple.ToArgb(), crop.GetPixel(0, 0).ToArgb());
    }
}

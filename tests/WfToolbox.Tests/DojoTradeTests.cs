using System.IO;
using System.Text.Json;
using WfToolbox.App.Models;
using WfToolbox.App.Services;
using Xunit;

namespace WfToolbox.Tests;

public class DojoTradeTests
{
    private const string Confirm = "Dialog.lua: Dialog::CreateOkCancel(description=确定接受这项交易？你提供的道具是：";
    private const string Success = "Dialog.lua: Dialog::CreateOk(description=交易成功！, title= leftItem=/Menu/Confirm_Item_Ok)";
    private const string End = ", title= leftItem=/Menu/Confirm_Item_Ok, rightItem=/Menu/Confirm_Item_Cancel)";
    private const string Part = "Garuda Prime 系统 蓝图";

    private static void Feed(DojoTradeReader reader, DateTime time, string give, string receive, bool replay = false)
    {
        foreach (var line in new[] { Confirm, "\r" + give, "\r", "而你将会从 Test 处收到：", "\r" + receive + End })
            Assert.Null(reader.Observe(line, time, replay));
    }

    [Fact]
    public void TwoIdenticalSalesAreDistinctButReplaysAndRepeatedSuccessAreIgnored()
    {
        var reader = new DojoTradeReader();
        var time = DateTime.UtcNow;
        Feed(reader, time, Part, "白金 × 35", true);
        Assert.Null(reader.Observe(Success, time, false));
        foreach (var t in new[] { time, time.AddMinutes(2) })
        {
            Feed(reader, t, Part, "白金 × 35");
            var sale = reader.Observe(Success, t.AddSeconds(3), false)!;
            Assert.True(sale.Sold);
            Assert.Equal(35, sale.Platinum);
            Assert.Equal(Part, sale.Name);
            Assert.Null(reader.Observe(Success, t.AddSeconds(4), false));
        }
    }

    [Fact]
    public void CancelTimeoutAndAmbiguousTradeNeverCloseOrders()
    {
        var reader = new DojoTradeReader();
        var t = DateTime.UtcNow;
        Feed(reader, t, Part, "白金 × 35");
        reader.Observe("Trade.lua: DBG: HudVis 0", t, false);
        Assert.Null(reader.Observe(Success, t, false));
        Feed(reader, t, Part, "白金 × 35");
        Assert.Null(reader.Observe(Success, t.AddMinutes(4), false));
        Feed(reader, t, Part + "\r另一件", "白金 × 35");
        Assert.Null(reader.Observe(Success, t, false));
        Feed(reader, t, "白金 × 70", Part + " × 2");
        var trade = reader.Observe(Success, t.AddSeconds(1), false)!;
        Assert.False(trade.Sold);
        var order = new PersonalOrder("test", "id", "buy", 35, 2, true, null, null, null, null, null, null);
        Assert.Equal(order, trade.Match([order], "id"));
        Assert.Null(trade.Match([order, order with { Id = "another" }], "id"));
        Assert.Null(trade.Match([order with { Platinum = 39 }], "id"));
        Assert.Null(trade.Match([order with { Quantity = 1 }], "id"));
        Assert.Null(trade.Match([order with { Type = "sell" }], "id"));
        Assert.Null(trade.Match([order], "other"));
    }

    [Fact]
    public void ProvisionalStockIsReplacedBySnapshot()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var settings = AppSettings.CreateDefault();
            settings.InventorySyncEnabled = true;
            var market = new MarketService();
            var trade = new DojoTrade(Part, true, 1, 35, DateTime.UtcNow);
            var item = trade.Resolve(market)!;
            using var inv = new LocalInventoryService(settings, market, new AccountMasteryService(settings),
                Path.Combine(dir.FullName, "cache.dat"));
            void Apply(int quantity, int platinum, DateTime time) => inv.ApplyInventoryJson(JsonSerializer.Serialize(new
            {
                PremiumCredits = platinum, Recipes = new[] { new { ItemType = item.GameRef, ItemCount = quantity } }
            }), time, "mock");
            Apply(3, 100, trade.Utc.AddMinutes(-1));
            Assert.True(inv.ApplyDojoTrade(trade, item));
            Assert.Equal(2, inv.ScreenOwned(item));
            Assert.Equal(135, inv.Platinum);
            Apply(2, 135, trade.Utc.AddMinutes(1));
            Assert.False(inv.ApplyDojoTrade(trade, item));
            Assert.Equal(2, inv.ScreenOwned(item));
            Assert.Equal(135, inv.Platinum);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void EnglishWhisperRequiresAnExactNameAndDirection()
    {
        var market = new MarketService();
        Assert.True(MarketWhisper.TryParse("Hi! I want to buy: \"Garuda Prime Systems Blueprint\" for 35 platinum. (warframe.market)", market, out var message));
        Assert.Equal(Part, message!.Item.NameZh);
        Assert.Contains("对方想买", message.Label);
        Assert.True(MarketWhisper.TryParse("I want to sell my Wisp Prime Blueprint for 28 platinum", market, out var sell));
        Assert.Contains("对方想卖", sell!.Label);
        Assert.True(MarketWhisper.TryParse("I want to buy your Garuda Prime Syste for 35 platinum", market, out var unknown));
        Assert.Null(unknown);
        Assert.False(MarketWhisper.TryParse("Garuda Prime", market, out _));
    }
}

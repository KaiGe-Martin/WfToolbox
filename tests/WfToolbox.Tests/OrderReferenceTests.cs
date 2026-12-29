using System.Text.Json;
using WfToolbox.App.Services;
using Xunit;

namespace WfToolbox.Tests;

public class OrderReferenceTests
{
    [Fact]
    public void ReferenceBookRanksByUnitAndIncludesOwnOnlineOrdersOfSameSpec()
    {
        object Offer(string type, int price, int size = 1, int rank = 0, string status = "ingame",
            string name = "other", string subtype = "radiant", bool visible = true, string id = "x") =>
            new { id, type, platinum = price, quantity = 6, perTrade = size, rank, subtype, visible,
                user = new { ingameName = name, status } };
        var rows = Enumerable.Range(10, 7).SelectMany(p => new[] { Offer("sell", p), Offer("buy", p) }).ToList();
        rows.AddRange([Offer("sell", 17, 3, status: "online"), Offer("sell", 1, rank: 5),
            Offer("sell", 1, name: "Me"), Offer("sell", 1, id: "mine"), Offer("sell", 1, visible: false),
            Offer("sell", 1, status: "offline"), Offer("sell", 1, subtype: "intact"), Offer("buy", 45, 6)]);
        var spec = new MarketWatchItem("item", "test", "Test Item", 0, "radiant", null, null, null);
        var (sell, buy) = OrderReference.Parse(JsonSerializer.Serialize(new { data = rows }), spec, "mine", "me");
        Assert.True(sell[0].Own && sell[1].Own);
        Assert.Equal(new[] {1,1,17,10,11}, sell.Select(x => x.Price));
        Assert.Equal(new[] {16,15,14,13,12}, buy.Select(x => x.Price));
        Assert.Contains("/w other Hi! I want to buy: \"Test Item\" for 10 platinum", sell[3].WhisperCommand);
        Assert.Contains("/w other Hi! I want to sell: \"Test Item\" for 16 platinum", buy[0].WhisperCommand);
        Assert.Null(sell[2].ForBatch(1));
        Assert.Equal(34, sell[2].ForBatch(6));
    }
}

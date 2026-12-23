using System.Text.Json;
using WfToolbox.App.Services;
using Xunit;

namespace WfToolbox.Tests;

public class OrderReferenceTests
{
    [Fact]
    public void ReferenceBookRanksByUnitAndOnlyUsesOtherOnlineOrdersOfSameSpec()
    {
        object Offer(string type, int price, int size = 1, int rank = 0, string status = "ingame",
            string name = "other", string subtype = "radiant", bool visible = true, string id = "x") =>
            new { id, type, platinum = price, quantity = 6, perTrade = size, rank, subtype, visible,
                user = new { ingameName = name, status } };
        var rows = Enumerable.Range(10, 7).SelectMany(p => new[] { Offer("sell", p), Offer("buy", p) }).ToList();
        rows.AddRange([Offer("sell", 17, 3, status: "online"), Offer("sell", 1, rank: 5),
            Offer("sell", 1, name: "Me"), Offer("sell", 1, id: "mine"), Offer("sell", 1, visible: false),
            Offer("sell", 1, status: "offline"), Offer("sell", 1, subtype: "intact"), Offer("buy", 45, 6)]);
        var spec = new MarketWatchItem("item", "test", "", 0, "radiant", null, null, null);
        var (sell, buy) = OrderReference.Parse(JsonSerializer.Serialize(new { data = rows }), spec, "mine", "me");
        Assert.Equal(new[] {17,10,11,12,13}, sell.Select(x => x.Price));
        Assert.Equal(new[] {16,15,14,13,12}, buy.Select(x => x.Price));
        Assert.Null(sell[0].ForBatch(1));
        Assert.Equal(34, sell[0].ForBatch(6));
    }
}

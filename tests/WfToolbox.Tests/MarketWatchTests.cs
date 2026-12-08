using WfToolbox.App.Services;
using Xunit;

namespace WfToolbox.Tests;

public class MarketWatchTests
{
    private static MarketSellOrder Sell(string user, int price) => new() { SellerName=user, Platinum=price };
    [Theory]
    [InlineData(25,28)]
    [InlineData(26,null)]
    [InlineData(28,null)]
    public void CompareAgainstCheapestOtherSeller(int price, int? expected)
    {
        var offer = Sell("A",price);
        Assert.Equal(expected,MarketWatchService.OtherPrice([offer,Sell("A",26),Sell("B",28),Sell("C",30)],offer,"Self"));
    }

    [Fact]
    public void SaleWatchRequiresPremiumOverOtherBuyersAndRecentHistory()
    {
        var offer = Sell("Buyer", 44);
        var offers = new[] { offer, Sell("Second", 40), Sell("Third", 39), Sell("MyAccount", 43) };
        Assert.Equal(40, MarketWatchService.OtherPrice(offers, offer, "myaccount", selling: true));
        Assert.Null(MarketWatchService.OtherPrice(offers, Sell("Buyer", 42), "myaccount", selling: true));
        var days = new TradeDay[] { new(DateTime.UtcNow.Date.AddDays(-1), 4, 42) };
        Assert.Equal(42, MarketWatchService.DiscountAverage(44, days, selling:true));
        Assert.Null(MarketWatchService.DiscountAverage(42, days, selling:true));
        var old = System.Text.Json.JsonSerializer.Deserialize<MarketWatchItem>(
            """{"Id":"i","Slug":"lith_a1_relic","Name":"Test"}""")!;
        Assert.False(old.Selling);
        Assert.NotEqual(old, old with { Selling=true });
    }

    [Fact]
    public void RequiresRecentComparableHistoryStrictlyAboveNewPrice()
    {
        Assert.Null(MarketWatchService.DiscountAverage(25,[]));
        var day = DateTime.UtcNow.Date.AddDays(-1);
        Assert.Null(MarketWatchService.DiscountAverage(25,[new(day,5,25)]));
        Assert.Null(MarketWatchService.DiscountAverage(25,[new(day,5,24)]));
        Assert.Equal(27d,MarketWatchService.DiscountAverage(25,[new(day,5,27)]));
    }

    [Fact]
    public void ExcludesOwnOrdersAndRequiresTwoDistinctOtherSellers()
    {
        var offer=Sell("A",25);
        Assert.Null(MarketWatchService.OtherPrice([offer,Sell("B",28),Sell("b",30),Sell("Self",28)],offer,"self"));
        Assert.Null(MarketWatchService.OtherPrice([offer,Sell("B",28),Sell("C",30)],offer,"a"));
    }

    [Fact]
    public void ExactSpecificationIncludesRefinementRankAndQuantity()
    {
        var item=new MarketWatchItem("id","lith_a5_relic","古纪 A5",null,"radiant",null,null,null);
        var o=Sell("A",25);
        Assert.False(item.Matches(o)); o.Subtype="radiant"; Assert.True(item.Matches(o));
        o.PerTrade=6; Assert.False(item.Matches(o));
        o.PerTrade=1; o.Rank=10; Assert.False(item.Matches(o));
        Assert.EndsWith("?subtype=radiant",item.TopUrl());
    }

    [Fact]
    public void TargetPriceMatchingAndSameSpecDistinguishBuySellAndPreserveBackwardsCompatibility()
    {
        Assert.True(MarketWatchService.MatchesTargetPrice(50, 50, selling: false));
        Assert.True(MarketWatchService.MatchesTargetPrice(45, 50, selling: false));
        Assert.False(MarketWatchService.MatchesTargetPrice(51, 50, selling: false));
        Assert.False(MarketWatchService.MatchesTargetPrice(45, null, selling: false));

        Assert.True(MarketWatchService.MatchesTargetPrice(80, 80, selling: true));
        Assert.True(MarketWatchService.MatchesTargetPrice(95, 80, selling: true));
        Assert.False(MarketWatchService.MatchesTargetPrice(79, 80, selling: true));

        var a = new MarketWatchItem("id", "magma_chamber", "熔岩弹膛", 0, null, null, null, null, Selling: false)
            { TargetPrice = 50, SavedPrice = 65 };
        var b = a with { TargetPrice = 45 };
        Assert.True(a.SameSpec(b));
        Assert.Equal("≤ 50p", a.TargetSummary);
        Assert.Equal("≥ 80p", (a with { Selling = true, TargetPrice = 80 }).TargetSummary);
        Assert.Equal("自动捡漏", (a with { TargetPrice = null }).TargetSummary);
    }
}

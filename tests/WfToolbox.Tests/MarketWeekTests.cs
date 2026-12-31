using WfToolbox.App.Services;
using Xunit;

namespace WfToolbox.Tests;

public class MarketWeekTests
{
    private const string Example = """
        {"payload":{"statistics_closed":{"90days":[
          {"datetime":"2026-11-26T00:00:00Z","volume":100,"wa_price":100,"mod_rank":0},
          {"datetime":"2026-11-27T00:00:00Z","volume":1,"wa_price":4,"mod_rank":0},
          {"datetime":"2026-12-03T00:00:00Z","volume":3,"wa_price":8,"mod_rank":0},
          {"datetime":"2026-12-03T00:00:00Z","volume":5,"wa_price":40,"mod_rank":10},
          {"datetime":"2026-12-03T00:00:00Z","volume":0,"wa_price":200,"mod_rank":0},
          {"datetime":"2026-12-03T00:00:00Z","volume":3,"wa_price":15,"subtype":"radiant"},
          {"datetime":"2026-12-04T00:00:00Z","volume":200,"wa_price":1,"mod_rank":0}
        ]}}}
        """;

    [Fact]
    public void ClosedWeekMatchesOfferAndWeightsTradedVolume()
    {
        var days = MarketTradeWeek.Parse(Example, new DateTime(2026, 12, 4), new MarketSellOrder { Rank = 0, Subtype = "regular" });
        Assert.Equal(2, days.Count);
        Assert.Equal(3, MarketTradeWeek.Parse(Example, new DateTime(2026, 12, 4), new MarketSellOrder { Rank = 0 }, 30).Count);
        Assert.Equal(7, MarketTradeWeek.Average(days));
    }

    [Fact]
    public void MissingRankAndDifferentRefinementsAreNotComparable()
    {
        var today = new DateTime(2026, 12, 4);
        Assert.Empty(MarketTradeWeek.Parse(Example, today, new MarketSellOrder { Rank = 5 }));
        Assert.Empty(MarketTradeWeek.Parse(Example, today, new MarketSellOrder { Subtype = "intact" }));
        Assert.Equal(15, MarketTradeWeek.Parse(Example, today, new MarketSellOrder { Subtype = "radiant" }).Single().Price);
    }
}

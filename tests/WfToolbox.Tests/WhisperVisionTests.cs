using WfToolbox.App.Services;
using Xunit;

namespace WfToolbox.Tests;

public class WhisperVisionTests
{
    private static readonly MarketService Market = new();
    private static OcrLineItem Line(string text, int y, int x = 0) =>
        new() { Text = text, Bounds = new(x, y, 150, 24) };

    [Fact]
    public void SenderAndOrderRemainBoundAcrossSplitBoxesAndWrappedLines()
    {
        var lines = new[] {
            Line("Other: Hi! I want to buy your Wisp Prime Blueprint for 28 platinum", 10),
            Line("Hi! I want to buy: 2 x \"Garuda Prime", 40, 170),
            Line("[03:11] DemoBuyer:", 42),
            Line("Systems Blueprint\" for 70 platinum. (warframe.market)", 69)
        };
        var message = WhisperVision.Match(lines, "DemoBuyer", Market)!;
        Assert.Equal("garuda_prime_systems_blueprint", message.Item.Slug);
        Assert.Equal(2, message.Quantity);
        Assert.Equal(70, message.Platinum);
        Assert.True(message.Buying);
        Assert.Equal(28, WhisperVision.Match(lines, "Other", Market)!.Platinum);
        Assert.Null(WhisperVision.Match(lines, "Demo", Market));
    }

    [Fact]
    public void DefaultOneAndSellDirection()
    {
        var message = WhisperVision.Match([Line("Buyer: Hi! I want to sell my Wisp Prime Blueprint for 28 platinum", 10)], "Buyer", Market)!;
        Assert.Equal(1, message.Quantity);
        Assert.False(message.Buying);
    }

    [Fact]
    public void IgnoreTabLabelsOtherPlayersAndStaleOrIncompleteOrders()
    {
        const string order = "Hi! I want to buy your Wisp Prime Blueprint for 28 platinum";
        Assert.Null(WhisperVision.Match([Line("Buyer", 0), Line(order, 26)], "Buyer", Market));
        Assert.Null(WhisperVision.Match([Line("Buyer: hi", 0), Line("Other: " + order, 26)], "Buyer", Market));
        Assert.Null(WhisperVision.Match([Line("Buyer: " + order, 0), Line("Buyer: thanks", 26)], "Buyer", Market));
        Assert.Null(WhisperVision.Match([Line("Buyer: " + order.Split(" for")[0], 0), Line("for 28 platinum", 140)], "Buyer", Market));
    }
}

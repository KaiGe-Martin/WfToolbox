using System.Text.Json;
using WfToolbox.App.Services;
using Xunit;

namespace WfToolbox.Tests;

public class LichAuctionTests
{
    [Theory]
    [InlineData("", 25, 60)]
    [InlineData("25％", 25, 25)]
    [InlineData("60%", 60, 60)]
    [InlineData("40-50", 40, 50)]
    [InlineData("35% 至 42%", 35, 42)]
    public void AcceptsExactAndRange(string input, int min, int max) =>
        Assert.Equal((min, max), LichAuctionQuery.DamageRange(input));

    [Theory]
    [InlineData("24")]
    [InlineData("61")]
    [InlineData("50-40")]
    [InlineData("50-")]
    [InlineData("4%5")]
    [InlineData("35-45-55")]
    public void InvalidDamageDoesNotBroadenSearch(string input) =>
        Assert.Throws<ArgumentException>(() => LichAuctionQuery.DamageRange(input));

    [Fact]
    public void SendsOnlySelectedFilters()
    {
        var query = new LichAuctionQuery(LichCategory.Sister, "tenet_detron", "magnetic", 45, 45, false);
        Assert.EndsWith("type=sister&weapon_url_name=tenet_detron&sort_by=price_asc&element=magnetic&damage_min=45&damage_max=45&having_ephemera=false", query.Url());
        Assert.Throws<ArgumentException>(() => (query with { Category = LichCategory.Lich }).Url());
        Assert.EndsWith("type=lich&weapon_url_name=kuva_bramma&sort_by=price_asc",
            new LichAuctionQuery(LichCategory.Lich, "kuva_bramma", null, 25, 60, null).Url());
    }

    [Fact]
    public void ExcludesUnavailableAndMismatchedRowsAndKeepsStartingBidsSeparate()
    {
        var query = new LichAuctionQuery(LichCategory.Lich, "kuva_bramma", "toxin", 40, 50, true);
        var item = new { type = "lich", weapon_url_name = "kuva_bramma", element = "toxin", damage = 50, having_ephemera = true };
        var sale = new { visible = true, closed = false, @private = false, owner = new { status = "ingame" },
            is_direct_sell = true, starting_price = 80, buyout_price = (int?)80, item };
        var bid = sale with { is_direct_sell = false, starting_price = 1, buyout_price = null };
        object[] auctions =
        [
            bid, sale, bid with { buyout_price = 60, owner = new { status = "online" } },
            sale with { owner = new { status = "offline" }, starting_price = 90, buyout_price = 90 },
            sale with { closed = true }, sale with { visible = false }, sale with { @private = true },
            sale with { item = item with { element = "heat" } }, sale with { item = item with { damage = 39 } },
            sale with { item = item with { weapon_url_name = "kuva_nukor" } }, sale with { item = item with { type = "sister" } },
            sale with { item = item with { having_ephemera = false } }, new { }
        ];
        var (offers, returned) = query.Parse(JsonSerializer.Serialize(new { payload = new { auctions } }));
        Assert.Equal(auctions.Length, returned);
        Assert.Equal(new int?[] { 60, 80, 90, null }, offers.Select(x => x.Price));
        Assert.Equal("买断 60p", offers[0].Quote);
        Assert.Equal("直售 80p", offers[1].Quote);
        Assert.Equal("离线", offers[2].Activity);
        Assert.Contains("起拍 1p", offers[3].Details);
        Assert.Throws<JsonException>(() => query.Parse("{}"));
    }
}

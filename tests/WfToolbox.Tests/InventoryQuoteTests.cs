using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using WfToolbox.App.Services;
using Xunit;

namespace WfToolbox.Tests;

public class InventoryQuoteTests
{
    [Fact]
    public void FullOrderBookKeepsRanksAndRefinementsSeparate()
    {
        using var document = JsonDocument.Parse("""
        {"data":[
            {"type":"sell","platinum":21,"perTrade":3,"rank":0,"user":{"status":"ingame"}},
            {"type":"sell","platinum":7,"rank":0,"user":{"status":"online"}},
            {"type":"sell","platinum":1,"rank":0,"user":{"status":"offline"}},
            {"type":"buy","platinum":2,"rank":5,"user":{"status":"ingame"}},
            {"type":"sell","platinum":180,"rank":5,"user":{"status":"ingame"}},
            {"type":"sell","platinum":10,"perTrade":3,"subtype":"intact","user":{"status":"ingame"}},
            {"type":"sell","platinum":16,"perTrade":2,"subtype":"radiant","user":{"status":"online"}}
        ]}
        """);
        InventoryQuoteKey[] keys = [new("sample", 0), new("sample", 5), new("sample", 3),
            new("sample", Subtype: "intact"), new("sample", Subtype: "radiant")];
        var quotes = InventoryQuoteService.ReadQuotes(document.RootElement, keys, full: true, DateTimeOffset.UtcNow);

        Assert.Equal(new decimal?[] { 7, 180, null, 3.33m, 8 }, quotes.Select(q => q.Price));
        Assert.Equal(new[] { 1, 1, 1, 3, 2 }, quotes.Select(q => q.PerTrade));
    }

    [Fact]
    public void EmptySellSideIsCachedButInvalidEnvelopeDoesNotReplacePrice()
    {
        InventoryQuoteKey[] keys = [new("sample")];
        using var noSales = JsonDocument.Parse("""{"data":{"sell":[],"buy":[]}}""");
        using var failure = JsonDocument.Parse("""{"data":null,"error":{"request":["temporary"]}}""");
        var now = DateTimeOffset.UtcNow;
        var quote = Assert.Single(InventoryQuoteService.ReadQuotes(noSales.RootElement, keys, full: false, now));
        Assert.Null(quote.Price);
        Assert.Equal(now, quote.CheckedAt);
        Assert.Throws<JsonException>(() => InventoryQuoteService.ReadQuotes(failure.RootElement, keys, full: false, now));
    }

    [Fact]
    public async Task PriceCachePersistsQuotesAndManualCooldown()
    {
        var dir = Directory.CreateTempSubdirectory("wf-price-cache-test-");
        try
        {
            var path = Path.Combine(dir.FullName, "quotes.json");
            var now = DateTimeOffset.UtcNow;
            var service = new InventoryQuoteService(path) { LastManualRefresh = now };
            var current = new InventoryQuote(new("sample", 0), 4.5m, now, 2);
            service.Update([current, new InventoryQuote(new("old"), 4, now.AddDays(-8))]);
            await service.SaveAsync();

            var cache = await new InventoryQuoteService(path).LoadAsync();
            Assert.Equal(now, cache.LastManualRefresh);
            Assert.Equal(current, Assert.Single(cache.Quotes));
        }
        finally { dir.Delete(recursive: true); }
    }

    [Fact]
    public void MarketCooldownUsesServerRetryHeaderAndHasDefault()
    {
        using var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
        Assert.Equal(TimeSpan.FromMinutes(1), MarketHttp.GetRetryDelay(response));
        response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(15));
        Assert.Equal(TimeSpan.FromSeconds(15), MarketHttp.GetRetryDelay(response));
    }
}

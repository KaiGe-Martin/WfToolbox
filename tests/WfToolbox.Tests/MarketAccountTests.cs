using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using WfToolbox.App.Services;
using Xunit;

namespace WfToolbox.Tests;

public class MarketAccountTests
{
    private sealed class MarketStub : HttpMessageHandler
    {
        public List<(HttpMethod Method, string Path, string? Auth, string Body)> Calls { get; } = new();
        public bool Expired { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var path = request.RequestUri!.AbsolutePath;
            Calls.Add((request.Method, path, request.Headers.Authorization?.ToString(),
                request.Content == null ? "" : await request.Content.ReadAsStringAsync(token)));
            var response = new HttpResponseMessage(HttpStatusCode.OK);
            var data = path switch
            {
                "/v2/item/example_set/set" => """{"items":[{"slug":"example_set","setRoot":true},{"slug":"blueprint","setRoot":false,"quantityInSet":1},{"slug":"barrel","setRoot":false,"quantityInSet":2}]}""",
                "/v2/me" => """{"ingameName":"Test Tenno"}""",
                "/v2/items" => """[{"id":"i","slug":"lith_a1_relic","bulkTradable":true,"subtypes":["radiant"]}]""",
                "/v2/orders/my" => """[{"id":"o","itemId":"i","type":"sell","platinum":5,"quantity":2,"visible":false,"subtype":"radiant"}]""",
                _ => "{}"
            };
            if (path == "/v1/auth/signin") response.Headers.TryAddWithoutValidation("Authorization", "JWT demo");
            if (Expired) response.StatusCode = HttpStatusCode.Unauthorized;
            response.Content = new StringContent("{\"data\":" + data + "}", Encoding.UTF8, "application/json");
            if (path == "/v1/auctions/create")
                response.Content = new StringContent("""{"payload":{"auction":{"id":"test-listing"}}}""");
            return response;
        }
    }

    [Fact]
    public async Task TradeSetUsesMarketPartsAndQuantityWithoutCredentials()
    {
        var stub = new MarketStub();
        using var http = new HttpClient(stub);
        var account = new MarketAccountService(http);
        await account.RestoreTokenAsync("demo");
        var parts = await account.SetPartsAsync("example_set");
        Assert.Equal(2, parts.Count);
        Assert.Equal(2, parts[new("barrel")]);
        Assert.Equal(1, parts[new("blueprint")]);
        Assert.Same(parts, await account.SetPartsAsync("example_set"));
        Assert.Null(Assert.Single(stub.Calls, c => c.Path.EndsWith("/set")).Auth);
    }

    [Fact]
    public async Task MatchedTradeChecksLatestOrderAndAccountBeforeClosingExactlyOne()
    {
        var stub = new MarketStub();
        using var http = new HttpClient(stub);
        var account = new MarketAccountService(http);
        await account.RestoreTokenAsync("demo");
        var order = Assert.Single(await account.OrdersAsync());
        Assert.False(await account.CloseMatchedOrderAsync(order with { Quantity = 1 }, 1, () => true));
        Assert.False(await account.CloseMatchedOrderAsync(order with { Platinum = 9 }, 1, () => true));
        Assert.False(await account.CloseMatchedOrderAsync(order, 1, () => false));
        Assert.False(await account.CloseMatchedOrderAsync(order, 1, () => true, [order, order with { Id = "other" }]));
        Assert.True(await account.CloseMatchedOrderAsync(order, 1, () => true, [order]));
        var post = Assert.Single(stub.Calls, c => c.Method == HttpMethod.Post);
        Assert.Equal("/v2/order/o/close", post.Path);
        Assert.Equal("""{"quantity":1}""", post.Body);
    }

    [Theory]
    [InlineData("lich", "kuva_bramma", "hatred_of_corpus", 25, false, 100, 0)]
    [InlineData("sister", "tenet_detron", "hatred_of_grineer", 60, true, 160, 3)]
    [InlineData("sister", "tenet_quanta", "none", 45, false, null, 0)]
    public async Task LichListingsUseCorrectAuctionFieldsAndRequireLogin(string type, string weapon, string quirk,
        int damage, bool hidden, int? buyout, int reputation)
    {
        var stub = new MarketStub();
        using var http = new HttpClient(stub);
        var account = new MarketAccountService(http);
        var listing = new LichListing(type == "lich" ? LichCategory.Lich : LichCategory.Sister,
            weapon, "magnetic", true, damage, quirk, 100, buyout, reputation, hidden, "备注");
        await Assert.ThrowsAsync<InvalidOperationException>(() => account.ListLichAsync(listing));
        Assert.Empty(stub.Calls);
        await account.RestoreTokenAsync("demo");
        await account.ListLichAsync(listing);
        var call = Assert.Single(stub.Calls, c => c.Method == HttpMethod.Post);
        Assert.Equal("/v1/auctions/create", call.Path);
        Assert.Equal("JWT demo", call.Auth);
        using var json = JsonDocument.Parse(call.Body);
        var body = json.RootElement;
        Assert.Equal(100, body.GetProperty("starting_price").GetInt32());
        Assert.Equal(buyout, body.GetProperty("buyout_price").Deserialize<int?>());
        Assert.Equal(hidden, body.GetProperty("private").GetBoolean());
        Assert.Equal(reputation, body.GetProperty("minimal_reputation").GetInt32());
        Assert.Equal("备注", body.GetProperty("note").GetString());
        var item = body.GetProperty("item");
        Assert.Equal(type, item.GetProperty("type").GetString());
        Assert.Equal(weapon, item.GetProperty("weapon_url_name").GetString());
        Assert.Equal(quirk, item.GetProperty("quirk").GetString());
        Assert.Equal("magnetic", item.GetProperty("element").GetString());
        Assert.Equal(damage, item.GetProperty("damage").GetInt32());
        Assert.True(item.GetProperty("having_ephemera").GetBoolean());
    }

    [Fact]
    public void LichListingRejectsMixedCategoriesAndInvalidValues()
    {
        var listing = new LichListing(LichCategory.Lich, "kuva_ghoulsaw", "toxin", false, 50,
            "none", 30, null, 0, false, "");
        Assert.Equal(21, LichCategory.Lich.Weapons.Count);
        Assert.Equal(11, LichCategory.Sister.Weapons.Count);
        Assert.Equal(7, LichCategory.Elements.Count);
        Assert.Equal(20, LichCategory.Sister.Quirks.Count);
        Assert.Equal(20, LichCategory.Lich.Quirks.Count);
        foreach (var invalid in new[]
        {
            listing with { Weapon = "tenet_detron" }, listing with { Quirk = "hatred_of_grineer" },
            listing with { Element = "gas" }, listing with { Damage = 24 }, listing with { Damage = 61 },
            listing with { Start = 0 }, listing with { Buyout = 29 }, listing with { Reputation = -1 },
            listing with { Note = new string('a', 201) }
        }) Assert.Throws<ArgumentException>(() => invalid.Payload());
    }

    [Fact]
    public async Task RivenListingRequiresLoginAndPostsSignedStatsAndFactionFactorsOnce()
    {
        var stub = new MarketStub();
        using var http = new HttpClient(stub);
        var account = new MarketAccountService(http);
        var analyzer = new RivenAnalyzerService();
        RivenAttrEntry Attr(string slug) => analyzer.Attributes.Single(a => a.Slug == slug);
        var listing = new RivenListing("verglas", "Critatis", 13, 8, 217, "madurai",
            [(123.4, Attr("critical_chance"), false), (90.5, Attr("critical_damage"), false),
             (-5, Attr("damage_vs_infested"), true)], 330, 330, "");
        await Assert.ThrowsAsync<InvalidOperationException>(() => account.ListRivenAsync(listing));
        Assert.Empty(stub.Calls);
        await account.RestoreTokenAsync("demo");
        await account.ListRivenAsync(listing);
        var call = Assert.Single(stub.Calls, c => c.Method == HttpMethod.Post);
        Assert.Equal("/v1/auctions/create", call.Path);
        Assert.Equal("JWT demo", call.Auth);
        using var json = JsonDocument.Parse(call.Body);
        var body = json.RootElement;
        Assert.Equal(330, body.GetProperty("starting_price").GetInt32());
        Assert.Equal(330, body.GetProperty("buyout_price").GetInt32());
        var item = body.GetProperty("item");
        Assert.Equal(217, item.GetProperty("re_rolls").GetInt32());
        Assert.Equal("madurai", item.GetProperty("polarity").GetString());
        var negative = item.GetProperty("attributes")[2];
        Assert.False(negative.GetProperty("positive").GetBoolean());
        Assert.Equal(0.95, negative.GetProperty("value").GetDouble());
    }

    [Theory]
    [InlineData("damage_vs_infested", "multiply", 0.95, false, "×0.95")]
    [InlineData("recoil", "percent", 8.8, false, "+8.8")]
    [InlineData("critical_damage", "percent", -104.7, false, "-104.7")]
    [InlineData("multishot", "percent", 109.7, true, "+109.7")]
    public void AuctionInputsKeepCardUnitsAndSigns(string slug, string unit, double value, bool positive, string input)
    {
        var stat = RivenAuctionStat.FromMarket(slug, "词条", unit, value, positive);
        Assert.Equal(input, stat.Input);
        Assert.Equal(positive, stat.IsPositive);
        Assert.Equal(input + (unit == "percent" ? "%" : "") + " 词条", stat.TextZh);
    }

    [Fact]
    public void OnlyRivenPolaritiesUseBuildIcons()
    {
        Assert.Equal("V", RivenCardDetails.Symbol("madurai")?.Value);
        Assert.Equal("D", RivenCardDetails.Symbol("vazarin")?.Value);
        Assert.Equal("—", RivenCardDetails.Symbol("naramon")?.Value);
        Assert.Null(RivenCardDetails.Symbol("unknown"));
        Assert.Null(RivenCardDetails.Symbol("umbra"));
        Assert.All(RivenCardDetails.Choices, p => Assert.Contains("Assets/Polarities/", p.Icon));
    }

    [Fact]
    public void ImportedVerglasKeepsDecimalAndNegativeAndGeneratesCardName()
    {
        var analyzer = new RivenAnalyzerService();
        var report = analyzer.AnalyzeRivenLines(["冰淞 Visi-satitox", "+203.1%伤害", "+109.7% 多重射击", "+99.9%毒素伤害", "-104.7% 暴击伤害"]);
        Assert.Equal("verglas", report!.Weapon.Slug);
        Assert.Equal(new[] { 203.1, 109.7, 99.9, -104.7 }, report.Stats.Select(s => s.RawValue));
        Assert.True(report.Stats.Last().IsCurse);
        var buffs = report.Stats.Where(s => !s.IsCurse).Select(s => analyzer.Attributes.Single(a => a.Slug == s.AttrSlug)).ToArray();
        Assert.Equal("Visi-satitox", RivenListing.Names(buffs).First());
    }

    [Fact]
    public async Task SessionReadsAndManagesOneOrderWithoutLeakingCredentialsToCatalog()
    {
        var stub = new MarketStub();
        using var http = new HttpClient(stub);
        var account = new MarketAccountService(http);
        Assert.Equal("Test Tenno", await account.SignInAsync("test@example.invalid", "test-only"));
        Assert.Equal("JWT", stub.Calls[0].Auth);
        Assert.Equal("Bearer demo", stub.Calls[1].Auth);
        var item = Assert.Single(await account.CatalogAsync());
        Assert.Null(stub.Calls[^1].Auth);
        var order = Assert.Single(await account.OrdersAsync());
        Assert.False(order.Visible);
        await account.CreateAsync(item, "sell", 5, 2, "radiant", 0, 0, 0, 0, 1);
        var create = stub.Calls[^1];
        Assert.Equal((HttpMethod.Post, "/v2/order"), (create.Method, create.Path));
        using var json = JsonDocument.Parse(create.Body);
        Assert.Equal("radiant", json.RootElement.GetProperty("subtype").GetString());
        Assert.True(json.RootElement.GetProperty("visible").GetBoolean());
        Assert.False(json.RootElement.TryGetProperty("rank", out _));
        await account.ChangePriceAsync(order.Id, 8);
        Assert.Equal((HttpMethod.Patch, "/v2/order/o", "{\"platinum\":8}"),
            (stub.Calls[^1].Method, stub.Calls[^1].Path, stub.Calls[^1].Body));
        await account.SetVisibleAsync(order.Id, false);
        Assert.Equal("{\"visible\":false}", stub.Calls[^1].Body);
        await account.SetVisibleAsync(order.Id, true);
        Assert.Equal("{\"visible\":true}", stub.Calls[^1].Body);
        await account.EditOrderAsync(order.Id, 9, 3);
        Assert.Equal((HttpMethod.Patch, "/v2/order/o", "{\"platinum\":9,\"quantity\":3}"),
            (stub.Calls[^1].Method, stub.Calls[^1].Path, stub.Calls[^1].Body));
        await account.EditOrderAsync(order.Id, 30, 6, 3);
        Assert.Equal((HttpMethod.Patch, "/v2/order/o", "{\"platinum\":30,\"quantity\":6,\"perTrade\":3}"),
            (stub.Calls[^1].Method, stub.Calls[^1].Path, stub.Calls[^1].Body));
        await account.EditOrderAsync(order.Id, 10, 6, 1);
        Assert.Contains("\"perTrade\":1", stub.Calls[^1].Body);
        int beforeInvalid = stub.Calls.Count;
        await Assert.ThrowsAsync<ArgumentException>(() => account.EditOrderAsync(order.Id, 30, 5, 3));
        await Assert.ThrowsAsync<ArgumentException>(() => account.EditOrderAsync(order.Id, 30, 7, 7));
        Assert.Equal(beforeInvalid, stub.Calls.Count);
        await account.CloseOrderAsync(order.Id, 1);
        Assert.Equal((HttpMethod.Post, "/v2/order/o/close", "{\"quantity\":1}"),
            (stub.Calls[^1].Method, stub.Calls[^1].Path, stub.Calls[^1].Body));
        await account.DeleteOrderAsync(order.Id);
        Assert.Equal((HttpMethod.Delete, "/v2/order/o"), (stub.Calls[^1].Method, stub.Calls[^1].Path));
        var count = stub.Calls.Count;
        await Assert.ThrowsAsync<ArgumentException>(() => account.CreateAsync(item, "buy", 5, 3, "radiant", 0, 0, 0, 0, 2));
        Assert.Equal(count, stub.Calls.Count);
        stub.Expired = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() => account.OrdersAsync());
        Assert.False(account.Connected);
        count = stub.Calls.Count;
        await Assert.ThrowsAsync<InvalidOperationException>(() => account.ChangePriceAsync(order.Id, 2));
        Assert.Equal(count, stub.Calls.Count);
    }

    [Fact]
    public async Task SessionStoreEncryptsLocallyAndAutoRestoresOrSilentlyReauthenticatesOnExpiry()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"wfm-session-{Guid.NewGuid():N}.dat");
        try
        {
            var store = new MarketSessionStore(tempFile);
            var stub = new MarketStub();
            using var http = new HttpClient(stub);
            var account = new MarketAccountService(http);
            account.AttachSessionStore(store);

            Assert.Equal("Test Tenno", await account.SignInAsync("tenno@example.invalid", "secret-pass"));
            account.PersistSession("tenno@example.invalid", "secret-pass", rememberCredentials: true);

            // Stored file must be encrypted (not plaintext)
            var rawBytes = File.ReadAllText(tempFile);
            Assert.DoesNotContain("secret-pass", rawBytes);
            Assert.DoesNotContain("tenno@example.invalid", rawBytes);

            // Layer 1: New service restores directly via saved JWT without calling /v1/auth/signin
            var callsBefore = stub.Calls.Count;
            var restored = new MarketAccountService(http);
            restored.AttachSessionStore(store);
            Assert.Equal("Test Tenno", await restored.TryAutoSignInAsync());
            Assert.True(restored.Connected);
            Assert.DoesNotContain(stub.Calls.Skip(callsBefore), c => c.Path == "/v1/auth/signin");

            // Layer 2: Expired token triggers silent re-login using DPAPI-saved credentials
            store.Save(new SavedMarketSession("stale-token", "tenno@example.invalid", "secret-pass", true));
            var reauthCalls = stub.Calls.Count;
            var expiredHandler = new MarketStub();
            using var http2 = new HttpClient(expiredHandler);
            var reauthAccount = new MarketAccountService(http2);
            reauthAccount.AttachSessionStore(store);
            Assert.Equal("Test Tenno", await reauthAccount.TryAutoSignInAsync());
            Assert.True(reauthAccount.Connected);

            // Clearing session removes file completely
            reauthAccount.ClearSavedSession();
            Assert.False(File.Exists(tempFile));
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }
}

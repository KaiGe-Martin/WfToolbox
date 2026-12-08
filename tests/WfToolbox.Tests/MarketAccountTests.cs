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
                "/v2/me" => """{"ingameName":"Test Tenno"}""",
                "/v2/items" => """[{"id":"i","slug":"lith_a1_relic","bulkTradable":true,"subtypes":["radiant"]}]""",
                "/v2/orders/my" => """[{"id":"o","itemId":"i","type":"sell","platinum":5,"quantity":2,"visible":false,"subtype":"radiant"}]""",
                _ => "{}"
            };
            if (path == "/v1/auth/signin") response.Headers.TryAddWithoutValidation("Authorization", "JWT demo");
            if (Expired) response.StatusCode = HttpStatusCode.Unauthorized;
            response.Content = new StringContent("{\"data\":" + data + "}", Encoding.UTF8, "application/json");
            return response;
        }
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
}

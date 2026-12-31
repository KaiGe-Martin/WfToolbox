using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace WfToolbox.App.Services;

public record OrderItem(string Id, string Slug, int? MaxRank, int? MaxCharges, int? MaxAmberStars,
    int? MaxCyanStars, bool BulkTradable, string[]? Subtypes);

public record PersonalOrder(string Id, string ItemId, string Type, int Platinum, int Quantity, bool Visible,
    int? Rank, int? Charges, string? Subtype, int? AmberStars, int? CyanStars, int? PerTrade);

public sealed class MarketAccountService(HttpClient http)
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
    private string? _token;
    private MarketSessionStore? _sessionStore;
    public bool Connected => _token != null;
    internal string? CurrentToken => _token;

    internal void AttachSessionStore(MarketSessionStore store) => _sessionStore = store;

    internal Task ConnectPresenceAsync(MarketPresence presence) =>
        presence.ConnectAsync(_token ?? throw new InvalidOperationException("请先登录 Warframe Market。"));

    public void Disconnect() => _token = null;

    internal void ClearSavedSession() => _sessionStore?.Clear();

    public async Task<string> RestoreTokenAsync(string token)
    {
        Disconnect();
        if (string.IsNullOrWhiteSpace(token))
            throw new InvalidOperationException("缺少可用登录令牌。");
        _token = token;
        try
        {
            var me = await SendAsync(HttpMethod.Get, "me", allowReauth: false);
            return me.GetProperty("ingameName").GetString() ?? throw new JsonException();
        }
        catch
        {
            Disconnect();
            throw;
        }
    }

    internal async Task<string?> TryAutoSignInAsync()
    {
        var saved = _sessionStore?.Load();
        if (saved == null) return null;

        if (!string.IsNullOrWhiteSpace(saved.Token))
        {
            try
            {
                return await RestoreTokenAsync(saved.Token);
            }
            catch
            {
                // 令牌已失效或被服务端撤销，继续尝试使用本地加密凭据自动重登
            }
        }

        if (saved.RememberCredentials &&
            !string.IsNullOrWhiteSpace(saved.Email) &&
            !string.IsNullOrWhiteSpace(saved.Password))
        {
            try
            {
                var name = await SignInAsync(saved.Email, saved.Password);
                _sessionStore?.Save(new SavedMarketSession(_token, saved.Email, saved.Password, true));
                return name;
            }
            catch (InvalidOperationException ex) when (ex.Message.Contains("登录信息无效", StringComparison.Ordinal))
            {
                // 账号密码已在官网变更，清除失效凭据避免重复尝试
                _sessionStore?.Clear();
            }
        }

        return null;
    }

    internal void PersistSession(string? email, string? password, bool rememberCredentials)
    {
        if (_sessionStore == null || string.IsNullOrWhiteSpace(_token)) return;
        _sessionStore.Save(rememberCredentials
            ? new SavedMarketSession(_token, email, password, true)
            : new SavedMarketSession(_token, null, null, false));
    }

    public async Task<string> SignInAsync(string email, string password)
    {
        Disconnect();
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.warframe.market/v1/auth/signin");
        request.Headers.Authorization = new AuthenticationHeaderValue("JWT");
        request.Content = JsonContent.Create(new { email, password, device_id = "WfToolbox", auth_type = "header" });
        using var response = await http.SendAsync(request);
        if (!response.IsSuccessStatusCode)
            throw Failure(response.StatusCode);
        if (!response.Headers.TryGetValues("Authorization", out var headers) ||
            !AuthenticationHeaderValue.TryParse(headers.FirstOrDefault(), out var auth) ||
            !auth.Scheme.Equals("JWT", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(auth.Parameter))
            throw new InvalidOperationException("Market 未返回可用登录令牌。");

        _token = auth.Parameter;
        try
        {
            var me = await SendAsync(HttpMethod.Get, "me", allowReauth: false);
            return me.GetProperty("ingameName").GetString() ?? throw new JsonException();
        }
        catch
        {
            Disconnect();
            throw;
        }
    }

    internal Task ListRivenAsync(RivenListing listing) => CreateAuctionAsync(listing.Payload());
    internal Task ListLichAsync(LichListing listing) => CreateAuctionAsync(listing.Payload());

    private async Task CreateAuctionAsync(object body)
    {
        if (!Connected) throw new InvalidOperationException("请先登录 Warframe Market。");
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.warframe.market/v1/auctions/create");
        request.Headers.Authorization = new AuthenticationHeaderValue("JWT", _token);
        request.Content = JsonContent.Create(body);
        using var response = await http.SendAsync(request);
        if (!response.IsSuccessStatusCode) throw Failure(response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        if (!json.RootElement.TryGetProperty("payload", out var payload) ||
            !payload.TryGetProperty("auction", out var auction) || !auction.TryGetProperty("id", out var id) ||
            string.IsNullOrWhiteSpace(id.GetString()))
            throw new InvalidOperationException("未收到拍卖编号，请先检查我的拍卖，避免重复上架。");
    }

    public async Task<List<OrderItem>> CatalogAsync() =>
        (await SendAsync(HttpMethod.Get, "items", personal: false)).Deserialize<List<OrderItem>>(Options)
        ?? throw new JsonException();

    public async Task<List<PersonalOrder>> OrdersAsync() =>
        (await SendAsync(HttpMethod.Get, "orders/my")).Deserialize<List<PersonalOrder>>(Options)
        ?? throw new JsonException();

    public Task<JsonElement> CreateAsync(OrderItem item, string type, int price, int quantity,
        string? subtype, int rank, int charges, int amber, int cyan, int perTrade)
    {
        if (type is not ("buy" or "sell") || price is < 1 or > 900000 || quantity is < 1 or > 9999)
            throw new ArgumentException("请核对买卖方向、价格和数量。");
        var body = new Dictionary<string, object> { ["itemId"] = item.Id, ["type"] = type,
            ["platinum"] = price, ["quantity"] = quantity, ["visible"] = true };
        void Attribute(string field, int value, int? maximum)
        {
            if (maximum == null) return;
            if (value < 0 || value > maximum) throw new ArgumentException($"属性 {field} 的有效范围为 0–{maximum}。");
            body[field] = value;
        }
        Attribute("rank", rank, item.MaxRank);
        Attribute("charges", charges, item.MaxCharges);
        Attribute("amberStars", amber, item.MaxAmberStars);
        Attribute("cyanStars", cyan, item.MaxCyanStars);
        if (item.BulkTradable)
        {
            if (perTrade is < 1 or > 6 || quantity % perTrade != 0)
                throw new ArgumentException("每笔数量应为 1–6，且能整除挂单总量。");
            body["perTrade"] = perTrade;
        }
        if (item.Subtypes is { Length: > 0 })
        {
            if (!item.Subtypes.Contains(subtype)) throw new ArgumentException("请选择物品版本或精炼档位。");
            body["subtype"] = subtype!;
        }
        return SendAsync(HttpMethod.Post, "order", body);
    }

    public Task<JsonElement> ChangePriceAsync(string id, int price)
    {
        if (price is < 1 or > 900000) throw new ArgumentException("价格应为 1–900000 白金。");
        return SendAsync(HttpMethod.Patch, "order/" + Uri.EscapeDataString(id), new { platinum = price });
    }

    public Task<JsonElement> SetVisibleAsync(string id, bool visible) =>
        SendAsync(HttpMethod.Patch, "order/" + Uri.EscapeDataString(id), new { visible });

    public Task<JsonElement> EditOrderAsync(string id, int price, int quantity, int? perTrade = null)
    {
        if (price is < 1 or > 900000 || quantity is < 1 or > 9999)
            throw new ArgumentException("请核对价格和数量。");
        if (perTrade is int size && (size is < 1 or > 6 || quantity % size != 0))
            throw new ArgumentException("每笔数量应为 1–6，且能整除挂单总量。");
        object body = perTrade.HasValue ? new { platinum = price, quantity, perTrade } : new { platinum = price, quantity };
        return SendAsync(HttpMethod.Patch, "order/" + Uri.EscapeDataString(id), body);
    }

    public Task<JsonElement> SetQuantityAsync(string id, int quantity) =>
        SendAsync(HttpMethod.Patch, "order/" + Uri.EscapeDataString(id), new { quantity });

    public Task<JsonElement> CloseOrderAsync(string id, int quantity) =>
        SendAsync(HttpMethod.Post, "order/" + Uri.EscapeDataString(id) + "/close", new { quantity });

    private readonly Dictionary<string, Dictionary<InventoryQuoteKey, int>> _setParts = new();

    internal async Task<Dictionary<InventoryQuoteKey, int>> SetPartsAsync(string slug)
    {
        if (_setParts.TryGetValue(slug, out var cached)) return cached;
        // WFM 套装不一定等于制作配方，尤其是需要两把成品武器的双枪。
        var data = await SendAsync(HttpMethod.Get, $"item/{Uri.EscapeDataString(slug)}/set", personal: false);
        var parts = new Dictionary<InventoryQuoteKey, int>();
        bool root = false;
        foreach (var item in data.GetProperty("items").EnumerateArray())
        {
            var name = item.GetProperty("slug").GetString();
            if (string.IsNullOrWhiteSpace(name)) throw new JsonException();
            if (item.GetProperty("setRoot").GetBoolean())
            {
                if (name != slug || root) throw new JsonException();
                root = true;
                continue;
            }
            int count = item.GetProperty("quantityInSet").GetInt32();
            if (count <= 0 || !parts.TryAdd(new(name), count)) throw new JsonException();
        }
        if (!root || parts.Count == 0) throw new JsonException();
        return _setParts[slug] = parts;
    }

    internal async Task<bool> CloseMatchedOrderAsync(PersonalOrder expected, int quantity, Func<bool> stillCurrent,
        IReadOnlyList<PersonalOrder>? expectedOrders = null)
    {
        var token = _token;
        var orders = await OrdersAsync();
        if (!orders.Contains(expected) || token != _token || !stillCurrent()) return false;
        if (expectedOrders != null && (orders.Count != expectedOrders.Count || !orders.ToHashSet().SetEquals(expectedOrders))) return false;
        // 成交请求不可重放。结果不明时由用户核对，禁止自动重试。
        await SendAsync(HttpMethod.Post, "order/" + Uri.EscapeDataString(expected.Id) + "/close",
            new { quantity }, allowReauth: false);
        return true;
    }

    public Task<JsonElement> DeleteOrderAsync(string id) =>
        SendAsync(HttpMethod.Delete, "order/" + Uri.EscapeDataString(id));

    private async Task<JsonElement> SendAsync(HttpMethod method, string path, object? body = null, bool personal = true, bool allowReauth = true)
    {
        using var request = new HttpRequestMessage(method, "https://api.warframe.market/v2/" + path);
        if (personal)
        {
            if (!Connected) throw new InvalidOperationException("请先登录 Warframe Market。");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        }
        if (body != null) request.Content = JsonContent.Create(body);
        using var response = await http.SendAsync(request);
        if (!response.IsSuccessStatusCode)
        {
            if (personal && response.StatusCode == HttpStatusCode.Unauthorized)
            {
                if (allowReauth && await TrySilentReauthAsync())
                    return await SendAsync(method, path, body, personal, allowReauth: false);
                Disconnect();
            }
            throw Failure(response.StatusCode);
        }
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("data").Clone();
    }

    private async Task<bool> TrySilentReauthAsync()
    {
        var saved = _sessionStore?.Load();
        if (saved is not { RememberCredentials: true } ||
            string.IsNullOrWhiteSpace(saved.Email) ||
            string.IsNullOrWhiteSpace(saved.Password))
            return false;
        try
        {
            await SignInAsync(saved.Email, saved.Password);
            _sessionStore?.Save(new SavedMarketSession(_token, saved.Email, saved.Password, true));
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static Exception Failure(HttpStatusCode status) => new InvalidOperationException(status switch
    {
        HttpStatusCode.Unauthorized => "登录信息无效或会话已过期，请重新登录。",
        HttpStatusCode.Forbidden => "Market 拒绝此操作，请核对账号验证状态及权限。",
        HttpStatusCode.TooManyRequests => "Market 已限流，请稍后刷新。",
        _ => $"Market 请求失败（HTTP {(int)status}），请核对挂单和网络状态。"
    });
}

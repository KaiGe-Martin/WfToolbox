using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;

namespace WfToolbox.App.Services;

internal readonly record struct InventoryQuoteKey(string Slug, int? Rank = null, string? Subtype = null);
internal sealed record InventoryQuote(InventoryQuoteKey Key, decimal? Price, DateTimeOffset CheckedAt, int PerTrade = 1);
internal sealed record InventoryQuoteCache(InventoryQuote[] Quotes, DateTimeOffset LastManualRefresh,
    DateTimeOffset LastCompletedRefresh = default);

internal sealed class InventoryQuoteService(string cachePath)
{
    public static readonly TimeSpan RefreshInterval = TimeSpan.FromHours(2);
    private readonly Dictionary<InventoryQuoteKey, InventoryQuote> _quotes = new();
    private readonly SemaphoreSlim _saveGate = new(1, 1);
    public DateTimeOffset LastManualRefresh { get; set; }
    public DateTimeOffset LastCompletedRefresh { get; set; }

    public bool TryGet(InventoryQuoteKey key, out InventoryQuote quote) => _quotes.TryGetValue(key, out quote!);
    public void Update(IEnumerable<InventoryQuote> entries)
    {
        foreach (var entry in entries) _quotes[entry.Key] = entry;
    }

    public async Task<InventoryQuoteCache> LoadAsync()
    {
        try
        {
            using var stream = File.OpenRead(cachePath);
            var cache = await JsonSerializer.DeserializeAsync<InventoryQuoteCache>(stream).ConfigureAwait(false);
            return cache?.Quotes == null ? new([], default) : cache;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return new([], default); }
    }

    public async Task SaveAsync()
    {
        var entries = _quotes.Values.Where(q => q.CheckedAt > DateTimeOffset.UtcNow.AddDays(-7)).ToArray();
        var snapshot = new InventoryQuoteCache(entries, LastManualRefresh, LastCompletedRefresh);
        var temp = cachePath + ".tmp";
        await _saveGate.WaitAsync().ConfigureAwait(false);
        try
        {
            using (var stream = File.Create(temp))
                await JsonSerializer.SerializeAsync(stream, snapshot).ConfigureAwait(false);
            File.Move(temp, cachePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        finally { _saveGate.Release(); }
    }

    public static async Task<(InventoryQuote[] Quotes, TimeSpan? RetryAfter)> FetchAsync(InventoryQuoteKey[] keys, CancellationToken token)
    {
        var first = keys[0];
        bool full = keys.Length > 1;
        string url = $"https://api.warframe.market/v2/orders/item/{Uri.EscapeDataString(first.Slug)}";
        if (!full)
        {
            url += "/top";
            if (first.Rank is int rank) url += $"?rank={rank}";
            else if (first.Subtype is { } subtype) url += $"?subtype={Uri.EscapeDataString(subtype)}";
        }

        using var reply = await MarketHttp.GetAsync(url, MarketRequestPriority.Background, token).ConfigureAwait(false);
        if (reply.StatusCode == HttpStatusCode.TooManyRequests || (int)reply.StatusCode == 509)
            return ([], MarketHttp.GetRetryDelay(reply));
        if (reply.StatusCode == HttpStatusCode.NotFound)
            return (keys.Select(k => new InventoryQuote(k, null, DateTimeOffset.UtcNow)).ToArray(), null);
        reply.EnsureSuccessStatusCode();
        using var stream = await reply.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var data = await JsonDocument.ParseAsync(stream, cancellationToken: token).ConfigureAwait(false);
        return (ReadQuotes(data.RootElement, keys, full, DateTimeOffset.UtcNow), null);
    }

    internal static InventoryQuote[] ReadQuotes(JsonElement root, InventoryQuoteKey[] keys, bool full, DateTimeOffset now)
    {
        if (!root.TryGetProperty("data", out var data) ||
            (!full && (data.ValueKind != JsonValueKind.Object || !data.TryGetProperty("sell", out data))) ||
            data.ValueKind != JsonValueKind.Array)
            throw new JsonException("Market response has no order list.");

        var prices = new Dictionary<(int? Rank, string? Subtype), (decimal Price, int Quantity)>();
        foreach (var order in data.EnumerateArray())
        {
            if (!order.TryGetProperty("type", out var type) || type.GetString() != "sell" ||
                !order.TryGetProperty("user", out var user) || user.ValueKind != JsonValueKind.Object ||
                !user.TryGetProperty("status", out var status) || status.GetString() is not ("online" or "ingame") ||
                !order.TryGetProperty("platinum", out var amount) || amount.ValueKind != JsonValueKind.Number || !amount.TryGetInt32(out int platinum)) continue;
            int quantity = order.TryGetProperty("perTrade", out var bulk) && bulk.ValueKind == JsonValueKind.Number ? bulk.GetInt32() : 1;
            if (platinum <= 0 || quantity <= 0) continue;

            int? rank = order.TryGetProperty("rank", out var level) && level.ValueKind == JsonValueKind.Number ? level.GetInt32() : null;
            string? subtype = order.TryGetProperty("subtype", out var kind) ? kind.GetString() : null;
            var spec = (rank, subtype);
            decimal unit = (decimal)platinum / quantity;
            if (!prices.TryGetValue(spec, out var current) || unit < current.Price ||
                (unit == current.Price && quantity < current.Quantity))
                prices[spec] = (unit, quantity);
        }

        return keys.Select(key => prices.TryGetValue((key.Rank, key.Subtype), out var price)
            ? new InventoryQuote(key, Math.Round(price.Price, 2), now, price.Quantity)
            : new InventoryQuote(key, null, now)).ToArray();
    }
}

using System.IO;
using System.Net.Http;
using System.Text.Json;

namespace WfToolbox.App.Services;

public class MarketItemEntry
{
    public string Slug { get; set; } = "";
    public string NameEn { get; set; } = "";
    public string NameZh { get; set; } = "";
    public int Ducats { get; set; }
    // 同一件可能在不同遗物中占用不同稀有度槽，不能从杜卡德反推。
    public List<string> RelicGrades { get; } = [];
    internal string? FormerName { get; set; }
    public bool Vaulted { get; set; }
    public List<string> Tags { get; set; } = new();
    public int? MaxRank { get; set; }
    public string GameRef { get; set; } = "";

    internal bool IsRelic => Tags.Contains("relic", StringComparer.OrdinalIgnoreCase);

    internal bool IsDucatPrimeEquipmentPart => Ducats > 0 &&
        Tags.Contains("prime", StringComparer.OrdinalIgnoreCase) &&
        !Tags.Contains("set", StringComparer.OrdinalIgnoreCase) &&
        (Tags.Contains("warframe", StringComparer.OrdinalIgnoreCase) || Tags.Contains("weapon", StringComparer.OrdinalIgnoreCase)) &&
        (Tags.Contains("component", StringComparer.OrdinalIgnoreCase) || Tags.Contains("blueprint", StringComparer.OrdinalIgnoreCase));
}

public class MarketSellOrder
{
    public string Id { get; set; } = "";
    public int Platinum { get; set; }
    public int Quantity { get; set; }
    public string SellerName { get; set; } = "";
    public string Status { get; set; } = "";
    public int? Rank { get; set; }
    public int PerTrade { get; set; } = 1;
    public int? AmberStars { get; set; }
    public int? CyanStars { get; set; }
    public int? Charges { get; set; }
    public string? Subtype { get; set; }
    public int Reputation { get; set; }
    public string WhisperCommand { get; set; } = "";
}

public class MarketPriceResult
{
    public MarketItemEntry Item { get; set; } = new();
    public int LowestPlatinum { get; set; }
    public int HighestBuyPlatinum { get; set; }
    public double Top5AvgPlatinum { get; set; }
    public double DucatsPerPlat => LowestPlatinum > 0 ? Math.Round((double)Item.Ducats / LowestPlatinum, 1) : 0;
    public List<MarketSellOrder> TopOrders { get; set; } = new();
    public List<MarketSellOrder> TopBuyOrders { get; set; } = new();
}

public class RelicDropSource
{
    public string Place { get; set; } = "";
    public double Chance { get; set; }
}

public class RelicInfoEntry
{
    public string EraEn { get; set; } = "";
    public string EraZh { get; set; } = "";
    public string Code { get; set; } = "";
    public bool Vaulted { get; set; }
    public List<(string Rarity, string PartEn, string PartZh, int Ducats)> Rewards { get; set; } = new();
    public List<RelicDropSource> DropSources { get; set; } = new();
    public string FullNameZh => $"{EraZh} {Code}";
    public string FullNameEn => $"{EraEn} {Code}";
}

public class MarketService
{
    private static readonly HttpClient Http = MarketHttp.Client;

    private readonly List<MarketItemEntry> _items = new();
    private readonly List<(MarketItemEntry Item, string NormZh, string NormEn, string NormShortZh, string? NormFormer)> _ocrIndex = new();
    private readonly Dictionary<string, MarketItemEntry> _byEnLower = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, MarketItemEntry> _byGameRef = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, MarketItemEntry> _bySlug = new(StringComparer.OrdinalIgnoreCase);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(string Slug,int? Rank),int> _prices = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(string Slug, int? Rank), (MarketPriceResult Result, DateTime CachedUtc)> _topPriceCache = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(string Slug, int? Rank), (Task<MarketPriceResult?> Task, MarketRequestPriority Priority)> _inFlightTop = new();
    private static readonly TimeSpan TopPriceCacheTtl = TimeSpan.FromMinutes(3);
    public event Action<string,int?,int?>? PriceUpdated;
    private readonly List<RelicInfoEntry> _relics = new();
    private readonly Dictionary<string, List<RelicInfoEntry>> _relicsByPart = new(StringComparer.OrdinalIgnoreCase);
    internal IReadOnlyList<RelicInfoEntry> RelicsForPart(string slug) =>
        _relicsByPart.TryGetValue(slug, out var relics) ? relics : [];

    private readonly Dictionary<string, bool> _partVaultedByRelics = new(StringComparer.OrdinalIgnoreCase);

    private static readonly Dictionary<string, string> EraZhMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Lith"] = "古纪", ["Meso"] = "前纪", ["Neo"] = "中纪", ["Axi"] = "后纪", ["Requiem"] = "安魂", ["Vanguard"] = "先锋"
    };

    public IReadOnlyList<MarketItemEntry> Items => _items;
    public IReadOnlyList<RelicInfoEntry> Relics => _relics;

    internal IReadOnlyList<string> GradesFor(string? slug) =>
        !string.IsNullOrEmpty(slug) && _bySlug.TryGetValue(slug, out var item) ? item.RelicGrades : [];

    public MarketService()
    {
        LoadItems();
        BuildOcrIndex();
        LoadRelics();
        foreach (var relic in _relics)
        {
            foreach (var reward in relic.Rewards)
            {
                if (ResolvePartItem(reward.PartEn) is { Slug.Length: > 0 } part)
                {
                    var grade = reward.Rarity[..1];
                    if (!part.RelicGrades.Contains(grade))
                    {
                        part.RelicGrades.Add(grade);
                        part.RelicGrades.Sort((a, b) => "金银铜".IndexOf(a) - "金银铜".IndexOf(b));
                    }
                    _partVaultedByRelics[part.Slug] = relic.Vaulted && _partVaultedByRelics.GetValueOrDefault(part.Slug, true);
                    if (!_relicsByPart.TryGetValue(part.Slug, out var sources)) _relicsByPart[part.Slug] = sources = [];
                    if (!sources.Contains(relic)) sources.Add(relic);
                }
            }
        }
    }

    public bool IsPartVaulted(MarketItemEntry item) => _partVaultedByRelics.GetValueOrDefault(item.Slug, item.Vaulted);


    private void LoadItems()
    {
        var path = Path.Combine(Models.AppPaths.DataDir, "market_items.json");
        if (!File.Exists(path)) return;
        try
        {
            var opts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
            var loaded = JsonSerializer.Deserialize<List<MarketItemEntry>>(File.ReadAllText(path), opts);
            if (loaded == null) return;
            foreach (var it in loaded)
            {
                if (ArcaneNames.Resolve(it.NameEn) is { } names)
                {
                    it.NameZh = names.Current;
                    it.FormerName = names.Former;
                }
                _items.Add(it);
                if (!string.IsNullOrEmpty(it.NameEn))
                    _byEnLower[it.NameEn] = it;
                if (!string.IsNullOrEmpty(it.Slug))
                    _bySlug[it.Slug] = it;
                if (!string.IsNullOrEmpty(it.GameRef) && !_byGameRef.ContainsKey(it.GameRef))
                    _byGameRef[it.GameRef] = it;
            }
        }
        catch { }
    }

    private void LoadRelics()
    {
        var relicPath = Path.Combine(Models.AppPaths.DataDir, "relic_data.json");
        var dropsPath = Path.Combine(Models.AppPaths.DataDir, "relic_drops.json");
        if (!File.Exists(relicPath)) return;

        var dropDict = new Dictionary<string, List<RelicDropSource>>(StringComparer.OrdinalIgnoreCase);
        if (File.Exists(dropsPath))
        {
            try
            {
                var opts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                var parsed = JsonSerializer.Deserialize<Dictionary<string, List<RelicDropSource>>>(File.ReadAllText(dropsPath), opts);
                if (parsed != null)
                {
                    foreach (var kv in parsed)
                        dropDict[kv.Key] = kv.Value;
                }
            }
            catch { }
        }

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(relicPath));
            foreach (var eraProp in doc.RootElement.EnumerateObject())
            {
                if (eraProp.Value.ValueKind != JsonValueKind.Object) continue;
                var eraEn = eraProp.Name;
                var eraZh = EraZhMap.TryGetValue(eraEn, out var ez) ? ez : eraEn;

                foreach (var codeProp in eraProp.Value.EnumerateObject())
                {
                    if (codeProp.Value.ValueKind != JsonValueKind.Object) continue;
                    var obj = codeProp.Value;
                    var entry = new RelicInfoEntry
                    {
                        EraEn = eraEn,
                        EraZh = eraZh,
                        Code = codeProp.Name,
                        Vaulted = obj.TryGetProperty("vaulted", out var v) && v.ValueKind == JsonValueKind.True
                    };

                    string[] slots = { "rare1", "uncommon1", "uncommon2", "common1", "common2", "common3" };
                    foreach (var s in slots)
                    {
                        if (!obj.TryGetProperty(s, out var sv) || sv.ValueKind != JsonValueKind.String) continue;
                        var partEn = sv.GetString() ?? "";
                        if (string.IsNullOrEmpty(partEn)) continue;

                        var mkt = ResolvePartItem(partEn);
                        var partZh = mkt?.NameZh ?? partEn switch
                        {
                            "Forma Blueprint" => "Forma 蓝图",
                            "2X Forma Blueprint" => "Forma 蓝图 ×2",
                            _ => partEn
                        };
                        var ducats = mkt?.Ducats ?? (s.StartsWith("rare") ? 100 : (s.StartsWith("uncommon") ? 45 : 15));
                        if (partEn.Contains("Forma", StringComparison.OrdinalIgnoreCase)) ducats = 0;

                        var rarityLabel = s.StartsWith("rare") ? "金 (稀有)" : (s.StartsWith("uncommon") ? "银 (罕见)" : "铜 (常见)");
                        entry.Rewards.Add((rarityLabel, partEn, partZh, ducats));
                    }

                    if (dropDict.TryGetValue($"{eraEn} {codeProp.Name}", out var ds))
                        entry.DropSources = ds;

                    _relics.Add(entry);
                }
            }
        }
        catch { }
    }

    public MarketItemEntry? ResolvePartItem(string partEn)
    {
        if (_byEnLower.TryGetValue(partEn, out var exact)) return exact;
        if (_byEnLower.TryGetValue(partEn + " Blueprint", out var withBp)) return withBp;
        return null;
    }

    public MarketItemEntry? FindByGameRef(string gameRef) =>
        !string.IsNullOrWhiteSpace(gameRef) && _byGameRef.TryGetValue(gameRef, out var m) ? m : null;

    public MarketItemEntry? FindBySlug(string slug) =>
        !string.IsNullOrWhiteSpace(slug) && _bySlug.TryGetValue(slug, out var m) ? m : null;

    public MarketItemEntry? FindByEnglishName(string nameEn) =>
        !string.IsNullOrWhiteSpace(nameEn) && _byEnLower.TryGetValue(nameEn, out var m) ? m : null;

    public List<MarketItemEntry> SearchItems(string query, int maxResults = 30)
    {
        if (string.IsNullOrWhiteSpace(query)) return new List<MarketItemEntry>();
        var q = query.Trim();
        var tokens = q.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        return _items
            .Select(it => (Item: it, Score: ScoreMatch(it, q, tokens)))
            .Where(x => x.Score > 0)
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Item.NameZh.Length)
            .Take(maxResults)
            .Select(x => x.Item)
            .ToList();
    }

    private void BuildOcrIndex()
    {
        _ocrIndex.Clear();
        _ocrIndex.Capacity = _items.Count;
        foreach (var it in _items)
        {
            var nz = NormalizeForCompare(it.NameZh);
            var ne = NormalizeForCompare(it.NameEn);
            var nzShort = nz.EndsWith("蓝图") && !nz.EndsWith("prime蓝图") ? nz[..^2] : nz;
            var nf = it.FormerName != null ? NormalizeForCompare(it.FormerName) : null;
            _ocrIndex.Add((it, nz, ne, nzShort, nf));
        }
    }

    public MarketItemEntry? MatchFromOcrText(string ocrLine)
    {
        if (string.IsNullOrWhiteSpace(ocrLine)) return null;
        var norm = NormalizeForCompare(ocrLine);
        if (norm.Length < 2) return null;

        MarketItemEntry? best = null;
        int bestScore = 0;
        foreach (var (it, nz, ne, nzShort, nf) in _ocrIndex)
        {
            int score = 0;
            if (norm == nz || norm == ne || (nf != null && norm == nf) || (nzShort.Length >= 4 && norm == nzShort))
                score = 100 + nz.Length;
            else if (nz.Length >= 4 && norm.Contains(nz, StringComparison.OrdinalIgnoreCase))
                score = 75 + nz.Length;
            else if (nzShort.Length >= 5 && norm.Contains(nzShort, StringComparison.OrdinalIgnoreCase))
                score = 68 + nzShort.Length;
            else if (ne.Length >= 5 && norm.Contains(ne, StringComparison.OrdinalIgnoreCase))
                score = 70 + ne.Length;

            if (score > bestScore)
            {
                bestScore = score;
                best = it;
            }
        }
        if (best != null || norm.Length < 5) return best;

        // OCR 单字误识兜底（仅允许编辑距离 1 且唯一命中，避免误报）
        MarketItemEntry? fuzzy = null;
        int fuzzyCount = 0;
        foreach (var (it, nz, ne, nzShort, _) in _ocrIndex)
        {
            if (IsEditDistanceOne(norm, nz) ||
                (nzShort.Length >= 5 && IsEditDistanceOne(norm, nzShort)) ||
                (ne.Length >= 6 && IsEditDistanceOne(norm, ne)))
            {
                fuzzy = it;
                if (++fuzzyCount > 1) return null;
            }
        }
        return fuzzyCount == 1 ? fuzzy : null;
    }

    private static bool IsEditDistanceOne(string a, string b)
    {
        int diff = a.Length - b.Length;
        if (diff is < -1 or > 1 || b.Length < 5) return false;
        int i = 0, j = 0, edits = 0;
        while (i < a.Length && j < b.Length)
        {
            if (a[i] == b[j]) { i++; j++; continue; }
            if (++edits > 1) return false;
            if (a.Length > b.Length) i++;
            else if (b.Length > a.Length) j++;
            else { i++; j++; }
        }
        return edits + (a.Length - i) + (b.Length - j) == 1;
    }

    internal static string NormalizeForCompare(string s)
    {
        return new string(s.Where(c => char.IsLetterOrDigit(c) || (c >= 0x4e00 && c <= 0x9fa5)).ToArray())
            .ToLowerInvariant();
    }

    private static int ScoreMatch(MarketItemEntry it, string q, string[] tokens)
    {
        if (it.FormerName == q || it.NameZh.Equals(q, StringComparison.OrdinalIgnoreCase) ||
            it.NameEn.Equals(q, StringComparison.OrdinalIgnoreCase) ||
            it.Slug.Equals(q, StringComparison.OrdinalIgnoreCase))
            return 100;

        if (it.NameZh.StartsWith(q, StringComparison.OrdinalIgnoreCase) ||
            it.NameEn.StartsWith(q, StringComparison.OrdinalIgnoreCase))
            return 80;

        if (tokens.All(t => it.NameZh.Contains(t, StringComparison.OrdinalIgnoreCase) ||
                            it.NameEn.Contains(t, StringComparison.OrdinalIgnoreCase)))
            return 60;

        var qCompact = string.Concat(q.Where(c => !char.IsWhiteSpace(c)));
        if (qCompact.Length >= 2 &&
            (string.Concat(it.NameZh.Where(c => !char.IsWhiteSpace(c))).Contains(qCompact, StringComparison.OrdinalIgnoreCase) ||
             string.Concat(it.NameEn.Where(c => !char.IsWhiteSpace(c))).Contains(qCompact, StringComparison.OrdinalIgnoreCase)))
            return 55;

        return 0;
    }

    public List<RelicInfoEntry> SearchRelics(string query, int limit = 40)
    {
        if (string.IsNullOrWhiteSpace(query))
            return _relics.Where(r => !r.Vaulted).Take(limit).ToList();

        var q = query.Trim();
        return _relics
            .Where(r => r.FullNameZh.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                        r.FullNameEn.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                        r.Rewards.Any(rw => rw.PartZh.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                                            rw.PartEn.Contains(q, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(r => r.Vaulted)
            .Take(limit)
            .ToList();
    }

    public int? GetCachedLowestPlatinum(string slug, int? rank = null) =>
        !string.IsNullOrWhiteSpace(slug) && _prices.TryGetValue((slug,rank), out int p) && p > 0 ? p : null;

    private readonly Dictionary<string, (DateTime At, string Json)> _recentHistory = new();

    public async Task<string?> FetchTradeHistoryAsync(string slug)
    {
        if (_recentHistory.TryGetValue(slug, out var cached) && DateTime.UtcNow - cached.At < TimeSpan.FromMinutes(15))
            return cached.Json;
        try
        {
            var json = await Http.GetStringAsync($"https://api.warframe.market/v1/items/{slug}/statistics");
            foreach (var key in _recentHistory.Where(x => DateTime.UtcNow - x.Value.At >= TimeSpan.FromMinutes(15)).Select(x => x.Key).ToList())
                _recentHistory.Remove(key);
            _recentHistory[slug] = (DateTime.UtcNow, json);
            return json;
        }
        catch (HttpRequestException) { return null; }
        catch (TaskCanceledException) { return null; }
    }

    public async Task<MarketPriceResult?> FetchTopPriceAsync(
        MarketItemEntry item,
        int? rank = null,
        MarketWatchItem? spec = null,
        CancellationToken token = default,
        MarketRequestPriority priority = MarketRequestPriority.Normal,
        bool forceRefresh = false)
    {
        var cacheKey = (item.Slug, rank);
        if (spec == null && !forceRefresh &&
            _topPriceCache.TryGetValue(cacheKey, out var cached) &&
            DateTime.UtcNow - cached.CachedUtc < TopPriceCacheTtl)
        {
            return cached.Result;
        }

        if (spec == null && !forceRefresh && _inFlightTop.TryGetValue(cacheKey, out var shared) && shared.Priority <= priority)
        {
            try { return await shared.Task.WaitAsync(token); }
            catch { return null; }
        }

        async Task<MarketPriceResult?> FetchCoreAsync(CancellationToken ct)
        {
            try
            {
                var url = $"https://api.warframe.market/v2/orders/item/{item.Slug}/top";
                if (spec != null) url = spec.TopUrl();
                else if (rank.HasValue) url += $"?rank={rank.Value}";
                var json = await MarketHttp.GetStringAsync(url, priority, ct);
                var parsed = ParseTopOrdersJson(item, json);
                if (spec == null)
                {
                    _topPriceCache[cacheKey] = (parsed, DateTime.UtcNow);
                    _prices[cacheKey] = parsed.LowestPlatinum;
                    PriceUpdated?.Invoke(item.Slug, rank, parsed.LowestPlatinum > 0 ? parsed.LowestPlatinum : null);
                }
                return parsed;
            }
            catch
            {
                return null;
            }
        }

        if (spec != null) return await FetchCoreAsync(token);

        var task = FetchCoreAsync(token);
        var entry = (task, priority);
        _inFlightTop[cacheKey] = entry;
        try { return await task; }
        finally { _inFlightTop.TryRemove(new KeyValuePair<(string, int?), (Task<MarketPriceResult?>, MarketRequestPriority)>(cacheKey, entry)); }
    }

    public static MarketPriceResult ParseTopOrdersJson(MarketItemEntry item, string json)
    {
        using var doc = JsonDocument.Parse(json);
        var res = new MarketPriceResult { Item = item };
        if (!doc.RootElement.TryGetProperty("data", out var data))
            return res;

        if (data.TryGetProperty("sell", out var sellArr) && sellArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var el in sellArr.EnumerateArray())
            {
                var parsedOrder = ParseOrderElement(el, item.NameEn, isSellOrder: true);
                if (parsedOrder != null)
                    res.TopOrders.Add(parsedOrder);
            }
        }

        if (data.TryGetProperty("buy", out var buyArr) && buyArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var el in buyArr.EnumerateArray())
            {
                var parsedOrder = ParseOrderElement(el, item.NameEn, isSellOrder: false);
                if (parsedOrder != null)
                    res.TopBuyOrders.Add(parsedOrder);
            }
        }

        res.TopOrders = res.TopOrders.OrderBy(o => o.Platinum).ToList();
        if (res.TopOrders.Count > 0)
        {
            res.LowestPlatinum = res.TopOrders[0].Platinum;
            res.Top5AvgPlatinum = Math.Round(res.TopOrders.Take(5).Average(o => o.Platinum), 1);
        }

        res.TopBuyOrders = res.TopBuyOrders.OrderByDescending(o => o.Platinum).ToList();
        if (res.TopBuyOrders.Count > 0)
        {
            res.HighestBuyPlatinum = res.TopBuyOrders[0].Platinum;
        }

        return res;
    }

    internal static MarketSellOrder? ParseOrderElement(JsonElement el, string itemNameEn, bool isSellOrder)
    {
        int plat = el.TryGetProperty("platinum", out var p) && p.TryGetInt32(out var pi) ? pi : 0;
        int qty = el.TryGetProperty("quantity", out var q) && q.TryGetInt32(out var qi) ? qi : 1;
        string seller = "";
        string status = "ingame";
        int rep = 0;

        if (el.TryGetProperty("user", out var u) && u.ValueKind == JsonValueKind.Object)
        {
            seller = u.TryGetProperty("ingameName", out var ign) ? (ign.GetString() ?? "") : "";
            status = u.TryGetProperty("status", out var st) ? (st.GetString() ?? "online") : "online";
            rep = u.TryGetProperty("reputation", out var rp) && rp.TryGetInt32(out var rpi) ? rpi : 0;
        }

        if (plat <= 0) return null;
        var verb = isSellOrder ? "buy" : "sell";
        return new MarketSellOrder
        {
            Id = el.TryGetProperty("id", out var id) ? id.GetString() ?? "" : "",
            Platinum = plat,
            Quantity = qty,
            PerTrade = el.TryGetProperty("perTrade", out var perTrade) && perTrade.TryGetInt32(out int units) ? units : 1,
            AmberStars = el.TryGetProperty("amberStars", out var amber) && amber.TryGetInt32(out int a) ? a : null,
            CyanStars = el.TryGetProperty("cyanStars", out var cyan) && cyan.TryGetInt32(out int c) ? c : null,
            Charges = el.TryGetProperty("charges", out var charges) && charges.TryGetInt32(out int n) ? n : null,
            Rank = el.TryGetProperty("rank", out var rank) && rank.TryGetInt32(out var level) ? level : null,
            Subtype = el.TryGetProperty("subtype", out var subtype) ? subtype.GetString() : null,
            SellerName = seller,
            Status = status,
            Reputation = rep,
            WhisperCommand = $"/w {seller} Hi! I want to {verb}: \"{itemNameEn}\" for {plat} platinum. (warframe.market)"
        };
    }
}

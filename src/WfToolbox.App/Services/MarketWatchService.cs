using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using WfToolbox.App.Models;

namespace WfToolbox.App.Services;

public sealed record MarketWatchItem(string Id, string Slug, string Name, int? Rank, string? Subtype, int? Charges, int? Amber, int? Cyan, bool Selling = false)
{
    public int? TargetPrice { get; init; }
    public int? SavedPrice { get; init; }
    public DateTime? CreatedUtc { get; init; }
    public bool EnableDealAlert { get; init; } = true;

    [JsonIgnore] public string SpecLabel => string.Join(" · ", new[] { Rank.HasValue ? $"等级 {Rank}" : null,
        Subtype switch { "intact" => "完整", "exceptional" => "优良", "flawless" => "无暇", "radiant" => "光辉", "regular" => null, _ => Subtype },
        Charges.HasValue ? $"次数 {Charges}" : null, Amber.HasValue ? $"琥珀 {Amber}" : null, Cyan.HasValue ? $"青蓝 {Cyan}" : null }.Where(x => x != null));
    [JsonIgnore] public string Label => string.IsNullOrEmpty(SpecLabel) ? Name : $"{Name} · {SpecLabel}";
    [JsonIgnore] public string TargetSummary => TargetPrice is > 0 ? (Selling ? $"≥ {TargetPrice}p" : $"≤ {TargetPrice}p") : "自动捡漏";

    public bool SameSpec(MarketWatchItem other) =>
        Id == other.Id && Slug == other.Slug && Rank == other.Rank &&
        (Subtype ?? "regular") == (other.Subtype ?? "regular") &&
        Charges == other.Charges && Amber == other.Amber && Cyan == other.Cyan && Selling == other.Selling;

    public bool Matches(MarketSellOrder o) => o.PerTrade == 1 && MatchesAttributes(o);
    internal bool MatchesAttributes(MarketSellOrder o) => Rank == o.Rank && (Subtype ?? "regular") == (o.Subtype ?? "regular") &&
        Charges == o.Charges && Amber == o.AmberStars && Cyan == o.CyanStars;
    public MarketSellOrder AsComparableOrder() => new()
    {
        Rank = Rank, Subtype = Subtype, Charges = Charges, AmberStars = Amber, CyanStars = Cyan, PerTrade = 1
    };
    public string TopUrl()
    {
        var fields = new Dictionary<string,string?> { ["rank"] = Rank?.ToString(), ["subtype"] = Subtype,
            ["charges"] = Charges?.ToString(), ["amberStars"] = Amber?.ToString(), ["cyanStars"] = Cyan?.ToString() };
        return $"https://api.warframe.market/v2/orders/item/{Uri.EscapeDataString(Slug)}/top?" +
            string.Join("&", fields.Where(x => x.Value != null).Select(x => x.Key + "=" + Uri.EscapeDataString(x.Value!)));
    }
}

public sealed record MarketWatchSnapshot(int? CurrentPrice, double? SevenDayAverage, DateTime? UpdatedUtc, bool Ready);

public sealed record MarketWatchAlertInfo(MarketWatchItem Item, MarketSellOrder Offer, int? ReferencePrice, double? SevenDayAverage, bool IsTargetHit);

public sealed class MarketWatchService(AppSettings settings, Func<string> self) : IDisposable
{
    private const string Subscribe = "@wfm|cmd/subscribe/newOrders";
    private sealed class State
    {
        public int? Best;
        public double? SevenDayAverage;
        public DateTime? UpdatedUtc;
        public bool Ready;
        public DateTime Next;
        public HashSet<string> Pending = [];
    }
    private readonly object _stateGate = new();
    private readonly Dictionary<MarketWatchItem, State> _states = new();
    private readonly Dictionary<string,(DateTime Day, string Json)> _history = new();
    private readonly Dictionary<string,DateTime> _alerted = new();
    private CancellationTokenSource? _run;
    private DateTime _nextHttp;
    private int _backoff;
    public string Status { get; private set; } = "尚未关注物品";
    public DateTime? LastSyncedUtc { get; private set; }
    public event Action? Changed;
    public event Action<MarketWatchAlertInfo>? Alert;

    public MarketWatchSnapshot GetSnapshot(MarketWatchItem item)
    {
        lock (_stateGate)
        {
            return _states.TryGetValue(item, out var s)
                ? new MarketWatchSnapshot(s.Best, s.SevenDayAverage, s.UpdatedUtc, s.Ready)
                : new MarketWatchSnapshot(null, null, null, false);
        }
    }

    public void RequestRefreshAll()
    {
        lock (_stateGate)
        {
            foreach (var state in _states.Values)
            {
                state.Next = DateTime.MinValue;
                state.Ready = false;
            }
        }
        SetStatus("正在队列刷新关注行情…");
    }

    public static bool MatchesTargetPrice(int price, int? targetPrice, bool selling = false) =>
        targetPrice is > 0 && (selling ? price >= targetPrice.Value : price <= targetPrice.Value);

    public void Sync()
    {
        bool empty;
        lock (_stateGate)
        {
            foreach (var item in _states.Keys.Except(settings.MarketWatches).ToArray()) _states.Remove(item);
            foreach (var item in settings.MarketWatches) _states.TryAdd(item, new State());
            var activeSlugs = _states.Keys.Select(x => x.Slug).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var slug in _history.Keys.Where(k => !activeSlugs.Contains(k)).ToArray()) _history.Remove(slug);
            empty = _states.Count == 0;
        }
        if (empty) { Dispose(); LastSyncedUtc = null; SetStatus("尚未关注物品"); return; }
        if (_run == null) { _run = new(); _ = ListenAsync(_run.Token); }
    }

    public void Reconnect() { Dispose(); Sync(); }

    public void Dispose() { _run?.Cancel(); _run?.Dispose(); _run = null; }
    private void SetStatus(string value) { Status = value; Changed?.Invoke(); }

    private async Task ListenAsync(CancellationToken token)
    {
        int delay = 5;
        while (!token.IsCancellationRequested)
        {
            using var session = CancellationTokenSource.CreateLinkedTokenSource(token);
            using var ws = new ClientWebSocket();
            ws.Options.AddSubProtocol("wfm");
            ws.Options.CollectHttpResponseDetails = true;
            ws.Options.SetRequestHeader("User-Agent", "WfToolbox/" + AppPaths.AppVersion.TrimStart('v'));
            try
            {
                SetStatus("正在连接新单推送…");
                session.CancelAfter(TimeSpan.FromSeconds(25));
                await ws.ConnectAsync(new Uri("wss://ws.warframe.market/socket"), session.Token);
                var message = JsonSerializer.SerializeToUtf8Bytes(new { route = Subscribe, id = Guid.NewGuid().ToString("N"), payload = new { platform = "pc", crossplay = true } });
                await ws.SendAsync(new ArraySegment<byte>(message),WebSocketMessageType.Text,true,session.Token);
                foreach (var state in _states.Values) { state.Ready = false; state.Pending.Clear(); }
                var subscribed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var feed = ReceiveAsync(ws, session, () => { delay = 5; subscribed.TrySetResult(); });
                async Task VerifyAfterSubscription()
                {
                    await subscribed.Task.WaitAsync(session.Token);
                    await VerifyAsync(session.Token);
                }
                var worker = VerifyAfterSubscription();
                var first = await Task.WhenAny(feed, worker);
                session.Cancel();
                try { await (first == feed ? worker : feed); }
                catch (OperationCanceledException) { }
                catch (WebSocketException) when (session.IsCancellationRequested) { }
                await first;

            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
            catch (Exception ex) when (ex is HttpRequestException or WebSocketException or IOException or InvalidOperationException or JsonException or OperationCanceledException)
            {
                if (token.IsCancellationRequested) return;
                if (ws.HttpStatusCode == HttpStatusCode.Forbidden || ex is HttpRequestException { StatusCode: HttpStatusCode.Forbidden })
                { SetStatus("市场拒绝访问，监控已暂停"); return; }
                if (ws.HttpStatusCode == HttpStatusCode.TooManyRequests) delay = Math.Max(60,delay);
                SetStatus($"新单连接中断，{delay} 秒后重连");
            }
            try { await Task.Delay(TimeSpan.FromSeconds(delay + Random.Shared.NextDouble()*3),token); }
            catch (OperationCanceledException) { return; }
            delay = Math.Min(300, delay*2);
        }
    }

    private async Task ReceiveAsync(ClientWebSocket ws, CancellationTokenSource session, Action connected)
    {
        var buffer = new byte[8192];
        var token = session.Token;
        while (!token.IsCancellationRequested)
        {
            using var bytes = new MemoryStream();
            WebSocketReceiveResult frame;
            do {
                frame = await ws.ReceiveAsync(new ArraySegment<byte>(buffer),token);
                if (frame.MessageType == WebSocketMessageType.Close || bytes.Length + frame.Count > 1048576) throw new IOException("推送已断开");
                bytes.Write(buffer,0,frame.Count);
            } while (!frame.EndOfMessage);
            using var doc = JsonDocument.Parse(bytes.ToArray());
            var root = doc.RootElement;
            if (!root.TryGetProperty("route",out var route)) continue;
            switch (route.GetString())
            {
                case Subscribe + ":ok":
                    session.CancelAfter(Timeout.Infinite); connected(); SetStatus($"已连接 · {DateTime.Now:HH:mm:ss}"); break;
                case Subscribe + ":error": case "@wfm|protect/error":
                    throw new HttpRequestException("订阅被拒绝",null,HttpStatusCode.Forbidden);
                case "@wfm|event/subscriptions/newOrder":
                    if (root.TryGetProperty("payload",out var order)) NewOrder(order);
                    break;
            }
        }
    }

    private void NewOrder(JsonElement raw)
    {
        if (!raw.TryGetProperty("type",out var type) || type.GetString() is not ("buy" or "sell") || !raw.TryGetProperty("itemId",out var id)) return;
        lock (_stateGate)
        {
            foreach (var (item,state) in _states)
            {
                if (item.Id != id.GetString() || type.GetString() != (item.Selling ? "buy" : "sell")) continue;
                var order = MarketService.ParseOrderElement(raw,item.Name,!item.Selling);
                if (order == null || order.Id.Length == 0 || !item.Matches(order) || _alerted.ContainsKey(order.Id)) continue;
                if (!state.Ready || DateTime.UtcNow >= state.Next || state.Best == null ||
                    MatchesTargetPrice(order.Platinum, item.TargetPrice, item.Selling) ||
                    (item.Selling ? order.Platinum >= state.Best : order.Platinum <= state.Best))
                    state.Pending.Add(order.Id);
            }
        }
    }

    public static int? OtherPrice(IEnumerable<MarketSellOrder> offers, MarketSellOrder offer, string ownName, bool selling = false)
    {
        if (offer.SellerName.Length == 0 || offer.SellerName.Equals(ownName,StringComparison.OrdinalIgnoreCase)) return null;
        var other = offers.Where(x => x.SellerName.Length > 0 && !x.SellerName.Equals(offer.SellerName,StringComparison.OrdinalIgnoreCase)
            && !x.SellerName.Equals(ownName,StringComparison.OrdinalIgnoreCase)).ToArray();
        if (other.Select(x=>x.SellerName).Distinct(StringComparer.OrdinalIgnoreCase).Count() < 2) return null;
        int reference = selling ? other.Max(x=>x.Platinum) : other.Min(x=>x.Platinum);
        bool favorable = selling
            ? offer.Platinum - reference >= 3 && offer.Platinum >= reference * 1.1m
            : reference - offer.Platinum >= 3 && offer.Platinum <= reference * 0.9m;
        return favorable ? reference : null;
    }

    public static double? DiscountAverage(int price, IReadOnlyList<TradeDay> days, bool selling = false)
    {
        if (days.Count == 0) return null;
        var average = MarketTradeWeek.Average(days);
        return (selling ? price > average : price < average) ? average : null;
    }

    private async Task VerifyAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            var now = DateTime.UtcNow;
            MarketWatchItem? item;
            State? state;
            HashSet<string> candidates;
            lock (_stateGate)
            {
                (item, state) = _states.Where(x => x.Value.Next <= now && (!x.Value.Ready || x.Value.Pending.Count > 0))
                    .OrderBy(x => x.Value.Next).FirstOrDefault();
                if (item == null || state == null)
                    candidates = [];
                else
                {
                    candidates = state.Pending;
                    state.Pending = [];
                }
            }
            if (item == null || state == null) { await Task.Delay(1000,token); continue; }
            try
            {
                var json = await GetAsync(item.TopUrl(), token);
                var book = MarketService.ParseTopOrdersJson(new MarketItemEntry { Slug = item.Slug },json);
                var offers = (item.Selling ? book.TopBuyOrders : book.TopOrders)
                    .Where(o => item.Matches(o) && o.Status is "ingame" or "online").ToList();
                var computedBest = offers.Count == 0 ? (int?)null : item.Selling ? offers.Max(o => o.Platinum) : offers.Min(o => o.Platinum);
                var updatedUtc = DateTime.UtcNow;

                var day = DateTime.UtcNow.Date;
                bool needHistory;
                (DateTime Day, string Json) hist = default;
                lock (_stateGate)
                    needHistory = !_history.TryGetValue(item.Slug, out hist) || hist.Day != day;
                if (needHistory)
                {
                    try
                    {
                        var history = await GetAsync($"https://api.warframe.market/v1/items/{Uri.EscapeDataString(item.Slug)}/statistics", token);
                        hist = (day, history);
                        lock (_stateGate) _history[item.Slug] = hist;
                    }
                    catch (HttpRequestException ex) when (ex.StatusCode != HttpStatusCode.Forbidden) { }
                }
                IReadOnlyList<TradeDay> days = [];
                double? computedAvg = state.SevenDayAverage;
                if (!string.IsNullOrEmpty(hist.Json))
                {
                    try
                    {
                        var refOrder = offers.FirstOrDefault() ?? item.AsComparableOrder();
                        days = MarketTradeWeek.Parse(hist.Json, day, refOrder);
                        computedAvg = days.Count > 0 ? Math.Round(MarketTradeWeek.Average(days), 1) : null;
                    }
                    catch (Exception ex) when (ex is JsonException or KeyNotFoundException or FormatException or InvalidOperationException) { }
                }

                lock (_stateGate)
                {
                    if (!_states.TryGetValue(item, out var current) || current != state) continue;
                    state.Best = computedBest;
                    state.UpdatedUtc = updatedUtc;
                    state.Ready = true;
                    state.SevenDayAverage = computedAvg;
                    foreach (var key in _alerted.Where(x => x.Value < day.AddDays(-1)).Select(x => x.Key).ToArray()) _alerted.Remove(key);
                }

                // 轨道 A：用户设置了明确目标价时，只要在线最优单达标立即提醒（不要求比次优价低 10%）
                if (item.TargetPrice is int target and > 0 && state.Best is int best && MatchesTargetPrice(best, target, item.Selling))
                {
                    var bestOffer = offers.FirstOrDefault(o =>
                        o.Platinum == best &&
                        o.SellerName.Length > 0 &&
                        !o.SellerName.Equals(self(), StringComparison.OrdinalIgnoreCase) &&
                        !_alerted.ContainsKey(o.Id));
                    if (bestOffer != null)
                    {
                        _alerted[bestOffer.Id] = day;
                        Alert?.Invoke(new MarketWatchAlertInfo(item, bestOffer, target, state.SevenDayAverage, IsTargetHit: true));
                    }
                }

                // 轨道 B：自动捡漏提醒（未设目标价，或勾选了同时开启捡漏）
                if (item.EnableDealAlert || item.TargetPrice is not > 0)
                {
                    foreach (var offer in offers.Where(x => candidates.Contains(x.Id) && x.Platinum == state.Best))
                    {
                        int? other = OtherPrice(offers, offer, self(), item.Selling);
                        if (!other.HasValue || _alerted.ContainsKey(offer.Id)) continue;
                        if (DiscountAverage(offer.Platinum, days, item.Selling) is not double avg) continue;
                        _alerted[offer.Id] = day;
                        Alert?.Invoke(new MarketWatchAlertInfo(item, offer, other.Value, avg, IsTargetHit: false));
                    }
                }
                LastSyncedUtc = DateTime.UtcNow;
                SetStatus("已同步行情");
            }
            catch (HttpRequestException ex) when (ex.StatusCode != HttpStatusCode.Forbidden)
            { state.Pending.UnionWith(candidates); SetStatus(ex.StatusCode == HttpStatusCode.TooManyRequests ? "市场限流，后台复核暂缓" : "行情暂不可用，稍后复核"); }
            catch (Exception ex) when (ex is JsonException or KeyNotFoundException or FormatException or InvalidOperationException)
            { SetStatus("行情格式不符，已跳过本次复核"); }
            state.Next = DateTime.UtcNow.AddSeconds(120);
        }
    }

    private async Task<string> GetAsync(string url,CancellationToken token)
    {
        var wait = _nextHttp - DateTime.UtcNow;
        if (wait > TimeSpan.Zero) await Task.Delay(wait,token);
        _nextHttp = DateTime.UtcNow.AddSeconds(10);
        using var request = new HttpRequestMessage(HttpMethod.Get,url);
        request.Options.Set(MarketHttp.PriorityOption, MarketRequestPriority.Background);
        request.Headers.TryAddWithoutValidation("Crossplay","true");
        using var res = await MarketHttp.Client.SendAsync(request,token);
        if (res.StatusCode == HttpStatusCode.TooManyRequests)
        {
            _backoff = Math.Min(6,_backoff+1);
            var retry = res.Headers.RetryAfter;
            var duration = retry?.Delta ?? (retry?.Date - DateTimeOffset.UtcNow) ?? TimeSpan.FromMinutes(1 << (_backoff-1));
            _nextHttp = DateTime.UtcNow + (duration > TimeSpan.FromSeconds(10) ? duration : TimeSpan.FromSeconds(10));
        }
        res.EnsureSuccessStatusCode(); _backoff = 0;
        return await res.Content.ReadAsStringAsync(token);
    }
}

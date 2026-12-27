using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;

namespace WfToolbox.App.Services;

public enum MarketRequestPriority
{
    High = 0,       // 游戏内即时浮窗：框选查价、开核桃 4 选 1、快捷查价
    Normal = 1,     // 界面主动点击查价、挂单操作、紫卡拍卖
    Background = 2  // 后台批量刷价：我的库存、精通白金快照、行情盯盘
}

internal static class MarketHttp
{
    internal static readonly HttpRequestOptionsKey<MarketRequestPriority> PriorityOption = new("WfToolbox.MarketPriority");
    private static readonly PacedHandler Handler = new() { InnerHandler = new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false } };

    public static HttpClient Client { get; } = Create();
    public static bool IsHighPriorityBusy => Handler.IsHighPriorityBusy;
    public static bool IsRateLimited => Handler.IsRateLimited;

    public static async Task<string> GetStringAsync(string url, MarketRequestPriority priority, CancellationToken token = default)
    {
        using var response = await GetAsync(url, priority, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
    }

    public static Task<HttpResponseMessage> GetAsync(string url, MarketRequestPriority priority, CancellationToken token = default)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Options.Set(PriorityOption, priority);
        return Client.SendAsync(req, token);
    }

    public static TimeSpan GetRetryDelay(HttpResponseMessage response)
    {
        var header = response.Headers.RetryAfter;
        var delay = header?.Delta ?? (header?.Date - DateTimeOffset.UtcNow) ?? TimeSpan.FromMinutes(1);
        return delay > TimeSpan.Zero ? delay : TimeSpan.FromSeconds(1);
    }

    private static HttpClient Create()
    {
        var client = new HttpClient(Handler) { Timeout = TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("WfToolbox/" + Models.AppPaths.AppVersion.TrimStart('v'));
        client.DefaultRequestHeaders.Add("Accept", "application/json");
        client.DefaultRequestHeaders.Add("Platform", "pc");
        return client;
    }

    // 遵循 warframe.market 官方 3 req/s 限流：
    // 1. 三级优先级调度（High > Normal > Background），浮窗查价自动抢占并让后台批量刷价让路；
    // 2. 自适应令牌桶（初始突发 3 个令牌，每 340ms 补充 1 个 ≈ 2.94 req/s），首屏前 3 张卡秒发；
    // 3. 若触发 429/509，遵循 Retry-After 暂停并切入保守模式（突发降为 1）持续 2 分钟。
    private sealed class PacedHandler : DelegatingHandler
    {
        private const double RefillIntervalMs = 340.0;
        private const int HighGraceMs = 1200;

        private sealed class Waiter(MarketRequestPriority priority)
        {
            public MarketRequestPriority Priority { get; } = priority;
            public TaskCompletionSource<bool> Ready { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
            public bool Canceled;
        }

        private readonly object _sync = new();
        private readonly Queue<Waiter>[] _queues = [new(), new(), new()];
        private readonly SemaphoreSlim _signal = new(0);
        private double _tokens = 3.0;
        private long _lastRefill = Environment.TickCount64;
        private long _blockedUntil;
        private long _conservativeUntil;
        private int _highQueued;
        private int _highInFlight;
        private long _lastHighActivityTick;
        private bool _pumpRunning;

        public bool IsHighPriorityBusy
        {
            get
            {
                long now = Environment.TickCount64;
                return Volatile.Read(ref _highQueued) > 0
                    || Volatile.Read(ref _highInFlight) > 0
                    || (Volatile.Read(ref _lastHighActivityTick) > 0 && now - Volatile.Read(ref _lastHighActivityTick) < HighGraceMs);
            }
        }

        public bool IsRateLimited => Volatile.Read(ref _blockedUntil) > Environment.TickCount64;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var priority = request.Options.TryGetValue(PriorityOption, out var p) ? p : MarketRequestPriority.Normal;
            var waiter = new Waiter(priority);
            using var reg = token.Register(() =>
            {
                bool wasHigh = false;
                lock (_sync)
                {
                    if (!waiter.Canceled)
                    {
                        waiter.Canceled = true;
                        if (priority == MarketRequestPriority.High) wasHigh = true;
                    }
                }
                if (wasHigh) Interlocked.Decrement(ref _highQueued);
                waiter.Ready.TrySetCanceled(token);
            });

            lock (_sync)
            {
                if (token.IsCancellationRequested) throw new OperationCanceledException(token);
                _queues[(int)priority].Enqueue(waiter);
                if (priority == MarketRequestPriority.High)
                {
                    Interlocked.Increment(ref _highQueued);
                    Volatile.Write(ref _lastHighActivityTick, Environment.TickCount64);
                }
                if (!_pumpRunning)
                {
                    _pumpRunning = true;
                    _ = Task.Run(PumpLoopAsync);
                }
            }
            _signal.Release();

            bool rateLimited = await waiter.Ready.Task.ConfigureAwait(false);
            if (rateLimited)
            {
                long remaining = Math.Max(1000, Volatile.Read(ref _blockedUntil) - Environment.TickCount64);
                var paused = new HttpResponseMessage(HttpStatusCode.TooManyRequests) { RequestMessage = request };
                paused.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromMilliseconds(remaining));
                return paused;
            }

            if (priority == MarketRequestPriority.High)
            {
                Interlocked.Increment(ref _highInFlight);
                Volatile.Write(ref _lastHighActivityTick, Environment.TickCount64);
            }
            try
            {
                var response = await base.SendAsync(request, token).ConfigureAwait(false);
                if (response.StatusCode == HttpStatusCode.TooManyRequests || (int)response.StatusCode == 509)
                {
                    long now = Environment.TickCount64;
                    long until = now + (long)GetRetryDelay(response).TotalMilliseconds;
                    long previous;
                    do { previous = Volatile.Read(ref _blockedUntil); }
                    while (previous < until && Interlocked.CompareExchange(ref _blockedUntil, until, previous) != previous);
                    Volatile.Write(ref _conservativeUntil, until + 120_000);
                }
                return response;
            }
            finally
            {
                if (priority == MarketRequestPriority.High)
                {
                    Volatile.Write(ref _lastHighActivityTick, Environment.TickCount64);
                    Interlocked.Decrement(ref _highInFlight);
                    _signal.Release();
                }
            }
        }

        private async Task PumpLoopAsync()
        {
            while (true)
            {
                int waitMs = 0;
                Waiter? next = null;
                bool rateLimited = false;

                lock (_sync)
                {
                    PruneCanceledLocked();
                    if (_queues[0].Count == 0 && _queues[1].Count == 0 && _queues[2].Count == 0)
                    {
                        _pumpRunning = false;
                        return;
                    }

                    long now = Environment.TickCount64;
                    double maxTokens = now < Volatile.Read(ref _conservativeUntil) ? 1.0 : 3.0;
                    double elapsed = Math.Max(0, now - _lastRefill);
                    if (elapsed > 0)
                    {
                        _tokens = Math.Min(maxTokens, _tokens + elapsed / RefillIntervalMs);
                        _lastRefill = now;
                    }

                    int chosenQueue = -1;
                    if (_queues[0].Count > 0) chosenQueue = 0;
                    else if (_queues[1].Count > 0) chosenQueue = 1;
                    else if (_queues[2].Count > 0)
                    {
                        if (Volatile.Read(ref _highInFlight) > 0)
                        {
                            waitMs = 150;
                        }
                        else
                        {
                            long lastHigh = Volatile.Read(ref _lastHighActivityTick);
                            long graceLeft = lastHigh > 0 ? HighGraceMs - (now - lastHigh) : 0;
                            if (graceLeft > 0) waitMs = (int)Math.Min(graceLeft, 250);
                            else chosenQueue = 2;
                        }
                    }

                    if (chosenQueue >= 0)
                    {
                        if (Volatile.Read(ref _blockedUntil) > now)
                        {
                            next = DequeueValidLocked(chosenQueue);
                            rateLimited = true;
                        }
                        else if (_tokens >= 1.0)
                        {
                            next = DequeueValidLocked(chosenQueue);
                            if (next != null) _tokens -= 1.0;
                        }
                        else
                        {
                            waitMs = Math.Max(15, (int)Math.Ceiling((1.0 - _tokens) * RefillIntervalMs));
                        }
                    }
                }

                if (next != null)
                {
                    next.Ready.TrySetResult(rateLimited);
                    continue;
                }

                if (waitMs > 0)
                {
                    using var delayCts = new CancellationTokenSource(waitMs);
                    try { await _signal.WaitAsync(delayCts.Token).ConfigureAwait(false); }
                    catch (OperationCanceledException) { }
                }
            }
        }

        private void PruneCanceledLocked()
        {
            for (int i = 0; i < 3; i++)
                while (_queues[i].Count > 0 && _queues[i].Peek().Canceled)
                    _queues[i].Dequeue();
        }

        private Waiter? DequeueValidLocked(int q)
        {
            while (_queues[q].Count > 0)
            {
                var w = _queues[q].Dequeue();
                if (w.Canceled) continue;
                w.Canceled = true; // 标记已出队，避免取消回调重复递减 _highQueued
                if (q == 0) Interlocked.Decrement(ref _highQueued);
                return w;
            }
            return null;
        }
    }
}

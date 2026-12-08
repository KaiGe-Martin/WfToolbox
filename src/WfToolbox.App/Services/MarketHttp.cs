using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;

namespace WfToolbox.App.Services;

internal static class MarketHttp
{
    public static HttpClient Client { get; } = Create();

    public static TimeSpan GetRetryDelay(HttpResponseMessage response)
    {
        var header = response.Headers.RetryAfter;
        var delay = header?.Delta ?? (header?.Date - DateTimeOffset.UtcNow) ?? TimeSpan.FromMinutes(1);
        return delay > TimeSpan.Zero ? delay : TimeSpan.FromSeconds(1);
    }

    private static HttpClient Create()
    {
        var handler = new PacedHandler { InnerHandler = new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false } };
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("WfToolbox/" + Models.AppPaths.AppVersion.TrimStart('v'));
        client.DefaultRequestHeaders.Add("Accept", "application/json");
        client.DefaultRequestHeaders.Add("Platform", "pc");
        return client;
    }

    private sealed class PacedHandler : DelegatingHandler
    {
        private readonly SemaphoreSlim gate = new(1, 1);
        private long nextStart;
        private long blockedUntil;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            await gate.WaitAsync(token).ConfigureAwait(false);
            try
            {
                long delay = nextStart - Environment.TickCount64;
                if (delay > 0) await Task.Delay((int)delay, token).ConfigureAwait(false);
                long remaining = Volatile.Read(ref blockedUntil) - Environment.TickCount64;
                if (remaining > 0)
                {
                    var paused = new HttpResponseMessage(HttpStatusCode.TooManyRequests) { RequestMessage = request };
                    paused.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromMilliseconds(remaining));
                    return paused;
                }
                nextStart = Environment.TickCount64 + 350;
            }
            finally { gate.Release(); }
            var response = await base.SendAsync(request, token).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.TooManyRequests || (int)response.StatusCode == 509)
            {
                long until = Environment.TickCount64 + (long)GetRetryDelay(response).TotalMilliseconds;
                long previous;
                do { previous = Volatile.Read(ref blockedUntil); }
                while (previous < until && Interlocked.CompareExchange(ref blockedUntil, until, previous) != previous);
            }
            return response;
        }
    }
}

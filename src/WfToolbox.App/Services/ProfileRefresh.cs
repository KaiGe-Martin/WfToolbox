using System.Net;
using System.Net.Http;

namespace WfToolbox.App.Services;

internal sealed class ProfileRefresh(DateTime start)
{
    private DateTime _next = start.AddSeconds(10);
    private bool _startup = true;

    internal bool Due(DateTime now, string gid, Func<bool> inForeground)
    {
        if (now < _next || !AccountMasteryService.IsValidGid(gid)) return false;
        if (_startup || inForeground()) return true;
        _next = now.AddSeconds(15);
        return false;
    }

    internal void Requested(DateTime now)
    {
        _startup = false;
        _next = now.AddMinutes(30);
    }

    internal static DateTime ServerLimit(HttpResponseMessage response, DateTime now)
    {
        var headers = response.Headers;
        var wait = response.StatusCode switch
        {
            HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized => TimeSpan.FromDays(1),
            HttpStatusCode.TooManyRequests => TimeSpan.FromHours(1),
            _ => TimeSpan.FromSeconds(30)
        };
        var retry = headers.RetryAfter?.Delta ?? headers.RetryAfter?.Date?.UtcDateTime - now;
        if (retry > wait) wait = retry.Value;
        if (response.IsSuccessStatusCode && headers.CacheControl?.MaxAge is { } maxAge)
        {
            var remaining = maxAge - (headers.Age ?? TimeSpan.Zero);
            if (remaining > wait) wait = remaining;
        }
        return now + wait;
    }
}

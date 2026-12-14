using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using WfToolbox.App.Services;
using Xunit;

namespace WfToolbox.Tests;

public class ProfileRefreshTests
{
    [Fact]
    public void FirstRefreshNeedsGidAndTenSecondsThenRequiresForeground()
    {
        var start = DateTime.UtcNow;
        var schedule = new ProfileRefresh(start);
        const string gid = "0123456789abcdef01234567";
        Assert.False(schedule.Due(start.AddSeconds(9), gid, () => true));
        Assert.False(schedule.Due(start.AddSeconds(10), "", () => true));
        var first = start.AddSeconds(10);
        Assert.True(schedule.Due(first, gid, () => false));
        schedule.Requested(first);
        Assert.False(schedule.Due(first.AddMinutes(29), gid, () => true));
        Assert.False(schedule.Due(first.AddMinutes(30), gid, () => false));
        Assert.True(schedule.Due(first.AddMinutes(31), gid, () => true));
        schedule.Requested(first.AddMinutes(31));
        Assert.False(schedule.Due(first.AddMinutes(32), gid, () => true));
    }

    [Fact]
    public void RespectsLongerCacheAndServerCooldown()
    {
        var now = DateTime.UtcNow;
        using var response = new HttpResponseMessage(HttpStatusCode.OK);
        response.Headers.CacheControl = new CacheControlHeaderValue { MaxAge = TimeSpan.FromHours(2) };
        response.Headers.Age = TimeSpan.FromMinutes(15);
        Assert.Equal(now.AddMinutes(105), ProfileRefresh.ServerLimit(response, now));
        response.StatusCode = HttpStatusCode.TooManyRequests;
        response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromHours(4));
        Assert.Equal(now.AddHours(4), ProfileRefresh.ServerLimit(response, now));
        response.Headers.RetryAfter = null;
        Assert.True(ProfileRefresh.ServerLimit(response, now) >= now.AddHours(1));
        response.StatusCode = HttpStatusCode.Forbidden;
        Assert.True(ProfileRefresh.ServerLimit(response, now) >= now.AddDays(1));
    }
}

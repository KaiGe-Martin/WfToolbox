using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using WfToolbox.App.Services;
using Xunit;

namespace WfToolbox.Tests;

public sealed class UpdateDownloaderTests : IDisposable
{
    private readonly DirectoryInfo _temp = Directory.CreateTempSubdirectory();
    public void Dispose() => _temp.Delete(true);

    private sealed class Handler(Func<Uri, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
            => send(request.RequestUri!, token);
    }

    private sealed class Reports : IProgress<UpdateProgress>
    {
        internal List<UpdateProgress> Values { get; } = [];
        public void Report(UpdateProgress value) => Values.Add(value);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BadArchiveThenTimeoutThenValidMirror(bool standalone)
    {
        using var zip = new MemoryStream();
        using (var archive = new ZipArchive(zip, ZipArchiveMode.Create, true)) archive.CreateEntry("test");
        var bytes = zip.ToArray();
        var hash = Convert.ToHexString(SHA256.HashData(bytes));
        var package = new UpdatePackage("1.2.3", "", standalone ? "" : hash, standalone ? hash : "");
        var requests = new List<Uri>();
        using var client = new HttpClient(new Handler(async (url, token) =>
        {
            requests.Add(url);
            if (requests.Count == 2) await Task.Delay(Timeout.Infinite, token);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(requests.Count == 1 ? new byte[128] : bytes)
            };
        }));
        var downloader = new UpdateDownloader(client, "example/tool", TimeSpan.FromMilliseconds(100));
        var progress = new Reports();
        var path = Path.Combine(_temp.FullName, "download.zip");
        await downloader.DownloadAsync(package, standalone, path, progress, CancellationToken.None);
        Assert.Equal(bytes, File.ReadAllBytes(path));
        Assert.Equal(new[] { "cnb.cool", "github.com", "gh-proxy.com" }, requests.Select(u => u.Host));
        Assert.All(requests, u => Assert.EndsWith(standalone ? "_win-x64_standalone.zip" : "v1.2.3.zip", u.AbsolutePath));
        Assert.Contains("/example/tool/-/releases/download/v1.2.3/", requests[0].AbsolutePath);
        Assert.Equal(bytes.Length, progress.Values.Last().Bytes);
    }

    [Fact]
    public async Task InvalidManifestTriesOtherSourcesWithoutSendingInstallationId()
    {
        var requests = new List<Uri>();
        using var client = new HttpClient(new Handler((url, _) =>
        {
            requests.Add(url);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(requests.Count == 2 ? "<html>login</html>" : "{}")
            });
        }));
        var downloader = new UpdateDownloader(client, "example/tool", TimeSpan.FromSeconds(2));
        await Assert.ThrowsAsync<HttpRequestException>(() => downloader.ManifestAsync("sample-install-id"));
        Assert.Contains("sample-install-id", requests[0].Query);
        Assert.Equal("cnb.cool", requests[1].Host);
        Assert.All(requests.Skip(1), u => Assert.True(u.Query == "" && !u.AbsoluteUri.Contains("sample-install-id")));
    }

    private sealed class StalledStream : MemoryStream
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default)
        {
            await Task.Delay(Timeout.Infinite, token);
            return 0;
        }
    }

    [Fact]
    public async Task StalledBodySwitchesSourcesAndResetsOutput()
    {
        using var zip = new MemoryStream();
        using (var archive = new ZipArchive(zip, ZipArchiveMode.Create, true)) archive.CreateEntry("test");
        var bytes = zip.ToArray();
        var package = new UpdatePackage("1.2.3", "", Convert.ToHexString(SHA256.HashData(bytes)), "");
        int requests = 0;
        using var client = new HttpClient(new Handler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = ++requests == 1 ? new StreamContent(new StalledStream()) : new ByteArrayContent(bytes)
            })));
        var downloader = new UpdateDownloader(client, "example/tool", TimeSpan.FromMilliseconds(150));
        var path = Path.Combine(_temp.FullName, "download.zip");
        await downloader.DownloadAsync(package, false, path, new Reports(), CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(2, requests);
        Assert.Equal(bytes, File.ReadAllBytes(path));
    }

    [Fact]
    public async Task CancellationNeverStartsAnotherDownload()
    {
        using var cancel = new CancellationTokenSource();
        int requests = 0;
        using var client = new HttpClient(new Handler((_, token) =>
        {
            requests++;
            cancel.Cancel();
            return Task.FromCanceled<HttpResponseMessage>(token);
        }));
        var downloader = new UpdateDownloader(client, "example/tool", TimeSpan.FromSeconds(2));
        var path = Path.Combine(_temp.FullName, "download.zip");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            downloader.DownloadAsync(new("1.2.3", "", "", ""), false, path, new Reports(), cancel.Token));
        Assert.Equal(1, requests);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void DefaultDownloaderUsesInfiniteHttpTimeoutAndRelaxedStallTimeout()
    {
        Assert.Equal(Timeout.InfiniteTimeSpan, UpdateDownloader.Default.HttpTimeout);
        Assert.True(UpdateDownloader.Default.StallTimeout >= TimeSpan.FromSeconds(20));
    }

    [Fact]
    public async Task NoCorruptDownloadLeftIfAllSourcesFail()
    {
        using var client = new HttpClient(new Handler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("bad") })));
        var downloader = new UpdateDownloader(client, "", TimeSpan.FromSeconds(2));
        var path = Path.Combine(_temp.FullName, "download.zip");
        await Assert.ThrowsAsync<HttpRequestException>(() =>
            downloader.DownloadAsync(new("1.2.3", "", "", ""), false, path, new Reports(), CancellationToken.None));
        Assert.False(File.Exists(path));
    }
}

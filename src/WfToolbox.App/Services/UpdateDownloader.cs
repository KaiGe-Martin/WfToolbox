using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;

namespace WfToolbox.App.Services;

internal readonly record struct UpdateProgress(string Source, long Bytes, long? Total, double BytesPerSecond);

internal sealed class UpdateDownloader(HttpClient http, string repository, TimeSpan stallTimeout)
{
    private const string Worker = "https://wftoolbox-update.martin-portfolio-private-deployment.workers.dev/update.json";
    private static readonly string Repository = typeof(UpdateDownloader).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "CnbRepository")?.Value ?? "";
    internal static readonly UpdateDownloader Default = new(
        new HttpClient(new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(15) })
        {
            Timeout = Timeout.InfiniteTimeSpan,
            MaxResponseContentBufferSize = 65536
        },
        Repository, TimeSpan.FromSeconds(25));

    internal TimeSpan HttpTimeout => http.Timeout;
    internal TimeSpan StallTimeout => stallTimeout;

    internal string Home => repository.Length == 0 ? UpdatePackage.Releases + "/latest" : $"https://cnb.cool/{repository}";

    private IEnumerable<(string Name, string Url)> Sources(string suffix)
    {
        if (repository.Length > 0) yield return ("腾讯 CNB", Home + "/-/releases" + suffix);
        var github = UpdatePackage.Releases + suffix;
        yield return ("GitHub", github);
        yield return ("备用中转", "https://gh-proxy.com/" + github);
        yield return ("备用中转 2", "https://ghproxy.net/" + github);
    }

    internal async Task<string> ManifestAsync(string installId)
    {
        var worker = $"{Worker}?v={UpdatePackage.Current.ToString(3)}&id={Uri.EscapeDataString(installId)}";
        // 仅统计服务接收安装编号。各备选源只访问公开清单。
        var urls = Sources("/latest/download/update.json").Select(s => s.Url).Prepend(worker);
        foreach (var url in urls)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            try
            {
                var manifest = await http.GetStringAsync(url, timeout.Token).ConfigureAwait(false);
                _ = UpdatePackage.Read(manifest);
                return manifest;
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException
                or InvalidDataException or JsonException or FormatException or KeyNotFoundException
                or InvalidOperationException or System.Security.Cryptography.CryptographicException) { }
        }
        throw new HttpRequestException("各线路均未返回有效的更新清单，请稍后重试。");
    }

    internal async Task DownloadAsync(UpdatePackage package, bool standalone, string path,
        IProgress<UpdateProgress> progress, CancellationToken cancellation)
    {
        var errors = new List<string>();
        foreach (var (name, url) in Sources(package.DownloadPath(standalone)))
        {
            cancellation.ThrowIfCancellationRequested();
            progress.Report(new(name, 0, null, 0));
            try
            {
                await TransferAsync(name, url, path, progress, cancellation).ConfigureAwait(false);
                cancellation.ThrowIfCancellationRequested();
                // 损坏、截断或被替换的文件均换源重下，安装器仍独立验签和校验。
                using var archive = package.Open(path, standalone);
                return;
            }
            catch (Exception ex) when (!cancellation.IsCancellationRequested &&
                ex is HttpRequestException or OperationCanceledException or IOException or InvalidDataException)
            {
                if (File.Exists(path)) File.Delete(path);
                var reason = ex is OperationCanceledException ? "超时" :
                    ex is InvalidDataException ? "文件校验失败" : "下载失败";
                errors.Add($"{name} {reason}");
            }
        }
        throw new HttpRequestException(string.Join("，", errors) + "。");
    }

    private async Task TransferAsync(string name, string url, string path,
        IProgress<UpdateProgress> progress, CancellationToken cancellation)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        limit.CancelAfter(TimeSpan.FromMinutes(15));
        using var idle = CancellationTokenSource.CreateLinkedTokenSource(limit.Token);
        idle.CancelAfter(stallTimeout);
        using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, idle.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        const long maxBytes = 256L * 1024 * 1024;
        var total = response.Content.Headers.ContentLength;
        if (total > maxBytes) throw new InvalidDataException();
        await using var input = await response.Content.ReadAsStreamAsync(idle.Token).ConfigureAwait(false);
        await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true);
        var buffer = new byte[81920];
        var clock = Stopwatch.StartNew();
        long received = 0, previous = 0;
        while (true)
        {
            idle.CancelAfter(stallTimeout);
            var count = await input.ReadAsync(buffer.AsMemory(), idle.Token).ConfigureAwait(false);
            if (count == 0) break;
            received += count;
            if (received > maxBytes) throw new InvalidDataException();
            await output.WriteAsync(buffer.AsMemory(0, count), limit.Token).ConfigureAwait(false);
            if (clock.ElapsedMilliseconds < 250 && received != total) continue;
            progress.Report(new(name, received, total, (received - previous) / Math.Max(0.001, clock.Elapsed.TotalSeconds)));
            previous = received;
            clock.Restart();
        }
        if (received == 0 || (total.HasValue && received != total)) throw new InvalidDataException();
    }
}

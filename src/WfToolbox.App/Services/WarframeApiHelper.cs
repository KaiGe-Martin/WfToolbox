using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using WfToolbox.App.Models;

namespace WfToolbox.App.Services;

/// <summary>按需下载并调用 warframe-api-helper，取得当前登录账号的库存。</summary>
internal static class WarframeApiHelper
{
    internal const string Version = "1.1.3";
    // 组件会继承管理员权限运行，因此固定版本与哈希；升级版本时须先审查上游改动
    private const string ExpectedSha256 = "13F7A525FC1B476D261EF779C95B3A0D9E645950FFFD0FBBA904313BCFC24E95";
    private const string ReleaseUrl =
        $"https://github.com/hex-call/warframe-api-helper/releases/download/{Version}/warframe-api-helper.exe";
    private static readonly string[] Sources =
        [ReleaseUrl, "https://gh-proxy.com/" + ReleaseUrl, "https://ghproxy.net/" + ReleaseUrl];

    private static readonly HttpClient Http = CreateClient();

    private static string ExePath =>
        Path.Combine(AppPaths.ConfigDir, "components", "warframe-api-helper", Version, "warframe-api-helper.exe");

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30), MaxResponseContentBufferSize = 8 * 1024 * 1024 };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("WfToolbox/2.0");
        return client;
    }

    internal static bool IsInstalled()
    {
        using var file = OpenVerified(ExePath);
        return file != null;
    }

    internal static async Task<string> FetchAsync(Action<string> report, CancellationToken cancel)
    {
        report("1/3 准备组件");
        if (!IsInstalled()) await DownloadAsync(ExePath, cancel).ConfigureAwait(false);
        // 运行期间保持只读占用，防止校验后被替换
        using var locked = OpenVerified(ExePath)
            ?? throw new InvalidOperationException("warframe-api-helper 校验失败，可能被安全软件拦截。");
        report("2/3 读取库存");
        return await RunAsync(ExePath, cancel).ConfigureAwait(false);
    }

    internal static FileStream? OpenVerified(string path)
    {
        if (!File.Exists(path)) return null;
        var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (Convert.ToHexString(SHA256.HashData(file)) == ExpectedSha256) return file;
        file.Dispose();
        return null;
    }

    internal static async Task DownloadAsync(string target, CancellationToken cancel)
    {
        foreach (var url in Sources)
        {
            byte[] bytes;
            try { bytes = await Http.GetByteArrayAsync(url, cancel).ConfigureAwait(false); }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancel.IsCancellationRequested) { continue; }
            if (Convert.ToHexString(SHA256.HashData(bytes)) != ExpectedSha256) continue;

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            var temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                await File.WriteAllBytesAsync(temp, bytes, cancel).ConfigureAwait(false);
                File.Move(temp, target, true);
                return;
            }
            finally { File.Delete(temp); }
        }
        throw new InvalidOperationException("warframe-api-helper 下载失败，请检查网络后重试。");
    }

    internal static async Task<string> RunAsync(string exe, CancellationToken cancel)
    {
        var work = Directory.CreateTempSubdirectory("WfToolbox-inventory-").FullName;
        try
        {
            using var process = Process.Start(new ProcessStartInfo(exe)
            {
                WorkingDirectory = work,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true
            }) ?? throw new InvalidOperationException("无法启动 warframe-api-helper。");
            process.StandardInput.Close(); // 组件结尾会等待按键，关闭输入才能自动退出

            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            limit.CancelAfter(TimeSpan.FromMinutes(2));
            try
            {
                // 输出中含登录凭证，直接丢弃
                await process.StandardOutput.BaseStream.CopyToAsync(Stream.Null, limit.Token).ConfigureAwait(false);
                await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit(5000);
                cancel.ThrowIfCancellationRequested();
                throw new TimeoutException("warframe-api-helper 运行超时，请重试。");
            }

            return process.ExitCode switch
            {
                0 => ValidateInventory(await File.ReadAllTextAsync(Path.Combine(work, "inventory.json"), cancel).ConfigureAwait(false)),
                1 => throw new InvalidOperationException("未检测到游戏，请先启动并登录 Warframe。"),
                2 => throw new InvalidOperationException("无法访问游戏进程，请重启游戏后重试。"),
                3 => throw new InvalidOperationException("未找到登录信息，请登录进入游戏后重试。"),
                5 or 6 => throw new InvalidOperationException("游戏服务器没有返回库存，请稍后重试。"),
                var code => throw new InvalidOperationException($"warframe-api-helper 异常退出（{code}）。")
            };
        }
        finally
        {
            try { Directory.Delete(work, true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    // 错误响应若当作库存导入，会把已有库存清空
    internal static string ValidateInventory(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                doc.RootElement.TryGetProperty("MiscItems", out var items) && items.ValueKind == JsonValueKind.Array)
                return json;
        }
        catch (JsonException) { }
        throw new InvalidDataException("游戏服务器返回的不是有效库存，请稍后重试。");
    }
}

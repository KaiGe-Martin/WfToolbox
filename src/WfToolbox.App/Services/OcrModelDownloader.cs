using System.Diagnostics;
using System.IO;
using System.Net.Http;
using WfToolbox.App.Models;

namespace WfToolbox.App.Services;

/// <summary>
/// 首次启动时在后台自动拉取并缓存 RapidOCR (PP-OCRv6 Small) ONNX 模型至 config/ocr_models。
/// 下载期间全站自动降级使用系统内置 Windows OCR，下载完成后无缝切回高精度离线 ONNX OCR。
/// </summary>
internal static class OcrModelDownloader
{
    internal const string DetFileName = "PP-OCRv6_det_small.onnx";
    internal const string RecFileName = "PP-OCRv6_rec_small.onnx";

    private static readonly (string FileName, long MinBytes, string[] Urls)[] Models =
    [
        (
            DetFileName,
            8_000_000,
            [
                "https://www.modelscope.cn/models/RapidAI/RapidOCR/resolve/master/onnx/PP-OCRv6/det/PP-OCRv6_det_small.onnx",
                "https://huggingface.co/DjB314/RapidOCR/resolve/main/v3.9.2/onnx/PP-OCRv6/det/PP-OCRv6_det_small.onnx"
            ]
        ),
        (
            RecFileName,
            18_000_000,
            [
                "https://www.modelscope.cn/models/RapidAI/RapidOCR/resolve/master/onnx/PP-OCRv6/rec/PP-OCRv6_rec_small.onnx",
                "https://huggingface.co/DjB314/RapidOCR/resolve/main/v3.9.2/onnx/PP-OCRv6/rec/PP-OCRv6_rec_small.onnx"
            ]
        )
    ];

    private static readonly HttpClient Http = CreateClient();
    private static int _startedFlag;

    internal static string CacheDir => Path.Combine(AppPaths.ConfigDir, "ocr_models");

    internal static string? ResolveExistingModelPath(string fileName)
    {
        var cached = Path.Combine(CacheDir, fileName);
        if (File.Exists(cached) && new FileInfo(cached).Length > 1_000_000)
            return cached;

        var bundled = Path.Combine(AppContext.BaseDirectory, "Assets", "RivenOcr", fileName);
        if (File.Exists(bundled) && new FileInfo(bundled).Length > 1_000_000)
            return bundled;

        return null;
    }

    internal static Task EnsureModelsAsync()
    {
        if (Interlocked.CompareExchange(ref _startedFlag, 1, 0) != 0)
            return Task.CompletedTask;

        return Task.Run(async () =>
        {
            try
            {
                Directory.CreateDirectory(CacheDir);
                bool allReady = true;
                foreach (var (fileName, minBytes, urls) in Models)
                {
                    if (ResolveExistingModelPath(fileName) != null) continue;
                    bool ok = await DownloadModelAsync(fileName, minBytes, urls);
                    if (!ok) allReady = false;
                }

                if (allReady)
                {
                    try { ScreenTextOcr.Prepare(); } catch { }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"OCR model background sync skipped: {ex.Message}");
            }
        });
    }

    private static async Task<bool> DownloadModelAsync(string fileName, long minBytes, string[] urls)
    {
        var target = Path.Combine(CacheDir, fileName);
        foreach (var url in urls)
        {
            var temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
                if (!response.IsSuccessStatusCode) continue;

                await using (var remote = await response.Content.ReadAsStreamAsync())
                await using (var local = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true))
                {
                    await remote.CopyToAsync(local);
                }

                if (new FileInfo(temp).Length >= minBytes)
                {
                    File.Move(temp, target, true);
                    return true;
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"OCR model download failed from {url}: {ex.Message}");
            }
            finally
            {
                try { if (File.Exists(temp)) File.Delete(temp); } catch { }
            }
        }
        return false;
    }

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("WfToolbox/0.9");
        return client;
    }
}

using System.Diagnostics;
using System.IO;
using System.Net.Http;
using WfToolbox.App.Models;

namespace WfToolbox.App.Services;

/// <summary>
/// 首次启动时在后台自动拉取并缓存 RapidOCR (PP-OCRv6 Small) ONNX 模型至 config/ocr_models。
/// 下载期间或缺少 VC++ 运行库时自动降级使用系统内置 Windows OCR，模型就绪后无缝切回高精度离线 ONNX OCR。
/// </summary>
internal static class OcrModelDownloader
{
    internal const string DetFileName = "PP-OCRv6_det_small.onnx";
    internal const string RecFileName = "PP-OCRv6_rec_small.onnx";

    private static readonly (string FileName, long MinBytes, long ExpectedBytes, string[] Urls)[] Models =
    [
        (
            DetFileName,
            8_000_000,
            9_929_594,
            [
                "https://www.modelscope.cn/models/RapidAI/RapidOCR/resolve/master/onnx/PP-OCRv6/det/PP-OCRv6_det_small.onnx",
                "https://huggingface.co/DjB314/RapidOCR/resolve/main/v3.9.2/onnx/PP-OCRv6/det/PP-OCRv6_det_small.onnx"
            ]
        ),
        (
            RecFileName,
            18_000_000,
            21_234_383,
            [
                "https://www.modelscope.cn/models/RapidAI/RapidOCR/resolve/master/onnx/PP-OCRv6/rec/PP-OCRv6_rec_small.onnx",
                "https://huggingface.co/DjB314/RapidOCR/resolve/main/v3.9.2/onnx/PP-OCRv6/rec/PP-OCRv6_rec_small.onnx"
            ]
        )
    ];

    private static readonly HttpClient Http = CreateClient();
    private static int _startedFlag;
    private static double _progress;
    private static bool _lastFailed;
    private static string? _lastError;

    internal static event Action<OcrStatusSnapshot>? StatusChanged;

    internal static string CacheDir => Path.Combine(AppPaths.ConfigDir, "ocr_models");

    internal static bool AreModelsReady =>
        ResolveExistingModelPath(DetFileName) != null && ResolveExistingModelPath(RecFileName) != null;

    internal static bool IsDownloading => Volatile.Read(ref _startedFlag) == 1 && !AreModelsReady;

    internal static OcrStatusSnapshot GetSnapshot()
    {
        if (!OcrRuntimeEnvironment.IsVcRuntimeAvailable(out var missing))
            return new OcrStatusSnapshot(OcrEngineState.MissingRuntime, 0, missing);
        if (AreModelsReady)
            return new OcrStatusSnapshot(OcrEngineState.Ready, 1.0);
        if (IsDownloading)
            return new OcrStatusSnapshot(OcrEngineState.Downloading, Volatile.Read(ref _progress));
        if (_lastFailed)
            return new OcrStatusSnapshot(OcrEngineState.DownloadFailed, 0, "", _lastError);
        return new OcrStatusSnapshot(OcrEngineState.PendingDownload, 0);
    }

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
        if (!OcrRuntimeEnvironment.IsVcRuntimeAvailable(out var missing))
        {
            Notify(new OcrStatusSnapshot(OcrEngineState.MissingRuntime, 0, missing));
            return Task.CompletedTask;
        }
        if (AreModelsReady)
        {
            Volatile.Write(ref _progress, 1.0);
            _lastFailed = false;
            _lastError = null;
            return Task.CompletedTask;
        }
        if (Interlocked.CompareExchange(ref _startedFlag, 1, 0) != 0)
            return Task.CompletedTask;

        _lastFailed = false;
        _lastError = null;

        return Task.Run(async () =>
        {
            bool allReady = true;
            try
            {
                Directory.CreateDirectory(CacheDir);
                long totalExpected = Models.Sum(m => m.ExpectedBytes);
                long completedBytes = 0;
                foreach (var m in Models)
                {
                    if (ResolveExistingModelPath(m.FileName) != null)
                        completedBytes += m.ExpectedBytes;
                }
                ReportProgress(completedBytes, totalExpected, force: true);

                foreach (var (fileName, minBytes, expectedBytes, urls) in Models)
                {
                    if (ResolveExistingModelPath(fileName) != null) continue;
                    long baseBytes = completedBytes;
                    bool ok = await DownloadModelAsync(fileName, minBytes, expectedBytes, urls,
                        (got, fileTotal) =>
                        {
                            long denom = Math.Max(fileTotal, expectedBytes);
                            long scaled = denom > 0 ? Math.Min(expectedBytes, (long)(got * (expectedBytes / (double)denom))) : 0;
                            ReportProgress(baseBytes + scaled, totalExpected, force: false);
                        });
                    if (!ok)
                    {
                        allReady = false;
                    }
                    else
                    {
                        completedBytes += expectedBytes;
                        ReportProgress(completedBytes, totalExpected, force: true);
                    }
                }

                if (allReady && AreModelsReady)
                {
                    try { ScreenTextOcr.Prepare(); } catch { }
                    Volatile.Write(ref _progress, 1.0);
                    _lastFailed = false;
                    _lastError = null;
                    Notify(new OcrStatusSnapshot(OcrEngineState.Ready, 1.0));
                }
                else
                {
                    _lastFailed = true;
                    _lastError ??= "模型下载未完成，请检查网络后重试";
                    Notify(new OcrStatusSnapshot(OcrEngineState.DownloadFailed, 0, "", _lastError));
                }
            }
            catch (Exception ex)
            {
                allReady = false;
                _lastFailed = true;
                _lastError = ex.Message;
                Debug.WriteLine($"OCR model background sync skipped: {ex.Message}");
                Notify(new OcrStatusSnapshot(OcrEngineState.DownloadFailed, 0, "", ex.Message));
            }
            finally
            {
                if (!allReady || !AreModelsReady)
                    Interlocked.Exchange(ref _startedFlag, 0);
            }
        });
    }

    private static long _lastNotifyTick;
    private static void ReportProgress(long current, long total, bool force)
    {
        double ratio = total > 0 ? Math.Clamp(current / (double)total, 0, 0.99) : 0;
        Volatile.Write(ref _progress, ratio);
        long now = Environment.TickCount64;
        if (!force && now - Volatile.Read(ref _lastNotifyTick) < 120) return;
        Volatile.Write(ref _lastNotifyTick, now);
        Notify(new OcrStatusSnapshot(OcrEngineState.Downloading, ratio));
    }

    private static void Notify(OcrStatusSnapshot snapshot) => StatusChanged?.Invoke(snapshot);

    private static async Task<bool> DownloadModelAsync(
        string fileName, long minBytes, long expectedBytes, string[] urls, Action<long, long> onBytes)
    {
        var target = Path.Combine(CacheDir, fileName);
        foreach (var url in urls)
        {
            var temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
                if (!response.IsSuccessStatusCode) continue;

                long contentLength = response.Content.Headers.ContentLength ?? expectedBytes;
                long received = 0;
                var buffer = new byte[81920];
                await using (var remote = await response.Content.ReadAsStreamAsync())
                await using (var local = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true))
                {
                    int read;
                    while ((read = await remote.ReadAsync(buffer)) > 0)
                    {
                        await local.WriteAsync(buffer.AsMemory(0, read));
                        received += read;
                        onBytes(received, contentLength);
                    }
                }

                if (new FileInfo(temp).Length >= minBytes)
                {
                    File.Move(temp, target, true);
                    return true;
                }
            }
            catch (Exception ex)
            {
                _lastError = ex.Message;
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

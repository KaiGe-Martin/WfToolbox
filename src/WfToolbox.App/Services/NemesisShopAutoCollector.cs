using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;

namespace WfToolbox.App.Services;

/// <summary>
/// 中继站（Ergo Glast）与 1999 商场（埃莉诺）武器商店极速静默后台采集器：
/// - 平时 0 截屏、0 CPU；仅在 EE.log 检测到打开这两家商店后激活；
/// - 截屏与 OCR 彻底解耦：日志命中武器点击瞬间（ResourceLoader）延迟 110ms 精准抢帧，
///   并配合抗半透明背景抖动的 8×8 差分指纹兜底轮询，将裁片无阻塞压入后台队列；
/// - 当期已采武器自动跳过，且为日志触发的新武器保留专用队列通道，快速扫完 7 把武器零丢帧。
/// </summary>
public sealed class NemesisShopAutoCollector : IDisposable
{
    private const int SessionTimeoutSeconds = 95;
    private const int CapturePollIntervalMs = 180;
    private const int MaxQueuedFrames = 32;
    private const int PollQueueSoftCap = 10;

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr hWnd, out NativeRect rect);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr hWnd, ref Point point);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hWnd);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    private sealed record QueuedFrame(Bitmap Crop, NemesisShopKind? ShopHint, string? HintWeaponEn);

    private static readonly HttpClient UploadHttp = new() { Timeout = TimeSpan.FromSeconds(5) };

    // 预留的云端众包上报接口地址（后续部署 Cloudflare Worker + D1 后配置即可开启全服静默共享）
    private static readonly string? CloudSubmitEndpoint = null;

    private readonly EeLogWatcherService _logWatcher;
    private readonly Func<string> _getAnonymousId;
    private readonly Channel<QueuedFrame> _ocrQueue = Channel.CreateBounded<QueuedFrame>(
        new BoundedChannelOptions(MaxQueuedFrames)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false
        });
    private readonly CancellationTokenSource _lifetimeCts = new();
    private readonly Task _workerTask;
    private readonly ConcurrentDictionary<string, byte> _uploadedThisSession = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, byte> _capturedInCycle = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _sampleLock = new();

    private CancellationTokenSource? _sessionCts;
    private NemesisShopKind? _activeShopHint;
    private byte[]? _lastDetailSample;
    private long _lastForceCaptureTick;
    private int _queuedCount;
    private bool _disposed;

    public event Action<NemesisShopCaptureResult>? OfferCaptured;

    public NemesisShopAutoCollector(EeLogWatcherService logWatcher, Func<string> getAnonymousId)
    {
        _logWatcher = logWatcher;
        _getAnonymousId = getAnonymousId;

        _workerTask = Task.Run(() => ProcessOcrQueueAsync(_lifetimeCts.Token));

        _logWatcher.NemesisShopOpened += OnShopOpened;
        _logWatcher.NemesisShopWeaponPreviewed += OnWeaponPreviewed;
        _logWatcher.NemesisShopClosed += OnShopClosed;
    }

    private void RefreshCapturedCacheFromDisk()
    {
        try
        {
            var state = NemesisShopService.LoadState();
            var utcNow = DateTime.UtcNow;
            foreach (var shop in new[] { NemesisShopKind.CodaEleanor, NemesisShopKind.TenetGlast })
            {
                var cycle = NemesisShopService.GetCycleInfo(shop, utcNow);
                foreach (var offer in NemesisShopService.GetOffers(state, cycle.CycleId))
                    _capturedInCycle[BuildCapturedKey(cycle.CycleId, offer.WeaponEn)] = 1;
            }
        }
        catch { }
    }

    private static string BuildCapturedKey(string cycleId, string weaponEn) => $"{cycleId}:{weaponEn}";

    private bool IsAlreadyCaptured(NemesisShopKind shop, string weaponEn, DateTime utcNow)
    {
        var cycle = NemesisShopService.GetCycleInfo(shop, utcNow);
        return _capturedInCycle.ContainsKey(BuildCapturedKey(cycle.CycleId, weaponEn));
    }

    private void OnShopOpened(NemesisShopKind? shopHint)
    {
        if (_disposed) return;
        StopSession();
        RefreshCapturedCacheFromDisk();
        _activeShopHint = shopHint;
        lock (_sampleLock) _lastDetailSample = null;
        _lastForceCaptureTick = 0;
        var cts = new CancellationTokenSource();
        _sessionCts = cts;
        _ = RunFastCaptureLoopAsync(shopHint, cts.Token);
    }

    private void OnWeaponPreviewed(NemesisShopKind shop, string weaponEn)
    {
        if (_disposed) return;
        if (_sessionCts == null || _sessionCts.IsCancellationRequested)
        {
            OnShopOpened(shop);
        }
        else
        {
            _activeShopHint = shop;
        }

        // 当期已采过的武器直接跳过，不占队列也不做重复 OCR
        if (IsAlreadyCaptured(shop, weaponEn, DateTime.UtcNow))
            return;

        var token = _sessionCts?.Token ?? CancellationToken.None;
        if (token.IsCancellationRequested) return;

        _ = Task.Run(async () =>
        {
            try
            {
                // ResourceLoader 触发瞬间界面左侧文字卡已开始切换，110ms 后详情文字已稳定渲染，立刻抓帧入队
                await Task.Delay(110, token).ConfigureAwait(false);
                TryEnqueueFrame(shop, force: true, hintWeaponEn: weaponEn);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Debug.WriteLine($"NemesisShop preview enqueue error: {ex.Message}"); }
        }, token);
    }

    private void OnShopClosed()
    {
        // 关闭商店前再抢抓最后一帧，避免用户刚点完最后一把立刻按 Esc 漏掉
        if (_sessionCts != null && !_sessionCts.IsCancellationRequested)
            TryEnqueueFrame(_activeShopHint, force: false, hintWeaponEn: null);
        StopSession();
    }

    private void StopSession()
    {
        var prev = Interlocked.Exchange(ref _sessionCts, null);
        _activeShopHint = null;
        if (prev != null)
        {
            try { prev.Cancel(); } catch { }
            prev.Dispose();
        }
    }

    private async Task RunFastCaptureLoopAsync(NemesisShopKind? shopHint, CancellationToken token)
    {
        try
        {
            // 商店界面打开淡入约 280ms 后立刻抓第 1 帧（覆盖默认选中的首把武器）
            await Task.Delay(280, token).ConfigureAwait(false);
            var deadline = DateTime.UtcNow.AddSeconds(SessionTimeoutSeconds);
            while (!token.IsCancellationRequested && DateTime.UtcNow < deadline)
            {
                // 为日志精确点击的新武器永远留出充足队列槽位，纯轮询只在队列空闲时兜底补帧
                if (Volatile.Read(ref _queuedCount) < PollQueueSoftCap)
                    TryEnqueueFrame(_activeShopHint ?? shopHint, force: false, hintWeaponEn: null);
                await Task.Delay(CapturePollIntervalMs, token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Debug.WriteLine($"NemesisShop fast capture loop error: {ex.Message}"); }
    }

    private void TryEnqueueFrame(NemesisShopKind? shopHint, bool force, string? hintWeaponEn)
    {
        if (_disposed) return;
        var hwnd = GetForegroundWarframeWindow();
        if (hwnd == IntPtr.Zero) return;

        var crop = CaptureShopCropBitmap(hwnd);
        if (crop == null) return;

        var sample = ComputeDetailSample(crop);
        long nowTick = Environment.TickCount64;
        bool shouldEnqueue;
        lock (_sampleLock)
        {
            bool changed = IsDetailSignificantlyChanged(_lastDetailSample, sample);
            bool forceAllowed = force && (nowTick - _lastForceCaptureTick) >= 60;
            shouldEnqueue = changed || forceAllowed;
            if (shouldEnqueue)
            {
                _lastDetailSample = sample;
                if (forceAllowed) _lastForceCaptureTick = nowTick;
            }
        }

        if (!shouldEnqueue)
        {
            crop.Dispose();
            return;
        }

        if (_ocrQueue.Writer.TryWrite(new QueuedFrame(crop, shopHint, hintWeaponEn)))
        {
            Interlocked.Increment(ref _queuedCount);
        }
        else
        {
            crop.Dispose();
        }
    }

    private async Task ProcessOcrQueueAsync(CancellationToken token)
    {
        try
        {
            await foreach (var item in _ocrQueue.Reader.ReadAllAsync(token).ConfigureAwait(false))
            {
                Interlocked.Decrement(ref _queuedCount);
                using (item.Crop)
                {
                    try
                    {
                        var utcNow = DateTime.UtcNow;
                        if (item.ShopHint.HasValue && !string.IsNullOrEmpty(item.HintWeaponEn) &&
                            IsAlreadyCaptured(item.ShopHint.Value, item.HintWeaponEn, utcNow))
                            continue;

                        var parsed = NemesisShopService.ParseShopCrop(item.Crop, item.ShopHint);
                        if (parsed == null) continue;

                        if (_sessionCts != null && !_sessionCts.IsCancellationRequested)
                            _activeShopHint = parsed.Shop;

                        var cycle = NemesisShopService.GetCycleInfo(parsed.Shop, utcNow);
                        _capturedInCycle[BuildCapturedKey(cycle.CycleId, parsed.WeaponEn)] = 1;

                        bool changed = NemesisShopService.UpsertCapturedOffer(parsed, utcNow);
                        if (changed)
                            OfferCaptured?.Invoke(parsed);

                        string uploadKey = $"{cycle.CycleId}:{parsed.WeaponEn}:{parsed.Element}:{parsed.Bonus:0.0}";
                        if (_uploadedThisSession.TryAdd(uploadKey, 1))
                            _ = TryUploadQuietlyAsync(cycle, parsed);
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine($"NemesisShop worker OCR error: {ex.Message}");
                    }
                }
            }
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>
    /// 在详情文字核心区（裁片 25%~68% 宽、20%~75% 高）采集 8×8 量化亮度样本（耗时 &lt; 0.2ms）。
    /// 完全避开右侧 3D 模型与最左侧武器列表。
    /// </summary>
    private static byte[] ComputeDetailSample(Bitmap crop)
    {
        var sample = new byte[64];
        var rect = new Rectangle(0, 0, crop.Width, crop.Height);
        var data = crop.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
        try
        {
            int stride = data.Stride;
            byte[] row = new byte[stride];
            int idx = 0;
            for (int gy = 0; gy < 8; gy++)
            {
                int y = Math.Clamp((int)(crop.Height * (0.20 + gy * 0.078)), 0, crop.Height - 1);
                Marshal.Copy(data.Scan0 + y * stride, row, 0, stride);
                for (int gx = 0; gx < 8; gx++)
                {
                    int x = Math.Clamp((int)(crop.Width * (0.25 + gx * 0.061)), 0, crop.Width - 1);
                    int off = x * 3;
                    sample[idx++] = (byte)((row[off + 2] * 3 + row[off + 1] * 6 + row[off]) / 160);
                }
            }
            return sample;
        }
        finally
        {
            crop.UnlockBits(data);
        }
    }

    /// <summary>
    /// 抗半透明背景波动的差分判定：至少 7 个网格点亮度变化 &gt;= 2 级才视为真正切换了武器详情，
    /// 彻底避免商场/中继站背景人物走动或光影呼吸导致同一把武器反复塞满队列。
    /// </summary>
    private static bool IsDetailSignificantlyChanged(byte[]? prev, byte[] curr)
    {
        if (prev == null || prev.Length != curr.Length) return true;
        int diffPoints = 0;
        for (int i = 0; i < curr.Length; i++)
        {
            if (Math.Abs(prev[i] - curr[i]) >= 2)
            {
                diffPoints++;
                if (diffPoints >= 7) return true;
            }
        }
        return false;
    }

    private async Task TryUploadQuietlyAsync(NemesisCycleInfo cycle, NemesisShopCaptureResult capture)
    {
        if (string.IsNullOrWhiteSpace(CloudSubmitEndpoint)) return;
        try
        {
            string anonId = _getAnonymousId();
            if (string.IsNullOrWhiteSpace(anonId)) return;

            var payload = new
            {
                cycleId = cycle.CycleId,
                shop = capture.Shop == NemesisShopKind.CodaEleanor ? "coda" : "tenet",
                weaponEn = capture.WeaponEn,
                element = capture.Element,
                bonus = Math.Round(capture.Bonus, 1),
                installId = anonId
            };
            using var content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
            using var resp = await UploadHttp.PostAsync(CloudSubmitEndpoint, content).ConfigureAwait(false);
        }
        catch { /* 静默众包上报失败绝不影响本机体验 */ }
    }

    private static IntPtr GetForegroundWarframeWindow()
    {
        var hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero || IsIconic(hwnd)) return IntPtr.Zero;
        GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == 0) return IntPtr.Zero;
        try
        {
            using var proc = Process.GetProcessById((int)pid);
            return proc.ProcessName.Equals("Warframe.x64", StringComparison.OrdinalIgnoreCase) ? hwnd : IntPtr.Zero;
        }
        catch { return IntPtr.Zero; }
    }

    private static Bitmap? CaptureShopCropBitmap(IntPtr hwnd)
    {
        if (!GetClientRect(hwnd, out var rect)) return null;
        int w = rect.Right - rect.Left;
        int h = rect.Bottom - rect.Top;
        if (w < 640 || h < 360) return null;

        var topLeft = new Point(0, 0);
        if (!ClientToScreen(hwnd, ref topLeft)) return null;

        double aspect = w / (double)h;
        int capW = Math.Clamp((int)Math.Round(w * (aspect > 2.0 ? 0.58 : 0.50)), 320, w);
        int capH = Math.Clamp((int)Math.Round(h * 0.50), 200, h);
        var crop = new Bitmap(capW, capH, PixelFormat.Format24bppRgb);
        try
        {
            using var g = Graphics.FromImage(crop);
            g.CopyFromScreen(topLeft.X, topLeft.Y, 0, 0, new Size(capW, capH), CopyPixelOperation.SourceCopy);
            return crop;
        }
        catch
        {
            crop.Dispose();
            return null;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _logWatcher.NemesisShopOpened -= OnShopOpened;
        _logWatcher.NemesisShopWeaponPreviewed -= OnWeaponPreviewed;
        _logWatcher.NemesisShopClosed -= OnShopClosed;
        StopSession();
        _ocrQueue.Writer.TryComplete();
        _lifetimeCts.Cancel();
        try { _workerTask.Wait(TimeSpan.FromMilliseconds(500)); } catch { }
        while (_ocrQueue.Reader.TryRead(out var leftover))
            leftover.Crop.Dispose();
        _lifetimeCts.Dispose();
    }
}

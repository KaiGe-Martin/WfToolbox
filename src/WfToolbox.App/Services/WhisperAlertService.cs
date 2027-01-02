using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using WfToolbox.App.Models;
using WfToolbox.App.Views;

namespace WfToolbox.App.Services;

/// <summary>
/// 后台私聊盯盘提醒服务：
/// 当挂机看视频/浏览网页（Warframe 处于非前台窗口）且收到游戏内私聊时，
/// 立即播放清脆双音提示音并在右下角弹出常驻提醒卡（支持一键切回游戏或复制 /invite 组队指令）。
/// </summary>
public sealed class WhisperAlertService
{
    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? lpClassName, string? lpWindowName);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    private const int SW_RESTORE = 9;

    private static readonly byte[] CrystalChimeWav = BuildTwoToneChimeWav();

    private readonly AppSettings _settings;
    private readonly OverlayToastWindow _toast;
    private readonly Dictionary<string, DateTime> _recentAlertBySender = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _history = new();

    public IReadOnlyList<string> RecentHistory => _history;
    public event Action? HistoryUpdated;

    private readonly MarketService _market;
    private readonly LocalOcrService _ocr;
    private readonly SemaphoreSlim _scan = new(1, 1);

    public WhisperAlertService(AppSettings settings, EeLogWatcherService logWatcher, OverlayToastWindow toast,
        MarketService market, LocalOcrService ocr)
    {
        _settings = settings;
        _toast = toast;
        _market = market;
        _ocr = ocr;

        logWatcher.DetectionRaised += ev =>
        {
            if (ev.Kind == "WhisperTabAdded" && !string.IsNullOrWhiteSpace(ev.Detail))
            {
                OnWhisperDetected(ev.Detail, isManualTest: false);
            }
        };
    }

    public void TriggerTestAlert()
    {
        OnWhisperDetected("TennoBuyer_Test", isManualTest: true);
    }

    private void OnWhisperDetected(string senderName, bool isManualTest)
    {
        bool notify = isManualTest || (_settings.EnableWhisperAlert && !IsWarframeInForeground());
        if (!isManualTest)
        {
            if (!notify && !_settings.WhisperTradeOcr) return;
            var nowUtc = DateTime.UtcNow;
            if (_recentAlertBySender.TryGetValue(senderName, out var prevUtc) &&
                (nowUtc - prevUtc).TotalSeconds < 5)
            {
                return;
            }
            _recentAlertBySender[senderName] = nowUtc;
        }

        var line = $"[{DateTime.Now:HH:mm:ss}] 收到玩家 {senderName} 的私聊会话{(isManualTest ? " (测试)" : "")}";
        System.Windows.Application.Current?.Dispatcher.InvokeAsync(() =>
        {
            if (notify)
            {
                _history.Insert(0, line);
                if (_history.Count > 30) _history.RemoveAt(_history.Count - 1);
                HistoryUpdated?.Invoke();
                NotificationSound.Play(CrystalChimeWav, _settings.NotificationVolume);
            }

            var workArea = System.Windows.Forms.Screen.PrimaryScreen?.WorkingArea
                           ?? new System.Drawing.Rectangle(0, 0, 1920, 1080);
            double x = Math.Max(40, workArea.Right - 450);
            double y = Math.Max(40, workArea.Bottom - 165);

            var title = isManualTest
                ? $"🔔 私聊提醒测试 · {senderName}"
                : $"💬 收到游戏私聊 · {senderName}";
            var body = isManualTest
                ? "声音与弹窗工作正常！当游戏切到后台且有人私聊你买东西时，将弹出此提示。"
                : $"时间 {DateTime.Now:HH:mm:ss} · 检测到新私聊标签，买家可能正在联系购买物品！";

            var update = notify ? _toast.ShowWhisper(title, body, senderName, x, y) : null;
            if (!isManualTest && _settings.WhisperTradeOcr)
                _ = ReadTradeAsync(senderName, trade =>
                {
                    if (update != null) update(trade);
                    else _toast.ShowWhisper(title, body, senderName, x, y, trade);
                });
        });
    }

    private async Task ReadTradeAsync(string sender, Action<MarketWhisper> update)
    {
        try
        {
            var window = RivenOverlayService.FindGameWindow();
            if (window == IntPtr.Zero) return;
            var started = Stopwatch.StartNew();
            MarketWhisper? previous = null;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                await Task.Delay(attempt == 0 ? 300 : 420);
                if (!_settings.WhisperTradeOcr ||
                    started.ElapsedMilliseconds > 4500 || window != RivenOverlayService.FindGameWindow()) return;
                if (!await _scan.WaitAsync(600)) return;
                MarketWhisper? match;
                try
                {
                    match = await Task.Run(async () =>
                    {
                        using var image = WhisperVision.Capture(window, _settings.WhisperChatRegion);
                        if (image == null) return null;
                        return WhisperVision.Match(ScreenTextOcr.ReadWithBounds(image), sender, _market)
                            ?? WhisperVision.Match(await _ocr.RecognizeBitmapAsync(image, preferEnglish: true), sender, _market);
                    });
                }
                finally { _scan.Release(); }
                if (match == null) continue;
                if (previous == match)
                {
                    if (_settings.WhisperTradeOcr && started.ElapsedMilliseconds < 6000)
                        update(match);
                    return;
                }
                previous = match;
            }
        }
        catch (Exception ex)
        {
            // Optional recognition must not suppress or repeat the original notification.
            Debug.WriteLine($"Whisper recognition unavailable: {ex.GetType().Name}");
        }
    }

    private static int _cachedWfPid;
    private static long _lastProcessScanTick;
    private static bool _lastProcessScanResult;

    /// <summary>
    /// 轻量级 Warframe 进程存活检测：优先 Win32 窗口类 + 缓存 PID，避免 UI 线程每秒全系统进程枚举与句柄泄漏。
    /// </summary>
    public static bool IsWarframeRunning()
    {
        if (FindWindow("WarframePublicEvolutionGfxD3D11", null) != IntPtr.Zero ||
            FindWindow("WarframePublicEvolutionGfxD3D12", null) != IntPtr.Zero)
            return true;

        int pid = Volatile.Read(ref _cachedWfPid);
        if (pid > 0)
        {
            try
            {
                using var proc = Process.GetProcessById(pid);
                if (!proc.HasExited && proc.ProcessName.Equals("Warframe.x64", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            catch { }
            Volatile.Write(ref _cachedWfPid, 0);
        }

        long now = Environment.TickCount64;
        if (now - Volatile.Read(ref _lastProcessScanTick) < 3000)
            return Volatile.Read(ref _lastProcessScanResult);

        Volatile.Write(ref _lastProcessScanTick, now);
        bool found = false;
        try
        {
            var procs = Process.GetProcessesByName("Warframe.x64");
            try
            {
                if (procs.Length > 0)
                {
                    found = true;
                    Volatile.Write(ref _cachedWfPid, procs[0].Id);
                }
            }
            finally
            {
                foreach (var p in procs) p.Dispose();
            }
        }
        catch { }
        Volatile.Write(ref _lastProcessScanResult, found);
        return found;
    }

    public static bool IsWarframeInForeground() => ForegroundGameWindow(includeToolbox: false) != IntPtr.Zero;

    internal static IntPtr ForegroundGameWindow() => ForegroundGameWindow(includeToolbox: false);

    internal static bool IsWarframeOrToolboxInForeground() => ForegroundGameWindow(includeToolbox: true) != IntPtr.Zero;

    private static IntPtr ForegroundGameWindow(bool includeToolbox)
    {
        try
        {
            var fg = GetForegroundWindow();
            if (fg == IntPtr.Zero) return IntPtr.Zero;

            GetWindowThreadProcessId(fg, out uint fgPid);
            if (fgPid == 0) return IntPtr.Zero;
            if (includeToolbox && fgPid == (uint)Environment.ProcessId) return fg;

            using var proc = Process.GetProcessById((int)fgPid);
            return proc.ProcessName.Equals("Warframe.x64", StringComparison.OrdinalIgnoreCase) ? fg : IntPtr.Zero;
        }
        catch
        {
            return IntPtr.Zero;
        }
    }

    public static void BringWarframeToForeground()
    {
        try
        {
            var procs = Process.GetProcessesByName("Warframe.x64");
            var wf = procs.FirstOrDefault(p => p.MainWindowHandle != IntPtr.Zero);
            if (wf != null)
            {
                var h = wf.MainWindowHandle;
                if (IsIconic(h))
                    ShowWindow(h, SW_RESTORE);
                SetForegroundWindow(h);
            }
            foreach (var p in procs) p.Dispose();
        }
        catch { }
    }

    /// <summary>
    /// 内存合成柔和清脆的双音水晶提示音（D5 587Hz -> A5 880Hz + 泛音包络），不依赖外部音频资源
    /// </summary>
    public static byte[] BuildTwoToneChimeWav() => BuildChimeWav(587.33,880.0);

    internal static byte[] BuildChimeWav(double firstFrequency,double secondFrequency)
    {
        const int sampleRate = 44100;
        const double durationSec = 0.48;
        int totalSamples = (int)(sampleRate * durationSec);
        int splitSample = (int)(sampleRate * 0.17);

        using var ms = new MemoryStream(44 + totalSamples * 2);
        using var bw = new BinaryWriter(ms);

        // RIFF WAVE Header (16-bit Mono PCM)
        bw.Write("RIFF"u8);
        bw.Write(36 + totalSamples * 2);
        bw.Write("WAVE"u8);
        bw.Write("fmt "u8);
        bw.Write(16);
        bw.Write((short)1); // PCM
        bw.Write((short)1); // Mono
        bw.Write(sampleRate);
        bw.Write(sampleRate * 2);
        bw.Write((short)2);
        bw.Write((short)16);
        bw.Write("data"u8);
        bw.Write(totalSamples * 2);

        for (int i = 0; i < totalSamples; i++)
        {
            bool secondNote = i >= splitSample;
            int localIdx = secondNote ? (i - splitSample) : i;
            double t = (double)localIdx / sampleRate;
            double freq = secondNote ? secondFrequency : firstFrequency;

            double attack = Math.Min(1.0, localIdx / (sampleRate * 0.008));
            double decay = Math.Exp(-t * (secondNote ? 7.5 : 11.0));
            double env = attack * decay;

            double sample = (Math.Sin(2.0 * Math.PI * freq * t) * 0.78 +
                             Math.Sin(2.0 * Math.PI * (freq * 2.0) * t) * 0.22) * env;

            short pcm = (short)Math.Clamp(sample * 21000.0, short.MinValue, short.MaxValue);
            bw.Write(pcm);
        }

        return ms.ToArray();
    }
}

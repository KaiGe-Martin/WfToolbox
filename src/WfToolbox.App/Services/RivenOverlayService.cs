using System.Diagnostics;
using System.IO;
using System.Collections.Concurrent;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows;
using WfToolbox.App.Models;
using WfToolbox.App.Views;
using Brush = System.Windows.Media.Brush;

namespace WfToolbox.App.Services;

/// <summary>
/// 游戏内紫卡实时识别与赤毒洗卡新旧双栏对比浮层服务（完整支持国际服简体中文客户端）：
/// 1. 监听 EE.log 聊天/详情页裂罅打开事件 -> 自动 OCR 中央紫卡并弹出左侧评分/相似价/毕业推荐浮层；
/// 2. 监听 EE.log 赤毒洗紫卡界面与循环确认事件 -> 自动识别单卡或「左旧右新」双卡并弹出左右对比浮层；
/// 3. 支持软件内 Ctrl+Alt+Q 框选及一键单/双栏效果预览。
/// </summary>
public sealed class RivenOverlayService
{
    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    private static readonly Brush PosPillBg = RivenOverlayWindow.FreezeColor(210, 20, 58, 42);
    private static readonly Brush PosPillBd = RivenOverlayWindow.FreezeColor(170, 52, 211, 153);
    private static readonly Brush NegPillBg = RivenOverlayWindow.FreezeColor(210, 68, 24, 34);
    private static readonly Brush NegPillBd = RivenOverlayWindow.FreezeColor(170, 248, 113, 113);
    private static readonly Brush BarGreen = RivenOverlayWindow.FreezeColor(255, 34, 197, 94);
    private static readonly Brush BarGold = RivenOverlayWindow.FreezeColor(255, 250, 204, 21);
    private static readonly Brush BarRed = RivenOverlayWindow.FreezeColor(255, 239, 68, 68);

    private static readonly Brush TagHitBg = RivenOverlayWindow.FreezeColor(235, 124, 58, 237);
    private static readonly Brush TagHitBd = RivenOverlayWindow.FreezeColor(255, 192, 132, 252);
    private static readonly Brush TagHitFg = RivenOverlayWindow.FreezeColor(255, 255, 255, 255);
    private static readonly Brush TagIdleBg = RivenOverlayWindow.FreezeColor(45, 255, 255, 255);
    private static readonly Brush TagIdleBd = RivenOverlayWindow.FreezeColor(55, 255, 255, 255);
    private static readonly Brush TagIdleFg = RivenOverlayWindow.FreezeColor(255, 203, 213, 225);

    private static readonly Brush NegHitBg = RivenOverlayWindow.FreezeColor(210, 16, 185, 129);
    private static readonly Brush NegHitBd = RivenOverlayWindow.FreezeColor(255, 110, 231, 183);

    private readonly AppSettings _settings;
    private readonly EeLogWatcherService _logWatcher;
    private readonly LocalOcrService _ocr;
    private readonly RivenAnalyzerService _riven;
    private readonly RivenOverlayWindow _overlayWindow;
    private readonly OverlayToastWindow _toast;

    private readonly ConcurrentDictionary<string, (List<RivenAuctionListing> List, DateTime CachedUtc)> _auctionCache = new(StringComparer.OrdinalIgnoreCase);
    private RivenWeaponEntry? _lastKnownSessionWeapon;
    private int _scanGeneration;
    private volatile bool _resumeRerollScan;
    private volatile bool _resumeCompare;
    private volatile bool _compareOnRescan;
    private bool _displayingReroll;
    internal Func<RivenGradeReport, RivenCardDetails, bool>? OpenListing { get; set; }
    private static readonly object ScanTimingLock = new();
    private readonly RivenSinglePageEntry _singlePageEntry = new();
    private int _checkingSinglePage;
    internal bool IsRerollContext => _compareOnRescan || _singlePageEntry.IsVisible ||
        (!_singlePageEntry.IsModListVisible && _logWatcher.IsRivenRerollScreenOpen);

    public RivenOverlayService(
        AppSettings settings,
        EeLogWatcherService logWatcher,
        LocalOcrService ocr,
        RivenAnalyzerService riven,
        RivenOverlayWindow overlayWindow,
        OverlayToastWindow toast)
    {
        _settings = settings;
        _logWatcher = logWatcher;
        _ocr = ocr;
        _riven = riven;
        _overlayWindow = overlayWindow;
        _toast = toast;

        _overlayWindow.RescanRequested += () => _ = TriggerGameScreenScanAsync(
            isRerollContext: IsRerollContext,
            delayMs: 120, compare: _compareOnRescan);
        _overlayWindow.WhisperCopied += cmd =>
        {
            System.Windows.Application.Current?.Dispatcher.InvokeAsync(() =>
                _toast.ShowResult("✅ 已复制紫卡卖家私聊", cmd, 860, 74, null, "#A855F7", 4));
        };

        _logWatcher.DetectionRaised += OnLogEvent;
    }

    private void OnLogEvent(LogDetectionEvent ev)
    {
        switch (ev.Kind)
        {
            case "ChatRivenOpened" when !IsRerollContext:
                _lastKnownSessionWeapon = null;
                if (_settings.RivenScanMode)
                    _ = TriggerGameScreenScanAsync(isRerollContext: false, delayMs: 550);
                break;

            case "RivenRerollOpened":
                if (_settings.RivenScanMode)
                {
                    bool freshCreation = ev.Detail.Contains("新建", StringComparison.Ordinal);
                    if (_singlePageEntry.FromLog(freshCreation)) StartSingleReroll("日志", delayMs: 650);
                    else WriteSingleScanTiming(Volatile.Read(ref _scanGeneration), 0,
                        _singlePageEntry.IsModListVisible ? "留在 MOD 列表，跳过迟到的进页日志" : "进页日志已到达，沿用画面识别");
                }
                break;

            case "RivenRerollConfirmed":
                System.Windows.Application.Current?.Dispatcher.InvokeAsync(CheckForeground);
                break;

            case "ChatRivenClosed" when !IsRerollContext:
            case "RivenRerollClosed":
            case "EnteredMission":
            case "ArsenalOpened":
            case "SessionEnded":
            case "GameShutdown":
                _resumeRerollScan = _compareOnRescan = false;
                _singlePageEntry.Reset();
                int exitGeneration = Interlocked.Increment(ref _scanGeneration);
                _lastKnownSessionWeapon = null;
                System.Windows.Application.Current?.Dispatcher.InvokeAsync(() =>
                {
                    if (exitGeneration != Volatile.Read(ref _scanGeneration)) return;
                    _displayingReroll = false;
                    _overlayWindow.HideOverlay();
                });
                break;
        }
    }

    public void CheckForeground()
    {
        if (!_settings.RivenScanMode) return;
        var gameWindow = WhisperAlertService.ForegroundGameWindow();
        bool gameFocused = gameWindow != IntPtr.Zero;
        if (gameFocused && _logWatcher.IsModStationOpen && Interlocked.CompareExchange(ref _checkingSinglePage, 1, 0) == 0)
        {
            int generation = Volatile.Read(ref _scanGeneration);
            _ = CheckRerollPageAsync(gameWindow, generation);
        }
        if (!gameFocused && _displayingReroll && _overlayWindow.IsVisible &&
            !_overlayWindow.ListingActive && !WhisperAlertService.IsWarframeOrToolboxInForeground())
        {
            _overlayWindow.HideOverlay();
            _resumeCompare = _compareOnRescan;
            _resumeRerollScan = IsRerollContext;
        }
    }

    private void ResumeRerollScan()
    {
        if (!_resumeRerollScan) return;
        _resumeRerollScan = false;
        _ = TriggerGameScreenScanAsync(isRerollContext: true, compare: _resumeCompare);
    }

    private void StartSingleReroll(string source, int delayMs)
    {
        _resumeRerollScan = _compareOnRescan = false;
        _lastKnownSessionWeapon = null;
        _ = TriggerGameScreenScanAsync(isRerollContext: true, delayMs: delayMs, source: source);
    }

    private async Task CheckRerollPageAsync(IntPtr gameWindow, int generation)
    {
        try
        {
            var game = ReadGameRect(gameWindow);
            if (game.IsEmpty) return;
            bool compare = _compareOnRescan;
            bool watchForExit = _displayingReroll || _resumeRerollScan ||
                _singlePageEntry.IsVisible || _singlePageEntry.IsModListVisible || _logWatcher.IsRivenRerollScreenOpen;
            var (single, modList, comparison) = await Task.Run(async () =>
            {
                var capture = (Func<Rectangle, Bitmap>)LocalOcrService.CaptureScreenRegion;
                bool single = await HasSingleRerollControlsAsync(game, capture);
                bool modList = !single && watchForExit && await HasModListControlsAsync(game, capture);
                bool comparison = !single && !modList && !compare && watchForExit &&
                    !_singlePageEntry.IsModListVisible && await HasRerollComparisonControlsAsync(game, capture);
                return (single, modList, comparison);
            });
            if (!_settings.RivenScanMode || !_logWatcher.IsModStationOpen || generation != Volatile.Read(ref _scanGeneration) ||
                compare != _compareOnRescan || WhisperAlertService.ForegroundGameWindow() != gameWindow) return;

            if (modList)
            {
                _singlePageEntry.FromModList();
                if (_displayingReroll || _resumeRerollScan)
                {
                    int closed = Interlocked.Increment(ref _scanGeneration);
                    _displayingReroll = _resumeRerollScan = _compareOnRescan = false;
                    _lastKnownSessionWeapon = null;
                    _overlayWindow.HideOverlay();
                    WriteSingleScanTiming(closed, 0, "已返回 MOD 列表，收起紫卡浮层");
                }
                return;
            }
            if (comparison)
            {
                _compareOnRescan = true;
                _resumeRerollScan = false;
                _ = TriggerGameScreenScanAsync(isRerollContext: true, delayMs: 0, compare: true, source: "画面");
                return;
            }
            if (_singlePageEntry.FromFrame(single) || single && compare) StartSingleReroll("画面", delayMs: 0);
            else if (single || compare && !_singlePageEntry.IsModListVisible) ResumeRerollScan();
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or ExternalException or System.ComponentModel.Win32Exception)
        { Debug.WriteLine(ex.Message); }
        finally { Volatile.Write(ref _checkingSinglePage, 0); }
    }

    internal async Task<bool> HasSingleRerollControlsAsync(Rectangle game, Func<Rectangle, Bitmap> capture)
    {
        // Reject frames without both bright controls before using OCR. Only the active game window is sampled.
        using var cycle = capture(ScaleRerollRegion(game, game.Left + game.Width / 2, 1257, 164, 46));
        if (!HasBrightControl(cycle)) return false;
        using var locked = capture(ScaleRerollRegion(game, game.Left + Scale(game, 238), 1184, 205, 51));
        if (!HasBrightControl(locked)) return false;

        var cycleLines = await _ocr.RecognizeBitmapAsync(cycle);
        if (!cycleLines.Any(line => LocalOcrService.CleanCjkSpaces(line.Text).Contains("循环", StringComparison.Ordinal))) return false;
        var lockLines = await _ocr.RecognizeBitmapAsync(locked);
        return lockLines.Any(line => LocalOcrService.CleanCjkSpaces(line.Text).Contains("锁定属性", StringComparison.Ordinal));

    }

    internal async Task<bool> HasModListControlsAsync(Rectangle game, Func<Rectangle, Bitmap> capture)
    {
        // In the MOD list these are adjacent to the other action headers above the card grid.
        int cycleX = game.Left + (int)Math.Round(game.Width * 765 / 2560.0);
        int dissolveX = game.Left + (int)Math.Round(game.Width * 1688 / 2560.0);
        using var cycle = capture(ScaleRerollRegion(game, cycleX, 213, 115, 52));
        if (!HasBrightControl(cycle)) return false;
        using var dissolve = capture(ScaleRerollRegion(game, dissolveX, 213, 115, 52));
        if (!HasBrightControl(dissolve)) return false;

        var cycleLines = await _ocr.RecognizeBitmapAsync(cycle);
        if (!cycleLines.Any(line => LocalOcrService.CleanCjkSpaces(line.Text).Contains("循环", StringComparison.Ordinal))) return false;
        var dissolveLines = await _ocr.RecognizeBitmapAsync(dissolve);
        return dissolveLines.Any(line => LocalOcrService.CleanCjkSpaces(line.Text).Contains("分解", StringComparison.Ordinal));
    }

    internal async Task<bool> HasRerollComparisonControlsAsync(Rectangle game, Func<Rectangle, Bitmap> capture)
    {
        int center = game.Left + game.Width / 2;
        using var confirm = capture(ScaleRerollRegion(game, center - Scale(game, 55), 1257, 110, 48));
        if (!HasBrightControl(confirm)) return false;
        using var upgraded = capture(ScaleRerollRegion(game, game.Right - Scale(game, 370), 1316, 222, 55));
        if (!HasBrightControl(upgraded)) return false;

        var confirmLines = await _ocr.RecognizeBitmapAsync(confirm);
        if (!confirmLines.Any(line => LocalOcrService.CleanCjkSpaces(line.Text) == "确认")) return false;
        var upgradedLines = await _ocr.RecognizeBitmapAsync(upgraded);
        return upgradedLines.Any(line => LocalOcrService.CleanCjkSpaces(line.Text).Contains("显示已升级", StringComparison.Ordinal));
    }

    private static bool HasBrightControl(Bitmap bitmap)
    {
        int bright = 0, total = 0;
        for (int y = 0; y < bitmap.Height; y += 2)
            for (int x = 0; x < bitmap.Width; x += 2)
            {
                var p = bitmap.GetPixel(x,y);
                int min = Math.Min(p.R, Math.Min(p.G, p.B));
                int max = Math.Max(p.R, Math.Max(p.G, p.B));
                total++;
                if (min >= 205 && max - min <= 30) bright++;
            }
        return bright * 100 >= total * 3 && bright * 100 <= total * 48;
    }

    private static int Scale(Rectangle game, int reference) => (int)Math.Round(game.Height * reference / 1440.0);

    private static Rectangle ScaleRerollRegion(Rectangle game, int left, int y, int width, int height) =>
        Rectangle.Intersect(game, new Rectangle(left, game.Top + Scale(game, y), Scale(game, width), Scale(game, height)));

    public async Task TriggerGameScreenScanAsync(bool isRerollContext, int delayMs = 450, bool compare = false, string? source = null)
    {
        int generation = Interlocked.Increment(ref _scanGeneration);
        bool singleReroll = isRerollContext && !compare;
        var timing = isRerollContext ? Stopwatch.StartNew() : null;
        void Mark(string stage)
        {
            if (timing != null) WriteSingleScanTiming(generation, timing.ElapsedMilliseconds, stage);
        }
        Mark($"收到{(compare ? "双卡" : "单卡")}识别{(source == null ? "" : $"（{source}）")}");
        bool Current() => _settings.RivenScanMode && generation == Volatile.Read(ref _scanGeneration);
        var dispatcher = System.Windows.Application.Current.Dispatcher;
        bool CanRead()
        {
            if (!Current()) return false;
            if (WhisperAlertService.IsWarframeInForeground()) return true;
            _resumeCompare = compare;
            _resumeRerollScan = isRerollContext;
            Mark("等待游戏回到前台");
            return false;
        }

        try
        {
            if (!isRerollContext && delayMs > 0) await Task.Delay(delayMs);
            if (!CanRead()) return;
            var rect = GetWarframeOrPrimaryRect(allowPrimary:false);
            if (rect.IsEmpty) { Mark("未取得游戏窗口"); return; }

            var cardReady = isRerollContext && delayMs > 0 ? Task.Delay(delayMs) : Task.CompletedTask;
            if (isRerollContext)
            {
                var show = dispatcher.InvokeAsync(() =>
                {
                    if (!Current() || !WhisperAlertService.IsWarframeInForeground()) return;
                    Mark("开始显示浮层");
                    _displayingReroll = true;
                    _overlayWindow.ShowSinglePanel(new RivenOverlayPanelVm
                    {
                        WeaponTitleZh = compare ? "正在比较新旧紫卡" : "正在识别紫卡",
                        OverallGrade = "…",
                        SlotSideLabel = "洗卡",
                        SimilarStatusText = "等待读取卡面"
                    }, rect, autoHideSeconds:0);
                    Mark("已显示识别提示");
                });
                if (!singleReroll) await show;
            }
            await cardReady;

            Rectangle Crop(double left, double right) => new(
                rect.Left + (int)(rect.Width * left), rect.Top + (int)(rect.Height * .22),
                (int)(rect.Width * (right-left)), (int)(rect.Height * .64));

            async Task<RivenGradeReport?> Read(Rectangle box, RivenWeaponEntry? known)
            {
                using var image = LocalOcrService.CaptureScreenRegion(box);
                var primary = await _ocr.RecognizeBitmapAsync(image);
                var report = ParseReportWithFallback(primary.Select(l => l.Text), known);
                if (IsCompleteReport(report)) return report;

                if (report?.LikelyMissingNegative == true)
                {
                    var detected = await Task.Run(() => ScreenTextOcr.Read(image));
                    report = PreferCardReport(report, ParseReportWithFallback(detected, known));
                    if (IsCompleteReport(report)) return report;
                }

                var english = await _ocr.RecognizeBitmapAsync(image, preferEnglish: true);
                var repaired = ParseReportWithFallback(primary.Select(l => RivenAnalyzerService.ReadBilingualStatLine(l, english)), known);
                report = PreferCardReport(report, repaired);
                return IsCompleteReport(report) ? report : PreferCardReport(report, ParseReportWithFallback(english.Select(l => l.Text), known));
            }

            var weapon = _lastKnownSessionWeapon;
            RivenWeaponEntry? readWeapon = null;
            RivenGradeReport? bestSingle = null;
            bool partialShown = false;
            int attempts = compare ? 4 : isRerollContext ? 3 : 1;
            for (int attempt = 0; attempt < attempts; attempt++)
            {
                if (!CanRead()) return;
                if (compare)
                {
                    Mark($"开始读取双卡第 {attempt + 1} 帧");
                    var (left, right) = await Task.Run(() => ReadRerollComparisonAsync(rect,
                        LocalOcrService.CaptureScreenRegion, weapon));
                    readWeapon = left?.Weapon ?? right?.Weapon ?? readWeapon ?? weapon;
                    if (left != null && right != null)
                    {
                        await RenderAsync(left,right);
                        return;
                    }
                    if (!partialShown && (left != null || right != null))
                    {
                        partialShown = true;
                        var leftPanel = left == null ? IncompletePanel("旧卡") : await BuildPanelVmAsync(left, "旧卡", fetchQuotes: false);
                        var rightPanel = right == null ? IncompletePanel("新卡") : await BuildPanelVmAsync(right, "新卡", fetchQuotes: false);
                        await RenderPanels(leftPanel, rightPanel, (left ?? right!).Weapon, "已显示一侧词条");
                    }
                }
                else
                {
                    RivenGradeReport? single;
                    if (isRerollContext)
                    {
                        Mark($"开始读取第 {attempt + 1} 帧");
                        (single, readWeapon) = await Task.Run(() => ReadSingleRerollAsync(rect,
                            LocalOcrService.CaptureScreenRegion, Mark));
                        Mark(IsCompleteReport(single) ? "已取得有效词条" : "词条待复核");
                        if (attempt == attempts - 1 && !IsCompleteReport(single) && CanRead())
                        {
                            Mark("尝试宽范围识别");
                            single = PreferCardReport(single, await Read(Crop(.28,.68), readWeapon ?? weapon));
                        }
                    }
                    else single = await Read(Crop(.28,.68),weapon);
                    bestSingle = PreferCardReport(bestSingle, single);
                    if (IsCompleteReport(bestSingle) || attempt == attempts - 1 && RivenAnalyzerService.IsConfidentCard(bestSingle))
                    {
                        await RenderAsync(bestSingle!);
                        return;
                    }
                }
                if (isRerollContext && attempt + 1 < attempts)
                    await Task.Delay(compare ? 180 : 240);
            }

            if (isRerollContext && !partialShown)
                await dispatcher.InvokeAsync(() =>
                {
                    if (Current() && WhisperAlertService.IsWarframeInForeground()) _overlayWindow.ShowSinglePanel(new RivenOverlayPanelVm
                    {
                        WeaponTitleZh = readWeapon?.NameZh ?? "未读清紫卡",
                        OverallGrade = "?",
                        SlotSideLabel = "洗卡",
                        SimilarStatusText = compare ? "左右词条未读全，可重扫" :
                            readWeapon == null ? "点重扫，或框选卡片" : "词条未读全，可重扫"
                    }, rect, autoHideSeconds:0);
                });

            static RivenOverlayPanelVm IncompletePanel(string label) => new()
            {
                WeaponTitleZh = "暂未读清",
                OverallGrade = "?",
                SlotSideLabel = label,
                SimilarStatusText = "可点重扫再次识别"
            };

            async Task RenderAsync(RivenGradeReport left, RivenGradeReport? right = null)
            {
                if (!CanRead()) return;
                string label = right == null ? "当前" : "旧卡";
                var localLeft = await BuildPanelVmAsync(left,label, fetchQuotes:false);
                var localRight = right == null ? null : await BuildPanelVmAsync(right,"新卡",fetchQuotes:false);
                await RenderPanels(localLeft, localRight, left.Weapon, "已显示本地词条");
                var leftPanel = await BuildPanelVmAsync(left,label);
                if (!Current()) return;
                var rightPanel = right == null ? null : await BuildPanelVmAsync(right,"新卡");
                await RenderPanels(leftPanel, rightPanel, left.Weapon, "已更新参考报价");
            }

            async Task RenderPanels(RivenOverlayPanelVm leftPanel, RivenOverlayPanelVm? rightPanel, RivenWeaponEntry currentWeapon, string stage)
            {
                await dispatcher.InvokeAsync(() =>
                {
                    if (!Current() || !WhisperAlertService.IsWarframeInForeground()) return;
                    _displayingReroll = isRerollContext;
                    _lastKnownSessionWeapon = currentWeapon;
                    if (rightPanel == null) _overlayWindow.ShowSinglePanel(leftPanel,rect,autoHideSeconds:isRerollContext ? 0 : 55, trackForeground: !isRerollContext);
                    else _overlayWindow.ShowDualRerollPanels(leftPanel,rightPanel,rect,autoHideSeconds:0);
                    Mark(stage);
                });
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or
            System.ComponentModel.Win32Exception or System.Runtime.InteropServices.ExternalException)
        {
            Mark($"读取异常 {ex.GetType().Name}");
            Debug.WriteLine(ex.Message);
        }
    }

    private static void WriteSingleScanTiming(int generation, long milliseconds, string stage)
    {
        lock (ScanTimingLock)
        {
            try
            {
                string path = Path.Combine(AppPaths.ConfigDir, "riven-scan-timing.log");
                string line = $"{DateTimeOffset.Now:O}  #{generation}  {milliseconds,5} ms  {stage}{Environment.NewLine}";
                if (File.Exists(path) && new FileInfo(path).Length >= 64 * 1024)
                    File.WriteAllText(path, line);
                else
                    File.AppendAllText(path, line);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { Debug.WriteLine(ex.Message); }
        }
    }

    internal async Task ShowFromReportAsync(RivenGradeReport report, bool trackForeground, RivenCardDetails details)
    {
        int generation = Interlocked.Increment(ref _scanGeneration);
        _resumeRerollScan = false;
        _displayingReroll = false;
        var rect = GetWarframeOrPrimaryRect();
        var local = await BuildPanelVmAsync(report, "框选", false, details);
        if (Volatile.Read(ref _scanGeneration) != generation) return;
        _overlayWindow.ShowSelection(local, rect, trackForeground);
        if (!_overlayWindow.IsVisible || !CanQuote(report)) return;
        var quoted = await BuildPanelVmAsync(report, "框选", true, details);
        if (Volatile.Read(ref _scanGeneration) != generation) return;
        _overlayWindow.UpdateSelection(local, quoted);
    }

    public void CancelScan()
    {
        Interlocked.Increment(ref _scanGeneration);
        _lastKnownSessionWeapon = null;
        _singlePageEntry.Reset();
        _displayingReroll = _resumeRerollScan = false;
        _overlayWindow.HideOverlay();
    }

    public void RefreshScale() => _overlayWindow.RefreshScale();

    private (RivenOverlayPanelVm Single, RivenOverlayPanelVm Old, RivenOverlayPanelVm New)? _previewPanels;

    private (RivenOverlayPanelVm Single, RivenOverlayPanelVm Old, RivenOverlayPanelVm New) GetPreviewPanels()
    {
        if (_previewPanels is { } existing) return existing;
        var strong = _riven.CreatePreviewReport(strongRoll: true);
        var weak = _riven.CreatePreviewReport(strongRoll: false);
        var panels = (
            BuildPanelVm(strong, "预览", preview: true, fetchQuotes: false, auctions: []),
            BuildPanelVm(weak, "旧卡", preview: true, fetchQuotes: false, auctions: []),
            BuildPanelVm(strong, "新卡", preview: true, fetchQuotes: false, auctions: []));
        _previewPanels = panels;
        return panels;
    }

    internal void PreparePreview()
    {
        var panels = GetPreviewPanels();
        _overlayWindow.PreparePreview(panels.Single, panels.New);
    }

    public void ShowPreviewDemo(Rectangle rect, bool dualRerollDemo)
    {
        _displayingReroll = false;
        var panels = GetPreviewPanels();
        if (dualRerollDemo)
            _overlayWindow.ShowDualRerollPanels(panels.Old, panels.New, rect, autoHideSeconds: 0, preview: true);
        else
            _overlayWindow.ShowSinglePanel(panels.Single, rect, autoHideSeconds: 0, preview: true);
    }

    internal async Task<(RivenGradeReport? Report, RivenWeaponEntry? Weapon)> ReadSingleRerollAsync(
        Rectangle game, Func<Rectangle, Bitmap> capture, Action<string>? mark = null)
    {
        // The selected card is centered. Use height-based horizontal offsets to keep its text
        // separate from side panels when the window aspect ratio changes.
        int center = game.Left + game.Width / 2;
        using var card = capture(ScaleRerollRegion(game, center - Scale(game, 174), 865, 348, 288));
        using var label = capture(ScaleRerollRegion(game, game.Right - Scale(game, 382), 1218, 251, 47));
        mark?.Invoke("完成卡面截图");
        var weapon = _riven.FindExactWeaponLabel((await _ocr.RecognizeBitmapAsync(label)).Select(row => row.Text));
        var modelReport = _riven.AnalyzeRivenLines(RivenCardOcr.Read(card, game.Height / 1440.0), weapon);
        if (IsCompleteReport(modelReport))
        {
            mark?.Invoke("完成 PP-OCRv6 卡面识别");
            return (modelReport, modelReport!.Weapon);
        }

        var primary = await _ocr.RecognizeBitmapAsync(card);
        mark?.Invoke("完成首轮 OCR");
        var report = PreferCardReport(modelReport, _riven.AnalyzeRivenLines(primary.Select(row => row.Text), weapon));
        if (IsCompleteReport(report)) return (report, report!.Weapon);

        using var contrast = new Bitmap(card.Width, card.Height);
        for (int y = 0; y < card.Height; y++)
            for (int x = 0; x < card.Width; x++)
            {
                var pixel = card.GetPixel(x,y);
                contrast.SetPixel(x, y, pixel.R + pixel.G + pixel.B > 240 ? System.Drawing.Color.Black : System.Drawing.Color.White);
            }
        var chinese = await _ocr.RecognizeBitmapAsync(contrast);
        var english = await _ocr.RecognizeBitmapAsync(contrast, preferEnglish: true);
        mark?.Invoke("完成中英文复核");
        var repaired = _riven.AnalyzeRivenLines(chinese.Select(row => RivenAnalyzerService.ReadBilingualStatLine(row, english)), weapon);
        report = PreferCardReport(report, repaired);
        return (report, weapon ?? report?.Weapon ?? repaired?.Weapon);
    }

    internal async Task<(RivenGradeReport? Left, RivenGradeReport? Right)> ReadRerollComparisonAsync(
        Rectangle game, Func<Rectangle, Bitmap> capture, RivenWeaponEntry? weapon = null)
    {
        int center = game.Left + game.Width / 2;
        // The highlighted card stays in the center. The other card is smaller and dimmed.
        var centerBox = ScaleRerollRegion(game, center - Scale(game, 180), 892, 363, 217);
        var leftBox = ScaleRerollRegion(game, center - Scale(game, 627), 872, 308, 217);
        var rightBox = ScaleRerollRegion(game, center + Scale(game, 319), 872, 308, 217);
        var band = Rectangle.Union(centerBox, Rectangle.Union(leftBox, rightBox));
        using var frame = capture(band);

        async Task<RivenGradeReport?> Read(Rectangle box, RivenWeaponEntry? known = null)
        {
            if (box.Width < Scale(game, 280) || box.Height == 0) return null;
            box.Offset(-band.Left, -band.Top);
            using var card = frame.Clone(box, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            var modelReport = ParseReportWithFallback(RivenCardOcr.Read(card, game.Height / 1440.0), known);
            if (IsCompleteReport(modelReport)) return modelReport;

            using var mask = new Bitmap(card.Width, card.Height);
            for (int y = 0; y < card.Height; y++)
                for (int x = 0; x < card.Width; x++)
                {
                    bool purple = RivenCardOcr.IsPurpleText(card.GetPixel(x, y));
                    mask.SetPixel(x, y, purple ? System.Drawing.Color.Black : System.Drawing.Color.White);
                }

            var chinese = await _ocr.RecognizeBitmapAsync(mask);
            var english = await _ocr.RecognizeBitmapAsync(mask, preferEnglish: true);
            var report = PreferCardReport(modelReport, ParseReportWithFallback(
                chinese.Select(line => RivenAnalyzerService.ReadBilingualStatLine(line, english)), known));
            if (IsCompleteReport(report) && report!.Stats.Count == 4) return report;

            var raw = await _ocr.RecognizeBitmapAsync(card);
            var alternate = ParseReportWithFallback(raw.Select(line => RivenAnalyzerService.ReadBilingualStatLine(line, english)), known);
            report = PreferCardReport(report, alternate);
            return RivenAnalyzerService.IsConfidentCard(report) &&
                (report!.UnrecognizedLines.Count == 0 || report.LikelyMissingNegative) ? report : null;
        }

        var selected = await Read(centerBox, weapon);
        if (selected == null) return (null, null);
        var left = await Read(leftBox, selected.Weapon);
        bool Matches(RivenGradeReport? other) => other != null && other.Weapon.Slug == selected.Weapon.Slug &&
            !other.Stats.Select(s => (s.AttrSlug, s.RawValue)).OrderBy(s => s.AttrSlug)
                .SequenceEqual(selected.Stats.Select(s => (s.AttrSlug, s.RawValue)).OrderBy(s => s.AttrSlug));

        if (Matches(left)) return (left, selected);
        var right = await Read(rightBox, selected.Weapon);
        return Matches(right) ? (selected, right) : (null, null);
    }

    private static bool IsCompleteReport(RivenGradeReport? report) =>
        RivenAnalyzerService.IsConfidentCard(report) && CanQuote(report!);

    internal static RivenGradeReport? PreferCardReport(RivenGradeReport? current, RivenGradeReport? candidate)
    {
        if (!RivenAnalyzerService.IsConfidentCard(candidate)) return current;
        if (!RivenAnalyzerService.IsConfidentCard(current)) return candidate;

        bool currentComplete = IsCompleteReport(current);
        bool candidateComplete = IsCompleteReport(candidate);
        if (currentComplete != candidateComplete) return candidateComplete ? candidate : current;
        if (current!.Stats.Count != candidate!.Stats.Count)
            return candidate.Stats.Count > current.Stats.Count ? candidate : current;
        if (current.LikelyMissingNegative != candidate.LikelyMissingNegative)
            return candidate.LikelyMissingNegative ? candidate : current;
        return candidate.UnrecognizedLines.Count < current.UnrecognizedLines.Count ? candidate : current;
    }

    private RivenGradeReport? ParseReportWithFallback(IEnumerable<string> rawLines, RivenWeaponEntry? weapon)
    {
        var list = rawLines.ToList();
        var rep = _riven.AnalyzeRivenLines(list);
        if (rep == null && weapon != null)
        {
            // 洗紫卡时左侧灰色旧卡标题对比度较低，若未读出武器名则自动沿用同会话已识别的武器
            rep = _riven.AnalyzeRivenLines(list, overrideWeapon: weapon);
        }
        return rep;
    }

    internal async Task<RivenOverlayPanelVm> BuildPanelVmAsync(RivenGradeReport rep, string slotLabel, bool fetchQuotes = true, RivenCardDetails details = default)
    {
        var auctions = fetchQuotes && CanQuote(rep) ? await GetCachedAuctionsAsync(rep.Weapon) : [];
        var panel = BuildPanelVm(rep, slotLabel, preview: false, fetchQuotes, auctions);
        if (OpenListing is { } open && RivenAnalyzerService.IsConfidentCard(rep))
            panel.OpenListing = () =>
            {
                if (!open(rep, details)) return false;
                CancelScan();
                return true;
            };
        return panel;
    }

    private static bool CanQuote(RivenGradeReport report) =>
        report.OverallGrade != "待核" && report.UnrecognizedLines.Count == 0;

    internal static RivenOverlayPanelVm BuildPanelVm(RivenGradeReport rep, string slotLabel, bool preview, bool fetchQuotes,
        IReadOnlyList<RivenAuctionListing> auctions)
    {
        var recs = RivenAnalyzerService.GetRecommendedRolls(rep, auctions);

        var statRows = rep.Stats.Select(s =>
        {
            string normSlug = RivenAnalyzerService.NormalizeAttrSlug(s.AttrSlug);
            bool isMetaPos = !s.IsCurse && recs.MandatorySlugs.Contains(normSlug);
            bool isGoodNeg = s.IsCurse && recs.BestNegativeSlugs.Contains(normSlug);
            bool validRange = s.Grade != "待核";

            double shownValue = validRange ? s.MaxRankValue : s.RawValue;
            string valueText = RivenAnalyzerService.FormatStatValue(s.AttrSlug, shownValue);

            return new RivenOverlayStatRowVm
            {
                TagDot = isMetaPos ? "★" : (isGoodNeg ? "✔" : (s.IsCurse ? "▼" : "●")),
                DotColor = isMetaPos ? BarGold : (s.IsCurse ? (isGoodNeg ? BarGreen : BarRed) : BarGreen),
                StatText = $"{valueText} {s.AttrNameZh}",
                RangeTip = !s.HasRange ? "本地缺少此词条的基准值" :
                    !validRange ? (rep.LikelyMissingNegative ? "正面数值符合 3 正 1 负区间，疑似漏读负面词条" : "读到的数值超出本地区间，请核对卡面和等级") :
                    $"折算倾向 {s.EquivalentDisposition:0.000} / {rep.Weapon.Disposition:0.00} · 刻线 1.0\n满级数值 {RivenAnalyzerService.FormatStatValue(s.AttrSlug, s.MaxRankValue)} · 区间 {RivenAnalyzerService.FormatStatValue(s.AttrSlug, s.MinRange)} 至 {RivenAnalyzerService.FormatStatValue(s.AttrSlug, s.MaxRange)}",
                PercentText = validRange ? $"{Math.Clamp(s.UpperLimitPercent, 0, 100):0}%" : "待核",
                Disposition = validRange ? s.EquivalentDisposition : 0,
                PillBg = s.IsCurse ? NegPillBg : PosPillBg,
                PillBorder = s.IsCurse ? NegPillBd : PosPillBd
            };
        }).ToList();

        var similar = RivenAnalyzerService.RankSimilarAuctions(rep, auctions, take: 6)
            .Where(offer => offer.SimilarityPercent >= 50);

        var simCards = similar.Select(x =>
        {
            int price = x.Listing.BuyoutPrice ?? x.Listing.StartingPrice;
            var lines = x.Listing.ParsedAttrs.Count > 0
                ? string.Join("\n", x.Listing.ParsedAttrs.Select(a => a.TextZh))
                : x.Listing.AttrSummary;
            return new RivenSimilarCardVm
            {
                SimilarityText = $"{x.SimilarityPercent}%",
                PriceText = price <= 0 ? "竞拍" : $"{price}p {(x.Listing.BuyoutPrice.HasValue ? "一口价" : "起拍")}",
                AttrLinesText = lines,
                WhisperCommand = x.Listing.WhisperCommand
            };
        }).ToList();

        var goodTags = new List<RivenRecommendTagVm>();
        foreach (var (nameZh, matched) in recs.Mandatory)
        {
            goodTags.Add(new RivenRecommendTagVm
            {
                Label = matched ? $"★ {nameZh}" : nameZh,
                TagBg = matched ? TagHitBg : RivenOverlayWindow.FreezeColor(95, 91, 33, 182),
                TagBorder = matched ? TagHitBd : TagIdleBd,
                TagFg = TagHitFg,
                TagWeight = matched ? FontWeights.Bold : FontWeights.SemiBold
            });
        }
        foreach (var (nameZh, matched) in recs.Optional)
        {
            goodTags.Add(new RivenRecommendTagVm
            {
                Label = matched ? $"✓ {nameZh}" : nameZh,
                TagBg = matched ? TagHitBg : TagIdleBg,
                TagBorder = matched ? TagHitBd : TagIdleBd,
                TagFg = matched ? TagHitFg : TagIdleFg,
                TagWeight = matched ? FontWeights.Bold : FontWeights.Normal
            });
        }

        var negTags = recs.BestNegatives.Select(x => new RivenRecommendTagVm
        {
            Label = x.Matched ? $"✓ {x.NameZh}" : x.NameZh,
            TagBg = x.Matched ? NegHitBg : TagIdleBg,
            TagBorder = x.Matched ? NegHitBd : TagIdleBd,
            TagFg = x.Matched ? TagHitFg : TagIdleFg,
            TagWeight = x.Matched ? FontWeights.Bold : FontWeights.Normal
        }).ToList();

        Brush gradeBg = rep.AverageQuality >= 70
            ? RivenOverlayWindow.FreezeColor(235, 22, 163, 74)
            : (rep.AverageQuality >= 40
                ? RivenOverlayWindow.FreezeColor(235, 202, 138, 4)
                : RivenOverlayWindow.FreezeColor(235, 220, 38, 38));

        return new RivenOverlayPanelVm
        {
            WeaponTitleZh = $"{rep.Weapon.NameZh} ({rep.Weapon.NameEn})",
            SlotSideLabel = slotLabel,
            IsPreview = preview,
            DispositionAndRankText = $"倾向 {rep.Weapon.Disposition:0.00}  ·  {(preview ? "等级" : "识别")} {rep.DetectedRank}/8 级  ·  {(rep.LikelyMissingNegative ? "疑似漏读负面" : rep.OverallGrade == "待核" ? "区间待核" : $"均值 {rep.AverageQuality}%")}",
            OverallGrade = rep.OverallGrade,
            OverallGradeBg = gradeBg,
            SimilarStatusText = preview ? "位置预览" : !CanQuote(rep) ? (rep.LikelyMissingNegative ? "负面待核" : "词条待核") : !fetchQuotes ? "查询中" : simCards.Count > 0 ? $"在线 {auctions.Count} 单" : "暂无相似单",
            ArchetypeHintText = recs.SourceNote,
            StatRows = statRows,
            SimilarCards = simCards,
            GoodRollTags = goodTags,
            BestNegativeTags = negTags
        };
    }

    private async Task<List<RivenAuctionListing>> GetCachedAuctionsAsync(RivenWeaponEntry weapon)
    {
        if (_auctionCache.TryGetValue(weapon.Slug, out var cached) &&
            (DateTime.UtcNow - cached.CachedUtc).TotalMinutes < 5)
        {
            return cached.List;
        }

        var fetched = await _riven.SearchOnlineAuctionsAsync(weapon);
        _auctionCache[weapon.Slug] = (fetched, DateTime.UtcNow);
        return fetched;
    }

    internal static Rectangle ReadGameRect(IntPtr handle) => handle != IntPtr.Zero && GetWindowRect(handle, out var rect) &&
        rect.Right - rect.Left >= 800 ? Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom) : Rectangle.Empty;

    internal static IntPtr FindGameWindow()
    {
        try
        {
            var procs = Process.GetProcessesByName("Warframe.x64");
            try
            {
                foreach (var proc in procs)
                {
                    var handle = proc.MainWindowHandle;
                    if (!ReadGameRect(handle).IsEmpty) return handle;
                }
            }
            finally { foreach (var proc in procs) proc.Dispose(); }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        { Debug.WriteLine(ex.Message); }
        return IntPtr.Zero;
    }

    private static Rectangle GetWarframeOrPrimaryRect(bool allowPrimary = true)
    {
        var foreground = ReadGameRect(WhisperAlertService.ForegroundGameWindow());
        if (!foreground.IsEmpty || !allowPrimary) return foreground;
        var game = ReadGameRect(FindGameWindow());
        return game.IsEmpty
            ? System.Windows.Forms.Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 2560, 1440)
            : game;
    }
}

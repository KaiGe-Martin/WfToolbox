using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using WfToolbox.App.Models;
using WfToolbox.App.Services;
using WfToolbox.App.Views;
using Forms = System.Windows.Forms;

namespace WfToolbox.App;

public partial class App : System.Windows.Application
{
    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    private enum Shortcut { ScreenQuote = 9001, Wiki, RivenQuote = 9004, MiniBar }
    private readonly Dictionary<Shortcut, (uint Mods,uint Key)> _registeredKeys = [];
    private const int WM_HOTKEY = 0x0312;

    private Mutex? _singleInstanceMutex;
    private AppSettings _settings = null!;
    private WarframeCatalog _catalog = null!;
    private LocalOcrService _ocr = null!;
    private EeLogWatcherService _logWatcher = null!;
    private WarframeDetector _detector = null!;
    private WorldStateService _worldState = null!;
    private MarketService _market = null!;
    private AccountMasteryService _mastery = null!;
    private LocalInventoryService _inventory = null!;
    private ItemVisualService _visuals = null!;
    private WhisperAlertService _whisperAlert = null!;
    private RelicOverlayService _relicOverlay = null!;
    private RivenOverlayService _rivenOverlay = null!;
    private DropCodexService _dropCodex = null!;
    private RivenAnalyzerService _riven = null!;
    private NemesisShopAutoCollector _nemesisShopCollector = null!;

    private MiniBarWindow _miniBar = null!;
    private ChatPhrasesWindow? _chat;
    private MainWindow _mainWindow = null!;
    private OverlayToastWindow _toast = null!;
    private RelicRewardOverlayWindow _relicOverlayWindow = null!;
    private ScreenQuoteGridWindow? _quoteGrid;
    private RivenOverlayWindow _rivenOverlayWindow = null!;
    private QuickDropSearchWindow _quickDropWindow = null!;
    private Forms.NotifyIcon? _trayIcon;
    private HwndSource? _hotkeyHwndSource;
    private DispatcherTimer? _miniBarTimer;
    private bool _isSelectingScreen;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        int parentId = 0;
        bool updating = e.Args.Length == 3 && Guid.TryParseExact(e.Args[1], "N", out _) &&
                        int.TryParse(e.Args[2], out parentId) && parentId > 0;
        if (updating && e.Args[0] == "--apply-update")
        {
            UpdateInstaller.Apply(e.Args[1], parentId);
            Shutdown();
            return;
        }

        _singleInstanceMutex = new Mutex(true, "Global\\WfToolbox_SingleInstance", out bool createdNew);
        if (!createdNew)
        {
            WfToolbox.App.Views.AppDialog.Show("WfToolbox 已在后台运行，请查看屏幕顶部悬浮条或右下角托盘图标。", "WfToolbox");
            Shutdown();
            return;
        }

        _settings = AppPaths.LoadSettings();
        StreamerModeState.Apply(_settings.StreamerMode);
        ThemeManager.ApplyTheme(_settings.ThemeId);
        UiScaleManager.ApplyScale(_settings.MainWindowScalePercent);
        // 并行预热本地大型 JSON 词库与市场目录，缩短主窗口首屏弹出时间
        var marketTask = Task.Run(() => new MarketService());
        var masteryTask = Task.Run(() => new AccountMasteryService(_settings));
        var rivenTask = Task.Run(() => new RivenAnalyzerService());
        var visualsTask = Task.Run(() => new ItemVisualService());
        var worldTask = Task.Run(() => new WorldStateService(_settings));

        _catalog = new WarframeCatalog();
        _ocr = new LocalOcrService();
        _logWatcher = new EeLogWatcherService(_settings.EeLogPath, _catalog)
        { TaskJournal = new MissionRunJournal(System.IO.Path.Combine(AppPaths.ConfigDir, "world-task-progress.json")) };
        _nemesisShopCollector = new NemesisShopAutoCollector(_logWatcher, () => _settings.AnonymousInstallId);
        _detector = new WarframeDetector(_settings, _catalog, _logWatcher, _ocr);
        _market = await marketTask;
        _dropCodex = new DropCodexService(loadSynchronously: false, market: _market);
        _mastery = await masteryTask;
        var inventoryTask = Task.Run(() => new LocalInventoryService(_settings, _market, _mastery));
        _riven = await rivenTask;
        _toast = new OverlayToastWindow(_settings);
        _inventory = await inventoryTask;
        _worldState = await worldTask;
        _visuals = await visualsTask;
        _visuals.EnsureVisualIndexAsync();
        _whisperAlert = new WhisperAlertService(_settings, _logWatcher, _toast, _market, _ocr);
        _relicOverlayWindow = new RelicRewardOverlayWindow();
        _relicOverlay = new RelicOverlayService(_settings, _logWatcher, _ocr, _market, _mastery, _inventory, _relicOverlayWindow);
        _rivenOverlayWindow = new RivenOverlayWindow(_settings);
        _rivenOverlay = new RivenOverlayService(_settings, _logWatcher, _ocr, _riven, _rivenOverlayWindow, _toast);
        _rivenOverlay.OpenListing = OpenRivenListing;
        _miniBar = new MiniBarWindow();
        _mainWindow = new MainWindow(
            _settings, _catalog, _logWatcher, _detector,
            _worldState, _market, _relicOverlay, _rivenOverlay, _dropCodex, _riven,
            _mastery, _inventory, _visuals, _whisperAlert, _toast,
            () => _ = TriggerScreenOcrAsync(),
            RebindGlobalHotkeys);
        _quickDropWindow = new QuickDropSearchWindow(_settings, _dropCodex, _market, _inventory, _visuals, item =>
        {
            _mainWindow.Show();
            if (_mainWindow.WindowState == WindowState.Minimized)
                _mainWindow.WindowState = WindowState.Normal;
            _mainWindow.Activate();
            _ = _mainWindow.OpenItemInRightMarketDrawerAsync(item, 1, null);
        });

        _mainWindow.OrderManager.StartWatches(_settings, () => _mainWindow.OrderManager.Connected ? _mainWindow.OrderManager.AccountName : _mastery.DisplayName,
            alert => QueueNotice(() => (alert.Item.Selling ? _settings.NotifyMarketHigh : _settings.NotifyMarket) && _settings.MarketWatches.Contains(alert.Item), DateTime.UtcNow.AddMinutes(2), () =>
            {
                string title = alert.IsTargetHit
                    ? (alert.Item.Selling ? "关注物品已到目标卖价" : "关注物品已到目标买价")
                    : (alert.Item.Selling ? "关注物品有高价求购" : "关注物品出现低价");
                string avgText = alert.SevenDayAverage is double avg ? $" · 七日均价 {avg:0.##}p" : "";
                string detail = alert.IsTargetHit
                    ? $"{alert.Item.Label}   当前 {alert.Offer.Platinum}p\n目标价 {(alert.Item.Selling ? "≥" : "≤")} {alert.ReferencePrice}p{avgText}"
                    : $"{alert.Item.Label}   {alert.Offer.Platinum}p\n{(alert.Item.Selling ? "其他买家最高" : "其他卖家最低")} {alert.ReferencePrice}p{avgText}";
                _toast.ShowResult(title, detail,
                    860, 74, accentHex: alert.IsTargetHit ? "#4ADE80" : "#38BDF8", autoHideSeconds: 12, primaryActionLabel: "查看行情", onPrimaryAction: () =>
                    {
                        _mainWindow.Show(); _mainWindow.WindowState = WindowState.Normal; _mainWindow.Activate();
                        _mainWindow.SwitchToTab(3); _mainWindow.OrderManager.OpenWatched(alert.Item);
                    });
            }));
        _mainWindow.WorldPinsChanged += UpdateMiniBar;
        ConfigureMiniBar();
        SetupTrayIcon();
        RegisterGlobalHotkeys();

        _logWatcher.StateUpdated += () => Dispatcher.InvokeAsync(UpdateMiniBar);
        _nemesisShopCollector.OfferCaptured += _ => Dispatcher.InvokeAsync(() => _mainWindow.RefreshNemesisShopBoard());
        _nemesisShopCollector.CloudSynced += () => Dispatcher.InvokeAsync(() => _mainWindow.RefreshNemesisShopBoard());
        _detector.StateChanged += () => Dispatcher.InvokeAsync(UpdateMiniBar);
        _worldState.Updated += () => Dispatcher.InvokeAsync(UpdateMiniBar);
        _worldState.WatchedFissureSpawned += f => Dispatcher.InvokeAsync(() =>
            QueueNotice(() => _settings.NotifyFissure && WorldStateService.MatchesWatchFilter(f, _settings.FissureWatch), f.ExpiryUtc, () => _toast.ShowFissure(f)));
        _worldState.WatchedBountySpawned += bounty => Dispatcher.InvokeAsync(() =>
            QueueNotice(() => _settings.NotifyBounty && WorldStateService.MatchesBountyWatch(bounty, _settings.BountyWatch),
                bounty.ExpiryUtc, () => _toast.ShowBounty(bounty)));

        _ = Task.Run(() => _logWatcher.Start(replayExistingTail: true));
        _inventory.StartBackgroundMonitor();
        _worldState.Start();
        _ = OcrModelDownloader.EnsureModelsAsync();

        _miniBarTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _miniBarTimer.Tick += (_, _) => { UpdateMiniBar(); TickNotices(); _rivenOverlay.CheckForeground(); };
        _miniBarTimer.Start();

        bool restarting = updating && e.Args[0] is "--updated" or "--rollback";
        _mainWindow.ScheduleUpdateChecks(restarting);
        _mainWindow.Show();
        UpdateMiniBar();
        if (restarting) _ = UpdateInstaller.Finish(e.Args[1], parentId);
    }

    private void ConfigureMiniBar()
    {
        double? savedLeft = _settings.MiniBarLeft == -1 ? null : _settings.MiniBarLeft;
        double initialTop = _settings.MiniBarCenterX.HasValue || savedLeft.HasValue ? _settings.MiniBarTop : 12;
        _miniBar.SetInitialPosition(_settings.MiniBarCenterX, savedLeft, initialTop);

        _miniBar.PositionChanged += (center, top) =>
        {
            _settings.MiniBarCenterX = center;
            _settings.MiniBarLeft = _miniBar.Left;
            _settings.MiniBarTop = top;
            AppPaths.SaveSettings(_settings);
        };

        _miniBar.RequestChat += () =>
        {
            if (_chat == null)
            {
                _chat = new ChatPhrasesWindow(_settings);
                _chat.Closed += (_,_) => _chat = null;
                _chat.Show();
            }
            if (_chat.WindowState == WindowState.Minimized) _chat.WindowState=WindowState.Normal;
            _chat.Activate();
        };
        _miniBar.RequestToggleMainWindow += ToggleMainWindow;
    }

    private void ToggleMainWindow()
    {
        if (_mainWindow.IsVisible)
        {
            _mainWindow.Hide();
        }
        else
        {
            _mainWindow.Show();
            if (_mainWindow.WindowState == WindowState.Minimized)
                _mainWindow.WindowState = WindowState.Normal;
            _mainWindow.Activate();
        }
    }

    private void UpdateMiniBar()
    {
        if (!_settings.MiniBarEnabled || (_settings.MiniBarForegroundOnly && !WhisperAlertService.IsWarframeOrToolboxInForeground()))
        {
            if (_miniBar.IsVisible) _miniBar.Hide();
            return;
        }
        bool wfRunning = WhisperAlertService.IsWarframeRunning();

        _miniBar.UpdateDisplay(
            wfRunning || _logWatcher.CurrentScene != GameScene.Offline,
            _logWatcher.FormatMiniBarScene(),
            _worldState.GetMiniBarCycles());
        if (!_miniBar.IsVisible) _miniBar.Show();
    }

    private void RegisterGlobalHotkeys()
    {
        var helper = new WindowInteropHelper(_miniBar);
        helper.EnsureHandle();
        _hotkeyHwndSource = HwndSource.FromHwnd(helper.Handle);
        _hotkeyHwndSource?.AddHook(WndProc);

        RebindGlobalHotkeys();
    }

    private bool RebindGlobalHotkeys()
    {
        if (_hotkeyHwndSource is not { Handle: var hwnd } || hwnd == IntPtr.Zero) return false;
        var desired = new Dictionary<Shortcut,(uint Mods,uint Key)>();
        foreach (var (shortcut,text) in new[]
        {
            (Shortcut.ScreenQuote,_settings.ScreenQuoteHotkey), (Shortcut.RivenQuote,_settings.RivenQuoteHotkey),
            (Shortcut.Wiki,_settings.WikiHotkey), (Shortcut.MiniBar,_settings.MiniBarHotkey)
        })
        {
            if (string.IsNullOrWhiteSpace(text)) continue;
            if (!HotkeyHelper.TryParse(text,out var mods,out var key,out _) || desired.ContainsValue((mods,key))) return false;
            desired.Add(shortcut,(mods,key));
        }

        var previous = _registeredKeys.ToArray();
        foreach (var (shortcut,keys) in previous)
        {
            if (desired.TryGetValue(shortcut,out var next) && next==keys) continue;
            UnregisterHotKey(hwnd,(int)shortcut);
            _registeredKeys.Remove(shortcut);
        }
        var newlyBound = new List<Shortcut>();
        foreach (var (shortcut,keys) in desired)
        {
            if (_registeredKeys.ContainsKey(shortcut)) continue;
            if (!RegisterHotKey(hwnd,(int)shortcut,keys.Mods|0x4000,keys.Key))
            {
                foreach (var added in newlyBound)
                {
                    UnregisterHotKey(hwnd,(int)added);
                    _registeredKeys.Remove(added);
                }
                foreach (var (old, prior) in previous)
                    if (!_registeredKeys.ContainsKey(old) && RegisterHotKey(hwnd,(int)old,prior.Mods|0x4000,prior.Key))
                        _registeredKeys.Add(old,prior);
                return false;
            }
            _registeredKeys.Add(shortcut,keys);
            newlyBound.Add(shortcut);
        }
        return true;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WM_HOTKEY) return IntPtr.Zero;
        switch ((Shortcut)wParam.ToInt32())
        {
            case Shortcut.ScreenQuote: _ = TriggerScreenOcrAsync(); break;
            case Shortcut.RivenQuote: _ = TriggerScreenOcrAsync(rivenOnly: true); break;
            case Shortcut.Wiki: _quickDropWindow.TogglePopup(); break;
            case Shortcut.MiniBar: _mainWindow.SetMiniBarEnabled(!_settings.MiniBarEnabled); break;
            default: return IntPtr.Zero;
        }
        handled = true;
        return IntPtr.Zero;
    }

    private bool OpenRivenListing(RivenGradeReport report, RivenCardDetails details)
    {
        var inputs = Enumerable.Range(0, 4).Select(i =>
        {
            var stat = report.Stats.ElementAtOrDefault(i);
            return (_riven.Attributes.FirstOrDefault(a => a.Slug == stat?.AttrSlug),
                stat?.RawValue.ToString("+0.##;-0.##;0", System.Globalization.CultureInfo.InvariantCulture) ?? "");
        }).ToArray();
        var dialog = new RivenListingWindow(_riven, _mainWindow.OrderManager, report.Weapon.NameZh,
            -1, inputs, details) { WindowStartupLocation = WindowStartupLocation.CenterScreen, ShowInTaskbar = true, Topmost = true };
        dialog.ContentRendered += (_, _) =>
        {
            dialog.Activate();
            dialog.Price.Focus();
        };
        return dialog.ShowDialog() == true;
    }

    private async Task TriggerScreenOcrAsync(bool rivenOnly = false)
    {
        if (_isSelectingScreen) return;
        _isSelectingScreen = true;
        try
        {
            _quoteGrid?.Close();
            _toast.DismissScreenQuotes();
            bool trackForeground = WhisperAlertService.IsWarframeOrToolboxInForeground();
            using var screenshot = ScreenSelectionWindow.SelectFrozen(rivenOnly, out var rect);
            if (screenshot == null) return;
            var lines = await Task.Run(() => ScreenTextOcr.ReadWithBounds(screenshot));
            if (lines.Count == 0)
                lines = await _ocr.RecognizeBitmapAsync(screenshot);
            IReadOnlyList<string> rawTexts = lines.Select(line => line.Text).ToArray();
            if (rawTexts.Count == 0)
            {
                _toast.ShowResult("未识别到文字", "请尝试框选更清晰的物品名称或紫卡区域。", rect.Left, rect.Bottom + 8, null, "#EF4444", 5, selection: rect);
                return;
            }

            if (!rivenOnly && MarketWhisper.TryParse(string.Join(" ", rawTexts), _market, out var message))
            {
                if (message == null)
                    _toast.ShowResult("请核对交易私聊", "请只框选一条完整消息，包含英文物品名和白金价格。", rect.Left, rect.Bottom + 8, selection: rect);
                else
                {
                    var item = message.Item;
                    string stock = _inventory.GetScreenQuoteDetails(item);
                    _toast.ShowResult(message.Label, $"{item.NameZh}  ·  {item.NameEn}\n{stock}".TrimEnd(),
                        rect.Left, rect.Bottom + 8, autoHideSeconds: 15, selection: rect);
                }
                return;
            }

            var report = _riven.AnalyzeRivenLines(rawTexts);
            if (!rivenOnly && lines.Count >= 2 && !RivenAnalyzerService.IsConfidentCard(report))
            {
                var hits = await Task.Run(() => ScreenQuoteGrid.Read(screenshot, lines, _market));
                if (hits.Count >= 2)
                {
                    var grid = new ScreenQuoteGridWindow();
                    _quoteGrid = grid;
                    grid.Closed += (_, _) => _quoteGrid = null;
                    _ = grid.ShowQuotesAsync(hits, rect, _market, _mastery, _inventory);
                    return;
                }
            }
            bool purpleCard = !rivenOnly && RivenAnalyzerService.HasPurpleCardHeader(screenshot);
            if (rivenOnly || purpleCard || RivenAnalyzerService.IsConfidentCard(report))
            {
                if (!RivenAnalyzerService.IsConfidentCard(report) || report!.UnrecognizedLines.Count > 0 || report.OverallGrade == "待核")
                {
                    var chinese = await _ocr.RecognizeBitmapAsync(screenshot);
                    var english = await _ocr.RecognizeBitmapAsync(screenshot, preferEnglish:true);
                    var alternate = _riven.AnalyzeRivenLines(chinese.Select(line => RivenAnalyzerService.ReadBilingualStatLine(line,english)))
                        ?? _riven.AnalyzeRivenLines(english.Select(line => line.Text));
                    if (RivenAnalyzerService.IsConfidentCard(alternate) &&
                        (!RivenAnalyzerService.IsConfidentCard(report) ||
                         alternate!.UnrecognizedLines.Count == 0 && alternate.OverallGrade != "待核"))
                        report = alternate;
                }
                if (!RivenAnalyzerService.IsConfidentCard(report))
                {
                    _toast.ShowResult("请核对紫卡截图","框选整张紫卡，包括武器、词条与段位。",rect.Left,rect.Bottom+8,accentHex:"#A855F7");
                    return;
                }
                var details = RivenCardDetails.Read(screenshot, lines, []);
                await _rivenOverlay.ShowFromReportAsync(report!, trackForeground, details);
            }
            else
            {
                var matchedItems = new List<MarketItemEntry>();
                foreach (var line in rawTexts)
                {
                    var m = _market.MatchFromOcrText(line);
                    if (m != null && matchedItems.All(x => x.Slug != m.Slug))
                        matchedItems.Add(m);
                }
                if (matchedItems.Count == 0 && rawTexts.Count > 1)
                {
                    var joined = _market.MatchFromOcrText(string.Join(" ", rawTexts));
                    if (joined != null) matchedItems.Add(joined);
                }

                await _dropCodex.IndexReady;
                if (matchedItems.Count == 0)
                {
                    // 非交易物品（如制造材料、普通蓝图）自动降级检索离线百科出处
                    var blueprints = _dropCodex.FindScreenBlueprints(lines);
                    var codexHit = blueprints.FirstOrDefault() ?? _dropCodex.FindScreenEntry(rawTexts);
                    if (codexHit != null)
                    {
                        var limit = codexHit.Sources[0].Kind is "星图资源" or "主要来源" ? 1 : 3;
                        string WithStock(DropCodexEntry entry) => _inventory.CodexOwned(entry) is long count
                            ? $"{entry.NameZh} [库存:{count}]" : entry.NameZh;
                        var multiple = blueprints.Count > 1;
                        var summary = multiple
                            ? string.Join("\n", blueprints.Select(e => $"{WithStock(e)} · {e.Sources[0].Where}（{e.Sources[0].Detail}）"))
                            : string.Join("\n", codexHit.Sources.Take(limit).Select(s => $"[{s.Kind}] {s.Where}（{s.Detail}）"));
                        var title = multiple ? $"📖 蓝图出处 · {blueprints.Count} 项" : $"📖 {WithStock(codexHit)} · 掉落出处";
                        _toast.ShowResult(title, summary, rect.Left, rect.Bottom + 8,
                            null, "#38BDF8", 11, null, multiple ? "展开首项 Wiki" : "展开完整 Wiki", () =>
                            {
                                _mainWindow.OpenScreenWiki(codexHit.NameZh, codexHit);
                            }, rect);
                        return;
                    }

                    _toast.ShowResult("未匹配到可交易物品或百科词条", $"OCR 读出：{string.Join(" | ", rawTexts)}", rect.Left, rect.Bottom + 8, null, "#F59E0B", 6, selection: rect);
                    return;
                }

                var quotes = new List<(string Label, MarketItemEntry Item, MarketPriceResult? Price, string? SourceSummary, ScreenRelic[] Relics)>();
                string? firstWhisper = null;
                DropCodexEntry? firstWikiEntry = null;
                foreach (var it in matchedItems.Take(4))
                {
                    var price = await _market.FetchTopPriceAsync(it, priority: MarketRequestPriority.High, forceRefresh: true);
                    string details = _inventory.GetScreenQuoteDetails(it);
                    var stockAndMastery = details.Length == 0 ? "" : $" [{details}]";
                    if (price is { LowestPlatinum: > 0 })
                        firstWhisper ??= price.TopOrders.FirstOrDefault()?.WhisperCommand;
                    var hot = price is { LowestPlatinum: >= 25 } ? "🔥 " : "";
                    var codexEntry = _dropCodex.FindMarketItem(it, _market);
                    if (quotes.Count == 0) firstWikiEntry = codexEntry;
                    var relics = _inventory.ScreenRelicSources(it);
                    string? srcSummary = relics.Length == 0 && codexEntry is { Sources.Count: > 0 }
                        ? string.Join(" / ", codexEntry.Sources.Take(2).Select(s => $"{s.Where}({s.Detail})"))
                        : null;
                    quotes.Add(($"{hot}{it.NameZh}{stockAndMastery}", it, price, srcSummary, relics));
                }
                var primary = quotes[0];
                int floorPrice = primary.Price is { LowestPlatinum: > 0 } ? primary.Price.LowestPlatinum : 0;
                bool canQuickSell = !string.IsNullOrWhiteSpace(primary.Item.Slug) && floorPrice is >= 1 and <= 900000;
                string? quickSellTip = null;
                if (canQuickSell)
                {
                    string specNote = primary.Item.MaxRank.HasValue ? "（0级）"
                        : primary.Item.IsRelic ? "（完整）" : "";
                    quickSellTip = $"以实时底价 {floorPrice}p 一键上架出售「{primary.Item.NameZh}」{specNote} ×1";
                }
                _toast.ShowScreenQuotes(
                    quotes,
                    rect,
                    firstWhisper,
                    () => _mainWindow.OpenScreenWiki(primary.Item.NameZh, firstWikiEntry),
                    canQuickSell ? "立即底价出售" : null,
                    quickSellTip,
                    canQuickSell ? () => _mainWindow.QuickSellAtFloorFromScreenAsync(primary.Item, floorPrice) : null);
                _mainWindow.RememberScreenQuote(primary.Item, primary.Price);
            }
        }
        finally
        {
            _isSelectingScreen = false;
        }
    }

    private readonly Queue<(Func<bool> Enabled, DateTime Until, Action Show)> _notices = new();
    private readonly HashSet<string> _taskNotified = [];
    private long _noticeMinute = -1;

    private void QueueNotice(Func<bool> enabled, DateTime until, Action show)
    {
        if (enabled()) _notices.Enqueue((enabled,until,show));
    }

    private void TickNotices()
    {
        var now = DateTime.UtcNow;
        long minute = now.Ticks / TimeSpan.TicksPerMinute;
        if (_noticeMinute != minute && _worldState.Recommended.Count > 0)
        {
            _noticeMinute = minute;
            var active = new HashSet<string>();
            foreach (var row in _worldState.Recommended.SelectMany(section => section.Rows))
            {
                if (row.End <= now || row.Mode is not ("invasion" or "arbitration")) continue;
                string title;
                string message;
                DateTime until=row.End;
                if (row.Mode=="invasion")
                {
                    title="关注的入侵奖励";
                    message = string.Join(row.InvasionChoices.Length > 0 ? "\n" : "、", row.Rewards);
                }
                else
                {
                    bool starting=row.Start>now;
                    until=starting ? row.Start : row.End;
                    title=starting ? "高价值仲裁即将开始" : "高价值仲裁即将结束";
                    message=$"{row.Tier} 级　·　{until.ToLocalTime():HH:mm} {(starting?"开始":"结束")}";
                }
                string key=row.Key+title;
                active.Add(key);
                if (row.NoticeDue(_settings, now) && _taskNotified.Add(key))
                    QueueNotice(() => _worldState.Recommended.Any(section => section.Rows.Any(current =>
                        current.Key == row.Key && current.NoticeDue(_settings, DateTime.UtcNow))), until,()=>_toast.ShowResult(title,row.Title+"\n"+message,880,70,accentHex:"#E5B85C"));
            }
            _taskNotified.IntersectWith(active);
        }
        while (!_toast.IsVisible && _notices.TryDequeue(out var notice))
            if (now < notice.Until && notice.Enabled())
            {
                notice.Show();
                NotificationSound.Play(_settings.NotificationVolume);
            }
    }

    private static Color TrayColor(string key)
    {
        var color = ((System.Windows.Media.SolidColorBrush)Current.FindResource(key)).Color;
        return Color.FromArgb(color.A, color.R, color.G, color.B);
    }

    // WinForms 菜单和勾选栏必须使用同一不透明底色，不能继承 WPF 卡片透明度。
    private static Color TrayBackground => Color.FromArgb(255, TrayColor("BgCard"));

    private sealed class TrayColors : Forms.ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => TrayBackground;
        public override Color ImageMarginGradientBegin => ToolStripDropDownBackground;
        public override Color ImageMarginGradientMiddle => ToolStripDropDownBackground;
        public override Color ImageMarginGradientEnd => ToolStripDropDownBackground;
        public override Color MenuItemSelected => TrayColor("AccentSoft");
        public override Color MenuItemBorder => TrayColor("AccentBorder");
        public override Color MenuBorder => TrayColor("BorderStrong");
        public override Color SeparatorDark => TrayColor("BorderSubtle");
        public override Color SeparatorLight => ToolStripDropDownBackground;
        public override Color CheckBackground => MenuItemSelected;
    }

    private sealed class TrayRenderer() : Forms.ToolStripProfessionalRenderer(new TrayColors())
    {
        private static int VisibleWidth(Forms.ToolStrip? strip, Forms.ToolStripItem item) =>
            strip == null ? item.Width : Math.Min(item.Width, Math.Max(0, strip.ClientRectangle.Width - item.Bounds.X));

        protected override void OnRenderMenuItemBackground(Forms.ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected || !e.Item.Enabled) return;
            int width = VisibleWidth(e.ToolStrip, e.Item);
            if (width <= 20) return;
            var bounds = new Rectangle(6, 2, width - 12, e.Item.Height - 4);
            using var fill = new SolidBrush(ColorTable.MenuItemSelected);
            using var path = new System.Drawing.Drawing2D.GraphicsPath();
            path.AddArc(bounds.Left, bounds.Top, 10, 10, 180, 90);
            path.AddArc(bounds.Right - 10, bounds.Top, 10, 10, 270, 90);
            path.AddArc(bounds.Right - 10, bounds.Bottom - 10, 10, 10, 0, 90);
            path.AddArc(bounds.Left, bounds.Bottom - 10, 10, 10, 90, 90);
            path.CloseFigure();
            var smoothing = e.Graphics.SmoothingMode;
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            e.Graphics.FillPath(fill, path);
            e.Graphics.SmoothingMode = smoothing;
        }

        protected override void OnRenderItemCheck(Forms.ToolStripItemImageRenderEventArgs e)
        {
            int size = Math.Min(14, Math.Max(10, e.ImageRectangle.Width));
            int left = Math.Max(10, e.ImageRectangle.Left + (e.ImageRectangle.Width - size) / 2 + 2);
            var box = new Rectangle(left, (e.Item.Height - size) / 2, size, size);
            using var pen = new Pen(TrayColor("AccentPrimary"), Math.Max(1.8f, size / 7.5f))
            {
                StartCap = System.Drawing.Drawing2D.LineCap.Round,
                EndCap = System.Drawing.Drawing2D.LineCap.Round,
                LineJoin = System.Drawing.Drawing2D.LineJoin.Round
            };
            var smoothing = e.Graphics.SmoothingMode;
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            e.Graphics.DrawLines(pen, new PointF[]
            {
                new(box.Left + box.Width * .14f, box.Top + box.Height * .52f),
                new(box.Left + box.Width * .42f, box.Top + box.Height * .78f),
                new(box.Left + box.Width * .88f, box.Top + box.Height * .22f)
            });
            e.Graphics.SmoothingMode = smoothing;
        }

        protected override void OnRenderSeparator(Forms.ToolStripSeparatorRenderEventArgs e)
        {
            int width = VisibleWidth(e.ToolStrip, e.Item);
            int y = e.Item.Height / 2;
            using var pen = new Pen(ColorTable.SeparatorDark);
            e.Graphics.DrawLine(pen, 10, y, Math.Max(10, width - 10), y);
        }

        protected override void OnRenderItemText(Forms.ToolStripItemTextRenderEventArgs e)
        {
            var rect = e.TextRectangle;
            int width = VisibleWidth(e.ToolStrip, e.Item);
            e.TextRectangle = new Rectangle(rect.X, 0, Math.Max(10, width - rect.X - 10), e.Item.Height);
            e.TextFormat = (e.TextFormat & ~Forms.TextFormatFlags.Bottom & ~Forms.TextFormatFlags.Top)
                | Forms.TextFormatFlags.VerticalCenter | Forms.TextFormatFlags.SingleLine;
            e.TextColor = TrayColor(!e.Item.Enabled ? "TextMuted" : e.Item.Selected ? "AccentPrimary" : "TextPrimary");
            base.OnRenderItemText(e);
        }
    }

    private void SetupTrayIcon()
    {
        using var stream = GetResourceStream(new Uri("pack://application:,,,/WfToolbox;component/Assets/WT.ico")).Stream;
        using var icon = new System.Drawing.Icon(stream);
        var menu = new Forms.ContextMenuStrip
        {
            Renderer = new TrayRenderer { RoundedEdges = false },
            ShowImageMargin = false,
            ShowCheckMargin = true,
            Padding = new Forms.Padding(2, 5, 2, 5)
        };
        var startup = new Forms.ToolStripMenuItem("开机启动");
        startup.Click += (_,_) =>
        {
            try
            {
                LoginStartup.SetEnabled(!startup.Checked);
            }
            catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or System.Security.SecurityException)
            { WfToolbox.App.Views.AppDialog.Show("开机启动设置未保存："+ex.Message,"WfToolbox"); }
        };
        menu.Opening += (_,_) =>
        {
            menu.BackColor = TrayBackground;
            menu.ForeColor = TrayColor("TextPrimary");
            try { startup.Checked=LoginStartup.IsEnabled(); startup.Enabled=true; }
            catch (Exception ex) when (ex is COMException or UnauthorizedAccessException)
            { startup.Enabled=false; startup.ToolTipText=ex.Message; }
        };
        menu.Items.Add("打开主控制面板", null, (_, _) => Dispatcher.Invoke(ToggleMainWindow));
        menu.Items.Add("查物品掉落出处", null, (_, _) => Dispatcher.Invoke(() => _quickDropWindow.TogglePopup()));
        menu.Items.Add("框选物品或紫卡", null, (_, _) => Dispatcher.Invoke(() => _ = TriggerScreenOcrAsync()));
        menu.Items.Add("显示/隐藏顶部迷你悬浮条", null, (_, _) => Dispatcher.Invoke(() =>
        {
            _mainWindow.SetMiniBarEnabled(!_settings.MiniBarEnabled);
        }));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(startup);
        menu.Items.Add("退出 WfToolbox", null, (_, _) => Dispatcher.Invoke(ExitApplication));

        foreach (Forms.ToolStripMenuItem item in menu.Items.OfType<Forms.ToolStripMenuItem>())
            item.Padding = new Forms.Padding(4, 6, 12, 6);

        _trayIcon = new Forms.NotifyIcon
        {
            Icon = (System.Drawing.Icon)icon.Clone(),
            Text = $"WfToolbox {AppPaths.AppVersion} · 星际战甲工具箱",
            ContextMenuStrip = menu,
            Visible = true
        };
        _trayIcon.DoubleClick += (_, _) => Dispatcher.Invoke(ToggleMainWindow);
    }

    internal void ExitApplication()
    {
        _mainWindow.StopInventoryQuotes();
        _mainWindow.OrderManager.StopWatches();
        _mainWindow.OrderManager.StopPresence();
        try
        {
            if (_miniBar != null)
            {
                var h = new WindowInteropHelper(_miniBar).Handle;
                if (h != IntPtr.Zero)
                {
                    foreach (var shortcut in _registeredKeys.Keys) UnregisterHotKey(h,(int)shortcut);
                }
            }
        }
        catch { }

        _miniBarTimer?.Stop();
        if (_trayIcon != null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
        }
        _quoteGrid?.Close();
        _inventory?.Dispose();
        _worldState?.Dispose();
        _nemesisShopCollector?.Dispose();
        _logWatcher?.Dispose();
        AppPaths.SaveSettings(_settings);
        Shutdown();
    }
}

using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using WfToolbox.App.Models;
using WfToolbox.App.Services;
using Brush = System.Windows.Media.Brush;
using MediaColor = System.Windows.Media.Color;

namespace WfToolbox.App.Views;

public class SelectableTagVm
{
    public bool Selected { get; init; }
    public string Key { get; set; } = "";
    public bool IsEnabled { get; set; } = true;
    public string? Hint { get; set; }
    public string Label { get; set; } = "";
    public Brush BgBrush { get; set; } = System.Windows.Media.Brushes.Transparent;
    public Brush BdBrush { get; set; } = System.Windows.Media.Brushes.Gray;
    public Brush FgBrush { get; set; } = System.Windows.Media.Brushes.White;
}

public sealed class WorldCycleRow(CycleStatusItem cycle, AppSettings settings, Action onPinsChanged) : INotifyPropertyChanged
{
    public CycleStatusItem Cycle { get; private set; } = cycle;
    public string Zone => Cycle.Zone;
    public string Accent => ThemeManager.IsLightTheme
        ? Zone switch
        {
            "夜灵平野" => "#B47B12", "奥布山谷" => "#0284C7",
            "魔胎之境" => "#C2410C", _ => "#7C3AED"
        }
        : Zone switch
        {
            "夜灵平野" => "#E8C067", "奥布山谷" => "#38BDF8",
            "魔胎之境" => "#E79D87", _ => "#BDA4EB"
        };
    public event PropertyChangedEventHandler? PropertyChanged;

    public void NotifyThemeChanged() => PropertyChanged?.Invoke(this, new(nameof(Accent)));

    public bool IsPinned
    {
        get => settings.MiniBarWorlds.Contains(Zone);
        set
        {
            if (value == IsPinned) return;
            if (value) settings.MiniBarWorlds.Add(Zone);
            else settings.MiniBarWorlds.Remove(Zone);
            AppPaths.SaveSettings(settings);
            PropertyChanged?.Invoke(this, new(nameof(IsPinned)));
            onPinsChanged();
        }
    }

    public void Refresh(CycleStatusItem current)
    {
        Cycle = current;
        PropertyChanged?.Invoke(this, new(nameof(Cycle)));
    }
}

public partial class MainWindow : Window
{
    private static readonly string[] AllModes = { "普通", "钢铁", "风暴" };
    private static readonly string[] AllTiers = { "古纪", "前纪", "中纪", "后纪", "安魂", "全能" };

    private readonly AppSettings _settings;
    private readonly WarframeCatalog _catalog;
    private readonly EeLogWatcherService _logWatcher;
    private readonly WarframeDetector _detector;
    private readonly WorldStateService _worldState;
    private readonly MarketService _market;
    private readonly RelicOverlayService _relicOverlay;
    private readonly RivenOverlayService _rivenOverlay;
    private readonly DropCodexService _dropCodex;
    private readonly RivenAnalyzerService _riven;
    private readonly AccountMasteryService _mastery;
    private readonly LocalInventoryService _inventory;
    private readonly WfmPriceSnapshotService _priceSnapshot;
    private readonly CraftingPlannerService _craftingPlanner;
    private readonly ItemVisualService _visuals;
    private readonly WhisperAlertService _whisperAlert;
    private readonly OverlayToastWindow _toast;
    private readonly Action _triggerScreenOcr;
    private readonly Func<bool> _rebindHotkeys;

    private readonly DispatcherTimer _uiTickTimer;
    private readonly DispatcherTimer _loopReminderTimer;
    private DateTime _loopNextDueUtc;
    private bool _loopRunning;
    private readonly Dictionary<string, WorldCycleRow> _cycleRows;
    public const double SideDuviriMoodRowHeight = 20;
    public TranslateTransform SideDuviriMoodScroll { get; } = new();

    public event Action? WorldPinsChanged;
    private bool _suppressSettingEvents = true;

    public MainWindow(
        AppSettings settings,
        WarframeCatalog catalog,
        EeLogWatcherService logWatcher,
        WarframeDetector detector,
        WorldStateService worldState,
        MarketService market,
        RelicOverlayService relicOverlay,
        RivenOverlayService rivenOverlay,
        DropCodexService dropCodex,
        RivenAnalyzerService riven,
        AccountMasteryService mastery,
        LocalInventoryService inventory,
        ItemVisualService visuals,
        WhisperAlertService whisperAlert,
        OverlayToastWindow toast,
        Action triggerScreenOcr,
        Func<bool> rebindHotkeys)
    {
        InitializeComponent();
        SmoothScrollBehavior.Install();
        InitNavigationHistory();
        PreviewKeyDown += (_, e) =>
        {
            if (Page2.IsVisible && e.Key == Key.W && Keyboard.Modifiers == ModifierKeys.Control)
            {
                e.Handled = true;
                OpenCodexWiki();
            }
            if (Page4.IsVisible && e.Key == Key.V && Keyboard.Modifiers == ModifierKeys.Control) e.Handled = PasteRiven();
            if (Page9.IsVisible && e.Key == Key.V && Keyboard.Modifiers == ModifierKeys.Control)
                Page9.HandlePasteKey(e);
        };
        _settings = settings;
        _catalog = catalog;
        _logWatcher = logWatcher;
        _detector = detector;
        _worldState = worldState;
        _market = market;
        OrderManager.InitializeMarket(market, visuals);
        Page3.IsVisibleChanged += (_, _) => ApplyPendingScreenMarketQuote();
        SidePanelMarket.IsVisibleChanged += (_, _) => ApplyPendingScreenSidebarQuote();
        OrderManager.SessionUpdated += RefreshMarketAccountUi;
        RefreshMarketAccountUi();
        _relicOverlay = relicOverlay;
        _rivenOverlay = rivenOverlay;
        _dropCodex = dropCodex;
        _riven = riven;
        _mastery = mastery;
        _inventory = inventory;
        TradeSyncSwitch.IsChecked = settings.SyncMarketTrades;
        logWatcher.TradeConfirmed += (trade, player) => Dispatcher.InvokeAsync(() =>
            OrderManager.SyncDojoAsync(trade, player, settings, logWatcher, inventory, message =>
            {
                TradeSyncStatus.Text = message;
                ShowQuickPostFeedback(message, isError: !message.Contains("WFM 已登记"));
            }));
        inventory.TradeStockChanged += stock => Dispatcher.InvokeAsync(() =>
            OrderManager.SyncTradeAsync(stock, settings, logWatcher, message => TradeSyncStatus.Text = message));
        _priceSnapshot = new WfmPriceSnapshotService(market);
        _craftingPlanner = new CraftingPlannerService(inventory, mastery, market);
        Page9.InitializeInventory(inventory, market, dropCodex, OpenRelicSellers, (goal, owner) => Page15.EditGoal(goal, owner), visuals);
        Closed += (_, _) =>
        {
            _priceSnapshot.SaveToDisk();
            Page9.CloseOverlay();
        };
        _visuals = visuals;
        Page15.Initialize(
            settings, mastery, inventory, market, _priceSnapshot, _craftingPlanner, visuals,
            JumpToDropCodex,
            JumpToMyRelics,
            (item, qty) => _ = OpenItemInRightMarketDrawerAsync(item, qty, null),
            ToggleMasteryFavorite, dropCodex);
        Page15.CollectionChanged += InvalidateInventoryPage;
        _priceSnapshot.Updated += () => Dispatcher.InvokeAsync(() =>
        {
            if (_activeMasteryMode == "按白金" && Page0.IsVisible)
                RefreshMasteryUi();
            Page15.MarkDirty();
            if (Page15.IsVisible)
                Page15.RefreshIfDirty();
        });
        DropArticle.AttachServices(market, inventory, visuals, item => _ = OpenItemInRightMarketDrawerAsync(item, 1, null));
        DropArticle.LinkOpened += () =>
        {
            DropCodexCandidatesBox.Visibility = Visibility.Collapsed;
            if (DropArticle.Current is { } linked)
            {
                RecordWikiArticleTransition(linked.NameZh);
                RecordCodexHistory(linked.NameZh);
            }
        };
        _dropCodex.Ready += () => Dispatcher.InvokeAsync(() =>
        {
            UpdateCodexHeaderSummary();
            if (Page2.IsVisible) RefreshDropCodexSearch();
            if (RelicSourcePanel.IsVisible) RefreshRelicsList();
        });
        InitCodexToolbar();
        _whisperAlert = whisperAlert;
        _toast = toast;
        _triggerScreenOcr = triggerScreenOcr;
        _rebindHotkeys = rebindHotkeys;

        _cycleRows = worldState.Cycles.ToDictionary(c => c.Zone,
            c => new WorldCycleRow(c, settings, () => WorldPinsChanged?.Invoke()));
        BottomCyclesControl.ItemsSource = SideCyclesControl.ItemsSource = WorldPinOptions.ItemsSource = _cycleRows.Values;
        SideCyclesControl.IsVisibleChanged += (_, _) =>
        {
            DuviriMoodRotation.SetActive(SideDuviriMoodScroll, SideDuviriMoodRowHeight, SideCyclesControl.IsVisible);
            RefreshWorldSidebar(DateTime.UtcNow);
        };
        InitControlsFromSettings();
        InitializeOcrStatusIndicator();
        SwitchRightDrawerTab(_settings.RightDrawerTab);
        InitializeInventoryAndAlerts();
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible) return;
            QueueInventoryPageRefresh();
            OnSecondTick();
        };
        _ = LoadInventoryQuotesAsync();

        _detector.StateChanged += () => Dispatcher.InvokeAsync(RefreshWarframeStatusUi);
        if (_logWatcher.TaskJournal is { } journal) journal.Changed += () => Dispatcher.InvokeAsync(() =>
        {
            InvalidateTaskPages();
            RefreshWorldSidebar(DateTime.UtcNow);
        });
        _worldState.Updated += () => Dispatcher.InvokeAsync(RefreshWorldUi);
        _mastery.Updated += () => Dispatcher.InvokeAsync(() =>
        {
            InvalidateMasteryPage();
            RefreshStandingViews();
            Page15.MarkDirty();
            if (Page15.IsVisible) Page15.RefreshIfDirty();
        });
        _logWatcher.Coda.Changed += change => Dispatcher.InvokeAsync(() => GetLichView().ApplyCoda(change));
        _logWatcher.Coda.EquipmentChanged += () => Dispatcher.InvokeAsync(() =>
            (LichPage.Content as LichView)?.UpdateBoosts(_logWatcher.Coda));
        _logWatcher.Duels.Changed += ev => Dispatcher.InvokeAsync(() => GetLichView().ApplyDuel(ev));
        _logWatcher.LichScreenOpened += mode => Dispatcher.InvokeAsync(() => GetLichView().OpenFromGame(mode));
        _logWatcher.LichScreenClosed += () => Dispatcher.InvokeAsync(() => (LichPage.Content as LichView)?.CloseFromGame());
        _logWatcher.AntivirusChanged += () => Dispatcher.InvokeAsync(() =>
            (LichPage.Content as LichView)?.UpdateAntivirus(_logWatcher.EquippedAntivirus));
        _logWatcher.Thralls.RegionChanged += region => Dispatcher.InvokeAsync(() =>
            (LichPage.Content as LichView)?.UpdateLichRegion(region));
        _logWatcher.RequiemsChanged += () => Dispatcher.InvokeAsync(() =>
            (LichPage.Content as LichView)?.UpdateRequiems(_logWatcher.EquippedRequiems));
        _logWatcher.LichIntro += mode => Dispatcher.InvokeAsync(() =>
        {
            var view = GetLichView();
            if (mode == 0) view.SetKuvaWeapon(_logWatcher.Hunt.CreatedWeapon, _logWatcher.Hunt.CreatedElement);
            view.OfferDecryption(mode);
        });
        _logWatcher.Hunt.Changed += ev => Dispatcher.InvokeAsync(() => GetLichView().OnHunt(ev, _logWatcher.LastConfirmedWarframe?.NameEn));
        _inventory.Updated += () => Dispatcher.InvokeAsync(() =>
        {
            (LichPage.Content as LichView)?.RefreshInventory();
            if (NemesisShopPage.Content is NemesisShopView shopView)
            {
                shopView.MarkDirty();
                if (NemesisShopPage.IsVisible) shopView.RefreshBoardIfNeeded();
            }
            InvalidateTaskPages(); // 库存仍提供卡尔每周任务进度。
            RefreshStandingViews();
            Page15.MarkDirty();
            if (Page15.IsVisible) Page15.RefreshIfDirty();
            if (Page2.IsVisible && DropArticle.Current is { } cur)
                DropArticle.ShowEntry(cur, _dropCodex);
        });

        _uiTickTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _uiTickTimer.Tick += (_, _) => OnSecondTick();
        _uiTickTimer.Start();

        _loopReminderTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _loopReminderTimer.Tick += (_, _) => CheckLoopTimer();

        RefreshWarframeStatusUi();
        RefreshFissureTagButtons();
        RefreshBountyTagButtons();
        RefreshWorldUi();
        UpdateCodexHeaderSummary();
    }

    private void InitControlsFromSettings()
    {
        _suppressSettingEvents = true;
        InitializeMainWindowScale();
        MiniBarForeground.IsChecked = _settings.MiniBarForegroundOnly;
        MiniBarSwitch.IsChecked = _settings.MiniBarEnabled;
        ChkShowSponsorBtn.IsChecked = !_settings.HideSponsorButton;
        BtnSponsor.Visibility = _settings.HideSponsorButton ? Visibility.Collapsed : Visibility.Visible;
        ChkRelicAutoOverlay.IsChecked = _settings.EnableRelicAutoOverlay;
        RivenScaleSlider.Value = Math.Clamp(_settings.RivenOverlayScalePercent, 60, 150);
        ChkRivenAutoOverlay.IsChecked = _settings.RivenScanMode;
        ChkRivenMode.IsChecked = _settings.RivenScanMode;

        LoopMinutesInput.Text = _settings.LoopReminderMinutes.ToString();

        MasteryCategoryCombo.ItemsSource = new[] { "全部", "战甲", "主武器", "副武器", "近战武器", "同伴与守护", "曲翼与机甲", "增幅器与滑板" };
        MasteryCategoryCombo.SelectedIndex = 0;

        GidInputBox.Text = string.IsNullOrWhiteSpace(_settings.PlayerAccountGid) ? _mastery.AccountGid : _settings.PlayerAccountGid;
        VersionBadgeText.Text = AppPaths.AppVersion;
        Title = $"WfToolbox {AppPaths.AppVersion} · 星际战甲工作台 (国际服简中)";
        StateChanged += (_, _) =>
        {
            bool maximized = WindowState == WindowState.Maximized;
            RootWindowGrid.Margin = maximized ? new Thickness(7) : new Thickness(0);
            BtnTitleMaximize.Content = maximized ? "\uE923" : "\uE922";
        };
        _suppressSettingEvents = false;
        NoticeOptions.DataContext = _settings;
        InitNavigationOrder();
        InitializeWorkspaceShell();
        SwitchToTab(12);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Win11BackdropHelper.ApplyMicaWindow(this, Win11BackdropHelper.DWMSBT_MAINWINDOW_MICA, isLight: ThemeManager.IsLightTheme);
    }

    private int _activeTabIndex = -1;

    private LichView GetLichView()
    {
        if (LichPage.Content is LichView existing) return existing;
        var view = new LichView { HuntSettings = _settings };
        view.BindInventory(_mastery.Catalog, _inventory);
        view.RestoreRequiemLog(_logWatcher);
        view.UpdateAntivirus(_logWatcher.EquippedAntivirus);
        view.UpdateBoosts(_logWatcher.Coda);
        LichPage.Content = view;
        return view;
    }

    internal void RefreshNemesisShopBoard()
    {
        if (NemesisShopPage.Content is not NemesisShopView view) return;
        view.MarkDirty();
        if (NemesisShopPage.IsVisible) view.RefreshBoardIfNeeded();
    }

    private NemesisShopView GetNemesisShopView()
    {
        if (NemesisShopPage.Content is NemesisShopView existing)
        {
            existing.RefreshBoardIfNeeded();
            return existing;
        }
        var view = new NemesisShopView();
        view.BindInventory(_mastery.Catalog, _inventory);
        NemesisShopPage.Content = view;
        return view;
    }

    public void SwitchToTab(int idx)
    {
        if (idx is 10 or 11) idx = 12;
        if (idx == _activeTabIndex) return;
        if (_activeTabIndex == 4) CloseRivenAuctions();
        if (idx == 4 && _statInputs.Count == 0) InitRivenEditor();
        if (_activeTabIndex >= 0 && !_isNavigatingHistory)
            PushBackHistory(CaptureCurrentNavEntry());

        UIElement?[] pages = { Page0, Page1, Page2, Page3, Page4, null, Page6, Page7, Page8, Page9, null, Page11, Page12, Page13, Page14, Page15, LichPage, NemesisShopPage };

        if (_activeTabIndex < 0)
        {
            for (int i = 0; i < pages.Length; i++)
            {
                if (pages[i] is { } p) p.Visibility = i == idx ? Visibility.Visible : Visibility.Collapsed;
            }
        }
        else
        {
            if (_activeTabIndex < pages.Length && pages[_activeTabIndex] is { } prevPage)
                prevPage.Visibility = Visibility.Collapsed;
            if (idx >= 0 && idx < pages.Length && pages[idx] is { } nextPage)
                nextPage.Visibility = Visibility.Visible;
        }
        _activeTabIndex = idx;
        SyncWorkspaceChrome(idx);

        MarketAccountButton.Visibility = OrderManager.Connected ? Visibility.Collapsed : Visibility.Visible;
        if (idx is 0 or 1 or 8 or 13) QueueInventoryPageRefresh();
        if (idx == 16) GetLichView();
        if (idx == 17) GetNemesisShopView();
        if (idx == 15) Page15.RefreshIfDirty();
        if (idx is 11 or 12 or 14) RefreshTaskPages();
        if (idx == 2 && !_codexPageInitialized)
        {
            _codexPageInitialized = true;
            RefreshDropCodexSearch();
        }
    }

    private void NavBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && int.TryParse(btn.Tag?.ToString(), out int idx))
            SwitchToTab(idx);
    }

    private void MinimizeToBar_Click(object sender, RoutedEventArgs e) => Hide();
    private void TitleMinimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void TitleMaximize_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void TitleClose_Click(object sender, RoutedEventArgs e) => Close();

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        e.Cancel = true;
        Hide();
    }

    public void RefreshWarframeStatusUi()
    {
        var wfName = _detector.CurrentWarframeLabel ?? "待识别";
        SideWarframeText.Text = $"当前战甲：{wfName}";
    }

    private void RivenScale_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressSettingEvents) return;
        _settings.RivenOverlayScalePercent = (int)Math.Round(e.NewValue);
        _rivenOverlay.RefreshScale();
        AppPaths.SaveSettings(_settings);
    }

    private void SettingChk_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressSettingEvents) return;
        _settings.EnableRelicAutoOverlay = ChkRelicAutoOverlay.IsChecked == true;
        _settings.EnableWhisperAlert = ChkWhisperAlert.IsChecked == true;
        _settings.WhisperTradeOcr = ChkWhisperTradeOcr.IsChecked == true;
        AppPaths.SaveSettings(_settings);
    }

    // ==================== PAGE 1: 市场查价与核桃助手 ====================
    private System.Drawing.Rectangle OverlayPreviewScreen
    {
        get
        {
            var game = RivenOverlayService.ReadGameRect(_overlayPreviewGameWindow);
            return game.IsEmpty
                ? System.Windows.Forms.Screen.FromHandle(new System.Windows.Interop.WindowInteropHelper(this).Handle).Bounds
                : game;
        }
    }

    private IntPtr _overlayPreviewGameWindow;
    private bool _overlayPreviewPrepared;

    private async void OverlayPreviewSettings_Loaded(object sender, RoutedEventArgs e)
    {
        var gameWindow = Task.Run(RivenOverlayService.FindGameWindow);
        if (!_overlayPreviewPrepared)
        {
            _overlayPreviewPrepared = true;
            _ = Dispatcher.InvokeAsync(() =>
            {
                _relicOverlay.PreparePreview();
                _rivenOverlay.PreparePreview();
            }, DispatcherPriority.Background);
        }
        _overlayPreviewGameWindow = await gameWindow;
    }

    private void PreviewRelicOverlay_Click(object sender, RoutedEventArgs e) =>
        _relicOverlay.ShowPreviewDemo(OverlayPreviewScreen);

    private void OpenLicenseBtn_Click(object sender, RoutedEventArgs e)
    {
        var noticePath = Path.Combine(AppPaths.WorkspaceRoot, "THIRD_PARTY_NOTICES.md");
        if (File.Exists(noticePath))
        {
            Process.Start(new ProcessStartInfo { FileName = noticePath, UseShellExecute = true });
        }
    }

    private void OpenMarketAccount_Click(object sender, RoutedEventArgs e)
    {
        if (OrderManager.Connected)
        {
            SwitchToTab(7);
            SettingsTabs.SelectedItem = AccountTab;
        }
        else _ = new MarketLoginWindow(OrderManager) { Owner = this }.ShowSecondary();
    }

    private void RefreshMarketAccountUi()
    {
        bool connected = OrderManager.Connected;
        LoginForm.Visibility = connected ? Visibility.Collapsed : Visibility.Visible;
        DisconnectButton.Visibility = connected ? Visibility.Visible : Visibility.Collapsed;
        MarketAccountCard.IsEnabled = OrderManager.IsEnabled;
        Identity.Text = connected
            ? (StreamerModeState.IsEnabled ? "Warframe Market · 已登录（直播隐藏）" : $"Warframe Market · {OrderManager.AccountName}")
            : "Warframe Market 账号";
        MarketAccountButton.Content = "登录市场账号";
        MarketAccountButton.Visibility = connected ? Visibility.Collapsed : Visibility.Visible;
        MarketStatus.Text = connected ? OrderManager.StatusMessage : "";
        AccountFeedback.Text = OrderManager.StatusMessage;
        UpdateQuickPostLoginButtonText();
    }

    private void TradeSync_Click(object sender, RoutedEventArgs e)
    {
        _settings.SyncMarketTrades = TradeSyncSwitch.IsChecked == true;
        OrderManager.ResetTradeSync();
        TradeSyncStatus.Text = _settings.SyncMarketTrades ? "等待游戏成交或库存同步。" : "";
        AppPaths.SaveSettings(_settings);
    }

    private void Disconnect_Click(object sender, RoutedEventArgs e) => OrderManager.Disconnect();

    private void MarketSearchInput_TextChanged(object sender, TextChangedEventArgs e) =>
        DelayFilter(MarketSearchInput, RefreshMarketCandidates);

    private void MarketSearchInput_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        MarketSearchBtn_Click(sender, e);
        e.Handled = true;
    }

    private void RefreshMarketCandidates()
    {
        var q = MarketSearchInput.Text.Trim();
        if (string.IsNullOrEmpty(q))
        {
            MarketCandidatesBox.Visibility = Visibility.Collapsed;
            return;
        }
        if (MarketWhisper.TryParse(q, _market, out _))
        {
            MarketSearchBtn_Click(this, new RoutedEventArgs());
            return;
        }
        var matches = _market.SearchItems(q, 24);
        MarketCandidatesBox.ItemsSource = matches;
        MarketCandidatesBox.Visibility = matches.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

    }

    private async void MarketSearchBtn_Click(object sender, RoutedEventArgs e)
    {
        StopFilter(MarketSearchInput);
        var query = MarketSearchInput.Text.Trim();
        if (MarketWhisper.TryParse(query, _market, out var message))
        {
            MarketCandidatesBox.Visibility = Visibility.Collapsed;
            if (message == null)
            {
                MarketPriceHeader.Text = "未能精确匹配私聊中的物品，请核对英文名称。";
                return;
            }
            var lookup = OpenItemInRightMarketDrawerAsync(message.Item, suggestedRank: message.Rank);
            SideQuoteTitleText.Text = message.Label + "  ·  " + message.Item.NameZh;
            await lookup;
            return;
        }
        if (_activeQuoteItem is { } current &&
            (query.Equals(current.NameZh, StringComparison.OrdinalIgnoreCase) || query.Equals(current.NameEn, StringComparison.OrdinalIgnoreCase)))
        {
            if (Environment.TickCount64 < _sideRefreshAfter)
            {
                ShowQuickPostFeedback("刷新间隔为 3 秒，请稍候。", isError: false);
                return;
            }
            int.TryParse(QuickOrderRankBox.Text, out int rank);
            await OpenItemInRightMarketDrawerAsync(current, suggestedRank: rank, refreshing: true);
            return;
        }
        var matches = _market.SearchItems(query, 24);
        MarketCandidatesBox.ItemsSource = matches;
        MarketCandidatesBox.Visibility = matches.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (matches.Count > 0)
            MarketCandidatesBox.SelectedIndex = 0;
    }

    private async void MarketCandidatesBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (MarketCandidatesBox.SelectedItem is not MarketItemEntry item) return;
        await OpenItemInRightMarketDrawerAsync(item, 1, null);
    }

    private async void MarketOrdersBox_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (MarketOrdersBox.Tag is List<MarketSellOrder> orders &&
            MarketOrdersBox.SelectedIndex >= 0 && MarketOrdersBox.SelectedIndex < orders.Count)
        {
            var cmd = orders[MarketOrdersBox.SelectedIndex].WhisperCommand;
            MarketPriceHeader.Text = !await WhisperClipboard.CopyAsync(cmd) ? WhisperClipboard.Busy : $"✅ 已复制私聊指令：{cmd}";
        }
    }

    internal AppSettings OrderWindowSettings => _settings;

    private async void TriggerScreenOcr_Click(object sender, RoutedEventArgs e)
    {
        var button = (System.Windows.Controls.Button)sender;
        button.IsEnabled = false;
        try
        {
            WhisperAlertService.BringWarframeToForeground();
            for (int i = 0; i < 20 && !WhisperAlertService.IsWarframeInForeground(); i++)
                await Task.Delay(50);
            if (WhisperAlertService.IsWarframeInForeground())
            {
                await Task.Delay(160);
                if (WhisperAlertService.IsWarframeInForeground()) _triggerScreenOcr();
            }
            else MarketPriceHeader.Text = "未能切回游戏，请在游戏内按框选快捷键。";
        }
        finally { button.IsEnabled = true; }
    }

    // ==================== 世界状态与标签式裂隙盯盘 ====================
    private static SelectableTagVm BuildTagVm(string key, bool selected, MediaColor activeColor, string? label = null)
    {
        var app = System.Windows.Application.Current;
        Brush bg = selected
            ? (app?.TryFindResource("AccentPrimary") as Brush ?? new SolidColorBrush(activeColor))
            : (app?.TryFindResource("PillSurface") as Brush ?? new SolidColorBrush(MediaColor.FromArgb(18, 255, 255, 255)));
        Brush bd = selected
            ? (app?.TryFindResource("AccentPrimary") as Brush ?? new SolidColorBrush(activeColor))
            : (app?.TryFindResource("BorderSubtle") as Brush ?? new SolidColorBrush(MediaColor.FromArgb(32, 255, 255, 255)));
        Brush fg = selected
            ? (app?.TryFindResource("AccentForeground") as Brush ?? new SolidColorBrush(MediaColor.FromRgb(7, 19, 32)))
            : (app?.TryFindResource("TextSecondary") as Brush ?? new SolidColorBrush(MediaColor.FromRgb(203, 213, 225)));
        return new SelectableTagVm
        {
            Key = key,
            Label = label ?? key,
            Selected = selected,
            BgBrush = bg,
            BdBrush = bd,
            FgBrush = fg
        };
    }

    private void RefreshFissureTagButtons()
    {
        var fw = _settings.FissureWatch;
        var win11Cyan = MediaColor.FromRgb(96, 205, 255);
        foreach (var button in QuickTiers.Children.OfType<System.Windows.Controls.Button>().Concat(QuickMissions.Children.OfType<System.Windows.Controls.Button>()))
        {
            if (button.Tag is not string key) continue;
            bool active = fw.WatchedTiers.Contains(key) || WorldStateService.WatchesFissureMission(fw, key);
            button.Style = (Style)FindResource(active ? "SegPillActiveBtn" : "SegPillBtn");
        }
        ModeTagsPanel.ItemsSource = AllModes.Select(m => BuildTagVm(m, fw.WatchedModes.Contains(m), win11Cyan)).ToList();
        TierTagsPanel.ItemsSource = AllTiers.Select(t => BuildTagVm(t, fw.WatchedTiers.Contains(t), win11Cyan)).ToList();
        MissionTagsPanel.ItemsSource = _worldState.FissureMissionOptions(fw).Select(c => BuildTagVm(c, WorldStateService.WatchesFissureMission(fw, c), win11Cyan)).ToList();
        if (_worldSubTab == "fissures") RefreshWorldWatchRows();
    }

    private void RefreshBountyTagButtons()
    {
        var watch = _settings.BountyWatch;
        var color = MediaColor.FromRgb(96, 205, 255);
        BountyTypeTags.ItemsSource = WorldStateService.BountyMissionTypes
            .Select(type => BuildTagVm(type, watch.MissionTypes.Contains(type), color)).ToList();
        BountyRegionTags.ItemsSource = WorldStateService.BountyRegions
            .Select(region =>
            {
                bool selected = watch.Regions.Contains(region.Key);
                bool supported = WorldStateService.CanSelectBountyRegion(region.Key, watch);
                var tag = BuildTagVm(region.Key, selected, color, region.Value);
                tag.IsEnabled = selected || supported;
                if (!supported) tag.Hint = selected ? "当前任务不适用，点击取消选择" : "此地图没有所选任务";
                return tag;
            }).ToList();
        BountyTierTags.ItemsSource = WorldStateService.BountyTiers.Select(tier =>
        {
            bool selected = watch.Tiers.Contains(tier.Key);
            bool supported = WorldStateService.CanSelectBountyTier(tier.Key, watch);
            var tag = BuildTagVm(tier.Key, selected, color, tier.Value);
            tag.IsEnabled = selected || supported;
            if (!supported) tag.Hint = "所选地图和任务类型没有这个档位";
            return tag;
        }).ToList();
        RefreshBountyWatchStatus();
        if (_worldSubTab == "bounties") RefreshWorldWatchRows();
    }

    private void RefreshBountyWatchStatus()
    {
        var watch = _settings.BountyWatch;
        if (watch.MissionTypes.Count == 0 || watch.Regions.Count == 0 || watch.Tiers.Count == 0)
        {
            BountyWatchStatus.Visibility = Visibility.Collapsed;
            return;
        }

        var unsupported = new List<string>();
        var validMaps = new HashSet<string>();
        foreach (var region in WorldStateService.BountyRegions.Where(row => watch.Regions.Contains(row.Key)))
        foreach (var tier in WorldStateService.BountyTiers.Where(row => watch.Tiers.Contains(row.Key)))
        {
            if (watch.MissionTypes.Any(type => WorldStateService.BountyCanOccur(region.Key, tier.Key, type)))
                validMaps.Add(region.Key);
            else
                unsupported.Add($"{region.Value} · {tier.Value}");
        }

        var now = DateTime.UtcNow;
        int active = _worldState.Bounties.Count(job => job.ExpiryUtc > now && WorldStateService.MatchesBountyWatch(job, watch));
        BountyWatchStatus.Text = validMaps.Count == 0 ? "当前选择没有有效的赏金组合。" :
            active > 0 ? $"当前轮换命中 {active} 项。" :
            _worldState.LastUpdated == default && _worldState.Bounties.Count == 0 ? "等待赏金轮换数据。" :
            "关注已生效，当前轮换暂无符合条件的赏金。";
        var missingMaps = validMaps.Where(map => !_worldState.Bounties.Any(job => job.RegionKey == map &&
            job.ExpiryUtc > now && job.MissionTypeZh.Length > 0)).Select(map => WorldStateService.BountyRegions[map]).ToArray();
        if (missingMaps.Length > 0)
        {
            if (active == 0 && missingMaps.Length == validMaps.Count) BountyWatchStatus.Text = "";
            else BountyWatchStatus.Text += "\n";
            BountyWatchStatus.Text += $"{string.Join("、", missingMaps)} 暂无轮换数据，暂时无法提醒。";
        }
        if (unsupported.Count > 0)
        {
            string sample = string.Join("；", unsupported.Take(3));
            if (unsupported.Count > 3) sample += $" 等 {unsupported.Count} 项";
            BountyWatchStatus.Text += "\n已跳过不支持的组合　" + sample;
        }
        BountyWatchStatus.Foreground = (Brush)FindResource(unsupported.Count > 0 || missingMaps.Length > 0 ? "AccentGold" : "TextSecondary");
        BountyWatchStatus.Visibility = Visibility.Visible;
    }

    private void BountyTag_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { Tag: string key, CommandParameter: string category }) return;
        var watch = _settings.BountyWatch;
        var choices = category switch
        {
            "type" => watch.MissionTypes,
            "region" => watch.Regions,
            "tier" => watch.Tiers,
            _ => null
        };
        if (choices == null) return;
        ToggleListItem(choices, key);
        AppPaths.SaveSettings(_settings);
        RefreshBountyTagButtons();
        _worldState.ReapplyFilterLocally();
    }

    private static void ToggleListItem(List<string> list, string item)
    {
        if (list.Contains(item))
            list.Remove(item);
        else
            list.Add(item);
    }

    private void ModeTag_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button btn || btn.Tag is not string key) return;
        ToggleListItem(_settings.FissureWatch.WatchedModes, key);
        AppPaths.SaveSettings(_settings);
        RefreshFissureTagButtons();
        _worldState.ReapplyFilterLocally();
    }

    private void TierTag_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button btn || btn.Tag is not string key) return;
        ToggleListItem(_settings.FissureWatch.WatchedTiers, key);
        AppPaths.SaveSettings(_settings);
        RefreshFissureTagButtons();
        _worldState.ReapplyFilterLocally();
    }

    private void MissionTag_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button btn || btn.Tag is not string key) return;
        WorldStateService.ToggleFissureMission(_settings.FissureWatch, key);
        AppPaths.SaveSettings(_settings);
        RefreshFissureTagButtons();
        _worldState.ReapplyFilterLocally();
    }

    public void SetMiniBarEnabled(bool enabled) => MiniBarSwitch.IsChecked = enabled;

    private void MiniBarSwitch_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressSettingEvents) return;
        _settings.MiniBarForegroundOnly = MiniBarForeground.IsChecked == true;
        _settings.MiniBarEnabled = MiniBarSwitch.IsChecked == true;
        AppPaths.SaveSettings(_settings);
        WorldPinsChanged?.Invoke();
    }

    private void ShowSponsorBtn_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressSettingEvents) return;
        _settings.HideSponsorButton = ChkShowSponsorBtn.IsChecked != true;
        BtnSponsor.Visibility = _settings.HideSponsorButton ? Visibility.Collapsed : Visibility.Visible;
        AppPaths.SaveSettings(_settings);
    }

    private void OpenSponsor_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new SponsorWindow(() =>
        {
            _suppressSettingEvents = true;
            _settings.HideSponsorButton = true;
            ChkShowSponsorBtn.IsChecked = false;
            BtnSponsor.Visibility = Visibility.Collapsed;
            _suppressSettingEvents = false;
            AppPaths.SaveSettings(_settings);
        })
        {
            Owner = this
        };
        _ = dlg.ShowSecondary();
    }

    private DateTime _nextAccountRefresh;
    private void OnSecondTick()
    {
        var now=DateTime.UtcNow;
        _mastery.CheckAutoRefresh(now);
        if (now >= _standingResetAt)
        {
            _standingResetAt = now.Date.AddDays(1);
            RefreshStandingViews();
        }
        TickInventoryQuotes();
        if (_lastInventoryRotation?.ExpiryUtc <= now) RefreshRelicRotationPages();
        if (!IsVisible) return;
        if ((now >= _icebindResetAt && (Page12.IsVisible || Page11.IsVisible)) ||
            (now >= _homeTasksRefreshAt && Page12.IsVisible) ||
            (now >= _exchangeResetAt && Page14.IsVisible)) InvalidateTaskPages();
        if (SidePanelTimers.IsVisible && now >= _worldSidebarRefreshAt) RefreshWorldSidebar(now);
        foreach (var clock in _taskClocks) UpdateTaskClock(clock,now);
        if (DateTime.UtcNow >= _nextAccountRefresh) { _nextAccountRefresh = DateTime.UtcNow.AddSeconds(30); UpdateSidebarAccountCard(); }
        UpdateTrader();
        if (Page8.IsVisible && _showResurgence) RefreshRotationClock();
        if (_worldState.Cycles.Count > 0) RefreshCycleRows();
        bool showAllFissures = FissuresListBox.IsVisible;
        if (showAllFissures || SidePanelTimers.IsVisible || SidePanelFissures.IsVisible)
        {
            foreach (var fissure in _worldState.Fissures)
                if (showAllFissures || fissure.IsWatchedHighlight) fissure.RefreshCountdown();
        }
    }

    private void RefreshCycleRows()
    {
        foreach (var cycle in _worldState.Cycles)
        {
            if (!_cycleRows.TryGetValue(cycle.Zone, out var row)) continue;
            if (ReferenceEquals(row.Cycle, cycle))
                cycle.RefreshCountdown();
            else
                row.Refresh(cycle);
        }
    }

    private void RefreshWorldUi()
    {
        RefreshCycleRows();
        RefreshBountyWatchStatus();
        ApplyWorldPageFilters();
        var watch = _settings.FissureWatch;
        if (!MissionTagsPanel.Items.Cast<SelectableTagVm>().Select(tag => tag.Key).SequenceEqual(_worldState.FissureMissionOptions(watch)))
            RefreshFissureTagButtons();
        bool hasSelection = WorldStateService.HasFissureWatchSelection(watch);
        var matches = _worldState.Fissures.Where(f => hasSelection && f.IsWatchedHighlight).ToList();
        SideFissuresListBox.ItemsSource = matches;
        SideFissuresEmpty.Text = matches.Count > 0 ? "" : !hasSelection ? "请选择难度和纪元" :
            _worldState.LastUpdated == default ? "等待世界状态更新" : "当前没有符合筛选的裂隙";
        RefreshWorldSidebar(DateTime.UtcNow);
        UpdateTrader();
        InvalidateTaskPages();
        RefreshRelicRotationPages();
        if (CircuitWatchTab.IsSelected) BuildCircuitChoices();
    }

    private void RefreshWorldBtn_Click(object sender, RoutedEventArgs e) => _ = _worldState.RefreshAsync();

    private void LoopMinutesInput_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressSettingEvents || !double.TryParse(LoopMinutesInput.Text, out var minutes)
            || !double.IsFinite(minutes) || minutes <= 0 || minutes >= (DateTime.MaxValue - DateTime.UtcNow).TotalMinutes
            || minutes == _settings.LoopReminderMinutes) return;
        _settings.LoopReminderMinutes = minutes;
        AppPaths.SaveSettings(_settings);
    }

    private void LoopMinutesInput_LostFocus(object sender, RoutedEventArgs e) =>
        LoopMinutesInput.Text = _settings.LoopReminderMinutes.ToString();

    private void ToggleLoopTimer_Click(object sender, RoutedEventArgs e)
    {
        if (_loopRunning)
        {
            _loopRunning = false;
            _loopReminderTimer.Stop();
            LoopTimerBtn.Content = SideLoopTimerBtn.Content = "启动循环提醒";
            return;
        }
        var mins = _settings.LoopReminderMinutes;
        _loopNextDueUtc = DateTime.UtcNow.AddMinutes(mins);
        _loopRunning = true;
        _loopReminderTimer.Start();
        LoopTimerBtn.Content = SideLoopTimerBtn.Content = "停止计时";
    }

    private void CheckLoopTimer()
    {
        if (!_loopRunning) return;
        var rem = _loopNextDueUtc - DateTime.UtcNow;
        if (rem <= TimeSpan.Zero)
        {
            var mins = _settings.LoopReminderMinutes;
            _loopNextDueUtc = DateTime.UtcNow.AddMinutes(mins);
            NotificationSound.Play(_settings.NotificationVolume);
            _toast.ShowResult("⏱ 刷图循环提醒", $"设定的 {mins} 分钟刷图提醒时间已到！已自动开始下一轮计时。", 960, 80, null, "#E5B85C", 7);
        }
        else
        {
            LoopTimerBtn.Content = SideLoopTimerBtn.Content = $"剩余 {(int)rem.TotalMinutes}:{rem.Seconds:D2}";
        }
    }

    // ==================== PAGE 2: 百科与万物出处 ====================
    private readonly List<string> _recentCodexHistory = new();
    private bool _codexPageInitialized;

    private void InitCodexToolbar()
    {
        _recentCodexHistory.Clear();
        if (_settings.CodexSearchHistory is { Count: > 0 })
        {
            foreach (var kw in _settings.CodexSearchHistory.Where(s => !string.IsNullOrWhiteSpace(s)).Take(10))
                _recentCodexHistory.Add(kw);
        }
        RebuildCodexHistoryPills();
    }

    private void UpdateCodexHeaderSummary()
    {
        if (CodexHeaderSummary == null) return;
        CodexHeaderSummary.Text = _dropCodex.IsLoaded
            ? $"离线收录 {_dropCodex.Entries.Count:N0} 项词条 · 点击蓝色波浪线可跨层溯源"
            : "后台预热离线掉落索引中…";
    }

    private void RecordCodexHistory(string keywordZh)
    {
        if (string.IsNullOrWhiteSpace(keywordZh)) return;
        var clean = keywordZh.Trim();
        _recentCodexHistory.RemoveAll(x => x.Equals(clean, StringComparison.OrdinalIgnoreCase));
        _recentCodexHistory.Insert(0, clean);
        if (_recentCodexHistory.Count > 10)
            _recentCodexHistory.RemoveRange(10, _recentCodexHistory.Count - 10);

        _settings.CodexSearchHistory = new List<string>(_recentCodexHistory);
        AppPaths.SaveSettings(_settings);
        RebuildCodexHistoryPills();
    }

    private void ClearCodexHistory_Click(object sender, RoutedEventArgs e)
    {
        _recentCodexHistory.Clear();
        _settings.CodexSearchHistory.Clear();
        AppPaths.SaveSettings(_settings);
        RebuildCodexHistoryPills();
    }

    private void RebuildCodexHistoryPills()
    {
        if (CodexHistoryPills == null || CodexHistoryBar == null) return;
        CodexHistoryPills.Children.Clear();
        if (_recentCodexHistory.Count == 0)
        {
            CodexHistoryBar.Visibility = Visibility.Collapsed;
            return;
        }

        CodexHistoryBar.Visibility = Visibility.Visible;
        var pillStyle = (Style)FindResource("PillBtn");
        foreach (var kw in _recentCodexHistory.Take(10))
        {
            var btn = new System.Windows.Controls.Button
            {
                Content = kw,
                Style = pillStyle,
                Padding = new Thickness(8, 2, 8, 2),
                Margin = new Thickness(0, 0, 5, 3)
            };
            btn.SetResourceReference(System.Windows.Controls.Control.FontSizeProperty, UiScaleManager.FontSizeBadgeKey);
            btn.Click += (_, _) =>
            {
                DropCodexInput.Text = kw;
                StopFilter(DropCodexInput);
                var exact = _dropCodex.FindExact(kw) ?? _dropCodex.Search(kw, 1).FirstOrDefault();
                if (exact != null)
                    CommitDropCandidate(exact);
                else
                    RefreshDropCodexSearch();
            };
            CodexHistoryPills.Children.Add(btn);
        }
    }

    internal void OpenScreenWiki(string query, DropCodexEntry? hit)
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Show();
        Activate();
        _codexPageInitialized = true;
        if (_activeTabIndex != 2) _currentWikiArticleName = null;
        SwitchToTab(2);
        DropCodexCandidatesBox.ItemsSource = null;
        DropCodexInput.Text = query;
        StopFilter(DropCodexInput);
        if (hit == null) RefreshDropCodexSearch();
        else CommitDropCandidate(hit, query);
    }

    public void JumpToDropCodex(string itemKeyword)
    {
        _codexPageInitialized = true;
        if (_activeTabIndex != 2)
            _currentWikiArticleName = null;
        SwitchToTab(2);
        DropCodexInput.Text = itemKeyword;
        StopFilter(DropCodexInput);
        var exact = _dropCodex.FindExact(itemKeyword) ?? _dropCodex.Search(itemKeyword, 1).FirstOrDefault();
        if (exact != null)
            CommitDropCandidate(exact);
        else
            RefreshDropCodexSearch();
    }

    private void RefreshDropCodexSearch()
    {
        if (_dropCodex == null || DropCodexCandidatesBox == null) return;
        UpdateCodexHeaderSummary();
        var q = DropCodexInput.Text.Trim();
        if (string.IsNullOrEmpty(q))
        {
            DropCodexCandidatesBox.ItemsSource = null;
            DropCodexCandidatesBox.Visibility = Visibility.Collapsed;
            if (DropArticle.Current == null)
                DropArticle.ShowMessage("在上方输入物品、战甲、武器、MOD、赋能、遗物或星图节点名称即可查询获取方式。");
            return;
        }

        if (!_dropCodex.IsLoaded)
        {
            DropArticle.ShowMessage("正在加载离线百科，完成后将自动查询。");
            return;
        }
        var hits = _dropCodex.Search(q, 24);
        DropCodexCandidatesBox.ItemsSource = hits;
        if (hits.Count > 0)
        {
            DropCodexCandidatesBox.SelectedIndex = 0;
            DropCodexCandidatesBox.Visibility = hits.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
            if (hits.Count == 1)
                RecordCodexHistory(hits[0].NameZh);
        }
        else
        {
            DropCodexCandidatesBox.Visibility = Visibility.Collapsed;
            DropArticle.ShowMessage($"本地暂无「{q}」的记录，可按 Ctrl+W 搜索灰机 Wiki。");
        }
    }

    private void DropCodexInput_TextChanged(object sender, TextChangedEventArgs e) => DelayFilter(DropCodexInput, RefreshDropCodexSearch);

    private void DropCodexInput_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape && DropCodexCandidatesBox.Visibility == Visibility.Visible)
        {
            DropCodexCandidatesBox.Visibility = Visibility.Collapsed;
            e.Handled = true;
            return;
        }

        if (e.Key is Key.Down or Key.Up or Key.Enter && StopFilter(DropCodexInput))
            RefreshDropCodexSearch();

        if (e.Key == Key.Down && DropCodexCandidatesBox.Items.Count > 0)
        {
            DropCodexCandidatesBox.Visibility = Visibility.Visible;
            DropCodexCandidatesBox.SelectedIndex = Math.Min(DropCodexCandidatesBox.Items.Count - 1, DropCodexCandidatesBox.SelectedIndex + 1);
            DropCodexCandidatesBox.ScrollIntoView(DropCodexCandidatesBox.SelectedItem);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Up && DropCodexCandidatesBox.Items.Count > 0)
        {
            DropCodexCandidatesBox.SelectedIndex = Math.Max(0, DropCodexCandidatesBox.SelectedIndex - 1);
            DropCodexCandidatesBox.ScrollIntoView(DropCodexCandidatesBox.SelectedItem);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Enter)
        {
            if (DropCodexCandidatesBox.SelectedItem is DropCodexEntry entry)
            {
                CommitDropCandidate(entry);
                e.Handled = true;
            }
            else if (!string.IsNullOrWhiteSpace(DropCodexInput.Text))
            {
                var top = _dropCodex.Search(DropCodexInput.Text, 1).FirstOrDefault();
                if (top != null)
                {
                    CommitDropCandidate(top);
                    e.Handled = true;
                }
            }
        }
    }

    private void DropCodexSearchBtn_Click(object sender, RoutedEventArgs e)
    {
        StopFilter(DropCodexInput);
        RefreshDropCodexSearch();
        if (DropCodexCandidatesBox.SelectedItem is DropCodexEntry entry)
            RecordCodexHistory(entry.NameZh);
    }

    private void DropCodexCandidatesBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DropCodexCandidatesBox.SelectedItem is not DropCodexEntry entry) return;
        DropArticle.ShowEntry(entry, _dropCodex);
    }

    private void DropCandidate_Click(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source &&
            ItemsControl.ContainerFromElement(DropCodexCandidatesBox, source) is ListBoxItem { Content: DropCodexEntry entry })
            CommitDropCandidate(entry);
    }

    private void DropCandidate_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != Key.Enter || DropCodexCandidatesBox.SelectedItem is not DropCodexEntry entry) return;
        CommitDropCandidate(entry);
        e.Handled = true;
    }

    private void CommitDropCandidate(DropCodexEntry entry, string? query = null)
    {
        RecordWikiArticleTransition(entry.NameZh);
        DropCodexInput.Text = query ?? entry.NameZh;
        StopFilter(DropCodexInput);
        DropCodexInput.CaretIndex = DropCodexInput.Text.Length;
        DropCodexCandidatesBox.SelectedItem = entry;
        DropCodexCandidatesBox.Visibility = Visibility.Collapsed;
        DropArticle.ShowEntry(entry, _dropCodex);
        RecordCodexHistory(entry.NameZh);
    }

    private void WikiGoal_Click(object sender, RoutedEventArgs e)
    {
        if (DropArticle.Current is { } item && item.Category != "星图与敌人")
            Page15.EditGoal(new FarmingGoal(item.NameZh, item.NameEn, item.Category));
        else AppDialog.Show(this, "请先在 Wiki 打开要收集的物品。", "加入规划");
    }

    private void InventoryGoal_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: InventoryCardVm card })
            Page15.EditGoal(InventoryGoal(card));
    }

    private FarmingGoal InventoryGoal(InventoryCardVm card)
    {
        if (card.CategoryKind == "sets") return new(card.TitleZh, card.EquipmentEn, "装备与蓝图");
        var item = _market.FindBySlug(card.Slug);
        var en = item?.NameEn ?? card.TitleEn;
        var entry = _dropCodex.FindExact(en);
        var category = card.CategoryKind switch
        {
            "mods" => "MOD", "arcanes" => "赋能", _ => entry?.Category ?? "装备与蓝图"
        };
        return new(item?.NameZh ?? card.TitleZh, en, category);
    }

    private void OpenCodexWiki_Click(object sender, RoutedEventArgs e) => OpenCodexWiki();

    private void OpenCodexWiki()
    {
        if (StopFilter(DropCodexInput)) RefreshDropCodexSearch();

        var kw = DropArticle.FollowingLink ? DropArticle.Current!.NameZh : DropCodexInput.Text;
        DropCodexService.OpenInHuijiWiki(kw, kw == DropArticle.Current?.NameZh);
    }

    // ==================== PAGE 4: 紫卡评级与真实账号精通 ====================
    private void RivenMode_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressSettingEvents) return;
        bool enabled = ((System.Windows.Controls.CheckBox)sender).IsChecked == true;
        _suppressSettingEvents = true;
        ChkRivenMode.IsChecked = ChkRivenAutoOverlay.IsChecked = enabled;
        _suppressSettingEvents = false;
        _settings.RivenScanMode = enabled;
        if (!enabled) _rivenOverlay.CancelScan();
        else if (_rivenOverlay.IsRerollContext)
            _ = _rivenOverlay.TriggerGameScreenScanAsync(isRerollContext:true);
        AppPaths.SaveSettings(_settings);
    }

    private void RefreshMasteryUi() => RefreshMasteryCardsInternal();

    private readonly Dictionary<FrameworkElement, DispatcherTimer> _filterTimers = new();

    private bool StopFilter(FrameworkElement input)
    {
        if (!_filterTimers.TryGetValue(input, out var timer) || !timer.IsEnabled) return false;
        timer.Stop();
        return true;
    }

    private void DelayFilter(FrameworkElement input, Action refresh)
    {
        if (!IsLoaded) return;
        if (!_filterTimers.TryGetValue(input, out var timer))
        {
            timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(180) };
            timer.Tick += (_, _) => { timer.Stop(); if (input.IsVisible) refresh(); };
            _filterTimers[input] = timer;
        }
        timer.Stop();
        timer.Start();
    }

    private void MasteryFilter_Changed(object sender, EventArgs e)
    {
        if (_suppressSettingEvents) return;
        if (sender == MasterySearchInput) DelayFilter(MasterySearchInput, RefreshMasteryUi);
        else RefreshMasteryUi();
    }

    private async void SyncGidBtn_Click(object sender, RoutedEventArgs e)
    {
        if (!AccountMasteryService.IsValidGid(GidInputBox.Text))
        {
            var guide = new MasteryGidWindow { Owner=this };
            if (await guide.ShowSecondary())
            {
                SwitchToTab(7);
                SettingsTabs.SelectedItem=AccountTab;
                GidInputBox.Focus();
                GidInputBox.SelectAll();
            }
            return;
        }
        MasteryQuickSync.IsEnabled = SyncGidBtn.IsEnabled = false;
        SyncGidBtn.Content = "同步中…";
        try
        {
            var (ok, msg) = await _mastery.SyncFromOfficialApiAsync(GidInputBox.Text);
            string displayMsg = StreamerModeState.MaskSyncMessage(msg, _mastery.DisplayName, _mastery.AccountGid);
            AppDialog.Show(this, displayMsg, ok ? "官网精通同步成功" : "同步提示",
                MessageBoxButton.OK, ok ? MessageBoxImage.Information : MessageBoxImage.Warning);
        }
        finally
        {
            SyncGidBtn.Content = "🔄 官网同步";
            MasteryQuickSync.IsEnabled = SyncGidBtn.IsEnabled = true;
        }
    }

    private void ImportGidFileBtn_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "选择保存的账号档案 JSON / 玩家GID.txt 文件",
            Filter = "文本或 JSON 文件 (*.txt;*.json)|*.txt;*.json|所有文件 (*.*)|*.*"
        };
        if (dlg.ShowDialog(this) != true) return;
        bool ok = _mastery.LoadFromCustomFile(dlg.FileName, out var msg);
        if (ok) GidInputBox.Text = _mastery.AccountGid;
        string displayMsg = StreamerModeState.MaskSyncMessage(msg, _mastery.DisplayName, _mastery.AccountGid);
        AppDialog.Show(this, displayMsg, ok ? "导入成功" : "导入失败",
            MessageBoxButton.OK, ok ? MessageBoxImage.Information : MessageBoxImage.Warning);
    }
}

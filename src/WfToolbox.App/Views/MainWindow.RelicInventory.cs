using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WfToolbox.App.Models;
using WfToolbox.App.Services;
using Brush = System.Windows.Media.Brush;
using MediaColor = System.Windows.Media.Color;

namespace WfToolbox.App.Views;

public class SubFilterPillVm
{
    public string Key { get; init; } = "";
    public string Label { get; init; } = "";
    public Style PillStyle { get; init; } = null!;
}

public class ComponentSlotVm : INotifyPropertyChanged
{
    public IReadOnlyList<string> Grades { get; init; } = [];
    private ImageSource? _iconSource;
    private Func<Action<ImageSource>, ImageSource?>? _iconLoader;
    internal Func<Action<ImageSource>, ImageSource?>? IconLoader { init => _iconLoader = value; }
    public MasteryCatalogItem? OwnerEquipment { get; init; }
    public string EquipmentEnFallback { get; init; } = "";
    public string PartNameZh { get; init; } = "";
    public string SlotTooltip { get; init; } = "";
    public bool IsComplete { get; init; }
    public string CountText { get; init; } = "";
    public Visibility CountBadgeVisibility => string.IsNullOrEmpty(CountText) ? Visibility.Collapsed : Visibility.Visible;
    public Brush SlotBg => IsComplete ? SlotBrushes.OwnedBg : SlotBrushes.MissingBg;
    public Brush SlotBorder => IsComplete ? SlotBrushes.OwnedBorder : SlotBrushes.MissingBorder;
    public double IconOpacity => IsComplete ? 1.0 : 0.62;

    public ImageSource? IconSource
    {
        get
        {
            if (_iconSource == null && _iconLoader != null)
            {
                var loader = _iconLoader;
                _iconLoader = null;
                _iconSource = loader(img => IconSource = img);
            }
            return _iconSource;
        }
        set
        {
            _iconLoader = null;
            _iconSource = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IconSource)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

internal static class SlotBrushes
{
    public static readonly Brush OwnedBg = FreezeA(225, 38, 76, 58);
    public static readonly Brush OwnedBorder = Freeze(74, 222, 128);
    public static readonly Brush MissingBg = FreezeA(215, 29, 36, 50);
    public static readonly Brush MissingBorder = FreezeA(75, 255, 255, 255);

    private static SolidColorBrush Freeze(byte r, byte g, byte b)
    {
        var br = new SolidColorBrush(MediaColor.FromRgb(r, g, b));
        br.Freeze();
        return br;
    }

    private static SolidColorBrush FreezeA(byte a, byte r, byte g, byte b)
    {
        var br = new SolidColorBrush(MediaColor.FromArgb(a, r, g, b));
        br.Freeze();
        return br;
    }
}

public sealed class InventoryArtworkWidthConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        // Reserve space for the trade button, the artwork inset and the column gap.
        double artworkWidth = value is double width && width > 0 ? Math.Max(0, width - 76) : 80.0;
        const double arcaneFrameWidth = 160;
        const double arcaneFrameHeight = 116;
        double frameWidth = Math.Min(arcaneFrameWidth, artworkWidth + 8);
        return parameter switch
        {
            "ArcaneWidth" => frameWidth,
            "ArcaneHeight" => frameWidth / arcaneFrameWidth * arcaneFrameHeight,
            _ => artworkWidth
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class InventoryColumnCountConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture) =>
        values is [true, double width] && width is > 0 and < 550 ? 2 : 3;

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public class InventoryCardVm : INotifyPropertyChanged
{
    public IReadOnlyList<string> Grades { get; init; } = [];
    private ImageSource? _itemImage;
    private Func<Action<ImageSource>, ImageSource?>? _imageLoader;
    internal Func<Action<ImageSource>, ImageSource?>? ImageLoader { init => _imageLoader = value; }
    public string CategoryKind { get; init; } = "parts";
    public bool IsPlanned { get; set; }
    public string GoalStar => IsPlanned ? "★" : "☆";
    public string GoalTip => !IsPlanned ? "加入规划" : CategoryKind == "sets" ? "已收藏，查看制作规划" : "已加入规划，点击编辑目标";
    public bool UsesTallArtwork => CategoryKind is "mods" or "arcanes";
    public bool UsesWidenedArcaneArtwork => CategoryKind == "arcanes" &&
        ItemImage is BitmapSource bitmap && bitmap.PixelWidth < bitmap.PixelHeight * 1.28;
    public string Slug { get; init; } = "";
    public string EquipmentEn { get; init; } = "";
    public string TitleZh { get; init; } = "";
    public string TitleEn { get; init; } = "";
    public string FullTooltip { get; init; } = "";
    public string SubtitleText { get; init; } = "";
    public Brush SubtitleBrush { get; init; } = null!;
    public Visibility SubtitleVisibility => MiniPartSlots.Count > 0 ? Visibility.Collapsed : Visibility.Visible;

    public string PlatBadgeText { get; set; } = "";
    public Visibility PlatBadgeVisibility { get; set; } = Visibility.Collapsed;
    public string PriceDetails { get; private set; } = "";
    public void UpdatePrice(decimal? price, string details = "")
    {
        var text = price?.ToString("0.##") ?? "";
        if (PlatBadgeText == text && PriceDetails == details) return;
        PlatBadgeText = text;
        PlatBadgeVisibility = price.HasValue ? Visibility.Visible : Visibility.Collapsed;
        PriceDetails = details;
        PropertyChanged?.Invoke(this, new(nameof(PlatBadgeText)));
        PropertyChanged?.Invoke(this, new(nameof(PlatBadgeVisibility)));
        PropertyChanged?.Invoke(this, new(nameof(PriceDetails)));
    }
    public string DucatBadgeText { get; init; } = "";
    public Visibility DucatCoinVisibility { get; init; } = Visibility.Collapsed;
    public string TextTagRight { get; init; } = "";
    public Visibility TextTagRightVisibility => string.IsNullOrEmpty(TextTagRight) ? Visibility.Collapsed : Visibility.Visible;

    public ImageSource? CornerStatusIcon { get; init; }
    public Visibility CornerStatusVisibility => CornerStatusIcon != null ? Visibility.Visible : Visibility.Collapsed;
    public string StatusTip { get; init; } = "";

    public ImageSource? VaultBadgeIcon { get; init; }
    public Visibility VaultBadgeVisibility => VaultBadgeIcon != null ? Visibility.Visible : Visibility.Collapsed;
    public string VaultTip { get; init; } = "";
    public bool IsVaulted { get; init; }
    public int RawOwnedCount { get; init; }

    public string QuantityBadgeText { get; init; } = "";
    public Visibility StepperVisibility { get; init; } = Visibility.Collapsed;
    public Visibility TradeBtnVisibility { get; init; } = Visibility.Visible;
    public int SuggestedTradeQty { get; init; } = 1;
    public int? SuggestedRank { get; init; }

    public List<ComponentSlotVm> MiniPartSlots { get; init; } = new();
    public Visibility MiniSlotsVisibility => MiniPartSlots.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

    public ImageSource? ItemImage
    {
        get
        {
            if (_itemImage == null && _imageLoader != null)
            {
                var loader = _imageLoader;
                _imageLoader = null;
                _itemImage = loader(img => ItemImage = img);
            }
            return _itemImage;
        }
        set
        {
            _imageLoader = null;
            _itemImage = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ItemImage)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(UsesWidenedArcaneArtwork)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

public class MasteryCardVm : INotifyPropertyChanged
{
    private ImageSource? _equipmentImage;
    private Func<Action<ImageSource>, ImageSource?>? _imageLoader;
    internal Func<Action<ImageSource>, ImageSource?>? ImageLoader { init => _imageLoader = value; }
    public int ComponentColumns => ComponentSlots.Count > 4 ? (ComponentSlots.Count+1)/2 : 2;
    public MasteryCatalogItem CatalogItem { get; init; } = null!;
    public int CurrentRank { get; init; }
    public bool IsMastered { get; init; }
    public int RemainingMasteryXp { get; init; }

    public string NameZh { get; init; } = "";
    public string FullTitleTip { get; init; } = "";
    public string XpBadge { get; init; } = "";
    public Brush XpColorBrush { get; init; } = null!;
    public string CategoryAndRankText { get; init; } = "";

    public ImageSource? MasteryIcon { get; init; }
    public string MasteryTip { get; init; } = "";
    public Visibility OwnedBuiltVisibility { get; init; } = Visibility.Collapsed;
    public ImageSource? VaultIcon { get; init; }
    public Visibility VaultIconVisibility => VaultIcon != null ? Visibility.Visible : Visibility.Collapsed;
    public string VaultTip { get; init; } = "";

    private bool _isFavorited;
    public bool IsFavorited
    {
        get => _isFavorited;
        set
        {
            if (_isFavorited == value) return;
            _isFavorited = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsFavorited)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(FavoriteGlyph)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(FavoriteBrush)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(FavoriteTip)));
        }
    }
    public string FavoriteGlyph => _isFavorited ? "★" : "☆";
    public Brush FavoriteBrush => _isFavorited ? FavoriteGoldBrush : FavoriteMutedBrush;
    public string FavoriteTip => _isFavorited ? "已加入「规划」收藏（点击取消收藏）" : "点击收藏到「规划」查看所需材料与部件";

    private static readonly Brush FavoriteGoldBrush = CreateBrush(247, 201, 72);
    private static readonly Brush FavoriteMutedBrush = CreateBrush(138, 150, 168);
    private static Brush CreateBrush(byte r, byte g, byte b)
    {
        var br = new SolidColorBrush(System.Windows.Media.Color.FromRgb(r, g, b));
        br.Freeze();
        return br;
    }

    public string PlatinumBadgeText { get; init; } = "";
    public Visibility PlatinumBadgeVisibility => string.IsNullOrEmpty(PlatinumBadgeText) ? Visibility.Collapsed : Visibility.Visible;
    public Brush PlatinumBadgeBrush { get; init; } = FavoriteGoldBrush;
    public string PlatinumBadgeTip { get; init; } = "";

    public List<ComponentSlotVm> ComponentSlots { get; init; } = new();

    public ImageSource? EquipmentImage
    {
        get
        {
            if (_equipmentImage == null && _imageLoader != null)
            {
                var loader = _imageLoader;
                _imageLoader = null;
                _equipmentImage = loader(img => EquipmentImage = img);
            }
            return _equipmentImage;
        }
        set
        {
            _imageLoader = null;
            _equipmentImage = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(EquipmentImage)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

public partial class MainWindow
{
    private static readonly Brush BrushGreen = CreateFrozenBrush(108, 203, 95);
    private static readonly Brush BrushGold = CreateFrozenBrush(247, 201, 72);
    private static readonly Brush BrushCyan = CreateFrozenBrush(96, 205, 255);
    private static readonly Brush BrushMuted = CreateFrozenBrush(138, 150, 168);
    private static readonly Brush BrushSecondary = CreateFrozenBrush(184, 194, 209);

    private string _activeInvCategory = "parts";
    private string _activeInvSubFilter = "all";

    private string _activeMasteryMode = "未精通";
    private CancellationTokenSource? _masteryPlatRefreshCts;
    private int _hoverPreviewMasteryXp;
    private string? _hoverPreviewEquipName;

    private MarketItemEntry? _activeQuoteItem;
    private string? _suggestedSidePrice;
    private DateTime? _sideQuotedAt;
    private long _sideRefreshAfter;
    private MarketPriceResult? _activeQuoteResult;
    private bool _quoteShowingBuyOrders;
    private bool _rightDrawerCollapsed;

    private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var br = new SolidColorBrush(MediaColor.FromRgb(r, g, b));
        br.Freeze();
        return br;
    }

    private void InitializeInventoryAndAlerts()
    {
        _suppressSettingEvents = true;

        _market.PriceUpdated += (_, _, _) => Dispatcher.InvokeAsync(() =>
        {
            _quoteBadgesDirty = _quoteSortDirty = true;
        }, System.Windows.Threading.DispatcherPriority.Background);
        InvSortCombo.ItemsSource = new[] { "按数量排序", "按杜卡德排序", "按名称排序", "按凑套进度", "按白金排序" };
        InvSortCombo.SelectedIndex = 0;

        ChkWhisperAlert.IsChecked = _settings.EnableWhisperAlert;
        RefreshChatRegionLabel();
        ChkWhisperTradeOcr.IsChecked = _settings.WhisperTradeOcr;

        InventoryMasterSwitch.IsChecked = _settings.InventorySyncEnabled;
        InvSourceCombo.ItemsSource = new[] { "warframe-api-helper", "AlecaFrame" };
        InvSourceCombo.SelectedIndex = _settings.UseAlecaFrame ? 1 : 0;
        ChkAutoInvSync.IsChecked = _settings.AutoInventorySyncEnabled;
        AutoInvMinutesInput.Text = _settings.AutoInventorySyncMinutes.ToString();
        _suppressSettingEvents = false;

        QuickOrderPriceBox.TextChanged += (_, _) => _suggestedSidePrice = null;
        _inventory.Updated += () => Dispatcher.InvokeAsync(UpdateInventoryUi);
        _inventory.StatusChanged += _ => Dispatcher.InvokeAsync(UpdateInventorySyncStatusOnly);
        _inventory.DirectSyncFailed += msg => Dispatcher.InvokeAsync(() =>
            _toast.ShowResult("库存同步", msg, 860, 74, null, "#F59E0B", 6));
        _whisperAlert.HistoryUpdated += () => Dispatcher.InvokeAsync(UpdateWhisperHistoryUi);
        _visuals.VisualIndexReady += () => Dispatcher.InvokeAsync(() =>
        {
            InvalidateInventoryPage();
            InvalidatePlannerPage();
            if (IsGuideEquipment) InvalidateGuidePage();
            InvalidateMasteryPage();
        });

        RefreshSideHotkeysHint();
        RefreshInvCategoryButtons();
        RefreshInvSubFilterButtons();
        UpdateWhisperHistoryUi();
        UpdateSidebarAccountCard();
        UpdateInventoryUi();
    }

    private void RefreshSideHotkeysHint()
    {
        SideWarframeText.ToolTip = $"框选 {KeyLabel(_settings.ScreenQuoteHotkey)} · 出处 {KeyLabel(_settings.WikiHotkey)}";
    }

    private void UpdateSidebarAccountCard()
    {
        bool streamer = StreamerModeState.IsEnabled;
        var displayName = streamer
            ? "Tenno"
            : (!string.IsNullOrWhiteSpace(_mastery.DisplayName)
                ? _mastery.DisplayName
                : (!string.IsNullOrWhiteSpace(_logWatcher.PlayerName) ? _logWatcher.PlayerName : "Tenno"));
        SideAccountNameText.Text = displayName;
        var rank = _mastery.PlayerMasteryRank;
        bool enabled = _settings.InventorySyncEnabled;
        var identity = (rank, streamer ? "" : (_inventory.ActiveGlyph ?? ""), enabled, streamer);
        if (!Equals(SideRankIcon.Tag, identity) || (!streamer && DateTime.UtcNow >= _retryGlyph))
            ShowAccountIcon(identity);
        var visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        SideLastSyncText.Visibility = InvConnectionInfo.Visibility = BtnSidebarQuickSync.Visibility = visibility;
        InvInlineSyncHint.Visibility = InvSettingsStatus.Visibility = visibility;
        SyncActions.IsEnabled = SyncSchedule.IsEnabled = enabled;
        if (!enabled) return;
        var synced = _inventory.SyncedAt;
        DateTime played = _logWatcher.TaskJournal?.LastPlayedUtc ?? DateTime.MinValue;
        bool stale = !synced.HasValue || played - synced.Value.UtcDateTime > TimeSpan.FromHours(1);
        string stamp = synced.HasValue ? $"{synced.Value.ToLocalTime():yyyy-MM-dd HH:mm:ss}" : "暂无记录";
        SideLastSyncText.Text = stale ? "尚未同步" : "最新同步";
        InvConnectionInfo.Text = (stale ? "需要校准　·　" : "") + $"最近校准：{stamp}";
        SideLastSyncText.ToolTip = InvConnectionInfo.ToolTip = $"{InvConnectionInfo.Text}\n最近游戏日志活动：{(played == DateTime.MinValue ? "未知" : played.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"))}";
        SideLastSyncText.SetResourceReference(TextBlock.ForegroundProperty, stale ? "AccentRed" : "AccentGreen");
        InvConnectionInfo.Foreground = stale ? System.Windows.Media.Brushes.Salmon : BrushGreen;
        if (!IsDirectSyncRunning) return;
        SideLastSyncText.Text = _inventory.SyncStateText;
        SideLastSyncText.SetResourceReference(TextBlock.ForegroundProperty, "AccentCyan");
    }

    private DateTime _retryGlyph;
    private async void ShowAccountIcon((int Rank, string Glyph, bool Enabled, bool Streamer) identity)
    {
        SideRankIcon.Tag = identity;
        _retryGlyph = DateTime.MaxValue;
        if (identity.Streamer)
        {
            SideRankIcon.Source = null;
            SideMrBadgeText.Text = "T";
            SideMrBadgeText.Visibility = Visibility.Visible;
            return;
        }
        SideRankIcon.Source = identity.Rank is >= 0 and <= 36 ? new System.Windows.Media.Imaging.BitmapImage(
            new Uri($"pack://application:,,,/WfToolbox;component/Assets/MasteryRanks/{identity.Rank}.png")) : null;
        SideMrBadgeText.Text = identity.Rank > 0 ? $"MR{identity.Rank}" : "—";
        SideMrBadgeText.Visibility = SideRankIcon.Source == null ? Visibility.Visible : Visibility.Collapsed;
        if (identity.Glyph == "") return;
        var image=await _visuals.LoadAccountGlyphAsync(identity.Glyph,identity.Enabled);
        if (!Equals(SideRankIcon.Tag,identity)) return;
        if (image == null) { if (identity.Enabled) _retryGlyph=DateTime.UtcNow.AddMinutes(5); return; }
        SideRankIcon.Source=image;
        SideMrBadgeText.Visibility=Visibility.Collapsed;
    }

    private void InventoryMaster_Changed(object sender,RoutedEventArgs e)
    {
        if (_suppressSettingEvents) return;
        if (InventoryMasterSwitch.IsChecked == true && !CheckAlecaInstallation())
        {
            _suppressSettingEvents = true;
            InventoryMasterSwitch.IsChecked = false;
            _suppressSettingEvents = false;
            return;
        }
        OrderManager.ResetTradeSync();
        _inventory.SetSyncEnabled(InventoryMasterSwitch.IsChecked == true);
        AppPaths.SaveSettings(_settings);
        UpdateInventoryUi();
    }

    private void InvSource_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSettingEvents) return;
        OrderManager.ResetTradeSync();
        _inventory.SetUseAlecaFrame(InvSourceCombo.SelectedIndex == 1);
        AppPaths.SaveSettings(_settings);
        UpdateInventorySyncStatusOnly();
    }

    private void UpdateWhisperHistoryUi()
    {
        WhisperRecentStatusText.Text = _whisperAlert.RecentHistory.Count == 0
            ? "最近私聊记录：本次启动暂未收到新私聊"
            : "最近记录：" + string.Join("   |   ", _whisperAlert.RecentHistory.Take(3));
    }

    private bool IsDirectSyncRunning => _inventory.IsWaitingForLanding && !_settings.UseAlecaFrame;

    private void UpdateInventorySyncStatusOnly()
    {
        UpdateSidebarAccountCard();
        InvSettingsStatus.Text = _inventory.SyncStateText;
        bool aleca = _settings.UseAlecaFrame;
        InvInlineSyncHint.Text = !_inventory.IsWaitingForLanding ? ""
            : aleca ? "⏳ 等待 AlecaFrame 写入新缓存自动同步…" : $"⏳ {_inventory.SyncStateText}…";
        InvSourceHint.Text = aleca
            ? "AlecaFrame 每次写入新库存后，工具箱会自动读取。点击单次同步会启动已安装的 AlecaFrame，等它启动后再进出地图。同步或取消后均保持 AlecaFrame 运行。"
            : "登录游戏后点击单次同步，由开源组件 warframe-api-helper 获取当前账号的库存。缺少组件时会提示下载。";
        BtnReloadCache.Visibility = aleca ? Visibility.Visible : Visibility.Collapsed;

        // 同步进行中禁用按钮，重复点击不会再次触发
        BtnSidebarQuickSync.IsEnabled = BtnRailSyncCompact.IsEnabled = BtnSettingsSyncAction.IsEnabled = !IsDirectSyncRunning;
        RailSyncCompactIcon.Text = IsDirectSyncRunning ? "\uE916" : "\uE895";
        if (IsDirectSyncRunning)
        {
            BtnSidebarQuickSync.Content = "⏳";
            BtnSettingsSyncAction.Content = "⏳ 正在同步";
        }
        else if (_inventory.IsWaitingForLanding)
        {
            BtnSidebarQuickSync.Content = "⏹";
            BtnSettingsSyncAction.Content = "⏹ 取消等待本次同步";
        }
        else
        {
            BtnSidebarQuickSync.Content = "🔄";
            BtnSettingsSyncAction.Content = "🔄 立即同步一次";
        }
    }

    public void UpdateInventoryUi()
    {
        Page9.RefreshStock();
        UpdateInventorySyncStatusOnly();

        InvHeaderPlatText.Text = _inventory.Platinum.ToString("N0");
        if (IsGuideEquipment) InvalidateGuidePage();
        InvalidateInventoryPage();
        InvalidatePlannerPage();
        InvalidateMasteryPage();
    }

    // ==================== 独立「📦 我的库存」三列卡片矩阵渲染 ====================
    private void InvCategoryBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button btn || btn.Tag is not string cat) return;
        _activeInvCategory = cat;
        _activeInvSubFilter = "all";
        ChkKeepUnmastered.Visibility = cat == "parts" ? Visibility.Visible : Visibility.Collapsed;
        RefreshInvCategoryButtons();
        RefreshInvSubFilterButtons();
        RenderInventoryCards();
    }

    private void InvSubFilterBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button btn || btn.Tag is not string sub) return;
        _activeInvSubFilter = sub;
        RefreshInvSubFilterButtons();
        RenderInventoryCards();
    }

    private void InvFilterControl_Changed(object sender, EventArgs e)
    {
        if (_suppressSettingEvents) return;
        if (sender == InvSearchInput) DelayFilter(InvSearchInput, RenderInventoryCards);
        else RenderInventoryCards();
    }

    private void RefreshInvCategoryButtons()
    {
        var pairs = new (System.Windows.Controls.Button Btn, string Key)[]
        {
            (InvCatPartsBtn, "parts"),
            (InvCatSetsBtn, "sets"),
            (InvCatModsBtn, "mods"),
            (InvCatArcanesBtn, "arcanes")
        };
        foreach (var (b, k) in pairs)
            b.Style = (Style)FindResource(_activeInvCategory == k ? "SegPillActiveBtn" : "SegPillBtn");
    }

    private void RefreshInvSubFilterButtons()
    {
        (string Key, string Label)[] defs = _activeInvCategory switch
        {
            "parts" => [("all", "全部持有散件"), ("safe", "可安全出售")],
            "sets" => [("all", "全部套装"), ("ready", "✅ 可售整套"), ("near", "🔥 差 1 件凑套"), ("unmastered", "⬜ 未精通")],
            _ => [("all", "全部"), ("max", "满级"), ("dup", "重复多张 (>1)")]
        };

        var activeStyle = (Style)FindResource("SegPillActiveBtn");
        var idleStyle = (Style)FindResource("SegPillBtn");
        InvSubFilterPanel.ItemsSource = defs.Select(d => new SubFilterPillVm
        {
            Key = d.Key,
            Label = d.Label,
            PillStyle = _activeInvSubFilter == d.Key ? activeStyle : idleStyle
        }).ToList();
    }

    private ComponentSlotVm BuildSlotVm(EquipmentPartSlotInfo slot, MasteryCatalogItem? ownerEquip, string equipEnFallback, bool showGrades = true)
    {
        var vm = new ComponentSlotVm
        {
            OwnerEquipment = ownerEquip,
            EquipmentEnFallback = equipEnFallback,
            PartNameZh = slot.PartNameZh,
            Grades = showGrades ? _market.GradesFor(slot.PartSlug) : [],
            SlotTooltip = slot.ComponentStock != null ? $"{slot.PartNameZh}\n{slot.ComponentStock}" : $"{slot.PartNameZh}：{ModalComponentVm.FormatCompactCount(slot.OwnedTotalForCraft)} / {slot.RequiredCount} {(slot.IsComplete ? "已拥有 ✔" : "点击查看出处与交易")}",
            IsComplete = slot.IsComplete,
            CountText = slot.OwnedTotalForCraft > 0 ? ModalComponentVm.FormatCompactCount(slot.OwnedTotalForCraft) : "",
            IconLoader = onLoaded => _visuals.GetImmediateOrCachedImage(slot.PartSlug, slot.PartNameEn, onLoaded)
        };
        return vm;
    }

    private void RenderInventoryCards()
    {
        if (InvCardsItemsControl == null) return;
        _inventoryPageDirty = false;
        InvCardsItemsControl.Tag = _activeInvCategory is "mods" or "arcanes";

        var q = (InvSearchInput?.Text ?? "").Trim();
        int sortIdx = InvSortCombo?.SelectedIndex ?? 0;
        bool keepUnmastered = ChkKeepUnmastered?.IsChecked == true;

        var masteredIcon = (ImageSource)FindResource("IconMasteredLaurel");
        var unmasteredIcon = (ImageSource)FindResource("IconUnmasteredLaurel");
        var vaultedIcon = (ImageSource)FindResource("IconVaultedBadge");
        var unvaultedIcon = (ImageSource)FindResource("IconUnvaultedBadge");

        int matchCount;
        List<InventoryCardVm> cards;

        if (_activeInvCategory == "parts")
        {
            IEnumerable<OwnedPrimePartRow> src = _inventory.PrimeParts;
            if (!string.IsNullOrEmpty(q))
            {
                src = src.Where(p => p.NameZh.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                                     p.NameEn.Contains(q, StringComparison.OrdinalIgnoreCase));
            }

            var projected = src.Select(p =>
            {
                bool mastered = _mastery.IsEquipmentMasteredForPart(p.NameEn);
                int reserve = (keepUnmastered && !mastered && p.CraftedCount == 0 && p.FoundryCount == 0) ? 1 : 0;
                int safeQty = Math.Max(0, p.TradableCount - reserve);
                return (Part: p, Mastered: mastered, SafeQty: safeQty);
            });

            if (_activeInvSubFilter == "safe")
                projected = projected.Where(x => x.SafeQty > 0);

            projected = sortIdx switch
            {
                1 => projected.OrderByDescending(x => x.Part.Ducats).ThenByDescending(x => x.Part.TradableCount),
                2 => projected.OrderBy(x => x.Part.NameZh, StringComparer.Ordinal),
                4 => projected.OrderByDescending(x => OwnInventoryPrice(x.Part.Slug)).ThenBy(x => x.Part.NameZh, StringComparer.Ordinal),
                _ => projected.OrderByDescending(x => x.Part.TradableCount).ThenByDescending(x => x.Part.Ducats)
            };

            var list = projected.ToList();
            long totalDucats = _activeInvSubFilter == "safe"
                ? list.Sum(x => (long)x.SafeQty * x.Part.Ducats)
                : list.Sum(x => (long)x.Part.TradableCount * x.Part.Ducats);
            InvHeaderDucatsLabel.Text = _activeInvSubFilter == "safe" ? "可售杜卡德" : "散件杜卡德";
            InvHeaderDucatsText.Text = totalDucats.ToString("N0");

            matchCount = list.Count;
            cards = list.Select(x =>
            {
                string sub = x.SafeQty > 0
                    ? (x.Mastered ? $"已精通 · 可全售 ×{x.SafeQty}" : $"留1自用 · 可售 ×{x.SafeQty}")
                    : (x.Part.TradableCount > 0 ? "保留 1 件待自用铸造" : x.Part.ExtraNote);
                if (x.Part.CraftedCount > 0 || x.Part.FoundryCount > 0)
                    sub += $" ({x.Part.ExtraNote})";

                var card = new InventoryCardVm
                {
                    CategoryKind = "parts",
                    Slug = x.Part.Slug,
                    TitleZh = x.Part.NameZh,
                    Grades = _market.GradesFor(x.Part.Slug),
                    TitleEn = x.Part.NameEn,
                    FullTooltip = $"{x.Part.NameZh}（点击卡片查看掉落遗物与详情）",
                    SubtitleText = sub,
                    SubtitleBrush = x.SafeQty > 0 ? BrushGreen : BrushMuted,
                    DucatBadgeText = x.Part.Ducats > 0 ? x.Part.Ducats.ToString() : "",
                    DucatCoinVisibility = x.Part.Ducats > 0 ? Visibility.Visible : Visibility.Collapsed,
                    CornerStatusIcon = x.Mastered ? masteredIcon : unmasteredIcon,
                    StatusTip = x.Mastered ? "所属主体装备已满级精通" : "所属主体装备尚未满级精通",
                    VaultBadgeIcon = x.Part.Vaulted ? vaultedIcon : unvaultedIcon,
                    VaultTip = x.Part.Vaulted ? "已入库部件" : "当前出库部件",
                    IsVaulted = x.Part.Vaulted,
                    RawOwnedCount = x.Part.TradableCount,
                    QuantityBadgeText = $"×{x.Part.TradableCount}",
                    StepperVisibility = Visibility.Visible,
                    SuggestedTradeQty = Math.Max(1, x.SafeQty > 0 ? x.SafeQty : x.Part.TradableCount),
                    ImageLoader = onLoaded => _visuals.GetImmediateOrCachedImage(x.Part.Slug, x.Part.NameEn, onLoaded)
                };
                RefreshInventoryCardPrice(card);
                return card;
            }).ToList();
        }
        else if (_activeInvCategory == "sets")
        {
            InvHeaderDucatsLabel.Text = "可售整套数";
            IEnumerable<PrimeSetProgressRow> src = _inventory.PrimeSets;
            src = _activeInvSubFilter switch
            {
                "ready" => src.Where(s => s.TradableSetCount > 0),
                "near" => src.Where(s => s.TradableSetCount == 0 && s.MissingForTradableSet == 1),
                "unmastered" => src.Where(s => !s.Mastered),
                _ => src
            };

            if (!string.IsNullOrEmpty(q))
            {
                src = src.Where(s => s.EquipmentZh.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                                     s.EquipmentEn.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                                     s.PartsBreakdownZh.Contains(q, StringComparison.OrdinalIgnoreCase));
            }

            src = sortIdx switch
            {
                2 => src.OrderBy(s => s.EquipmentZh, StringComparer.Ordinal),
                4 => src.OrderByDescending(s => OwnInventoryPrice(s.SetSlug)).ThenBy(s => s.EquipmentZh, StringComparer.Ordinal),
                _ => src.OrderByDescending(s => s.TradableSetCount).ThenBy(s => s.MissingForTradableSet).ThenBy(s => s.EquipmentZh, StringComparer.Ordinal)
            };

            var list = src.ToList();
            InvHeaderDucatsText.Text = list.Sum(s => s.TradableSetCount).ToString("N0");

            matchCount = list.Count;
            cards = list.Select(s => BuildSetCard(s)).ToList();
        }
        else
        {
            string targetKind = _activeInvCategory == "arcanes" ? "赋能" : "MOD";
            InvHeaderDucatsLabel.Text = $"{targetKind}总张数";
            IEnumerable<OwnedUpgradeRow> src = _inventory.ModsAndArcanes.Where(u => u.KindZh == targetKind);

            src = _activeInvSubFilter switch
            {
                "max" => src.Where(u => u.MaxRank.HasValue && u.Rank >= u.MaxRank.Value && u.MaxRank.Value > 0),
                "dup" => src.Where(u => u.Count > 1),
                _ => src
            };

            if (!string.IsNullOrEmpty(q))
                src = src.Where(u => u.NameZh.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                                     u.NameEn.Contains(q, StringComparison.OrdinalIgnoreCase));

            src = sortIdx switch
            {
                2 => src.OrderBy(u => u.NameZh, StringComparer.Ordinal),
                4 => src.OrderByDescending(u => OwnInventoryPrice(u.Slug, u.MaxRank.HasValue ? u.Rank : null)).ThenBy(u => u.NameZh, StringComparer.Ordinal),
                _ => src.OrderByDescending(u => u.Count).ThenByDescending(u => u.Rank).ThenBy(u => u.NameZh, StringComparer.Ordinal)
            };

            var list = src.ToList();
            InvHeaderDucatsText.Text = list.Sum(u => (long)u.Count).ToString("N0");

            matchCount = list.Count;
            cards = list.Select(u =>
            {
                var card = new InventoryCardVm
                {
                    CategoryKind = _activeInvCategory,
                    Slug = u.Slug,
                    TitleZh = u.NameZh,
                    TitleEn = u.NameEn,
                    FullTooltip = $"{u.NameZh} ({u.NameEn}) · 点击查看掉落出处",
                    SubtitleText = u.NameEn,
                    SubtitleBrush = BrushMuted,
                    TextTagRight = u.RankLabel,
                    RawOwnedCount = u.Count,
                    QuantityBadgeText = $"×{u.Count}",
                    SuggestedTradeQty = Math.Max(1, u.Count > 1 ? u.Count - 1 : 1),
                    SuggestedRank = u.Rank,
                    ImageLoader = onLoaded => _visuals.GetImmediateOrCachedImage(u.Slug, targetKind, onLoaded)
                };
                RefreshInventoryCardPrice(card);
                return card;
            }).ToList();
        }

        BtnInvShowAll.Visibility = Visibility.Collapsed;
        if (matchCount == 0)
        {
            InvEmptyStateCard.Visibility = Visibility.Visible;
            InvCardsItemsControl.ItemsSource = null;
            return;
        }

        InvEmptyStateCard.Visibility = Visibility.Collapsed;
        foreach (var card in cards)
            card.IsPlanned = card.CategoryKind == "sets" && _mastery.FindCatalogByEnglishName(card.EquipmentEn) is { } equipment
                ? IsMasteryFavorited(equipment.UniqueName) : Page15.IsTracked(InventoryGoal(card));
        InvCardsItemsControl.ItemsSource = cards;
    }

    private InventoryCardVm BuildSetCard(PrimeSetProgressRow s, bool resurgence = false)
    {
        var catItem = _mastery.FindCatalogByEnglishName(s.EquipmentEn);
        var miniSlots = s.PartSlots.Select(slot => BuildSlotVm(slot, catItem, s.EquipmentEn, showGrades: false)).ToList();

        var card = new InventoryCardVm
        {
            CategoryKind = "sets",
            Slug = s.SetSlug ?? "",
            EquipmentEn = s.EquipmentEn,
            TitleZh = s.EquipmentZh,
            TitleEn = s.EquipmentEn,
            FullTooltip = $"{s.EquipmentZh} ({s.EquipmentEn}) · 点击任意缺件格子查看掉落遗物与市场价格",
            SubtitleText = s.PartsBreakdownZh,
            SubtitleBrush = s.TradableSetCount > 0 ? BrushGreen : BrushGold,
            TextTagRight = s.StatusBadge,
            CornerStatusIcon = (ImageSource)FindResource(s.Mastered ? "IconMasteredLaurel" : "IconUnmasteredLaurel"),
            StatusTip = s.MasteredText,
            VaultBadgeIcon = (ImageSource)FindResource(s.Vaulted ? "IconVaultedBadge" : "IconUnvaultedBadge"),
            VaultTip = resurgence ? "本期重生核桃包含该装备部件" : s.Vaulted ? "已入库套装" : "当前出库套装",
            IsVaulted = s.Vaulted,
            RawOwnedCount = s.TradableSetCount,
            QuantityBadgeText = s.TradableSetCount > 0 ? $"套×{s.TradableSetCount}" : $"差{s.MissingForTradableSet}",
            MiniPartSlots = miniSlots,
            TradeBtnVisibility = !string.IsNullOrEmpty(s.SetSlug) ? Visibility.Visible : Visibility.Collapsed,
            SuggestedTradeQty = Math.Max(1, s.TradableSetCount),
            ImageLoader = onLoaded => _visuals.GetImmediateOrCachedImage(s.SetSlug, s.EquipmentEn, onLoaded)
        };
        RefreshInventoryCardPrice(card);
        return card;
    }

    private void CardMinus_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is System.Windows.Controls.Button btn && btn.Tag is string slug && !string.IsNullOrEmpty(slug))
            _inventory.AdjustLocalPartDelta(slug, -1);
    }

    private void CardPlus_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is System.Windows.Controls.Button btn && btn.Tag is string slug && !string.IsNullOrEmpty(slug))
            _inventory.AdjustLocalPartDelta(slug, +1);
    }

    private async void InvCardTrade_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is not System.Windows.Controls.Button btn || btn.Tag is not InventoryCardVm card || string.IsNullOrEmpty(card.Slug))
            return;

        var item = _market.FindBySlug(card.Slug);
        if (item == null) return;

        await OpenItemInRightMarketDrawerAsync(item, card.SuggestedTradeQty, card.SuggestedRank);
    }

    // ==================== 装备与部件详情弹窗交互（点击绿/灰部件格或卡片弹出 ItemDetailsWindow） ====================
    private void ComponentSlotBtn_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is not System.Windows.Controls.Button btn || btn.Tag is not ComponentSlotVm slot)
            return;

        var catItem = slot.OwnerEquipment ?? _mastery.FindCatalogByEnglishName(slot.EquipmentEnFallback);
        if (catItem == null && Page8.IsVisible && IsGuideEquipment)
            catItem = new MasteryCatalogItem { NameEn = slot.EquipmentEnFallback, NameZh = _mastery.ResolveEquipmentNameZh(slot.EquipmentEnFallback), Category = _guideEra };
        if (catItem != null) OpenEquipmentDetailsModal(catItem, preselectPartNameZh: slot.PartNameZh);
    }

    private void MasteryCardBorder_Click(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject src)
        {
            for (DependencyObject? cur = src; cur != null && cur != sender; cur = VisualTreeHelper.GetParent(cur))
            {
                if (cur is System.Windows.Controls.Primitives.ButtonBase)
                    return;
            }
        }
        if (sender is FrameworkElement fe && fe.Tag is MasteryCardVm vm)
            OpenEquipmentDetailsModal(vm.CatalogItem, preselectPartNameZh: null);
    }

    private void MasteryFavoriteBtn_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is not FrameworkElement fe || fe.Tag is not MasteryCardVm vm) return;
        _hoverPreviewMasteryXp = 0;
        _hoverPreviewEquipName = null;
        ToggleMasteryFavorite(vm.CatalogItem.UniqueName);
        vm.IsFavorited = IsMasteryFavorited(vm.CatalogItem.UniqueName);
        UpdateMasteryXpBarSegments();
    }

    private void MasteryFavoriteBtn_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.Tag is not MasteryCardVm vm) return;
        if (vm.IsFavorited || vm.IsMastered || vm.RemainingMasteryXp <= 0)
        {
            if (_hoverPreviewMasteryXp != 0)
            {
                _hoverPreviewMasteryXp = 0;
                _hoverPreviewEquipName = null;
                UpdateMasteryXpBarSegments();
            }
            return;
        }
        _hoverPreviewMasteryXp = vm.RemainingMasteryXp;
        _hoverPreviewEquipName = vm.NameZh;
        UpdateMasteryXpBarSegments();
    }

    private void MasteryFavoriteBtn_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (_hoverPreviewMasteryXp == 0) return;
        _hoverPreviewMasteryXp = 0;
        _hoverPreviewEquipName = null;
        UpdateMasteryXpBarSegments();
    }

    private void MasteryXpTrack_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateMasteryXpBarSegments();

    private void UpdateMasteryXpBarSegments()
    {
        if (_mastery == null || MasteryXpTrack == null) return;
        double trackWidth = MasteryXpTrack.ActualWidth;
        if (trackWidth <= 1) return;

        if (!_mastery.HasMasteryXpEstimate)
        {
            double catalogRatio = _mastery.TotalCatalogCount > 0
                ? Math.Clamp((double)_mastery.TotalMasteredCount / _mastery.TotalCatalogCount, 0, 1)
                : 0;
            MasteryXpSolidFill.Width = trackWidth * catalogRatio;
            MasteryXpFavFill.Width = 0;
            MasteryXpFavFill.Visibility = Visibility.Collapsed;
            StopHoverXpBlink();
            return;
        }

        long span = Math.Max(1, _mastery.NextRankThresholdXp - _mastery.CurrentRankThresholdXp);
        long currentGained = Math.Max(0, _mastery.EstimatedMasteryXp - _mastery.CurrentRankThresholdXp);
        double solidRatio = Math.Clamp((double)currentGained / span, 0, 1);

        long favXp = ComputeFavoritedRemainingMasteryXp();
        double favRatio = Math.Clamp((double)favXp / span, 0, Math.Max(0, 1 - solidRatio));

        double hoverRatio = _hoverPreviewMasteryXp > 0
            ? Math.Clamp((double)_hoverPreviewMasteryXp / span, 0, Math.Max(0, 1 - solidRatio - favRatio))
            : 0;

        MasteryXpSolidFill.Width = Math.Round(trackWidth * solidRatio, 1);

        if (favRatio > 0)
        {
            MasteryXpFavFill.Width = Math.Max(4, Math.Round(trackWidth * favRatio, 1));
            MasteryXpFavFill.Visibility = Visibility.Visible;
            MasteryXpFavFill.ToolTip = $"已收藏未精通装备可提供 +{favXp:N0} 精通经验";
        }
        else
        {
            MasteryXpFavFill.Width = 0;
            MasteryXpFavFill.Visibility = Visibility.Collapsed;
        }

        if (hoverRatio > 0)
        {
            MasteryXpHoverFill.Width = Math.Max(4, Math.Round(trackWidth * hoverRatio, 1));
            MasteryXpHoverFill.Visibility = Visibility.Visible;
            MasteryXpHoverFill.ToolTip = $"收藏「{_hoverPreviewEquipName}」并精通可增加 +{_hoverPreviewMasteryXp:N0} XP";
            var anim = new System.Windows.Media.Animation.DoubleAnimation
            {
                From = 1.0,
                To = 0.28,
                Duration = TimeSpan.FromMilliseconds(450),
                AutoReverse = true,
                RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever
            };
            MasteryXpHoverFill.BeginAnimation(UIElement.OpacityProperty, anim);
        }
        else
        {
            StopHoverXpBlink();
        }
    }

    private void StopHoverXpBlink()
    {
        MasteryXpHoverFill.BeginAnimation(UIElement.OpacityProperty, null);
        MasteryXpHoverFill.Opacity = 1.0;
        MasteryXpHoverFill.Width = 0;
        MasteryXpHoverFill.Visibility = Visibility.Collapsed;
    }

    private long ComputeFavoritedRemainingMasteryXp()
    {
        if (_mastery == null || _settings.MasteryFavorites.Count == 0) return 0;
        var favSet = new HashSet<string>(_settings.MasteryFavorites, StringComparer.OrdinalIgnoreCase);
        long total = 0;
        foreach (var prog in _mastery.QueryProgress("全部", "", "未精通"))
        {
            if (favSet.Contains(prog.Item.UniqueName))
                total += prog.RemainingMasteryXp;
        }
        return total;
    }

    internal bool IsMasteryFavorited(string? uniqueName) =>
        !string.IsNullOrWhiteSpace(uniqueName) &&
        _settings.MasteryFavorites.Any(x => x.Equals(uniqueName, StringComparison.OrdinalIgnoreCase));

    internal void ToggleMasteryFavorite(string? uniqueName)
    {
        if (string.IsNullOrWhiteSpace(uniqueName)) return;
        int idx = _settings.MasteryFavorites.FindIndex(x => x.Equals(uniqueName, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0)
            _settings.MasteryFavorites.RemoveAt(idx);
        else
            _settings.MasteryFavorites.Add(uniqueName);
        AppPaths.SaveSettings(_settings);
        Page15?.RefreshPlanner();
        if (!Page0.IsVisible) _masteryPageDirty = true;
        InvalidateInventoryPage();
        UpdateMasteryXpBarSegments();
    }

    private void InvCardBorder_Click(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject src)
        {
            // 若点击发生在按钮上，交由按钮自身逻辑处理
            for (DependencyObject? cur = src; cur != null && cur != sender; cur = VisualTreeHelper.GetParent(cur))
            {
                if (cur is System.Windows.Controls.Primitives.ButtonBase)
                    return;
            }
        }

        if (sender is not FrameworkElement fe || fe.Tag is not InventoryCardVm card)
            return;

        if (card.CategoryKind == "sets" && !string.IsNullOrEmpty(card.EquipmentEn))
        {
            var catItem = _mastery.FindCatalogByEnglishName(card.EquipmentEn) ?? new MasteryCatalogItem
            {
                NameEn = card.EquipmentEn,
                NameZh = card.TitleZh,
                Category = "Prime 装备",
                MaxRank = 30
            };
            OpenEquipmentDetailsModal(catItem, preselectPartNameZh: null);
            return;
        }

        var dlg = new ItemDetailsWindow(
            _market,
            _inventory,
            _dropCodex,
            _visuals,
            (item, qty) => OpenItemInRightMarketDrawerAsync(item, qty, card.SuggestedRank),
            JumpToDropCodex)
        {
            Owner = this
        };
        dlg.LoadSingleItem(
            card.TitleZh,
            card.TitleEn,
            card.CategoryKind switch { "mods" => "MOD", "arcanes" => "赋能", _ => "Prime 部件" },
            card.Slug,
            card.RawOwnedCount,
            card.IsVaulted,
            card.CategoryKind == "parts", card.SuggestedRank);
        _ = dlg.ShowSecondary();
    }

    private void OpenEquipmentDetailsModal(MasteryCatalogItem equip, string? preselectPartNameZh)
    {
        var prog = _mastery.QueryProgress("全部", equip.NameEn, "全部")
            .FirstOrDefault(p => p.Item.NameEn.Equals(equip.NameEn, StringComparison.OrdinalIgnoreCase));
        int curRank = prog?.CurrentRank ?? 0;
        bool isMastered = prog?.IsMastered ?? _mastery.IsEquipmentMasteredForPart(equip.NameEn);

        var dlg = new ItemDetailsWindow(
            _market,
            _inventory,
            _dropCodex,
            _visuals,
            (item, qty) => OpenItemInRightMarketDrawerAsync(item, qty, null),
            JumpToDropCodex)
        {
            Owner = this
        };
        if (Page8.IsVisible && IsGuideEquipment) dlg.SetGuidePool(_guidePool, _showResurgence);
        dlg.LoadEquipment(equip, curRank, isMastered, preselectPartNameZh);
        _ = dlg.ShowSecondary();
    }

    // ==================== 独立「🏆 精通助手」铸造式部件格渲染 ====================
    private void MasteryModeBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button btn || btn.Tag is not string mode) return;
        _activeMasteryMode = _activeMasteryMode == mode ? "全部" : mode;

        var buttons = new (System.Windows.Controls.Button Btn, string Key)[]
        {
            (MasteryModeUnmasteredBtn, "未精通"),
            (MasteryModeOwnedPartsBtn, "已有部件"),
            (MasteryModeLevelingBtn, "升级中"),
            (MasteryModeDoneBtn, "已精通"),
            (MasteryModePlatinumBtn, "按白金"),
            (MasteryModeUnvaultedBtn, "出库")
        };
        foreach (var (b, k) in buttons)
            b.Style = (Style)FindResource(_activeMasteryMode == k ? "SegPillActiveBtn" : "SegPillBtn");

        RefreshMasteryUi();
    }

    private async void RefreshMasteryPlatinumBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_priceSnapshot == null) return;
        if (_masteryPlatRefreshCts != null)
        {
            _masteryPlatRefreshCts.Cancel();
            return;
        }

        var unmastered = _mastery.QueryProgress("全部", "", "未精通");
        var slugs = new List<string>();
        foreach (var x in unmastered)
        {
            if (_inventory.IsEquipmentOwnedBuilt(x.Item.UniqueName)) continue;
            var profile = _inventory.BuildFullComponentProfile(x.Item);
            var nonRes = profile.Slots.Where(s => !s.IsResource).ToList();
            bool allTradable = nonRes.Count > 0 && nonRes.All(s => !string.IsNullOrWhiteSpace(s.PartSlug));
            if (allTradable)
            {
                var missing = nonRes.Where(s => s.OwnedTotalForCraft < s.RequiredCount).ToList();
                foreach (var m in missing)
                {
                    if (!string.IsNullOrWhiteSpace(m.PartSlug))
                        slugs.Add(m.PartSlug!);
                }
                if (missing.Count == nonRes.Count && !string.IsNullOrWhiteSpace(profile.SetSlug))
                    slugs.Add(profile.SetSlug!);
            }
            else if (_market.FindByEnglishName(x.Item.NameEn) is { Slug.Length: > 0 } direct &&
                     !direct.Tags.Any(t => t.Equals("relic", StringComparison.OrdinalIgnoreCase)) &&
                     !direct.Tags.Any(t => t.Equals("mod", StringComparison.OrdinalIgnoreCase)))
            {
                slugs.Add(direct.Slug);
            }
        }

        var cts = new CancellationTokenSource();
        _masteryPlatRefreshCts = cts;
        BtnRefreshMasteryPlatinum.Content = "停止刷新";
        MasteryPlatinumStatusText.Text = "正在准备限速刷新缺失部件 WFM 最低卖价…";
        try
        {
            int updated = await _priceSnapshot.RefreshSlugsAsync(
                slugs,
                forceRefresh: false,
                onProgress: (done, total) => Dispatcher.BeginInvoke(() =>
                {
                    if (total == 0)
                        MasteryPlatinumStatusText.Text = "所有缺失部件价格快照均在 30 分钟内已最新。";
                    else
                        MasteryPlatinumStatusText.Text = $"正在限速刷新缺失部件报价：{done} / {total}（自动避开 WFM 频控）…";
                }),
                ct: cts.Token);

            MasteryPlatinumStatusText.Text = updated > 0
                ? $"刷新完成：本次更新 {updated} 项部件报价，已按白金从低到高重排。"
                : "价格快照已最新，无需重复请求。";
            RefreshMasteryUi();
        }
        catch (OperationCanceledException)
        {
            MasteryPlatinumStatusText.Text = "已暂停刷新，已获取的报价已保存至本地快照。";
            RefreshMasteryUi();
        }
        finally
        {
            _masteryPlatRefreshCts = null;
            cts.Dispose();
            BtnRefreshMasteryPlatinum.Content = "刷新白金估价";
        }
    }

    private static readonly string[][] MasteryGroups = [
        ["战甲", "曲翼与机甲"], ["主武器", "副武器", "近战武器"], ["同伴与守护", "增幅器与滑板"]
    ];
    private int _masteryGroup = -1;

    private void MasteryGroup_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button button || !int.TryParse(button.Tag?.ToString(), out int index)) return;
        _masteryGroup = _masteryGroup == index ? -1 : index;
        var buttons = new[] { MasteryGroup1Button, MasteryGroup2Button, MasteryGroup3Button };
        for (int i = 0; i < buttons.Length; i++)
            buttons[i].Style = (Style)FindResource(i == _masteryGroup ? "SegPillActiveBtn" : "SegPillBtn");
        _suppressSettingEvents = true;
        if (_masteryGroup >= 0)
            MasteryCategoryCombo.ItemsSource = new[] { "全部" }.Concat(MasteryGroups[_masteryGroup]).ToArray();
        else
            MasteryCategoryCombo.ItemsSource = new[] { "全部" }.Concat(MasteryGroups.SelectMany(g => g)).ToArray();
        MasteryCategoryCombo.SelectedIndex = 0;
        _suppressSettingEvents = false;
        RefreshMasteryUi();
    }

    private void RefreshMasteryCardsInternal()
    {
        if (_mastery == null || MasteryCardsControl == null) return;
        _masteryPageDirty = false;
        UpdateSidebarAccountCard();

        double totalPct = _mastery.TotalCatalogCount > 0
            ? Math.Round(_mastery.TotalMasteredCount * 100.0 / _mastery.TotalCatalogCount, 1)
            : 0;
        MasterySummaryBadge.Text = string.IsNullOrEmpty(_mastery.DisplayName)
            ? $"已满级精通 {_mastery.TotalMasteredCount} / {_mastery.TotalCatalogCount} 件装备"
            : StreamerModeState.IsEnabled
                ? $"段位 MR.{_mastery.PlayerMasteryRank}  ·  已满级精通 {_mastery.TotalMasteredCount} / {_mastery.TotalCatalogCount} 件"
                : $"{_mastery.DisplayName} (段位 MR.{_mastery.PlayerMasteryRank})  ·  已满级精通 {_mastery.TotalMasteredCount} / {_mastery.TotalCatalogCount} 件";
        MasteryOverallPercentText.Text = _mastery.HasMasteryXpEstimate
            ? $"{_mastery.RankProgressPercent:0.0}%"
            : $"{totalPct:0.0}%";

        if (_mastery.HasMasteryXpEstimate)
        {
            MasteryXpDetailRow.Visibility = Visibility.Visible;
            string nextLabel = AccountMasteryService.FormatMasteryRankLabel(_mastery.PlayerMasteryRank + 1);
            long rem = _mastery.RemainingXpToNextRank;
            if (rem == 0)
            {
                MasteryRankXpText.Text = $"当前段位经验：{_mastery.EstimatedMasteryXp:N0} / {_mastery.NextRankThresholdXp:N0}  ·  已达到 {nextLabel} 升段条件！";
                MasteryRankEquivText.Text = "✅ 可立即升段测试";
            }
            else
            {
                int wfNeed = (int)Math.Ceiling(rem / 6000.0);
                int wpNeed = (int)Math.Ceiling(rem / 3000.0);
                MasteryRankXpText.Text = $"当前段位经验：{_mastery.EstimatedMasteryXp:N0} / {_mastery.NextRankThresholdXp:N0}（升至 {nextLabel} 还差 {rem:N0} XP）";
                MasteryRankEquivText.Text = $"约 {wfNeed} 件战甲 或 {wpNeed} 把武器";
            }
        }
        else
        {
            MasteryXpDetailRow.Visibility = Visibility.Collapsed;
        }
        UpdateMasteryXpBarSegments();

        var g1 = _mastery.GetGroupStats(MasteryGroups[0]);
        MasteryGroup1Pct.Text = $"{g1.Percent:0.0}%";
        MasteryGroup1Count.Text = $"已满级 {g1.Done} / {g1.Total}";

        var g2 = _mastery.GetGroupStats(MasteryGroups[1]);
        MasteryGroup2Pct.Text = $"{g2.Percent:0.0}%";
        MasteryGroup2Count.Text = $"已满级 {g2.Done} / {g2.Total}";

        var g3 = _mastery.GetGroupStats(MasteryGroups[2]);
        MasteryGroup3Pct.Text = $"{g3.Percent:0.0}%";
        MasteryGroup3Count.Text = $"已满级 {g3.Done} / {g3.Total}";

        var masteredIcon = (ImageSource)FindResource("IconMasteredLaurel");
        var unmasteredIcon = (ImageSource)FindResource("IconUnmasteredLaurel");
        var vaultedIcon = (ImageSource)FindResource("IconVaultedBadge");
        var unvaultedIcon = (ImageSource)FindResource("IconUnvaultedBadge");

        var cat = MasteryCategoryCombo.SelectedItem as string ?? "全部";
        var q = MasterySearchInput?.Text ?? "";
        var baseFilter = _activeMasteryMode is "已有部件" or "按白金"
            ? "未精通"
            : (_activeMasteryMode == "出库" ? "全部" : _activeMasteryMode);
        var items = _mastery.QueryProgress(cat, q, baseFilter);

        if (_masteryGroup >= 0)
            items.RemoveAll(x => !MasteryGroups[_masteryGroup].Contains(x.Item.Category));

        bool ownedOnly = _activeMasteryMode == "已有部件";
        bool platMode = _activeMasteryMode == "按白金";
        bool unvaultedMode = _activeMasteryMode == "出库";
        var profiles = items.Select(x =>
        {
            var profile = _inventory.BuildFullComponentProfile(x.Item);
            var slots = profile.Slots;
            bool built = _inventory.IsEquipmentOwnedBuilt(x.Item.UniqueName);
            var quote = _priceSnapshot != null && !x.IsMastered
                ? _priceSnapshot.EvaluateEquipment(x.Item, profile.SetSlug, slots, built)
                : new MasteryPlatinumQuote(false, false, 0, 0, null, false, "", "");
            return (x, profile, built, quote,
                complete: slots.Count(s => !s.IsResource && s.IsComplete), total: Math.Max(1, slots.Count(s => !s.IsResource)));
        });
        if (ownedOnly)
        {
            profiles = profiles.Where(p => p.complete > 0 || p.built)
                .OrderByDescending(p => p.complete >= p.total)
                .ThenByDescending(p => (double)p.complete / p.total)
                .ThenByDescending(p => p.complete);
        }
        else if (platMode)
        {
            profiles = profiles.Where(p => p.quote.IsBuyableWithPlatinum)
                .OrderBy(p => p.quote.EstimatedPlatinum.HasValue ? 0 : 1)
                .ThenBy(p => p.quote.EstimatedPlatinum ?? int.MaxValue)
                .ThenBy(p => p.quote.MissingPartCount)
                .ThenBy(p => p.x.Item.NameZh, StringComparer.Ordinal);
        }
        else if (unvaultedMode)
        {
            profiles = profiles.Where(p => p.profile.IsPrimeOrVaultable && !p.profile.Vaulted)
                .OrderBy(p => p.x.IsMastered)
                .ThenBy(p => p.x.Item.NameZh, StringComparer.Ordinal);
        }

        var profileList = profiles.ToList();
        MasteryPlatinumBar.Visibility = platMode ? Visibility.Visible : Visibility.Collapsed;
        if (platMode && _masteryPlatRefreshCts == null)
        {
            int priced = profileList.Count(p => p.quote.EstimatedPlatinum.HasValue);
            string snapTime = _priceSnapshot?.LastSnapshotUtc is { } utc
                ? $"上次快照 {utc.ToLocalTime():MM-dd HH:mm}"
                : "尚无本地价格快照";
            MasteryPlatinumStatusText.Text = $"共 {profileList.Count} 件可白金补齐（已估价 {priced} 件 · {snapTime}）· 仅计缺失部件最低卖价";
        }

        var favSet = new HashSet<string>(_settings.MasteryFavorites, StringComparer.OrdinalIgnoreCase);
        var vms = new List<MasteryCardVm>(profileList.Count);
        foreach (var (x, profile, ownedBuilt, quote, _, _) in profileList)
        {
            var (isPrimeOrVaultable, vaulted, setSlug, slots) = profile;
            var slotVms = slots.Select(s => BuildSlotVm(s, x.Item, x.Item.NameEn)).ToList();
            var vm = new MasteryCardVm
            {
                CatalogItem = x.Item,
                CurrentRank = x.CurrentRank,
                IsMastered = x.IsMastered,
                RemainingMasteryXp = x.RemainingMasteryXp,
                IsFavorited = favSet.Contains(x.Item.UniqueName),
                NameZh = x.Item.NameZh,
                FullTitleTip = $"{x.Item.NameZh} ({x.Item.NameEn}) · 点击查看组件出处与市场交易",
                XpBadge = x.IsMastered ? "✔ 已满级" : $"+{x.RemainingMasteryXp:N0} XP",
                XpColorBrush = x.IsMastered ? BrushGreen : BrushCyan,
                CategoryAndRankText = $"{x.Item.Category}  ·  Lv.{x.CurrentRank}/{x.Item.MaxRank}",
                MasteryIcon = x.IsMastered ? masteredIcon : unmasteredIcon,
                MasteryTip = x.IsMastered ? "已满级精通" : $"未满级精通 ({x.CurrentRank}/{x.Item.MaxRank})",
                OwnedBuiltVisibility = ownedBuilt ? Visibility.Visible : Visibility.Collapsed,
                VaultIcon = isPrimeOrVaultable ? (vaulted ? vaultedIcon : unvaultedIcon) : null,
                VaultTip = vaulted ? "已入库 (Vaulted)" : "当前出库 (Unvaulted)",
                PlatinumBadgeText = quote.IsBuyableWithPlatinum ? quote.BadgeText : "",
                PlatinumBadgeBrush = quote.IsAlreadyComplete ? BrushGreen : (quote.EstimatedPlatinum.HasValue ? BrushGold : BrushMuted),
                PlatinumBadgeTip = quote.TooltipText,
                ComponentSlots = slotVms,
                ImageLoader = onLoaded => _visuals.GetImmediateOrCachedImage(setSlug, x.Item.NameEn, onLoaded)
            };
            vms.Add(vm);
        }
        MasteryCardsControl.ItemsSource = vms;
        BtnMasteryShowAll.Visibility = Visibility.Collapsed;
    }

    // ==================== 右侧常驻侧边栏 ====================
    private void ToggleRightDrawer_Click(object sender, RoutedEventArgs e)
    {
        _rightDrawerCollapsed = !_rightDrawerCollapsed;
        RightDrawerCol.Width = _rightDrawerCollapsed ? new GridLength(0) : new GridLength(UiScaleManager.Current.RightDrawerWidth);
        RightDrawerBorder.Visibility = _rightDrawerCollapsed ? Visibility.Collapsed : Visibility.Visible;
        BtnToggleRightDrawer.Content = _rightDrawerCollapsed ? "展开抽屉" : "收起抽屉";
    }

    private void SwitchRightDrawerTab(int tabIdx, bool auctions = false)
    {
        if (!auctions && RivenAuctionPanel.Visibility == Visibility.Visible)
        {
            _auctionRequest++;
            _continuousGrade = false;
            RivenOutputBox.ItemsSource = null;
        }
        RivenAuctionPanel.Visibility = Visible(auctions);
        RivenRefPrice.Visibility = RivenRefOffers.Visibility = Visible(!auctions);
        if (_rightDrawerCollapsed)
        {
            _rightDrawerCollapsed = false;
            RightDrawerCol.Width = new GridLength(UiScaleManager.Current.RightDrawerWidth);
            RightDrawerBorder.Visibility = Visibility.Visible;
            BtnToggleRightDrawer.Content = "收起抽屉";
        }

        UIElement[] bodies = { SidePanelTimers, SidePanelFissures, SidePanelMarket, SidePanelStanding };
        System.Windows.Controls.Button[] btns = { SideTabTimersBtn, SideTabFissuresBtn, SideTabMarketBtn, SideTabStandingBtn };
        if (tabIdx < 0 || tabIdx >= bodies.Length) tabIdx = 0;
        if (tabIdx == 3) RefreshStandingSidebar();
        for (int i = 0; i < bodies.Length; i++)
        {
            bodies[i].Visibility = Visible(i == tabIdx && !auctions);
            btns[i].Style = (Style)FindResource(i == tabIdx ? "DrawerTabActiveBtn" : "DrawerTabBtn");
        }
    }

    private void SideDrawerTab_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button btn || !int.TryParse(btn.Tag?.ToString(), out int idx)) return;
        SwitchRightDrawerTab(idx);
        if (_settings.RightDrawerTab == idx) return;
        _settings.RightDrawerTab = idx;
        AppPaths.SaveSettings(_settings);
    }

    private void OpenFissureSettings_Click(object sender, RoutedEventArgs e)
    {
        SwitchToTab(7);
        SettingsTabs.SelectedItem = WatchNoticeTab;
    }

    private void OpenMyOrdersPage_Click(object sender, RoutedEventArgs e)
    {
        _pendingScreenMarketQuote = null;
        OrderManager.OpenOwnOrders(QuickOrderSideCombo.SelectedIndex == 1);
        SwitchToTab(3);
    }

    public async Task OpenItemInRightMarketDrawerAsync(MarketItemEntry item, int suggestedQty = 1, int? suggestedRank = null,
        MarketPriceResult? capturedQuote = null, bool refreshing = false)
    {
        _pendingScreenSidebarQuote = null;
        SwitchRightDrawerTab(2);
        MarketCandidatesBox.Visibility = Visibility.Collapsed;
        _activeQuoteItem = item;
        _activeQuoteResult = null;
        MarketOrdersBox.ItemsSource = null;
        MarketOrdersBox.Tag = null;
        BtnQuoteSideSell.Content = "在线卖单";
        BtnQuoteSideBuy.Content = "在线求购";
        _sideQuotedAt = null;
        _sideRefreshAfter = refreshing ? Environment.TickCount64 + 3000 : 0;
        if (!refreshing || QuickOrderPriceBox.Text == _suggestedSidePrice) QuickOrderPriceBox.Clear();
        _suggestedSidePrice = null;
        MarketSearchInput.Text = item.NameZh;
        StopFilter(MarketSearchInput);
        SideQuoteTitleText.Text = $"{item.NameZh} ({item.NameEn})";
        MarketPriceHeader.Text = "正在查询实时买卖盘报价…";

        if (!refreshing) QuickOrderQtyBox.Text = Math.Max(1, suggestedQty).ToString();
        if (item.MaxRank.HasValue && item.MaxRank.Value > 0)
        {
            QuickOrderRankPanel.Visibility = Visibility.Visible;
            QuickOrderRankBox.Text = Math.Clamp(suggestedRank ?? 0, 0, item.MaxRank.Value).ToString();
        }
        else
        {
            QuickOrderRankPanel.Visibility = Visibility.Collapsed;
            QuickOrderRankBox.Text = "0";
        }
        QuickPostFeedbackText.Visibility = Visibility.Collapsed;

        await SideHistory.LoadQuoteAsync(_market, item, suggestedRank, res =>
        {
            _activeQuoteResult = res;
            _sideQuotedAt = res != null && capturedQuote == null ? DateTime.Now : null;
            if (res is { LowestPlatinum: > 0 })
            {
                if (string.IsNullOrWhiteSpace(QuickOrderPriceBox.Text))
                {
                    QuickOrderPriceBox.Text = res.LowestPlatinum.ToString();
                    _suggestedSidePrice = QuickOrderPriceBox.Text;
                }

            }
            RenderRightDrawerQuotes();
        }, capturedQuote: capturedQuote);
    }

    private void QuoteSideSell_Click(object sender, RoutedEventArgs e)
    {
        _quoteShowingBuyOrders = false;
        QuickOrderSideCombo.SelectedIndex = 0;
        RenderRightDrawerQuotes();
    }

    private void QuoteSideBuy_Click(object sender, RoutedEventArgs e)
    {
        _quoteShowingBuyOrders = true;
        QuickOrderSideCombo.SelectedIndex = 1;
        RenderRightDrawerQuotes();
    }

    private void RenderRightDrawerQuotes()
    {
        BtnQuoteSideSell.Style = (Style)FindResource(!_quoteShowingBuyOrders ? "SegPillActiveBtn" : "SegPillBtn");
        BtnQuoteSideBuy.Style = (Style)FindResource(_quoteShowingBuyOrders ? "SegPillActiveBtn" : "SegPillBtn");

        if (_activeQuoteItem == null)
            return;

        var res = _activeQuoteResult;
        if (res == null)
        {
            MarketPriceHeader.Text = "实时查价失败，请稍后点击搜索刷新";
            MarketOrdersBox.ItemsSource = null;
            MarketOrdersBox.Tag = null;
            BtnQuoteSideSell.Content = "在线卖单";
            BtnQuoteSideBuy.Content = "在线求购";
            return;
        }
        int minSell = res.LowestPlatinum;
        int maxBuy = res.HighestBuyPlatinum;
        BtnQuoteSideSell.Content = minSell > 0 ? $"卖单 · 最低 {minSell}p" : "在线卖单";
        BtnQuoteSideBuy.Content = maxBuy > 0 ? $"求购 · 最高 {maxBuy}p" : "在线求购";

        bool mastered = _mastery.IsEquipmentMasteredForPart(_activeQuoteItem.NameEn);
        var mastTag = mastered ? "已精通" : "未精通";
        var invHint = _inventory.GetOverlayHint(_activeQuoteItem);
        var stockText = _inventory.HasSnapshot ? $"库存 {invHint.TradableOwned}" : "";

        MarketPriceHeader.Text = string.Join("  ·  ", new[]
        {
            _sideQuotedAt?.ToString("HH:mm:ss") ?? "框选报价 · 点击搜索刷新",
            minSell > 0 ? $"最低卖 {minSell}p (均 {res!.Top5AvgPlatinum}p)" : "暂无卖单",
            _activeQuoteItem.Ducats > 0 ? $"{_activeQuoteItem.Ducats} 杜卡德" : null,
            stockText,
            mastTag
        }.Where(s => !string.IsNullOrEmpty(s)));

        var orders = _quoteShowingBuyOrders ? (res?.TopBuyOrders ?? new()) : (res?.TopOrders ?? new());
        if (orders.Count == 0)
        {
            MarketOrdersBox.ItemsSource = new[] { _quoteShowingBuyOrders ? "暂无在线求购单" : "暂无在线卖家报价" };
            MarketOrdersBox.Tag = null;
            return;
        }

        var roleText = _quoteShowingBuyOrders ? "买家" : "卖家";
        MarketOrdersBox.ItemsSource = orders.Take(5).Select(o =>
        {
            string seller = StreamerModeState.MaskSellerName(o.SellerName, OrderManager.AccountName, _mastery.DisplayName, _logWatcher.PlayerName);
            return $"{o.Platinum} 白金 (×{o.Quantity})  ·  {roleText}: {seller} [{o.Status}]  (双击复制 /w)";
        }).ToList();
        MarketOrdersBox.Tag = orders;
    }

    private async void QuickPostSubmit_Click(object sender, RoutedEventArgs e)
    {
        if (!OrderManager.Connected)
        {
            OpenMarketAccount_Click(sender, e);
            return;
        }

        if (_activeQuoteItem == null)
        {
            ShowQuickPostFeedback("请先从左侧库存点「交易 ➔」或在上方搜索物品。", isError: true);
            return;
        }

        if (!int.TryParse(QuickOrderPriceBox.Text, out int price) || price is < 1 or > 900000 ||
            !int.TryParse(QuickOrderQtyBox.Text, out int qty) || qty is < 1 or > 9999)
        {
            ShowQuickPostFeedback("单价应为 1–900000，数量应为 1–9999。", isError: true);
            return;
        }

        int.TryParse(QuickOrderRankBox.Text, out int rank);
        string side = QuickOrderSideCombo.SelectedIndex == 1 ? "buy" : "sell";
        var actionLabel = side == "sell" ? "出售" : "求购";

        var item = _activeQuoteItem;
        var account = OrderManager.AccountName;
        BtnQuickPostSubmit.IsEnabled = false;
        BtnQuickPostSubmit.Content = "核对状态…";
        try
        {
            var status = await OrderManager.ReadPresenceAsync();
            if (status == null || !OrderManager.Connected || account != OrderManager.AccountName)
            {
                ShowQuickPostFeedback("无法确认当前账号状态，请稍后重试。", true);
                return;
            }
            var title = $"{actionLabel}  ·  {item.NameZh}" + (QuickOrderRankPanel.IsVisible ? $"  ·  等级 {rank}" : "");
            var dialog = new QuickOrderDialog(title, price, qty, status == "invisible") { Owner = this };
            if (dialog.ShowDialog() != true) return;
            if (account != OrderManager.AccountName || !OrderManager.Connected) { ShowQuickPostFeedback("账号已变更，请重新确认。", true); return; }
            if (dialog.GoOnline && !await OrderManager.ChangePresenceAsync("ingame"))
            {
                ShowQuickPostFeedback("未能确认切换为游戏中，未发布挂单。", true);
                return;
            }
            if (account != OrderManager.AccountName || !OrderManager.Connected) { ShowQuickPostFeedback("账号已变更，请重新确认。", true); return; }
            BtnQuickPostSubmit.Content = "发布中…";
            var (ok, msg) = await OrderManager.QuickPostOrderAsync(item, side, price, qty, rank);
            ShowQuickPostFeedback(msg, isError: !ok);
        }
        finally
        {
            BtnQuickPostSubmit.IsEnabled = true;
            UpdateQuickPostLoginButtonText();
        }
    }

    private void ShowQuickPostFeedback(string text, bool isError)
    {
        QuickPostFeedbackText.Text = text;
        QuickPostFeedbackText.Foreground = isError
            ? (Brush)FindResource("AccentRed")
            : (Brush)FindResource("AccentGreen");
        QuickPostFeedbackText.Visibility = Visibility.Visible;
    }

    private void UpdateQuickPostLoginButtonText()
    {
        if (BtnQuickPostSubmit == null) return;
        BtnQuickPostSubmit.Content = OrderManager.Connected ? "🚀 立即发布挂单" : "🔑 登录 Market 后发布";
    }

    // ==================== 紫卡游戏内浮层预览与设置动作 ====================
    private void PreviewSingleRivenOverlay_Click(object sender, RoutedEventArgs e) =>
        _rivenOverlay.ShowPreviewDemo(OverlayPreviewScreen, dualRerollDemo: false);

    private void PreviewDualRivenOverlay_Click(object sender, RoutedEventArgs e) =>
        _rivenOverlay.ShowPreviewDemo(OverlayPreviewScreen, dualRerollDemo: true);

    private void OpenRelicSettings_Click(object sender, RoutedEventArgs e)
    {
        SwitchToTab(7);
        SettingsTabs.SelectedItem = RelicSyncTab;
    }

    private void OpenOwnedRelics_Click(object sender, RoutedEventArgs e) => SwitchToTab(13);

    private bool CheckAlecaInstallation()
    {
        if (!_settings.UseAlecaFrame || AlecaClient.IsInstalled()) return true;
        new AlecaNoticeWindow { Owner = this }.ShowDialog();
        if (IsVisible && WindowState != WindowState.Minimized) Activate();
        return false;
    }

    private bool ConfirmHelperDownload() =>
        _settings.UseAlecaFrame || WarframeApiHelper.IsInstalled() ||
        AppDialog.Show(this,
            $"同步库存需要组件 warframe-api-helper {WarframeApiHelper.Version}（约 0.9 MB）。\n它会读取游戏内存中的登录凭证，可能违反 Warframe 服务条款并导致账号受限，风险由您自行承担。\n\n现在下载并继续同步吗？",
            "缺少组件", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes;

    private bool ChooseInventorySource()
    {
        var dialog = new InventorySourceWindow(_settings.UseAlecaFrame) { Owner = this };
        if (dialog.ShowDialog() != true) return false;
        _settings.InventorySourceChosen = true;
        InvSourceCombo.SelectedIndex = dialog.UseAlecaFrame ? 1 : 0;
        AppPaths.SaveSettings(_settings);
        return true;
    }

    private void ManualSyncInventory_Click(object sender, RoutedEventArgs e)
    {
        if (!_settings.InventorySyncEnabled) return;
        if (_inventory.IsWaitingForLanding)
        {
            _inventory.CancelPendingSync();
            UpdateInventorySyncStatusOnly();
            return;
        }

        // 首次选择时已说明会下载组件，不再重复确认
        if (!(_settings.InventorySourceChosen ? ConfirmHelperDownload() : ChooseInventorySource())) return;
        if (!CheckAlecaInstallation()) return;
        _inventory.RequestManualSync();
        UpdateInventorySyncStatusOnly();
    }

    private void ReloadLocalCache_Click(object sender, RoutedEventArgs e)
    {
        bool ok = _inventory.ReloadLocalCacheNow(out var msg);
        InvSettingsStatus.Text = msg;
        UpdateInventoryUi();
        _toast.ShowResult(ok ? "✅ 已读取本机缓存" : "读取提示", msg, 860, 74, null, ok ? "#10B981" : "#F59E0B", 6);
    }

    private void ImportInventoryFile_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "选择 inventory.json 或 lastData.dat 快照文件",
            Filter = "库存快照 (*.dat;*.json)|*.dat;*.json|所有文件 (*.*)|*.*"
        };
        if (dlg.ShowDialog(this) != true) return;

        bool ok = _inventory.ImportFromFile(dlg.FileName, out var msg);
        InvSettingsStatus.Text = msg;
        UpdateInventoryUi();
        AppDialog.Show(this, msg, ok ? "库存导入成功" : "导入失败",
            MessageBoxButton.OK, ok ? MessageBoxImage.Information : MessageBoxImage.Warning);
    }

    private void ClearInventoryCache_Click(object sender, RoutedEventArgs e)
    {
        _inventory.ClearLocalCache();
        UpdateInventoryUi();
    }

    private void AutoInvSyncChk_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressSettingEvents) return;
        _settings.AutoInventorySyncEnabled = ChkAutoInvSync.IsChecked == true;
        AppPaths.SaveSettings(_settings);
        _inventory.ApplyAutoSyncSchedule(resetCountdown: true);
        UpdateInventorySyncStatusOnly();
    }

    private void AutoInvMinutesInput_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressSettingEvents || !int.TryParse(AutoInvMinutesInput.Text, out int mins) || mins < 5 || mins > 720)
            return;
        if (mins == _settings.AutoInventorySyncMinutes) return;
        _settings.AutoInventorySyncMinutes = mins;
        AppPaths.SaveSettings(_settings);
        _inventory.ApplyAutoSyncSchedule(resetCountdown: true);
    }

    private void AutoInvMinutesInput_LostFocus(object sender, RoutedEventArgs e) =>
        AutoInvMinutesInput.Text = _settings.AutoInventorySyncMinutes.ToString();

    private void RefreshChatRegionLabel() => ChatRegionLabel.Text =
        _settings.WhisperChatRegion == null ? "聊天区域 · 默认左下角" : "聊天区域 · 自定义";

    private void ResetChatRegion_Click(object sender, RoutedEventArgs e)
    {
        _settings.WhisperChatRegion = null;
        AppPaths.SaveSettings(_settings);
        RefreshChatRegionLabel();
    }

    private async void PickChatRegion_Click(object sender, RoutedEventArgs e)
    {
        WhisperAlertService.BringWarframeToForeground();
        for (int i = 0; i < 20 && !WhisperAlertService.IsWarframeInForeground(); i++) await Task.Delay(75);
        await Task.Delay(200);
        var game = WhisperAlertService.ForegroundGameWindow();
        if (!WhisperVision.TryClientArea(game, out var area))
        {
            AppDialog.Show(this, "请先打开游戏并展开聊天框，再进行框选。", "聊天区域");
            return;
        }
        using var selection = ScreenSelectionWindow.SelectFrozen(false, out var rect, "请框选聊天消息区域，包含发送者、物品和价格。按 ESC 取消");
        if (selection == null) return;
        Activate();
        var region = WhisperVision.Normalize(area, rect);
        if (region == null)
        {
            AppDialog.Show(this, "请在游戏窗口内框选完整的聊天消息区域。", "聊天区域");
            return;
        }
        _settings.WhisperChatRegion = region;
        AppPaths.SaveSettings(_settings);
        RefreshChatRegionLabel();
    }

    private void TestWhisperAlert_Click(object sender, RoutedEventArgs e) =>
        _whisperAlert.TriggerTestAlert();
}

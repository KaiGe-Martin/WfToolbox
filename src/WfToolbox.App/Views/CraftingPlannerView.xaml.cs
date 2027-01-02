using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using WfToolbox.App.Models;
using WfToolbox.App.Services;
using Brush = System.Windows.Media.Brush;

namespace WfToolbox.App.Views;

public sealed class PlannerFavoriteCardVm : INotifyPropertyChanged
{
    private ImageSource? _equipmentImage;
    private Func<Action<ImageSource>, ImageSource?>? _imageLoader;
    internal Func<Action<ImageSource>, ImageSource?>? ImageLoader { init => _imageLoader = value; }

    internal PlannerGoalSummary? Craft { get; init; }
    internal FarmingGoal? Goal { get; init; }
    internal long? Stock { get; init; }
    internal bool Done => Craft?.IsOwnedBuilt ?? (Goal!.Collected || Stock >= Goal.Target);
    internal string Key => Craft?.Equipment.UniqueName ?? Goal!.Key;
    internal string English => Craft?.Equipment.NameEn ?? Goal!.English;
    public Visibility StarVisibility => Craft != null ? Visibility.Visible : Visibility.Collapsed;
    public string NameZh { get; init; } = "";
    public string StatusText { get; init; } = "";
    public Brush StatusBrush { get; init; } = null!;
    public Brush CardBg { get; internal set; } = null!;
    public Brush CardBorder { get; internal set; } = null!;

    public ImageSource? VaultIcon { get; init; }
    public string VaultTip { get; init; } = "";
    public Visibility VaultBadgeVisibility => VaultIcon != null ? Visibility.Visible : Visibility.Collapsed;
    public Brush VaultBadgeBg { get; init; } = System.Windows.Media.Brushes.Transparent;
    public Brush VaultBadgeBorder { get; init; } = System.Windows.Media.Brushes.Transparent;
    public Thickness TitleRightMargin => VaultIcon != null ? new Thickness(0, 0, 22, 0) : new Thickness(0);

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

public sealed class PlannerSubMaterialVm
{
    public string NameZh { get; init; } = "";
    public string NameEn { get; init; } = "";
    public string CountText { get; init; } = "";
    public string Tooltip { get; init; } = "";
    public Brush ChipBg { get; init; } = null!;
    public Brush ChipBorder { get; init; } = null!;
    public Brush DotBrush { get; init; } = null!;
    public Brush NameBrush { get; init; } = null!;
    public Brush CountBrush { get; init; } = null!;
}

public sealed class PlannerRelicChipVm
{
    public string RelicNameZh { get; init; } = "";
    public string StockText { get; init; } = "";
    public string RelicQueryText { get; init; } = "";
    public string Tooltip { get; init; } = "";
    public Brush ChipBg { get; init; } = null!;
    public Brush ChipBorder { get; init; } = null!;
    public Brush NameBrush { get; init; } = null!;
    public Brush StockBrush { get; init; } = null!;
}

public sealed class PlannerMaterialRowVm : INotifyPropertyChanged
{
    private ImageSource? _materialImage;
    private Func<Action<ImageSource>, ImageSource?>? _imageLoader;
    internal Func<Action<ImageSource>, ImageSource?>? ImageLoader { init => _imageLoader = value; }

    private List<PlannerRelicChipVm> _visibleRelics = new();
    private string _moreRelicsText = "";
    private Visibility _hasMoreRelicsVisibility = Visibility.Collapsed;

    public IReadOnlyList<string> Grades { get; init; } = [];
    public AggregatedPlannerPart Data { get; init; } = null!;
    public string NameZh { get; init; } = "";
    public string GoalsSummaryText { get; init; } = "";
    public string GoalsTooltip { get; init; } = "";
    public string ProgressText { get; init; } = "";
    public double ProgressPercent { get; init; }
    public Brush ProgressBrush { get; init; } = null!;

    public bool IsTradable { get; init; }
    public bool IsPrimeRelicPart { get; init; }
    public string? RelicQueryText { get; init; }
    public Visibility TradablePriceVisibility => IsTradable ? Visibility.Visible : Visibility.Collapsed;
    public Visibility NonTradableVisibility => IsTradable ? Visibility.Collapsed : Visibility.Visible;
    public string PriceText { get; init; } = "";
    public Brush PriceBrush { get; init; } = null!;
    public string PriceTooltip { get; init; } = "";

    public List<PlannerSubMaterialVm> SubMaterials { get; init; } = new();
    public Visibility HasSubMaterialsVisibility => SubMaterials.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

    public List<PlannerRelicChipVm> AllRelics { get; init; } = new();
    public Visibility HasRelicsVisibility => AllRelics.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

    public List<PlannerRelicChipVm> VisibleRelics
    {
        get => _visibleRelics;
        private set
        {
            _visibleRelics = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(VisibleRelics)));
        }
    }

    public string MoreRelicsText
    {
        get => _moreRelicsText;
        private set
        {
            _moreRelicsText = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(MoreRelicsText)));
        }
    }

    public Visibility HasMoreRelicsVisibility
    {
        get => _hasMoreRelicsVisibility;
        private set
        {
            _hasMoreRelicsVisibility = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasMoreRelicsVisibility)));
        }
    }

    public void ApplyMaxVisibleRelics(int maxSlots)
    {
        if (AllRelics.Count == 0)
        {
            VisibleRelics = new List<PlannerRelicChipVm>();
            MoreRelicsText = "";
            HasMoreRelicsVisibility = Visibility.Collapsed;
            return;
        }

        if (AllRelics.Count <= maxSlots)
        {
            VisibleRelics = AllRelics;
            MoreRelicsText = "";
            HasMoreRelicsVisibility = Visibility.Collapsed;
        }
        else
        {
            int take = Math.Max(1, maxSlots - 1);
            int hidden = AllRelics.Count - take;
            VisibleRelics = AllRelics.Take(take).ToList();
            MoreRelicsText = $"+{hidden} 更多 ›";
            HasMoreRelicsVisibility = Visibility.Visible;
        }
    }

    public ImageSource? MaterialImage
    {
        get
        {
            if (_materialImage == null && _imageLoader != null)
            {
                var loader = _imageLoader;
                _imageLoader = null;
                _materialImage = loader(img => MaterialImage = img);
            }
            return _materialImage;
        }
        set
        {
            _imageLoader = null;
            _materialImage = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(MaterialImage)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

public partial class CraftingPlannerView : System.Windows.Controls.UserControl
{
    private static readonly Brush LightGreen = CreateFrozen(5, 150, 105), DarkGreen = CreateFrozen(108, 203, 95);
    private static readonly Brush LightEmeraldText = CreateFrozen(4, 120, 87), DarkEmeraldText = CreateFrozen(110, 231, 183);
    private static readonly Brush LightGold = CreateFrozen(180, 112, 9), DarkGold = CreateFrozen(247, 201, 72);
    private static readonly Brush LightAmber = CreateFrozen(180, 83, 9), DarkAmber = CreateFrozen(251, 191, 36);
    private static readonly Brush LightCyan = CreateFrozen(2, 132, 199), DarkCyan = CreateFrozen(118, 214, 198);
    private static readonly Brush LightSky = CreateFrozen(3, 105, 161), DarkSky = CreateFrozen(125, 211, 252);
    private static readonly Brush LightRose = CreateFrozen(185, 28, 28), DarkRose = CreateFrozen(252, 165, 165);
    private static readonly Brush LightMuted = CreateFrozen(100, 116, 139), DarkMuted = CreateFrozen(138, 150, 168);
    private static readonly Brush LightCardIdleBg = CreateFrozen(255, 255, 255), DarkCardIdleBg = CreateFrozen(21, 24, 30);
    private static readonly Brush LightCardIdleBorder = CreateFrozenAlpha(28, 15, 23, 42), DarkCardIdleBorder = CreateFrozenAlpha(28, 255, 255, 255);
    private static readonly Brush LightCardSelectedBg = CreateFrozenAlpha(26, 2, 132, 199), DarkCardSelectedBg = CreateFrozen(26, 44, 68);
    private static readonly Brush LightCardSelectedBorder = CreateFrozen(2, 132, 199), DarkCardSelectedBorder = CreateFrozen(96, 205, 255);

    private static readonly Brush LightMatOkBg = CreateFrozenAlpha(26, 5, 150, 105), DarkMatOkBg = CreateFrozenAlpha(128, 16, 42, 34);
    private static readonly Brush LightMatOkBorder = CreateFrozenAlpha(72, 5, 150, 105), DarkMatOkBorder = CreateFrozenAlpha(78, 52, 211, 153);
    private static readonly Brush LightMatOkName = CreateFrozen(15, 23, 42), DarkMatOkName = CreateFrozen(220, 233, 248);
    private static readonly Brush LightMatMissBg = CreateFrozenAlpha(24, 220, 38, 38), DarkMatMissBg = CreateFrozenAlpha(148, 64, 20, 26);
    private static readonly Brush LightMatMissBorder = CreateFrozenAlpha(78, 220, 38, 38), DarkMatMissBorder = CreateFrozenAlpha(122, 248, 113, 113);
    private static readonly Brush LightMatMissDot = CreateFrozen(220, 38, 38), DarkMatMissDot = CreateFrozen(248, 113, 113);
    private static readonly Brush LightMatMissName = CreateFrozen(153, 27, 27), DarkMatMissName = CreateFrozen(254, 205, 211);

    private static readonly Brush LightRelicUnvaultBg = CreateFrozenAlpha(24, 5, 150, 105), DarkRelicUnvaultBg = CreateFrozenAlpha(115, 16, 46, 38);
    private static readonly Brush LightRelicUnvaultBorder = CreateFrozenAlpha(78, 5, 150, 105), DarkRelicUnvaultBorder = CreateFrozenAlpha(98, 52, 211, 153);
    private static readonly Brush LightRelicVaultBg = CreateFrozenAlpha(22, 220, 38, 38), DarkRelicVaultBg = CreateFrozenAlpha(105, 50, 22, 28);
    private static readonly Brush LightRelicVaultBorder = CreateFrozenAlpha(72, 220, 38, 38), DarkRelicVaultBorder = CreateFrozenAlpha(82, 248, 113, 113);

    private static Brush BrushGreen => ThemeManager.IsLightTheme ? LightGreen : DarkGreen;
    private static Brush BrushEmeraldText => ThemeManager.IsLightTheme ? LightEmeraldText : DarkEmeraldText;
    private static Brush BrushGold => ThemeManager.IsLightTheme ? LightGold : DarkGold;
    private static Brush BrushAmber => ThemeManager.IsLightTheme ? LightAmber : DarkAmber;
    private static Brush BrushCyan => ThemeManager.IsLightTheme ? LightCyan : DarkCyan;
    private static Brush BrushSky => ThemeManager.IsLightTheme ? LightSky : DarkSky;
    private static Brush BrushRose => ThemeManager.IsLightTheme ? LightRose : DarkRose;
    private static Brush BrushMuted => ThemeManager.IsLightTheme ? LightMuted : DarkMuted;
    private static Brush BrushCardIdleBg => ThemeManager.IsLightTheme ? LightCardIdleBg : DarkCardIdleBg;
    private static Brush BrushCardIdleBorder => ThemeManager.IsLightTheme ? LightCardIdleBorder : DarkCardIdleBorder;
    private static Brush BrushCardSelectedBg => ThemeManager.IsLightTheme ? LightCardSelectedBg : DarkCardSelectedBg;
    private static Brush BrushCardSelectedBorder => ThemeManager.IsLightTheme ? LightCardSelectedBorder : DarkCardSelectedBorder;

    private static readonly Brush BrushVaultGreenBg = CreateFrozenAlpha(32, 16, 185, 129);
    private static readonly Brush BrushVaultGreenBorder = CreateFrozenAlpha(75, 52, 211, 153);
    private static readonly Brush BrushVaultRedBg = CreateFrozenAlpha(32, 239, 68, 68);
    private static readonly Brush BrushVaultRedBorder = CreateFrozenAlpha(75, 248, 113, 113);

    private static Brush BrushMatOkBg => ThemeManager.IsLightTheme ? LightMatOkBg : DarkMatOkBg;
    private static Brush BrushMatOkBorder => ThemeManager.IsLightTheme ? LightMatOkBorder : DarkMatOkBorder;
    private static Brush BrushMatOkName => ThemeManager.IsLightTheme ? LightMatOkName : DarkMatOkName;
    private static Brush BrushMatMissBg => ThemeManager.IsLightTheme ? LightMatMissBg : DarkMatMissBg;
    private static Brush BrushMatMissBorder => ThemeManager.IsLightTheme ? LightMatMissBorder : DarkMatMissBorder;
    private static Brush BrushMatMissDot => ThemeManager.IsLightTheme ? LightMatMissDot : DarkMatMissDot;
    private static Brush BrushMatMissName => ThemeManager.IsLightTheme ? LightMatMissName : DarkMatMissName;

    private static Brush BrushRelicUnvaultBg => ThemeManager.IsLightTheme ? LightRelicUnvaultBg : DarkRelicUnvaultBg;
    private static Brush BrushRelicUnvaultBorder => ThemeManager.IsLightTheme ? LightRelicUnvaultBorder : DarkRelicUnvaultBorder;
    private static Brush BrushRelicVaultBg => ThemeManager.IsLightTheme ? LightRelicVaultBg : DarkRelicVaultBg;
    private static Brush BrushRelicVaultBorder => ThemeManager.IsLightTheme ? LightRelicVaultBorder : DarkRelicVaultBorder;

    private AppSettings? _settings;
    private AccountMasteryService? _mastery;
    private LocalInventoryService? _inventory;
    private MarketService? _market;
    private WfmPriceSnapshotService? _priceSnapshot;
    private CraftingPlannerService? _planner;
    private ItemVisualService? _visuals;
    private Action<string>? _jumpToWiki;
    private Action<string>? _jumpToMyRelics;
    private Action<MarketItemEntry, int>? _openMarketDrawer;
    private Action<string>? _toggleFavorite;

    private string? _selectedKey;
    private bool _onlyNeeded = true;
    private bool _initialized;
    private bool _dirty = true;
    private System.Windows.Threading.DispatcherTimer? _searchDebounceTimer;
    private int _lastMaxRelicSlots = 3;
    private List<PlannerMaterialRowVm> _currentRows = new();
    private CancellationTokenSource? _autoPriceCts;

    public CraftingPlannerView()
    {
        InitializeComponent();
        MaterialSortCombo.ItemsSource = new[] { "按名称", "按缺口数量", "按关联目标数" };
        MaterialSortCombo.SelectedIndex = 0;
    }

    private static Brush CreateFrozen(byte r, byte g, byte b)
    {
        var br = new SolidColorBrush(System.Windows.Media.Color.FromRgb(r, g, b));
        br.Freeze();
        return br;
    }

    private static Brush CreateFrozenAlpha(byte a, byte r, byte g, byte b)
    {
        var br = new SolidColorBrush(System.Windows.Media.Color.FromArgb(a, r, g, b));
        br.Freeze();
        return br;
    }

    public void Initialize(
        AppSettings settings,
        AccountMasteryService mastery,
        LocalInventoryService inventory,
        MarketService market,
        WfmPriceSnapshotService priceSnapshot,
        CraftingPlannerService planner,
        ItemVisualService visuals,
        Action<string> jumpToWiki,
        Action<string> jumpToMyRelics,
        Action<MarketItemEntry, int> openMarketDrawer,
        Action<string> toggleFavorite, DropCodexService? codex = null)
    {
        _settings = settings;
        _mastery = mastery;
        _inventory = inventory;
        _market = market;
        _priceSnapshot = priceSnapshot;
        _planner = planner;
        _visuals = visuals;
        _jumpToWiki = jumpToWiki;
        _jumpToMyRelics = jumpToMyRelics;
        _openMarketDrawer = openMarketDrawer;
        _toggleFavorite = toggleFavorite;
        _codex = codex;
        if (codex != null && !codex.IsLoaded)
            _ = codex.IndexReady.ContinueWith(_ => Dispatcher.InvokeAsync(() =>
            {
                MarkDirty();
                if (IsVisible) RefreshIfDirty();
            }));
        foreach (string name in new[] { "全部", "战甲", "武器", "MOD", "赋能", "材料", "遗物", "其他" })
        {
            var tab = new System.Windows.Controls.Button { Content = name, Padding = new Thickness(11, 5, 11, 5),
                Margin = new Thickness(0, 2, 6, 2), Style = (Style)FindResource(name == _category ? "SegPillActiveBtn" : "SegPillBtn") };
            tab.Click += (_, _) => SelectCategory(name);
            GoalTabs.Children.Add(tab);
        }
        GoalFilter.ItemsSource = new[] { "全部", "未完成", "已完成" };
        GoalFilter.SelectedIndex = 0;
        _initialized = true;
        _dirty = true;
        if (IsVisible) RefreshPlanner();
    }

    public void MarkDirty() => _dirty = true;

    public void RefreshIfDirty()
    {
        if (_dirty) RefreshPlanner();
    }

    private int ComputeMaxRelicSlots(double containerWidth)
    {
        // 右侧卡片宽 = containerWidth - 滚动条(14) - 卡片左右内边距(24) - 右侧白金列(96) - 间隔(12) - “所属遗物”标签(56)
        double usable = (containerWidth > 100 ? containerWidth : 680) - 202;
        if (usable <= 120) return 1;
        // 每个遗物胶囊约 118px（含 6px 间距）
        return Math.Clamp((int)(usable / 118.0), 1, 6);
    }

    private void PartsContainerGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        int slots = ComputeMaxRelicSlots(e.NewSize.Width);
        if (slots == _lastMaxRelicSlots) return;
        _lastMaxRelicSlots = slots;
        foreach (var row in _currentRows)
            row.ApplyMaxVisibleRelics(slots);
    }

    private static string FormatCompactCount(int value)
    {
        if (value >= 1_000_000) return $"{value / 1_000_000.0:0.##}M";
        if (value >= 10_000) return $"{value / 1_000.0:0.#}K";
        return value.ToString("N0");
    }

    public void RefreshPlanner()
    {
        if (!_initialized || _settings == null || _mastery == null || _inventory == null ||
            _market == null || _priceSnapshot == null || _planner == null || _visuals == null)
            return;
        _dirty = false;

        var favUniqueNames = _settings.MasteryFavorites
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var goals = new List<PlannerGoalSummary>();
        foreach (var un in favUniqueNames)
        {
            var cat = _mastery.FindCatalogByUniqueName(un);
            if (cat == null) continue;
            goals.Add(_planner.BuildGoalSummary(cat, _settings.ManualCraftCheckedKeys));
        }

        var cards = new List<PlannerFavoriteCardVm>();
        if (_codex != null) WithStore(() => AddCollectionCards(cards));
        var vaultedIcon = TryFindResource("IconVaultedBadge") as ImageSource;
        var unvaultedIcon = TryFindResource("IconUnvaultedBadge") as ImageSource;

        cards.AddRange(goals.Select(g =>
        {
            int missingParts = g.Parts?.Count(p => p.OwnedCount < p.RequiredCount) ?? g.MissingMaterialTypes;
            int missingMats = g.Parts?.SelectMany(p => p.SubMaterials).Where(s => s.OwnedCount < s.RequiredCount)
                .Select(s => s.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count() ?? 0;

            string statusText = g.IsOwnedBuilt
                ? "✅ 已拥有成品"
                : g.TotalMaterialTypes == 0 ? "查看获取途径"
                : missingParts > 0
                    ? $"还差 {missingParts} 个部件"
                    : missingMats > 0
                        ? $"还差 {missingMats} 项材料"
                        : "✅ 材料已齐，可制造";
            var statusBrush = (g.IsOwnedBuilt || (g.TotalMaterialTypes > 0 && missingParts == 0 && missingMats == 0)) ? BrushGreen : BrushMuted;

            ImageSource? lockImg = g.IsPrimeOrVaultable ? (g.IsVaulted ? vaultedIcon : unvaultedIcon) : null;

            return new PlannerFavoriteCardVm
            {
                Craft = g,
                NameZh = g.Equipment.NameZh,
                StatusText = statusText,
                StatusBrush = statusBrush,
                VaultIcon = lockImg,
                VaultTip = g.IsVaulted ? "已入库 (Vaulted)" : "当前出库 (Unvaulted)",
                VaultBadgeBg = g.IsVaulted ? BrushVaultRedBg : BrushVaultGreenBg,
                VaultBadgeBorder = g.IsVaulted ? BrushVaultRedBorder : BrushVaultGreenBorder,
                ImageLoader = onLoaded => _visuals.GetImmediateOrCachedImage(g.SetSlug, g.Equipment.NameEn, onLoaded)
            };
        }));

        var scopeGoals = RenderTargets(cards, goals);
        if (scopeGoals.Count == 0) return;
        var aggregated = CraftingPlannerService.AggregatePartCards(scopeGoals);
        InventorySourceHint.Text = _inventory.HasSnapshot ? "已同步库存" : "库存未同步";
        InventorySourceHint.ToolTip = "点击材料查 Wiki，点击遗物直达我的遗物";

        IEnumerable<AggregatedPlannerPart> filtered = aggregated;
        if (_onlyNeeded)
            filtered = filtered.Where(p => !p.IsComplete);

        string q = (MaterialSearchBox.Text ?? "").Trim();
        if (!string.IsNullOrEmpty(q))
        {
            string qCompact = string.Concat(q.Where(c => !char.IsWhiteSpace(c)));
            bool Hit(string s) => s.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                                  string.Concat(s.Where(c => !char.IsWhiteSpace(c))).Contains(qCompact, StringComparison.OrdinalIgnoreCase);
            filtered = filtered.Where(p =>
                Hit(p.NameZh) || Hit(p.NameEn) || p.GoalNamesZh.Any(Hit) ||
                p.SubMaterials.Any(s => Hit(s.NameZh) || Hit(s.NameEn)));
        }

        string sortMode = MaterialSortCombo.SelectedItem as string ?? "按名称";
        filtered = sortMode switch
        {
            "按缺口数量" => filtered.OrderByDescending(p => p.MissingCount).ThenByDescending(p => p.HasMissingMaterials).ThenBy(p => p.NameZh, StringComparer.Ordinal),
            "按关联目标数" => filtered.OrderByDescending(p => p.GoalNamesZh.Count).ThenByDescending(p => p.MissingCount).ThenBy(p => p.NameZh, StringComparer.Ordinal),
            _ => filtered
        };

        _lastMaxRelicSlots = ComputeMaxRelicSlots(PartsContainerGrid.ActualWidth);
        var unpricedSlugs = new List<string>();
        var rows = filtered.Select(p =>
        {
            string goalsTip = $"关联目标（{p.GoalNamesZh.Count}）：\n" + string.Join("\n", p.GoalNamesZh.Select(x => "• " + x));
            bool tradable = !string.IsNullOrWhiteSpace(p.MarketSlug);
            int? unitPrice = tradable ? _priceSnapshot.GetLowestSell(p.MarketSlug) : null;
            if (tradable && !unitPrice.HasValue && !string.IsNullOrWhiteSpace(p.MarketSlug))
                unpricedSlugs.Add(p.MarketSlug!);

            string priceText;
            string priceTip;
            Brush priceBrush;
            if (!tradable)
            {
                priceText = "不可交易";
                priceTip = "该部件/蓝图不可在玩家间交易";
                priceBrush = BrushMuted;
            }
            else if (unitPrice is > 0)
            {
                int needQty = Math.Max(1, p.MissingCount);
                int totalP = unitPrice.Value * needQty;
                priceText = p.MissingCount > 1 ? $"{totalP}" : $"{unitPrice.Value}";
                priceTip = p.MissingCount > 1
                    ? $"WFM 最低卖价：{unitPrice.Value} 白金/个（缺 {p.MissingCount} 个共 {totalP} 白金）\n点击打开右侧市场查价与购买"
                    : $"WFM 最低卖价：{unitPrice.Value} 白金\n点击打开右侧市场查价与购买";
                priceBrush = BrushGold;
            }
            else
            {
                priceText = "—";
                priceTip = "正在获取或暂无报价，点击立即在右侧市场查询实时卖单";
                priceBrush = BrushMuted;
            }

            // 内嵌所需材料药丸（卡片上仅显示所需数量，绿足红缺；完整拥有/需要在鼠标提示中展示）
            var subVms = p.SubMaterials.Select(s =>
            {
                bool ok = s.OwnedCount >= s.RequiredCount;
                return new PlannerSubMaterialVm
                {
                    NameZh = s.NameZh,
                    NameEn = s.NameEn,
                    CountText = FormatCompactCount(s.RequiredCount),
                    Tooltip = $"{s.NameZh} ({s.NameEn})\n拥有：{s.OwnedCount:N0} / 需要：{s.RequiredCount:N0}（{(ok ? "已满足" : $"还差 {s.RequiredCount - s.OwnedCount:N0}")}）\n点击前往离线 Wiki 查看获取出处",
                    ChipBg = ok ? BrushMatOkBg : BrushMatMissBg,
                    ChipBorder = ok ? BrushMatOkBorder : BrushMatMissBorder,
                    DotBrush = ok ? BrushGreen : BrushMatMissDot,
                    NameBrush = ok ? BrushMatOkName : BrushMatMissName,
                    CountBrush = ok ? BrushEmeraldText : BrushRose
                };
            }).ToList();

            // Prime 所属遗物与库存
            var (isPrimeRelic, relicQuery, relicChips) = ResolvePrimeRelics(p);

            var row = new PlannerMaterialRowVm
            {
                Data = p,
                Grades = _market.GradesFor(p.MarketSlug),
                NameZh = p.NameZh,
                GoalsSummaryText = p.GoalNamesZh.Count == 1
                    ? $"1 个目标 · {p.GoalNamesZh[0]}"
                    : $"关联 {p.GoalNamesZh.Count} 个目标",
                GoalsTooltip = goalsTip,
                ProgressText = $"{p.OwnedCount:N0} / {p.TotalRequired:N0}",
                ProgressPercent = Math.Round(p.ProgressRatio * 100.0, 1),
                ProgressBrush = p.IsPartComplete ? BrushGreen : BrushCyan,
                IsTradable = tradable,
                IsPrimeRelicPart = isPrimeRelic,
                RelicQueryText = relicQuery,
                PriceText = priceText,
                PriceBrush = priceBrush,
                PriceTooltip = priceTip,
                SubMaterials = subVms,
                AllRelics = relicChips,
                ImageLoader = onLoaded => _visuals.GetImmediateOrCachedImage(p.MarketSlug, p.NameEn, onLoaded)
            };
            row.ApplyMaxVisibleRelics(_lastMaxRelicSlots);
            return row;
        }).ToList();

        _currentRows = rows;
        MaterialsListControl.ItemsSource = rows;
        EmptyMaterialsHint.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyMaterialsHint.Text = q.Length > 0 ? "未找到匹配的部件或材料。" :
            aggregated.Count == 0 ? "暂无制作配方，可切换到刷取出处。" :
            "所需部件与材料已集齐，点击「全部」查看清单。";

        if (unpricedSlugs.Count > 0 && IsVisible)
            _ = AutoFetchMissingPricesAsync(unpricedSlugs);
    }

    private (bool IsPrimeRelic, string? RelicQuery, List<PlannerRelicChipVm> Relics) ResolvePrimeRelics(AggregatedPlannerPart p)
    {
        if (_market == null || _inventory == null)
            return (false, null, new List<PlannerRelicChipVm>());

        if (!p.NameEn.Contains("Prime", StringComparison.OrdinalIgnoreCase) &&
            !p.NameZh.Contains("Prime", StringComparison.OrdinalIgnoreCase))
        {
            return (false, null, new List<PlannerRelicChipVm>());
        }

        string cleanZh = p.NameZh.Trim();
        string cleanZhNoBp = cleanZh.EndsWith(" 蓝图", StringComparison.Ordinal) && !cleanZh.EndsWith("Prime 蓝图", StringComparison.OrdinalIgnoreCase)
            ? cleanZh[..^3].Trim()
            : cleanZh;
        string cleanEn = p.NameEn.Trim();
        string cleanEnNoBp = cleanEn.EndsWith(" Blueprint", StringComparison.OrdinalIgnoreCase) && !cleanEn.EndsWith("Prime Blueprint", StringComparison.OrdinalIgnoreCase)
            ? cleanEn[..^10].Trim()
            : cleanEn;

        string? matchedPartZh = null;
        var matchedRelics = new List<(RelicInfoEntry Relic, long Stock, string Rarity)>();

        if (!string.IsNullOrWhiteSpace(p.MarketSlug))
        {
            var bySlug = _market.RelicsForPart(p.MarketSlug!);
            if (bySlug.Count > 0)
            {
                matchedPartZh = cleanZh;
                foreach (var r in bySlug)
                {
                    var rw = r.Rewards.FirstOrDefault(w => _market.ResolvePartItem(w.PartEn)?.Slug?.Equals(p.MarketSlug, StringComparison.OrdinalIgnoreCase) == true);
                    if (!string.IsNullOrEmpty(rw.PartZh)) matchedPartZh = rw.PartZh;
                    long stock = _inventory.HasSnapshot ? _inventory.GetOwnedRelicCount(r.EraEn, r.Code) : 0;
                    matchedRelics.Add((r, stock, rw.Rarity ?? ""));
                }
            }
        }

        if (matchedRelics.Count == 0)
        {
            foreach (var r in _market.Relics)
            {
                foreach (var w in r.Rewards)
                {
                    if (w.PartZh.Equals(cleanZh, StringComparison.OrdinalIgnoreCase) ||
                        w.PartZh.Equals(cleanZhNoBp, StringComparison.OrdinalIgnoreCase) ||
                        w.PartEn.Equals(cleanEn, StringComparison.OrdinalIgnoreCase) ||
                        w.PartEn.Equals(cleanEnNoBp, StringComparison.OrdinalIgnoreCase))
                    {
                        matchedPartZh ??= w.PartZh;
                        long stock = _inventory.HasSnapshot ? _inventory.GetOwnedRelicCount(r.EraEn, r.Code) : 0;
                        matchedRelics.Add((r, stock, w.Rarity));
                        break;
                    }
                }
            }
        }

        if (matchedRelics.Count == 0)
            return (false, null, new List<PlannerRelicChipVm>());

        string query = matchedPartZh ?? cleanZh;
        // 排序：出库优先、已持有库存多者优先，再按遗物名排序
        var chips = matchedRelics
            .OrderBy(x => x.Relic.Vaulted)
            .ThenByDescending(x => x.Stock)
            .ThenBy(x => x.Relic.FullNameZh, StringComparer.Ordinal)
            .Select(x => new PlannerRelicChipVm
            {
                RelicNameZh = x.Relic.FullNameZh,
                StockText = _inventory.HasSnapshot ? $"库存 {x.Stock}" : "未同步",
                RelicQueryText = query,
                Tooltip = $"{x.Relic.FullNameZh}（{(x.Relic.Vaulted ? "已入库" : "当前出库")}）· {x.Rarity}\n当前仓库持有：{x.Stock} 枚\n点击前往「我的遗物」查看详情或市场购买",
                ChipBg = x.Relic.Vaulted ? BrushRelicVaultBg : BrushRelicUnvaultBg,
                ChipBorder = x.Relic.Vaulted ? BrushRelicVaultBorder : BrushRelicUnvaultBorder,
                NameBrush = x.Relic.Vaulted ? BrushRose : BrushEmeraldText,
                StockBrush = x.Stock > 0 ? BrushSky : BrushMuted
            })
            .ToList();

        return (true, query, chips);
    }

    private async Task AutoFetchMissingPricesAsync(List<string> slugs)
    {
        if (_priceSnapshot == null) return;
        _autoPriceCts?.Cancel();
        var cts = new CancellationTokenSource();
        _autoPriceCts = cts;
        try
        {
            int updated = await _priceSnapshot.RefreshSlugsAsync(slugs.Take(20), forceRefresh: false, ct: cts.Token);
            if (updated > 0 && !cts.IsCancellationRequested)
                await Dispatcher.InvokeAsync(RefreshPlanner);
        }
        catch (OperationCanceledException) { }
        catch { }
    }

    private void FavoriteCard_Click(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject src)
        {
            for (DependencyObject? cur = src; cur != null && cur != sender; cur = VisualTreeHelper.GetParent(cur))
            {
                if (cur is System.Windows.Controls.Primitives.ButtonBase)
                    return;
            }
        }
        if (sender is not FrameworkElement fe || fe.Tag is not PlannerFavoriteCardVm vm) return;
        if (vm.Key == _selectedKey && !_combined) return;
        _selectedKey = vm.Key;
        ResetDetail();
        RefreshPlanner();
    }

    private void RemoveFavoriteBtn_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is not FrameworkElement fe || fe.Tag is not PlannerFavoriteCardVm vm) return;
        if (vm.Craft != null) _toggleFavorite?.Invoke(vm.Craft.Equipment.UniqueName);
    }

    private void MaterialModeBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button btn || btn.Tag is not string tag) return;
        _onlyNeeded = tag == "needed";
        BtnFilterNeededMaterials.Style = (Style)FindResource(_onlyNeeded ? "SegPillActiveBtn" : "SegPillBtn");
        BtnFilterAllMaterials.Style = (Style)FindResource(!_onlyNeeded ? "SegPillActiveBtn" : "SegPillBtn");
        RefreshPlanner();
    }

    private void MaterialFilter_Changed(object sender, EventArgs e)
    {
        if (_resetting) return;
        if (sender is System.Windows.Controls.TextBox)
        {
            SchedulePlannerSearch();
            return;
        }
        RefreshPlanner();
    }

    private void SchedulePlannerSearch()
    {
        _searchDebounceTimer ??= CreateDebounceTimer(180, RefreshPlanner);
        _searchDebounceTimer.Stop();
        _searchDebounceTimer.Start();
    }

    private static System.Windows.Threading.DispatcherTimer CreateDebounceTimer(int ms, Action action)
    {
        var timer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(ms)
        };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            action();
        };
        return timer;
    }

    private void MaterialPriceBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_market == null || sender is not FrameworkElement fe || fe.Tag is not PlannerMaterialRowVm row) return;
        if (string.IsNullOrWhiteSpace(row.Data.MarketSlug)) return;
        var item = _market.FindBySlug(row.Data.MarketSlug);
        if (item != null)
            _openMarketDrawer?.Invoke(item, Math.Max(1, row.Data.MissingCount));
    }

    private void MaterialDetailsBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.Tag is not PlannerMaterialRowVm row) return;
        string query = !string.IsNullOrWhiteSpace(row.Data.NameZh) ? row.Data.NameZh : row.Data.NameEn;
        _jumpToWiki?.Invoke(query);
    }

    private void SubMaterialPill_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is not FrameworkElement fe || fe.Tag is not PlannerSubMaterialVm mat) return;
        string query = !string.IsNullOrWhiteSpace(mat.NameZh) ? mat.NameZh : mat.NameEn;
        _jumpToWiki?.Invoke(query);
    }

    private void RelicChip_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is not FrameworkElement fe || fe.Tag is not PlannerRelicChipVm relic) return;
        if (!string.IsNullOrWhiteSpace(relic.RelicQueryText))
            _jumpToMyRelics?.Invoke(relic.RelicQueryText);
    }

    private void MoreRelicsBtn_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is not FrameworkElement fe || fe.Tag is not PlannerMaterialRowVm row) return;
        if (!string.IsNullOrWhiteSpace(row.RelicQueryText))
            _jumpToMyRelics?.Invoke(row.RelicQueryText);
    }
}

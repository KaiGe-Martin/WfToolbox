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

    public MasteryCatalogItem Equipment { get; init; } = null!;
    public string NameZh { get; init; } = "";
    public string StatusText { get; init; } = "";
    public Brush StatusBrush { get; init; } = null!;
    public Brush CardBg { get; init; } = null!;
    public Brush CardBorder { get; init; } = null!;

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

public sealed class PlannerMaterialRowVm : INotifyPropertyChanged
{
    private ImageSource? _materialImage;
    private Func<Action<ImageSource>, ImageSource?>? _imageLoader;
    internal Func<Action<ImageSource>, ImageSource?>? ImageLoader { init => _imageLoader = value; }

    public AggregatedPlannerMaterial Data { get; init; } = null!;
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
    public string DetailsLabel => IsPrimeRelicPart ? "查遗物 ›" : "详情 ›";
    public string DetailsTooltip => IsPrimeRelicPart
        ? "前往「我的遗物」查看持有遗物（若未持有则显示全部可出该部件的遗物并可点击购买）"
        : "前往离线 Wiki 查看材料/部件掉落来源";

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

public sealed class PlannerAddCandidateVm
{
    public MasteryCatalogItem Equipment { get; init; } = null!;
    public string NameZh { get; init; } = "";
    public string Category { get; init; } = "";
    public string ActionLabel { get; init; } = "";
    public Brush ActionBrush { get; init; } = null!;
}

public partial class CraftingPlannerView : System.Windows.Controls.UserControl
{
    private static readonly Brush BrushGreen = CreateFrozen(108, 203, 95);
    private static readonly Brush BrushGold = CreateFrozen(247, 201, 72);
    private static readonly Brush BrushCyan = CreateFrozen(118, 214, 198);
    private static readonly Brush BrushMuted = CreateFrozen(138, 150, 168);
    private static readonly Brush BrushCardIdleBg = CreateFrozen(20, 27, 42);
    private static readonly Brush BrushCardIdleBorder = CreateFrozen(36, 48, 70);
    private static readonly Brush BrushCardSelectedBg = CreateFrozen(26, 44, 68);
    private static readonly Brush BrushCardSelectedBorder = CreateFrozen(96, 205, 255);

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

    private string? _selectedGoalUniqueName;
    private bool _onlyNeeded = true;
    private bool _initialized;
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
        Action<string> toggleFavorite)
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
        _initialized = true;
        RefreshPlanner();
    }

    public void RefreshPlanner()
    {
        if (!_initialized || _settings == null || _mastery == null || _inventory == null ||
            _market == null || _priceSnapshot == null || _planner == null || _visuals == null)
            return;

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

        if (_selectedGoalUniqueName != null &&
            !goals.Any(g => g.Equipment.UniqueName.Equals(_selectedGoalUniqueName, StringComparison.OrdinalIgnoreCase)))
        {
            _selectedGoalUniqueName = null;
        }

        // 渲染左侧「我的收藏」卡片
        EmptyFavoritesHint.Visibility = goals.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        var favCards = goals.Select(g =>
        {
            bool selected = _selectedGoalUniqueName != null &&
                            g.Equipment.UniqueName.Equals(_selectedGoalUniqueName, StringComparison.OrdinalIgnoreCase);
            string statusText = g.IsOwnedBuilt
                ? "✅ 已拥有成品"
                : (g.MissingMaterialTypes == 0 ? "✅ 材料已齐，可制造" : $"还差 {g.MissingMaterialTypes} 种材料/部件");
            var statusBrush = (g.IsOwnedBuilt || g.MissingMaterialTypes == 0) ? BrushGreen : BrushMuted;

            return new PlannerFavoriteCardVm
            {
                Equipment = g.Equipment,
                NameZh = g.Equipment.NameZh,
                StatusText = statusText,
                StatusBrush = statusBrush,
                CardBg = selected ? BrushCardSelectedBg : BrushCardIdleBg,
                CardBorder = selected ? BrushCardSelectedBorder : BrushCardIdleBorder,
                ImageLoader = onLoaded => _visuals.GetImmediateOrCachedImage(g.SetSlug, g.Equipment.NameEn, onLoaded)
            };
        }).ToList();
        FavoritesListControl.ItemsSource = favCards;

        var selectedGoal = _selectedGoalUniqueName != null
            ? goals.FirstOrDefault(g => g.Equipment.UniqueName.Equals(_selectedGoalUniqueName, StringComparison.OrdinalIgnoreCase))
            : null;

        // 右侧聚合材料清单
        var scopeGoals = selectedGoal != null ? new List<PlannerGoalSummary> { selectedGoal } : goals;
        var aggregated = CraftingPlannerService.AggregateGoals(scopeGoals);

        int totalNeededTypes = aggregated.Count(m => !m.IsComplete);
        PlannerSummaryText.Text = goals.Count == 0
            ? "点击左侧「＋ 添加收藏」或在「精通助手」点星标添加目标"
            : $"已收藏 {goals.Count} 件装备 · 仍需获取 {totalNeededTypes} 种材料/部件";
        InventorySourceHint.Text = _inventory.HasSnapshot
            ? "进度已实时对接本地库存快照"
            : "未导入库存快照（同步 AlecaFrame 后自动显示实时数量）";

        IEnumerable<AggregatedPlannerMaterial> filtered = aggregated;
        if (_onlyNeeded)
            filtered = filtered.Where(m => !m.IsComplete);

        string q = (MaterialSearchBox.Text ?? "").Trim();
        if (!string.IsNullOrEmpty(q))
        {
            string qCompact = string.Concat(q.Where(c => !char.IsWhiteSpace(c)));
            bool Hit(string s) => s.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                                  string.Concat(s.Where(c => !char.IsWhiteSpace(c))).Contains(qCompact, StringComparison.OrdinalIgnoreCase);
            filtered = filtered.Where(m =>
                Hit(m.NameZh) || Hit(m.NameEn) || m.GoalNamesZh.Any(Hit));
        }

        string sortMode = MaterialSortCombo.SelectedItem as string ?? "按名称";
        filtered = sortMode switch
        {
            "按缺口数量" => filtered.OrderByDescending(m => m.MissingCount).ThenBy(m => m.NameZh, StringComparer.Ordinal),
            "按关联目标数" => filtered.OrderByDescending(m => m.GoalNamesZh.Count).ThenByDescending(m => m.MissingCount).ThenBy(m => m.NameZh, StringComparer.Ordinal),
            _ => filtered.OrderBy(m => m.NameZh, StringComparer.Ordinal)
        };

        var unpricedSlugs = new List<string>();
        var rows = filtered.Select(m =>
        {
            string goalsTip = $"关联目标（{m.GoalNamesZh.Count}）：\n" + string.Join("\n", m.GoalNamesZh.Select(x => "• " + x));
            bool tradable = !string.IsNullOrWhiteSpace(m.MarketSlug);
            int? unitPrice = tradable ? _priceSnapshot.GetLowestSell(m.MarketSlug) : null;
            if (tradable && !unitPrice.HasValue && !string.IsNullOrWhiteSpace(m.MarketSlug))
                unpricedSlugs.Add(m.MarketSlug!);

            string priceText;
            string priceTip;
            Brush priceBrush;
            if (!tradable)
            {
                priceText = "不可交易";
                priceTip = "该材料/蓝图不可在玩家间交易";
                priceBrush = BrushMuted;
            }
            else if (unitPrice is > 0)
            {
                int needQty = Math.Max(1, m.MissingCount);
                int totalP = unitPrice.Value * needQty;
                priceText = m.MissingCount > 1 ? $"{totalP}p ({unitPrice.Value}/个)" : $"{unitPrice.Value}p";
                priceTip = m.MissingCount > 1
                    ? $"WFM 最低卖价：{unitPrice.Value} 白金/个（缺 {m.MissingCount} 个共 {totalP} 白金）\n点击打开右侧市场查价与购买"
                    : $"WFM 最低卖价：{unitPrice.Value} 白金\n点击打开右侧市场查价与购买";
                priceBrush = BrushGold;
            }
            else
            {
                priceText = "查价中…";
                priceTip = "点击立即在右侧市场查询实时卖单";
                priceBrush = BrushMuted;
            }

            var (isPrimeRelic, relicQuery) = ResolvePrimeRelicInfo(m);

            return new PlannerMaterialRowVm
            {
                Data = m,
                NameZh = m.NameZh,
                GoalsSummaryText = m.GoalNamesZh.Count == 1
                    ? $"1 个目标 · {m.GoalNamesZh[0]}"
                    : $"关联 {m.GoalNamesZh.Count} 个目标",
                GoalsTooltip = goalsTip,
                ProgressText = $"{m.OwnedCount:N0} / {m.TotalRequired:N0}",
                ProgressPercent = Math.Round(m.ProgressRatio * 100.0, 1),
                ProgressBrush = m.IsComplete ? BrushGreen : BrushCyan,
                IsTradable = tradable,
                IsPrimeRelicPart = isPrimeRelic,
                RelicQueryText = relicQuery,
                PriceText = priceText,
                PriceBrush = priceBrush,
                PriceTooltip = priceTip,
                ImageLoader = onLoaded => _visuals.GetImmediateOrCachedImage(m.MarketSlug, m.NameEn, onLoaded)
            };
        }).ToList();

        MaterialsListControl.ItemsSource = rows;
        EmptyMaterialsHint.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyMaterialsHint.Text = goals.Count == 0
            ? "尚未收藏任何装备，请先在左侧添加收藏。"
            : (_onlyNeeded ? "当前收藏目标所需材料与部件已全部集齐！" : "未找到匹配的材料或部件。");

        if (AddFavoritePanel.Visibility == Visibility.Visible)
            RefreshAddCandidates();

        if (unpricedSlugs.Count > 0 && IsVisible)
            _ = AutoFetchMissingPricesAsync(unpricedSlugs);
    }

    private (bool IsPrimeRelic, string? RelicQuery) ResolvePrimeRelicInfo(AggregatedPlannerMaterial m)
    {
        if (_market == null) return (false, null);
        if (!m.NameEn.Contains("Prime", StringComparison.OrdinalIgnoreCase) &&
            !m.NameZh.Contains("Prime", StringComparison.OrdinalIgnoreCase))
        {
            return (false, null);
        }

        string cleanZh = m.NameZh.Trim();
        string cleanZhNoBp = cleanZh.EndsWith(" 蓝图", StringComparison.Ordinal) && !cleanZh.EndsWith("Prime 蓝图", StringComparison.OrdinalIgnoreCase)
            ? cleanZh[..^3].Trim()
            : cleanZh;
        string cleanEn = m.NameEn.Trim();
        string cleanEnNoBp = cleanEn.EndsWith(" Blueprint", StringComparison.OrdinalIgnoreCase) && !cleanEn.EndsWith("Prime Blueprint", StringComparison.OrdinalIgnoreCase)
            ? cleanEn[..^10].Trim()
            : cleanEn;

        foreach (var r in _market.Relics)
        {
            foreach (var w in r.Rewards)
            {
                if (w.PartZh.Equals(cleanZh, StringComparison.OrdinalIgnoreCase) ||
                    w.PartZh.Equals(cleanZhNoBp, StringComparison.OrdinalIgnoreCase) ||
                    w.PartEn.Equals(cleanEn, StringComparison.OrdinalIgnoreCase) ||
                    w.PartEn.Equals(cleanEnNoBp, StringComparison.OrdinalIgnoreCase))
                {
                    return (true, w.PartZh);
                }
            }
        }
        return (false, null);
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

    private void ToggleAddFavorite_Click(object sender, RoutedEventArgs e)
    {
        bool opening = AddFavoritePanel.Visibility != Visibility.Visible;
        AddFavoritePanel.Visibility = opening ? Visibility.Visible : Visibility.Collapsed;
        if (opening)
        {
            AddFavoriteSearchBox.Focus();
            RefreshAddCandidates();
        }
    }

    private void AddFavoriteSearch_Changed(object sender, TextChangedEventArgs e) => RefreshAddCandidates();

    private void RefreshAddCandidates()
    {
        if (_mastery == null || _settings == null) return;
        string q = (AddFavoriteSearchBox.Text ?? "").Trim();
        var favSet = new HashSet<string>(_settings.MasteryFavorites, StringComparer.OrdinalIgnoreCase);

        IEnumerable<MasteryCatalogItem> src = _mastery.Catalog;
        if (!string.IsNullOrEmpty(q))
        {
            string qCompact = string.Concat(q.Where(c => !char.IsWhiteSpace(c)));
            src = src.Where(c =>
                c.NameZh.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                c.NameEn.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                string.Concat(c.NameZh.Where(ch => !char.IsWhiteSpace(ch))).Contains(qCompact, StringComparison.OrdinalIgnoreCase) ||
                string.Concat(c.NameEn.Where(ch => !char.IsWhiteSpace(ch))).Contains(qCompact, StringComparison.OrdinalIgnoreCase));
        }
        else
        {
            src = _mastery.QueryProgress("全部", "", "未精通").Select(x => x.Item);
        }

        var list = src.Take(30).Select(c =>
        {
            bool fav = favSet.Contains(c.UniqueName);
            return new PlannerAddCandidateVm
            {
                Equipment = c,
                NameZh = c.NameZh,
                Category = c.Category,
                ActionLabel = fav ? "★ 已收藏" : "＋ 添加",
                ActionBrush = fav ? BrushGold : BrushCyan
            };
        }).ToList();
        AddFavoriteResultsList.ItemsSource = list;
    }

    private void AddFavoriteResult_Click(object sender, MouseButtonEventArgs e)
    {
        if (AddFavoriteResultsList.SelectedItem is not PlannerAddCandidateVm cand) return;
        _toggleFavorite?.Invoke(cand.Equipment.UniqueName);
        RefreshAddCandidates();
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
        string un = vm.Equipment.UniqueName;
        _selectedGoalUniqueName = string.Equals(_selectedGoalUniqueName, un, StringComparison.OrdinalIgnoreCase) ? null : un;
        RefreshPlanner();
    }

    private void RemoveFavoriteBtn_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is not FrameworkElement fe || fe.Tag is not PlannerFavoriteCardVm vm) return;
        _toggleFavorite?.Invoke(vm.Equipment.UniqueName);
    }

    private void MaterialModeBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button btn || btn.Tag is not string tag) return;
        _onlyNeeded = tag == "needed";
        BtnFilterNeededMaterials.Style = (Style)FindResource(_onlyNeeded ? "SegPillActiveBtn" : "SegPillBtn");
        BtnFilterAllMaterials.Style = (Style)FindResource(!_onlyNeeded ? "SegPillActiveBtn" : "SegPillBtn");
        RefreshPlanner();
    }

    private void MaterialFilter_Changed(object sender, EventArgs e) => RefreshPlanner();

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
        if (row.IsPrimeRelicPart && !string.IsNullOrWhiteSpace(row.RelicQueryText))
        {
            _jumpToMyRelics?.Invoke(row.RelicQueryText);
            return;
        }
        string query = !string.IsNullOrWhiteSpace(row.Data.NameZh) ? row.Data.NameZh : row.Data.NameEn;
        _jumpToWiki?.Invoke(query);
    }
}

using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using WfToolbox.App.Services;
using Brush = System.Windows.Media.Brush;
using MediaColor = System.Windows.Media.Color;

namespace WfToolbox.App.Views;

public class ModalComponentVm : INotifyPropertyChanged
{
    private ImageSource? _iconSource;
    public string? Slug { get; init; }
    public string TitleZh { get; init; } = "";
    public string TitleEn { get; init; } = "";
    public bool IsSetRow { get; init; }
    public bool IsResource { get; init; }
    public int OwnedCount { get; init; }
    public int RequiredCount { get; init; }
    public int Ducats { get; init; }
    public bool IsComplete => !IsSetRow && RequiredCount > 0 && OwnedCount >= RequiredCount;

    public ImageSource? IconSource
    {
        get => _iconSource;
        set
        {
            _iconSource = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IconSource)));
        }
    }

    public Visibility SetTagVisibility => IsSetRow ? Visibility.Visible : Visibility.Collapsed;
    public string? ComponentStock { get; init; }
    public string OwnedStatusText => ComponentStock ?? (IsSetRow
        ? (OwnedCount > 0 ? $"可凑整套 ×{OwnedCount}" : "整套交易")
        : (RequiredCount > 0
            ? $"{FormatCompactCount(OwnedCount)} / {RequiredCount} 已拥有{(IsComplete ? " ✔" : "")}"
            : $"已拥有 ×{FormatCompactCount(OwnedCount)}"));

    public Brush OwnedStatusBrush => (IsComplete || (IsSetRow && OwnedCount > 0))
        ? ModalBrushes.GreenText
        : ModalBrushes.MutedText;

    public Brush IconBoxBg => IsComplete ? ModalBrushes.SlotOwnedBg : ModalBrushes.SlotMissingBg;
    public Brush IconBoxBorder => IsComplete ? ModalBrushes.SlotOwnedBorder : ModalBrushes.SlotMissingBorder;

    public event PropertyChangedEventHandler? PropertyChanged;

    public static string FormatCompactCount(int n) =>
        n >= 1000 ? $"{Math.Round(n / 1000.0, 1):0.#}K" : n.ToString();
}

public class ModalDropRowVm : INotifyPropertyChanged
{
    private ImageSource? _sourceIcon;
    public ImageSource? SourceIcon
    {
        get => _sourceIcon;
        set { _sourceIcon = value; PropertyChanged?.Invoke(this, new(nameof(SourceIcon))); }
    }
    public string PlaceTitleZh { get; init; } = "";
    public IReadOnlyList<string> Grades { get; init; } = [];
    public string ChanceText { get; init; } = "";
    private List<RelicNodeRow>? _nodes;
    public List<RelicNodeRow>? Nodes
    {
        get => _nodes;
        set { _nodes = value; PropertyChanged?.Invoke(this, new(nameof(Nodes))); }
    }
    public event PropertyChangedEventHandler? PropertyChanged;
    public string NodeHeading => IsResurgence ? "本期兑换地点" : IsVaulted ? "已入库，无法掉落" : "刷取节点";
    public string? RelicEraEn { get; init; }
    public string? RelicCode { get; init; }
    public string? WikiKeyword { get; init; }
    public long OwnedRelicAmount { get; init; }
    public MarketItemEntry? MarketItem { get; init; }
    private string _price="查价中…";
    public string Price { get => _price; set { _price=value; PropertyChanged?.Invoke(this,new(nameof(Price))); } }
    public Visibility BuyVisibility => MarketItem!=null ? Visibility.Visible : Visibility.Collapsed;
    public bool IsRelicSource => !string.IsNullOrEmpty(RelicEraEn);
    public bool IsVaulted { get; init; }
    public Visibility BadgesVisibility => IsRelicSource ? Visibility.Visible : Visibility.Collapsed;
    public Visibility OwnedRelicVisibility => OwnedRelicAmount > 0 ? Visibility.Visible : Visibility.Collapsed;
    public string OwnedRelicText => $"我持有 ×{OwnedRelicAmount}";
    public bool IsResurgence { get; init; }
    public string VaultPillText => IsResurgence ? "本期重生" : IsVaulted ? "🔒 已入库" : "✅ 出库可刷";
    public Brush VaultPillBg => IsVaulted ? ModalBrushes.VaultBg : ModalBrushes.UnvaultBg;
    public Brush VaultPillBorder => IsVaulted ? ModalBrushes.VaultBorder : ModalBrushes.UnvaultBorder;
    public Brush VaultPillFg => IsVaulted ? ModalBrushes.GoldText : ModalBrushes.GreenText;
    public Brush RowBorderBrush => OwnedRelicAmount > 0 ? ModalBrushes.SlotOwnedBorder : ModalBrushes.SlotMissingBorder;
}

internal static class ModalBrushes
{
    public static readonly Brush GreenText = Freeze(134, 239, 172);
    public static readonly Brush GoldText = Freeze(253, 224, 71);
    public static readonly Brush MutedText = Freeze(148, 163, 184);
    public static readonly Brush SlotOwnedBg = FreezeA(210, 38, 74, 57);
    public static readonly Brush SlotOwnedBorder = Freeze(74, 222, 128);
    public static readonly Brush SlotMissingBg = FreezeA(210, 30, 36, 50);
    public static readonly Brush SlotMissingBorder = FreezeA(70, 255, 255, 255);
    public static readonly Brush VaultBg = FreezeA(70, 180, 83, 9);
    public static readonly Brush VaultBorder = FreezeA(140, 245, 158, 11);
    public static readonly Brush UnvaultBg = FreezeA(55, 16, 185, 129);
    public static readonly Brush UnvaultBorder = FreezeA(130, 52, 211, 153);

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

public partial class ItemDetailsWindow : Window
{
    private readonly MarketService _market;
    private readonly LocalInventoryService _inventory;
    private readonly DropCodexService _dropCodex;
    private readonly ItemVisualService _visuals;
    private readonly Func<MarketItemEntry, int, Task> _onOpenTrade;
    private readonly Action<string>? _onOpenWiki;

    private int _request;
    private int? _rank;
    private ModalDropRowVm? _expandedRelic;
    private string _wikiKeyword = "";
    private MarketItemEntry? _selectedTradeTarget;
    private int _selectedSuggestedQty = 1;

    public ItemDetailsWindow(
        MarketService market,
        LocalInventoryService inventory,
        DropCodexService dropCodex,
        ItemVisualService visuals,
        Func<MarketItemEntry, int, Task> onOpenTrade,
        Action<string>? onOpenWiki = null)
    {
        InitializeComponent();
        Closed += (_,_) => ++_request;
        _market = market;
        _inventory = inventory;
        _dropCodex = dropCodex;
        _visuals = visuals;
        _onOpenTrade = onOpenTrade;
        _onOpenWiki = onOpenWiki;
    }

    private IReadOnlyDictionary<string, int?>? _guidePool;
    private bool _resurgence;
    public void SetGuidePool(IReadOnlyDictionary<string, int?> pool, bool resurgence)
    {
        _guidePool = pool;
        _resurgence = resurgence;
    }

    public void LoadEquipment(
        MasteryCatalogItem equip,
        int currentRank,
        bool isMastered,
        string? preselectPartNameZh = null)
    {
        _wikiKeyword = equip.NameZh;
        HeaderTitleText.Text = equip.NameZh;
        HeaderCategoryBadge.Text = equip.Category;
        HeaderSubtitleText.Text = $"{equip.NameEn}  ·  当前等级 Lv.{currentRank}/{equip.MaxRank}";

        var (isPrimeOrVaultable, vaulted, setSlug, slots) = _inventory.BuildFullComponentProfile(equip);

        HeaderMasteryIcon.Source = (ImageSource)FindResource(isMastered ? "IconMasteredLaurel" : "IconUnmasteredLaurel");
        HeaderMasteryIcon.ToolTip = isMastered ? "该装备已满级精通" : $"尚未满级精通 ({currentRank}/{equip.MaxRank})";

        if (isPrimeOrVaultable)
        {
            HeaderVaultIcon.Visibility = Visibility.Visible;
            HeaderVaultIcon.Source = (ImageSource)FindResource(vaulted ? "IconVaultedBadge" : "IconUnvaultedBadge");
            HeaderVaultIcon.ToolTip = _resurgence ? "本期重生核桃包含该装备部件" : vaulted ? "已入库 (Vaulted)" : "当前出库可刷 (Unvaulted)";
        }
        else
        {
            HeaderVaultIcon.Visibility = Visibility.Collapsed;
        }

        HeaderItemImage.Source = _visuals.GetImmediateOrCachedImage(
            setSlug,
            equip.NameEn,
            loaded => HeaderItemImage.Source = loaded);

        var desc = _visuals.GetDescriptionZh(setSlug);
        ItemDescriptionText.Text = desc;
        DescBanner.Visibility = string.IsNullOrWhiteSpace(desc) ? Visibility.Collapsed : Visibility.Visible;

        var rows = new List<ModalComponentVm>();
        if (!string.IsNullOrEmpty(setSlug))
        {
            var setEntry = _market.FindBySlug(setSlug);
            int readySets = slots.Where(s => !s.IsResource && s.RequiredCount > 0).Select(s => s.OwnedTradable / s.RequiredCount).DefaultIfEmpty(0).Min();
            var setVm = new ModalComponentVm
            {
                Slug = setSlug,
                TitleZh = setEntry?.NameZh ?? $"{equip.NameZh} 一套",
                TitleEn = setEntry?.NameEn ?? $"{equip.NameEn} Set",
                IsSetRow = true,
                OwnedCount = readySets,
                RequiredCount = 0
            };
            setVm.IconSource = _visuals.GetImmediateOrCachedImage(setSlug, equip.NameEn, img => setVm.IconSource = img);
            rows.Add(setVm);
        }

        foreach (var s in slots)
        {
            var vm = new ModalComponentVm
            {
                Slug = s.PartSlug,
                TitleZh = s.PartNameZh,
                TitleEn = s.PartNameEn,
                IsResource = s.IsResource,
                OwnedCount = s.OwnedTotalForCraft,
                ComponentStock = s.ComponentStock,
                RequiredCount = s.RequiredCount,
                Ducats = s.Ducats
            };
            vm.IconSource = _visuals.GetImmediateOrCachedImage(s.PartSlug, s.PartNameEn, img => vm.IconSource = img);
            rows.Add(vm);
        }

        LeftCompCol.Width = new GridLength(295);
        LeftCompBorder.Visibility = Visibility.Visible;
        ComponentsCountText.Text = rows.Count.ToString();
        ComponentsListBox.ItemsSource = rows;

        // 优先定位用户点击的缺件，否则优先选中第一个尚未齐备的组件
        ModalComponentVm? targetSel = null;
        if (!string.IsNullOrWhiteSpace(preselectPartNameZh))
        {
            targetSel = rows.FirstOrDefault(r => r.TitleZh.Equals(preselectPartNameZh, StringComparison.OrdinalIgnoreCase));
        }
        if (_guidePool != null) targetSel ??= rows.FirstOrDefault(r => !r.IsSetRow && !r.IsResource && !r.IsComplete)
            ?? rows.FirstOrDefault(r => !r.IsSetRow && !r.IsResource);
        targetSel ??= rows.FirstOrDefault(r => !r.IsSetRow && !r.IsComplete) ?? rows.FirstOrDefault();
        ComponentsListBox.SelectedItem = targetSel;
    }

    public void LoadSingleItem(
        string titleZh,
        string titleEn,
        string categoryLabel,
        string? slug,
        int ownedCount,
        bool isVaulted,
        bool showVaultBadge, int? rank = null)
    {
        _rank=rank;
        _wikiKeyword = titleZh;
        HeaderTitleText.Text = titleZh;
        HeaderCategoryBadge.Text = categoryLabel;
        HeaderGrades.ItemsSource = _market.GradesFor(slug);
        ComponentHeader.Visibility = Visibility.Collapsed;
        ComponentActions.Children.Remove(BtnModalTrade);
        BtnModalTrade.Margin = new Thickness(0, 0, 8, 0);
        HeaderActions.Children.Insert(0, BtnModalTrade);
        HeaderSubtitleText.Text = $"{titleEn}  ·  当前持有 ×{ownedCount}";

        bool mastered = _market != null && titleEn.Contains("Prime", StringComparison.OrdinalIgnoreCase);
        HeaderMasteryIcon.Visibility = Visibility.Collapsed;
        if (showVaultBadge)
        {
            HeaderVaultIcon.Visibility = Visibility.Visible;
            HeaderVaultIcon.Source = (ImageSource)FindResource(isVaulted ? "IconVaultedBadge" : "IconUnvaultedBadge");
        }
        else
        {
            HeaderVaultIcon.Visibility = Visibility.Collapsed;
        }

        HeaderItemImage.Source = _visuals.GetImmediateOrCachedImage(slug, titleEn, img => HeaderItemImage.Source = img);
        var desc = _visuals.GetDescriptionZh(slug);
        ItemDescriptionText.Text = desc;
        DescBanner.Visibility = string.IsNullOrWhiteSpace(desc) ? Visibility.Collapsed : Visibility.Visible;

        LeftCompCol.Width = new GridLength(0);
        LeftCompBorder.Visibility = Visibility.Collapsed;

        var singleVm = new ModalComponentVm
        {
            Slug = slug,
            TitleZh = titleZh,
            TitleEn = titleEn,
            OwnedCount = ownedCount,
            RequiredCount = 0
        };
        singleVm.IconSource = _visuals.GetImmediateOrCachedImage(slug, titleEn, img => singleVm.IconSource = img);
        _ = PopulateSelectedComponentAsync(singleVm);
    }

    private async void ComponentsListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ComponentsListBox.SelectedItem is ModalComponentVm comp)
            await PopulateSelectedComponentAsync(comp);
    }

    private async Task PopulateSelectedComponentAsync(ModalComponentVm comp)
    {
        int request=++_request;
        _expandedRelic = null;
        SelectedCompTitle.Text = comp.TitleZh;
        SelectedCompImage.Source = comp.IconSource;
        SelectedCompMeta.Text = comp.IsSetRow
            ? "整套打包交易  ·  可直接在玩家市场买卖整套"
            : (comp.Ducats > 0
                ? $"{comp.OwnedStatusText}  ·  杜卡德价值 {comp.Ducats}"
                : comp.OwnedStatusText);

        var mktEntry = !string.IsNullOrEmpty(comp.Slug) ? _market.FindBySlug(comp.Slug) : null;
        _selectedTradeTarget = mktEntry;
        _selectedSuggestedQty = 1;

        if (mktEntry != null)
        {
            BtnModalTrade.Visibility = Visibility.Visible;
            int? cachedPlat = _market.GetCachedLowestPlatinum(mktEntry.Slug,_rank);
            BtnModalTrade.Content = cachedPlat.HasValue ? cachedPlat.Value.ToString() : "…";
        }
        else
        {
            BtnModalTrade.Visibility = Visibility.Collapsed;
        }

        // 构建出处列表（Where to find it）
        var dropRows = BuildDropLocations(comp);
        if (dropRows.Count == 0)
        {
            DropLocationsItemsControl.ItemsSource = null;
            NoDropsHintText.Text = comp.IsSetRow
                ? "整套可通过 Warframe.Market 与其他玩家直接交易；点击左侧任意具体组件即可查看它的遗物掉率或星图出处。"
                : _guidePool != null && !comp.IsResource ? "当前遗物池没有直接掉落这个部件的核桃。"
                : "本地掉落表中未列出直接怪物/遗物掉率（可能来自氏族道场实验室研发、商店蓝图或活动兑换，可点击右上角灰机 Wiki 查看）。";
            NoDropsHintText.Visibility = Visibility.Visible;
        }
        else
        {
            NoDropsHintText.Visibility = Visibility.Collapsed;
            DropLocationsItemsControl.ItemsSource = dropRows;
        }

        // 异步拉取实时最低白金价显示在 Trade 按钮上
        if (mktEntry != null)
        {
            var priceRes = await _market.FetchTopPriceAsync(mktEntry,_rank);
            if (request==_request)
            {
                BtnModalTrade.Content = priceRes != null && priceRes.LowestPlatinum > 0
                    ? priceRes.LowestPlatinum.ToString()
                    : "查价";
            }
        }
        foreach (var row in dropRows)
        {
            if (request!=_request) return;
            if (row.MarketItem is not {} relic) continue;
            var quote=await _market.FetchTopPriceAsync(relic);
            row.Price=quote==null ? "暂不可用" : quote.LowestPlatinum>0 ? $"{quote.LowestPlatinum} 白金" : "暂无卖单";
        }
    }

    private void BuySource_Click(object sender,RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button { Tag:ModalDropRowVm { MarketItem: {} item } } && Owner is MainWindow main)
        {
            Close();
            main.OpenRelicSellers(item);
        }
    }

    private List<ModalDropRowVm> BuildDropLocations(ModalComponentVm comp)
    {
        var list = new List<ModalDropRowVm>();
        if (comp.IsSetRow) return list;

        var codexIcon = (ImageSource)FindResource("IconEquipmentDefault");

        // 1. Prime 散件：检索包含该部件的全部虚空遗物（优先排列出库 + 仓库已有遗物！）
        string normEn = comp.TitleEn.EndsWith(" Blueprint", StringComparison.OrdinalIgnoreCase) &&
                        !comp.TitleEn.EndsWith("Prime Blueprint", StringComparison.OrdinalIgnoreCase)
            ? comp.TitleEn[..^" Blueprint".Length]
            : comp.TitleEn;

        var matchingRelics = _market.Relics
            .Where(r => _guidePool == null || _guidePool.ContainsKey(r.FullNameEn))
            .Select(r =>
            {
                var hit = r.Rewards.FirstOrDefault(rw =>
                    rw.PartEn.Equals(comp.TitleEn, StringComparison.OrdinalIgnoreCase) ||
                    rw.PartEn.Equals(normEn, StringComparison.OrdinalIgnoreCase) ||
                    rw.PartZh.Equals(comp.TitleZh, StringComparison.OrdinalIgnoreCase));
                return (Relic: r, Hit: hit);
            })
            .Where(x => !string.IsNullOrEmpty(x.Hit.PartEn))
            .Select(x =>
            {
                long owned = _inventory.GetOwnedRelicCount(x.Relic.EraEn, x.Relic.Code);
                string chance = x.Hit.Rarity.StartsWith("金")
                    ? "2% (光辉 10%)"
                    : (x.Hit.Rarity.StartsWith("银") ? "11% (光辉 20%)" : "25.33%");
                var row = new ModalDropRowVm
                {
                    PlaceTitleZh = $"{x.Relic.FullNameZh} 遗物 ({x.Relic.FullNameEn})",
                    Grades = [x.Hit.Rarity[..1]],
                    ChanceText = chance,
                    RelicEraEn = x.Relic.EraEn,
                    RelicCode = x.Relic.Code,
                    MarketItem = _market.FindByEnglishName(x.Relic.FullNameEn+" Relic"),
                    OwnedRelicAmount = owned,
                    IsResurgence = _resurgence,
                    IsVaulted = x.Relic.Vaulted
                };
                row.SourceIcon = _visuals.GetImmediateOrCachedImage(null, x.Relic.EraEn + " Relic", img => row.SourceIcon = img);
                return row;
            })
            .OrderByDescending(r => r.OwnedRelicAmount > 0)
            .ThenBy(r => r.IsVaulted)
            .ThenByDescending(r => r.OwnedRelicAmount)
            .ToList();

        list.AddRange(matchingRelics);
        if (list.Count > 0 || (_guidePool != null && !comp.IsResource))
            return list;

        // 2. 常规装备蓝图 / MOD / 赋能 / 奥罗金电池：检索本地 2,606 条万物出处库
        string[] queries =
        {
            comp.TitleZh,
            comp.TitleZh.EndsWith(" 蓝图") ? comp.TitleZh[..^3].Trim() : "",
            comp.TitleEn
        };

        foreach (var q in queries.Where(s => !string.IsNullOrWhiteSpace(s)).Distinct())
        {
            var hit = _dropCodex.Search(q, 5).FirstOrDefault(e =>
                e.NameZh.Equals(q, StringComparison.OrdinalIgnoreCase) ||
                e.NameEn.Equals(q, StringComparison.OrdinalIgnoreCase));

            if (hit != null && hit.Sources.Count > 0)
            {
                foreach (var src in hit.Sources.Take(18))
                {
                    bool isMat = src.Kind == "制作材料" && !string.IsNullOrWhiteSpace(src.Where);
                    bool isCredits = src.Kind == "制作费用" && src.Detail.Contains("现金");
                    string? wikiTarget = isMat ? src.Where.Trim() : (isCredits ? "现金" : null);
                    var row = new ModalDropRowVm
                    {
                        SourceIcon = codexIcon,
                        PlaceTitleZh = $"[{src.Kind}] {src.Where}",
                        ChanceText = wikiTarget != null ? $"{src.Detail}  · 查出处 ↗" : src.Detail,
                        WikiKeyword = wikiTarget
                    };
                    if (isMat)
                    {
                        row.SourceIcon = _visuals.GetImmediateOrCachedImage(null, src.Where.Trim(), img => row.SourceIcon = img);
                    }
                    else if (isCredits)
                    {
                        row.SourceIcon = _visuals.GetImmediateOrCachedImage(null, "现金", img => row.SourceIcon = img);
                    }
                    list.Add(row);
                }
                break;
            }
        }

        return list;
    }

    private void DropLocationRow_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button btn || btn.Tag is not ModalDropRowVm row)
            return;

        if (!row.IsRelicSource)
        {
            if (!string.IsNullOrWhiteSpace(row.WikiKeyword) && _onOpenWiki != null)
            {
                var kw = row.WikiKeyword;
                Close();
                _onOpenWiki(kw);
            }
            return;
        }

        var relicInfo = _market.Relics.FirstOrDefault(r =>
            r.EraEn.Equals(row.RelicEraEn, StringComparison.OrdinalIgnoreCase) &&
            r.Code.Equals(row.RelicCode, StringComparison.OrdinalIgnoreCase));
        if (relicInfo == null) return;

        bool collapse = _expandedRelic == row;
        if (_expandedRelic != null) _expandedRelic.Nodes = null;
        _expandedRelic = collapse ? null : row;
        if (collapse) return;
        row.Nodes = RelicNodeRow.ForRelic(relicInfo, _dropCodex, _resurgence, _guidePool?.GetValueOrDefault(relicInfo.FullNameEn));
        if (btn.Parent is FrameworkElement block)
        {
            block.UpdateLayout();
            block.BringIntoView();
        }
    }

    private async void BtnModalTrade_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedTradeTarget == null) return;
        var item = _selectedTradeTarget;
        int qty = _selectedSuggestedQty;
        Close();
        await _onOpenTrade(item, qty);
    }

    private void OpenWikiBtn_Click(object sender, RoutedEventArgs e)
    {
        DropCodexService.OpenInHuijiWiki(_wikiKeyword);
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
            DragMove();
    }

    private void Window_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
            Close();
    }

    private void CloseBtn_Click(object sender, RoutedEventArgs e) => Close();
}

using System.IO;
using System.Windows;
using System.Windows.Controls;
using WfToolbox.App.Models;
using WfToolbox.App.Services;
using Button = System.Windows.Controls.Button;
using Image = System.Windows.Controls.Image;
using Brush = System.Windows.Media.Brush;

namespace WfToolbox.App.Views;

public partial class CraftingPlannerView
{
    private DropCodexService? _codex;
    private readonly FarmingGoalStore _store = new(Path.Combine(AppPaths.ConfigDir, "farming_goals.json"));
    private HashSet<string> _collectionKeys = new(StringComparer.OrdinalIgnoreCase);
    internal event Action? CollectionChanged;
    internal bool IsTracked(FarmingGoal goal) => _collectionKeys.Contains(goal.Key);

    private string _category = "全部";
    private bool _combined, _craftRoutes, _resetting;
    private static readonly string[] Priorities = ["低", "普通", "高"];

    private static string EquipmentCategory(MasteryCatalogItem? item) => item?.Category switch
    {
        "战甲" => "战甲", "主武器" or "副武器" or "近战武器" => "武器", _ => "其他"
    };

    private string Category(FarmingGoal goal)
    {
        if (goal.Category != "装备与蓝图") return goal.Category switch
        {
            "资源与杂项" => "材料", "虚空遗物" => "遗物", "MOD" or "赋能" => goal.Category, _ => "其他"
        };
        string name = goal.English;
        var equipment = _mastery!.FindCatalogByEnglishName(name);
        if (equipment == null)
            equipment = _mastery.Catalog.Where(c => name.StartsWith(c.NameEn + " ", StringComparison.OrdinalIgnoreCase))
                .MaxBy(c => c.NameEn.Length);
        return EquipmentCategory(equipment);
    }

    private void ResetDetail()
    {
        _combined = _craftRoutes = false;
        _resetting = true;
        MaterialSearchBox.Clear();
        _resetting = false;
        PartsScroll.ScrollToTop();
        GoalScroll.ScrollToTop();
    }

    private void SelectCategory(string name, string? key = null)
    {
        _category = name;
        _selectedKey = key;
        foreach (Button tab in GoalTabs.Children)
            tab.Style = (Style)FindResource((string)tab.Content == name ? "SegPillActiveBtn" : "SegPillBtn");
        _resetting = true;
        GoalSearch.Clear();
        GoalFilter.SelectedIndex = 0;
        _resetting = false;
        ResetDetail();
        TargetScroll.ScrollToTop();
        RefreshPlanner();
        if (key != null)
            Dispatcher.InvokeAsync(() =>
            {
                if (_selectedKey != key) return;
                foreach (PlannerFavoriteCardVm item in FavoritesListControl.Items)
                    if (item.Key == key && FavoritesListControl.ItemContainerGenerator.ContainerFromItem(item) is FrameworkElement row)
                        row.BringIntoView();
            }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void GoalFilter_Changed(object sender, RoutedEventArgs e)
    {
        if (!_initialized || _resetting) return;
        ResetDetail();
        TargetScroll.ScrollToTop();
        RefreshPlanner();
    }

    private void Combined_Click(object sender, RoutedEventArgs e)
    {
        bool combine = !_combined;
        ResetDetail();
        _combined = combine;
        RefreshPlanner();
    }

    private void CraftRoutes_Click(object sender, RoutedEventArgs e)
    {
        _craftRoutes = !_craftRoutes;
        GoalScroll.ScrollToTop();
        RefreshPlanner();
    }

    private void NewGoal_Click(object sender, RoutedEventArgs e) => EditGoal(null);

    internal void EditGoal(FarmingGoal? initial)
    {
        WithStore(() =>
        {
            var editor = new FarmingGoalDialog(_codex!, _market!, _inventory!, _mastery!, _settings!.MasteryFavorites, _store.Read(), initial)
                { Owner = Window.GetWindow(this) };
            if (editor.ShowDialog() != true) return;
            if (editor.Equipment is { } equipment)
            {
                bool existing = _settings.MasteryFavorites.Contains(equipment.UniqueName, StringComparer.OrdinalIgnoreCase);
                if (!existing) _toggleFavorite!(equipment.UniqueName);
                SelectCategory(EquipmentCategory(equipment), equipment.UniqueName);
                if (existing && !IsVisible && Window.GetWindow(this) is MainWindow main) main.SwitchToTab(15);
            }
            else if (editor.Result is { } goal)
            {
                _store.Save(goal, replaceCustom: editor.ReplaceCustom);
                SelectCategory(Category(goal), goal.Key);
                CollectionChanged?.Invoke();
            }
        });
    }

    private void WithStore(Action action)
    {
        try { action(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidDataException)
        {
            if (IsVisible || Window.GetWindow(this)?.IsVisible == true)
                AppDialog.Show(Window.GetWindow(this), ex.Message, "无法读写目标");
        }
    }

    private void UpdateGoal(FarmingGoal goal, bool remove = false)
    {
        if (remove && AppDialog.Show(Window.GetWindow(this), $"从规划移除「{goal.Name}」？", "移除目标",
            MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        WithStore(() => { _store.Save(goal, remove); RefreshPlanner(); CollectionChanged?.Invoke(); });
    }

    private void AddCollectionCards(List<PlannerFavoriteCardVm> cards)
    {
        var goals = _store.Read();
        _collectionKeys = goals.Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var g in goals)
        {
            var item = _market!.FindByEnglishName(g.English);
            long? stock = g.Stock(_inventory!, item);
            bool done = g.Collected || stock >= g.Target;
            cards.Add(new PlannerFavoriteCardVm
            {
                Goal = g, NameZh = g.Name, Stock = stock,
                StatusText = done ? "✓ 已完成" : stock == null ? $"目标 {g.Target:N0} · 待同步" :
                    $"{stock:N0} / {g.Target:N0}   还差 {g.Target - stock:N0}",
                StatusBrush = done ? BrushEmeraldText : g.Priority == 2 ? BrushGold : BrushMuted,
                ImageLoader = loaded => g.Category == "自定义" ? TryFindResource("IconUnmasteredLaurel") as System.Windows.Media.ImageSource :
                    _visuals!.GetImmediateOrCachedImage(item?.Slug, g.English, loaded)
            });
        }
    }

    private List<PlannerGoalSummary> RenderTargets(List<PlannerFavoriteCardVm> cards, List<PlannerGoalSummary> crafts)
    {
        string q = GoalSearch.Text.Trim().Replace(" ", "");
        bool Matches(string name) => name.Replace(" ", "").Contains(q, StringComparison.OrdinalIgnoreCase);
        var visible = cards.Where(c =>
                (_category == "全部" || _category == (c.Craft != null ? EquipmentCategory(c.Craft.Equipment) : Category(c.Goal!))) &&
                (GoalFilter.SelectedIndex switch { 1 => !c.Done, 2 => c.Done, _ => true }) &&
                (q.Length == 0 || Matches(c.NameZh) || Matches(c.English)))
            .OrderBy(c => c.Done).ThenByDescending(c => c.Goal?.Priority ?? 1).ToList();
        var selected = visible.FirstOrDefault(c => c.Key == _selectedKey) ?? visible.FirstOrDefault();
        if (_selectedKey != selected?.Key) ResetDetail();
        _selectedKey = selected?.Key;
        foreach (var card in visible)
        {
            bool active = !_combined && card == selected;
            card.CardBg = active ? BrushCardSelectedBg : BrushCardIdleBg;
            card.CardBorder = active ? BrushCardSelectedBorder : BrushCardIdleBorder;
        }
        FavoritesListControl.ItemsSource = visible;
        EmptyFavoritesHint.Visibility = selected == null ? Visibility.Visible : Visibility.Collapsed;
        EmptyFavoritesHint.Text = q.Length > 0 ? "没有匹配的目标" : "暂无目标";
        EmptyDetail.Visibility = selected == null ? Visibility.Visible : Visibility.Collapsed;
        EmptyDetail.Text = q.Length > 0 || GoalFilter.SelectedIndex > 0 ? "试试其他名称或筛选条件" :
            "点击「＋ 添加目标」开始规划，也可以从 Wiki 或库存加入。";
        GoalRows.Children.Clear();
        bool craft = selected?.Craft != null;
        CraftHeader.Visibility = craft ? Visibility.Visible : Visibility.Collapsed;
        CraftPane.Visibility = craft && !_craftRoutes ? Visibility.Visible : Visibility.Collapsed;
        GoalScroll.Visibility = !craft || _craftRoutes ? Visibility.Visible : Visibility.Collapsed;
        if (selected == null) return [];

        List<PlannerGoalSummary> scope = [];
        if (selected.Craft != null)
        {
            var filtered = visible.Where(c => c.Craft != null).Select(c => c.Craft!).ToList();
            scope = _combined ? filtered : [selected.Craft];
            CraftTitle.Text = _combined ? $"合并清单 · {scope.Count} 件" : selected.NameZh;
            CraftTitle.ToolTip = CraftTitle.Text;
            BtnCombined.Visibility = filtered.Count > 1 || _combined ? Visibility.Visible : Visibility.Collapsed;
            BtnCombined.Style = (Style)FindResource(_combined ? "SegPillActiveBtn" : "SegPillBtn");
            BtnRoutes.Style = (Style)FindResource(_craftRoutes ? "SegPillActiveBtn" : "SegPillBtn");
            BtnRoutes.Content = _craftRoutes ? "返回清单" : "刷取出处";
            BtnRoutes.Visibility = _codex == null ? Visibility.Collapsed : Visibility.Visible;
            if (!_craftRoutes) return scope;
        }
        else
        {
            RenderCollection(selected);
            if (selected.Goal!.Category == "自定义") return [];
        }

        IEnumerable<FarmingNeed> Materials(IEnumerable<PlannerGoalSummary> equipment) =>
            CraftingPlannerService.AggregateGoals(equipment.Where(c => !c.IsOwnedBuilt))
                .Where(m => m.MissingCount > 0)
                .Select(m => new FarmingNeed(m.NameZh, _market!.FindBySlug(m.MarketSlug ?? "")?.NameEn ?? m.NameEn,
                    m.MissingCount, 1, string.Join("、", m.GoalNamesZh)));
        static FarmingNeed Need(PlannerFavoriteCardVm c) => new(c.NameZh, c.English,
            c.Goal!.Target - (c.Stock ?? 0), c.Goal.Priority, "收集", !c.Stock.HasValue);
        var needs = cards.Where(c => c.Goal != null && !c.Done && c.Goal.Category != "自定义").Select(Need).Concat(Materials(crafts));
        if (craft)
        {
            var focus = Materials(scope).ToList();
            foreach (var c in scope.Where(c => !c.IsOwnedBuilt && c.TotalMaterialTypes == 0))
                focus.Add(new(c.Equipment.NameZh, c.Equipment.NameEn, 1, 1, "装备"));
            RenderRoutes(needs, focus);
        }
        else
        {
            RenderRoutes(needs, [Need(selected)]);
        }
        return [];
    }

    private void RenderCollection(PlannerFavoriteCardVm selected)
    {
        var g = selected.Goal!;
        var item = _market!.FindByEnglishName(g.English);
        var price = _priceSnapshot!.GetLowestSell(item?.Slug);
        string detail = g.Collected ? "已确认收集" : selected.Stock == null ? $"目标 {g.Target:N0}  ·  库存待同步" :
            $"{(g.Manual.HasValue ? "手动" : "库存")}  {selected.Stock:N0} / {g.Target:N0}   ·   " +
            (selected.Done ? "已达成" : $"还差 {g.Target - selected.Stock:N0}");
        var tags = (g.Rank.HasValue ? $"R{g.Rank}  ·  按份数折算" : Category(g)) +
            (g.Priority == 1 ? "" : $"  ·  {Priorities[g.Priority]}优先级") +
            (price > 0 ? $"  ·  参考价 {price}p" : "");
        var actions = Card(g.Name, tags, detail + (g.Note.Length > 0 ? "\n" + g.Note : ""),
            selected.Done ? BrushEmeraldText : BrushSky, g.English, item?.Slug,
            selected.Done ? 1 : (double?)selected.Stock / g.Target);
        if (g.Category != "自定义") AddAction(actions, "Wiki", () => _jumpToWiki!(g.Name));
        if (g.Category == "虚空遗物") AddAction(actions, "我的遗物", () => _jumpToMyRelics!(g.Name.Replace(" 遗物", "")));
        if (item != null) AddAction(actions, "行情", () => _openMarketDrawer!(item, 1));
        AddAction(actions, "编辑", () => EditGoal(g));
        AddAction(actions, g.Collected ? "恢复跟踪" : "标记完成", () => UpdateGoal(g with { Collected = !g.Collected }));
        AddAction(actions, "移除", () => UpdateGoal(g, true));
    }

    private IEnumerable<DropSourceRecord> Sources(FarmingNeed need)
    {
        var entry = _codex!.FindExact(need.English);
        if (entry == null && _codex.FindExact(need.Name) is { } zh &&
            (need.English.Length == 0 || zh.NameEn.Equals(need.English, StringComparison.OrdinalIgnoreCase))) entry = zh;
        if (entry == null && need.English.EndsWith(" Blueprint", StringComparison.OrdinalIgnoreCase))
            entry = _codex.FindExact(need.English[..^10]);
        var foundRelic = false;
        if (entry != null)
        {
            foreach (var source in entry.Sources)
            {
                var relicName = source.Kind == "虚空遗物" ? _codex.FindExact(source.Target)?.NameEn ?? source.Target : null;
                if (relicName?.Split(' ') is [var era, var code, "Relic"])
                {
                    foundRelic = true;
                    var owned = _inventory!.GetOwnedRelicCount(era, code);
                    bool vaulted = source.Where.Contains("已入库") ||
                        _market!.Relics.Any(r => r.EraEn == era && r.Code == code && r.Vaulted);
                    if (owned <= 0 && vaulted && _inventory.HasSnapshot) continue;
                    yield return new DropSourceRecord { Kind = source.Kind, Where = source.Where,
                        Detail = source.Detail + (vaulted ? "  ·  已入库" : "") + (_inventory.HasSnapshot ? $"  ·  持有 {owned}" : "  ·  库存待同步") };
                }
                else yield return source;
            }
        }
        if (foundRelic) yield break;
        if (_market!.FindByEnglishName(need.English) is not { } item) yield break;
        foreach (var relic in _market.RelicsForPart(item.Slug))
        {
            var count = _inventory!.GetOwnedRelicCount(relic.EraEn, relic.Code);
            if (count <= 0 && relic.Vaulted && _inventory.HasSnapshot) continue;
            yield return new DropSourceRecord { Where = relic.FullNameZh, Kind = "开遗物",
                Detail = (relic.Vaulted ? "已入库  " : "") + (_inventory.HasSnapshot ? $"持有 {count}" : "库存待同步") };
        }
    }

    private void RenderRoutes(IEnumerable<FarmingNeed> needs, List<FarmingNeed> focus)
    {
        if (!_codex!.IsLoaded) { Hint("正在加载掉落资料…"); return; }
        if (focus.Count == 0) { Hint("当前清单没有待刷物品。"); return; }
        var missing = new List<FarmingNeed>();
        var routes = FarmingRoutes.Build(needs, n =>
        {
            var sources = Sources(n).Where(FarmingRoutes.Usable).ToList();
            if (sources.Count == 0 && focus.Any(f => f.Key.Equals(n.Key, StringComparison.OrdinalIgnoreCase))) missing.Add(n);
            return sources;
        }, focus);
        if (routes.Count > 0)
        {
            var routeHeading = new TextBlock
            {
                Text = "推荐任务与出处",
                FontWeight = FontWeights.Bold,
                Foreground = (Brush)FindResource("TextPrimary"),
                Margin = new Thickness(2, 6, 0, 10)
            };
            routeHeading.SetResourceReference(TextBlock.FontSizeProperty, UiScaleManager.FontSizeSectionTitleKey);
            GoalRows.Children.Add(routeHeading);
        }
        int shown = 0;
        void More()
        {
            foreach (var route in routes.Skip(shown).Take(20))
            {
                var main = route.Drops[0];
                string detail = _craftRoutes ? $"{main.Need.Name}  ·  {main.Need.Amount}  ·  {main.Detail}" : main.Detail;
                var actions = Card(route.Place, route.Hits > 1 ? $"同一出处 · {route.Hits} 项" : "",
                    detail, route.Hits > 1 ? BrushGold : (Brush)FindResource("TextPrimary"));
                if (_craftRoutes) AddAction(actions, "Wiki", () => _jumpToWiki!(main.Need.Name));
                if (_craftRoutes && route.Source == FarmSource.Relic)
                    AddAction(actions, "我的遗物", () => _jumpToMyRelics!(route.Place.Replace(" 遗物", "")));
                foreach (var drop in route.Drops.Skip(1))
                    AddAction(actions, $"{drop.Need.Name}  {drop.Need.Amount}", () => _jumpToWiki!(drop.Need.Name),
                        $"{drop.Detail}\n点击查看 Wiki");
                shown++;
            }
            if (shown < routes.Count)
            {
                var btn = new Button { Content = $"查看更多  ·  还剩 {routes.Count - shown} 处", Style = (Style)FindResource("ActionBtn") };
                btn.Click += (_, _) => { GoalRows.Children.Remove(btn); More(); };
                GoalRows.Children.Add(btn);
            }
        }
        More();
        foreach (var n in missing)
        {
            if (_craftRoutes)
                AddAction(Card(n.Name, "", "暂无可用出处", BrushMuted), "Wiki", () => _jumpToWiki!(n.Name));
            else if (_codex.FindExact(n.English)?.Sources.FirstOrDefault(s => s.Kind == "入库状态" && s.Where.Contains("已入库")) is { } status)
                Hint($"{status.Where}。{status.Detail}");
            else Hint("暂未收录可用出处，可在 Wiki 中查看物品详情。");
        }
    }

    private void Hint(string text) => GoalRows.Children.Add(new TextBlock { Text = text, Foreground = BrushMuted,
        TextWrapping = TextWrapping.Wrap, Margin = new Thickness(6, 6, 6, 12) });

    private WrapPanel Card(string title, string tags, string detail, Brush accent, string? english = null, string? slug = null, double? ratio = null)
    {
        var body = new DockPanel();
        GoalRows.Children.Add(new Border { Style = (Style)FindResource("CardBox"), Child = body,
            Margin = new Thickness(0, 0, 0, 8), Padding = new Thickness(14, 10, 14, 10) });
        if (!string.IsNullOrEmpty(english))
        {
            var icon = new Image { Width = 48, Height = 48, Margin = new Thickness(0, 0, 12, 0) };
            icon.Source = _visuals!.GetImmediateOrCachedImage(slug, english, img => icon.Source = img);
            body.Children.Add(icon);
        }
        var stack = new StackPanel();
        body.Children.Add(stack);
        var head = new WrapPanel();
        var titleBlock = new TextBlock
        {
            Text = title,
            TextWrapping = TextWrapping.Wrap,
            Foreground = accent,
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 0, 14, 0)
        };
        titleBlock.SetResourceReference(TextBlock.FontSizeProperty, english == null ? UiScaleManager.FontSizeCardTitleKey : UiScaleManager.FontSizeSectionTitleKey);
        head.Children.Add(titleBlock);
        head.Children.Add(new TextBlock { Text = tags, TextWrapping = TextWrapping.Wrap, Foreground = BrushMuted, VerticalAlignment = VerticalAlignment.Center });
        stack.Children.Add(head);
        var detailBlock = new TextBlock
        {
            Text = detail,
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 22,
            Foreground = (Brush)FindResource(english == null ? "TextSecondary" : "TextPrimary"),
            Margin = new Thickness(0, 4, 0, english == null ? 0 : 6)
        };
        detailBlock.SetResourceReference(TextBlock.FontSizeProperty, english == null ? UiScaleManager.FontSizeMetaKey : UiScaleManager.FontSizeBodyKey);
        stack.Children.Add(detailBlock);
        if (ratio.HasValue) stack.Children.Add(new System.Windows.Controls.ProgressBar { Maximum = 1, Value = Math.Min(1, ratio.Value),
            Foreground = accent, Background = BrushCardSelectedBg, BorderThickness = new Thickness(0), Height = 4, Margin = new Thickness(0,0,0,5) });
        var actions = new WrapPanel();
        stack.Children.Add(actions);
        return actions;
    }

    private void AddAction(WrapPanel actions, string text, Action run, string? tip = null)
    {
        var button = new Button { Content = text, ToolTip = tip, Style = (Style)FindResource("TradeBtn"), Padding = new Thickness(8,3,8,3), Margin = new Thickness(0,4,5,0) };
        button.Click += (_, _) => run();
        actions.Children.Add(button);
    }
}

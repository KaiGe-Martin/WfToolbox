using System.Windows;
using System.Windows.Controls;
using WfToolbox.App.Services;

namespace WfToolbox.App.Views;

public partial class FarmingGoalDialog : Window
{
    private readonly DropCodexService _codex;
    private readonly MarketService _market;
    private readonly LocalInventoryService _inventory;
    private readonly List<FarmingGoal> _existing;
    private readonly AccountMasteryService _mastery;
    private readonly IReadOnlyList<string> _favorites;
    internal MasteryCatalogItem? Equipment { get; private set; }
    internal FarmingGoal? ReplaceCustom { get; private set; }
    private FarmingGoal? _selected;
    internal FarmingGoal? Result { get; private set; }

    internal FarmingGoalDialog(DropCodexService codex, MarketService market, LocalInventoryService inventory,
        AccountMasteryService mastery, IReadOnlyList<string> favorites, List<FarmingGoal> existing, FarmingGoal? initial)
    {
        _codex = codex;
        _market = market;
        _inventory = inventory;
        _existing = existing;
        _mastery = mastery;
        _favorites = favorites;
        InitializeComponent();
        AppDialog.StyleWindow(this);
        if (initial != null)
        {
            Picker.Visibility = Visibility.Collapsed;
            SelectGoal(initial);
        }
        else
        {
            Search_Changed(this, new RoutedEventArgs());
            Loaded += async (_, _) =>
            {
                Query.Focus();
                if (_codex.IsLoaded) return;
                await _codex.IndexReady;
                if (IsVisible && Custom.IsChecked != true) Search_Changed(this, new RoutedEventArgs());
            };
        }
    }

    private void Search_Changed(object sender, RoutedEventArgs e)
    {
        if (Options == null) return;
        var query = Query.Text.Trim();
        // 连续输入时首条可能是同一对象，先取消选择，确保重新绑定后选中状态与表单一致。
        Options.SelectedIndex = -1;
        Options.ItemsSource = null;
        Options.Visibility = Custom.IsChecked == true ? Visibility.Collapsed : Visibility.Visible;
        if (Custom.IsChecked == true && query.Length > 0)
        {
            SelectGoal(new FarmingGoal(query, "", "自定义", Manual: 0));
            return;
        }
        if (Custom.IsChecked != true)
        {
            Options.ItemsSource = Search(query);
            if (query.Length > 0 && Options.Items.Count > 0)
            {
                Options.SelectedIndex = 0;
                return;
            }
        }
        ClearSelection();
        Selected.Text = Custom.IsChecked == true ? "输入自定义目标名称" :
            query.Length == 0 ? "输入装备、MOD、赋能、材料或遗物名称" :
            !_codex.IsLoaded ? "正在加载物品资料…" : "没有匹配的物品，可勾选「自定义」。";
    }

    private List<DropCodexEntry> Search(string query)
    {
        string compact = query.Replace(" ", "");
        bool Matches(string name) => name.Replace(" ", "").Contains(compact, StringComparison.OrdinalIgnoreCase);
        var equipment = (query.Length == 0
                ? _mastery.QueryProgress("全部", "", "未精通").Select(x => x.Item).Take(30)
                : _mastery.Catalog.Where(c => Matches(c.NameEn) || Matches(c.NameZh)))
            .Select(c => new DropCodexEntry { NameZh = c.NameZh, NameEn = c.NameEn, Category = "装备与蓝图" });
        if (query.Length == 0) return equipment.ToList();
        var wiki = _codex.Search(query, 40).Where(x => x.Category != "星图与敌人");
        bool Exact(string name) => name.Replace(" ", "").Equals(compact, StringComparison.OrdinalIgnoreCase);
        return wiki.Concat(equipment)
            .DistinctBy(x => x.NameEn.Length > 0 ? x.NameEn : x.NameZh, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(x => Exact(x.NameZh) || Exact(x.NameEn) || x.Aliases.Contains(query, StringComparer.OrdinalIgnoreCase))
            .Take(40).ToList();
    }

    private void Pick_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (Options.SelectedItem is DropCodexEntry item)
            SelectGoal(new FarmingGoal(item.NameZh, item.NameEn, item.Category));
        else ClearSelection();
    }

    private void ClearSelection()
    {
        _selected = null;
        Equipment = null;
        ReplaceCustom = null;
        Confirm.IsEnabled = false;
        Confirm.Content = "保存目标";
        GoalFields.Visibility = LinkNotice.Visibility = Visibility.Collapsed;
        ErrorText.Text = "";
        Title = "添加目标";
        Selected.Text = "请选择物品";
    }

    private void SelectGoal(FarmingGoal candidate)
    {
        var old = _existing.FirstOrDefault(x => x.Key.Equals(candidate.Key, StringComparison.OrdinalIgnoreCase));
        Equipment = candidate.Category is "MOD" or "赋能" or "自定义" or "虚空遗物" || old != null
            ? null : _mastery.FindCatalogByEnglishName(candidate.English);
        Confirm.IsEnabled = true;
        ErrorText.Text = "";
        LinkNotice.Visibility = Visibility.Collapsed;
        ReplaceCustom = null;
        _selected = old ?? candidate;
        if (Equipment != null)
        {
            bool saved = _favorites.Contains(Equipment.UniqueName, StringComparer.OrdinalIgnoreCase);
            Title = "添加目标";
            Selected.Text = $"{Equipment.Category}  ·  {Equipment.NameZh}  ·  {(saved ? "已收藏" : "加入制作规划")}";
            GoalFields.Visibility = Visibility.Collapsed;
            Confirm.Content = saved ? "查看收藏" : "收藏装备";
            return;
        }
        GoalFields.Visibility = Visibility.Visible;
        Confirm.Content = "保存目标";
        if (old == null && candidate.Category != "自定义")
            ReplaceCustom = _existing.FirstOrDefault(x => x.Category == "自定义" && x.Name == candidate.Name);
        if (ReplaceCustom != null)
        {
            _selected = ReplaceCustom with { English = candidate.English, Category = candidate.Category };
            LinkNotice.Visibility = Visibility.Visible;
            LinkNotice.Text = $"确认后将同名自定义目标转为「{candidate.Category}」，沿用已有进度。";
            Confirm.Content = "确认转换";
        }
        Title = old == null ? "添加目标" : "编辑已有目标";
        Selected.Text = $"{_selected.Category}   ·   {_selected.Name}";
        var item = _market.FindByEnglishName(_selected.English);
        var arcane = item?.Tags.Contains("arcane_enhancement") == true;
        long? stock = (_selected with { Manual = null }).Stock(_inventory, item);
        if (ReplaceCustom != null && stock.HasValue && stock == _selected.Manual) _selected = _selected with { Manual = null };
        Stock.Text = stock.HasValue ? $"库存快照  {stock:N0}  {(arcane ? "份（折算为未升级赋能）" : "件")}" :
            "暂无可用库存，可手动记录或等待同步";
        Manual.IsChecked = _selected.Manual.HasValue;
        Manual.IsEnabled = _selected.Category != "自定义";
        Owned.Text = (_selected.Manual ?? stock ?? 0).ToString();
        Priority.SelectedIndex = _selected.Priority;
        Note.Text = _selected.Note;
        Rank.Visibility = arcane && item?.MaxRank is > 0 and <= 5 ? Visibility.Visible : Visibility.Collapsed;
        if (Rank.Visibility == Visibility.Visible)
        {
            Rank.ItemsSource = Enumerable.Range(0, item!.MaxRank!.Value + 1)
                .Select(r => $"升至 R{r}  ·  共需 {FarmingGoal.Copies(r)} 份").Prepend("按未升级份数收集").ToArray();
            Rank.SelectedIndex = (_selected.Rank ?? -1) + 1;
        }
        Quantity.IsEnabled = Rank.Visibility != Visibility.Visible || Rank.SelectedIndex <= 0;
        Quantity.Text = _selected.Target.ToString();
    }

    private void Rank_Changed(object sender, SelectionChangedEventArgs e)
    {
        Quantity.IsEnabled = Rank.SelectedIndex <= 0;
        if (!Quantity.IsEnabled) Quantity.Text = FarmingGoal.Copies(Rank.SelectedIndex - 1).ToString();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (Equipment != null)
        {
            DialogResult = true;
            return;
        }
        int manual = 0;
        if (_selected == null || string.IsNullOrWhiteSpace(_selected.Name))
            ErrorText.Text = "请先选择物品或输入自定义名称。";
        else if (!int.TryParse(Quantity.Text, out int count) || count <= 0 ||
            (Manual.IsChecked == true && (!int.TryParse(Owned.Text, out manual) || manual < 0)))
            ErrorText.Text = "目标数量应为正整数，已有数量不能为负。";
        else
        {
            Result = _selected with { Priority = Priority.SelectedIndex, Target = count, Manual = Manual.IsChecked == true ? manual : null,
                Rank = Quantity.IsEnabled ? null : Rank.SelectedIndex - 1, Note = Note.Text.Trim(), Collected = _selected.Collected && count == _selected.Target };
            DialogResult = true;
        }
    }
}

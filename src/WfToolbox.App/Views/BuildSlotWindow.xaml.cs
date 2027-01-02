using System.Windows;
using System.Windows.Controls;
using WfToolbox.App.Services;

namespace WfToolbox.App.Views;

public partial class BuildSlotWindow : Window
{
    private readonly BuildSlot _original;
    private readonly bool _edit;
    private readonly IReadOnlyList<DropSourceRecord> _missingSources;
    private readonly bool _canPurchase;
    private readonly bool _canAddGoal;
    private bool _syncing;
    public BuildSlot Result { get; private set; }
    internal bool OpenPurchase { get; private set; }
    internal bool OpenAddGoal { get; private set; }

    public BuildSlotWindow(
        BuildSlot slot,
        bool edit,
        IReadOnlyList<DropSourceRecord>? missingSources = null,
        bool canPurchase = true,
        bool canAddGoal = true)
    {
        InitializeComponent();
        _original = Result = slot;
        _edit = edit;
        _missingSources = missingSources ?? [];
        _canPurchase = canPurchase;
        _canAddGoal = canAddGoal;
        Title = slot.Label;
        AppDialog.StyleWindow(this);
        CardName.IsReadOnly = !edit;
        Native.IsEnabled = Socket.IsEnabled = Ranks.IsEnabled = RivenToggle.IsEnabled = edit;
        Native.ItemsSource = IncludeLegacy(BuildPolarity.CardChoices, slot.Native);
        var socket = BuildPolarity.Resolve(slot.Socket, true);
        Socket.ItemsSource = IncludeLegacy(BuildPolarity.SocketChoices, socket);
        PolarityFields.Visibility = slot.IsArcane ? Visibility.Collapsed : Visibility.Visible;
        RivenToggle.Visibility = slot.IsArcane ? Visibility.Collapsed : Visibility.Visible;
        if (slot.IsArcane) RankTitle.Text = "赋能等级";

        bool hasContent = slot.Name.Length > 0 || slot.Rank.HasValue || slot.ObservedCost.HasValue ||
                          slot.Socket.Length > 0 || slot.CardPolarity.Length > 0 || slot.IsRiven;
        ClearSlot.Visibility = edit && hasContent ? Visibility.Visible : Visibility.Collapsed;

        _syncing = true;
        try
        {
            RivenToggle.IsChecked = slot.IsRivenCard;
            CardName.Text = slot.Name;
            SetRanks(slot.Mod, slot.Rank, slot.IsRivenCard);
            Native.SelectedItem = slot.Native;
            Socket.SelectedItem = socket;
            UpdateStatsText(slot.Mod, slot.IsRivenCard);
        }
        finally { _syncing = false; }

        Accept.Content = edit ? "保存槽位" : "关闭";
        RefreshMissingSection(slot.MissingFromInventory);
    }

    private void RefreshMissingSection(bool showMissing)
    {
        MissingSourcesCard.Visibility = showMissing ? Visibility.Visible : Visibility.Collapsed;
        MissingActions.Visibility = showMissing ? Visibility.Visible : Visibility.Collapsed;
        AddGoalBtn.Visibility = showMissing && _canAddGoal ? Visibility.Visible : Visibility.Collapsed;
        PurchaseBtn.Visibility = showMissing && _canPurchase ? Visibility.Visible : Visibility.Collapsed;

        if (!showMissing) return;
        if (_missingSources.Count > 0)
        {
            MissingSourcesList.ItemsSource = _missingSources;
            MissingSourcesList.Visibility = Visibility.Visible;
            MissingSourcesEmptyText.Visibility = Visibility.Collapsed;
            MissingSourcesCountText.Text = $"共 {_missingSources.Count} 条途径";
        }
        else
        {
            MissingSourcesList.ItemsSource = null;
            MissingSourcesList.Visibility = Visibility.Collapsed;
            MissingSourcesEmptyText.Visibility = Visibility.Visible;
            MissingSourcesCountText.Text = "";
        }
    }

    private static BuildPolarity[] IncludeLegacy(BuildPolarity[] choices, BuildPolarity value) =>
        choices.Contains(value) ? choices : [..choices, value];

    private void SetRanks(BuildMod? mod, int? rank, bool isRiven)
    {
        int max = isRiven ? 8 : Math.Clamp(mod?.MaxRank ?? (_original.IsArcane ? 5 : 10), 0, 10);
        Ranks.ItemsSource = new[] { "未知" }.Concat(Enumerable.Range(0, max + 1).Select(n => n.ToString())).ToList();
        Ranks.SelectedIndex = rank >= 0 && rank <= max ? rank.Value + 1 : 0;
    }

    private void UpdateStatsText(BuildMod? mod, bool isRiven)
    {
        if (isRiven)
            Stats.Text = "裂罅紫卡 · 满级 8 级（基础容量 18，极性匹配折半为 9）。\n具体 3 正 1 负词条可在卡槽下方的「裂罅紫卡 / 灵化进化」中独立编辑。";
        else
            Stats.Text = mod?.Stats is { Length: > 0 } effect ? "满级参考\n" + effect : "";
    }

    private static bool LooksLikeRivenName(string text) =>
        text.Contains("紫卡", StringComparison.Ordinal) ||
        text.Contains("裂罅", StringComparison.Ordinal) ||
        text.Contains("Riven", StringComparison.OrdinalIgnoreCase);

    private void Name_Changed(object sender, TextChangedEventArgs e)
    {
        if (_syncing) return;
        RefreshMissingSection(_original is { MissingFromInventory: true } && CardName.Text == _original.Name);
        var mod = BuildModCatalog.Find(CardName.Text);
        bool isRiven = RivenToggle.IsChecked == true;
        if (mod != null)
        {
            if (isRiven)
            {
                _syncing = true;
                try { RivenToggle.IsChecked = false; } finally { _syncing = false; }
                isRiven = false;
            }
            Native.SelectedItem = BuildPolarity.Resolve(mod.PolarityText, false);
            SetRanks(mod, null, false);
        }
        else if (!_original.IsArcane && LooksLikeRivenName(CardName.Text) && !isRiven)
        {
            _syncing = true;
            try { RivenToggle.IsChecked = true; } finally { _syncing = false; }
            isRiven = true;
            SetRanks(null, Ranks.SelectedIndex > 0 ? Math.Min(8, Ranks.SelectedIndex - 1) : 8, true);
        }
        else
        {
            SetRanks(null, Ranks.SelectedIndex > 0 ? Ranks.SelectedIndex - 1 : null, isRiven);
        }
        UpdateStatsText(mod, isRiven);
    }

    private void RivenToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_syncing || _original.IsArcane) return;
        bool isRiven = RivenToggle.IsChecked == true;
        _syncing = true;
        try
        {
            if (isRiven && string.IsNullOrWhiteSpace(CardName.Text))
                CardName.Text = "裂罅紫卡";
            else if (!isRiven && CardName.Text.Trim() == "裂罅紫卡")
                CardName.Text = "";
        }
        finally { _syncing = false; }

        var mod = isRiven ? null : BuildModCatalog.Find(CardName.Text);
        int? currentRank = Ranks.SelectedIndex > 0 ? Ranks.SelectedIndex - 1 : null;
        SetRanks(mod, isRiven ? Math.Min(8, currentRank ?? 8) : currentRank, isRiven);
        UpdateStatsText(mod, isRiven);
    }

    private void AddGoal_Click(object sender, RoutedEventArgs e) { OpenAddGoal = true; Close(); }
    private void Purchase_Click(object sender, RoutedEventArgs e) { OpenPurchase = true; Close(); }

    private void ClearSlot_Click(object sender, RoutedEventArgs e)
    {
        if (!_edit) return;
        Result = new BuildSlot(_original.Position);
        this.Accept();
    }

    private void Accept_Click(object sender, RoutedEventArgs e)
    {
        if (_edit)
        {
            string name = CardName.Text.Trim();
            bool isRiven = !_original.IsArcane && RivenToggle.IsChecked == true;
            if (isRiven && name.Length == 0) name = "裂罅紫卡";
            var mod = isRiven ? null : BuildModCatalog.Find(name);
            var native = (Native.SelectedItem as BuildPolarity)?.Value ?? "";
            var socket = (Socket.SelectedItem as BuildPolarity)?.Value ?? "";
            int? rank = Ranks.SelectedIndex > 0 ? Ranks.SelectedIndex - 1 : null;
            if (isRiven && rank > 8) rank = 8;

            // 若名称、等级、极性与紫卡标记全部为空，则按空槽保存，避免残留“卡名待确认”
            if (name.Length == 0 && !rank.HasValue && native.Length == 0 && socket.Length == 0 && !isRiven)
            {
                Result = new BuildSlot(_original.Position);
            }
            else
            {
                bool changed = name != _original.Name || native != _original.Native.Value || socket != _original.Socket ||
                               rank != _original.Rank || isRiven != _original.IsRivenCard;
                Result = _original with
                {
                    Name = name,
                    CardPolarity = isRiven ? native : (mod?.PolarityText ?? native),
                    Socket = socket,
                    Rank = rank,
                    IsRiven = isRiven,
                    Review = !changed && _original.Review
                };
            }
        }
        this.Accept();
    }
}

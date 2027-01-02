using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using WfToolbox.App.Services;
using Brush = System.Windows.Media.Brush;
using Button = System.Windows.Controls.Button;

namespace WfToolbox.App.Views;

public partial class BuildArsenalSyncWindow : Window
{
    private readonly LocalInventoryService? _inventory;
    private readonly MarketService? _market;
    private ArsenalSyncSnapshot? _snapshot;
    private string _mode = "preset";
    private bool _suppressEvents = true;
    private bool _userEditedBuildName;
    private readonly List<SelectedBasketItem> _basket = [];
    private readonly List<EquipmentRowVm> _currentRows = [];

    public SavedBuild? ImportedBuild { get; private set; }
    public int ImportedSheetCount { get; private set; }

    private sealed class SelectedBasketItem
    {
        public string Key => Equipment.ItemId.Length > 0 ? Equipment.ItemId : Equipment.UniqueName;
        public ArsenalEquipmentItem Equipment { get; init; } = null!;
        public int ConfigIndex { get; set; }
        public string RoleLabel { get; init; } = "";
    }

    private sealed class BasketDisplayVm
    {
        public string Key { get; init; } = "";
        public string OrderLabel { get; init; } = "";
        public string EquipmentName { get; init; } = "";
        public string ConfigSummary { get; init; } = "";
    }

    private sealed class EquipmentRowVm : INotifyPropertyChanged
    {
        private bool _isSelected;
        private int _selectedConfigIndex;

        public string Key => Equipment.ItemId.Length > 0 ? Equipment.ItemId : Equipment.UniqueName;
        public ArsenalEquipmentItem Equipment { get; init; } = null!;
        public string RoleLabel { get; init; } = "";
        public string RoleGroup { get; init; } = "";
        public string EquipmentName => Equipment.DisplayName;
        public string MetaBadge => Equipment.MetaBadge;
        public bool HasMetaBadge => !string.IsNullOrWhiteSpace(MetaBadge);
        public IReadOnlyList<ArsenalConfigOption> Configs => Equipment.Configs;
        public Brush RoleBadgeBg { get; init; } = System.Windows.Media.Brushes.Transparent;
        public Brush RoleBadgeBorder { get; init; } = System.Windows.Media.Brushes.Transparent;
        public Brush RoleBadgeFg { get; init; } = System.Windows.Media.Brushes.White;

        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected == value) return;
                _isSelected = value;
                OnChanged(nameof(IsSelected));
            }
        }

        public int SelectedConfigIndex
        {
            get => _selectedConfigIndex;
            set
            {
                int clamped = Configs.Count == 0 ? 0 : Math.Clamp(value, 0, Configs.Count - 1);
                if (_selectedConfigIndex == clamped) return;
                _selectedConfigIndex = clamped;
                OnChanged(nameof(SelectedConfigIndex));
                OnChanged(nameof(PreviewCardsText));
                OnChanged(nameof(FullTooltip));
            }
        }

        public ArsenalConfigOption? ActiveConfig =>
            Configs.Count > 0 && SelectedConfigIndex >= 0 && SelectedConfigIndex < Configs.Count
                ? Configs[SelectedConfigIndex]
                : null;

        public string PreviewCardsText => ActiveConfig?.PreviewCardsText ?? "";

        public string FullTooltip
        {
            get
            {
                var cfg = ActiveConfig;
                if (cfg == null) return EquipmentName;
                var lines = new List<string> { $"{EquipmentName} · {cfg.ShortLabel}", cfg.PreviewCardsText };
                if (!string.IsNullOrWhiteSpace(cfg.HelminthNote)) lines.Add(cfg.HelminthNote);
                if (Equipment.ArchonShards.Length > 0) lines.Add("源力石：" + string.Join("、", Equipment.ArchonShards));
                if (!string.IsNullOrWhiteSpace(Equipment.IncarnonTree)) lines.Add(Equipment.IncarnonTree);
                if (!string.IsNullOrWhiteSpace(cfg.RivenSummary)) lines.Add("紫卡：" + cfg.RivenSummary);
                return string.Join("\n", lines);
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        private void OnChanged(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public BuildArsenalSyncWindow(LocalInventoryService? inventory, MarketService? market)
    {
        InitializeComponent();
        AppDialog.StyleWindow(this);
        _inventory = inventory;
        _market = market;

        CategoryFilterBox.ItemsSource = GameArsenalSyncService.CategoryFilters;
        CategoryFilterBox.SelectedIndex = 0;
        _suppressEvents = false;

        LoadFromLocalCache(initialLoad: true);
    }

    private void LoadFromLocalCache(bool initialLoad)
    {
        if (_inventory == null)
        {
            ShowEmptyState("库存服务尚未初始化，可手动选择本地导出的 inventory.json。");
            return;
        }

        if (!_inventory.TryReadRawInventoryJson(out var json, out var writeUtc, out var label, out var error))
        {
            ShowEmptyState(error);
            return;
        }

        ApplyRawJson(json, new DateTimeOffset(DateTime.SpecifyKind(writeUtc, DateTimeKind.Utc)).ToLocalTime(), label, initialLoad);
    }

    internal void ApplyRawJson(string json, DateTimeOffset snapshotTime, string sourceLabel, bool autoPreselect)
    {
        try
        {
            _snapshot = GameArsenalSyncService.Parse(json, snapshotTime, sourceLabel, _market);
        }
        catch (Exception ex)
        {
            ShowEmptyState($"解析军械库数据失败：{ex.Message}");
            return;
        }

        EmptyStateCard.Visibility = Visibility.Collapsed;
        MainWorkspace.Visibility = Visibility.Visible;

        int withCards = _snapshot.AllEquipment.Count(e => e.HasAnyCards);
        SnapshotMetaText.Text =
            $"来源：{sourceLabel} · 快照时间 {snapshotTime:yyyy-MM-dd HH:mm} · {_snapshot.Presets.Count} 套游戏预设 / {withCards} 件已配卡装备";

        _basket.Clear();
        _userEditedBuildName = false;

        _suppressEvents = true;
        try
        {
            PresetComboBox.ItemsSource = _snapshot.Presets;
            if (_snapshot.Presets.Count > 0)
            {
                PresetComboBox.SelectedIndex = 0;
                SetMode("preset", refreshList: false);
            }
            else
            {
                SetMode("all", refreshList: false);
            }
        }
        finally { _suppressEvents = false; }

        if (autoPreselect && _snapshot.Presets.Count > 0)
        {
            // 默认预选当前预设的「战甲 + 显赫 + 宠物」，不强制勾选主副近战和空战，用户可一键切换或单独勾选
            ApplyPresetQuickPick("wf_exalted_pet");
        }
        else
        {
            RefreshLeftList();
            RefreshBasketUi();
        }
    }

    private void ShowEmptyState(string message)
    {
        _snapshot = null;
        _basket.Clear();
        EmptyStateMessage.Text = message;
        EmptyStateCard.Visibility = Visibility.Visible;
        MainWorkspace.Visibility = Visibility.Collapsed;
        SnapshotMetaText.Text = "未加载到有效的军械库数据";
        ConfirmImportBtn.IsEnabled = false;
    }

    private void RefreshCache_Click(object sender, RoutedEventArgs e) => LoadFromLocalCache(initialLoad: true);

    private void ImportJson_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "选择 Warframe 库存快照（inventory.json 或 lastData.dat）",
            Filter = "Warframe 库存文件 (*.json;*.dat)|*.json;*.dat|所有文件 (*.*)|*.*"
        };
        if (dlg.ShowDialog(this) != true) return;
        if (!LocalInventoryService.TryReadRawInventoryJsonFromFile(dlg.FileName, Path.GetFileName(dlg.FileName),
                out var json, out var writeUtc, out var label, out var error))
        {
            AppDialog.Show(this, error, "导入失败");
            return;
        }
        ApplyRawJson(json, new DateTimeOffset(DateTime.SpecifyKind(writeUtc, DateTimeKind.Utc)).ToLocalTime(), label, autoPreselect: true);
    }

    private void SwitchMode_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string mode })
            SetMode(mode, refreshList: true);
    }

    private void SetMode(string mode, bool refreshList)
    {
        _mode = mode;
        bool isPreset = mode == "preset";
        ModePresetBtn.Style = (Style)FindResource(isPreset ? "SegPillActiveBtn" : "SegPillBtn");
        ModeAllBtn.Style = (Style)FindResource(!isPreset ? "SegPillActiveBtn" : "SegPillBtn");
        PresetToolbar.Visibility = isPreset ? Visibility.Visible : Visibility.Collapsed;
        AllEquipmentToolbar.Visibility = isPreset ? Visibility.Collapsed : Visibility.Visible;
        if (refreshList) RefreshLeftList();
    }

    private void PresetComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressEvents) return;
        RefreshLeftList();
        if (!_userEditedBuildName && _basket.Count == 0 && PresetComboBox.SelectedItem is ArsenalPresetOption preset)
        {
            _suppressEvents = true;
            try { BuildNameBox.Text = preset.Name; } finally { _suppressEvents = false; }
        }
    }

    private void QuickPick_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string pick })
            ApplyPresetQuickPick(pick);
    }

    private void ApplyPresetQuickPick(string pick)
    {
        if (pick == "clear")
        {
            _basket.Clear();
            RefreshLeftList();
            RefreshBasketUi();
            return;
        }

        if (PresetComboBox.SelectedItem is not ArsenalPresetOption preset) return;

        var matched = preset.Members.Where(m => pick switch
        {
            "wf_exalted" => m.RoleGroup is "warframe" or "exalted",
            "wf_exalted_pet" => m.RoleGroup is "warframe" or "exalted" or "companion",
            "weapons" => m.RoleGroup is "weapon" or "heavy",
            "all" => true,
            _ => false
        }).ToList();

        // 若该预设没有匹配到带卡装备（如仅勾武器但未装），退回全选成员防止空操作困惑
        if (matched.Count == 0 && pick == "wf_exalted_pet")
            matched = preset.Members.Take(1).ToList();

        _basket.Clear();
        foreach (var member in matched)
        {
            _basket.Add(new SelectedBasketItem
            {
                Equipment = member.Equipment,
                ConfigIndex = member.DefaultConfigIndex,
                RoleLabel = member.RoleLabel
            });
        }

        if (!_userEditedBuildName)
        {
            _suppressEvents = true;
            try { BuildNameBox.Text = SuggestBuildName(preset); } finally { _suppressEvents = false; }
        }

        RefreshLeftList();
        RefreshBasketUi();
    }

    private string SuggestBuildName(ArsenalPresetOption? preset)
    {
        if (preset != null && !string.IsNullOrWhiteSpace(preset.Name))
            return preset.Name;
        if (_basket.Count > 0)
            return _basket[0].Equipment.DisplayName;
        return "";
    }

    private void EquipmentSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        SearchPlaceholder.Visibility = string.IsNullOrEmpty(EquipmentSearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        if (!_suppressEvents) RefreshLeftList();
    }

    private void CategoryFilterBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_suppressEvents) RefreshLeftList();
    }

    private void FilterToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (!_suppressEvents) RefreshLeftList();
    }

    private void RefreshLeftList()
    {
        if (EquipmentList == null) return;
        _currentRows.Clear();
        if (_snapshot == null)
        {
            EquipmentList.ItemsSource = null;
            LeftCountText.Text = "";
            return;
        }

        var basketByKey = _basket.ToDictionary(x => x.Key, StringComparer.Ordinal);

        if (_mode == "preset")
        {
            if (PresetComboBox.SelectedItem is ArsenalPresetOption preset)
            {
                foreach (var m in preset.Members)
                {
                    string key = m.Equipment.ItemId.Length > 0 ? m.Equipment.ItemId : m.Equipment.UniqueName;
                    bool selected = basketByKey.TryGetValue(key, out var chosen);
                    int cfgIdx = selected ? chosen!.ConfigIndex : m.DefaultConfigIndex;
                    _currentRows.Add(CreateRowVm(m.Equipment, m.RoleLabel, m.RoleGroup, selected, cfgIdx));
                }
            }
            LeftCountText.Text = $"本套共 {_currentRows.Count} 件关联装备";
        }
        else
        {
            string query = (EquipmentSearchBox.Text ?? "").Trim().ToLowerInvariant();
            string category = CategoryFilterBox.SelectedItem as string ?? "全部";
            bool onlyCards = OnlyWithCardsCheck.IsChecked == true;

            foreach (var eq in _snapshot.AllEquipment)
            {
                if (onlyCards && !eq.HasAnyCards) continue;
                if (category != "全部" && !string.Equals(eq.Category, category, StringComparison.Ordinal)) continue;
                if (query.Length > 0 && !eq.SearchTokens.Contains(query, StringComparison.OrdinalIgnoreCase)) continue;

                string key = eq.ItemId.Length > 0 ? eq.ItemId : eq.UniqueName;
                bool selected = basketByKey.TryGetValue(key, out var chosen);
                int cfgIdx = selected ? chosen!.ConfigIndex : eq.DefaultConfigIndex;
                _currentRows.Add(CreateRowVm(eq, eq.Category, InferRoleGroup(eq.Category), selected, cfgIdx));
            }
            LeftCountText.Text = $"匹配 {_currentRows.Count} 件装备";
        }

        EquipmentList.ItemsSource = _currentRows.ToList();
    }

    private EquipmentRowVm CreateRowVm(ArsenalEquipmentItem eq, string roleLabel, string roleGroup, bool selected, int cfgIdx)
    {
        var (bgKey, borderKey, fgKey) = roleGroup switch
        {
            "warframe" => ("AccentSoft", "AccentBorder", "AccentPrimary"),
            "exalted" => ("AccentPurpleSoft", "AccentPurple", "AccentPurple"),
            "companion" => ("AccentGreenSoft", "AccentGreen", "AccentGreen"),
            "weapon" => ("AccentGoldSoft", "AccentGold", "AccentGold"),
            _ => ("BgElevated", "BorderSubtle", "TextSecondary")
        };

        return new EquipmentRowVm
        {
            Equipment = eq,
            RoleLabel = roleLabel,
            RoleGroup = roleGroup,
            IsSelected = selected,
            SelectedConfigIndex = cfgIdx,
            RoleBadgeBg = (Brush)FindResource(bgKey),
            RoleBadgeBorder = (Brush)FindResource(borderKey),
            RoleBadgeFg = (Brush)FindResource(fgKey)
        };
    }

    private static string InferRoleGroup(string category) => category switch
    {
        "战甲" => "warframe",
        "显赫装备" => "exalted",
        "宠物与同伴" or "同伴武器与利爪" => "companion",
        "主武器" or "副武器" or "近战" => "weapon",
        _ => "other"
    };

    private void ItemCheckBox_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: EquipmentRowVm row }) return;
        var existing = _basket.FirstOrDefault(x => x.Key == row.Key);
        if (row.IsSelected)
        {
            if (existing == null)
            {
                _basket.Add(new SelectedBasketItem
                {
                    Equipment = row.Equipment,
                    ConfigIndex = row.SelectedConfigIndex,
                    RoleLabel = row.RoleLabel
                });
            }
            else
            {
                existing.ConfigIndex = row.SelectedConfigIndex;
            }
        }
        else if (existing != null)
        {
            _basket.Remove(existing);
        }

        if (!_userEditedBuildName && string.IsNullOrWhiteSpace(BuildNameBox.Text) && _basket.Count > 0)
        {
            _suppressEvents = true;
            try { BuildNameBox.Text = SuggestBuildName(_mode == "preset" ? PresetComboBox.SelectedItem as ArsenalPresetOption : null); }
            finally { _suppressEvents = false; }
        }

        RefreshBasketUi();
    }

    private void ItemConfig_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: EquipmentRowVm row }) return;
        var existing = _basket.FirstOrDefault(x => x.Key == row.Key);
        if (existing != null)
        {
            existing.ConfigIndex = row.SelectedConfigIndex;
            RefreshBasketUi();
        }
    }

    private void MoveUp_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string key }) return;
        int idx = _basket.FindIndex(x => x.Key == key);
        if (idx <= 0) return;
        (_basket[idx - 1], _basket[idx]) = (_basket[idx], _basket[idx - 1]);
        RefreshBasketUi();
    }

    private void MoveDown_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string key }) return;
        int idx = _basket.FindIndex(x => x.Key == key);
        if (idx < 0 || idx >= _basket.Count - 1) return;
        (_basket[idx + 1], _basket[idx]) = (_basket[idx], _basket[idx + 1]);
        RefreshBasketUi();
    }

    private void RemoveBasket_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string key }) return;
        int removed = _basket.RemoveAll(x => x.Key == key);
        if (removed == 0) return;
        foreach (var row in _currentRows.Where(r => r.Key == key))
            row.IsSelected = false;
        RefreshBasketUi();
    }

    private void BuildNameBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_suppressEvents)
            _userEditedBuildName = !string.IsNullOrWhiteSpace(BuildNameBox.Text);
    }

    private void IncludeExtraNotes_Changed(object sender, RoutedEventArgs e)
    {
        if (!_suppressEvents) RefreshBasketUi();
    }

    private void RefreshBasketUi()
    {
        if (SelectedBasketList == null || ExtraPreviewText == null) return;
        SelectedCountBadge.Text = $"已选 {_basket.Count} 组";
        ConfirmImportBtn.IsEnabled = _basket.Count > 0;
        BasketEmptyHint.Visibility = _basket.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        var vms = _basket.Select((item, idx) =>
        {
            var cfg = item.Equipment.Configs[Math.Clamp(item.ConfigIndex, 0, Math.Max(0, item.Equipment.Configs.Count - 1))];
            return new BasketDisplayVm
            {
                Key = item.Key,
                OrderLabel = idx == 0 ? "#1 首组" : $"#{idx + 1}",
                EquipmentName = item.Equipment.DisplayName,
                ConfigSummary = $"{cfg.ShortLabel} · {cfg.FilledCount} 张卡/赋能"
            };
        }).ToList();
        SelectedBasketList.ItemsSource = vms;

        if (_basket.Count == 0)
        {
            ExtraPreviewText.Text = "勾选装备后，这里将预览自动提取的紫卡词条、移植技能与源力石。";
            return;
        }

        var selections = _basket.Select(x => new ArsenalImportSelection(x.Equipment, x.ConfigIndex, x.RoleLabel)).ToList();
        var previewBuild = GameArsenalSyncService.BuildSavedBuild(BuildNameBox.Text, selections, IncludeExtraNotesCheck.IsChecked == true);
        var parts = new List<string>();
        foreach (var sheet in previewBuild.Sheets)
        {
            var items = new List<string>();
            if (!string.IsNullOrWhiteSpace(sheet.Helminth)) items.Add($"移植：{sheet.Helminth}");
            if (sheet.ArchonShards is { Length: > 0 } shards)
                items.Add($"源力石×{shards.Length}（{string.Join("、", shards.Distinct().Take(2))}{(shards.Distinct().Count() > 2 ? "…" : "")}）");
            if (!string.IsNullOrWhiteSpace(sheet.IncarnonTree)) items.Add(sheet.IncarnonTree);
            if (!string.IsNullOrWhiteSpace(sheet.Riven)) items.Add($"紫卡：{sheet.Riven}");
            if (items.Count > 0)
                parts.Add($"【{sheet.EffectiveRole} · {sheet.EffectiveTitle}】{string.Join("；", items)}");
        }
        if (!string.IsNullOrWhiteSpace(previewBuild.Notes))
            parts.Add(previewBuild.Notes);
        ExtraPreviewText.Text = parts.Count > 0
            ? string.Join("\n", parts)
            : "所选配卡无额外源力石 / 移植技能 / 紫卡信息（MOD 等级与极性槽将自动无损导入）。";
    }

    private void ConfirmImport_Click(object sender, RoutedEventArgs e)
    {
        if (_basket.Count == 0) return;
        var selections = _basket.Select(x => new ArsenalImportSelection(x.Equipment, x.ConfigIndex, x.RoleLabel)).ToList();
        ImportedBuild = GameArsenalSyncService.BuildSavedBuild(BuildNameBox.Text, selections, IncludeExtraNotesCheck.IsChecked == true);
        ImportedSheetCount = selections.Count;
        this.Accept();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();
}

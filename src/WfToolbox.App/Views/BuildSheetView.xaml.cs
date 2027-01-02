using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using WfToolbox.App.Services;
using Brush = System.Windows.Media.Brush;
using Button = System.Windows.Controls.Button;
using ComboBox = System.Windows.Controls.ComboBox;

namespace WfToolbox.App.Views;

public partial class BuildSheetView : System.Windows.Controls.UserControl
{
    private static readonly SolidColorBrush ShardRed = CreateFrozen(229, 72, 77);
    private static readonly SolidColorBrush ShardBlue = CreateFrozen(56, 189, 248);
    private static readonly SolidColorBrush ShardAmber = CreateFrozen(245, 166, 35);
    private static readonly SolidColorBrush ShardEmerald = CreateFrozen(52, 211, 153);
    private static readonly SolidColorBrush ShardTopaz = CreateFrozen(251, 146, 60);
    private static readonly SolidColorBrush ShardViolet = CreateFrozen(168, 85, 247);
    private static readonly SolidColorBrush ShardNeutral = CreateFrozen(148, 163, 184);

    private sealed record ShardChipVm(int Index, string Label, Brush ColorBrush);
    private sealed record ShardColorChoiceVm(string Name, Brush ColorBrush, string[] Stats);
    private sealed record RivenStatChipVm(string Text, Brush BgBrush, Brush BorderBrush, Brush FgBrush);

    internal Guid SheetId { get; }

    internal System.Windows.Media.Imaging.BitmapSource? Candidate { get; set; }
    internal bool Changing { get; set; }
    internal bool ChooseLayout { get; set; }
    internal event Action<string>? RoleSelected;
    internal event Action<string, string[]?, string, string>? ContextEdited;

    private int _messageVersion;
    private string? _error;
    private bool _suppressContextEvents = true;
    private bool _updatingHelminthText;
    private string _selectedHelminthName = "";
    private DateTime _helminthPopupClosedUtc = DateTime.MinValue;
    private string _legacyRivenText = "";
    private string _legacyIncarnonText = "";
    private readonly List<string> _shards = [];

    internal BuildSheetView(Guid id)
    {
        SheetId = id;
        InitializeComponent();
        InitializeSelectors();
    }

    private static SolidColorBrush CreateFrozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private void InitializeSelectors()
    {
        _suppressContextEvents = true;
        try
        {
            // 移植技能槽位下拉
            HelminthSlotBox.ItemsSource = BuildContextCatalog.HelminthSlotOptions;
            HelminthSlotBox.SelectedIndex = 0;
            HelminthSlotBox.IsEnabled = false;
            HelminthSuggestList.ItemsSource = BuildContextCatalog.HelminthOptions;

            // 执刑官源力石 6 色单字下拉 + 联动词条
            var colorChoices = BuildContextCatalog.ArchonShardColors
                .Select(c => new ShardColorChoiceVm(c.ShortName, ResolveShardColor(c.ShortName), c.Stats))
                .ToList();
            ShardColorBox.ItemsSource = colorChoices;
            ShardColorBox.SelectedIndex = 0;
            RefreshShardStatsForSelectedColor();

            // 紫卡 3 正 1 负
            var posItems = new[] { "（未选）" }.Concat(BuildRivenSpec.PositiveOptions).ToList();
            var negItems = new[] { "（无负面）" }.Concat(BuildRivenSpec.NegativeOptions).ToList();
            RivenPos1Box.ItemsSource = posItems;
            RivenPos2Box.ItemsSource = posItems;
            RivenPos3Box.ItemsSource = posItems;
            RivenNegBox.ItemsSource = negItems;
            RivenPos1Box.SelectedIndex = 0;
            RivenPos2Box.SelectedIndex = 0;
            RivenPos3Box.SelectedIndex = 0;
            RivenNegBox.SelectedIndex = 0;

            // 灵化进化 4 档位
            foreach (var box in IncarnonBoxes)
            {
                box.ItemsSource = BuildContextCatalog.IncarnonTierChoices;
                box.SelectedIndex = 0;
            }
        }
        finally
        {
            _suppressContextEvents = false;
        }
    }

    private ComboBox[] RivenBoxes => [RivenPos1Box, RivenPos2Box, RivenPos3Box, RivenNegBox];
    private ComboBox[] IncarnonBoxes => [IncarnonTier1Box, IncarnonTier2Box, IncarnonTier3Box, IncarnonTier4Box];

    private static string SelectedRivenStat(ComboBox box) =>
        box.SelectedIndex > 0 && box.SelectedItem is string s ? s : "";

    private static void SelectRivenStat(ComboBox box, string stat)
    {
        if (string.IsNullOrWhiteSpace(stat) || box.ItemsSource is not IList<string> list)
        {
            box.SelectedIndex = 0;
            return;
        }
        int idx = list.IndexOf(stat);
        box.SelectedIndex = idx > 0 ? idx : 0;
    }

    private BuildRivenSpec ReadRivenSpecFromUi() => new(
        SelectedRivenStat(RivenPos1Box),
        SelectedRivenStat(RivenPos2Box),
        SelectedRivenStat(RivenPos3Box),
        SelectedRivenStat(RivenNegBox));

    private string ComposeRivenForStorage()
    {
        string formatted = ReadRivenSpecFromUi().FormatCanonical();
        if (formatted.Length > 0 && _legacyRivenText.Length > 0)
            return $"{formatted} / {_legacyRivenText}";
        return formatted.Length > 0 ? formatted : _legacyRivenText;
    }

    private string ComposeHelminthForStorage()
    {
        string ability = _selectedHelminthName.Trim();
        if (ability.Length == 0) return "";
        int slotNum = Math.Clamp(HelminthSlotBox.SelectedIndex, 0, 4);
        return BuildContextCatalog.FormatHelminth(ability, slotNum);
    }

    private string ComposeIncarnonForStorage()
    {
        int[] tiers = IncarnonBoxes.Select(b => Math.Max(0, b.SelectedIndex)).ToArray();
        string formatted = BuildContextCatalog.FormatIncarnonTiers(tiers);
        return formatted.Length > 0 ? formatted : _legacyIncarnonText;
    }

    internal static Brush ResolveShardColor(string label)
    {
        if (label.Contains("黄玉", StringComparison.Ordinal) || label.Contains("橙", StringComparison.Ordinal)) return ShardTopaz;
        if (label.Contains("红", StringComparison.Ordinal)) return ShardRed;
        if (label.Contains("蓝", StringComparison.Ordinal)) return ShardBlue;
        if (label.Contains("琥珀", StringComparison.Ordinal) || label.Contains("黄", StringComparison.Ordinal)) return ShardAmber;
        if (label.Contains("翡翠", StringComparison.Ordinal) || label.Contains("绿", StringComparison.Ordinal)) return ShardEmerald;
        if (label.Contains("紫", StringComparison.Ordinal)) return ShardViolet;
        return ShardNeutral;
    }

    internal static (string BgKey, string BorderKey, string FgKey) RoleBrushKeys(string role) => role switch
    {
        "战甲" => ("AccentSoft", "AccentBorder", "AccentPrimary"),
        "显赫" or "显赫装备" => ("AccentPurpleSoft", "AccentPurple", "AccentPurple"),
        "同伴" or "宠物" or "利爪" or "同伴武器" => ("AccentGreenSoft", "AccentGreen", "AccentGreen"),
        "主武器" or "副武器" or "近战" or "武器" or "重型武器" => ("AccentGoldSoft", "AccentGold", "AccentGold"),
        _ => ("BgElevated", "BorderSubtle", "TextSecondary")
    };

    private void RefreshShardStatsForSelectedColor()
    {
        if (ShardColorBox.SelectedItem is ShardColorChoiceVm choice)
        {
            ShardStatBox.ItemsSource = choice.Stats;
            ShardStatBox.SelectedIndex = choice.Stats.Length > 0 ? 0 : -1;
        }
    }

    private void UpdateHelminthClearVisual()
    {
        bool empty = string.IsNullOrEmpty(HelminthSearchBox.Text);
        HelminthPlaceholder.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        HelminthClearBtn.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ApplySelectedHelminth(string abilityName, bool emitChange)
    {
        _selectedHelminthName = BuildContextCatalog.NormalizeHelminthName(abilityName);
        _updatingHelminthText = true;
        try
        {
            HelminthSearchBox.Text = _selectedHelminthName;
            UpdateHelminthClearVisual();
        }
        finally { _updatingHelminthText = false; }

        bool hasAbility = _selectedHelminthName.Length > 0;
        HelminthSlotBox.IsEnabled = hasAbility;
        if (!hasAbility)
        {
            bool prevSuppress = _suppressContextEvents;
            _suppressContextEvents = true;
            try { HelminthSlotBox.SelectedIndex = 0; } finally { _suppressContextEvents = prevSuppress; }
        }
        HelminthPopup.IsOpen = false;
        if (emitChange && !_suppressContextEvents)
            EmitContextEdit();
    }

    private void RefreshHelminthSuggestions(bool openPopup)
    {
        string query = _selectedHelminthName.Length > 0 &&
            string.Equals(HelminthSearchBox.Text.Trim(), _selectedHelminthName, StringComparison.OrdinalIgnoreCase)
            ? ""
            : HelminthSearchBox.Text;
        var filtered = BuildContextCatalog.FilterHelminthAbilities(query);
        HelminthSuggestList.ItemsSource = filtered;
        HelminthEmptyHint.Visibility = filtered.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        int selectedIdx = -1;
        if (_selectedHelminthName.Length > 0)
        {
            for (int i = 0; i < filtered.Count; i++)
            {
                if (string.Equals(filtered[i].NameZh, _selectedHelminthName, StringComparison.OrdinalIgnoreCase))
                {
                    selectedIdx = i;
                    break;
                }
            }
        }
        else if (!string.IsNullOrWhiteSpace(query) && filtered.Count > 0)
        {
            selectedIdx = 0;
        }
        HelminthSuggestList.SelectedIndex = selectedIdx;
        if (selectedIdx >= 0) HelminthSuggestList.ScrollIntoView(filtered[selectedIdx]);
        if (openPopup) HelminthPopup.IsOpen = true;
    }

    private void SyncHelminthUi(string? rawHelminth)
    {
        BuildContextCatalog.ParseHelminth(rawHelminth, out string ability, out int slotNum);
        ApplySelectedHelminth(ability, emitChange: false);
        HelminthSlotBox.SelectedIndex = ability.Length > 0 ? Math.Clamp(slotNum, 0, 4) : 0;
    }

    private void SyncShardsUi(IEnumerable<string>? shards)
    {
        _shards.Clear();
        if (shards != null)
        {
            foreach (string s in shards.Where(x => !string.IsNullOrWhiteSpace(x)).Take(BuildContextCatalog.MaxArchonShards))
                _shards.Add(BuildContextCatalog.NormalizeArchonShard(s));
        }
        RefreshShardsVisual();
    }

    private void RefreshShardsVisual()
    {
        ShardsChips.ItemsSource = _shards
            .Select((label, idx) => new ShardChipVm(idx, label, ResolveShardColor(label)))
            .ToList();
        ShardsChips.Visibility = _shards.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ShardsEmptyHint.Visibility = _shards.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ShardsCountText.Text = $"{_shards.Count} / {BuildContextCatalog.MaxArchonShards}";
        bool canAdd = _shards.Count < BuildContextCatalog.MaxArchonShards;
        AddShardBtn.IsEnabled = canAdd;
        ShardColorBox.IsEnabled = canAdd;
        ShardTauToggle.IsEnabled = canAdd;
        ShardStatBox.IsEnabled = canAdd;
    }

    private void SyncIncarnonUi(string? rawIncarnon)
    {
        _legacyIncarnonText = "";
        if (string.IsNullOrWhiteSpace(rawIncarnon))
        {
            foreach (var box in IncarnonBoxes) box.SelectedIndex = 0;
        }
        else if (BuildContextCatalog.TryParseIncarnonTiers(rawIncarnon, out var tiers))
        {
            for (int i = 0; i < IncarnonBoxes.Length; i++)
                IncarnonBoxes[i].SelectedIndex = Math.Clamp(tiers[i], 0, 3);
        }
        else
        {
            foreach (var box in IncarnonBoxes) box.SelectedIndex = 0;
            _legacyIncarnonText = rawIncarnon.Trim();
        }
        RefreshIncarnonVisual();
    }

    private void RefreshIncarnonVisual()
    {
        bool anyTier = IncarnonBoxes.Any(b => b.SelectedIndex > 0);
        ClearIncarnonBtn.Visibility = anyTier || _legacyIncarnonText.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        LegacyIncarnonBanner.Visibility = _legacyIncarnonText.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        LegacyIncarnonText.Text = _legacyIncarnonText.Length > 0 ? $"当前灵化说明：{_legacyIncarnonText}" : "";
    }

    private void RefreshRivenPreview(BuildRivenSpec rivenSpec)
    {
        bool hasRiven = rivenSpec.HasAny || _legacyRivenText.Length > 0;
        string combo = rivenSpec.ComboLabel;
        RivenComboText.Text = combo.Length > 0 ? $"本武器紫卡 · {combo}" : "裂罅紫卡";
        ClearRivenBtn.Visibility = hasRiven ? Visibility.Visible : Visibility.Collapsed;
        LegacyRivenBanner.Visibility = _legacyRivenText.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        LegacyRivenText.Text = _legacyRivenText.Length > 0 ? $"保留旧文本：{_legacyRivenText}" : "";

        if (!hasRiven)
        {
            RivenStatChips.ItemsSource = null;
            return;
        }

        var posBg = (Brush)FindResource("AccentGreenSoft");
        var posBd = (Brush)FindResource("AccentGreen");
        var negBg = (Brush)FindResource("AccentRedSoft");
        var negBd = (Brush)FindResource("AccentRed");
        var mutedBg = (Brush)FindResource("BgSubtle");
        var mutedBd = (Brush)FindResource("BorderSubtle");
        var mutedFg = (Brush)FindResource("TextSecondary");

        var chips = new List<RivenStatChipVm>();
        foreach (string p in rivenSpec.Positives)
            chips.Add(new RivenStatChipVm($"+{p}", posBg, posBd, posBd));
        if (!string.IsNullOrWhiteSpace(rivenSpec.Neg))
            chips.Add(new RivenStatChipVm($"-{rivenSpec.Neg}", negBg, negBd, negBd));
        if (!string.IsNullOrWhiteSpace(_legacyRivenText))
            chips.Add(new RivenStatChipVm(_legacyRivenText, mutedBg, mutedBd, mutedFg));
        RivenStatChips.ItemsSource = chips;
    }

    internal void BindSheetHeaderAndContext(BuildSheet sheet, BuildLayout? layout, bool hasImage)
    {
        _suppressContextEvents = true;
        try
        {
            string role = sheet.EffectiveRole;
            var (bgKey, borderKey, fgKey) = RoleBrushKeys(role);
            RoleBtn.Content = role;
            RoleBtn.SetResourceReference(BackgroundProperty, bgKey);
            RoleBtn.SetResourceReference(BorderBrushProperty, borderKey);
            RoleBtn.SetResourceReference(ForegroundProperty, fgKey);

            Original.Visibility = hasImage ? Visibility.Visible : Visibility.Collapsed;
            if (!hasImage) Original.IsChecked = false;

            bool supportsWf = sheet.SupportsWarframeContext;
            bool supportsWep = sheet.SupportsWeaponContext;
            bool showWf = supportsWf || !string.IsNullOrWhiteSpace(sheet.Helminth) || sheet.ArchonShards is { Length: > 0 };
            bool showWep = !showWf && (supportsWep || !string.IsNullOrWhiteSpace(sheet.Riven) || !string.IsNullOrWhiteSpace(sheet.IncarnonTree));

            WarframeContextSection.Visibility = showWf ? Visibility.Visible : Visibility.Collapsed;
            WeaponContextSection.Visibility = showWep ? Visibility.Visible : Visibility.Collapsed;
            BottomContextCard.Visibility = showWf || showWep ? Visibility.Visible : Visibility.Collapsed;

            SyncHelminthUi(sheet.Helminth);
            SyncShardsUi(sheet.ArchonShards);

            BuildRivenSpec.TryParse(sheet.Riven, out var spec, out var remainder);
            _legacyRivenText = remainder;
            SelectRivenStat(RivenPos1Box, spec.Pos1);
            SelectRivenStat(RivenPos2Box, spec.Pos2);
            SelectRivenStat(RivenPos3Box, spec.Pos3);
            SelectRivenStat(RivenNegBox, spec.Neg);
            RefreshRivenPreview(spec);

            SyncIncarnonUi(sheet.IncarnonTree);
        }
        finally
        {
            _suppressContextEvents = false;
        }
    }

    private void RoleBtn_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu
        {
            PlacementTarget = RoleBtn,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom
        };
        if (TryFindResource("BuildMenu") is Style menuStyle) menu.Style = menuStyle;
        var itemStyle = TryFindResource("BuildMenuEntry") as Style;

        foreach (string role in BuildSheet.PresetRoles)
        {
            var mi = new MenuItem { Header = role };
            if (itemStyle != null) mi.Style = itemStyle;
            mi.Click += (_, _) => RoleSelected?.Invoke(role);
            menu.Items.Add(mi);
        }
        menu.IsOpen = true;
    }

    private void HelminthSearchBox_GotFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (_suppressContextEvents) return;
        RefreshHelminthSuggestions(openPopup: true);
    }

    private void HelminthSearchBox_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_suppressContextEvents) return;
        if (HelminthSearchBox.IsKeyboardFocusWithin && !HelminthPopup.IsOpen)
            RefreshHelminthSuggestions(openPopup: true);
    }

    private void HelminthPopup_Closed(object? sender, EventArgs e)
    {
        _helminthPopupClosedUtc = DateTime.UtcNow;
        // 失焦/关闭后若文本未确认成已选项，恢复为上次已选官方名，避免半截搜索词存盘
        if (!_updatingHelminthText && HelminthSearchBox.Text.Trim() != _selectedHelminthName)
        {
            _updatingHelminthText = true;
            try
            {
                HelminthSearchBox.Text = _selectedHelminthName;
                UpdateHelminthClearVisual();
            }
            finally { _updatingHelminthText = false; }
        }
    }

    private void HelminthDropBtn_Click(object sender, RoutedEventArgs e)
    {
        if (HelminthPopup.IsOpen || (DateTime.UtcNow - _helminthPopupClosedUtc).TotalMilliseconds < 220)
        {
            HelminthPopup.IsOpen = false;
            return;
        }
        HelminthSearchBox.Focus();
        RefreshHelminthSuggestions(openPopup: true);
    }

    private void HelminthSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        UpdateHelminthClearVisual();
        if (_suppressContextEvents || _updatingHelminthText) return;
        if (string.IsNullOrWhiteSpace(HelminthSearchBox.Text) && _selectedHelminthName.Length > 0)
        {
            ApplySelectedHelminth("", emitChange: true);
            RefreshHelminthSuggestions(openPopup: true);
            return;
        }
        RefreshHelminthSuggestions(openPopup: true);
    }

    private void HelminthSearchBox_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Down)
        {
            if (!HelminthPopup.IsOpen) RefreshHelminthSuggestions(openPopup: true);
            else if (HelminthSuggestList.Items.Count > 0)
            {
                HelminthSuggestList.SelectedIndex = Math.Min(HelminthSuggestList.Items.Count - 1, HelminthSuggestList.SelectedIndex + 1);
                HelminthSuggestList.ScrollIntoView(HelminthSuggestList.SelectedItem);
            }
            e.Handled = true;
        }
        else if (e.Key == Key.Up)
        {
            if (HelminthPopup.IsOpen && HelminthSuggestList.Items.Count > 0)
            {
                HelminthSuggestList.SelectedIndex = Math.Max(0, HelminthSuggestList.SelectedIndex - 1);
                HelminthSuggestList.ScrollIntoView(HelminthSuggestList.SelectedItem);
            }
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            if (HelminthSuggestList.SelectedItem is HelminthAbilityOption picked)
                ApplySelectedHelminth(picked.NameZh, emitChange: true);
            else if (HelminthSuggestList.Items.Count > 0 && HelminthSuggestList.Items[0] is HelminthAbilityOption first)
                ApplySelectedHelminth(first.NameZh, emitChange: true);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            HelminthPopup.IsOpen = false;
            e.Handled = true;
        }
    }

    private void HelminthSuggestList_Click(object sender, MouseButtonEventArgs e)
    {
        if (HelminthSuggestList.SelectedItem is HelminthAbilityOption picked)
            ApplySelectedHelminth(picked.NameZh, emitChange: true);
    }

    private void HelminthSlotBox_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressContextEvents || _selectedHelminthName.Length == 0) return;
        EmitContextEdit();
    }

    private void ClearHelminth_Click(object sender, RoutedEventArgs e)
    {
        ApplySelectedHelminth("", emitChange: true);
    }

    private void ShardColorBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        RefreshShardStatsForSelectedColor();
    }

    private void AddShard_Click(object sender, RoutedEventArgs e)
    {
        if (_shards.Count >= BuildContextCatalog.MaxArchonShards) return;
        if (ShardColorBox.SelectedItem is not ShardColorChoiceVm color) return;
        string stat = ShardStatBox.SelectedItem as string ?? "";
        bool tau = ShardTauToggle.IsChecked == true;
        string canonical = new ArchonShardEntry(color.Name, tau, stat).FormatCanonical();
        _shards.Add(canonical);
        RefreshShardsVisual();
        EmitContextEdit();
    }

    private void RemoveShard_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int idx } || idx < 0 || idx >= _shards.Count) return;
        _shards.RemoveAt(idx);
        RefreshShardsVisual();
        EmitContextEdit();
    }

    private void RivenSelector_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressContextEvents || sender is not ComboBox changed) return;
        string picked = SelectedRivenStat(changed);
        if (picked.Length > 0)
        {
            _suppressContextEvents = true;
            try
            {
                foreach (var other in RivenBoxes)
                {
                    if (!ReferenceEquals(other, changed) && SelectedRivenStat(other) == picked)
                        other.SelectedIndex = 0;
                }
            }
            finally { _suppressContextEvents = false; }
        }
        EmitContextEdit();
    }

    private void ClearRiven_Click(object sender, RoutedEventArgs e)
    {
        _suppressContextEvents = true;
        try
        {
            foreach (var box in RivenBoxes) box.SelectedIndex = 0;
            _legacyRivenText = "";
        }
        finally { _suppressContextEvents = false; }
        EmitContextEdit();
    }

    private void ClearLegacyRiven_Click(object sender, RoutedEventArgs e)
    {
        _legacyRivenText = "";
        EmitContextEdit();
    }

    private void IncarnonSelector_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressContextEvents) return;
        if (IncarnonBoxes.Any(b => b.SelectedIndex > 0))
            _legacyIncarnonText = "";
        RefreshIncarnonVisual();
        EmitContextEdit();
    }

    private void ClearIncarnon_Click(object sender, RoutedEventArgs e)
    {
        _suppressContextEvents = true;
        try
        {
            foreach (var box in IncarnonBoxes) box.SelectedIndex = 0;
            _legacyIncarnonText = "";
        }
        finally { _suppressContextEvents = false; }
        RefreshIncarnonVisual();
        EmitContextEdit();
    }

    private void ClearLegacyIncarnon_Click(object sender, RoutedEventArgs e)
    {
        _legacyIncarnonText = "";
        RefreshIncarnonVisual();
        EmitContextEdit();
    }

    private void EmitContextEdit()
    {
        string helminth = ComposeHelminthForStorage();
        string[]? shards = _shards.Count > 0 ? _shards.ToArray() : null;
        string incarnon = ComposeIncarnonForStorage();
        string riven = ComposeRivenForStorage();
        var spec = ReadRivenSpecFromUi();
        RefreshRivenPreview(spec);
        ContextEdited?.Invoke(helminth, shards, incarnon, riven);
    }

    internal void RefreshPaste(bool targeted, bool reading)
    {
        if (reading) { _messageVersion++; _error = null; }
        Paste.Content = reading ? "正在识别配卡…" : _error ??
            (targeted ? "粘贴截图到此装备    Ctrl+V" : "粘贴截图到此装备");
        Paste.SetResourceReference(ForegroundProperty, _error == null ? "AccentCyan" : "AccentRed");
        Paste.IsEnabled = !reading;
    }

    internal async Task ShowFailureAsync(string message, Func<bool> targeted)
    {
        int version = ++_messageVersion;
        _error = message;
        RefreshPaste(targeted(), false);
        await Task.Delay(3000);
        if (version != _messageVersion) return;
        _error = null;
        RefreshPaste(targeted(), false);
    }
}

using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using WfToolbox.App.Services;
using Brush = System.Windows.Media.Brush;

namespace WfToolbox.App.Views;

public partial class BuildPublishWindow : Window
{
    private readonly SavedBuild _build;
    private readonly string? _existingPlazaId;
    private readonly List<ToggleButton> _tagButtons = [];
    private PlazaEquipmentOption? _selectedEquipment;
    private DateTime _equipmentPopupClosedUtc = DateTime.MinValue;
    private bool _initializing = true;
    private bool _updatingEquipmentText;
    private bool _submitting;

    public PlazaBuildEntry? PublishedEntry { get; private set; }
    public string ResultMessage { get; private set; } = "";

    public BuildPublishWindow(SavedBuild build)
    {
        InitializeComponent();
        AppDialog.StyleWindow(this);
        _build = build;
        _existingPlazaId = BuildPlazaService.GetPublishedPlazaId(build.Id);

        if (!string.IsNullOrWhiteSpace(_existingPlazaId))
        {
            Title = "更新配装广场投稿";
            HeaderTitle.Text = "更新已发布的配装投稿";
            ModeBadgeText.Text = "覆盖更新";
            ModeBadge.Background = (Brush)FindResource("AccentGreenSoft");
            ModeBadge.BorderBrush = (Brush)FindResource("AccentGreen");
            ModeBadgeText.Foreground = (Brush)FindResource("AccentGreen");
            SubmitBtn.Content = "更新线上投稿";
        }
        else
        {
            Title = "投稿到配装广场";
        }

        CategoryBox.ItemsSource = BuildPlazaService.Categories;

        foreach (string tag in BuildPlazaService.PresetTags)
        {
            var btn = new ToggleButton
            {
                Content = tag,
                Tag = tag,
                Style = (Style)FindResource("TagChipToggle")
            };
            btn.Checked += TagChip_Toggled;
            btn.Unchecked += TagChip_Toggled;
            _tagButtons.Add(btn);
            TagWrapPanel.Children.Add(btn);
        }

        PrefillFields();
        _initializing = false;
        RefreshValidation();
    }

    private void PrefillFields()
    {
        string rawTitle = string.IsNullOrWhiteSpace(_build.Name) ? _build.DisplayName : _build.Name.Trim();
        TitleBox.Text = rawTitle.Length > BuildPlazaService.MaxTitleLength
            ? rawTitle[..BuildPlazaService.MaxTitleLength]
            : rawTitle;

        var inferredEq = BuildPlazaService.InferEquipment(_build);
        string category = BuildPlazaService.InferCategoryFromLayout(_build.Layout, inferredEq?.Category);
        CategoryBox.SelectedItem = category;

        if (inferredEq != null && string.Equals(inferredEq.Category, category, StringComparison.Ordinal))
            ApplySelectedEquipment(inferredEq);
        else
            RefreshEquipmentSuggestions(openPopup: false);

        string rawNotes = (_build.Notes ?? "").Replace("\r\n", "\n").Trim();
        SummaryBox.Text = rawNotes.Length > BuildPlazaService.MaxSummaryLength
            ? rawNotes[..BuildPlazaService.MaxSummaryLength]
            : rawNotes;

        var state = BuildPlazaService.LoadState();
        AuthorBox.Text = state.LastAuthorName ?? "";

        RenderPreview();
    }

    private void RenderPreview()
    {
        var sheets = _build.Sheets.ToList();
        var (aura, exilus, mainMods, arcanes, sheetCount) = BuildPlazaService.ExtractPreview(_build);
        int filled = BuildPlazaService.CountFilledCards(_build);
        PreviewMetaText.Text = $"共 {sheetCount} 件装备 · 首组 {filled} 张卡片/赋能\n版本标：{BuildPlazaService.CurrentPatchTag()} · 方案 B 结构化同步";

        var lines = new List<string>();
        if (sheets.Count > 1)
        {
            string parts = string.Join(" / ", sheets.Select(s =>
                string.IsNullOrWhiteSpace(s.Title) ? s.EffectiveRole : $"{s.EffectiveRole}·{s.Title.Trim()}"));
            lines.Add($"整套部位：{parts}");
        }
        if (mainMods.Length > 0) lines.Add("首组主卡：" + string.Join(" / ", mainMods));
        var extras = new List<string>();
        if (!string.IsNullOrWhiteSpace(aura)) extras.Add($"光环/架势：{aura}");
        if (!string.IsNullOrWhiteSpace(exilus)) extras.Add($"特殊槽：{exilus}");
        if (arcanes.Length > 0) extras.Add("赋能：" + string.Join("、", arcanes));
        if (extras.Count > 0) lines.Add(string.Join("  ·  ", extras));

        var contextParts = new List<string>();
        var helminths = sheets.Where(s => !string.IsNullOrWhiteSpace(s.Helminth)).Select(s => s.Helminth!.Trim()).Distinct().ToList();
        if (helminths.Count > 0) contextParts.Add($"移植：{string.Join(" / ", helminths)}");
        int shardCount = sheets.Sum(s => s.ArchonShards?.Length ?? 0);
        if (shardCount > 0) contextParts.Add($"源力石 ×{shardCount}");
        var incarnons = sheets.Where(s => !string.IsNullOrWhiteSpace(s.IncarnonTree)).Select(s => s.IncarnonTree!.Trim()).Distinct().ToList();
        if (incarnons.Count > 0) contextParts.Add($"灵化：{string.Join(" / ", incarnons)}");
        if (contextParts.Count > 0) lines.Add("附加配置：" + string.Join("  ·  ", contextParts));

        var rivens = sheets
            .Select(s => (Role: s.EffectiveTitle, Riven: BuildRivenSpec.NormalizeForStorage(s.Riven)))
            .Where(x => x.Riven.Length > 0)
            .ToList();
        if (rivens.Count > 1)
        {
            foreach (var item in rivens)
                lines.Add($"紫卡（{item.Role}）：{item.Riven.Replace("\r\n", " ").Replace("\n", " ")}");
        }
        else if (rivens.Count == 1)
        {
            lines.Add("紫卡：" + rivens[0].Riven.Replace("\r\n", " ").Replace("\n", " "));
        }
        else
        {
            string riven = _build.FirstNonEmptyRiven;
            if (riven.Length > 0) lines.Add("紫卡：" + riven.Replace("\r\n", " ").Replace("\n", " "));
        }

        if (lines.Count == 0) lines.Add("（当前首组配卡为空，请先识别或填写至少 4 张 MOD/赋能）");
        PreviewCardsText.Text = string.Join("\n", lines);
    }

    private string[] SelectedTags() =>
        _tagButtons.Where(b => b.IsChecked == true).Select(b => (string)b.Tag).ToArray();

    private void TagChip_Toggled(object sender, RoutedEventArgs e)
    {
        if (_initializing) return;
        var selected = SelectedTags();
        if (selected.Length > BuildPlazaService.MaxTagCount && sender is ToggleButton btn)
        {
            btn.IsChecked = false;
            ValidationHint.Foreground = (Brush)FindResource("AccentGold");
            ValidationHint.Text = $"最多选择 {BuildPlazaService.MaxTagCount} 个场景标签。";
            return;
        }
        RefreshValidation();
    }

    private string CurrentCategory() => CategoryBox.SelectedItem as string ?? "";

    private void UpdateEquipmentClearVisual()
    {
        bool empty = string.IsNullOrEmpty(EquipmentSearchBox.Text);
        EquipmentPlaceholder.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        EquipmentClearBtn.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ApplySelectedEquipment(PlazaEquipmentOption? option)
    {
        _selectedEquipment = option;
        _updatingEquipmentText = true;
        try
        {
            EquipmentSearchBox.Text = option?.DisplayLabel ?? "";
            UpdateEquipmentClearVisual();
        }
        finally { _updatingEquipmentText = false; }
        EquipmentPopup.IsOpen = false;
    }

    private void RefreshEquipmentSuggestions(bool openPopup)
    {
        string query = _selectedEquipment != null &&
            string.Equals(EquipmentSearchBox.Text.Trim(), _selectedEquipment.DisplayLabel, StringComparison.OrdinalIgnoreCase)
            ? ""
            : EquipmentSearchBox.Text;
        var filtered = BuildPlazaService.FilterEquipment(CurrentCategory(), query);
        EquipmentSuggestList.ItemsSource = filtered;
        EquipmentEmptyHint.Visibility = filtered.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        int selectedIdx = -1;
        if (_selectedEquipment != null)
        {
            for (int i = 0; i < filtered.Count; i++)
            {
                if (string.Equals(filtered[i].NameEn, _selectedEquipment.NameEn, StringComparison.OrdinalIgnoreCase))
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
        EquipmentSuggestList.SelectedIndex = selectedIdx;
        if (selectedIdx >= 0) EquipmentSuggestList.ScrollIntoView(filtered[selectedIdx]);
        if (openPopup) EquipmentPopup.IsOpen = true;
    }

    private void CategoryBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing) return;
        string cat = CurrentCategory();
        // 切换分类后，若当前已选装备不属于新分类则自动清空，确保左右联动一致。
        if (_selectedEquipment != null && !string.Equals(_selectedEquipment.Category, cat, StringComparison.Ordinal))
            ApplySelectedEquipment(null);
        RefreshEquipmentSuggestions(openPopup: EquipmentPopup.IsOpen);
        RefreshValidation();
    }

    private void EquipmentSearchBox_GotFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (_initializing) return;
        RefreshEquipmentSuggestions(openPopup: true);
    }

    private void EquipmentSearchBox_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_initializing) return;
        if (EquipmentSearchBox.IsKeyboardFocusWithin && !EquipmentPopup.IsOpen)
            RefreshEquipmentSuggestions(openPopup: true);
    }

    private void EquipmentPopup_Closed(object? sender, EventArgs e)
    {
        _equipmentPopupClosedUtc = DateTime.UtcNow;
    }

    private void EquipmentClearBtn_Click(object sender, RoutedEventArgs e)
    {
        ApplySelectedEquipment(null);
        EquipmentSearchBox.Focus();
        RefreshEquipmentSuggestions(openPopup: true);
        RefreshValidation();
    }

    private void EquipmentDropBtn_Click(object sender, RoutedEventArgs e)
    {
        if (EquipmentPopup.IsOpen || (DateTime.UtcNow - _equipmentPopupClosedUtc).TotalMilliseconds < 220)
        {
            EquipmentPopup.IsOpen = false;
            return;
        }
        EquipmentSearchBox.Focus();
        RefreshEquipmentSuggestions(openPopup: true);
    }

    private void EquipmentSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        UpdateEquipmentClearVisual();
        if (_initializing || _updatingEquipmentText) return;
        if (_selectedEquipment != null &&
            !string.Equals(EquipmentSearchBox.Text.Trim(), _selectedEquipment.DisplayLabel, StringComparison.OrdinalIgnoreCase))
            _selectedEquipment = null;
        RefreshEquipmentSuggestions(openPopup: true);
        RefreshValidation();
    }

    private void EquipmentSearchBox_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Down)
        {
            if (!EquipmentPopup.IsOpen) RefreshEquipmentSuggestions(openPopup: true);
            else if (EquipmentSuggestList.Items.Count > 0)
            {
                EquipmentSuggestList.SelectedIndex = Math.Min(EquipmentSuggestList.Items.Count - 1, EquipmentSuggestList.SelectedIndex + 1);
                EquipmentSuggestList.ScrollIntoView(EquipmentSuggestList.SelectedItem);
            }
            e.Handled = true;
        }
        else if (e.Key == Key.Up && EquipmentPopup.IsOpen && EquipmentSuggestList.Items.Count > 0)
        {
            EquipmentSuggestList.SelectedIndex = Math.Max(0, EquipmentSuggestList.SelectedIndex - 1);
            EquipmentSuggestList.ScrollIntoView(EquipmentSuggestList.SelectedItem);
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && EquipmentPopup.IsOpen && EquipmentSuggestList.SelectedItem is PlazaEquipmentOption picked)
        {
            ApplySelectedEquipment(picked);
            EquipmentSearchBox.CaretIndex = EquipmentSearchBox.Text.Length;
            RefreshValidation();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && EquipmentPopup.IsOpen)
        {
            EquipmentPopup.IsOpen = false;
            e.Handled = true;
        }
    }

    private void EquipmentSuggestList_Click(object sender, MouseButtonEventArgs e)
    {
        if (EquipmentSuggestList.SelectedItem is not PlazaEquipmentOption picked) return;
        ApplySelectedEquipment(picked);
        EquipmentSearchBox.CaretIndex = EquipmentSearchBox.Text.Length;
        RefreshValidation();
    }

    private void Field_Changed(object sender, EventArgs e)
    {
        if (!_initializing) RefreshValidation();
    }

    private PlazaValidationResult RefreshValidation()
    {
        TitleCountText.Text = $"{TitleBox.Text.Trim().Length} / {BuildPlazaService.MaxTitleLength}";
        SummaryCountText.Text = $"{SummaryBox.Text.Trim().Length} / {BuildPlazaService.MaxSummaryLength}";
        var tags = SelectedTags();
        TagCountText.Text = $"已选 {tags.Length} / {BuildPlazaService.MaxTagCount}";

        var result = BuildPlazaService.ValidateForPublish(
            TitleBox.Text,
            CategoryBox.SelectedItem as string,
            tags,
            SummaryBox.Text,
            AuthorBox.Text,
            _build);

        SubmitBtn.IsEnabled = !_submitting && result.IsValid;
        if (!result.IsValid)
        {
            ValidationHint.Foreground = (Brush)FindResource("AccentRed");
            ValidationHint.Text = result.Error;
        }
        else if (!_submitting)
        {
            ValidationHint.Foreground = (Brush)FindResource("AccentGreen");
            ValidationHint.Text = "✓ 已通过发布格式与内容预检";
        }
        return result;
    }

    private (string En, string Zh) ResolveEquipment()
    {
        if (_selectedEquipment != null)
            return (_selectedEquipment.NameEn, _selectedEquipment.NameZh);

        string typed = (EquipmentSearchBox.Text ?? "").Trim();
        if (typed.Length > 0)
        {
            var pool = BuildPlazaService.FilterEquipment(CurrentCategory(), null);
            var matched = pool.FirstOrDefault(e =>
                string.Equals(e.DisplayLabel, typed, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(e.NameZh, typed, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(e.NameEn, typed, StringComparison.OrdinalIgnoreCase));
            if (matched != null) return (matched.NameEn, matched.NameZh);
        }
        return ("", typed);
    }

    private async void Submit_Click(object sender, RoutedEventArgs e)
    {
        if (_submitting) return;
        var check = RefreshValidation();
        if (!check.IsValid) return;

        _submitting = true;
        SubmitBtn.IsEnabled = false;
        CancelBtn.IsEnabled = false;
        SubmitBtn.Content = "发布中…";
        ValidationHint.Foreground = (Brush)FindResource("AccentCyan");
        ValidationHint.Text = "正在提交配装到云端广场…";

        try
        {
            var (eqEn, eqZh) = ResolveEquipment();
            var req = new PlazaPublishRequest(
                _build.Id,
                _existingPlazaId,
                check.NormalizedTitle,
                eqEn,
                eqZh,
                CategoryBox.SelectedItem as string ?? "其他",
                check.NormalizedTags,
                check.NormalizedSummary,
                check.NormalizedAuthor,
                _build);

            var (ok, message, entry) = await BuildPlazaService.PublishAsync(req);
            ResultMessage = message;
            if (ok && entry != null)
            {
                PublishedEntry = entry;
                this.Accept();
                return;
            }

            ValidationHint.Foreground = (Brush)FindResource("AccentGold");
            ValidationHint.Text = message;
        }
        finally
        {
            _submitting = false;
            CancelBtn.IsEnabled = true;
            SubmitBtn.Content = string.IsNullOrWhiteSpace(_existingPlazaId) ? "发布到配装广场" : "更新线上投稿";
            SubmitBtn.IsEnabled = RefreshValidation().IsValid;
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();
}

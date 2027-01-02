using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using WfToolbox.App.Services;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Button = System.Windows.Controls.Button;

namespace WfToolbox.App.Views;

public partial class BuildLibraryView
{
    public static readonly DependencyProperty PlazaGridColumnsProperty = DependencyProperty.Register(
        nameof(PlazaGridColumns), typeof(int), typeof(BuildLibraryView), new PropertyMetadata(4));

    public int PlazaGridColumns
    {
        get => (int)GetValue(PlazaGridColumnsProperty);
        set => SetValue(PlazaGridColumnsProperty, Math.Clamp(value, 2, 5));
    }

    private string _plazaCategory = "全部";
    private string _plazaTag = "";
    private string _plazaSort = "hot";
    private string _plazaScope = "all";
    private string _plazaRiven = "all";
    private bool _plazaSyncedOnce;
    private readonly List<Button> _plazaTagButtons = [];

    private sealed class PlazaTileVm : INotifyPropertyChanged
    {
        private System.Windows.Media.ImageSource? _equipmentImage;

        public PlazaBuildEntry Entry { get; init; } = null!;
        public string PrimaryTitle { get; init; } = "";
        public string Subtitle { get; init; } = "";
        public Visibility SubtitleVisibility => string.IsNullOrWhiteSpace(Subtitle) ? Visibility.Collapsed : Visibility.Visible;
        public string Category => Entry.Category;
        public string[] Tags => Entry.Tags;
        public string AuthorMetaText => string.IsNullOrWhiteSpace(Entry.PatchTag)
            ? Entry.AuthorName
            : $"{Entry.AuthorName} · {Entry.PatchTag}";
        public string SaveCountText => $"★ {Entry.SaveCount}";
        public string MultiSheetBadge => $"{Entry.SheetCount} 件整套";

        public static (string Primary, string Sub) SplitDisplayTitle(PlazaBuildEntry entry)
        {
            string raw = (entry.Title ?? "").Trim();
            string equip = !string.IsNullOrWhiteSpace(entry.EquipmentZh) ? entry.EquipmentZh.Trim() : (entry.EquipmentEn ?? "").Trim();
            foreach (string sep in new[] { " · ", " - ", " — ", "｜", "|", "：", ":" })
            {
                int idx = raw.IndexOf(sep, StringComparison.Ordinal);
                if (idx > 0 && idx + sep.Length < raw.Length)
                {
                    string left = raw[..idx].Trim();
                    string right = raw[(idx + sep.Length)..].Trim();
                    if (left.Length > 0 && right.Length > 0)
                        return (left, right);
                }
            }
            if (equip.Length > 0 && !raw.Contains(equip, StringComparison.OrdinalIgnoreCase))
                return (equip, raw);
            return (raw, "");
        }

        public Visibility FeaturedVisibility => Entry.IsFeatured ? Visibility.Visible : Visibility.Collapsed;
        public Visibility MultiSheetVisibility => Entry.SheetCount > 1 ? Visibility.Visible : Visibility.Collapsed;

        public string StockSummaryText { get; init; } = "";
        public Visibility StockSummaryVisibility => string.IsNullOrWhiteSpace(StockSummaryText) ? Visibility.Collapsed : Visibility.Visible;
        public Brush StockSummaryBg { get; init; } = Brushes.Transparent;
        public Brush StockSummaryBorder { get; init; } = Brushes.Transparent;
        public Brush StockSummaryFg { get; init; } = Brushes.White;

        public System.Windows.Media.ImageSource? EquipmentImage
        {
            get => _equipmentImage;
            set
            {
                _equipmentImage = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(EquipmentImage)));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }

    private void InitializePlazaControls()
    {
        PlazaTagFilterBar.Children.Clear();
        _plazaTagButtons.Clear();

        void AddTagPill(string label, string tagValue)
        {
            var btn = new Button
            {
                Content = label,
                Tag = tagValue,
                Style = (Style)FindResource(tagValue.Length == 0 ? "SegPillActiveBtn" : "SegPillBtn"),
                Padding = new Thickness(9, 2, 9, 2),
                Margin = new Thickness(0, 0, 5, 4)
            };
            btn.Click += PlazaTagFilter_Click;
            _plazaTagButtons.Add(btn);
            PlazaTagFilterBar.Children.Add(btn);
        }

        AddTagPill("全部场景", "");
        foreach (string tag in BuildPlazaService.PresetTags)
            AddTagPill(tag, tag);
    }

    private void PlazaScroll_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        double w = e.NewSize.Width;
        if (w <= 0) return;
        int cols = w < 640 ? 2 : w < 880 ? 3 : w >= 1340 ? 5 : 4;
        if (PlazaGridColumns != cols)
            PlazaGridColumns = cols;
    }

    private async void SwitchBuildTab_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tab }) return;
        bool showPlaza = tab == "plaza";
        MyBuildsPanel.Visibility = showPlaza ? Visibility.Collapsed : Visibility.Visible;
        BuildPlazaPanel.Visibility = showPlaza ? Visibility.Visible : Visibility.Collapsed;
        MyBuildsHeaderActions.Visibility = showPlaza ? Visibility.Collapsed : Visibility.Visible;
        PlazaHeaderActions.Visibility = showPlaza ? Visibility.Visible : Visibility.Collapsed;
        BtnMyBuildsTab.Style = (Style)FindResource(showPlaza ? "SegPillBtn" : "SegPillActiveBtn");
        BtnPlazaTab.Style = (Style)FindResource(showPlaza ? "SegPillActiveBtn" : "SegPillBtn");

        if (showPlaza)
        {
            RefreshPlazaList();
            if (!_plazaSyncedOnce)
            {
                _plazaSyncedOnce = true;
                var (_, message) = await BuildPlazaService.RefreshFromCloudAsync(force: false);
                if (BuildPlazaPanel.Visibility == Visibility.Visible)
                {
                    Status.Text = message;
                    RefreshPlazaList();
                }
            }
        }
    }

    private void PlazaCategory_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string cat }) return;
        _plazaCategory = cat;
        var active = (Style)FindResource("SegPillActiveBtn");
        var idle = (Style)FindResource("SegPillBtn");
        foreach (var btn in PlazaCategoryBar.Children.OfType<Button>())
            btn.Style = Equals(btn.Tag, cat) ? active : idle;
        RefreshPlazaList();
    }

    private void PlazaTagFilter_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag }) return;
        _plazaTag = tag;
        var active = (Style)FindResource("SegPillActiveBtn");
        var idle = (Style)FindResource("SegPillBtn");
        foreach (var btn in _plazaTagButtons)
            btn.Style = Equals(btn.Tag, tag) ? active : idle;
        RefreshPlazaList();
    }

    private System.Windows.Threading.DispatcherTimer? _plazaSearchTimer;

    private void PlazaSearch_Changed(object sender, TextChangedEventArgs e)
    {
        if (PlazaSearchPlaceholder != null)
            PlazaSearchPlaceholder.Visibility = string.IsNullOrEmpty(PlazaSearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        if (BuildPlazaPanel.Visibility != Visibility.Visible) return;
        _plazaSearchTimer ??= CreateDebouncedAction(180, () =>
        {
            if (BuildPlazaPanel.Visibility == Visibility.Visible)
                RefreshPlazaList();
        });
        _plazaSearchTimer.Stop();
        _plazaSearchTimer.Start();
    }

    private void PlazaSort_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (PlazaSortBox.SelectedItem is ComboBoxItem { Tag: string sort })
        {
            _plazaSort = sort;
            if (BuildPlazaPanel != null && BuildPlazaPanel.Visibility == Visibility.Visible)
                RefreshPlazaList();
        }
    }

    private void PlazaScope_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (PlazaScopeBox.SelectedItem is ComboBoxItem { Tag: string scope })
        {
            _plazaScope = scope;
            if (BuildPlazaPanel != null && BuildPlazaPanel.Visibility == Visibility.Visible)
                RefreshPlazaList();
        }
    }

    private void PlazaRiven_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (PlazaRivenBox.SelectedItem is ComboBoxItem { Tag: string riven })
        {
            _plazaRiven = riven;
            if (BuildPlazaPanel != null && BuildPlazaPanel.Visibility == Visibility.Visible)
                RefreshPlazaList();
        }
    }

    private async void PlazaRefresh_Click(object sender, RoutedEventArgs e)
    {
        PlazaRefreshBtn.IsEnabled = false;
        PlazaRefreshBtn.Content = "同步中…";
        try
        {
            var (_, message) = await BuildPlazaService.RefreshFromCloudAsync(force: true);
            Status.Text = message;
            RefreshPlazaList();
        }
        finally
        {
            PlazaRefreshBtn.IsEnabled = true;
            PlazaRefreshBtn.Content = "↻ 刷新广场";
        }
    }

    private async Task OpenPublishToPlazaAsync(SavedBuild build)
    {
        if (build.Sheets.Any(s => _reading.Contains(s.Id)))
        {
            Status.Text = "请等当前配卡识别完成后再投稿到配装广场。";
            return;
        }
        var dialog = new BuildPublishWindow(build) { Owner = Window.GetWindow(this) };
        if (await dialog.ShowSecondary() && dialog.PublishedEntry != null)
        {
            Status.Text = dialog.ResultMessage;
            if (BuildPlazaPanel.Visibility == Visibility.Visible)
                RefreshPlazaList();
        }
    }

    private async void PlazaCard_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: PlazaTileVm tile }) return;
        var detail = new BuildPlazaDetailWindow(
            tile.Entry,
            tile.EquipmentImage,
            _inventory,
            _dropCodex,
            _stockByName,
            SavePlazaEntryToMine,
            _openMarket,
            _addToPlanner,
            async entry =>
            {
                var res = await BuildPlazaService.DeletePublishedAsync(entry.Id);
                Status.Text = res.Message;
                return res;
            },
            async (entry, reason) =>
            {
                var res = await BuildPlazaService.ReportAsync(entry.Id, reason);
                Status.Text = res.Message;
                return res;
            })
        {
            Owner = Window.GetWindow(this)
        };

        await detail.ShowSecondary();
        if (detail.PlazaChanged && BuildPlazaPanel.Visibility == Visibility.Visible)
            RefreshPlazaList();
    }

    private void SavePlazaEntryToMine(PlazaBuildEntry entry)
    {
        try
        {
            var imported = _library.Import(entry.ToSavedBuild());
            if (_loaded)
            {
                var row = Row(imported);
                InsertSorted(row);
                BuildList.SelectedItem = row;
                BuildList.ScrollIntoView(row);
            }
            _ = BuildPlazaService.RecordSaveAsync(entry);
            Status.Text = $"已将「{entry.Title}」无损收藏到「我的配装」，可随时切换查看或编辑。";
        }
        catch (Exception ex) when (IsStorageError(ex))
        {
            Status.Text = $"收藏失败：{ex.Message}";
        }
    }

    private void RefreshPlazaList()
    {
        Brush ThemeBrush(string key) => (Brush)FindResource(key);
        var ownedBg = ThemeBrush("AccentGreenSoft");
        var ownedBd = ThemeBrush("AccentGreen");
        var missBg = ThemeBrush("AccentRedSoft");
        var missBd = ThemeBrush("AccentRed");

        bool hasStock = _inventory?.HasUpgradeInventory == true && _stockByName != null;
        var ownedSlugs = hasStock
            ? new HashSet<string>(_inventory!.ModsAndArcanes.Where(u => u.Count > 0).Select(u => u.Slug), StringComparer.OrdinalIgnoreCase)
            : null;

        var all = BuildPlazaService.GetAllMerged();
        var filtered = BuildPlazaService.Query(all, new PlazaQueryOptions(
            SearchText: PlazaSearchBox?.Text ?? "",
            CategoryFilter: _plazaCategory,
            TagFilter: _plazaTag,
            SortBy: _plazaSort,
            ScopeFilter: _plazaScope,
            RivenFilter: _plazaRiven));
        PlazaSourceLabel.Text = filtered.Count == all.Count
            ? $"{BuildPlazaService.SourceLabel} · 共 {all.Count} 套"
            : $"{BuildPlazaService.SourceLabel} · 显示 {filtered.Count} / {all.Count} 套";

        var tiles = new List<PlazaTileVm>(filtered.Count);
        foreach (var entry in filtered)
        {
            int checkedCount = 0;
            int ownedCount = 0;
            int missingCount = 0;

            void CountStock(string? modName, bool isArcane)
            {
                if (ownedSlugs == null || string.IsNullOrWhiteSpace(modName)) return;
                bool isRivenCard = !isArcane && (modName.Contains("紫卡", StringComparison.Ordinal) ||
                    modName.Contains("裂罅", StringComparison.Ordinal) ||
                    modName.Contains("Riven", StringComparison.OrdinalIgnoreCase));
                if (!CheckCardStock(_inventory, _stockByName, ownedSlugs, modName, isArcane, isRivenCard, false, out _, out bool owned))
                    return;
                checkedCount++;
                if (owned) ownedCount++;
                else missingCount++;
            }

            if (entry.Sheets is { Length: > 0 } structuredSheets)
            {
                foreach (var sheet in structuredSheets)
                {
                    if (sheet.Slots == null) continue;
                    foreach (var slot in sheet.Slots)
                    {
                        if (string.IsNullOrWhiteSpace(slot.Name)) continue;
                        if (ownedSlugs == null) break;
                        if (!CheckCardStock(_inventory, _stockByName, ownedSlugs, slot.Name, slot.IsArcane, slot.IsRivenCard, false, out _, out bool owned))
                            continue;
                        checkedCount++;
                        if (owned) ownedCount++;
                        else missingCount++;
                    }
                }
            }
            else
            {
                CountStock(entry.AuraOrStance, false);
                CountStock(entry.Exilus, false);
                foreach (var m in entry.MainMods) CountStock(m, false);
                foreach (var a in entry.Arcanes) CountStock(a, true);
            }

            string stockText = "";
            Brush stockBg = Brushes.Transparent, stockBd = Brushes.Transparent, stockFg = Brushes.White;
            if (checkedCount > 0)
            {
                if (missingCount == 0)
                {
                    stockText = $"✓ 已齐 ({ownedCount}/{checkedCount})";
                    stockBg = ownedBg;
                    stockBd = ownedBd;
                    stockFg = ownedBd;
                }
                else
                {
                    stockText = $"缺 {missingCount} 张";
                    stockBg = missBg;
                    stockBd = missBd;
                    stockFg = missBd;
                }
            }

            var (primaryTitle, subtitle) = PlazaTileVm.SplitDisplayTitle(entry);
            var tile = new PlazaTileVm
            {
                Entry = entry,
                PrimaryTitle = primaryTitle,
                Subtitle = subtitle,
                StockSummaryText = stockText,
                StockSummaryBg = stockBg,
                StockSummaryBorder = stockBd,
                StockSummaryFg = stockFg
            };
            if (_visuals != null && !string.IsNullOrWhiteSpace(entry.EquipmentEn))
                tile.EquipmentImage = _visuals.GetImmediateOrCachedImage(null, entry.EquipmentEn, img => tile.EquipmentImage = img);
            tiles.Add(tile);
        }

        PlazaBuildsList.ItemsSource = tiles;
        bool empty = tiles.Count == 0;
        PlazaEmptyState.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        PlazaScroll.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        if (empty && (_plazaScope == "mine" || _plazaCategory == "我的投稿"))
        {
            PlazaEmptyTitle.Text = "你还没有发布过配装投稿";
            PlazaEmptyHint.Text = "切回「我的配装」，选一套满意的配装点击顶部「投稿广场」即可一键分享。";
        }
        else if (empty)
        {
            PlazaEmptyTitle.Text = "暂无符合条件的配装";
            PlazaEmptyHint.Text = "试试清空搜索关键词或切换分类与场景标签。";
        }
    }
}

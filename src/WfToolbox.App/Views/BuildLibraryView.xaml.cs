using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WfToolbox.App.Models;
using WfToolbox.App.Services;
using Brush = System.Windows.Media.Brush;
using Button = System.Windows.Controls.Button;
using Clipboard = System.Windows.Clipboard;
using IDataObject = System.Windows.IDataObject;

namespace WfToolbox.App.Views;

public partial class BuildLibraryView : System.Windows.Controls.UserControl
{
    private readonly BuildLibrary _library = new(Path.Combine(AppPaths.ConfigDir, "配装器"));
    private bool _loaded;
    private ListBoxItem? _pressed, _dragRow, _dropMarker;
    private System.Windows.Point _pressPoint;
    private long _pressedAt;
    private Window? _titleWindow;
    private readonly HashSet<Guid> _reading = [];
    private bool _changing;
    private ListBoxItem? _active;
    private LocalInventoryService? _inventory;
    private MarketService? _market;
    private DropCodexService? _dropCodex;
    private ItemVisualService? _visuals;
    private ILookup<(string Name, bool Arcane), MarketItemEntry>? _stockByName;
    private Action<MarketItemEntry>? _openMarket;
    private Action<FarmingGoal, Window?>? _addToPlanner;
    private BuildGameOverlay? _overlay;
    private Guid? _overlayBuildId;
    private int _overlayRequestVersion;
    private Guid? _pasteTarget;
    private Guid? _selectedSheetId;
    private bool _stackViewMode;

    internal void InitializeInventory(LocalInventoryService inventory, MarketService market,
        DropCodexService dropCodex, Action<MarketItemEntry> openMarket,
        Action<FarmingGoal, Window?> addToPlanner, ItemVisualService? visuals = null)
    {
        _inventory = inventory;
        _market = market;
        _dropCodex = dropCodex;
        _visuals = visuals;
        _stockByName = market.Items.Where(LocalInventoryService.IsModOrArcane)
            .SelectMany(item => new[] { BuildModCatalog.Key(item.NameZh), BuildModCatalog.Key(item.NameEn) }
                .Where(key => key.Length > 0).Distinct()
                .Select(key => (Key: (key, item.Tags.Contains("arcane_enhancement", StringComparer.OrdinalIgnoreCase)), Item: item)))
            .ToLookup(pair => pair.Key, pair => pair.Item);
        _openMarket = openMarket;
        _addToPlanner = addToPlanner;
    }

    internal static (List<DropSourceRecord> Sources, FarmingGoal Goal) ResolveMissingCardInfo(
        DropCodexService? codex, string cardName, bool isArcane, MarketItemEntry? stockItem)
    {
        DropCodexEntry? entry = null;
        if (codex is { IsLoaded: true })
        {
            string?[] candidates =
            [
                stockItem?.NameEn,
                stockItem?.NameZh,
                cardName,
                cardName.Replace(" ", "")
            ];
            foreach (var c in candidates)
            {
                if (string.IsNullOrWhiteSpace(c)) continue;
                entry = codex.FindExact(c);
                if (entry != null) break;
            }
            if (entry == null && !string.IsNullOrWhiteSpace(stockItem?.NameEn ?? cardName))
            {
                string key = BuildModCatalog.Key(cardName);
                entry = codex.Search(stockItem?.NameEn ?? cardName, 6)
                    .FirstOrDefault(e => (e.Category is "MOD" or "赋能") &&
                        (BuildModCatalog.Key(e.NameZh) == key ||
                         (!string.IsNullOrWhiteSpace(stockItem?.NameEn) &&
                          string.Equals(e.NameEn, stockItem.NameEn, StringComparison.OrdinalIgnoreCase))));
            }
        }

        var sources = entry?.Sources
            .Where(s => !string.IsNullOrWhiteSpace(s.Where) || !string.IsNullOrWhiteSpace(s.Detail))
            .DistinctBy(s => $"{s.Kind}|{s.Where}|{s.Detail}", StringComparer.OrdinalIgnoreCase)
            .ToList() ?? [];

        string nameZh = stockItem?.NameZh is { Length: > 0 } mZh ? mZh
            : entry?.NameZh is { Length: > 0 } eZh ? eZh : cardName.Trim();
        string nameEn = stockItem?.NameEn is { Length: > 0 } mEn ? mEn
            : entry?.NameEn ?? "";
        string category = isArcane ? "赋能"
            : (entry?.Category is { Length: > 0 } cat && cat != "星图与敌人" ? cat : "MOD");

        return (sources, new FarmingGoal(nameZh, nameEn, category));
    }

    internal void RefreshStock()
    {
        if (IsVisible && _active?.Content is SavedBuild build)
        {
            ShowSlots(build);
            RefreshBuildChrome(build);
        }
        if (IsVisible && BuildPlazaPanel.Visibility == Visibility.Visible) RefreshPlazaList();
    }

    internal void CloseOverlay()
    {
        _overlayRequestVersion++;
        _overlayBuildId = null;
        _overlay?.Dispose();
        _overlay = null;
    }

    public BuildLibraryView()
    {
        InitializeComponent();
        InitializePlazaControls();
    }

    private BuildSheetView? ViewFor(Guid id) =>
        SheetsPanel.Children.OfType<BuildSheetView>().FirstOrDefault(v => v.SheetId == id);

    private static BuildSheet? GetSheet(ListBoxItem row, Guid id) =>
        ((SavedBuild)row.Content).Sheets.FirstOrDefault(s => s.Id == id);

    private bool SaveSheet(ListBoxItem row, BuildSheet sheet)
    {
        if (!BuildList.Items.Contains(row) || GetSheet(row, sheet.Id) == null) return false;
        var updated = ((SavedBuild)row.Content).WithSheet(sheet);
        if (!UpdateRow(row, updated)) return false;
        if (_active == row)
        {
            if (ViewFor(sheet.Id) is { } view) ShowSheet(view, sheet);
            RefreshBuildChrome(updated);
        }
        return true;
    }

    private void NewBuild_Click(object sender, RoutedEventArgs e)
    {
        if (!SaveEdits()) return;
        try { SelectNew(_library.Add()); }
        catch (Exception ex) when (IsStorageError(ex)) { Status.Text = $"新增失败：{ex.Message}"; }
    }

    private void SelectNew(SavedBuild build)
    {
        var row = Row(build);
        InsertSorted(row);
        BuildList.SelectedItem = row;
        BuildList.ScrollIntoView(row);
        NameBox.Focus();
        NameBox.SelectAll();
    }

    private void AddRoleSheet_Click(object sender, RoutedEventArgs e)
    {
        if (_active is not { Content: SavedBuild } || sender is not FrameworkElement anchor) return;
        var menu = new ContextMenu
        {
            Style = (Style)FindResource("BuildMenu"),
            PlacementTarget = anchor,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom
        };
        var style = (Style)FindResource("BuildMenuEntry");
        foreach (string role in BuildSheet.PresetRoles)
        {
            var mi = new MenuItem { Header = role, Style = style };
            mi.Click += (_, _) => AppendSheet(role, BuildSheet.DefaultLayoutForRole(role));
            menu.Items.Add(mi);
        }
        var custom = new MenuItem { Header = "空白配卡（自由布局）", Style = style };
        custom.Click += (_, _) => AppendSheet("", null);
        menu.Items.Add(custom);
        menu.IsOpen = true;
    }

    private void AppendSheet(string role = "", BuildLayoutKind? layout = null)
    {
        if (_active is not { Content: SavedBuild build } row || !SaveEdits()) return;
        build = (SavedBuild)row.Content;
        var sheet = new BuildSheet(Guid.NewGuid(), Role: role, Layout: layout);
        var updated = build with { AdditionalSheets = [.. build.AdditionalSheets ?? [], sheet] };
        if (!UpdateRow(row, updated)) return;
        var view = CreateSheet(row, sheet);
        _selectedSheetId = sheet.Id;
        ShowSlots(updated);
        RefreshBuildChrome(updated);
        Target(sheet.Id);
        view.SheetName.Focus();
        Dispatcher.InvokeAsync(() => view.BringIntoView(), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private static bool HasCards(BuildSheet sheet) =>
        sheet.Slots?.Any(slot => !string.IsNullOrWhiteSpace(slot.Name)) == true;

    private void Target(Guid? id)
    {
        _pasteTarget = id;
        foreach (BuildSheetView view in SheetsPanel.Children)
            view.RefreshPaste(view.SheetId == id, _reading.Contains(view.SheetId));
    }

    private async Task RemoveSheetAsync(ListBoxItem row, Guid id)
    {
        if (row.Content is not SavedBuild build || _reading.Contains(id)) return;
        var allSheets = build.Sheets.ToList();
        if (allSheets.Count <= 1) return;
        if (ViewFor(id) is not { } removing) return;
        var targetSheet = allSheets.FirstOrDefault(s => s.Id == id);
        string label = targetSheet != null ? $"{targetSheet.EffectiveRole} · {targetSheet.EffectiveTitle}" : $"装备 {SheetsPanel.Children.IndexOf(removing) + 1}";
        var dialog = new DeleteBuildWindow(label, true) { Owner = Window.GetWindow(this) };
        if (!await dialog.ShowSecondary() || _active != row || _reading.Contains(id)) return;

        build = (SavedBuild)row.Content;
        allSheets = build.Sheets.ToList();
        if (allSheets.Count <= 1) return;

        SavedBuild updated;
        string? imageToDelete = null;
        string? imageMoveFrom = null;
        string? imageMoveTo = null;

        if (id == build.Id)
        {
            var next = allSheets[1];
            updated = build with
            {
                SheetTitle = next.Title,
                SheetRole = next.Role,
                SheetConfigLabel = next.ConfigLabel,
                SheetHelminth = next.Helminth,
                SheetArchonShards = next.ArchonShards,
                SheetIncarnonTree = next.IncarnonTree,
                Riven = next.Riven,
                Layout = next.Layout,
                Slots = next.Slots,
                HasReadCardDetails = next.HasReadCardDetails,
                NeedsLayout = next.NeedsLayout,
                AdditionalSheets = allSheets.Skip(2).ToArray() is { Length: > 0 } rest ? rest : null
            };
            imageToDelete = _library.ImagePath(build.Id, build.Id);
            string nextImg = _library.ImagePath(build.Id, next.Id);
            if (File.Exists(nextImg))
            {
                imageMoveFrom = nextImg;
                imageMoveTo = imageToDelete;
            }
        }
        else
        {
            updated = build with
            {
                AdditionalSheets = build.AdditionalSheets?.Where(s => s.Id != id).ToArray() is { Length: > 0 } rest ? rest : null
            };
            imageToDelete = _library.ImagePath(build.Id, id);
        }

        if (!UpdateRow(row, updated)) return;
        if (_overlayBuildId == id) CloseOverlay();

        try
        {
            if (imageMoveFrom != null && imageMoveTo != null)
            {
                if (File.Exists(imageMoveTo)) File.Delete(imageMoveTo);
                File.Move(imageMoveFrom, imageMoveTo);
            }
            else if (imageToDelete != null && File.Exists(imageToDelete))
            {
                File.Delete(imageToDelete);
            }
        }
        catch (Exception ex) when (IsStorageError(ex))
        {
            Status.Text = $"装备已移除，原图清理失败：{ex.Message}";
        }

        // 重建右侧装备面板（确保提升首组后的 SheetId 与视图完全一致）
        SheetsPanel.Children.Clear();
        foreach (var s in updated.Sheets) CreateSheet(row, s);
        if (_selectedSheetId == id || updated.Sheets.All(s => s.Id != _selectedSheetId))
            _selectedSheetId = updated.Id;
        ShowSlots(updated);
        RefreshBuildChrome(updated);
        if (_pasteTarget == id)
        {
            _pasteTarget = null;
            var empty = SheetsPanel.Children.OfType<BuildSheetView>().LastOrDefault(v => v.Paste.Visibility == Visibility.Visible);
            if (empty != null) Target(empty.SheetId);
        }
        Status.Text = $"已移除「{label}」。";
    }

    private BuildSheetView CreateSheet(ListBoxItem row, BuildSheet sheet)
    {
        Guid id = sheet.Id;
        var build = (SavedBuild)row.Content;
        var view = new BuildSheetView(id);
        view.SlotGrid.ItemTemplate = view.ExtraSlots.ItemTemplate = (DataTemplate)FindResource("SlotCard");
        view.SheetName.Text = sheet.Title;
        view.SheetName.TextChanged += (_, _) =>
        {
            if (_active == row && GetSheet(row, id) is { } current && current.Title != view.SheetName.Text)
                ScheduleSheetTitleSave(row, id, view.SheetName.Text);
        };
        view.RoleSelected += role =>
        {
            if (_active != row || GetSheet(row, id) is not { } current) return;
            var nextLayout = current.Layout;
            if (!HasCards(current) && BuildSheet.DefaultLayoutForRole(role) is { } defaultLayout)
                nextLayout = defaultLayout;
            SaveSheet(row, current with { Role = role, Layout = nextLayout });
        };
        view.ContextEdited += (helminth, shards, incarnon, riven) =>
        {
            if (_active == row && GetSheet(row, id) is not null)
                ScheduleSheetContextSave(row, id, helminth, shards, incarnon, riven);
        };
        view.PreviewMouseDown += (_, _) => { if (view.Paste.Visibility == Visibility.Visible) Target(id); };
        view.Paste.Click += (_, _) => { Target(id); ReadClipboard(false); };
        view.Remove.Click += async (_, _) => await RemoveSheetAsync(row, id);
        view.Overlay.Click += async (_, _) => await ShowBuildOverlayAsync(row, id);
        view.Zoom.Click += (_, _) => Zoom(view);
        view.Change.Click += (_, _) =>
        {
            if (GetSheet(row, id) is not { } current || _reading.Contains(id)) return;
            view.Changing = !view.Changing;
            view.Candidate = null;
            view.ChooseLayout = false;
            ShowSheet(view, current);
            Target(view.Changing ? id : SheetsPanel.Children.OfType<BuildSheetView>()
                .LastOrDefault(v => v.Paste.Visibility == Visibility.Visible)?.SheetId);
            Status.Text = "";
        };
        if (File.Exists(_library.ImagePath(build.Id, id)))
        {
            try { view.Preview.Source = _library.ReadImage(build.Id, id, maxDecodeWidth: 1600); }
            catch (Exception ex) when (IsStorageError(ex)) { Status.Text = $"原图无法读取：{ex.Message}"; }
        }
        view.ChooseLayoutButton.Click += (_, _) =>
        {
            if (view.Candidate is not { } image) return;
            var menu = new ContextMenu
            {
                Style = (Style)FindResource("BuildMenu"), PlacementTarget = view.ChooseLayoutButton,
                Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom
            };
            foreach (var choice in BuildLayout.All)
            {
                var option = new MenuItem { Header = choice.Title, Style = (Style)FindResource("BuildMenuEntry") };
                option.Click += async (_, _) =>
                {
                    Target(id);
                    await RecognizeAsync(row, view, image, choice.Kind);
                };
                menu.Items.Add(option);
            }
            menu.IsOpen = true;
        };
        SheetsPanel.Children.Add(view);
        ShowSheet(view, sheet);
        return view;
    }

    private void ToggleViewMode_Click(object sender, RoutedEventArgs e)
    {
        _stackViewMode = !_stackViewMode;
        if (_active?.Content is SavedBuild build)
            RefreshBuildChrome(build);
    }

    private void RefreshBuildChrome(SavedBuild build)
    {
        var sheets = build.Sheets.ToList();
        if (sheets.Count == 0) return;
        if (_selectedSheetId == null || sheets.All(s => s.Id != _selectedSheetId))
            _selectedSheetId = sheets[0].Id;

        if (sheets.Count <= 1) _stackViewMode = false;

        SourceTagBadge.Visibility = !string.IsNullOrWhiteSpace(build.SourceTag) ? Visibility.Visible : Visibility.Collapsed;
        SourceTagText.Text = build.SourceTag;

        ViewModeBtn.Visibility = sheets.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        ViewModeBtn.Content = _stackViewMode ? "角色标签页" : "平铺一览";

        BuildMetaSummary.Text = "包含部位：" + string.Join("  ·  ", sheets.Select(s => $"{s.EffectiveRole}（{s.EffectiveTitle}）"));

        // 统计每组与整套的缺卡数
        var ownedSlugs = _inventory?.HasUpgradeInventory == true
            ? _inventory.ModsAndArcanes.Where(r => r.Count > 0).Select(r => r.Slug).ToHashSet(StringComparer.OrdinalIgnoreCase)
            : null;
        int totalMissing = 0;
        var missingBySheet = new Dictionary<Guid, int>();
        foreach (var s in sheets)
        {
            int m = CountMissingInSheet(s, ownedSlugs);
            missingBySheet[s.Id] = m;
            totalMissing += m;
        }

        MissingSummaryBadge.Visibility = totalMissing > 0 ? Visibility.Visible : Visibility.Collapsed;
        MissingSummaryText.Text = totalMissing > 0 ? $"库存缺 {totalMissing} 张" : "";

        // 角色胶囊 Tab 栏
        RoleTabsSection.Visibility = _stackViewMode ? Visibility.Collapsed : Visibility.Visible;
        StackAddRoleBtn.Visibility = _stackViewMode ? Visibility.Visible : Visibility.Collapsed;

        if (!_stackViewMode)
        {
            RoleTabsPanel.Children.Clear();
            foreach (var sheet in sheets)
                RoleTabsPanel.Children.Add(BuildRoleTabButton(sheet, sheet.Id == _selectedSheetId, missingBySheet.GetValueOrDefault(sheet.Id)));

            var addBtn = new Button
            {
                Content = "＋ 添加装备部位",
                Style = (Style)FindResource("ActionBtn"),
                Padding = new Thickness(10, 5, 10, 5),
                Margin = new Thickness(0, 0, 6, 6),
                ToolTip = "向当前配装追加一个装备部位（战甲 / 显赫 / 武器 / 宠物等）"
            };
            addBtn.SetResourceReference(ForegroundProperty, "AccentPrimary");
            addBtn.Click += AddRoleSheet_Click;
            RoleTabsPanel.Children.Add(addBtn);
        }

        // 按视图模式控制各装备卡片可见性与间距
        int visibleIdx = 0;
        foreach (BuildSheetView view in SheetsPanel.Children)
        {
            bool show = _stackViewMode || view.SheetId == _selectedSheetId;
            view.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            view.Margin = new Thickness(0, (_stackViewMode && visibleIdx > 0) ? 10 : 0, 0, 0);
            if (show) visibleIdx++;
        }
    }

    private Button BuildRoleTabButton(BuildSheet sheet, bool selected, int missingCount)
    {
        var panel = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

        var (bgKey, borderKey, fgKey) = BuildSheetView.RoleBrushKeys(sheet.EffectiveRole);
        var roleBadge = new Border
        {
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(5, 1, 5, 1),
            Margin = new Thickness(0, 0, 6, 0),
            BorderThickness = new Thickness(1),
            Child = new TextBlock
            {
                Text = sheet.EffectiveRole,
                FontWeight = FontWeights.Bold
            }
        };
        roleBadge.SetResourceReference(Border.BackgroundProperty, bgKey);
        roleBadge.SetResourceReference(Border.BorderBrushProperty, borderKey);
        ((TextBlock)roleBadge.Child).SetResourceReference(TextBlock.ForegroundProperty, fgKey);
        ((TextBlock)roleBadge.Child).SetResourceReference(TextBlock.FontSizeProperty, UiScaleManager.FontSizeMicroKey);
        panel.Children.Add(roleBadge);

        var titleTxt = new TextBlock
        {
            Text = sheet.EffectiveTitle,
            FontWeight = selected ? FontWeights.Bold : FontWeights.SemiBold,
            MaxWidth = 148,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        };
        titleTxt.SetResourceReference(TextBlock.ForegroundProperty, selected ? "TextPrimary" : "TextSecondary");
        titleTxt.SetResourceReference(TextBlock.FontSizeProperty, UiScaleManager.FontSizeMetaKey);
        panel.Children.Add(titleTxt);

        void AddMicroTag(string text, string bg, string fg)
        {
            var tag = new Border
            {
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(4, 0, 4, 0),
                Margin = new Thickness(5, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = text, FontWeight = FontWeights.SemiBold }
            };
            tag.SetResourceReference(Border.BackgroundProperty, bg);
            ((TextBlock)tag.Child).SetResourceReference(TextBlock.ForegroundProperty, fg);
            ((TextBlock)tag.Child).SetResourceReference(TextBlock.FontSizeProperty, UiScaleManager.FontSizeMicroKey);
            panel.Children.Add(tag);
        }

        if (!string.IsNullOrWhiteSpace(sheet.Riven))
            AddMicroTag("紫", "AccentPurpleSoft", "AccentPurple");
        if (sheet.ArchonShards is { Length: > 0 } shards)
            AddMicroTag($"石×{shards.Length}", "AccentGoldSoft", "AccentGold");
        if (!string.IsNullOrWhiteSpace(sheet.IncarnonTree))
            AddMicroTag("灵", "AccentSoft", "AccentCyan");
        if (missingCount > 0)
            AddMicroTag($"缺{missingCount}", "AccentRedSoft", "AccentRed");

        var btn = new Button
        {
            Content = panel,
            Cursor = System.Windows.Input.Cursors.Hand,
            Margin = new Thickness(0, 0, 6, 6),
            Padding = new Thickness(8, 5, 9, 5)
        };

        var borderFactory = new FrameworkElementFactory(typeof(Border));
        borderFactory.Name = "TabBg";
        borderFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
        borderFactory.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        borderFactory.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Button.PaddingProperty));
        borderFactory.SetResourceReference(Border.BackgroundProperty, selected ? "AccentSoft" : "BgSubtle");
        borderFactory.SetResourceReference(Border.BorderBrushProperty, selected ? "AccentPrimary" : "BorderSubtle");
        var cpFactory = new FrameworkElementFactory(typeof(ContentPresenter));
        cpFactory.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
        borderFactory.AppendChild(cpFactory);
        var template = new ControlTemplate(typeof(Button)) { VisualTree = borderFactory };
        var hoverTrigger = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hoverTrigger.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("AccentPrimary"), "TabBg"));
        template.Triggers.Add(hoverTrigger);
        btn.Template = template;

        Guid targetId = sheet.Id;
        btn.Click += (_, _) =>
        {
            if (_selectedSheetId == targetId) return;
            _selectedSheetId = targetId;
            if (_active?.Content is SavedBuild current)
                RefreshBuildChrome(current);
            if (ViewFor(targetId) is { Paste.Visibility: Visibility.Visible })
                Target(targetId);
        };
        return btn;
    }

    private int CountMissingInSheet(BuildSheet sheet, HashSet<string>? ownedSlugs)
    {
        if (_inventory?.HasUpgradeInventory != true || sheet.Slots == null) return 0;
        int missing = 0;
        foreach (var slot in sheet.Slots)
        {
            if (IsSlotMissingFromInventory(slot, ownedSlugs))
                missing++;
        }
        return missing;
    }

    internal static bool CheckCardStock(
        LocalInventoryService? inventory,
        ILookup<(string Name, bool Arcane), MarketItemEntry>? stockByName,
        HashSet<string>? ownedSlugs,
        string modName,
        bool isArcane,
        bool isRiven,
        bool review,
        out MarketItemEntry? stockItem,
        out bool owned)
    {
        stockItem = null;
        owned = false;
        if (inventory?.HasUpgradeInventory != true || isRiven || review || string.IsNullOrWhiteSpace(modName))
            return false;

        string key = BuildModCatalog.Key(modName);
        List<MarketItemEntry>? marketMatches = null;
        if (stockByName != null && key.Length > 0)
        {
            var list = stockByName[(key, isArcane)].ToList();
            if (list.Count > 0)
            {
                marketMatches = list;
                stockItem = list.FirstOrDefault(item => !string.IsNullOrWhiteSpace(item.Slug)) ?? list[0];
            }
        }

        // 优先用完整 UniqueName 集合识别（覆盖暗影套/牺牲套/登录 Prime 卡等不可交易 MOD）
        var catalogMod = BuildModCatalog.Find(modName);
        if (inventory.HasFullUpgradeUniqueNames && catalogMod is { UniqueName.Length: > 0 })
        {
            bool ownedByUnique = inventory.OwnsUpgradeByUniqueName(catalogMod.UniqueName);
            bool ownedBySlug = marketMatches != null && ownedSlugs != null &&
                marketMatches.Any(item => ownedSlugs.Contains(item.Slug));
            owned = ownedByUnique || ownedBySlug;
            return true;
        }

        // 兼容旧版尚未重读全量 UniqueName 时的市场词典兜底
        if (marketMatches != null && ownedSlugs != null && marketMatches.Any(m => m.GameRef.Length > 0))
        {
            owned = marketMatches.Any(item => ownedSlugs.Contains(item.Slug));
            return true;
        }

        return false;
    }

    private bool IsSlotMissingFromInventory(BuildSlot slot, HashSet<string>? ownedSlugs) =>
        CheckCardStock(_inventory, _stockByName, ownedSlugs, slot.Name, slot.IsArcane, slot.IsRivenCard, slot.Review, out _, out bool owned)
        && !owned;

    private void View_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (!IsVisible)
        {
            if (_loaded && !_changing) SaveEdits();
            return;
        }
        if (_loaded) { RefreshStock(); return; }
        try
        {
            var entries = _library.Load(out var unreadable);
            foreach (var entry in entries) BuildList.Items.Add(Row(entry));
            _loaded = true;
            if (BuildList.Items.Count > 0) BuildList.SelectedIndex = 0;
            if (unreadable > 0) Status.Text = $"有 {unreadable} 套配装文件无法读取。";
        }
        catch (Exception ex) when (IsStorageError(ex)) { Status.Text = $"读取配装失败：{ex.Message}"; }
    }

    private ListBoxItem Row(SavedBuild build)
    {
        var row = new ListBoxItem { Content = build, ContentTemplate = (DataTemplate)FindResource("BuildRow") };
        var menu = new ContextMenu { Style = (Style)FindResource("BuildMenu") };
        var style = (Style)FindResource("BuildMenuEntry");
        var publish = new MenuItem { Header = "投稿到配装广场", Style = style };
        var copy = new MenuItem { Header = "复制配卡", Style = style };
        var remove = new MenuItem { Header = "删除配卡", Style = style };
        remove.SetResourceReference(ForegroundProperty, "AccentRed");
        row.PreviewMouseRightButtonDown += (_, _) => BuildList.SelectedItem = row;
        publish.Click += async (_, _) =>
        {
            if (!SaveEdits() || row.Content is not SavedBuild current) return;
            await OpenPublishToPlazaAsync(current);
        };
        copy.Click += (_, _) =>
        {
            if (!SaveEdits() || row.Content is not SavedBuild current) return;
            if (current.Sheets.Any(s => _reading.Contains(s.Id))) { Status.Text = "请等识别完成后再复制。"; return; }
            try { SelectNew(_library.Duplicate(current)); }
            catch (Exception ex) when (IsStorageError(ex)) { Status.Text = $"复制失败：{ex.Message}"; }
        };
        remove.Click += (_, e) => { if (_active == row) Delete_Click(row, e); };
        menu.Items.Add(publish);
        menu.Items.Add(copy);
        menu.Items.Add(remove);
        row.ContextMenu = menu;
        return row;
    }

    private async void PublishBuild_Click(object sender, RoutedEventArgs e)
    {
        if (!SaveEdits() || _active is not { Content: SavedBuild current }) return;
        await OpenPublishToPlazaAsync(current);
    }

    private async void SyncGameBuilds_Click(object sender, RoutedEventArgs e)
    {
        if (!SaveEdits()) return;
        var dialog = new BuildArsenalSyncWindow(_inventory, _market) { Owner = Window.GetWindow(this) };
        if (await dialog.ShowSecondary() && dialog.ImportedBuild is { } synced)
        {
            try
            {
                var saved = _library.Import(synced);
                SelectNew(saved);
                Status.Text = $"已从游戏军械库无损导入「{saved.DisplayName}」（共 {dialog.ImportedSheetCount} 件装备）。";
            }
            catch (Exception ex) when (IsStorageError(ex))
            {
                Status.Text = $"从游戏同步导入失败：{ex.Message}";
            }
        }
    }

    private static bool IsStorageError(Exception ex) => ex is IOException or UnauthorizedAccessException or
        ExternalException or FormatException or NotSupportedException or JsonException or InvalidDataException or ArgumentException;

    private void Paste_Click(object sender, RoutedEventArgs e) => ReadClipboard(fromKeyboard: false);

    public void HandlePasteKey(System.Windows.Input.KeyEventArgs e) => e.Handled = ReadClipboard(fromKeyboard: true);

    private bool ReadClipboard(bool fromKeyboard)
    {
        try
        {
            var data = Clipboard.GetDataObject();
            bool textEditor = fromKeyboard && Keyboard.FocusedElement is System.Windows.Controls.TextBox;
            if (textEditor && _pasteTarget == null && data?.GetDataPresent(System.Windows.DataFormats.UnicodeText) == true) return false;
            if (data != null && PasteImage(data)) return true;
            if (textEditor) return false;
            if (_pasteTarget is Guid id && ViewFor(id) is { } target && !_reading.Contains(id))
                _ = target.ShowFailureAsync("剪贴板中没有图片，请截图后重试", () => _pasteTarget == id);
            else Status.Text = "剪贴板里没有可保存的图片。";
        }
        catch (Exception ex) when (IsStorageError(ex)) { Status.Text = $"粘贴失败：{ex.Message}"; }
        return true;
    }

    internal bool PasteImage(IDataObject data)
    {
        var image = ClipboardImage.Read(data);
        if (image == null) return false;
        if (!SaveEdits()) return true;
        if (_active is { } row && _pasteTarget is Guid target && ViewFor(target) is { } view)
        {
            if (!_reading.Contains(target)) _ = RecognizeAsync(row, view, image);
        }
        else
        {
            var entry = _library.Add(image);
            SelectNew(entry);
            if (_active is { } added && ViewFor(entry.Id) is { } first)
                _ = RecognizeAsync(added, first, first.Preview.Source as BitmapSource ?? image);
        }
        return true;
    }

    private void BuildList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_changing || BuildList.SelectedItem is not ListBoxItem { Content: SavedBuild build } row) return;
        _changing = true;
        try
        {
            if (!SaveEdits()) { BuildList.SelectedItem = _active; return; }
            _active = row;
            _pasteTarget = null;
            _selectedSheetId = build.Id;
            _stackViewMode = false;
            Status.Text = "";
            SheetsPanel.Children.Clear();
            Editor.ScrollToTop();
            foreach (var sheet in build.Sheets) CreateSheet(row, sheet);
            NameBox.Text = build.Name;
            NotesBox.Text = build.Notes;
            EmptyView.Visibility = Visibility.Collapsed;
            Editor.Visibility = Visibility.Visible;
            NameBox.Tag = build.DisplayName;
            ShowSlots(build);
            RefreshBuildChrome(build);
            var empty = SheetsPanel.Children.OfType<BuildSheetView>().FirstOrDefault(v => v.SheetId == _selectedSheetId && v.Paste.Visibility == Visibility.Visible)
                ?? SheetsPanel.Children.OfType<BuildSheetView>().LastOrDefault(v => v.Paste.Visibility == Visibility.Visible);
            if (empty != null) Target(empty.SheetId);
        }
        catch (Exception ex) when (IsStorageError(ex))
        {
            BuildList.SelectedItem = _active;
            Status.Text = $"无法打开配装：{ex.Message}";
        }
        finally { _changing = false; }
    }

    private void InsertSorted(ListBoxItem row)
    {
        var build = (SavedBuild)row.Content;
        int index = 0;
        foreach (ListBoxItem other in BuildList.Items)
        {
            var item = (SavedBuild)other.Content;
            if (!item.Pinned && build.Created >= item.Created) break;
            index++;
        }
        BuildList.Items.Insert(index, row);
    }

    private void Title_Focused(object sender, KeyboardFocusChangedEventArgs e)
    {
        _titleWindow = Window.GetWindow(this);
        if (_titleWindow != null) _titleWindow.PreviewMouseDown += Title_OutsideClick;
    }

    private void Title_OutsideClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not Visual source || (source != NameBox && !NameBox.IsAncestorOf(source)))
            Focus();
    }

    private void Title_Blur(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (_titleWindow != null) _titleWindow.PreviewMouseDown -= Title_OutsideClick;
        _titleWindow = null;
        if (!_changing) SaveEdits();
    }

    private void Title_Key(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        if (SaveEdits()) Focus();
    }

    private void ShowSlots(SavedBuild build)
    {
        foreach (var sheet in build.Sheets)
            if (ViewFor(sheet.Id) is { } view) ShowSheet(view, sheet);
    }

    private void ShowSheet(BuildSheetView view, BuildSheet build)
    {
        if (_active is not { Content: SavedBuild activeBuild }) return;
        int totalSheets = 1 + (activeBuild.AdditionalSheets?.Length ?? 0);
        bool hasImage = view.Preview.Source != null;
        bool reading = _reading.Contains(build.Id);

        view.Remove.Visibility = totalSheets > 1 ? Visibility.Visible : Visibility.Collapsed;
        view.Remove.IsEnabled = !reading;

        bool filled = HasCards(build);
        view.Change.Visibility = filled ? Visibility.Visible : Visibility.Collapsed;
        view.Change.IsEnabled = !reading;
        view.Change.Content = view.Changing ? "取消变更" : "变更配卡";
        view.Paste.Visibility = !filled || view.Changing || reading ? Visibility.Visible : Visibility.Collapsed;
        view.RefreshPaste(_pasteTarget == build.Id, reading);
        view.ChooseLayoutButton.Visibility = view.ChooseLayout && !reading ? Visibility.Visible : Visibility.Collapsed;

        var layout = BuildLayout.Find(build.Layout);
        view.BindSheetHeaderAndContext(build, layout, hasImage);

        var owned = _inventory?.ModsAndArcanes.Where(r => r.Count > 0)
            .Select(r => r.Slug).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var slots = BuildSlot.Complete(build.Slots).Select(slot => slot with
        {
            MissingFromInventory = IsSlotMissingFromInventory(slot, owned)
        }).ToArray();

        view.SlotGrid.Tag = layout?.Columns ?? 4;
        view.SlotGrid.ItemsSource = layout == null ? slots.Take(8).ToArray() :
            layout.MainSlots.Select(spot => slots[spot.Position]).ToArray();

        var extraItems = layout == null ? slots.Skip(8).Take(4).ToList() :
            layout.Extras.Select(spot => slots[spot.Position] with { LayoutLabel = spot.Label }).ToList();
        if (layout != null && slots[11].Name.Length > 0 && extraItems.All(s => s.Position != 11))
            extraItems.Add(slots[11] with { LayoutLabel = "赋能 2" });
        view.ExtraSlots.ItemsSource = extraItems;
        view.ExtraSlotsBorder.Visibility = extraItems.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private MarketItemEntry? FindStockItem(BuildSlot slot)
    {
        if (_stockByName == null || slot.Review || string.IsNullOrWhiteSpace(slot.Name)) return null;
        var items = _stockByName[(BuildModCatalog.Key(slot.Name), slot.IsArcane)];
        using var match = items.GetEnumerator();
        if (!match.MoveNext()) return null;
        var item = match.Current;
        return match.MoveNext() ? null : item;
    }

    private async Task ShowBuildOverlayAsync(ListBoxItem row, Guid id)
    {
        if (GetSheet(row, id) is not { } build) return;
        if (build.Slots == null || !build.Slots.Any(slot => !string.IsNullOrWhiteSpace(slot.Name)))
        {
            Status.Text = "请先识别或填写至少一个卡槽。";
            return;
        }

        CloseOverlay();
        int request = _overlayRequestVersion;
        _overlayBuildId = build.Id;
        try
        {
            var layout = BuildLayout.Find(build.Layout);
            if (layout == null && File.Exists(_library.ImagePath(((SavedBuild)row.Content).Id, id)))
            {
                Status.Text = "正在识别浮层布局…";
                string path = _library.ImagePath(((SavedBuild)row.Content).Id, id);
                try { layout = BuildLayout.Find(await Task.Run(() => BuildLayoutReader.DetectSavedLayout(path))); }
                catch (Exception ex) when (IsStorageError(ex) || ex is InvalidOperationException) { }

                if (request != _overlayRequestVersion || _active != row) return;
            }

            if (GetSheet(row, id) is not { } current) return;
            var slots = BuildSlot.Complete(current.Slots);
            var filled = slots.Where(slot => !string.IsNullOrWhiteSpace(slot.Name)).Select(slot => slot.Position).ToHashSet();
            layout = BuildLayout.Find(current.Layout) ?? layout ?? BuildLayout.Find(BuildLayoutReader.InferLayout(string.IsNullOrWhiteSpace(current.Title) && current.Id == ((SavedBuild)row.Content).Id ? ((SavedBuild)row.Content).Name : current.Title, slots));
            bool automaticFallback = layout == null;
            layout ??= BuildLayout.All.OrderByDescending(candidate => candidate.Slots.Count(slot => filled.Contains(slot.Position)))
                .ThenBy(candidate => candidate.Kind != BuildLayoutKind.Weapon).First();

            if (!layout.Slots.Any(slot => filled.Contains(slot.Position)))
            {
                Status.Text = "这个布局的槽位还没有填写。";
                return;
            }

            _overlay = new BuildGameOverlay(slots, layout);
            Status.Text = automaticFallback
                ? $"未识别布局，先显示{layout.Title}浮层。"
                : $"返回游戏升级页面查看{layout.Title}配装浮层。";
        }
        finally
        {
            if (request == _overlayRequestVersion && _overlay == null) _overlayBuildId = null;
        }
    }

    private bool UpdateRow(ListBoxItem row, SavedBuild updated)
    {
        try { _library.SaveDetails(updated); row.Content = updated; return true; }
        catch (Exception ex) when (IsStorageError(ex)) { Status.Text = $"配装保存失败：{ex.Message}"; return false; }
    }

    private List<Guid> FavoriteIds() => BuildList.Items.Cast<ListBoxItem>().Select(row => (SavedBuild)row.Content)
        .Where(b => b.Pinned).Select(b => b.Id).ToList();

    private void Favorite_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not DependencyObject button ||
            ItemsControl.ContainerFromElement(BuildList, button) is not ListBoxItem { Content: SavedBuild build } row) return;
        var order = FavoriteIds();
        if (!order.Remove(build.Id)) order.Add(build.Id);
        ApplyFavoriteOrder(row, order);
        e.Handled = true;
    }

    private void ApplyFavoriteOrder(ListBoxItem row, List<Guid> order)
    {
        try { _library.SaveFavorites(order); }
        catch (Exception ex) when (IsStorageError(ex)) { Status.Text = $"收藏顺序保存失败：{ex.Message}"; return; }
        var build = (SavedBuild)row.Content;
        int index = order.IndexOf(build.Id);
        var selected = BuildList.SelectedItem;
        _changing = true;
        try
        {
            row.Content = build with { Pinned = index >= 0 };
            BuildList.Items.Remove(row);
            if (index < 0) InsertSorted(row);
            else BuildList.Items.Insert(index, row);
            BuildList.SelectedItem = selected;
            BuildList.ScrollIntoView(row);
        }
        finally { _changing = false; }
    }

    private ListBoxItem? FavoriteAt(object source) => source is DependencyObject element &&
        ItemsControl.ContainerFromElement(BuildList, element) is ListBoxItem { Content: SavedBuild { Pinned: true } } row ? row : null;

    private void List_Press(object sender, MouseButtonEventArgs e)
    {
        _pressed = FavoriteAt(e.OriginalSource);
        if (_pressed == null) return;
        _pressPoint = e.GetPosition(BuildList);
        _pressedAt = Environment.TickCount64;
    }

    private void List_Release(object sender, MouseButtonEventArgs e) => _pressed = null;

    private void List_Move(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed) _pressed = null;
        if (_pressed == null) return;
        var distance = e.GetPosition(BuildList) - _pressPoint;
        if (Math.Abs(distance.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(distance.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        var row = _pressed;
        _pressed = null;
        if (Environment.TickCount64 - _pressedAt < 350) return;
        _dragRow = row;
        if (Mouse.Captured != null) Mouse.Capture(null);
        e.Handled = true;
        try { System.Windows.DragDrop.DoDragDrop(row, new System.Windows.DataObject("WfToolbox.Favorite", ((SavedBuild)row.Content).Id.ToString()), System.Windows.DragDropEffects.Move); }
        finally { _dragRow = null; MarkDrop(null, false); }
    }

    private void MarkDrop(ListBoxItem? target, bool below)
    {
        if (_dropMarker != target && _dropMarker != null) _dropMarker.Tag = null;
        _dropMarker = target;
        if (target != null) target.Tag = below ? "Below" : "Above";
    }

    private void List_DragOver(object sender, System.Windows.DragEventArgs e)
    {
        if (_dragRow == null) return;
        var target = FavoriteAt(e.OriginalSource);
        bool valid = target != null && target != _dragRow;
        MarkDrop(valid ? target : null, valid && e.GetPosition(target).Y >= target!.ActualHeight / 2);
        e.Effects = valid ? System.Windows.DragDropEffects.Move : System.Windows.DragDropEffects.None;
        e.Handled = true;
        if (target == null) return;
        double y = e.GetPosition(BuildList).Y;
        int offset = y < 16 ? -1 : y > BuildList.ActualHeight - 16 ? 1 : 0;
        int next = BuildList.Items.IndexOf(target) + offset;
        if (offset != 0 && next >= 0 && next < BuildList.Items.Count) BuildList.ScrollIntoView(BuildList.Items[next]);
    }

    private void List_Drop(object sender, System.Windows.DragEventArgs e)
    {
        if (_dragRow is not { Content: SavedBuild from } row || FavoriteAt(e.OriginalSource) is not { Content: SavedBuild to } target || target == row) return;
        var order = FavoriteIds();
        order.Remove(from.Id);
        int index = order.IndexOf(to.Id);
        if (e.GetPosition(target).Y >= target.ActualHeight / 2) index++;
        order.Insert(index, from.Id);
        ApplyFavoriteOrder(row, order);
        e.Effects = System.Windows.DragDropEffects.Move;
        e.Handled = true;
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (_active is not { Content: SavedBuild build } row) return;
        var dialog = new DeleteBuildWindow(build.DisplayName) { Owner = Window.GetWindow(this) };
        if (!await dialog.ShowSecondary() || _active != row) return;
        try { _library.Delete(build.Id); }
        catch (Exception ex) when (IsStorageError(ex)) { Status.Text = $"删除失败：{ex.Message}"; return; }
        if (build.Sheets.Any(s => s.Id == _overlayBuildId)) CloseOverlay();
        int index = BuildList.SelectedIndex;
        _active = null;
        BuildList.Items.Remove(row);
        if (BuildList.Items.Count > 0) BuildList.SelectedIndex = Math.Min(index, BuildList.Items.Count - 1);
        else
        {
            Editor.Visibility = Visibility.Collapsed; EmptyView.Visibility = Visibility.Visible;
        }
        Status.Text = "配装已永久删除。";
    }

    private async void Slot_Click(object sender, RoutedEventArgs e)
    {
        if (_active is not { Content: SavedBuild } row ||
            sender is not FrameworkElement { DataContext: BuildSlot slot }) return;
        var source = (DependencyObject)sender;
        while (source != null && source is not BuildSheetView) source = VisualTreeHelper.GetParent(source);
        if (source is not BuildSheetView view) return;
        Guid id = view.SheetId;
        bool edit = !_reading.Contains(id);
        var stockItem = slot.MissingFromInventory ? FindStockItem(slot) : null;
        var missingInfo = slot.MissingFromInventory
            ? ResolveMissingCardInfo(_dropCodex, slot.Name, slot.IsArcane, stockItem)
            : (Sources: new List<DropSourceRecord>(), Goal: new FarmingGoal(slot.Name, "", slot.IsArcane ? "赋能" : "MOD"));

        var dialog = new BuildSlotWindow(
            slot,
            edit,
            missingSources: missingInfo.Sources,
            canPurchase: stockItem != null && _openMarket != null,
            canAddGoal: _addToPlanner != null)
        {
            Owner = Window.GetWindow(this)
        };
        bool saved = await dialog.ShowSecondary();
        if (dialog.OpenAddGoal)
        {
            _addToPlanner?.Invoke(missingInfo.Goal, Window.GetWindow(this));
            return;
        }
        if (dialog.OpenPurchase && stockItem != null) { _openMarket?.Invoke(stockItem); return; }
        if (!saved || !edit || !SaveEdits()) return;
        if (_active != row || _reading.Contains(id) || GetSheet(row, id) is not { } current) return;
        var slots = BuildSlot.Complete(current.Slots);
        slots[slot.Position] = dialog.Result;
        var updated = current with { Slots = slots };
        if (SaveSheet(row, updated))
        {
            if (_pasteTarget == id && view.Paste.Visibility == Visibility.Collapsed) Target(null);
            Status.Text = "槽位已保存";
        }
    }

    private async Task RecognizeAsync(ListBoxItem row, BuildSheetView view, BitmapSource image, BuildLayoutKind? forced = null)
    {
        Guid id = view.SheetId;
        if (GetSheet(row, id) is not { } sheet || !_reading.Add(id)) return;
        var build = (SavedBuild)row.Content;
        string? staged = null;
        string? error = null;
        bool choose = false;
        view.Paste.ToolTip = null;
        view.Candidate = image;
        view.ChooseLayout = false;
        ShowSheet(view, sheet);
        Status.Text = "";
        try
        {
            var path = _library.ImagePath(build.Id, id);
            bool replacing = image != view.Preview.Source;
            if (replacing) staged = _library.StageImage(build.Id, id, image);
            var result = await Task.Run(() => BuildLayoutReader.ReadAsync(staged ?? path, forced, null));
            if (!BuildList.Items.Contains(row) || GetSheet(row, id) is not { } current) return;
            if (result.Layout == null || result.Slots == null || !result.Slots.Any(s => !string.IsNullOrWhiteSpace(s.Name)))
            {
                choose = result.Layout == null || forced.HasValue;
                error = result.Layout == null ? "识别失败，未匹配到布局，可手动选择或重新粘贴" :
                    result.Status ?? "识别失败，未读出卡槽，请重新粘贴";
                return;
            }

            var slots = BuildSlot.Complete(result.Slots);
            if (!view.Changing && !current.HasReadCardDetails && current.Slots != null)
                foreach (var old in current.Slots.Where(s => s.Position >= 0 && s.Position < slots.Length && s.Name.Length > 0))
                    slots[old.Position] = old.FillMissingDetails(slots[old.Position]);
            string role = string.IsNullOrWhiteSpace(current.Role) ? BuildSheet.InferRole(result.Layout) : current.Role;
            var updated = ((SavedBuild)row.Content).WithSheet(current with
            {
                Slots = slots,
                Layout = result.Layout,
                Role = role,
                HasReadCardDetails = true,
                NeedsLayout = false
            });
            if (staged != null) _library.CommitSheet(updated, id, staged);
            else _library.SaveDetails(updated);
            row.Content = updated;
            if (_overlayBuildId == id) CloseOverlay();
            if (_pasteTarget == id)
                Target(SheetsPanel.Children.OfType<BuildSheetView>()
                    .LastOrDefault(v => v.SheetId != id && v.Paste.Visibility == Visibility.Visible && !_reading.Contains(v.SheetId))?.SheetId);
            if (_active == row && ViewFor(id) is { } target)
            {
                target.Preview.Source = image;
                target.Changing = false;
                target.Candidate = null;
                target.ChooseLayout = false;
                var main = BuildLayout.Find(result.Layout)!.MainSlots.ToArray();
                Status.Text = $"已读出 {main.Count(spot => slots[spot.Position].Name.Length > 0)}/{main.Length} 个普通槽位。标有待核对的卡可点击校正。";
            }
        }
        catch (Exception ex) when (IsStorageError(ex) || ex is InvalidOperationException)
        {
            error = "识别或保存失败，请重新粘贴";
            view.Paste.ToolTip = ex.Message;
        }
        finally
        {
            _reading.Remove(id);
            if (staged != null)
            {
                try { File.Delete(staged); }
                catch (Exception ex) when (IsStorageError(ex)) { Status.Text = $"临时图片清理失败：{ex.Message}"; }
            }
            if (_active == row && GetSheet(row, id) is { } latest && ViewFor(id) is { } active)
            {
                if (error != null)
                {
                    active.Candidate = image;
                    active.ChooseLayout = choose;
                    active.Changing = HasCards(latest);
                    if (_pasteTarget == null) Target(id);
                    _ = active.ShowFailureAsync(error, () => _pasteTarget == id);
                }
                ShowSheet(active, latest);
                RefreshBuildChrome((SavedBuild)row.Content);
            }
        }
    }

    private System.Windows.Threading.DispatcherTimer? _detailsSaveTimer;
    private System.Windows.Threading.DispatcherTimer? _sheetTitleSaveTimer;
    private System.Windows.Threading.DispatcherTimer? _sheetContextSaveTimer;
    private (ListBoxItem Row, Guid SheetId, string Title)? _pendingSheetTitle;
    private (ListBoxItem Row, Guid SheetId, string Helminth, string[]? Shards, string Incarnon, string Riven)? _pendingSheetContext;

    private void ScheduleSheetTitleSave(ListBoxItem row, Guid id, string title)
    {
        _pendingSheetTitle = (row, id, title);
        _sheetTitleSaveTimer ??= CreateDebouncedAction(350, FlushPendingSheetTitle);
        _sheetTitleSaveTimer.Stop();
        _sheetTitleSaveTimer.Start();
    }

    private void FlushPendingSheetTitle()
    {
        _sheetTitleSaveTimer?.Stop();
        if (_pendingSheetTitle is not { } pending) return;
        _pendingSheetTitle = null;
        if (GetSheet(pending.Row, pending.SheetId) is { } current && current.Title != pending.Title)
            SaveSheet(pending.Row, current with { Title = pending.Title });
    }

    private void ScheduleSheetContextSave(ListBoxItem row, Guid id, string helminth, string[]? shards, string incarnon, string riven)
    {
        _pendingSheetContext = (row, id, helminth, shards, incarnon, riven);
        _sheetContextSaveTimer ??= CreateDebouncedAction(350, FlushPendingSheetContext);
        _sheetContextSaveTimer.Stop();
        _sheetContextSaveTimer.Start();
    }

    private void FlushPendingSheetContext()
    {
        _sheetContextSaveTimer?.Stop();
        if (_pendingSheetContext is not { } pending) return;
        _pendingSheetContext = null;
        if (GetSheet(pending.Row, pending.SheetId) is { } current)
        {
            SaveSheet(pending.Row, current with
            {
                Helminth = pending.Helminth,
                ArchonShards = pending.Shards,
                IncarnonTree = pending.Incarnon,
                Riven = pending.Riven
            });
        }
    }

    private static System.Windows.Threading.DispatcherTimer CreateDebouncedAction(int ms, Action action)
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

    private void Details_Changed(object sender, TextChangedEventArgs e)
    {
        if (_changing) return;
        _detailsSaveTimer ??= CreateDebouncedAction(350, () => SaveEdits());
        _detailsSaveTimer.Stop();
        _detailsSaveTimer.Start();
    }

    private bool SaveEdits()
    {
        _detailsSaveTimer?.Stop();
        FlushPendingSheetTitle();
        FlushPendingSheetContext();
        if (_active?.Content is not SavedBuild current) return true;
        var updated = current with { Name = NameBox.Text, Notes = NotesBox.Text };
        if (updated == current) return true;
        try
        {
            _library.SaveDetails(updated);
            _active.Content = updated;
            NameBox.Tag = updated.DisplayName;
            Status.Text = "已保存到本机";
            return true;
        }
        catch (Exception ex) when (IsStorageError(ex))
        {
            Status.Text = $"配装文字保存失败：{ex.Message}";
            return false;
        }
    }

    private void Zoom(BuildSheetView view)
    {
        if (view.Preview.Source is not BitmapSource preview || _active?.Content is not SavedBuild build) return;
        BitmapSource image = preview;
        if (File.Exists(_library.ImagePath(build.Id, view.SheetId)))
        {
            try { image = _library.ReadImage(build.Id, view.SheetId); }
            catch { image = preview; }
        }
        var area = SystemParameters.WorkArea;
        var window = new Window
        {
            Owner = Window.GetWindow(this), Title = build.DisplayName,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = Math.Min(area.Width, image.PixelWidth + 32), Height = Math.Min(area.Height, image.PixelHeight + 60),
            Background = System.Windows.Media.Brushes.Black,
            Content = new ScrollViewer {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = new System.Windows.Controls.Image { Source = image, Width = image.PixelWidth, Height = image.PixelHeight }
            }
        };
        AppDialog.StyleWindow(window);
        _ = window.ShowSecondary();
    }
}

using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using WfToolbox.App.Models;
using WfToolbox.App.Services;
using Clipboard = System.Windows.Clipboard;
using DataFormats = System.Windows.DataFormats;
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
    private ItemVisualService? _visuals;
    private string _activeRecStage = "全部";
    private ILookup<(string Name, bool Arcane), MarketItemEntry>? _stockByName;
    private Action<string>? _openWiki;
    private Action<MarketItemEntry>? _openMarket;
    private BuildGameOverlay? _overlay;
    private Guid? _overlayBuildId;
    private int _overlayRequestVersion;

    internal void InitializeInventory(LocalInventoryService inventory, MarketService market,
        Action<string> openWiki, Action<MarketItemEntry> openMarket, ItemVisualService? visuals = null)
    {
        _inventory = inventory;
        _visuals = visuals;
        _stockByName = market.Items.Where(LocalInventoryService.IsModOrArcane)
            .SelectMany(item => new[] { BuildModCatalog.Key(item.NameZh), BuildModCatalog.Key(item.NameEn) }
                .Where(key => key.Length > 0).Distinct()
                .Select(key => (Key: (key, item.Tags.Contains("arcane_enhancement", StringComparer.OrdinalIgnoreCase)), Item: item)))
            .ToLookup(pair => pair.Key, pair => pair.Item);
        _openWiki = openWiki;
        _openMarket = openMarket;
    }

    internal void RefreshStock()
    {
        if (IsVisible && _active?.Content is SavedBuild build) ShowSlots(build);
        if (IsVisible && RecommendedBuildsPanel.Visibility == Visibility.Visible) RefreshRecommendedBuilds();
    }

    private sealed record RecModSlotVm(
        string NameZh,
        string Prefix,
        string StatusBadge,
        System.Windows.Media.Brush ChipBg,
        System.Windows.Media.Brush ChipBorder,
        System.Windows.Media.Brush TopAccent,
        System.Windows.Media.Brush ChipFg,
        System.Windows.Media.Brush StatusFg);

    private sealed class RecBuildCardVm : System.ComponentModel.INotifyPropertyChanged
    {
        private System.Windows.Media.ImageSource? _equipmentImage;
        public string Title { get; init; } = "";
        public string Stage { get; init; } = "";
        public string Category { get; init; } = "";
        public string Tag { get; init; } = "";
        public string Reason { get; init; } = "";
        public string Acquisition { get; init; } = "";
        public System.Windows.Media.Brush StageBg { get; init; } = System.Windows.Media.Brushes.Transparent;
        public System.Windows.Media.Brush StageBorder { get; init; } = System.Windows.Media.Brushes.Transparent;
        public System.Windows.Media.Brush StageFg { get; init; } = System.Windows.Media.Brushes.White;
        public List<RecModSlotVm> MainSlotChips { get; init; } = [];
        public List<RecModSlotVm> ExtraChips { get; init; } = [];
        public System.Windows.Media.ImageSource? EquipmentImage
        {
            get => _equipmentImage;
            set { _equipmentImage = value; PropertyChanged?.Invoke(this, new(nameof(EquipmentImage))); }
        }
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    }

    private void SwitchBuildTab_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button btn || btn.Tag is not string tab) return;
        bool showRec = tab == "recommended";
        MyBuildsPanel.Visibility = showRec ? Visibility.Collapsed : Visibility.Visible;
        RecommendedBuildsPanel.Visibility = showRec ? Visibility.Visible : Visibility.Collapsed;
        PasteBtn.Visibility = showRec ? Visibility.Collapsed : Visibility.Visible;
        BtnMyBuildsTab.Style = (Style)FindResource(showRec ? "SegPillBtn" : "SegPillActiveBtn");
        BtnRecBuildsTab.Style = (Style)FindResource(showRec ? "SegPillActiveBtn" : "SegPillBtn");
        if (showRec) RefreshRecommendedBuilds();
    }

    private void RecStageFilter_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button btn || btn.Tag is not string stage) return;
        _activeRecStage = stage;
        var activeStyle = (Style)FindResource("SegPillActiveBtn");
        var idleStyle = (Style)FindResource("SegPillBtn");
        RecFilterAll.Style = stage == "全部" ? activeStyle : idleStyle;
        RecFilterStarter.Style = stage == "萌新开荒" ? activeStyle : idleStyle;
        RecFilterStory.Style = stage == "剧情神兵" ? activeStyle : idleStyle;
        RecFilterSteel.Style = stage == "钢铁进阶" ? activeStyle : idleStyle;
        RefreshRecommendedBuilds();
    }

    private void RefreshRecommendedBuilds()
    {
        static System.Windows.Media.SolidColorBrush Brush(byte a, byte r, byte g, byte b)
        {
            var br = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(a, r, g, b));
            br.Freeze();
            return br;
        }

        var ownedBg = Brush(46, 22, 66, 54);
        var ownedBd = Brush(140, 52, 211, 153);
        var ownedTop = Brush(230, 52, 211, 153);
        var ownedFg = Brush(255, 226, 248, 238);

        var missBg = Brush(54, 78, 28, 38);
        var missBd = Brush(155, 251, 113, 133);
        var missTop = Brush(230, 251, 113, 133);
        var missFg = Brush(255, 254, 215, 220);

        var slotBg = Brush(255, 21, 31, 46);
        var slotBd = Brush(255, 44, 62, 88);
        var slotTop = Brush(220, 229, 184, 92);
        var slotFg = Brush(255, 238, 243, 248);

        var extraBg = Brush(40, 192, 132, 252);
        var extraBd = Brush(120, 192, 132, 252);
        var extraFg = Brush(255, 233, 213, 255);

        bool hasStock = _inventory?.HasUpgradeInventory == true && _stockByName != null;
        var ownedSlugs = hasStock
            ? new HashSet<string>(_inventory!.ModsAndArcanes.Where(u => u.Count > 0).Select(u => u.Slug), StringComparer.OrdinalIgnoreCase)
            : null;

        RecModSlotVm MakeSlot(string modName, bool isArcane, string prefixOverride = "")
        {
            if (ownedSlugs == null)
                return isArcane || prefixOverride.Length > 0
                    ? new RecModSlotVm(modName, prefixOverride.Length > 0 ? prefixOverride : "◈", "", extraBg, extraBd, slotTop, extraFg, extraFg)
                    : new RecModSlotVm(modName, "", "", slotBg, slotBd, slotTop, slotFg, slotFg);

            var key = BuildModCatalog.Key(modName);
            bool owned = _stockByName![(key, isArcane)].Any(item => ownedSlugs.Contains(item.Slug));
            return owned
                ? new RecModSlotVm(modName, prefixOverride.Length > 0 ? prefixOverride : "✓", "✓ 已拥有", ownedBg, ownedBd, ownedTop, ownedFg, ownedTop)
                : new RecModSlotVm(modName, prefixOverride.Length > 0 ? prefixOverride : "✕", "✕ 缺失", missBg, missBd, missTop, missFg, missTop);
        }

        var filtered = _activeRecStage == "全部"
            ? RecommendedBuildCatalog.All
            : RecommendedBuildCatalog.All.Where(b => b.Stage == _activeRecStage);

        var cards = new List<RecBuildCardVm>();
        foreach (var t in filtered)
        {
            var (stBg, stBd, stFg) = t.Stage switch
            {
                "萌新开荒" => (Brush(44, 52, 211, 153), Brush(130, 52, 211, 153), Brush(255, 110, 231, 183)),
                "剧情神兵" => (Brush(44, 229, 184, 92), Brush(140, 229, 184, 92), Brush(255, 244, 207, 118)),
                _ => (Brush(44, 192, 132, 252), Brush(130, 192, 132, 252), Brush(255, 216, 180, 254))
            };

            var extras = new List<RecModSlotVm>();
            if (!string.IsNullOrWhiteSpace(t.AuraOrStance))
                extras.Add(MakeSlot(t.AuraOrStance, false, t.Category == "战甲" ? "光环" : "架势"));
            foreach (var arc in t.Arcanes)
                extras.Add(MakeSlot(arc, true, "赋能"));

            var card = new RecBuildCardVm
            {
                Title = t.Title,
                Stage = t.Stage,
                Category = t.Category,
                Tag = t.Tag,
                Reason = t.Reason,
                Acquisition = t.Acquisition,
                StageBg = stBg,
                StageBorder = stBd,
                StageFg = stFg,
                MainSlotChips = t.MainMods.Select(m => MakeSlot(m, false)).ToList(),
                ExtraChips = extras
            };
            if (_visuals != null)
                card.EquipmentImage = _visuals.GetImmediateOrCachedImage(null, t.EquipmentEn, img => card.EquipmentImage = img);
            cards.Add(card);
        }

        RecommendedBuildsList.ItemsSource = cards;
    }

    private void RecModChip_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button { Tag: string modName } && !string.IsNullOrWhiteSpace(modName))
            _openWiki?.Invoke(modName);
    }

    internal void CloseOverlay()
    {
        _overlayRequestVersion++;
        _overlayBuildId = null;
        _overlay?.Dispose();
        _overlay = null;
    }

    private Guid? _pasteTarget;

    public BuildLibraryView() => InitializeComponent();

    private BuildSheetView? ViewFor(Guid id) =>
        SheetsPanel.Children.OfType<BuildSheetView>().FirstOrDefault(v => v.SheetId == id);

    private static BuildSheet? GetSheet(ListBoxItem row, Guid id) =>
        ((SavedBuild)row.Content).Sheets.FirstOrDefault(s => s.Id == id);

    private bool SaveSheet(ListBoxItem row, BuildSheet sheet)
    {
        if (!BuildList.Items.Contains(row) || GetSheet(row, sheet.Id) == null) return false;
        if (!UpdateRow(row, ((SavedBuild)row.Content).WithSheet(sheet))) return false;
        if (_active == row && ViewFor(sheet.Id) is { } view) ShowSheet(view, sheet);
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

    private void AppendSheet()
    {
        if (_active is not { Content: SavedBuild build } row || !SaveEdits()) return;
        build = (SavedBuild)row.Content;
        var sheet = new BuildSheet(Guid.NewGuid());
        var updated = build with { AdditionalSheets = [.. build.AdditionalSheets ?? [], sheet] };
        if (!UpdateRow(row, updated)) return;
        var view = CreateSheet(row, sheet);
        ShowSlots(updated);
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
        if (row.Content is not SavedBuild build || id == build.Id || _reading.Contains(id)) return;
        if (ViewFor(id) is not { } removing) return;
        var dialog = new DeleteBuildWindow($"配卡 {SheetsPanel.Children.IndexOf(removing) + 1}", true) { Owner = Window.GetWindow(this) };
        if (!await dialog.ShowSecondary() || _active != row || _reading.Contains(id)) return;
        build = (SavedBuild)row.Content;
        var updated = build with { AdditionalSheets = build.AdditionalSheets?.Where(s => s.Id != id).ToArray() };
        if (!UpdateRow(row, updated)) return;
        if (_overlayBuildId == id) CloseOverlay();
        if (ViewFor(id) is { } removed) SheetsPanel.Children.Remove(removed);
        ShowSlots(updated);
        if (_pasteTarget == id)
        {
            _pasteTarget = null;
            var empty = SheetsPanel.Children.OfType<BuildSheetView>().LastOrDefault(v => v.Paste.Visibility == Visibility.Visible);
            if (empty != null) Target(empty.SheetId);
        }
        Status.Text = "已移除此组配卡。";
        try { File.Delete(_library.ImagePath(build.Id, id)); }
        catch (Exception ex) when (IsStorageError(ex)) { Status.Text = $"配卡已移除，原图清理失败：{ex.Message}"; }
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
            if (_active == row && GetSheet(row, id) is { } current)
                SaveSheet(row, current with { Title = view.SheetName.Text });
        };
        view.PreviewMouseDown += (_, _) => { if (view.Paste.Visibility == Visibility.Visible) Target(id); };
        view.Append.Click += (_, _) => AppendSheet();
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
            try { view.Preview.Source = _library.ReadImage(build.Id, id); }
            catch (Exception ex) when (IsStorageError(ex)) { Status.Text = $"原图无法读取：{ex.Message}"; }
        }
        view.ChooseLayoutButton.Click += (_, _) =>
        {
            if (view.Candidate is not { } image) return;
            var menu = new System.Windows.Controls.ContextMenu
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

    private void View_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (!IsVisible) return;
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
        var menu = new System.Windows.Controls.ContextMenu { Style = (Style)FindResource("BuildMenu") };
        var style = (Style)FindResource("BuildMenuEntry");
        var copy = new MenuItem { Header = "复制配卡", Style = style };
        var remove = new MenuItem { Header = "删除配卡", Style = style };
        remove.SetResourceReference(ForegroundProperty, "AccentRed");
        row.PreviewMouseRightButtonDown += (_, _) => BuildList.SelectedItem = row;
        copy.Click += (_, _) =>
        {
            if (!SaveEdits() || row.Content is not SavedBuild current) return;
            if (current.Sheets.Any(s => _reading.Contains(s.Id))) { Status.Text = "请等识别完成后再复制。"; return; }
            try { SelectNew(_library.Duplicate(current)); }
            catch (Exception ex) when (IsStorageError(ex)) { Status.Text = $"复制失败：{ex.Message}"; }
        };
        remove.Click += (_, e) => { if (_active == row) Delete_Click(row, e); };
        menu.Items.Add(copy);
        menu.Items.Add(remove);
        row.ContextMenu = menu;
        return row;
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
            if (textEditor && _pasteTarget == null && data?.GetDataPresent(DataFormats.UnicodeText) == true) return false;
            if (data != null && PasteImage(data)) return true;
            if (textEditor) return false;
            if (_pasteTarget is Guid id && ViewFor(id) is { } target && !_reading.Contains(id))
                _ = target.ShowFailureAsync("剪贴板中没有图片，请复制截图后重试", () => _pasteTarget == id);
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
            Status.Text = "";
            SheetsPanel.Children.Clear();
            Editor.ScrollToTop();
            foreach (var sheet in build.Sheets) CreateSheet(row, sheet);
            NameBox.Text = build.Name;
            NotesBox.Text = build.Notes;
            RivenBox.Text = build.Riven;
            EmptyView.Visibility = Visibility.Collapsed;
            Editor.Visibility = Visibility.Visible;
            NameBox.Tag = build.DisplayName;
            ShowSlots(build);
            var empty = SheetsPanel.Children.OfType<BuildSheetView>().LastOrDefault(v => v.Paste.Visibility == Visibility.Visible);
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
        if (e.OriginalSource is not System.Windows.Media.Visual source || (source != NameBox && !NameBox.IsAncestorOf(source)))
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
        if (_active is not { } row) return;
        bool first = ((SavedBuild)row.Content).Id == build.Id;
        bool hasImage = view.Preview.Source != null;
        bool reading = _reading.Contains(build.Id);
        view.Remove.Visibility = first ? Visibility.Collapsed : Visibility.Visible;
        view.Remove.IsEnabled = !reading;
        view.Append.Visibility = SheetsPanel.Children.IndexOf(view) == SheetsPanel.Children.Count - 1 ? Visibility.Visible : Visibility.Collapsed;
        bool filled = HasCards(build);
        view.Change.Visibility = filled ? Visibility.Visible : Visibility.Collapsed;
        view.Change.IsEnabled = !reading;
        view.Change.Content = view.Changing ? "取消变更" : "变更配卡";
        view.Paste.Visibility = !filled || view.Changing || reading ? Visibility.Visible : Visibility.Collapsed;
        view.RefreshPaste(_pasteTarget == build.Id, reading);
        view.Original.IsEnabled = hasImage;
        view.Margin = new Thickness(0, first ? 0 : 12, 0, 0);
        var layout = BuildLayout.Find(build.Layout);
        view.Caption.Text = $"配卡 {SheetsPanel.Children.IndexOf(view) + 1}" + (layout == null ? "" : $" · {layout.Title}");
        view.ChooseLayoutButton.Visibility = view.ChooseLayout && !reading ? Visibility.Visible : Visibility.Collapsed;
        var owned = _inventory?.ModsAndArcanes.Where(row => row.Count > 0)
            .Select(row => row.Slug).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var slots = BuildSlot.Complete(build.Slots).Select(slot => slot with
        {
            MissingFromInventory = _inventory?.HasUpgradeInventory == true &&
                FindStockItem(slot) is { GameRef.Length: > 0 } item && !owned!.Contains(item.Slug)
        }).ToArray();
        view.SlotGrid.Tag = layout?.Columns ?? 4;
        view.SlotGrid.ItemsSource = layout == null ? slots.Take(8).ToArray() :
            layout.MainSlots.Select(spot => slots[spot.Position]).ToArray();
        view.ExtraSlots.ItemsSource = layout == null ? slots.Skip(8).Take(4).ToArray() :
            layout.Extras.Select(spot => slots[spot.Position] with { LayoutLabel = spot.Label }).ToArray();
        view.ExtraSlots.Visibility = layout is { Extras.Length: 0 } ? Visibility.Collapsed : Visibility.Visible;

    }

    private MarketItemEntry? FindStockItem(BuildSlot slot)
    {
        if (_stockByName == null || slot.Review || string.IsNullOrWhiteSpace(slot.Name)) return null;
        // OCR guesses and ambiguous names stay unmarked.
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
        // Release the star button's click capture when a long press turns into a reorder.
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
        while (source != null && source is not BuildSheetView) source = System.Windows.Media.VisualTreeHelper.GetParent(source);
        if (source is not BuildSheetView view) return;
        Guid id = view.SheetId;
        bool edit = !_reading.Contains(id);
        var dialog = new BuildSlotWindow(slot, edit) { Owner = Window.GetWindow(this) };
        bool saved = await dialog.ShowSecondary();
        if (dialog.OpenWiki) { _openWiki?.Invoke(FindStockItem(slot)?.NameZh ?? slot.Name); return; }
        if (dialog.OpenPurchase && FindStockItem(slot) is { } item) { _openMarket?.Invoke(item); return; }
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
            var updated = ((SavedBuild)row.Content).WithSheet(current with
            {
                Slots = slots, Layout = result.Layout, HasReadCardDetails = true, NeedsLayout = false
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
            }
        }
    }

    private void Details_Changed(object sender, TextChangedEventArgs e)
    {
        if (!_changing) SaveEdits();
    }

    private bool SaveEdits()
    {
        if (_active?.Content is not SavedBuild current) return true;
        var updated = current with { Name = NameBox.Text, Notes = NotesBox.Text, Riven = RivenBox.Text };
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
        if (view.Preview.Source is not BitmapSource image || _active?.Content is not SavedBuild build) return;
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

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
    private ILookup<(string Name, bool Arcane), MarketItemEntry>? _stockByName;
    private Action<string>? _openWiki;
    private Action<MarketItemEntry>? _openMarket;
    private BuildGameOverlay? _overlay;
    private Guid? _overlayBuildId;
    private int _overlayRequestVersion;

    internal void InitializeInventory(LocalInventoryService inventory, MarketService market,
        Action<string> openWiki, Action<MarketItemEntry> openMarket)
    {
        _inventory = inventory;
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

    private sealed record RecModChipVm(string NameZh, string Prefix, System.Windows.Media.Brush ChipBg, System.Windows.Media.Brush ChipBorder, System.Windows.Media.Brush ChipFg);
    private sealed record RecBuildCardVm(string Title, string Category, string Tag, string Summary, string Notes, List<RecModChipVm> ModChips);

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

    private void RefreshRecommendedBuilds()
    {
        var ownedBg = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(42, 52, 211, 153));
        var ownedBd = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(120, 52, 211, 153));
        var ownedFg = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(167, 243, 208));
        var missBg = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(44, 251, 113, 133));
        var missBd = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(140, 251, 113, 133));
        var missFg = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(254, 205, 211));
        var neutralBg = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(20, 31, 48));
        var neutralBd = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(42, 61, 88));
        var neutralFg = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(226, 232, 240));
        bool hasStock = _inventory?.HasUpgradeInventory == true && _stockByName != null;

        var ownedSlugs = hasStock
            ? new HashSet<string>(_inventory!.ModsAndArcanes.Where(u => u.Count > 0).Select(u => u.Slug), StringComparer.OrdinalIgnoreCase)
            : null;

        RecommendedBuildsList.ItemsSource = RecommendedBuildCatalog.All.Select(t =>
        {
            var chips = t.Mods.Select(m =>
            {
                if (ownedSlugs == null)
                    return new RecModChipVm(m.NameZh, m.IsArcane ? "◈" : "•", neutralBg, neutralBd, neutralFg);

                var key = BuildModCatalog.Key(m.NameZh);
                bool owned = _stockByName![(key, m.IsArcane)].Any(item => ownedSlugs.Contains(item.Slug));
                return owned
                    ? new RecModChipVm(m.NameZh, "✓", ownedBg, ownedBd, ownedFg)
                    : new RecModChipVm(m.NameZh, "✕", missBg, missBd, missFg);
            }).ToList();
            return new RecBuildCardVm(t.Title, t.Category, t.Tag, t.Summary, t.Notes, chips);
        }).ToList();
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

    public BuildLibraryView()
    {
        InitializeComponent();
        AddLayoutButton("自动", null);
        foreach (var layout in BuildLayout.All) AddLayoutButton(layout.Title, layout.Kind);
    }

    private void AddLayoutButton(string title, BuildLayoutKind? kind)
    {
        var button = new System.Windows.Controls.Button { Content = title, Tag = kind,
            Margin = new Thickness(0, 0, 4, 4), Padding = new Thickness(7, 3, 7, 3) };
        button.Click += async (_, _) =>
        {
            if (_active is not { Content: SavedBuild build } row || build.Layout == kind ||
                _reading.Contains(build.Id) || !SaveEdits()) return;
            var updated = ((SavedBuild)row.Content) with { Layout = kind };
            if (!UpdateRow(row, updated)) return;
            ShowSlots(updated);
            if (_overlayBuildId == updated.Id && _overlay?.IsDisposed != true)
                await ShowBuildOverlayAsync(row);
        };
        LayoutButtons.Children.Add(button);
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

    private ListBoxItem Row(SavedBuild build) => new() { Content = build, ContentTemplate = (DataTemplate)FindResource("BuildRow") };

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
            if (textEditor && data?.GetDataPresent(DataFormats.UnicodeText) == true) return false;
            if (data != null && PasteImage(data)) return true;
            if (textEditor) return false;
            Status.Text = "剪贴板里没有可保存的图片。";
        }
        catch (Exception ex) when (IsStorageError(ex)) { Status.Text = $"粘贴失败：{ex.Message}"; }
        return true;
    }

    internal bool PasteImage(IDataObject data)
    {
        var image = ClipboardImage.Read(data);
        if (image == null) return false;
        if (!SaveEdits()) return true;
        var row = Row(_library.Add(image));
        InsertSorted(row);
        BuildList.SelectedItem = row;
        BuildList.ScrollIntoView(row);
        NameBox.Focus(); NameBox.SelectAll();
        _ = RecognizeAsync(row);
        return true;
    }

    private void BuildList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_changing || BuildList.SelectedItem is not ListBoxItem { Content: SavedBuild build } row) return;
        _changing = true;
        try
        {
            if (!SaveEdits()) { BuildList.SelectedItem = _active; return; }
            var image = _library.ReadImage(build.Id);
            _active = row;
            Preview.Source = image;
            NameBox.Text = build.Name;
            NotesBox.Text = build.Notes;
            RivenBox.Text = build.Riven;
            EmptyView.Visibility = Visibility.Collapsed;
            Editor.Visibility = Visibility.Visible;
            NameBox.Tag = build.DisplayName;
            ShowSlots(build);
            Status.Text = _reading.Contains(build.Id) ? "正在识别卡槽…" :
                build.Slots == null ? "可从已有截图识别卡槽，或点击槽位手动填写。" : "";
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
        var owned = _inventory?.ModsAndArcanes.Where(row => row.Count > 0)
            .Select(row => row.Slug).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var slots = BuildSlot.Complete(build.Slots).Select(slot => slot with
        {
            MissingFromInventory = _inventory?.HasUpgradeInventory == true &&
                FindStockItem(slot) is { GameRef.Length: > 0 } item && !owned!.Contains(item.Slug)
        }).ToArray();
        var layout = BuildLayout.Find(build.Layout);
        SlotGrid.Tag = layout?.Columns ?? 4;
        SlotGrid.ItemsSource = layout == null ? slots.Take(8).ToArray() :
            layout.MainSlots.Select(spot => slots[spot.Position]).ToArray();
        ExtraSlots.ItemsSource = layout == null ? slots.Skip(8).Take(4).ToArray() :
            layout.Extras.Select(spot => slots[spot.Position] with { LayoutLabel = spot.Label }).ToArray();
        ExtraSlots.Visibility = layout is { Extras.Length: 0 } ? Visibility.Collapsed : Visibility.Visible;

        bool reading = _reading.Contains(build.Id);
        foreach (System.Windows.Controls.Button button in LayoutButtons.Children)
        {
            button.Style = (Style)FindResource(Equals(button.Tag, build.Layout) ? "SegPillActiveBtn" : "SegPillBtn");
            button.IsEnabled = !reading;
        }
        ReadButton.Content = build.Slots != null && !build.HasReadCardDetails ? "补读等级与极性" : "识别截图";
        ReadButton.IsEnabled = SelectAreaButton.IsEnabled = !reading;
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

    private async void Overlay_Click(object sender, RoutedEventArgs e)
    {
        if (_active is { Content: SavedBuild } row)
            await ShowBuildOverlayAsync(row);
    }

    private async Task ShowBuildOverlayAsync(ListBoxItem row)
    {
        var build = (SavedBuild)row.Content;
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
            if (layout == null)
            {
                Status.Text = "正在识别浮层布局…";
                string path = _library.ImagePath(build.Id);
                try { layout = BuildLayout.Find(await Task.Run(() => BuildLayoutReader.DetectSavedLayout(path))); }
                catch (Exception ex) when (IsStorageError(ex) || ex is InvalidOperationException) { }

                if (request != _overlayRequestVersion || _active != row) return;
            }

            var current = (SavedBuild)row.Content;
            var slots = BuildSlot.Complete(current.Slots);
            var filled = slots.Where(slot => !string.IsNullOrWhiteSpace(slot.Name)).Select(slot => slot.Position).ToHashSet();
            layout = BuildLayout.Find(current.Layout) ?? layout;
            bool automaticFallback = layout == null;
            layout ??= BuildLayout.All.OrderByDescending(candidate => candidate.Slots.Count(slot => filled.Contains(slot.Position)))
                .ThenBy(candidate => candidate.Kind != BuildLayoutKind.Weapon).First();

            if (!layout.Slots.Any(slot => filled.Contains(slot.Position)))
            {
                Status.Text = "这个布局的槽位还没有填写，可用下方按钮切换。";
                return;
            }

            _overlay = new BuildGameOverlay(slots, layout);
            Status.Text = automaticFallback
                ? $"未识别布局，先显示{layout.Title}浮层。可用下方按钮切换。"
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
        if (_active is not { Content: SavedBuild build } row ||
            sender is not FrameworkElement { DataContext: BuildSlot slot }) return;
        bool edit = !_reading.Contains(build.Id);
        var dialog = new BuildSlotWindow(slot, edit) { Owner = Window.GetWindow(this) };
        bool saved = await dialog.ShowSecondary();
        if (dialog.OpenWiki) { _openWiki?.Invoke(FindStockItem(slot)?.NameZh ?? slot.Name); return; }
        if (dialog.OpenPurchase && FindStockItem(slot) is { } item) { _openMarket?.Invoke(item); return; }
        if (!saved || !edit || !SaveEdits()) return;
        var current = (SavedBuild)row.Content;
        var slots = BuildSlot.Complete(current.Slots);
        slots[slot.Position] = dialog.Result;
        var updated = current with { Slots = slots };
        if (UpdateRow(row, updated)) { ShowSlots(updated); Status.Text = "槽位已保存"; }
    }

    private bool AllowRead(SavedBuild build) => build.Slots == null || !build.HasReadCardDetails || System.Windows.MessageBox.Show(Window.GetWindow(this),
        "重新识别会替换当前配装的槽位记录。继续吗？", "识别截图", MessageBoxButton.YesNo,
        MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

    private async void Read_Click(object sender, RoutedEventArgs e)
    {
        if (_active is { Content: SavedBuild build } row && AllowRead(build)) await RecognizeAsync(row);
    }

    private async void Area_Click(object sender, RoutedEventArgs e)
    {
        if (_active is not { Content: SavedBuild build } row || Preview.Source is not BitmapSource image) return;
        var layout = BuildLayout.Find(build.Layout);
        var picker = new BuildGridPicker(image, layout?.Rows ?? 2, layout?.Columns ?? 4) { Owner = Window.GetWindow(this) };
        if (await picker.ShowSecondary() && AllowRead(build)) await RecognizeAsync(row, picker.Area);
    }

    private async Task RecognizeAsync(ListBoxItem row, System.Drawing.RectangleF? area = null)
    {
        var build = (SavedBuild)row.Content;
        if (!_reading.Add(build.Id)) return;
        ShowSlots(build); Status.Text = "正在识别卡槽…";
        try
        {
            var result = await Task.Run(() => BuildLayoutReader.ReadAsync(_library.ImagePath(build.Id), build.Layout, area));
            if (!BuildList.Items.Contains(row)) return;
            var current = (SavedBuild)row.Content;
            var slots = result.Slots;
            if (slots == null || !slots.Any(s => s.Name.Length > 0))
            {
                if (result.Layout.HasValue && current.Layout != result.Layout)
                    UpdateRow(row, current with { Layout = result.Layout });
                if (_active == row)
                    Status.Text = result.Status ?? "未读出卡槽。可选择布局后框选普通槽位，或点击槽位手动填写。";
                return;
            }

            slots = BuildSlot.Complete(slots);
            if (current.Slots is { } previous)
                foreach (var old in previous.Where(slot => slot.Position >= 0 && slot.Position < slots.Length))
                {
                    if (area.HasValue && !old.IsMain && slots[old.Position].Name.Length == 0)
                        slots[old.Position] = old;
                    else if (!current.HasReadCardDetails && old.Name.Length > 0)
                        slots[old.Position] = old.FillMissingDetails(slots[old.Position]);
                }
            var updated = current with { Slots = slots, Layout = result.Layout, HasReadCardDetails = true };
            if (!UpdateRow(row, updated) || _active != row) return;
            var layout = BuildLayout.Find(result.Layout);
            var main = layout == null ? slots.Take(8) : layout.MainSlots.Select(spot => slots[spot.Position]);
            Status.Text = $"已读出 {main.Count(slot => slot.Name.Length > 0)}/{main.Count()} 个普通槽位。标有待核对的卡可点击校正。";
        }
        catch (Exception ex) when (IsStorageError(ex) || ex is InvalidOperationException)
        { if (_active == row) Status.Text = $"识别失败，可编辑槽位或重试。{ex.Message}"; }
        finally
        {
            _reading.Remove(build.Id);
            if (_active == row) ShowSlots((SavedBuild)row.Content);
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

    private void Zoom_Click(object sender, RoutedEventArgs e)
    {
        if (Preview.Source is not BitmapSource image || _active?.Content is not SavedBuild build) return;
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
        _ = window.ShowSecondary();
    }
}

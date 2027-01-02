using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WfToolbox.App.Models;
using WfToolbox.App.Services;
using Brush = System.Windows.Media.Brush;
using CheckBox = System.Windows.Controls.CheckBox;
using ComboBox = System.Windows.Controls.ComboBox;
using TextBox = System.Windows.Controls.TextBox;

namespace WfToolbox.App.Views;

public partial class MarketOrdersView
{
    private MarketWatchService? _watch;
    private AppSettings? _settings;
    private readonly System.Windows.Threading.DispatcherTimer _watchClockTimer = new() { Interval = TimeSpan.FromSeconds(15) };

    private sealed class WatchRowVm
    {
        public required MarketWatchItem Item { get; init; }
        public required string Label { get; init; }
        public required string ItemName { get; init; }
        public required string SpecLabel { get; init; }
        public required Visibility SpecVisibility { get; init; }
        public required ComponentSlotVm Visual { get; init; }
        public required string StatusBadge { get; init; }
        public required Brush StatusBadgeBg { get; init; }
        public required Brush StatusBadgeFg { get; init; }
        public required Brush CardBorder { get; init; }
        public required string TargetText { get; init; }
        public required Brush TargetBrush { get; init; }
        public required string CurrentPriceText { get; init; }
        public required Brush CurrentPriceBrush { get; init; }
        public required string SavedPriceText { get; init; }
        public required string AvgPriceText { get; init; }
    }

    public MarketWatchSnapshot? GetWatchSnapshot(MarketWatchItem item) => _watch?.GetSnapshot(item);

    public void StartWatches(AppSettings settings, Func<string> ownName, Action<MarketWatchAlertInfo> alert)
    {
        _settings = settings;
        _watch = new MarketWatchService(settings, ownName);
        _watch.Changed += () => Dispatcher.InvokeAsync(UpdateWatchList);
        _watch.Alert += alert;
        _watchClockTimer.Tick += (_, _) => { if (WatchPanel.IsVisible) RefreshWatchStatusText(); };
        _watchClockTimer.Start();
        _watch.Sync();
        UpdateWatchList();
    }

    public void StopWatches()
    {
        _watchClockTimer.Stop();
        _watch?.Dispose();
    }

    private void RefreshWatchStatusText()
    {
        if (_watch == null) return;
        if (_watch.Status == "已同步行情" && _watch.LastSyncedUtc is DateTime syncedUtc)
        {
            int mins = Math.Max(0, (int)Math.Floor((DateTime.UtcNow - syncedUtc).TotalMinutes));
            WatchStatus.Text = mins == 0 ? "已同步行情（刚刚）" : $"已同步行情（{mins} 分钟前）";
        }
        else
        {
            WatchStatus.Text = _watch.Status;
        }
    }

    private WatchRowVm BuildWatchRowVm(MarketWatchItem item)
    {
        var snap = _watch?.GetSnapshot(item) ?? new MarketWatchSnapshot(null, null, null, false);
        var local = _market?.FindBySlug(item.Slug);
        var visual = new ComponentSlotVm();
        visual.IconSource = _visuals?.GetImmediateOrCachedImage(item.Slug, local?.NameEn ?? item.Slug, icon => visual.IconSource = icon);

        bool targetHit = snap.CurrentPrice is int cur && MarketWatchService.MatchesTargetPrice(cur, item.TargetPrice, item.Selling);
        string badge;
        Brush badgeBg, badgeFg, cardBorder;
        if (targetHit)
        {
            badge = item.Selling ? "✓ 已达目标卖价" : "✓ 已达目标买价";
            badgeBg = (Brush)FindResource(item.Selling ? "AccentGold" : "AccentGreen");
            badgeFg = (Brush)(TryFindResource("AccentForeground") ?? new SolidColorBrush(System.Windows.Media.Color.FromRgb(12, 18, 28)));
            cardBorder = badgeBg;
        }
        else if (!snap.Ready)
        {
            badge = "同步行情中…";
            badgeBg = (Brush)(TryFindResource("AccentSoft") ?? new SolidColorBrush(System.Windows.Media.Color.FromArgb(40, 96, 205, 255)));
            badgeFg = (Brush)FindResource("AccentPrimary");
            cardBorder = (Brush)(TryFindResource("BorderSubtle") ?? new SolidColorBrush(System.Windows.Media.Color.FromArgb(40, 255, 255, 255)));
        }
        else if (item.TargetPrice is int tp and > 0 && snap.CurrentPrice is int curP)
        {
            int gap = item.Selling ? tp - curP : curP - tp;
            badge = gap > 0 ? $"差 {gap}p 达标" : "监控中";
            badgeBg = (Brush)(TryFindResource("BgChip") ?? new SolidColorBrush(System.Windows.Media.Color.FromArgb(36, 148, 163, 184)));
            badgeFg = (Brush)FindResource("TextSecondary");
            cardBorder = (Brush)(TryFindResource("BorderSubtle") ?? new SolidColorBrush(System.Windows.Media.Color.FromArgb(40, 255, 255, 255)));
        }
        else
        {
            badge = item.TargetPrice is > 0 ? "等待挂单" : "自动捡漏";
            badgeBg = (Brush)(TryFindResource("BgChip") ?? new SolidColorBrush(System.Windows.Media.Color.FromArgb(36, 148, 163, 184)));
            badgeFg = (Brush)FindResource("TextSecondary");
            cardBorder = (Brush)(TryFindResource("BorderSubtle") ?? new SolidColorBrush(System.Windows.Media.Color.FromArgb(40, 255, 255, 255)));
        }

        string currentText = "--";
        if (snap.CurrentPrice is int live)
        {
            currentText = $"{live}p";
            if (item.SavedPrice is int saved && saved > 0 && live != saved)
            {
                int diff = live - saved;
                currentText += diff > 0 ? $" (↑{diff})" : $" (↓{-diff})";
            }
        }
        else if (snap.Ready)
        {
            currentText = "暂无在线单";
        }

        return new WatchRowVm
        {
            Item = item,
            Label = item.Label,
            ItemName = item.Name,
            SpecLabel = item.SpecLabel,
            SpecVisibility = string.IsNullOrEmpty(item.SpecLabel) ? Visibility.Collapsed : Visibility.Visible,
            Visual = visual,
            StatusBadge = badge,
            StatusBadgeBg = badgeBg,
            StatusBadgeFg = badgeFg,
            CardBorder = cardBorder,
            TargetText = item.TargetSummary,
            TargetBrush = (Brush)FindResource(item.Selling ? "AccentGold" : "AccentGreen"),
            CurrentPriceText = currentText,
            CurrentPriceBrush = (Brush)FindResource(targetHit ? (item.Selling ? "AccentGold" : "AccentGreen") : "AccentCyan"),
            SavedPriceText = item.SavedPrice is int sp and > 0 ? $"{sp}p" : "--",
            AvgPriceText = snap.SevenDayAverage is double avg ? $"{avg:0.#}p" : "--"
        };
    }

    private void UpdateWatchList()
    {
        if (_watch == null || _settings == null) return;
        WatchButton.IsEnabled = selectedItem != null;
        WatchButton.Content = _settings.MarketWatches.Any(w => w.Slug == selectedItem?.Slug && w.Selling == (_tab == "sell"))
            ? "★ 已关注" : "☆ 关注";
        if (WatchPanel.Visibility != Visibility.Visible) return;
        RefreshWatchStatusText();
        ReconnectWatch.Visibility = _watch.Status.Contains("已暂停") ? Visibility.Visible : Visibility.Collapsed;
        RefreshWatchButton.IsEnabled = _settings.MarketWatches.Count > 0;
        WantBuy.ItemsSource = _settings.MarketWatches.Where(w => !w.Selling).Select(BuildWatchRowVm).ToArray();
        WantSell.ItemsSource = _settings.MarketWatches.Where(w => w.Selling).Select(BuildWatchRowVm).ToArray();
    }

    private void SaveWatches()
    {
        AppPaths.SaveSettings(_settings!);
        _watch!.Sync();
        UpdateWatchList();
    }

    private void RefreshWatches_Click(object sender, RoutedEventArgs e) => _watch?.RequestRefreshAll();
    private void ReconnectWatch_Click(object sender, RoutedEventArgs e) => _watch?.Reconnect();

    private void RemoveWatch_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: MarketWatchItem item } && _settings!.MarketWatches.Remove(item)) SaveWatches();
    }

    private void OpenWatch_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: MarketWatchItem watch }) OpenWatched(watch);
    }

    private async void EditWatch_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: MarketWatchItem watch } || _settings == null) return;
        var entry = _market?.FindBySlug(watch.Slug) ?? new MarketItemEntry { Slug = watch.Slug, NameZh = watch.Name, NameEn = watch.Slug };
        await OpenWatchDialogAsync(entry, watch.Selling, editing: watch);
    }

    public void OpenWatched(MarketWatchItem watch)
    {
        var item = _market?.FindBySlug(watch.Slug);
        if (item == null) return;
        SelectTab(watch.Selling ? "sell" : "buy");
        _ = SelectPublicItemAsync(item, watch.Rank, watch);
    }

    private async void Follow_Click(object sender, RoutedEventArgs e)
    {
        if (selectedItem is not { } item || _settings == null) return;
        string side = _tab;
        if (side is not ("buy" or "sell")) return;
        await OpenWatchDialogAsync(item, selling: side == "sell", editing: null);
    }

    private async Task OpenWatchDialogAsync(MarketItemEntry item, bool selling, MarketWatchItem? editing)
    {
        if (_settings == null) return;
        try
        {
            WatchButton.IsEnabled = false;
            if (!bySlug.TryGetValue(item.Slug, out var spec))
            {
                var url = $"https://api.warframe.market/v2/item/{Uri.EscapeDataString(item.Slug)}";
                using var doc = JsonDocument.Parse(await MarketHttp.Client.GetStringAsync(url));
                spec = doc.RootElement.GetProperty("data").Deserialize<OrderItem>(new JsonSerializerOptions(JsonSerializerDefaults.Web));
            }
            if (spec == null || spec.Slug != item.Slug) return;

            int? refLivePrice = editing != null
                ? _watch?.GetSnapshot(editing).CurrentPrice ?? editing.SavedPrice
                : (selling ? _quote?.TopBuyOrders.FirstOrDefault()?.Platinum : _quote?.TopOrders.FirstOrDefault()?.Platinum);
            double? refAvgPrice = editing != null
                ? _watch?.GetSnapshot(editing).SevenDayAverage
                : (selectedItem?.Slug == item.Slug ? History.LastAveragePrice : null);

            var form = new StackPanel { Margin = new Thickness(18) };
            var dialog = new Window
            {
                Owner = Window.GetWindow(this),
                Title = $"{(editing == null ? "添加关注" : "编辑目标价")} · {item.NameZh}（{(selling ? "想卖" : "想买")}）",
                Width = 368,
                SizeToContent = SizeToContent.Height,
                Content = form,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = (Brush)FindResource("MainMicaTint"),
                ShowInTaskbar = false
            };

            AppDialog.StyleWindow(dialog);

            // 顶部行情参考条
            var refParts = new List<string>();
            if (refLivePrice is int lp and > 0)
                refParts.Add($"{(selling ? "当前最高求购" : "当前最低在售")} {lp}p");
            if (refAvgPrice is double ap and > 0)
                refParts.Add($"近 7 日均价 {ap:0.#}p");
            if (refParts.Count > 0)
            {
                var refText = new TextBlock
                {
                    Text = string.Join("  ·  ", refParts),
                    Foreground = (Brush)FindResource("AccentCyan"),
                    FontWeight = FontWeights.SemiBold
                };
                refText.SetResourceReference(TextBlock.FontSizeProperty, UiScaleManager.FontSizeMetaKey);
                var refBanner = new Border
                {
                    Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(32, 96, 205, 255)),
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(10, 6, 10, 6),
                    Margin = new Thickness(0, 0, 0, 10),
                    Child = refText
                };
                form.Children.Add(refBanner);
            }

            ComboBox? Field(string title, IEnumerable<object>? values, object? initial)
            {
                if (values == null) return null;
                var list = values.ToList();
                if (list.Count == 0) return null;
                var label = new TextBlock { Text = title, Foreground = (Brush)FindResource("TextPrimary") };
                label.SetResourceReference(TextBlock.FontSizeProperty, UiScaleManager.FontSizeMetaKey);
                form.Children.Add(label);
                var input = new ComboBox { ItemsSource = list, SelectedIndex = 0, Margin = new Thickness(0, 3, 0, 8) };
                if (initial != null)
                {
                    int idx = list.FindIndex(v => Equals(v, initial));
                    if (idx >= 0) input.SelectedIndex = idx;
                }
                form.Children.Add(input);
                return input;
            }
            ComboBox? Number(string title, int? max, int? initial) =>
                Field(title, max.HasValue ? Enumerable.Range(0, max.Value + 1).Cast<object>() : null, initial);

            var rank = Number("等级", spec.MaxRank, editing?.Rank);
            var sub = Field("版本 / 精炼", spec.Subtypes is { Length: > 0 } ? spec.Subtypes : null, editing?.Subtype);
            var charges = Number("剩余次数", spec.MaxCharges, editing?.Charges);
            var amber = Number("琥珀星", spec.MaxAmberStars, editing?.Amber);
            var cyan = Number("青蓝星", spec.MaxCyanStars, editing?.Cyan);

            // 目标价输入与一键快填
            var targetLabel = new TextBlock
            {
                Text = selling ? "期望卖出价下限（≥ 白金即提醒，留空走自动捡漏）" : "期望买入价上限（≤ 白金即提醒，留空走自动捡漏）",
                Foreground = (Brush)FindResource("TextPrimary"),
                Margin = new Thickness(0, 2, 0, 4)
            };
            targetLabel.SetResourceReference(TextBlock.FontSizeProperty, UiScaleManager.FontSizeMetaKey);
            form.Children.Add(targetLabel);
            var targetInput = new TextBox
            {
                Style = (Style)FindResource("DarkInput"),
                Text = editing?.TargetPrice is int tp and > 0 ? tp.ToString() : "",
                Margin = new Thickness(0, 0, 0, 6)
            };
            form.Children.Add(targetInput);

            var presets = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            void AddPreset(string label, int value)
            {
                if (value <= 0) return;
                var pill = new System.Windows.Controls.Button
                {
                    Content = $"{label} ({value}p)",
                    Style = (Style)FindResource("PillBtn"),
                    Padding = new Thickness(8, 2, 8, 2),
                    Margin = new Thickness(0, 0, 6, 4)
                };
                pill.SetResourceReference(System.Windows.Controls.Control.FontSizeProperty, UiScaleManager.FontSizeBadgeKey);
                pill.Click += (_, _) => targetInput.Text = value.ToString();
                presets.Children.Add(pill);
            }
            if (refLivePrice is int curVal and > 0)
            {
                int pct10 = selling ? (int)Math.Ceiling(curVal * 1.1) : Math.Max(1, (int)Math.Floor(curVal * 0.9));
                int pct20 = selling ? (int)Math.Ceiling(curVal * 1.2) : Math.Max(1, (int)Math.Floor(curVal * 0.8));
                AddPreset(selling ? "当前 +10%" : "当前 -10%", pct10);
                AddPreset(selling ? "当前 +20%" : "当前 -20%", pct20);
            }
            if (refAvgPrice is double avgVal and > 0)
            {
                int avgInt = Math.Max(1, (int)Math.Round(avgVal));
                AddPreset("7日均价", avgInt);
                int avgAdj = selling ? (int)Math.Ceiling(avgVal * 1.1) : Math.Max(1, (int)Math.Floor(avgVal * 0.9));
                if (avgAdj != avgInt) AddPreset(selling ? "均价 +10%" : "均价 -10%", avgAdj);
            }
            if (presets.Children.Count > 0) form.Children.Add(presets);

            var dealCheck = new CheckBox
            {
                Content = "同时开启异常低价/高价捡漏提醒（优于次优单 10%）",
                IsChecked = editing?.EnableDealAlert ?? true,
                Foreground = (Brush)FindResource("TextSecondary"),
                Margin = new Thickness(0, 0, 0, 10)
            };
            dealCheck.SetResourceReference(System.Windows.Controls.Control.FontSizeProperty, UiScaleManager.FontSizeMetaKey);
            form.Children.Add(dealCheck);

            MarketWatchItem BuildChoice()
            {
                int? parsedTarget = int.TryParse(targetInput.Text.Trim(), out int v) && v > 0 ? v : null;
                var probe = new MarketWatchItem(spec.Id, item.Slug, item.NameZh, rank?.SelectedItem as int?,
                    sub?.SelectedItem as string, charges?.SelectedItem as int?, amber?.SelectedItem as int?,
                    cyan?.SelectedItem as int?, selling);
                var existing = editing ?? _settings.MarketWatches.FirstOrDefault(w => w.SameSpec(probe));
                return probe with
                {
                    TargetPrice = parsedTarget,
                    SavedPrice = existing?.SavedPrice ?? refLivePrice,
                    CreatedUtc = existing?.CreatedUtc ?? DateTime.UtcNow,
                    EnableDealAlert = dealCheck.IsChecked == true
                };
            }

            var buttons = new DockPanel();
            var save = new System.Windows.Controls.Button { IsDefault = true, Style = (Style)FindResource("PrimaryBtn"), Content = "保存关注" };
            var remove = new System.Windows.Controls.Button { Style = (Style)FindResource("PillBtn"), Content = "取消此规格关注", Foreground = (Brush)FindResource("AccentRed"), Margin = new Thickness(0, 0, 8, 0) };
            bool removing = false;
            void RefreshDialogButtons()
            {
                var probe = BuildChoice();
                var exists = _settings.MarketWatches.FirstOrDefault(w => w.SameSpec(probe));
                save.Content = exists != null ? "更新目标价" : "保存关注";
                remove.Visibility = exists != null ? Visibility.Visible : Visibility.Collapsed;
            }
            foreach (var input in form.Children.OfType<ComboBox>()) input.SelectionChanged += (_, _) => RefreshDialogButtons();
            RefreshDialogButtons();
            save.Click += (_, _) => dialog.Accept();
            remove.Click += (_, _) => { removing = true; dialog.Accept(); };
            DockPanel.SetDock(remove, Dock.Left);
            buttons.Children.Add(remove);
            buttons.Children.Add(save);
            form.Children.Add(buttons);

            if (await dialog.ShowSecondary())
            {
                var choice = BuildChoice();
                int idx = _settings.MarketWatches.FindIndex(w => editing != null ? ReferenceEquals(w, editing) || w.SameSpec(editing) : w.SameSpec(choice));
                if (removing)
                {
                    if (idx >= 0) _settings.MarketWatches.RemoveAt(idx);
                }
                else
                {
                    if (idx >= 0) _settings.MarketWatches[idx] = choice;
                    else _settings.MarketWatches.Add(choice);
                }
                SaveWatches();
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException)
        {
            OfferTitle.Text = "未能读取市场物品规格，请稍后重试。";
        }
        finally { UpdateWatchList(); }
    }
}

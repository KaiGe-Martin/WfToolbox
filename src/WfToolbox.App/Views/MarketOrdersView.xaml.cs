using System.Windows;
using System.Windows.Controls;
using WfToolbox.App.Services;
using ComboBox = System.Windows.Controls.ComboBox;
using TextBox = System.Windows.Controls.TextBox;

namespace WfToolbox.App.Views;

public partial class MarketOrdersView : System.Windows.Controls.UserControl
{
    private readonly MarketAccountService account = new(MarketHttp.Client);
    private Dictionary<string, OrderItem> bySlug = new();
    private ItemVisualService? _visuals;
    private MarketItemEntry? selectedItem;
    private MarketService? _market;
    private bool _settingSearch;
    private readonly System.Windows.Threading.DispatcherTimer _searchTimer = new(System.Windows.Threading.DispatcherPriority.Background)
        { Interval = TimeSpan.FromMilliseconds(180) };
    private bool synchronized;
    private readonly Dictionary<string, TextBox> numbers = new();
    private ComboBox? variants;
    private static readonly System.Windows.Media.Brush VisibleOrderBrush = CreateFrozenBrush(74, 222, 128);
    private static readonly System.Windows.Media.Brush HiddenOrderBrush = CreateFrozenBrush(248, 113, 113);

    private static System.Windows.Media.SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private record Row(PersonalOrder Order, string Name, string EnglishName, string QuantityBadge, string SpecBadge, ComponentSlotVm Visual)
    {
        public string TradeAction => Order.Type == "sell" ? "已售出" : "已购买";
        public string VisibilityLabel => Order.Visible ? "已可见" : "已隐藏";
        public System.Windows.Media.Brush VisibilityBrush => Order.Visible ? VisibleOrderBrush : HiddenOrderBrush;
        public Visibility SpecVisibility => string.IsNullOrWhiteSpace(SpecBadge) ? Visibility.Collapsed : Visibility.Visible;
        public string Price => Order.PerTrade > 1 ? $"每笔 {Order.Platinum} 白金" : $"单价 {Order.Platinum} 白金";
        public string IncreaseLabel => $"+{Math.Max(1,Order.PerTrade ?? 1)}";
    }

    private bool _buying = true;
    private List<Row> _ownRows = [];
    private MarketPriceResult? _quote;
    private record Offer(MarketSellOrder Order, string PriceText, string QtyText, string SellerText, string RankText, Visibility RankVisibility);
    private string _tab = "buy";

    private void Direction_Click(object sender, RoutedEventArgs e) => SelectTab((string)((FrameworkElement)sender).Tag);

    public void OpenOwnOrders(bool buying) => SelectTab(buying ? "myBuy" : "mySell");

    private void SelectTab(string tab)
    {
        _tab = tab;
        ContentScroll?.ScrollToTop();
        bool personal = tab is "mySell" or "myBuy";
        foreach (var button in new[] { Buying, Selling, MySelling, MyBuying, Watching, LedgerTab })
            button.Style = (Style)FindResource((string)button.Tag == tab ? "SegPillActiveBtn" : "SegPillBtn");
        PersonalPanel.Visibility = personal ? Visibility.Visible : Visibility.Collapsed;
        QuotePanel.Visibility = History.Visibility = CreatePanel.Visibility = personal ? Visibility.Collapsed : Visibility.Visible;
        WatchPanel.Visibility = tab == "watch" ? Visibility.Visible : Visibility.Collapsed;
        LedgerPanel.Visibility = tab == "ledger" ? Visibility.Visible : Visibility.Collapsed;
        if (tab == "ledger")
        {
            QuotePanel.Visibility = History.Visibility = CreatePanel.Visibility = Visibility.Collapsed;
            RenderLedger();
            return;
        }
        if (tab == "watch")
        {
            QuotePanel.Visibility = History.Visibility = CreatePanel.Visibility = Visibility.Collapsed;
            UpdateWatchList();
            return;
        }
        WatchButton.Visibility = personal ? Visibility.Collapsed : Visibility.Visible;
        UpdateWatchList();
        if (personal)
        {
            OwnTitle.Text = tab == "myBuy" ? "我的求购" : "我的出售";
            ShowOwnOrders();
        }
        else
        {
            _buying = tab == "buy";
            CreateTitle.Text = _buying ? "创建求购" : "创建出售";
            UpdateSummary();
            DisplayOffers(_quote);
        }
    }

    public void DisplayOffers(MarketPriceResult? result)
    {
        _quote = result;
        OfferTitle.Text = selectedItem?.NameZh ?? "选择物品查看挂单";
        ShowOfferColumn(Offers, OffersEmpty, result?.TopOrders);
        ShowOfferColumn(BuyerOffers, BuyerOffersEmpty, result?.TopBuyOrders);
    }

    private void ShowOfferColumn(System.Windows.Controls.ListBox list, TextBlock empty, List<MarketSellOrder>? orders)
    {
        var visible = orders?.Take(5).Select(o => new Offer(
            o,
            $"{o.Platinum}p",
            $"×{o.Quantity}",
            StreamerModeState.MaskSellerName(o.SellerName, AccountName),
            o.Rank.HasValue ? $"等级 {o.Rank}" : "",
            o.Rank.HasValue ? Visibility.Visible : Visibility.Collapsed)).ToList();
        list.ItemsSource = visible;
        list.Visibility = visible?.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        empty.Visibility = list.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Offers_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (sender is not System.Windows.Controls.ListBox list ||
            e.OriginalSource is not DependencyObject source ||
            ItemsControl.ContainerFromElement(list, source) is not ListBoxItem { DataContext: Offer offer })
            return;
        if (offer.Order.Platinum <= 0) return;
        long amount = Math.Clamp((long)offer.Order.Platinum * _batchSize, 1, 900000);
        Price.Text = amount.ToString();
        Price.CaretIndex = Price.Text.Length;
    }

    private async void Offers_DoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (sender is System.Windows.Controls.ListBox { SelectedItem: Offer offer } list &&
            e.OriginalSource is DependencyObject source && ItemsControl.ContainerFromElement(list, source) != null)
            OfferTitle.Text = await WhisperClipboard.CopyAsync(offer.Order.WhisperCommand) ? $"已复制给 {offer.Order.SellerName} 的私聊指令" : WhisperClipboard.Busy;
    }

    private void ShowOwnOrders()
    {
        var rows = _ownRows
            .Where(r => r.Order.Type == (_tab == "myBuy" ? "buy" : "sell"))
            .OrderByDescending(r => r.Order.Visible)
            .ToList();
        Orders.ItemsSource = rows;
        Orders.Visibility = rows.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        int visible = rows.Count(r => r.Order.Visible);
        OwnCounts.Text = Connected ? $"{visible} 个可见 · {rows.Count-visible} 个隐藏" : "";
        ShowAll.IsEnabled = synchronized && visible < rows.Count;
        HideAll.IsEnabled = synchronized && visible > 0;
        OwnEmpty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        OwnEmpty.Text = !Connected ? "登录后可查看自己的挂单" : !synchronized ? "请刷新挂单" : $"暂无{(_tab == "myBuy" ? "求购" : "出售")}挂单";
    }

    public bool Connected => account.Connected;
    internal Task ListRivenAsync(RivenListing listing) => account.ListRivenAsync(listing);
    internal Task ListLichAsync(LichListing listing) => account.ListLichAsync(listing);
    public string AccountName { get; private set; } = "";
    public string StatusMessage { get; private set; } = "登录后可以管理自己的挂单。";
    public event Action? SessionUpdated;

    public MarketOrdersView()
    {
        InitializeComponent();
        Batch.ItemsSource = Enumerable.Range(2, 5);
        Batch.SelectedIndex = 0;
        Bulk.Checked += (_, _) => ChangeBatch();
        Bulk.Unchecked += (_, _) => ChangeBatch();
        Batch.SelectionChanged += (_, _) => ChangeBatch();
        Price.TextChanged += (_, _) => UpdateSummary();
        Quantity.TextChanged += (_, _) => UpdateSummary();
        _searchTimer.Tick += (_, _) => RefreshMatches();
        Unloaded += (_, _) => _searchTimer.Stop();
    }

    public void InitializeMarket(MarketService market, ItemVisualService? visuals = null)
    {
        _market = market;
        _visuals = visuals;
        account.AttachSessionStore(new MarketSessionStore());
        _ = TryAutoSignInAsync();
    }

    private async Task TryAutoSignInAsync()
    {
        if (Connected) return;
        try
        {
            var name = await account.TryAutoSignInAsync();
            if (string.IsNullOrEmpty(name)) return;
            AccountName = name;
            _ = ConnectPresenceAsync();
            StatusMessage = "已自动恢复登录，正在读取挂单…";
            SessionUpdated?.Invoke();
            await RunAsync(RefreshAsync);
        }
        catch
        {
            // 启动自动登录失败时不打扰用户，保留手动登录入口
        }
    }

    private void Search_Changed(object sender, TextChangedEventArgs e)
    {
        if (_settingSearch || _market == null) return;
        _searchTimer.Stop();
        SearchFeedback.Visibility = Matches.Visibility = Visibility.Collapsed;
        _searchTimer.Start();
    }

    private void Market_Wheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
    {
        // 搜索结果独占滚轮，包括已经到顶或到底时，避免外层平滑滚动接管。
        if (e.Delta == 0 || e.OriginalSource is not DependencyObject target ||
            (target != MatchScroll && !MatchScroll.IsAncestorOf(target))) return;
        e.Handled = true;
        MatchScroll.ScrollToVerticalOffset(MatchScroll.VerticalOffset - e.Delta * 0.5);
    }

    private void RefreshMatches()
    {
        _searchTimer.Stop();
        var hits = _market?.SearchItems(ItemSearch.Text, 24);
        MatchScroll.ScrollToTop();
        Matches.ItemsSource = hits;
        Matches.Visibility = hits?.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        SearchFeedback.Visibility = hits?.Count == 0 && !string.IsNullOrWhiteSpace(ItemSearch.Text) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Search_Click(object sender, RoutedEventArgs e)
    {
        RefreshMatches();
        if (Matches.Items.Count > 0) Matches.SelectedIndex = 0;
    }

    private void Search_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Enter)
        {
            Search_Click(sender, e);
            e.Handled = true;
        }
        else if (e.Key == System.Windows.Input.Key.Escape)
        {
            _searchTimer.Stop();
            Matches.Visibility = Visibility.Collapsed;
        }
    }

    private async void Match_Selected(object sender, SelectionChangedEventArgs e)
    {
        if (Matches.SelectedItem is not MarketItemEntry item || _market == null) return;
        await SelectPublicItemAsync(item);
    }

    public void OpenSellers(MarketItemEntry item, MarketPriceResult? capturedQuote = null)
    {
        SelectTab("buy");
        _ = SelectPublicItemAsync(item, capturedQuote: capturedQuote);
    }

    private async Task SelectPublicItemAsync(MarketItemEntry item, int? rank = null, MarketWatchItem? spec = null,
        MarketPriceResult? capturedQuote = null)
    {
        if (_market == null) return;
        _searchTimer.Stop();
        _settingSearch = true;
        ItemSearch.Text = item.NameZh;
        ItemSearch.CaretIndex = ItemSearch.Text.Length;
        _settingSearch = false;
        Matches.ItemsSource = null;
        SearchFeedback.Visibility = Matches.Visibility = Visibility.Collapsed;
        if (selectedItem?.Slug != item.Slug)
        {
            Price.Clear();
            Quantity.Text = "1";
        }
        selectedItem = item;
        UpdateWatchList();
        ChosenName.Text = item.NameZh;
        ShowFields();
        UpdateControls();
        DisplayOffers(null);
        OfferTitle.Text = $"{item.NameZh} · 正在查询在线报价…";
        await History.LoadQuoteAsync(_market, item, rank, result =>
        {
            DisplayOffers(result);
            OfferTitle.Text = $"{item.NameZh}  ·  " + (result == null ? "查价失败，请重新查询" :
                capturedQuote != null ? "框选报价" : $"{DateTime.Now:HH:mm:ss} 更新");
        }, spec, capturedQuote);
    }

    private OrderItem? Chosen => selectedItem == null ? null : bySlug.GetValueOrDefault(selectedItem.Slug);

    private int _batchSize = 1;

    private void ChangeBatch()
    {
        bool bulk = Bulk.IsChecked == true && Bulk.Visibility == Visibility.Visible;
        BatchBox.Visibility = UnitBox.Visibility = bulk ? Visibility.Visible : Visibility.Collapsed;
        PriceCaption.Text = bulk ? "每笔价格（白金）" : "单价（白金）";
        int previous = _batchSize;
        _batchSize = bulk ? (int)Batch.SelectedItem : 1;
        if (previous != _batchSize && int.TryParse(Price.Text, out int price))
        {
            long scaled = (long)price * _batchSize;
            Price.Text = scaled % previous == 0 ? (scaled / previous).ToString() : "";
            if (Price.Text.Length == 0)
            {
                CreateSummary.Text = "换算后不是整数白金，请重新填写价格";
                return;
            }
        }
        UpdateSummary();
    }

    private void UpdateSummary()
    {
        int.TryParse(Price.Text, out int price);
        int.TryParse(Quantity.Text, out int count);
        Unit.Text = price > 0 ? ((decimal)price / _batchSize).ToString("0.##") : "—";
        CreateSummary.Text = count is < 1 or > 9999 ? "总数量须为 1–9999" :
            count % _batchSize != 0 ? $"总数量须为 {_batchSize} 的倍数" :
            price is < 1 or > 900000 ? (Price.Text.Length == 0 ? "" : "价格须为 1–900000 整数白金") :
            $"共 {count / _batchSize} 笔   ·   预计{(_buying ? "支出" : "收入")}  {(long)price * (count / _batchSize):N0} 白金";
    }

    private void ShowFields()
    {
        Fields.Children.Clear();
        numbers.Clear();
        variants = null;
        Bulk.IsChecked = false;
        Batch.SelectedIndex = 0;
        Bulk.Visibility = Visibility.Collapsed;
        if (Chosen is not { } item) return;
        if (item.BulkTradable && selectedItem is { } selected &&
            (selected.IsRelic || selected.Tags.Contains("arcane_enhancement")))
            Bulk.Visibility = Visibility.Visible;

        void Field(string label, FrameworkElement editor)
        {
            var group = new StackPanel { Margin = new Thickness(0, 0, 10, 8) };
            group.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 0, 0, 5) });
            editor.Height = 34;
            group.Children.Add(editor);
            Fields.Children.Add(group);
        }
        void Number(string key, string label, int? max, int initial)
        {
            if (max == null) return;
            var input = new TextBox { Text = initial.ToString(), Width = 104, Style = (Style)FindResource("DarkInput") };
            numbers[key] = input;
            Field(label, input);
        }

        if (item.Subtypes is { Length: > 0 })
        {
            variants = new ComboBox { ItemsSource = item.Subtypes, Width = 120, SelectedIndex = 0 };
            Field("版本 / 档位", variants);
        }
        Number("rank", "等级", item.MaxRank, 0);
        Number("charges", "剩余次数", item.MaxCharges, item.MaxCharges ?? 0);
        Number("amber", "琥珀星", item.MaxAmberStars, 0);
        Number("cyan", "青蓝星", item.MaxCyanStars, 0);
    }

    private async Task RefreshAsync()
    {
        synchronized = false;
        if (bySlug.Count == 0)
        {
            var items = await account.CatalogAsync();
            bySlug = items.ToDictionary(i => i.Slug);
            ShowFields();
        }
        var itemsById = bySlug.Values.ToDictionary(i => i.Id);
        var orders = await account.OrdersAsync();
        if (_tradeStock != null)
            foreach (var row in _ownRows)
                if (!orders.Contains(row.Order)) _changedOrders.Add(row.Order.Id);
        _ownRows = orders.Select(o =>
        {
            var item = itemsById.GetValueOrDefault(o.ItemId);
            var local = _market?.FindBySlug(item?.Slug ?? "");
            var spec = new MarketWatchItem(o.ItemId, item?.Slug ?? "", "", o.Rank, o.Subtype, o.Charges, o.AmberStars, o.CyanStars);
            string specText = spec.Label.Trim().TrimStart('·').Trim();
            if (o.PerTrade > 1)
                specText = string.IsNullOrEmpty(specText) ? $"每笔 {o.PerTrade}" : $"{specText} · 每笔 {o.PerTrade}";
            string english = local?.NameEn ?? item?.Slug ?? o.ItemId;
            var visual = new ComponentSlotVm();
            visual.IconSource = _visuals?.GetImmediateOrCachedImage(item?.Slug, english, icon => visual.IconSource = icon);
            return new Row(o, local?.NameZh ?? english, english, $"×{o.Quantity}", specText, visual);
        }).ToList();
        _ordersReadUtc = DateTime.UtcNow;
        synchronized = true;
        ShowOwnOrders();
        StatusMessage = $"已刷新，共 {orders.Count} 笔挂单。";
    }

    private void UpdateControls()
    {
        RefreshButton.IsEnabled = account.Connected;
        Orders.IsEnabled = Connected && synchronized;
        CreateButton.IsEnabled = Connected && synchronized && Chosen != null;
        if (!account.Connected)
        {
            synchronized = false;
            ResetTradeSync();
            AccountName = "";
            ResetPresence();
            _ownRows.Clear();
            ShowOwnOrders();
        }
        if (_tab == "ledger") RenderLedger();
        RefreshPresenceLabel();
        SessionUpdated?.Invoke();
    }

    private async Task RunAsync(Func<Task> action)
    {
        if (!IsEnabled) return;
        IsEnabled = false;
        StatusMessage = "正在连接 Market…";
        SessionUpdated?.Invoke();
        try { await action(); }
        catch (Exception ex)
        {
            StatusMessage = ex.Message + (account.Connected && !synchronized ? " 请刷新我的挂单，核对结果后再操作。" : "");
        }
        finally { IsEnabled = true; UpdateControls(); }
    }

    public Task SignInAsync(string email, string password, bool rememberCredentials = true) => RunAsync(async () =>
    {
        ResetTradeSync();
        AccountName = await account.SignInAsync(email, password);
        account.PersistSession(email, password, rememberCredentials);
        _ = ConnectPresenceAsync();
        StatusMessage = "已登录，正在读取挂单…";
        SessionUpdated?.Invoke();
        await RefreshAsync();
    });

    public void Disconnect()
    {
        synchronized = false;
        account.Disconnect();
        account.ClearSavedSession();
        StatusMessage = "已退出登录并清除本地会话。";
        UpdateControls();
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RunAsync(RefreshAsync);

    private static int ReadNumber(TextBox input)
    {
        if (!int.TryParse(input.Text, out var n)) throw new ArgumentException("价格、数量和物品属性请填写整数。");
        return n;
    }

    private async Task WriteAsync(Func<Task> send)
    {
        synchronized = false;
        await send();
        try { await RefreshAsync(); }
        catch (Exception ex)
        {
            throw new InvalidOperationException("Market 已接收操作，列表刷新失败。" + ex.Message, ex);
        }
        StatusMessage = "操作成功。" + StatusMessage;
    }

    private async void Create_Click(object sender, RoutedEventArgs e)
    {
        if (!synchronized || Chosen is not { } item) return;
        await RunAsync(async () =>
        {
            int Optional(string key) => numbers.TryGetValue(key, out var input) ? ReadNumber(input) : 0;
            var price = ReadNumber(Price);
            var quantity = ReadNumber(Quantity);
            var type = _buying ? "buy" : "sell";
            var subtype = variants?.SelectedItem as string;
            if (price is < 1 or > 900000 || quantity is < 1 or > 9999 || quantity % _batchSize != 0)
                throw new ArgumentException(CreateSummary.Text);
            var details = string.Join(" · ", Fields.Children.OfType<StackPanel>().Select(field =>
                ((TextBlock)field.Children[0]).Text + " " + (field.Children[1] is TextBox box ? box.Text : subtype)));
            var prompt = $"{(type == "sell" ? "出售" : "求购")} {selectedItem!.NameZh}，每笔 {_batchSize} 件， 每笔 {price} 白金，总数量 {quantity}。\n{details}\n{CreateSummary.Text}";
            if (AppDialog.Show(Window.GetWindow(this), prompt, "确认公开挂单",
                MessageBoxButton.OKCancel) != MessageBoxResult.OK) { StatusMessage = "已取消。"; return; }
            await WriteAsync(() => account.CreateAsync(item, type, price, quantity, subtype, Optional("rank"),
                Optional("charges"), Optional("amber"), Optional("cyan"), item.BulkTradable ? _batchSize : 0));
        });
    }

    public async Task<(bool Ok, string Message)> QuickPostOrderAsync(
        MarketItemEntry item,
        string sideType,
        int price,
        int quantity,
        int rank = 0,
        string? subtype = null)
    {
        if (!Connected)
            return (false, "请先登录 Warframe.Market 账号后再发布挂单。");

        try
        {
            if (bySlug.Count == 0)
            {
                var items = await account.CatalogAsync();
                bySlug = items.ToDictionary(i => i.Slug);
            }

            if (!bySlug.TryGetValue(item.Slug, out var orderItem))
                return (false, $"Market 目录中未找到 {item.NameZh} ({item.Slug})。");

            string? chosenSubtype = subtype;
            if (string.IsNullOrEmpty(chosenSubtype) && orderItem.Subtypes is { Length: > 0 })
                chosenSubtype = orderItem.Subtypes[0];

            int charges = orderItem.MaxCharges ?? 0;
            int perTrade = orderItem.BulkTradable ? 1 : 0;

            await WriteAsync(() => account.CreateAsync(
                orderItem,
                sideType,
                price,
                quantity,
                chosenSubtype,
                orderItem.MaxRank.HasValue ? Math.Clamp(rank, 0, orderItem.MaxRank.Value) : 0,
                charges,
                0,
                0,
                perTrade));

            return (true, $"✅ 已上架 {(sideType == "sell" ? "出售" : "求购")}：{item.NameZh} ×{quantity}（单价 {price}p）");
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

}

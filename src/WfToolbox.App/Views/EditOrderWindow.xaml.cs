using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using WfToolbox.App.Services;

namespace WfToolbox.App.Views;

public partial class EditOrderWindow : Window
{
    private readonly bool _buying;
    private readonly bool _canBulk;
    private int _size;
    internal int OrderPrice { get; private set; }
    internal int TotalQuantity { get; private set; }
    internal int? PerTrade => _canBulk ? _size : null;

    internal EditOrderWindow(PersonalOrder order, OrderItem? item, string name, ComponentSlotVm visual, string account)
    {
        InitializeComponent();
        DataContext = visual;
        var spec = new MarketWatchItem(order.ItemId, item?.Slug ?? "", name, order.Rank,
            order.Subtype, order.Charges, order.AmberStars, order.CyanStars);
        _buying = order.Type == "buy";
        _canBulk = item?.BulkTradable == true || order.PerTrade > 1;
        _size = Math.Max(order.PerTrade ?? 1, 1);
        ItemName.Text = name;
        Spec.Text = spec.SpecLabel;
        SpecFrame.Visibility = Spec.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        Original.Text = $"当前每笔 {order.Platinum} 白金 · 每笔 {_size} 件 · 共 {order.Quantity} 件";
        OrderLabel.Text = _buying ? "求购设置" : "出售设置";
        Price.Text = order.Platinum.ToString();
        Qty.Text = order.Quantity.ToString();
        Bulk.Visibility = _canBulk ? Visibility.Visible : Visibility.Collapsed;
        Bulk.IsChecked = _size > 1;
        Batch.ItemsSource = Enumerable.Range(2, 5);
        Batch.SelectedItem = _size > 1 ? _size : 2;
        Bulk.Checked += (_, _) => ChangeSize();
        Bulk.Unchecked += (_, _) => ChangeSize();
        Batch.SelectionChanged += (_, _) => ChangeSize();
        Price.TextChanged += (_, _) => Recalculate();
        Qty.TextChanged += (_, _) => Recalculate();
        ChangeSize();
        Loaded += async (_, _) => await LoadReferencesAsync(spec, order.Id, account);
    }

    private async Task LoadReferencesAsync(MarketWatchItem spec, string orderId, string account)
    {
        using var stop = new CancellationTokenSource();
        void Cancel(object? sender, EventArgs args) => stop.Cancel();
        Closed += Cancel;
        try
        {
            if (spec.Slug.Length == 0)
            {
                SellEmpty.Text = BuyEmpty.Text = Hint.Text = "未找到物品资料";
                return;
            }
            var url = $"https://api.warframe.market/v2/orders/item/{Uri.EscapeDataString(spec.Slug)}";
            var json = await MarketHttp.Client.GetStringAsync(url, stop.Token);
            var (sell, buy) = await Task.Run(() => OrderReference.Parse(json, spec, orderId, account), stop.Token);
            if (stop.IsCancellationRequested) return;
            SellRows.ItemsSource = sell;
            BuyRows.ItemsSource = buy;
            SellEmpty.Text = sell.Length == 0 ? "暂无同规格出售订单" : "";
            BuyEmpty.Text = buy.Length == 0 ? "暂无同规格求购订单" : "";
            Hint.Text = sell.Length + buy.Length == 0 ? "暂无同规格在线挂单，可手动定价" :
                "点击参考订单带入单价，批量价格自动换算";
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException
            or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            SellEmpty.Text = BuyEmpty.Text = "参考订单加载失败";
            Hint.Text = "行情暂不可用，仍可手动修改挂单";
        }
        finally { Closed -= Cancel; }
    }

    private void ChangeSize()
    {
        bool bulk = Bulk.IsChecked == true;
        BatchColumn.Width = UnitColumn.Width = new GridLength(bulk ? 1 : 0, GridUnitType.Star);
        TimesColumn.Width = new GridLength(bulk ? 32 : 0);
        Equal.Visibility = bulk ? Visibility.Visible : Visibility.Collapsed;
        Batch.IsTabStop = bulk;
        PriceCaption.Text = bulk ? "每笔价格（白金）" : "单价（白金）";
        int old = _size;
        _size = bulk ? (int)Batch.SelectedItem : 1;
        if (old != _size && int.TryParse(Price.Text, out int amount))
        {
            long scaled = (long)amount * _size;
            Price.Text = scaled % old == 0 ? (scaled / old).ToString() : "";
            if (Price.Text.Length == 0) Hint.Text = "换算后不是整数白金，请重新填写价格";
        }
        Recalculate();
    }

    private void Recalculate()
    {
        int.TryParse(Price.Text, out int price);
        int.TryParse(Qty.Text, out int count);
        OrderPrice = price;
        TotalQuantity = count;
        Unit.Text = price > 0 ? ((decimal)price / _size).ToString("0.##") : "—";
        string? error = price is < 1 or > 900000 ? "价格须为 1–900000 整数白金" :
            count is < 1 or > 9999 ? "总数量须为 1–9999 的整数" :
            count % _size != 0 ? $"总数量须为 {_size} 的倍数" : null;
        Save.IsEnabled = error == null;
        Summary.Foreground = (System.Windows.Media.Brush)FindResource(error == null ? "TextPrimary" : "AccentRed");
        Summary.Text = error ?? $"共 {count / _size} 笔    ·    预计{(_buying ? "支出" : "收入")}  {(long)price * (count / _size):N0} 白金";
    }

    private void Reference_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not OrderReference row) return;
        if (row.ForBatch(_size) is not int amount)
        {
            Hint.Text = $"参考价每 {row.Size} 件 {row.Price} 白金，无法整除，请调整每笔数量或手动定价";
            return;
        }
        Price.Text = amount.ToString();
        Hint.Text = $"已带入参考价 · 每 {row.Size} 件 {row.Price} 白金";
    }

    private void DragHeader(object sender, MouseButtonEventArgs e) => DragMove();
    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();
    private void Save_Click(object sender, RoutedEventArgs e) => this.Accept();
}

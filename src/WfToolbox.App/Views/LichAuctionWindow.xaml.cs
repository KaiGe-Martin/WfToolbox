using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using WfToolbox.App.Services;

namespace WfToolbox.App.Views;

public partial class LichAuctionWindow : Window
{
    private CancellationTokenSource? _request;
    private LichOffer[]? _offers;
    internal int ChosenPrice { get; private set; }
    public string? ApplyLabel { get; }

    internal LichAuctionWindow(int mode, LichListingWindow? draft = null)
    {
        InitializeComponent();
        MaxHeight = SystemParameters.WorkArea.Height - 30;
        Category.ItemsSource = new[] { LichCategory.Lich, LichCategory.Sister };
        Category.SelectedIndex = mode == 1 ? 1 : 0;
        var elements = new Dictionary<string, string> { [""] = "不限" };
        foreach (var pair in LichCategory.Elements) elements.Add(pair.Key, pair.Value);
        Element.ItemsSource = elements;
        Element.SelectedValue = draft?.Element.SelectedValue ?? "";
        if (draft != null)
        {
            Damage.Text = draft.Damage.Text;
            Ephemera.SelectedIndex = draft.Ephemera.SelectedIndex == 1 ? 1 : 2;
            if (draft.Weapon.SelectedValue is string weapon)
            {
                Weapon.SelectedValue = weapon;
                Category.IsEnabled = Weapon.IsEnabled = false;
                ApplyLabel = draft.Sale.SelectedIndex == 0 ? "填入售价" : "填入买断价";
                Loaded += Search_Click;
            }
        }
        Weapon.SelectionChanged += FiltersChanged;
        Element.SelectionChanged += FiltersChanged;
        Ephemera.SelectionChanged += FiltersChanged;
        Damage.TextChanged += FiltersChanged;
        Closed += (_, _) => _request?.Cancel();
    }

    private void DragHeader(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed) DragMove();
    }

    private void CategoryChanged(object sender, SelectionChangedEventArgs e)
    {
        Weapon.ItemsSource = (Category.SelectedItem as LichCategory)?.Weapons;
        Weapon.SelectedIndex = -1;
    }

    private void FiltersChanged(object sender, RoutedEventArgs e)
    {
        _request?.Cancel();
        Search.IsEnabled = true;
        _offers = null;
        Results.ItemsSource = null;
        Summary.Text = "点击查询获取挂单，伤害留空表示不限。";
        Hint.Text = "";
    }

    private async void Search_Click(object sender, RoutedEventArgs e)
    {
        if (!Search.IsEnabled) return;
        FiltersChanged(sender, e);
        if (Category.SelectedItem is not LichCategory category || Weapon.SelectedValue is not string weapon)
        { Summary.Text = "请先选择武器。"; return; }

        using var request = new CancellationTokenSource();
        _request = request;
        Search.IsEnabled = false;
        Summary.Text = "正在查询 Warframe Market…";
        try
        {
            var (min, max) = LichAuctionQuery.DamageRange(Damage.Text);
            var query = new LichAuctionQuery(category, weapon, Element.SelectedIndex > 0 ? Element.SelectedValue as string : null,
                min, max, Ephemera.SelectedIndex switch { 1 => true, 2 => false, _ => null });
            var json = await MarketHttp.GetStringAsync(query.Url(), MarketRequestPriority.Interactive, request.Token);
            if (request.IsCancellationRequested) return;
            var (offers, returned) = query.Parse(json);
            _offers = offers;
            Hint.Text = $"WFM 本次返回 {returned} 条。最低价与中位数只统计当前显示的直售和买断报价，非成交价。";
            DisplayOffers();
        }
        catch (ArgumentException ex) { Summary.Text = ex.Message; }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException)
        {
            if (!request.IsCancellationRequested)
                Summary.Text = MarketHttp.IsRateLimited ? "WFM 限流中，请稍后重试。" : "未能获取 WFM 挂单，请稍后重试。";
        }
        finally
        {
            if (_request == request)
            {
                _request = null;
                Search.IsEnabled = true;
            }
        }
    }

    private void OnlineChanged(object sender, RoutedEventArgs e) => DisplayOffers();

    private void DisplayOffers()
    {
        if (_offers == null) return;
        var rows = OnlineOnly.IsChecked == true ? _offers.Where(o => o.Status != "offline").ToArray() : _offers;
        Results.ItemsSource = rows;
        Scroll.ScrollToTop();
        var prices = rows.Where(o => o.Price.HasValue).Select(o => o.Price!.Value).ToArray();
        if (rows.Length == 0)
            Summary.Text = _offers.Length == 0 ? "未找到匹配的挂单，可放宽条件再查。" : $"没有在线挂单。关闭仅看在线可查看 {_offers.Length} 条离线报价。";
        else if (prices.Length == 0)
            Summary.Text = $"{rows.Length} 单　·　仅有竞拍，无买断报价";
        else
        {
            var median = (prices[(prices.Length - 1) / 2] + (double)prices[prices.Length / 2]) / 2;
            Summary.Text = $"{rows.Length} 单　·　最低 {prices[0]}p　·　中位数 {median:0.#}p";
        }
    }

    private void ApplyPrice(object sender, RoutedEventArgs e)
    {
        if (ApplyLabel == null || sender is not FrameworkElement { DataContext: LichOffer { Price: int price } }) return;
        ChosenPrice = price;
        DialogResult = true;
    }
}

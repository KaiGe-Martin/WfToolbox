using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using WfToolbox.App.Services;

namespace WfToolbox.App.Views;

public partial class LichListingWindow : Window
{
    private readonly MarketOrdersView _market;
    private bool _sending;

    internal LichListingWindow(MarketOrdersView market, int mode)
    {
        InitializeComponent();
        _market = market;
        MaxHeight = SystemParameters.WorkArea.Height - 30;
        Account.Text = market.Connected ? AccountLabel(market.AccountName) : "未登录，请先在账号设置登录 Warframe Market";
        Category.ItemsSource = new[] { LichCategory.Lich, LichCategory.Sister };
        Element.ItemsSource = LichCategory.Elements;
        Category.SelectedIndex = mode is 0 or 1 ? mode : -1;
        Sale.SelectionChanged += (_, _) =>
        {
            bool auction = Sale.SelectedIndex == 1;
            AuctionFields.Visibility = auction ? Visibility.Visible : Visibility.Collapsed;
            PriceLabel.Text = auction ? "起拍价（白金）" : "售价（白金）";
        };
        Sale.SelectedIndex = 0;
        Closing += (_, e) => e.Cancel = _sending;
    }

    private static string AccountLabel(string name) => StreamerModeState.IsEnabled
        ? "Warframe Market　·　已登录（直播隐藏）" : $"Warframe Market　·　{name}";

    private void CategoryChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Category.SelectedItem is not LichCategory category) return;
        Weapon.ItemsSource = category.Weapons;
        Weapon.SelectedIndex = -1;
        Element.SelectedIndex = -1;
        Damage.Clear();
        Ephemera.SelectedIndex = 0;
        Quirk.ItemsSource = category.Quirks;
        Quirk.SelectedValue = "none";
        Feedback.Text = "";
    }

    private void DragHeader(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed) DragMove();
    }

    private void Lookup_Click(object sender, RoutedEventArgs e)
    {
        var lookup = new LichAuctionWindow(Category.SelectedIndex, this) { Owner = this };
        if (lookup.ShowDialog() == true)
        {
            var target = Sale.SelectedIndex == 0 ? Price : Buyout;
            target.Text = lookup.ChosenPrice.ToString();
            Feedback.Text = "";
        }
    }

    internal LichListing ReadListing()
    {
        if (Category.SelectedItem is not LichCategory category || Weapon.SelectedValue is not string weapon ||
            Element.SelectedValue is not string element || Quirk.SelectedValue is not string quirk)
            throw new ArgumentException("请选择类别、武器、元素和怪癖。");
        if (!int.TryParse(Damage.Text.Trim().TrimEnd('%', '％'), out int damage) || damage is < 25 or > 60)
            throw new ArgumentException("伤害请填写 25–60 的整数。");
        if (!int.TryParse(Price.Text, out int price) || price is < 1 or > 900000)
            throw new ArgumentException("价格请填写 1–900000 的整数白金。");
        int? buyout = price;
        int reputation = 0;
        if (Sale.SelectedIndex == 1)
        {
            buyout = null;
            if (!string.IsNullOrWhiteSpace(Buyout.Text))
            {
                if (!int.TryParse(Buyout.Text, out int amount) || amount <= price || amount > 900000)
                    throw new ArgumentException("买断价须高于起拍价且不超过 900000，也可留空。");
                buyout = amount;
            }
            if (!int.TryParse(Reputation.Text, out reputation) || reputation < 0)
                throw new ArgumentException("最低声誉请填写非负整数。");
        }
        return new(category, weapon, element, Ephemera.SelectedIndex == 1, damage, quirk,
            price, buyout, reputation, Exposure.SelectedIndex == 1, Note.Text.Trim());
    }

    private async void Submit(object sender, RoutedEventArgs e)
    {
        if (_sending) return;
        if (!_market.Connected) { Feedback.Text = "请先在账号设置登录 Warframe Market。"; return; }
        LichListing listing;
        try { listing = ReadListing(); }
        catch (ArgumentException ex) { Feedback.Text = ex.Message; return; }

        var account = _market.AccountName;
        var category = listing.Category;
        var price = listing.Start == listing.Buyout ? $"直接出售 {listing.Start}p"
            : $"起拍 {listing.Start}p　" + (listing.Buyout is int value ? $"买断 {value}p" : "不设买断价") + $"　最低声誉 {listing.Reputation}";
        var summary = $"{AccountLabel(account)}\n{category.Name}　·　{category.Weapons[listing.Weapon]}\n" +
            $"{LichCategory.Elements[listing.Element]} {listing.Damage}%　{(listing.Ephemera ? "有幻纹" : "无幻纹")}　怪癖 {category.Quirks[listing.Quirk]}\n" +
            $"{price}　{(listing.Hidden ? "隐藏" : "公开")}" +
            (listing.Note.Length > 0 ? $"\n描述　{listing.Note}" : "");
        if (AppDialog.Show(this, summary + "\n\n确认提交到 Warframe Market？", "确认上架玄骸",
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        if (!_market.Connected || account != _market.AccountName)
        { Feedback.Text = "市场账号已变更，请重新核对。"; return; }

        _sending = true;
        IsEnabled = false;
        Feedback.Text = "正在提交到 Warframe Market…";
        try
        {
            await _market.ListLichAsync(listing);
            _sending = false;
            DialogResult = true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        { Feedback.Text = ex.Message; }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or OperationCanceledException or System.Text.Json.JsonException)
        { Feedback.Text = "未能确认上架结果，请先检查我的拍卖，避免重复提交。"; }
        finally { _sending = false; IsEnabled = true; }
    }
}

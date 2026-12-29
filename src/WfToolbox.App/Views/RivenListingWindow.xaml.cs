using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using WfToolbox.App.Services;
using ComboBox = System.Windows.Controls.ComboBox;
using TextBox = System.Windows.Controls.TextBox;

namespace WfToolbox.App.Views;

public partial class RivenListingWindow : Window
{
    private readonly RivenAnalyzerService _riven;
    private readonly MarketOrdersView _market;
    private readonly List<(ComboBox Attr, TextBox Value)> _rows = [];
    private bool _sending;

    internal RivenListingWindow(RivenAnalyzerService riven, MarketOrdersView market, string weapon, int rank,
        (RivenAttrEntry? Attr, string Value)[] inputs, RivenCardDetails details = default)
    {
        InitializeComponent();
        _riven = riven;
        _market = market;
        Account.Text = market.Connected
            ? (StreamerModeState.IsEnabled ? "Warframe Market　·　已登录（直播隐藏）" : $"Warframe Market　·　{market.AccountName}")
            : "未登录，请先在账号设置登录 Warframe Market";
        Rank.ItemsSource = Enumerable.Range(0, 9);
        Rank.SelectedIndex = rank;
        Mastery.Text = details.Mastery?.ToString() ?? "";
        Rolls.Text = details.Rolls?.ToString() ?? "";
        Polarity.ItemsSource = RivenCardDetails.Choices;
        Polarity.SelectedItem = details.Polarity;
        Weapon.Text = weapon;
        foreach (var input in inputs)
        {
            var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
            var value = new TextBox { Height = 32, Width = 163, Style = (Style)FindResource("DarkInput"), Text = input.Value };
            DockPanel.SetDock(value, Dock.Right);
            var attr = new ComboBox { Height = 32, DisplayMemberPath = "NameZh", Margin = new Thickness(0, 0, 8, 0) };
            row.Children.Add(value);
            row.Children.Add(attr);
            Rows.Children.Add(row);
            _rows.Add((attr, value));
        }
        RefreshAttributes();
        for (int i = 0; i < inputs.Length; i++)
        {
            var (attr, value) = _rows[i];
            if (inputs[i].Attr is { Slug.Length: > 0 } a && attr.Items.Contains(a)) attr.SelectedItem = a;
            attr.SelectionChanged += (_, _) => RefreshNames();
            value.TextChanged += (_, _) => RefreshNames();
        }
        Weapon.TextChanged += (_, _) => RefreshAttributes();
        Suggestions.SelectionChanged += (_, _) =>
        {
            if (Suggestions.SelectedItem is string name) ModName.Text = name;
        };
        RefreshNames();
        if (rank < 0 && SelectedWeapon() is { } w && MainWindow.ReadStats(_rows, out var stats) == null)
        {
            Rank.SelectedIndex = riven.GradeStats(w, stats).DetectedRank;
            Feedback.Text = "Mod 等级为推算值，请对照卡面核实。";
        }
        Sale.SelectionChanged += (_, _) =>
        {
            BuyoutPanel.Visibility = Sale.SelectedIndex == 1 ? Visibility.Visible : Visibility.Hidden;
            PriceLabel.Text = Sale.SelectedIndex == 1 ? "起拍价（白金）" : "售价（白金）";
        };
        Closing += (_, e) => e.Cancel = _sending;
    }

    private RivenWeaponEntry? SelectedWeapon()
    {
        return _riven.FindEditorWeapon(Weapon.Text);
    }

    private void RefreshAttributes()
    {
        var weapon = SelectedWeapon();
        var options = _riven.EditorAttributes(weapon);
        foreach (var (attr, _) in _rows)
        {
            var old = attr.SelectedItem as RivenAttrEntry;
            attr.ItemsSource = options;
            attr.SelectedItem = old != null && options.Contains(old) ? old : options[0];
        }
    }

    private void RefreshNames()
    {
        var old = Suggestions.SelectedItem as string;
        if (old == ModName.Text) ModName.Clear();
        Suggestions.ItemsSource = MainWindow.ReadStats(_rows, out var stats) == null
            ? RivenListing.Names(stats.Where(s => !s.IsCurse).Select(s => s.Attr).ToArray()).Distinct().ToArray() : Array.Empty<string>();
        if (Suggestions.Items.Count > 0 && ModName.Text.Length == 0)
            Suggestions.SelectedIndex = old != null && Suggestions.Items.Contains(old) ? Suggestions.Items.IndexOf(old) : 0;
    }

    private void DragHeader(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed) DragMove();
    }

    private async void Submit(object sender, RoutedEventArgs e)
    {
        if (_sending) return;
        if (!_market.Connected) { Feedback.Text = "请先在账号设置登录 Warframe Market。"; return; }
        var weapon = SelectedWeapon();
        if (weapon == null) { Feedback.Text = "请填写可唯一匹配的武器名称。"; return; }
        var error = MainWindow.ReadStats(_rows, out var stats);
        if (error != null) { Feedback.Text = error; return; }
        if (stats.Any(s => !double.IsFinite(s.Val) || s.Attr.Unit == "multiply" && s.Val <= -100))
        { Feedback.Text = "请核对词条数值，派系倍率必须大于零。"; return; }
        var name = ModName.Text.Trim();
        if (!System.Text.RegularExpressions.Regex.IsMatch(name, "^[A-Za-z]+(-[A-Za-z]+)?$"))
        { Feedback.Text = "请填写卡面上的裂罅 Mod 名称，不含武器名称。"; return; }
        if (!int.TryParse(Mastery.Text, out int mr) || mr is < 8 or > 16 || Rank.SelectedIndex < 0 ||
            !int.TryParse(Rolls.Text, out int rolls) || rolls < 0 || Polarity.SelectedItem is not BuildPolarity polarity)
        { Feedback.Text = "请核对精通段位（8–16）、Mod 等级、循环次数和极性。"; return; }
        if (!int.TryParse(Price.Text, out int start) || start is < 1 or > 900000)
        { Feedback.Text = "请填写 1–900000 的整数白金价格。"; return; }
        int? buyout = Sale.SelectedIndex == 0 ? start : null;
        if (Sale.SelectedIndex == 1 && !string.IsNullOrWhiteSpace(Buyout.Text))
        {
            if (!int.TryParse(Buyout.Text, out int amount) || amount <= start || amount > 900000)
            { Feedback.Text = "一口价须高于起拍价且不超过 900000。"; return; }
            buyout = amount;
        }
        var listing = new RivenListing(weapon.Slug, name, mr, Rank.SelectedIndex, rolls, polarity.Title.ToLowerInvariant(),
            stats, start, buyout, Note.Text.Trim());
        string price = buyout == start ? $"一口价 {start}p" : $"起拍 {start}p　" + (buyout == null ? "无一口价" : $"一口价 {buyout}p");
        var summary = string.Join("\n", stats.Select(s => $"{s.Attr.NameZh}　" + (s.Attr.Unit == "multiply"
            ? $"×{1 + s.Val / 100:0.####}" : $"{s.Val:+0.##;-0.##}{(s.Attr.Unit == "percent" ? "%" : "")}")));
        var account = _market.AccountName;
        if (AppDialog.Show(this,
            $"{account}　·　{weapon.NameZh} {name}\n{summary}\n段位 {mr}　等级 {listing.Rank}　循环 {rolls}　{polarity.Title}\n{price}\n\n请确认紫卡属性、数值、等级和极性，是否确认上架？",
            "确认上架紫卡", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        if (!_market.Connected || account != _market.AccountName) { Feedback.Text = "市场账号已变更，请重新确认。"; return; }
        _sending = true;
        IsEnabled = false;
        try
        {
            await _market.ListRivenAsync(listing);
            _sending = false;
            DialogResult = true;
        }
        catch (InvalidOperationException ex) { Feedback.Text = ex.Message; }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or OperationCanceledException or System.Text.Json.JsonException)
        { Feedback.Text = "未能确认上架结果，请先检查我的拍卖，避免重复提交。"; }
        finally { _sending = false; IsEnabled = true; }
    }
}

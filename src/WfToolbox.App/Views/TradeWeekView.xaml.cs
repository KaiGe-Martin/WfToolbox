using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using WfToolbox.App.Services;

namespace WfToolbox.App.Views;

public partial class TradeWeekView : System.Windows.Controls.UserControl
{
    private IReadOnlyList<TradeDay> _days = [];
    private DateTime _start;
    public int DayCount { get; set; } = 7;
    public double? LastAveragePrice
    {
        get
        {
            var week = _days.Where(d => d.Date >= _start.AddDays(DayCount - 7)).ToArray();
            return week.Length == 0 ? null : MarketTradeWeek.Average(week);
        }
    }

    public TradeWeekView() => InitializeComponent();

    private int _request;

    public async Task LoadQuoteAsync(MarketService market, MarketItemEntry item, int? suggestedRank, Action<MarketPriceResult?> showOffers,
        MarketWatchItem? spec = null, MarketPriceResult? capturedQuote = null)
    {
        int request = ++_request;
        var today = DateTime.UtcNow.Date;
        void Show(IReadOnlyList<TradeDay> days, MarketSellOrder? offer, string message) =>
            Display(days, today.AddDays(-DayCount), offer?.Platinum ?? 0, offer?.Rank, message);

        Show([], null, "正在查询历史成交…");
        var quotes = capturedQuote == null
            ? market.FetchTopPriceAsync(item, item.MaxRank.HasValue ? suggestedRank : null, spec,
                priority: MarketRequestPriority.Interactive, forceRefresh: true)
            : Task.FromResult<MarketPriceResult?>(capturedQuote);
        var history = market.FetchTradeHistoryAsync(item.Slug);
        var res = await quotes;
        if (request != _request) return;
        showOffers(res);
        var json = await history;
        if (request != _request) return;
        var offer = res?.TopOrders.FirstOrDefault();
        var comparable = offer ?? new MarketSellOrder { Rank = spec?.Rank ?? (item.MaxRank.HasValue ? suggestedRank ?? 0 : null),
            Subtype = spec?.Subtype, AmberStars = spec?.Amber, CyanStars = spec?.Cyan, Charges = spec?.Charges };
        ShowHistory(json, today, comparable, offer?.PerTrade > 1 ? 0 : offer?.Platinum ?? 0);
    }

    internal void ShowHistory(string? json, DateTime today, MarketSellOrder comparable, int lowest)
    {
        var start = today.AddDays(-DayCount);
        try
        {
            var days = json == null ? [] : MarketTradeWeek.Parse(json, today, comparable, DayCount);
            Display(days, start, lowest, comparable.Rank, json == null ? "历史行情暂不可用" : $"近 {DayCount} 日暂无同规格成交");
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            Display([], start, 0, null, "历史行情格式暂不支持");
        }
    }

    public void Display(IReadOnlyList<TradeDay> days, DateTime start, int lowest, int? rank, string empty)
    {
        Heading.Text = $"近 {DayCount} 日成交参考";
        _days = days;
        _start = start;
        Chart.Visibility = days.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        Detail.Text = Dates.Text = "";
        Verdict.Foreground = (System.Windows.Media.Brush)FindResource("AccentCyan");
        if (days.Count == 0)
        {
            Verdict.Text = empty;
            Chart.Children.Clear();
            return;
        }
        var average = MarketTradeWeek.Average(days);
        var diff = (lowest / average - 1) * 100;
        Verdict.Text = lowest <= 0 ? "历史成交走势" : Math.Abs(diff) < 0.05 ? "最低卖价与均价持平"
            : diff > 0 ? $"高于均价 {diff:0.#}% · 可等降价" : $"低于均价 {-diff:0.#}% · 可考虑买入";
        Verdict.Foreground = (System.Windows.Media.Brush)FindResource(lowest <= 0 ? "TextSecondary" : diff > 0 ? "AccentGold" : "AccentGreen");
        Detail.Text = $"{(lowest > 0 ? $"最低 {lowest}p  ·  " : "")}成交均价 {average:0.##}p  ·  成交量 {days.Sum(d => (long)d.Volume)}" +
            (rank.HasValue ? $"  ·  等级 {rank}" : "");
        Dates.Text = $"{start:MM/dd} — {start.AddDays(DayCount - 1):MM/dd} UTC  ·  有成交 {days.Count} 天";
        Draw();
    }

    private void Chart_SizeChanged(object sender, SizeChangedEventArgs e) => Draw();

    private void Draw()
    {
        Chart.Children.Clear();
        if (_days.Count == 0 || Chart.ActualWidth < 8) return;
        double min = _days.Min(d => d.Price), max = _days.Max(d => d.Price);
        var stroke = (System.Windows.Media.Brush)FindResource("AccentCyan");
        double lastX = 0, lastY = 0;
        DateTime? lastDay = null;
        foreach (var day in _days)
        {
            double x = 3 + (day.Date - _start).Days * (Chart.ActualWidth - 6) / (DayCount - 1);
            double y = max == min ? 25 : 45 - 40 * (day.Price - min) / (max - min);
            if (lastDay == day.Date.AddDays(-1))
                Chart.Children.Add(new Line { X1 = lastX, Y1 = lastY, X2 = x, Y2 = y, Stroke = stroke, StrokeThickness = 2 });
            var dot = new Ellipse { Width = 6, Height = 6, Fill = stroke, ToolTip = $"{day.Date:MM/dd} · {day.Price:0.##}p · 成交量 {day.Volume}" };
            Canvas.SetLeft(dot, x - 3); Canvas.SetTop(dot, y - 3);
            Chart.Children.Add(dot);
            (lastX, lastY, lastDay) = (x, y, day.Date);
        }
    }
}

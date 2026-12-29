using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using WfToolbox.App.Services;
using RewardQuote = WfToolbox.App.Services.RelicOverlayService.RewardQuote;
using Rectangle = System.Drawing.Rectangle;
using Brushes = System.Windows.Media.Brushes;

namespace WfToolbox.App.Views;

// 同一透明层承载整批价格牌，避免为每格创建一个系统窗口。
internal sealed class ScreenQuoteGridWindow : Window
{
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr hwnd, int index, int value);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);

    private readonly Canvas _canvas = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly CancellationTokenSource _stop = new();
    private long _until;

    internal ScreenQuoteGridWindow()
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = ShowActivated = false;
        Content = _canvas;
        _timer.Tick += (_, _) =>
        {
            if (Environment.TickCount64 >= _until || GetAsyncKeyState(0x1B) < 0) Close();
        };
        Closed += (_, _) => { _timer.Stop(); _stop.Cancel(); };
    }

    internal static Rectangle[] Layout(IReadOnlyList<ScreenQuoteHit> hits, Rectangle selection, Rectangle screen)
    {
        var names = hits.Select(h => new Rectangle(h.Bounds.X + selection.Left, h.Bounds.Y + selection.Top, h.Bounds.Width, h.Bounds.Height)).ToArray();
        int unit = names.Select(r => r.Height).Order().ElementAt(names.Length / 2);
        int width = Math.Clamp(unit * 4, 176, 290);
        static int Mid(Rectangle r) => r.Left + r.Width / 2;
        var cards = new Rectangle[names.Length];
        for (int i = 0; i < names.Length; i++)
        {
            var r = names[i];
            var row = names.Where(o => Math.Abs(o.Bottom - r.Bottom) <= unit / 2).OrderBy(Mid).ToArray();
            int gap = row.Zip(row.Skip(1), (a, b) => Mid(b) - Mid(a)).DefaultIfEmpty(width + 20).Min();
            // 赋能背包的物品边框约为列距的 89%，报价卡两侧再留出间隙。
            int limit = hits[i].Item.Tags.Contains("arcane_enhancement")
                ? Math.Min(210, (int)(gap * .84)) : Math.Max(96, gap - 20);
            int w = Math.Min(screen.Width, Math.Min(width, Math.Max(1, limit)));
            int h = (int)Math.Round(w * .53);
            int x = Math.Clamp(Mid(r) - w / 2, screen.Left, screen.Right - w);
            int y = row.Min(o => o.Top) - h - 6;
            if (y < screen.Top) y = row.Max(o => o.Bottom) + 6;
            cards[i] = new Rectangle(x, Math.Clamp(y, screen.Top, screen.Bottom - h), w, h);
        }
        return cards;
    }

    internal async Task ShowQuotesAsync(IReadOnlyList<ScreenQuoteHit> hits, Rectangle selection, MarketService market, AccountMasteryService mastery, LocalInventoryService inventory)
    {
        var boxes = Layout(hits, selection, System.Windows.Forms.Screen.FromRectangle(selection).Bounds);
        var area = boxes.Aggregate(Rectangle.Union);
        var hwnd = new WindowInteropHelper(this).EnsureHandle();
        SetWindowLong(hwnd, -20, GetWindowLong(hwnd, -20) | 0x08000000 | 0x20); // 不抢焦点、鼠标穿透
        SetWindowPos(hwnd, IntPtr.Zero, area.X, area.Y, area.Width, area.Height, 0x14);
        var dpi = VisualTreeHelper.GetDpi(this);
        Width = area.Width / dpi.DpiScaleX;
        Height = area.Height / dpi.DpiScaleY;
        var template = (DataTemplate)FindResource("RewardQuoteCard");
        var rewards = hits.Select(h => new RewardQuote(h.Item, null, market.IsPartVaulted(h.Item),
            mastery.IsEquipmentMasteredForPart(h.Item.NameEn), null, PricePending: true)).ToArray();
        var stocks = hits.Select(h => inventory.ScreenStockText(h.Item)).ToArray();
        var sources = hits.Select(h => inventory.ScreenRelicSources(h.Item)).ToArray();
        var presenters = new ContentPresenter[hits.Count];
        void DisplayCards(int[] indices)
        {
            var cards = RelicOverlayService.BuildOverlayCards(indices.Select(i => rewards[i]).ToArray(), gridQuote: true);
            for (int j = 0; j < indices.Length; j++)
            {
                cards[j].CardWidth = 250;
                cards[j].RecommendBadge = stocks[indices[j]];
                cards[j].GridRelics = sources[indices[j]];
                presenters[indices[j]].Content = cards[j];
            }
        }
        var all = Enumerable.Range(0, hits.Count).ToArray();
        for (int i = 0; i < hits.Count; i++)
        {
            var rect = boxes[i];
            var card = new Viewbox
            {
                Width = rect.Width / dpi.DpiScaleX, Height = rect.Height / dpi.DpiScaleY,
                Child = presenters[i] = new ContentPresenter { ContentTemplate = template }
            };
            Canvas.SetLeft(card, (rect.Left - area.Left) / dpi.DpiScaleX);
            Canvas.SetTop(card, (rect.Top - area.Top) / dpi.DpiScaleY);
            _canvas.Children.Add(card);
        }
        DisplayCards(all);
        Show();
        SetWindowPos(hwnd, IntPtr.Zero, area.X, area.Y, area.Width, area.Height, 0x14);
        _until = Environment.TickCount64 + 45000;
        _timer.Start();
        using var slots = new SemaphoreSlim(6);
        await Task.WhenAll(all.GroupBy(i => hits[i].Item.Slug).Select(async group =>
        {
            await slots.WaitAsync(_stop.Token);
            try
            {
                if (_stop.IsCancellationRequested) return;
                var item = hits[group.First()].Item;
                var quote = await market.FetchTopPriceAsync(item, token: _stop.Token, priority: MarketRequestPriority.High);
                if (quote == null && !_stop.IsCancellationRequested && !MarketHttp.IsRateLimited)
                    quote = await market.FetchTopPriceAsync(item, token: _stop.Token, priority: MarketRequestPriority.High, forceRefresh: true);
                if (_stop.IsCancellationRequested) return;
                foreach (var i in group)
                    rewards[i] = rewards[i] with { Price = quote, PricePending = false };
                DisplayCards(group.ToArray());
            }
            catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
            finally { slots.Release(); }
        }));
        if (_stop.IsCancellationRequested) return;
        _until = Environment.TickCount64 + 15000;
    }
}

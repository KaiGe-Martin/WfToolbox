using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows;
using WfToolbox.App.Models;
using WfToolbox.App.Views;

namespace WfToolbox.App.Services;

/// <summary>
/// 内置核桃助手：监听 EE.log 裂隙选奖信号自动截取 1~4 奖励格并弹出价格/杜卡德/精通提示卡
/// 衍生并致谢上游开源项目 WFCD/WFInfo (Apache License 2.0)
/// </summary>
public class RelicOverlayService
{
    [DllImport("user32.dll")]
    private static extern bool GetClientRect(IntPtr window, out RECT rect);

    [DllImport("user32.dll")]
    private static extern bool ClientToScreen(IntPtr window, ref POINT point);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    private readonly AppSettings _settings;
    private readonly EeLogWatcherService _logWatcher;
    private readonly LocalOcrService _ocr;
    private readonly MarketService _market;
    private readonly AccountMasteryService _mastery;
    private readonly LocalInventoryService _inventory;
    private readonly RelicRewardOverlayWindow _overlayWindow;
    private readonly ConcurrentDictionary<string, (MarketPriceResult Price, DateTime CachedUtc)> _priceCache = new(StringComparer.OrdinalIgnoreCase);

    private bool _wasRewardOpen;
    private int _scanSession;
    private int _prepared;

    public RelicOverlayService(
        AppSettings settings,
        EeLogWatcherService logWatcher,
        LocalOcrService ocr,
        MarketService market,
        AccountMasteryService mastery,
        LocalInventoryService inventory,
        RelicRewardOverlayWindow overlayWindow)
    {
        _settings = settings;
        _logWatcher = logWatcher;
        _ocr = ocr;
        _market = market;
        _mastery = mastery;
        _inventory = inventory;
        _overlayWindow = overlayWindow;

        _logWatcher.StateUpdated += OnLogStateUpdated;
        _logWatcher.DetectionRaised += ev =>
        {
            if (_settings.EnableRelicAutoOverlay && (ev.Kind is "FissureStarted" or "RelicRewardPreparing") &&
                Interlocked.Exchange(ref _prepared, 1) == 0)
            {
                _ = Task.Run(() =>
                {
                    try { ScreenTextOcr.Prepare(); }
                    catch (Exception ex) { Debug.WriteLine($"Relic OCR warmup failed: {ex.Message}"); }
                });
            }
        };
    }

    private void OnLogStateUpdated()
    {
        bool nowOpen = _logWatcher.IsRelicRewardOpen;
        if (nowOpen == _wasRewardOpen) return;
        _wasRewardOpen = nowOpen;
        int session = Interlocked.Increment(ref _scanSession);

        if (nowOpen && _settings.EnableRelicAutoOverlay)
        {
            int count = _logWatcher.RelicRewardCount;
            _ = Task.Run(() => ScanRewardsAsync(session, count));
        }
        else if (!nowOpen)
        {
            _ = _overlayWindow.Dispatcher.InvokeAsync(() =>
            {
                if (session == Volatile.Read(ref _scanSession)) _overlayWindow.HideOverlay();
            });
        }
    }

    private bool IsCurrent(int session) => session == Volatile.Read(ref _scanSession)
        && _settings.EnableRelicAutoOverlay;

    private async Task ScanRewardsAsync(int session, int expectedCount)
    {
        try
        {
            if (!TryGetGameClient(out var rect)) return;

            double pitch = GetSlotPitch(rect);
            var band = GetRewardNameBand(rect, pitch);
            MarketItemEntry?[] best = [];
            var quotes = new Dictionary<string, Task<MarketPriceResult?>>(StringComparer.OrdinalIgnoreCase);

            for (int attempt = 0; attempt < 6 && IsCurrent(session); attempt++)
            {
                if (!WhisperAlertService.IsWarframeInForeground())
                {
                    await Task.Delay(200);
                    continue;
                }
                int liveCount = _logWatcher.RelicRewardCount;
                if (liveCount is >= 2 and <= 4) expectedCount = liveCount;

                var captureBand = attempt >= 2 ? GetRewardNameBand(rect, pitch, wider: true) : band;
                using var capture = LocalOcrService.CaptureScreenRegion(captureBand);
                var slots = MatchRewardSlots(ScreenTextOcr.ReadWithBounds(capture), captureBand.Width, pitch, expectedCount);
                int targetSlots = expectedCount > 0 ? expectedCount : slots.Length;
                if ((attempt == 2 || attempt == 5) && slots.Count(item => item != null) < targetSlots)
                {
                    var fallback = await ReadWindowsRewardSlotsAsync(capture, pitch, expectedCount, slots);
                    if (fallback.Count(item => item != null) > slots.Count(item => item != null))
                        slots = fallback;
                }
                if (!IsCurrent(session)) return;

                int found = slots.Count(item => item != null);
                if (found > best.Count(item => item != null))
                {
                    bool first = best.Length == 0;
                    best = slots;
                    foreach (var item in best.OfType<MarketItemEntry>().DistinctBy(item => item.Slug))
                    {
                        if (!quotes.ContainsKey(item.Slug))
                            quotes[item.Slug] = GetRewardPriceAsync(item);
                    }
                    await PublishCardsAsync(session, rect, pitch, best, quotes, first, allowRecommendations: found == best.Length);
                }
                if (found == slots.Length && (expectedCount == 0 || slots.Length == expectedCount)) break;
                if (attempt < 5) await Task.Delay(attempt < 2 ? 150 : 250);
            }

            if (best.Length == 0 || !IsCurrent(session)) return;
            while (IsCurrent(session))
            {
                var pending = quotes.Values.Where(quote => !quote.IsCompleted).ToArray();
                await PublishCardsAsync(session, rect, pitch, best, quotes, first: false,
                    allowRecommendations: expectedCount == 0 || best.All(item => item != null));
                if (pending.Length == 0) break;
                await Task.WhenAny(pending);
            }
        }
        catch (Exception ex) { Debug.WriteLine($"Relic reward capture failed: {ex.Message}"); }
    }

    public void ShowPreviewDemo(Rectangle rect) =>
        _overlayWindow.ShowCards(BuildOverlayCards(PreviewRewards), rect.Left + rect.Width / 2.0,
            rect.Top + rect.Height * 0.512, GetSlotPitch(rect), autoHideSeconds: 9);

    internal void PreparePreview() => _overlayWindow.PreparePreview(BuildOverlayCards(PreviewRewards));

    internal sealed record RewardQuote(MarketItemEntry Item, MarketPriceResult? Price, bool Vaulted, bool Mastered,
        OverlayInventoryHint? Stock, bool PricePending = false);

    private static readonly RewardQuote[] PreviewRewards =
    [
        PreviewReward("Garuda Prime 系统 蓝图", 65, 30, 31.8, 4, vaulted: false, mastered: true),
        PreviewReward("Sevagoth Prime 机体 蓝图", 100, 20, 24.6, 2, vaulted: false, mastered: false),
        PreviewReward("侍刃 Prime 刀刃", 65, 8, 9, 4, vaulted: true, mastered: true),
        PreviewReward("布莱顿 Prime 枪管", 25, 2, 2.2, 1, vaulted: true, mastered: false)
    ];

    private static RewardQuote PreviewReward(string name, int ducats, int platinum, double average, int owned, bool vaulted, bool mastered) =>
        new(new MarketItemEntry { NameZh = name, Ducats = ducats, Vaulted = vaulted },
            new MarketPriceResult { LowestPlatinum = platinum, Top5AvgPlatinum = average },
            vaulted, mastered, new OverlayInventoryHint(owned, 0, null));

    private static double GetSlotPitch(Rectangle rect) => Math.Min(rect.Height * (242.0 / 1080), rect.Width / 4.0);

    private static Rectangle GetRewardNameBand(Rectangle rect, double pitch, bool wider = false)
    {
        int width = (int)Math.Round(pitch * 4);
        int top = (int)Math.Round(rect.Height * (wider ? 0.350 : 0.371));
        int bottom = (int)Math.Round(rect.Height * (wider ? 0.446 : 0.429));
        return new Rectangle(rect.Left + (rect.Width - width) / 2, rect.Top + top, width, bottom - top);
    }

    private MarketItemEntry?[] MatchRewardSlots(IReadOnlyList<OcrLineItem> lines, int width, double pitch, int expectedCount)
    {
        if (expectedCount is >= 2 and <= 4) return MatchLayout(expectedCount).Items;

        var candidates = new[] { MatchLayout(2), MatchLayout(3), MatchLayout(4) };
        var best = candidates
            .OrderByDescending(c => c.Count)
            .ThenBy(c => c.Count > 0 ? c.Error / c.Count : double.MaxValue)
            .ThenBy(c => c.Items.Length)
            .First();
        return best.Items;

        (MarketItemEntry?[] Items, int Count, double Error) MatchLayout(int count)
        {
            var items = new MarketItemEntry?[count];
            double error = 0;
            for (int i = 0; i < count; i++)
            {
                double center = width / 2.0 + (i - (count - 1) / 2.0) * pitch;
                var labels = lines.Where(line => Math.Abs(TextCenter(line) - center) < pitch * 0.39)
                    .OrderBy(line => line.Bounds.Top).ThenBy(line => line.Bounds.Left).ToArray();
                items[i] = MatchRewardLines(labels.Select(label => label.Text));
                if (items[i] != null)
                    error += labels.Min(label => Math.Abs(TextCenter(label) - center));
            }
            return (items, items.Count(item => item != null), error);
        }
        static double TextCenter(OcrLineItem line) => line.Bounds.Left + line.Bounds.Width / 2.0;
    }

    private async Task<MarketItemEntry?[]> ReadWindowsRewardSlotsAsync(
        Bitmap capture, double pitch, int expectedCount, MarketItemEntry?[] recognized)
    {
        int count = recognized.Length;
        if (expectedCount == 0 && recognized.All(item => item == null))
        {
            var raw = await _ocr.RecognizeBitmapAsync(capture);
            recognized = MatchRewardSlots(raw, capture.Width, pitch, expectedCount);
            count = recognized.Length;
        }

        var result = (MarketItemEntry?[])recognized.Clone();
        for (int i = 0; i < count; i++)
        {
            if (result[i] != null) continue;
            double center = capture.Width / 2.0 + (i - (count - 1) / 2.0) * pitch;
            int inset = Math.Max(1, (int)Math.Round(pitch * 0.02));
            int left = (int)Math.Round(center - pitch / 2) + inset;
            int right = (int)Math.Round(center + pitch / 2) - inset;
            using var crop = capture.Clone(Rectangle.FromLTRB(left, 0, right, capture.Height), capture.PixelFormat);
            var lines = await _ocr.RecognizeBitmapAsync(crop);
            result[i] = MatchRewardLines(lines.Select(line => line.Text));
        }
        return result;
    }

    private MarketItemEntry? MatchRewardLines(IEnumerable<string> lines)
    {
        var names = lines.ToArray();
        return _market.MatchFromOcrText(string.Join(" ", names))
            ?? names.Select(_market.MatchFromOcrText).FirstOrDefault(item => item != null);
    }

    private async Task<MarketPriceResult?> GetRewardPriceAsync(MarketItemEntry item)
    {
        if (_priceCache.TryGetValue(item.Slug, out var cached) && DateTime.UtcNow - cached.CachedUtc < TimeSpan.FromMinutes(15))
            return cached.Price;

        var price = await _market.FetchTopPriceAsync(item);
        if (price != null)
            _priceCache[item.Slug] = (price, DateTime.UtcNow);
        return price;
    }

    private async Task PublishCardsAsync(int session, Rectangle rect, double pitch, MarketItemEntry?[] slots,
        Dictionary<string, Task<MarketPriceResult?>> quotes, bool first, bool allowRecommendations)
    {
        var rewards = slots.Select(item =>
        {
            if (item == null) return null;
            var price = quotes[item.Slug];
            return new RewardQuote(item, price.IsCompletedSuccessfully ? price.Result : null, _market.IsPartVaulted(item),
                _mastery.IsEquipmentMasteredForPart(item.NameEn), _inventory.HasSnapshot ? _inventory.GetOverlayHint(item) : null,
                PricePending: !price.IsCompleted);
        }).ToArray();
        var cards = BuildOverlayCards(rewards, allowRecommendations);

        await _overlayWindow.Dispatcher.InvokeAsync(() =>
        {
            if (!IsCurrent(session)) return;
            if (first) _overlayWindow.ShowCards(cards, rect.Left + rect.Width / 2.0, rect.Top + rect.Height * 0.512, pitch);
            else _overlayWindow.UpdateCards(cards, rect.Left + rect.Width / 2.0, rect.Top + rect.Height * 0.512, pitch);
        });
    }

    internal static List<RelicOverlayCardVm> BuildOverlayCards(IReadOnlyList<RewardQuote?> results, bool allowRecommendations = true, bool gridQuote = false)
    {
        bool allPriced = !gridQuote && allowRecommendations && results.All(r => r == null || r.Price != null);
        int maxPlat = results.Max(r => r?.Price?.LowestPlatinum ?? 0);
        int maxDucats = results.Max(r => r?.Item.Ducats ?? 0);
        var cards = new List<RelicOverlayCardVm>();
        foreach (var reward in results)
        {
            if (reward == null)
            {
                cards.Add(new RelicOverlayCardVm { CardVisibility = Visibility.Hidden });
                continue;
            }
            var (it, pr, vaulted, mastered, invHint, pricePending) = reward;
            int plat = pr?.LowestPlatinum ?? 0;
            bool isBestPlat = allPriced && plat == maxPlat && plat >= 10;
            bool isBestDucat = allPriced && maxPlat < 10 && it.Ducats == maxDucats && maxDucats > 0;
            bool urgentSet = !string.IsNullOrEmpty(invHint?.UrgentSetHint);

            string badge = isBestPlat
                ? (urgentSet ? "🔥 最高白金 · 差1凑套" : "🔥 最高白金推荐")
                : (urgentSet ? invHint!.UrgentSetHint! : (isBestDucat ? "最高杜卡德推荐" : "候选奖励"));
            string borderHex = isBestPlat ? "#EF4444" : (urgentSet ? "#10B981" : (isBestDucat ? "#E5B85C" : "#2D3B52"));
            string badgeHex = isBestPlat ? "#F87171" : (urgentSet ? "#34D399" : (isBestDucat ? "#FBBF24" : "#94A3B8"));
            double? ratio = plat > 0 && (!gridQuote || it.Ducats > 0) ? Math.Round((double)it.Ducats / plat, 1) : null;

            if (gridQuote)
            {
                badge = "市场参考价";
                borderHex = "#5A98B7";
                badgeHex = "#7DD3FC";
            }

            string ownedText = invHint == null
                ? "待同步"
                : (invHint.CraftedOrFoundry > 0
                    ? $"{invHint.TradableOwned} (+{invHint.CraftedOrFoundry}造)"
                    : $"{invHint.TradableOwned} 件");
            string ownedColor = invHint == null
                ? "#94A3B8"
                : (invHint.TradableOwned == 0 && invHint.CraftedOrFoundry == 0 ? "#FBBF24" : "#34D399");

            cards.Add(new RelicOverlayCardVm
            {
                IsGridQuote = gridQuote,
                ShowPartStatus = !gridQuote || it.IsDucatPrimeEquipmentPart,
                PartNameZh = it.NameZh,
                PlatinumText = plat > 0 ? $"{plat} p" : pricePending ? "查价中" : "暂无报价",
                PlatinumIconVisibility = plat > 0 ? Visibility.Visible : Visibility.Collapsed,
                DucatBadgeVisibility = isBestDucat && !urgentSet ? Visibility.Visible : Visibility.Collapsed,
                NoQuoteText = pricePending ? "正在查询市场价格" :
                    gridQuote && pr == null ? "查询失败" :
                    gridQuote && plat > 0 ? $"均价 {pr!.Top5AvgPlatinum:0.#}p" : "暂无市场报价",
                DucatsText = gridQuote && it.Ducats == 0 ? "—" : $"{it.Ducats}",
                OwnedStockText = ownedText,
                OwnedStockColorHex = ownedColor,
                Ratio = ratio,
                AveragePriceText = pr is { LowestPlatinum: > 0 } ? $"均价 {pr.Top5AvgPlatinum:0.#}p" : "",
                RecommendBadge = badge,
                IsVaulted = vaulted,
                IsMastered = mastered,
                BorderHex = borderHex,
                BadgeColorHex = badgeHex,
                BorderWidth = (isBestPlat || urgentSet || isBestDucat) ? 2.0 : 1.2
            });
        }
        return cards;
    }

    private static bool TryGetGameClient(out Rectangle rect)
    {
        var hwnd = WhisperAlertService.ForegroundGameWindow();
        var origin = new POINT();
        if (hwnd != IntPtr.Zero && GetClientRect(hwnd, out var client) &&
            client.Right >= 800 && client.Bottom > 0 && ClientToScreen(hwnd, ref origin))
        {
            rect = new Rectangle(origin.X, origin.Y, client.Right, client.Bottom);
            return true;
        }
        rect = Rectangle.Empty;
        return false;
    }
}

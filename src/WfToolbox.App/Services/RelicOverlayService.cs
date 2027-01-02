using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing;
using System.IO;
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

    private volatile RelicRound? _round;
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

        _logWatcher.RelicChanged += OnRoundChanged;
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

    private void OnRoundChanged(RelicRound? next)
    {
        var previous = _round;
        _round = next;
        if (previous?.Id != next?.Id)
        {
            if (previous != null)
            {
                if (_settings.EnableRelicAutoOverlay) TraceRound(previous.Id, "closed");
                _ = _overlayWindow.Dispatcher.InvokeAsync(() => _overlayWindow.HideOverlay());
            }
            if (next != null && _settings.EnableRelicAutoOverlay)
                _ = Task.Run(() => ScanRewardsAsync(next.Id));
        }
        if (next != null && _settings.EnableRelicAutoOverlay)
            TraceRound(next.Id, $"{next.Signal} estimatedLag={next.AgeMs}ms wait={Math.Max(0, next.ScanAt - Environment.TickCount64)}ms");
    }

    private static readonly object TimingLock = new();

    private static void TraceRound(int id, string detail)
    {
        try
        {
            lock (TimingLock)
            {
                var file = new FileInfo(Path.Combine(AppPaths.ConfigDir, "relic-scan-timing.log"));
                if (file.Exists && file.Length > 256 * 1024) file.Delete();
                File.AppendAllText(file.FullName, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} #{id} {detail}{Environment.NewLine}");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Debug.WriteLine(ex.Message); }
    }

    private bool IsCurrent(int id) => _round is { } round && id == round.Id &&
        _settings.EnableRelicAutoOverlay && Environment.TickCount64 < round.EndAt;

    private async Task ScanRewardsAsync(int session)
    {
        bool shown = false;
        int fullScans = 0, slotScans = 0, windowsPasses = 0;
        try
        {
            var best = new RewardSlots();
            var matches = new Dictionary<string, MarketItemEntry?>();
            var quotes = new Dictionary<string, Task<MarketPriceResult?>>(StringComparer.OrdinalIgnoreCase);
            long scanStart = 0;
            int attempts = 0, completed = 0, probes = 0;
            bool confirmed = false;
            bool loggedNotForeground = false;
            while (_round is { } round && IsCurrent(session))
            {
                long now = Environment.TickCount64;
                if (now < round.ScanAt) { await Task.Delay(80); continue; }
                if (!TryGetGameClient(out var rect))
                {
                    if (shown)
                    {
                        shown = false;
                        await _overlayWindow.Dispatcher.InvokeAsync(() =>
                        {
                            if (_round?.Id == session) _overlayWindow.HideOverlay();
                        });
                    }
                    if (!loggedNotForeground)
                    {
                        TraceRound(session, "game not foreground (waiting)");
                        loggedNotForeground = true;
                    }
                    await Task.Delay(200);
                    continue;
                }
                loggedNotForeground = false;
                if (scanStart == 0 || (round.Confirmed && !confirmed && !shown && now - scanStart >= 6000))
                    scanStart = now;
                confirmed = round.Confirmed;
                int expected = confirmed ? _logWatcher.RelicRewardCount : 0;
                double pitch = GetSlotPitch(rect);
                bool changed = false;
                bool complete = best.Complete(expected);
                long elapsed = now - scanStart;
                bool canContinueLateProbe = !shown && now < round.EndAt - 1200;
                if (!complete && (elapsed < 8000 || canContinueLateProbe))
                {
                    int widenLevel = !shown && attempts >= 4 ? 2 : attempts >= 2 ? 1 : 0;
                    var band = GetRewardNameBand(rect, pitch, widenLevel);
                    int missing = best.SingleMissing(expected);
                    if (missing >= 0) band = SlotBounds(band, pitch, best.Items.Length, missing);
                    using var capture = LocalOcrService.CaptureScreenRegion(band);
                    if (probes++ == 0) TraceRound(session, "first capture");
                    // 淡入阶段先看名称带有没有文字边缘。每四帧强制识别一次，兼容低对比主题。
                    if (!confirmed && !shown && probes % 4 != 0 && !HasTextEdges(capture))
                    {
                        await Task.Delay(60);
                        continue;
                    }
                    attempts++;
                    var lines = ScreenTextOcr.ReadWithBounds(capture);
                    int layout = missing >= 0 ? 1 : expected;
                    if (missing >= 0) slotScans++; else fullScans++;
                    var rawSlots = MatchRewardSlots(lines, band.Width, pitch, layout, matches);
                    var slots = rawSlots;
                    if (!IsCurrent(session)) return;
                    // 首帧刚识别到部件名即异步预热 WFM 查价，避免浮窗弹出后才开始查价。
                    foreach (var item in rawSlots.OfType<MarketItemEntry>())
                        if (!IsForma(item) && !quotes.ContainsKey(item.Slug)) quotes[item.Slug] = GetRewardPriceAsync(item);
                    if (best.Items.Length == slots.Length && expected > 0)
                        for (int i = 0; i < slots.Length; i++) slots[i] ??= best.Items[i];
                    if (missing >= 0)
                    {
                        var frame = (MarketItemEntry?[])best.Items.Clone();
                        frame[missing] = rawSlots[0];
                        slots = frame;
                    }
                    if (!IsCurrent(session)) return;
                    if (!WhisperAlertService.IsWarframeInForeground())
                    {
                        await Task.Delay(200);
                        continue;
                    }
                    changed = best.Add(slots, expected, allowSingle: attempts >= 4, instantHighConfidence: true);
                    bool canShowNow = !shown && best.Items.Any(item => item != null && !IsForma(item));
                    // 避免在淡入空帧过早跑慢速 Windows OCR，且绝不阻塞已有部件的首屏秒弹；
                    // 仅在（1）已弹出但缺格，或（2）尚未弹出且已到 1.8s / 局部识别但不足弹出时再补漏。
                    bool shouldRunWindowsOcr = !canShowNow && windowsPasses < 4 && rawSlots.Any(item => item == null) &&
                        ((shown && attempts >= 2) ||
                         (!shown && (elapsed >= 1800 || (attempts >= 3 && rawSlots.Any(item => item != null)))));
                    if (shouldRunWindowsOcr)
                    {
                        windowsPasses++;
                        var winRaw = await ReadWindowsRewardSlotsAsync(capture, pitch, layout, rawSlots, session);
                        if (!IsCurrent(session)) return;
                        var winSlots = winRaw;
                        if (missing >= 0)
                        {
                            var frame = (MarketItemEntry?[])best.Items.Clone();
                            frame[missing] = winRaw[0];
                            winSlots = frame;
                        }
                        foreach (var item in winRaw.OfType<MarketItemEntry>())
                            if (!IsForma(item) && !quotes.ContainsKey(item.Slug)) quotes[item.Slug] = GetRewardPriceAsync(item);
                        if (WhisperAlertService.IsWarframeInForeground())
                        {
                            slots = winSlots;
                            if (best.Add(slots, expected, allowSingle: attempts >= 4, instantHighConfidence: true))
                                changed = true;
                        }
                    }
                    if (changed || attempts == 1 || (attempts <= 3 && slots.Any(item => item != null)))
                        TraceRound(session, $"ocr #{attempts} +{Environment.TickCount64 - scanStart}ms expected={expected} slots={string.Join("|", slots.Select(item => item?.Slug ?? "-"))}");
                }

                if (changed)
                {
                    foreach (var item in best.Items.OfType<MarketItemEntry>())
                        if (!IsForma(item) && !quotes.ContainsKey(item.Slug)) quotes[item.Slug] = GetRewardPriceAsync(item);
                }
                int ready = quotes.Values.Count(q => q.IsCompleted);
                bool hasPublishable = best.Items.Any(item => item != null && !IsForma(item));
                if ((changed || completed != ready || (!shown && hasPublishable)) && (shown || hasPublishable))
                {
                    completed = ready;
                    bool recommend = best.Complete(expected);
                    if (await PublishCardsAsync(session, rect, pitch, best.Items, quotes, !shown, recommend))
                        shown = true;
                }
                int delayMs = !shown && elapsed < 2500 ? 60
                    : !complete && elapsed >= 6000 ? 450
                    : !complete ? 200
                    : 150;
                await Task.Delay(delayMs);
            }
            TraceRound(session, shown ? "finished" : "no match");
        }
        catch (Exception ex) { TraceRound(session, $"scan error {ex.GetType().Name}"); }
        finally
        {
            if (fullScans > 0) TraceRound(session, $"full={fullScans} single={slotScans} windowsPasses={windowsPasses}");
            if (shown) await _overlayWindow.Dispatcher.InvokeAsync(() =>
            {
                if (_round?.Id == session) _overlayWindow.HideOverlay();
            });
        }
    }

    internal static bool HasTextEdges(Bitmap band)
    {
        int edges = 0;
        int dx = Math.Max(1, band.Width / 320);
        for (int y = 1; y < band.Height; y += Math.Max(1, band.Height / 24))
        {
            var previous = band.GetPixel(0, y);
            for (int x = dx; x < band.Width; x += dx)
            {
                var pixel = band.GetPixel(x, y);
                if (Math.Abs(pixel.R - previous.R) + Math.Abs(pixel.G - previous.G) +
                    Math.Abs(pixel.B - previous.B) > 85 && ++edges >= 6) return true;
                previous = pixel;
            }
        }
        return false;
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

    private static Rectangle GetRewardNameBand(Rectangle rect, double pitch, int widenLevel = 0)
    {
        int width = Math.Min(rect.Width, (int)Math.Round(pitch * 4));
        (double topRatio, double bottomRatio) = widenLevel switch
        {
            >= 2 => (0.320, 0.480),
            1 => (0.350, 0.446),
            _ => (0.371, 0.429)
        };
        int top = (int)Math.Round(rect.Height * topRatio);
        int bottom = (int)Math.Round(rect.Height * bottomRatio);
        return new Rectangle(rect.Left + (rect.Width - width) / 2, rect.Top + top, Math.Max(4, width), Math.Max(4, bottom - top));
    }

    private MarketItemEntry?[] MatchRewardSlots(IReadOnlyList<OcrLineItem> lines, int width, double pitch,
        int expectedCount, Dictionary<string, MarketItemEntry?>? matches = null)
    {
        matches ??= new();
        if (expectedCount is >= 1 and <= 4) return MatchLayout(expectedCount).Items;

        var candidates = new[] { MatchLayout(2), MatchLayout(3), MatchLayout(4) };
        var best = candidates
            .OrderByDescending(c => c.Count)
            .ThenBy(c => c.Count > 0 ? c.Error / c.Count : double.MaxValue)
            .ThenBy(c => c.Items.Length)
            .First();
        if (best.Count == 0 && lines.Count > 0)
        {
            var solo = MatchLayout(1);
            if (solo.Count > 0) return solo.Items;
        }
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
                if (labels.Length == 0) continue;
                var key = string.Join(Environment.NewLine, labels.Select(label => label.Text));
                if (!matches.TryGetValue(key, out var match))
                    matches[key] = match = MatchRewardLines(labels.Select(label => label.Text));
                items[i] = match;
                if (items[i] != null)
                    error += labels.Min(label => Math.Abs(TextCenter(label) - center));
            }
            return (items, items.Count(item => item != null), error);
        }
        static double TextCenter(OcrLineItem line) => line.Bounds.Left + line.Bounds.Width / 2.0;
    }

    internal static Rectangle SlotBounds(Rectangle band, double pitch, int count, int index)
    {
        double center = band.Width / 2.0 + (index - (count - 1) / 2.0) * pitch;
        int inset = Math.Max(1, (int)Math.Round(pitch * 0.02));
        int left = (int)Math.Round(center - pitch / 2) + inset;
        int right = (int)Math.Round(center + pitch / 2) - inset;
        return new Rectangle(band.Left + left, band.Top, right - left, band.Height);
    }

    private async Task<MarketItemEntry?[]> ReadWindowsRewardSlotsAsync(
        Bitmap capture, double pitch, int expectedCount, MarketItemEntry?[] recognized, int session)
    {
        int count = recognized.Length;
        if (expectedCount == 0 && recognized.All(item => item == null))
        {
            var raw = await _ocr.RecognizeBitmapAsync(capture);
            recognized = MatchRewardSlots(raw, capture.Width, pitch, expectedCount);
            if (recognized.All(item => item == null)) return recognized;
            count = recognized.Length;
        }

        var result = (MarketItemEntry?[])recognized.Clone();
        for (int i = 0; i < count; i++)
        {
            if (!IsCurrent(session)) break;
            if (result[i] != null) continue;
            var bounds = new Rectangle(0, 0, capture.Width, capture.Height);
            if (capture.Width > pitch) bounds = SlotBounds(bounds, pitch, count, i);
            bounds.Intersect(new Rectangle(0, 0, capture.Width, capture.Height));
            if (bounds.Width < 4 || bounds.Height < 4) continue;
            using var crop = capture.Clone(bounds, capture.PixelFormat);
            var lines = await _ocr.RecognizeBitmapAsync(crop);
            result[i] = MatchRewardLines(lines.Select(line => line.Text));
        }
        return result;
    }

    private MarketItemEntry? MatchRewardLines(IEnumerable<string> lines)
    {
        var names = lines.ToArray();
        var text = string.Join(" ", names);
        return MatchForma(text) ?? _market.MatchFromOcrText(text)
            ?? names.Select(_market.MatchFromOcrText).FirstOrDefault(item => item != null);
    }

    internal static MarketItemEntry? MatchForma(string text) => MarketService.NormalizeForCompare(text) switch
    {
        "forma蓝图" or "formablueprint" =>
            new() { Slug = "forma_blueprint", NameZh = "Forma 蓝图", NameEn = "Forma Blueprint" },
        "2xformablueprint" or "2formablueprint" or "formablueprint2" or "formablueprintx2" or
        "2xforma蓝图" or "2forma蓝图" or "forma蓝图2" or "forma蓝图x2" =>
            new() { Slug = "forma_blueprint_x2", NameZh = "Forma 蓝图 ×2", NameEn = "2X Forma Blueprint" },
        _ => null
    };

    private static bool IsForma(MarketItemEntry item) => item.Slug is "forma_blueprint" or "forma_blueprint_x2";

    private async Task<MarketPriceResult?> GetRewardPriceAsync(MarketItemEntry item)
    {
        if (_priceCache.TryGetValue(item.Slug, out var cached) && DateTime.UtcNow - cached.CachedUtc < TimeSpan.FromMinutes(15))
            return cached.Price;

        var price = await _market.FetchTopPriceAsync(item, priority: MarketRequestPriority.Relic);
        if (price != null)
            _priceCache[item.Slug] = (price, DateTime.UtcNow);
        return price;
    }

    private async Task<bool> PublishCardsAsync(int session, Rectangle rect, double pitch, MarketItemEntry?[] slots,
        Dictionary<string, Task<MarketPriceResult?>> quotes, bool first, bool allowRecommendations)
    {
        var rewards = slots.Select(item =>
        {
            if (item == null) return null;
            if (IsForma(item)) return new RewardQuote(item, null, false, false, null);
            var price = quotes[item.Slug];
            return new RewardQuote(item, price.IsCompletedSuccessfully ? price.Result : null, _market.IsPartVaulted(item),
                _mastery.IsEquipmentMasteredForPart(item.NameEn), _inventory.HasSnapshot ? _inventory.GetOverlayHint(item) : null,
                PricePending: !price.IsCompleted);
        }).ToArray();
        var cards = BuildOverlayCards(rewards, allowRecommendations);

        bool published = false;
        await _overlayWindow.Dispatcher.InvokeAsync(() =>
        {
            if (!IsCurrent(session) || !WhisperAlertService.IsWarframeInForeground()) return;
            if (first || !_overlayWindow.IsVisible)
            {
                _overlayWindow.ShowCards(cards, rect.Left + rect.Width / 2.0, rect.Top + rect.Height * 0.512, pitch, autoHideSeconds: 15);
                TraceRound(session, "shown");
            }
            else _overlayWindow.UpdateCards(cards, rect.Left + rect.Width / 2.0, rect.Top + rect.Height * 0.512, pitch);
            published = _overlayWindow.IsVisible;
        });
        return published;
    }

    internal static List<RelicOverlayCardVm> BuildOverlayCards(IReadOnlyList<RewardQuote?> results, bool allowRecommendations = true, bool gridQuote = false)
    {
        bool allPriced = !gridQuote && allowRecommendations && results.All(r => r == null || IsForma(r.Item) || r.Price != null);
        int maxPlat = results.Max(r => r?.Price?.LowestPlatinum ?? 0);
        int maxDucats = results.Max(r => r?.Item.Ducats ?? 0);
        var cards = new List<RelicOverlayCardVm>();
        foreach (var reward in results)
        {
            if (reward == null || (!gridQuote && IsForma(reward.Item)))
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

using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using WfToolbox.App.Models;
using WfToolbox.App.Services;

namespace WfToolbox.App.Views;

public partial class MainWindow
{
    private static readonly string[] QuoteRefinements = ["intact", "exceptional", "flawless", "radiant"];
    private static readonly TimeSpan ManualQuoteCooldown = TimeSpan.FromHours(1);
    private readonly InventoryQuoteService _inventoryQuotes = new(Path.Combine(AppPaths.ConfigDir, "inventory-prices.json"));
    private readonly CancellationTokenSource _inventoryQuoteLifetime = new();
    private DateTimeOffset _nextInventoryQuotes = DateTimeOffset.MinValue;
    private DateTimeOffset _quoteResumeAt;
    private Task? _quoteJob;
    private bool _quoteReady, _manualQuotes, _priorityChanged, _quoteRelicsFirst, _quoteBadgesDirty, _quoteSortDirty;
    private int _quoteCount, _quoteProcessed, _quoteFailed;
    private string _quoteMessage = "";

    private async Task LoadInventoryQuotesAsync()
    {
        var cache = await Task.Run(_inventoryQuotes.LoadAsync);
        _inventoryQuotes.Update(cache.Quotes);
        _inventoryQuotes.LastManualRefresh = cache.LastManualRefresh;
        _inventoryQuotes.LastCompletedRefresh = cache.LastCompletedRefresh != default
            ? cache.LastCompletedRefresh
            : cache.Quotes.Select(q => q.CheckedAt).DefaultIfEmpty().Max();
        _quoteReady = true;
        _quoteBadgesDirty = _quoteSortDirty = cache.Quotes.Length > 0;
    }

    internal void StopInventoryQuotes() => _inventoryQuoteLifetime.Cancel();

    private void TickInventoryQuotes()
    {
        var now = DateTimeOffset.UtcNow;
        if (_quoteReady && _quoteJob?.IsCompleted != false && _settings.InventorySyncEnabled && _inventory.HasSnapshot && now >= _nextInventoryQuotes)
            StartInventoryQuotes(manual: false);

        if (!Page1.IsVisible && !Page13.IsVisible) return;
        if (_quoteBadgesDirty)
        {
            _quoteBadgesDirty = false;
            RefreshVisiblePriceBadges();
        }
        if (_quoteSortDirty && _quoteJob?.IsCompleted != false)
        {
            _quoteSortDirty = false;
            if (InvSortCombo.SelectedIndex == 4) InvalidateInventoryPage();
            if (PlannerSort.SelectedIndex == 4) InvalidatePlannerPage();
        }
        UpdateQuoteStatus(now);
    }

    private void InventoryQuote_Click(object sender, RoutedEventArgs e)
    {
        var now = DateTimeOffset.UtcNow;
        if (!_quoteReady)
            _quoteMessage = "正在读取上次查价缓存。";
        else if (!_settings.InventorySyncEnabled || !_inventory.HasSnapshot)
            _quoteMessage = "请先同步或导入本机库存。";
        else if (now - _inventoryQuotes.LastManualRefresh < ManualQuoteCooldown)
            _quoteMessage = "查价间隔未到。";
        else
        {
            _inventoryQuotes.LastManualRefresh = now;
            _ = _inventoryQuotes.SaveAsync();
            _quoteRelicsFirst = ReferenceEquals(sender, PlannerQuoteButton);
            if (_quoteJob?.IsCompleted == false)
            {
                _manualQuotes = _priorityChanged = true;
                _quoteMessage = "已优先刷新当前页面。";
            }
            else StartInventoryQuotes(manual: true);
        }
        UpdateQuoteStatus(now);
    }

    private void UpdateQuoteStatus(DateTimeOffset now)
    {
        string status = _quoteMessage;
        if (_manualQuotes && _quoteJob?.IsCompleted == false)
            status = _quoteResumeAt > now
                ? $"市场限流，{Math.Ceiling((_quoteResumeAt - now).TotalSeconds):0} 秒后继续 · {_quoteProcessed}/{_quoteCount}"
                : status == "查价间隔未到。"
                    ? $"正在查价，请勿重复操作 · {_quoteProcessed}/{_quoteCount}"
                    : $"查价中 · {_quoteProcessed}/{_quoteCount}";
        else if (status == "查价间隔未到。")
        {
            double minutes = (_inventoryQuotes.LastManualRefresh + ManualQuoteCooldown - now).TotalMinutes;
            status = minutes > 0 ? $"查价较频繁，{Math.Ceiling(minutes):0} 分钟后可再次刷新。" : "";
        }
        if (status.Length == 0 && _inventoryQuotes.LastCompletedRefresh is var refreshed && refreshed != default)
            status = $"上次查价 {refreshed.ToLocalTime():MM-dd HH:mm}";
        PlannerQuoteStatus.Text = status;
        InvQuoteStatus.Text = !_manualQuotes && _quoteJob?.IsCompleted == false
            ? $"查价中 · {_quoteProcessed}/{_quoteCount}"
            : status;
    }

    private void StartInventoryQuotes(bool manual)
    {
        var now = DateTimeOffset.UtcNow;
        _nextInventoryQuotes = now + InventoryQuoteService.RefreshInterval;
        _manualQuotes = manual;
        _priorityChanged = manual;
        _quoteResumeAt = default;
        _quoteProcessed = _quoteFailed = 0;
        _quoteMessage = "";

        var items = _inventory.PrimeParts.Where(p => p.TradableCount > 0).Select(p => new InventoryQuoteKey(p.Slug))
            .Concat(_inventory.PrimeSets.Where(s => s.TradableSetCount > 0 && s.SetSlug != null)
                .Select(s => new InventoryQuoteKey(s.SetSlug!)))
            .Concat(_inventory.ModsAndArcanes.Where(m => m.Count > 0)
                .Select(m => new InventoryQuoteKey(m.Slug, m.MaxRank.HasValue ? m.Rank : null)))
            .Concat(_inventory.Relics.Where(r => r.Total > 0).SelectMany(RelicsToQuote));

        var pending = items.Where(k => !string.IsNullOrEmpty(k.Slug)).Distinct()
            .Where(key => !_inventoryQuotes.TryGet(key, out var quote) ||
                now - quote.CheckedAt >= (manual ? ManualQuoteCooldown : InventoryQuoteService.RefreshInterval))
            .GroupBy(k => k.Slug).Select(g => g.ToArray()).ToList();
        _quoteCount = pending.Count;
        if (pending.Count == 0)
        {
            if (manual) _quoteMessage = "现有行情仍在有效期内。";
            return;
        }
        _quoteJob = RunInventoryQuotesAsync(pending, _inventoryQuoteLifetime.Token);
    }

    private async Task RunInventoryQuotesAsync(List<InventoryQuoteKey[]> pending, CancellationToken token)
    {
        await Dispatcher.Yield(DispatcherPriority.Background);
        try
        {
            int consecutiveFailures = 0;
            var nextSave = DateTimeOffset.UtcNow.AddMinutes(1);
            while (pending.Count > 0 && _settings.InventorySyncEnabled)
            {
                token.ThrowIfCancellationRequested();
                if (_priorityChanged)
                {
                    _priorityChanged = false;
                    var visible = (_quoteRelicsFirst ? PlannerCards.Items : InvCardsItemsControl.Items)
                        .OfType<InventoryCardVm>().Select(card => card.Slug).ToHashSet();
                    pending = pending.OrderBy(keys => !visible.Contains(keys[0].Slug))
                        .ThenBy(keys => _quoteRelicsFirst != keys.Any(k => k.Subtype != null)).ToList();
                }
                long started = Environment.TickCount64;
                var keys = pending[0].Where(k => !_inventoryQuotes.TryGet(k, out var cached) ||
                    DateTimeOffset.UtcNow - cached.CheckedAt >= ManualQuoteCooldown).ToArray();
                try
                {
                    if (keys.Length > 0)
                    {
                        var (quotes, retry) = await InventoryQuoteService.FetchAsync(keys, token);
                        if (retry is { } delay)
                        {
                            _quoteResumeAt = DateTimeOffset.UtcNow + delay;
                            await Task.Delay(delay, token);
                            continue;
                        }
                        _inventoryQuotes.Update(quotes);
                        _quoteBadgesDirty = true;
                    }
                    consecutiveFailures = 0;
                }
                catch (Exception ex) when (!token.IsCancellationRequested &&
                    ex is HttpRequestException or OperationCanceledException or JsonException or InvalidOperationException or KeyNotFoundException)
                {
                    _quoteFailed++;
                    if (++consecutiveFailures >= 3)
                    {
                        _nextInventoryQuotes = DateTimeOffset.UtcNow.AddMinutes(15);
                        if (_manualQuotes) _quoteMessage = "市场暂不可用，已保存已查报价，稍后继续。";
                        return;
                    }
                }
                pending.RemoveAt(0);
                _quoteProcessed++;
                if (DateTimeOffset.UtcNow >= nextSave)
                {
                    await _inventoryQuotes.SaveAsync();
                    nextSave = DateTimeOffset.UtcNow.AddMinutes(1);
                }
                if (pending.Count > 0)
                {
                    var delayMs = (_manualQuotes ? 1000 : 4000) - (Environment.TickCount64 - started);
                    if (delayMs > 0) await Task.Delay((int)delayMs, token);
                }
                await Dispatcher.Yield(DispatcherPriority.Background);
            }
            if (_settings.InventorySyncEnabled && pending.Count == 0 && _quoteFailed == 0)
                _inventoryQuotes.LastCompletedRefresh = DateTimeOffset.UtcNow;
            if (_manualQuotes)
                _quoteMessage = !_settings.InventorySyncEnabled ? "库存同步已关闭，已停止查价。" : _quoteFailed > 0
                    ? $"已查 {_quoteProcessed - _quoteFailed} 项，{_quoteFailed} 项暂未更新。"
                    : "";
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally
        {
            _quoteResumeAt = default;
            _quoteSortDirty = true;
            await _inventoryQuotes.SaveAsync();
        }
    }

    private IEnumerable<InventoryQuoteKey> RelicsToQuote(RelicStock relic)
    {
        if (_market.FindByEnglishName(relic.Name + " Relic") is not { } item) yield break;
        var counts = new[] { relic.Intact, relic.Exceptional, relic.Flawless, relic.Radiant };
        for (int i = 0; i < counts.Length; i++)
            if (counts[i] > 0) yield return new InventoryQuoteKey(item.Slug, Subtype: QuoteRefinements[i]);
    }

    private decimal? OwnInventoryPrice(string? slug, int? rank = null)
    {
        if (string.IsNullOrEmpty(slug)) return null;
        return _inventoryQuotes.TryGet(new(slug, rank), out var quote) ? quote.Price : _market.GetCachedLowestPlatinum(slug, rank);
    }

    private decimal? BestOwnedRelicPrice(RelicStock? stock) => stock == null ? null :
        RelicsToQuote(stock).Select(k => _inventoryQuotes.TryGet(k, out var quote) ? quote.Price : null).Max();

    private (decimal? Price, string Detail) OwnedRelicPrice(RelicStock? stock)
    {
        if (stock == null) return (null, "价格仅显示已持有的精炼度");
        var lines = new List<string>();
        decimal? highest = null;
        foreach (var key in RelicsToQuote(stock))
        {
            string refinement = Refinements[Array.IndexOf(QuoteRefinements, key.Subtype)];
            if (!_inventoryQuotes.TryGet(key, out var quote)) lines.Add($"{refinement}  待查价");
            else
            {
                lines.Add($"{refinement}  {(quote.Price is decimal price ? $"{price:0.##} 白金" : "暂无在线卖价")}{MinimumOrderText(quote)}  {quote.CheckedAt.ToLocalTime():MM-dd HH:mm}");
                if (quote.Price is decimal p && (highest == null || p > highest.Value)) highest = p;
            }
        }
        return (highest, string.Join('\n', lines));
    }

    private void RefreshVisiblePriceBadges()
    {
        if (Page1.IsVisible)
            foreach (var card in InvCardsItemsControl.Items.OfType<InventoryCardVm>())
                RefreshInventoryCardPrice(card);
        if (Page13.IsVisible)
            foreach (var card in PlannerCards.Items.OfType<PlannerCard>())
                RefreshPlannerCardPrice(card);
    }

    private void RefreshInventoryCardPrice(InventoryCardVm card)
    {
        int? rank = card.SuggestedRank;
        if (rank.HasValue && _market.FindBySlug(card.Slug)?.MaxRank == null) rank = null;
        string detail = _inventoryQuotes.TryGet(new(card.Slug, rank), out var quote)
            ? $"{(quote.Price.HasValue ? "在线卖单参考单价" : "暂无在线卖价")}{MinimumOrderText(quote)} · {quote.CheckedAt.ToLocalTime():MM-dd HH:mm}"
            : "在线卖单参考单价";
        card.UpdatePrice(OwnInventoryPrice(card.Slug, rank), detail);
    }

    private static string MinimumOrderText(InventoryQuote quote) =>
        quote.Price.HasValue && quote.PerTrade > 1 ? $" · {quote.PerTrade} 件起" : "";

    private void RefreshPlannerCardPrice(PlannerCard card)
    {
        var (price, detail) = OwnedRelicPrice(card.OwnedStock);
        card.UpdatePrice(price, detail);
    }
}

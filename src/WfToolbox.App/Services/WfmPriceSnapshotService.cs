using System.Collections.Concurrent;
using System.IO;
using System.Text.Json;
using WfToolbox.App.Models;

namespace WfToolbox.App.Services;

public sealed record WfmPriceSnapshotEntry(int LowestSell, DateTime UpdatedUtc);

public sealed record MasteryPlatinumQuote(
    bool IsBuyableWithPlatinum,
    bool IsAlreadyComplete,
    int MissingPartCount,
    int PricedMissingPartCount,
    int? EstimatedPlatinum,
    bool UsedSetPrice,
    string BadgeText,
    string TooltipText);

/// <summary>
/// 本地 Warframe Market 价格快照与限速后台刷新服务：
/// 1. 持久化至 config/wfm_price_snapshot.json，供「按白金」秒开排序；
/// 2. 监听 MarketService.PriceUpdated，日常查价与开核桃查价自动沉淀最新价格；
/// 3. 后台限速（约 2.7 次/秒）按需增量刷新未精通可交易装备的缺失部件报价。
/// </summary>
public sealed class WfmPriceSnapshotService
{
    private sealed class SnapshotFileModel
    {
        public DateTime UpdatedUtc { get; set; }
        public Dictionary<string, WfmPriceSnapshotEntry> Prices { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private readonly MarketService _market;
    private readonly string _snapshotPath;
    private readonly ConcurrentDictionary<string, WfmPriceSnapshotEntry> _prices = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _saveLock = new();
    private readonly SemaphoreSlim _refreshLock = new(1, 1);

    public DateTime? LastSnapshotUtc { get; private set; }
    public bool IsRefreshing { get; private set; }
    public int CachedCount => _prices.Count;

    public event Action? Updated;

    public WfmPriceSnapshotService(MarketService market, string? customSnapshotPath = null)
    {
        _market = market;
        _snapshotPath = customSnapshotPath ?? AppPaths.WfmPriceSnapshotFile;
        LoadFromDisk();

        _market.PriceUpdated += (slug, rank, lowest) =>
        {
            if (rank is null or 0 && !string.IsNullOrWhiteSpace(slug) && lowest is > 0)
            {
                RecordPrice(slug, lowest.Value, saveImmediately: false);
            }
        };
    }

    public void RecordPrice(string slug, int lowestSell, bool saveImmediately = false)
    {
        if (string.IsNullOrWhiteSpace(slug) || lowestSell <= 0) return;
        var now = DateTime.UtcNow;
        _prices[slug] = new WfmPriceSnapshotEntry(lowestSell, now);
        LastSnapshotUtc = now;
        if (saveImmediately) SaveToDisk();
    }

    public int? GetLowestSell(string? slug)
    {
        if (string.IsNullOrWhiteSpace(slug)) return null;
        if (_market.GetCachedLowestPlatinum(slug) is > 0 and var live)
            return live;
        return _prices.TryGetValue(slug, out var entry) && entry.LowestSell > 0 ? entry.LowestSell : null;
    }

    public bool IsFresh(string? slug, TimeSpan maxAge)
    {
        if (string.IsNullOrWhiteSpace(slug)) return true;
        return _prices.TryGetValue(slug, out var entry) &&
               entry.LowestSell > 0 &&
               (DateTime.UtcNow - entry.UpdatedUtc) < maxAge;
    }

    /// <summary>
    /// 计算某件未精通装备通过白金补齐缺件所需的总价。
    /// 若已拥有全部可交易部件则返回 0p；若全部缺失则比较「散件求和 vs 整套 _set」取更低价。
    /// </summary>
    public MasteryPlatinumQuote EvaluateEquipment(
        MasteryCatalogItem equip,
        string? setSlug,
        IReadOnlyList<EquipmentPartSlotInfo> slots,
        bool isOwnedBuilt)
    {
        // 1. 优先检查是否有直接可交易的整件成品（如集团武器、虚空商人武器、棱晶/亡魂/破坏者等）
        var directItem = _market.FindByEnglishName(equip.NameEn);
        bool hasDirectTradable = directItem != null &&
                                 !directItem.Tags.Any(t => t.Equals("relic", StringComparison.OrdinalIgnoreCase)) &&
                                 !directItem.Tags.Any(t => t.Equals("mod", StringComparison.OrdinalIgnoreCase));

        var nonResSlots = slots.Where(s => !s.IsResource).ToList();
        bool allSlotsTradable = nonResSlots.Count > 0 &&
                                nonResSlots.All(s => !string.IsNullOrWhiteSpace(s.PartSlug));

        if (!allSlotsTradable && !hasDirectTradable && string.IsNullOrWhiteSpace(setSlug))
        {
            return new MasteryPlatinumQuote(false, false, 0, 0, null, false, "", "");
        }

        if (isOwnedBuilt)
        {
            return new MasteryPlatinumQuote(
                true, true, 0, 0, 0, false,
                "已有成品 0p",
                "仓库已拥有成品装备，无需再花白金购买");
        }

        // 2. 整件可交易武器（无拆件）
        if (!allSlotsTradable && hasDirectTradable && directItem != null)
        {
            int? directPrice = GetLowestSell(directItem.Slug);
            return directPrice is > 0
                ? new MasteryPlatinumQuote(true, false, 1, 1, directPrice, true, $"{directPrice}p", $"WFM 整件参考价：{directPrice} 白金")
                : new MasteryPlatinumQuote(true, false, 1, 0, null, true, "待估价", "可白金直接购买（点击刷新白金估价获取最新价格）");
        }

        // 3. 拆件可交易装备（Prime / 特殊蓝图部件武器）
        var missingSlots = nonResSlots
            .Select(s => (Slot: s, Missing: Math.Max(0, s.RequiredCount - s.OwnedTotalForCraft)))
            .Where(x => x.Missing > 0)
            .ToList();

        if (missingSlots.Count == 0 && nonResSlots.Count > 0)
        {
            return new MasteryPlatinumQuote(
                true, true, 0, 0, 0, false,
                "部件已齐 0p",
                "所需可交易部件已全部集齐，可直接铸造");
        }

        int totalMissingPieces = missingSlots.Sum(x => x.Missing);
        int pricedPieces = 0;
        int partsSum = 0;
        var detailLines = new List<string>();
        bool allMissingPriced = true;

        foreach (var (slot, missing) in missingSlots)
        {
            int? unitPrice = GetLowestSell(slot.PartSlug);
            if (unitPrice is > 0)
            {
                pricedPieces += missing;
                partsSum += unitPrice.Value * missing;
                detailLines.Add($"• {slot.PartNameZh} ×{missing}：{unitPrice.Value * missing}p");
            }
            else
            {
                allMissingPriced = false;
                detailLines.Add($"• {slot.PartNameZh} ×{missing}：暂无报价");
            }
        }

        int totalRequiredPieces = nonResSlots.Sum(s => s.RequiredCount);
        bool missingAllPieces = totalMissingPieces >= totalRequiredPieces;
        int? setPrice = !string.IsNullOrWhiteSpace(setSlug) ? GetLowestSell(setSlug) : null;

        if (missingAllPieces && setPrice is > 0 && (!allMissingPriced || setPrice.Value <= partsSum))
        {
            return new MasteryPlatinumQuote(
                true, false, totalMissingPieces, totalMissingPieces, setPrice.Value, true,
                $"整套 {setPrice.Value}p",
                $"全部部件缺失，按 WFM 整套最低卖单估价：{setPrice.Value} 白金");
        }

        if (allMissingPriced && partsSum > 0)
        {
            string label = missingAllPieces ? $"整套 {partsSum}p" : $"补齐 {partsSum}p";
            return new MasteryPlatinumQuote(
                true, false, totalMissingPieces, pricedPieces, partsSum, false,
                label,
                $"仅计算当前缺失的 {totalMissingPieces} 个部件：\n" + string.Join("\n", detailLines));
        }

        if (setPrice is > 0 && missingAllPieces)
        {
            return new MasteryPlatinumQuote(
                true, false, totalMissingPieces, totalMissingPieces, setPrice.Value, true,
                $"整套 {setPrice.Value}p",
                $"WFM 整套最低卖单参考价：{setPrice.Value} 白金");
        }

        string partialTip = detailLines.Count > 0
            ? $"部分缺失部件暂无本地价格快照：\n{string.Join("\n", detailLines)}\n点击「刷新白金估价」获取最新价格。"
            : "点击「刷新白金估价」获取最新 WFM 报价。";
        string partialBadge = pricedPieces > 0 ? $"约 {partsSum}p+" : "待估价";
        return new MasteryPlatinumQuote(
            true, false, totalMissingPieces, pricedPieces, null, false,
            partialBadge, partialTip);
    }

    /// <summary>
    /// 后台限速增量刷新一批 WFM slug 的最低卖价（默认跳过 30 分钟内已刷新项）
    /// </summary>
    public async Task<int> RefreshSlugsAsync(
        IEnumerable<string> slugs,
        bool forceRefresh = false,
        Action<int, int>? onProgress = null,
        CancellationToken ct = default)
    {
        var maxAge = forceRefresh ? TimeSpan.Zero : TimeSpan.FromMinutes(30);
        var queue = slugs
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(s => forceRefresh || !IsFresh(s, maxAge))
            .ToList();

        if (queue.Count == 0)
        {
            onProgress?.Invoke(0, 0);
            return 0;
        }

        if (!await _refreshLock.WaitAsync(0, ct))
            return 0;

        IsRefreshing = true;
        int updated = 0;
        try
        {
            for (int i = 0; i < queue.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var slug = queue[i];
                var item = _market.FindBySlug(slug);
                if (item != null)
                {
                    var res = await _market.FetchTopPriceAsync(item, token: ct, priority: MarketRequestPriority.Background);
                    if (res is { LowestPlatinum: > 0 })
                    {
                        RecordPrice(slug, res.LowestPlatinum, saveImmediately: false);
                        updated++;
                    }
                }
                onProgress?.Invoke(i + 1, queue.Count);
                if ((i + 1) % 10 == 0)
                {
                    SaveToDisk();
                    Updated?.Invoke();
                }
                if (i + 1 < queue.Count)
                    await Task.Delay(360, ct);
            }
            SaveToDisk();
            Updated?.Invoke();
            return updated;
        }
        finally
        {
            IsRefreshing = false;
            _refreshLock.Release();
        }
    }

    public void SaveToDisk()
    {
        lock (_saveLock)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_snapshotPath)!);
                var model = new SnapshotFileModel
                {
                    UpdatedUtc = LastSnapshotUtc ?? DateTime.UtcNow,
                    Prices = new Dictionary<string, WfmPriceSnapshotEntry>(_prices, StringComparer.OrdinalIgnoreCase)
                };
                var json = JsonSerializer.Serialize(model, new JsonSerializerOptions { WriteIndented = false });
                var tmp = _snapshotPath + ".tmp";
                File.WriteAllText(tmp, json);
                File.Move(tmp, _snapshotPath, overwrite: true);
            }
            catch { }
        }
    }

    private void LoadFromDisk()
    {
        if (!File.Exists(_snapshotPath)) return;
        try
        {
            var model = JsonSerializer.Deserialize<SnapshotFileModel>(File.ReadAllText(_snapshotPath),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (model?.Prices == null) return;
            foreach (var (slug, entry) in model.Prices)
            {
                if (!string.IsNullOrWhiteSpace(slug) && entry.LowestSell > 0)
                    _prices[slug] = entry;
            }
            LastSnapshotUtc = model.UpdatedUtc == default ? File.GetLastWriteTimeUtc(_snapshotPath) : model.UpdatedUtc;
        }
        catch { }
    }
}

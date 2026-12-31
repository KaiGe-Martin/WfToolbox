using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.Json;
using WfToolbox.App.Models;

namespace WfToolbox.App.Services;

public class MasteryCatalogItem
{
    public string UniqueName { get; set; } = "";
    public string NameZh { get; set; } = "";
    public string NameEn { get; set; } = "";
    public string Category { get; set; } = "";
    public int MaxRank { get; set; } = 30;
    public bool IsSuitXpCurve { get; set; }
}

public class AccountEquipmentProgress
{
    public MasteryCatalogItem Item { get; set; } = new();
    public long CurrentXp { get; set; }
    public int CurrentRank { get; set; }
    public bool IsMastered => CurrentRank >= Item.MaxRank;
    public int XpPerRank => Item.IsSuitXpCurve ? 200 : 100;
    public int RemainingMasteryXp => Math.Max(0, (Item.MaxRank - CurrentRank) * XpPerRank);
    public string StatusBadge => IsMastered
        ? $"✅ 已精通 ({Item.MaxRank}级)"
        : (CurrentXp > 0 ? $"📈 升级中 ({CurrentRank}/{Item.MaxRank}级)" : "⬜ 未获取 / 0级");
}

/// <summary>
/// 解析本地《玩家GID.txt》与官方 getProfileViewingData.php?playerId={gid} 的真实账号精通明细服务
/// 严守低频按需同步原则，零游戏内存读取。
/// </summary>
public class AccountMasteryService
{
    private static readonly HttpClient Http = CreateClient();
    private readonly AppSettings _settings;
    private readonly List<MasteryCatalogItem> _catalog = new();
    private readonly Dictionary<string, long> _xpByUniqueName = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _masteredEnNames = new(StringComparer.OrdinalIgnoreCase);

    public string AccountGid { get; private set; } = "";
    public string DisplayName { get; private set; } = "";
    public int PlayerMasteryRank { get; private set; }
    public DateTime? LastSyncedLocalTime { get; private set; }
    public int TotalMasteredCount { get; private set; }
    public int TotalCatalogCount => _catalog.Count;
    public IReadOnlyList<MasteryCatalogItem> Catalog => _catalog;
    public long EstimatedMasteryXp { get; private set; }
    public bool HasMasteryXpEstimate { get; private set; }
    public long CurrentRankThresholdXp => GetRankThresholdXp(PlayerMasteryRank);
    public long NextRankThresholdXp => GetRankThresholdXp(PlayerMasteryRank + 1);
    public long RemainingXpToNextRank => Math.Max(0, NextRankThresholdXp - EstimatedMasteryXp);
    public double RankProgressPercent
    {
        get
        {
            long span = Math.Max(1, NextRankThresholdXp - CurrentRankThresholdXp);
            long gained = Math.Max(0, EstimatedMasteryXp - CurrentRankThresholdXp);
            return Math.Clamp(Math.Round(gained * 100.0 / span, 1), 0, 100);
        }
    }
    internal StandingSnapshot? Standing { get; private set; }
    private long _lastIntrinsicMasteryXp;
    private long _lastMissionMasteryXp;

    public event Action? Updated;

    public AccountMasteryService(AppSettings settings)
    {
        _settings = settings;
        if (settings.MasteryFavorites.Contains(SunMoonAlias, StringComparer.OrdinalIgnoreCase))
            settings.MasteryFavorites = settings.MasteryFavorites.Select(CanonicalEquipment).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        AccountGid = settings.PlayerAccountGid ?? "";
        LoadCatalog();
        LoadInitialProfileFromDisk();
    }

    private static HttpClient CreateClient()
    {
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            ConnectTimeout = TimeSpan.FromSeconds(12),
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            ConnectCallback = async (context, cancellationToken) =>
            {
                var addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, cancellationToken);
                var ordered = addresses.OrderBy(a => a.AddressFamily == AddressFamily.InterNetwork ? 0 : 1).ToArray();
                Exception? lastError = null;
                foreach (var addr in ordered)
                {
                    var socket = new Socket(addr.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                    try
                    {
                        await socket.ConnectAsync(addr, context.DnsEndPoint.Port, cancellationToken);
                        return new NetworkStream(socket, ownsSocket: true);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        socket.Dispose();
                        lastError = ex;
                    }
                }
                throw lastError ?? new SocketException((int)SocketError.HostUnreachable);
            }
        };
        var c = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(35) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("WfToolbox/2.0");
        return c;
    }

    internal const string SunMoonAlias = "/Lotus/Types/Friendly/PlayerControllable/Weapons/DuviriDualSwords";
    internal static string CanonicalEquipment(string key) =>
        string.Equals(key, SunMoonAlias, StringComparison.OrdinalIgnoreCase) ? SunMoonAlias + "Weapon" : key;

    private void LoadCatalog() => _catalog.AddRange(ReadCatalog());

    internal static List<MasteryCatalogItem> ReadCatalog()
    {
        var path = Path.Combine(AppPaths.DataDir, "mastery_catalog_zh.json");
        if (!File.Exists(path)) return [];
        try
        {
            var items = JsonSerializer.Deserialize<List<MasteryCatalogItem>>(File.ReadAllText(path),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? [];
            if (items.Any(x => x.UniqueName == SunMoonAlias + "Weapon"))
                items.RemoveAll(x => x.UniqueName == SunMoonAlias);
            return items;
        }
        catch { return []; }
    }

    private void LoadInitialProfileFromDisk()
    {
        // 优先加载最新同步缓存，否则自动加载项目根目录下的 玩家GID.txt
        string? target = null;
        if (File.Exists(AppPaths.CachedProfileFile))
            target = AppPaths.CachedProfileFile;
        else if (File.Exists(AppPaths.DefaultGidProfileFile))
            target = AppPaths.DefaultGidProfileFile;

        if (target != null)
        {
            try
            {
                var json = File.ReadAllText(target);
                if (ParseProfileJson(json, File.GetLastWriteTimeUtc(target)))
                {
                    LastSyncedLocalTime = File.GetLastWriteTime(target);
                }
            }
            catch { }
        }
    }

    public bool LoadFromCustomFile(string filePath, out string message)
    {
        message = "";
        if (!File.Exists(filePath))
        {
            message = "找不到指定的档案数据文件。";
            return false;
        }
        try
        {
            var json = File.ReadAllText(filePath);
            if (!ParseProfileJson(json, File.GetLastWriteTimeUtc(filePath)))
            {
                message = "文件格式无法解析：请确认其中包含 Results[0].LoadOutInventory.XPInfo JSON 数据。";
                return false;
            }
            File.WriteAllText(AppPaths.CachedProfileFile, json);
            LastSyncedLocalTime = DateTime.Now;
            Updated?.Invoke();
            message = $"成功导入账号 {DisplayName}（GID: {AccountGid}），共识别 {TotalMasteredCount} 件已满级精通装备！";
            return true;
        }
        catch (Exception ex)
        {
            message = $"解析失败：{ex.Message}";
            return false;
        }
    }

    internal static bool IsValidGid(string? input) => input?.Trim() is { Length: 24 } gid && gid.All(Uri.IsHexDigit);

    private readonly ProfileRefresh _refresh = new(DateTime.UtcNow);
    private bool _syncing;

    internal void CheckAutoRefresh(DateTime now)
    {
        var gid = AccountGid;
        if (!_syncing && now >= _settings.ProfileRetryUtc && _refresh.Due(now, gid, WhisperAlertService.IsWarframeInForeground))
            _ = SyncFromOfficialApiAsync(gid);
    }

    public async Task<(bool Ok, string Message)> SyncFromOfficialApiAsync(string gidInput)
    {
        var gid = (gidInput ?? "").Trim();
        if (!IsValidGid(gid))
        {
            return (false, "请输入有效的 24 位十六进制账号 GID（AccountId）。");
        }

        var now = DateTime.UtcNow;
        if (_syncing) return (false, "官网档案正在同步中。");
        if (now < _settings.ProfileRetryUtc)
            return (false, $"官网档案请求冷却中，请在 {_settings.ProfileRetryUtc.ToLocalTime():MM-dd HH:mm:ss} 后重试。");

        var previousGid = AccountGid;
        _syncing = true;
        _refresh.Requested(now);
        _settings.ProfileRetryUtc = now.AddSeconds(30);
        try
        {
            var url = $"https://api.warframe.com/cdn/getProfileViewingData.php?playerId={gid}";
            HttpResponseMessage? response = null;
            for (int attempt = 1; attempt <= 2; attempt++)
            {
                try
                {
                    response = await Http.GetAsync(url);
                    break;
                }
                catch (Exception ex) when (attempt < 2 && (ex is TaskCanceledException or HttpRequestException))
                {
                    await Task.Delay(1500);
                }
            }
            using var finalResponse = response!;
            _settings.ProfileRetryUtc = ProfileRefresh.ServerLimit(finalResponse, DateTime.UtcNow);
            if (!finalResponse.IsSuccessStatusCode)
            {
                AppPaths.SaveSettings(_settings);
                return (false, $"官网档案接口返回 {(int)finalResponse.StatusCode}，请稍后再试。");
            }
            var json = await finalResponse.Content.ReadAsStringAsync();
            if (AccountGid != previousGid) return (false, "当前账号已切换，已忽略旧档案。");
            if (!ParseProfileJson(json))
            {
                return (false, "官方接口返回数据为空或未包含 XPInfo，请核对 GID 是否正确。");
            }

            _settings.PlayerAccountGid = AccountGid;
            AppPaths.SaveSettings(_settings);
            File.WriteAllText(AppPaths.CachedProfileFile, json);
            LastSyncedLocalTime = DateTime.Now;
            Updated?.Invoke();
            return (true, $"同步成功！账号：{DisplayName}（段位 {PlayerMasteryRank}），已满级精通 {TotalMasteredCount}/{TotalCatalogCount} 件装备。");
        }
        catch (TaskCanceledException)
        {
            return (false, "连接官方档案接口超时（已自动重试）：请检查代理是否开启「系统代理 / TUN 模式」以覆盖 api.warframe.com，或在浏览器打开官方档案页保存为文本后使用本地导入。");
        }
        catch (Exception ex)
        {
            return (false, $"连接官方档案接口失败：{ex.Message}（若浏览器可访问官网，请开启系统代理或 TUN 模式后重试）");
        }
        finally { _syncing = false; }
    }

    public bool ParseProfileJson(string json, DateTime? readUtc = null)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (!root.TryGetProperty("Results", out var results) ||
            results.ValueKind != JsonValueKind.Array ||
            results.GetArrayLength() == 0)
        {
            return false;
        }

        var r0 = results[0];
        if (!r0.TryGetProperty("LoadOutInventory", out var inv) ||
            !inv.TryGetProperty("XPInfo", out var xpArr) ||
            xpArr.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        if (r0.TryGetProperty("AccountId", out var accObj) && accObj.TryGetProperty("$oid", out var oid))
        {
            AccountGid = oid.GetString() ?? AccountGid;
            if (!string.IsNullOrEmpty(AccountGid) && string.IsNullOrEmpty(_settings.PlayerAccountGid))
            {
                _settings.PlayerAccountGid = AccountGid;
            }
        }

        if (r0.TryGetProperty("DisplayName", out var dn))
            DisplayName = (dn.GetString() ?? "").Trim('\uE000', ' ');

        if (r0.TryGetProperty("PlayerLevel", out var pl) && pl.TryGetInt32(out var pli))
            PlayerMasteryRank = pli;

        Standing = StandingSnapshot.Read(r0, readUtc ?? DateTime.UtcNow);
        _lastIntrinsicMasteryXp = CalculateIntrinsicsMasteryXp(r0);
        _lastMissionMasteryXp = CalculateMissionsMasteryXp(r0);
        _xpByUniqueName.Clear();
        foreach (var entry in xpArr.EnumerateArray())
        {
            var it = entry.TryGetProperty("ItemType", out var itProp) ? itProp.GetString() : null;
            long xp = entry.TryGetProperty("XP", out var xpProp) && xpProp.TryGetInt64(out var xpi) ? xpi : 0;
            if (!string.IsNullOrEmpty(it))
            {
                RecordXp(it, xp);
            }
        }

        RebuildMasteredCache();
        return true;
    }

    /// <summary>
    /// 从本地全量库存快照（lastData.dat / inventory.json）同步最新 XPInfo 与段位，无需额外请求网络
    /// </summary>
    public bool UpdateFromInventoryElement(JsonElement invRoot)
    {
        if (!invRoot.TryGetProperty("XPInfo", out var xpArr) || xpArr.ValueKind != JsonValueKind.Array)
            return false;

        if (invRoot.TryGetProperty("PlayerLevel", out var pl) && pl.TryGetInt32(out var pli))
            PlayerMasteryRank = pli;

        long invIntrinsics = CalculateIntrinsicsMasteryXp(invRoot);
        if (invIntrinsics > 0) _lastIntrinsicMasteryXp = invIntrinsics;
        long invMissions = CalculateMissionsMasteryXp(invRoot);
        if (invMissions > 0) _lastMissionMasteryXp = invMissions;

        _xpByUniqueName.Clear();
        foreach (var entry in xpArr.EnumerateArray())
        {
            var it = entry.TryGetProperty("ItemType", out var itProp) ? itProp.GetString() : null;
            long xp = entry.TryGetProperty("XP", out var xpProp) && xpProp.TryGetInt64(out var xpi) ? xpi : 0;
            if (!string.IsNullOrEmpty(it))
                RecordXp(it, xp);
        }

        RebuildMasteredCache();
        LastSyncedLocalTime = DateTime.Now;
        Updated?.Invoke();
        return true;
    }

    public string ResolveEquipmentNameZh(string nameEn)
    {
        var hit = _catalog.FirstOrDefault(c => c.NameEn.Equals(nameEn, StringComparison.OrdinalIgnoreCase));
        return hit != null && !string.IsNullOrWhiteSpace(hit.NameZh) ? hit.NameZh : nameEn;
    }

    public MasteryCatalogItem? FindCatalogByEnglishName(string nameEn) =>
        _catalog.FirstOrDefault(c => c.NameEn.Equals(nameEn, StringComparison.OrdinalIgnoreCase));

    public MasteryCatalogItem? FindCatalogByUniqueName(string uniqueName) =>
        string.IsNullOrWhiteSpace(uniqueName)
            ? null
            : _catalog.FirstOrDefault(c => c.UniqueName.Equals(CanonicalEquipment(uniqueName), StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Warframe 官方段位总经验阈值：
    /// MR 0–30 = 2500 * MR^2；传奇 1+ = 2,250,000 + (MR - 30) * 147,500
    /// </summary>
    public static long GetRankThresholdXp(int rank)
    {
        if (rank <= 0) return 0;
        if (rank <= 30) return 2500L * rank * rank;
        return 2_250_000L + (rank - 30L) * 147_500L;
    }

    public static string FormatMasteryRankLabel(int rank) =>
        rank > 30 ? $"传奇 {rank - 30} (L{rank - 30})" : $"MR.{rank}";

    internal static long CalculateIntrinsicsMasteryXp(JsonElement root)
    {
        if (!root.TryGetProperty("PlayerSkills", out var ps) || ps.ValueKind != JsonValueKind.Object)
            return 0;
        long totalRanks = 0;
        foreach (var prop in ps.EnumerateObject())
        {
            if (prop.Name.StartsWith("LPS_", StringComparison.OrdinalIgnoreCase) &&
                prop.Value.TryGetInt32(out int v) && v > 0)
            {
                totalRanks += v;
            }
        }
        return totalRanks * 1500L;
    }

    internal static long CalculateMissionsMasteryXp(JsonElement root)
    {
        if (!root.TryGetProperty("Missions", out var arr) || arr.ValueKind != JsonValueKind.Array)
            return 0;
        long total = 0;
        foreach (var el in arr.EnumerateArray())
        {
            var tag = el.TryGetProperty("Tag", out var tp) ? tp.GetString() : null;
            if (string.IsNullOrEmpty(tag)) continue;
            int completes = el.TryGetProperty("Completes", out var cp) && cp.TryGetInt32(out int c) ? c : 0;
            int tier = el.TryGetProperty("Tier", out var tip) && tip.TryGetInt32(out int t) ? t : 0;
            if (completes <= 0 && tier <= 0) continue;

            if (tag.Contains("Junction", StringComparison.OrdinalIgnoreCase))
            {
                if (completes > 0) total += 1000;
                if (tier >= 1) total += 1000;
            }
            else if (tag.StartsWith("SolNode", StringComparison.OrdinalIgnoreCase) ||
                     tag.StartsWith("ClanNode", StringComparison.OrdinalIgnoreCase) ||
                     tag.StartsWith("SettlementNode", StringComparison.OrdinalIgnoreCase))
            {
                if (completes > 0) total += 63;
                if (tier >= 1) total += 63;
            }
        }
        return total;
    }

    private void RecordXp(string key, long xp)
    {
        key = CanonicalEquipment(key);
        _xpByUniqueName[key] = Math.Max(_xpByUniqueName.GetValueOrDefault(key), xp);
    }

    private void RebuildMasteredCache()
    {
        _masteredEnNames.Clear();
        int mastered = 0;
        var catByUnique = new Dictionary<string, MasteryCatalogItem>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in _catalog)
        {
            if (!string.IsNullOrEmpty(item.UniqueName))
                catByUnique[item.UniqueName] = item;
            long xp = _xpByUniqueName.GetValueOrDefault(item.UniqueName, 0);
            int rank = CalculateRank(xp, item.IsSuitXpCurve, item.MaxRank);
            if (rank >= item.MaxRank)
            {
                mastered++;
                if (!string.IsNullOrEmpty(item.NameEn))
                    _masteredEnNames.Add(item.NameEn);
            }
        }
        TotalMasteredCount = mastered;

        if (_xpByUniqueName.Count > 0 || PlayerMasteryRank > 0)
        {
            long eqMastery = 0;
            foreach (var (uniqueName, xp) in _xpByUniqueName)
            {
                if (xp <= 0) continue;
                if (catByUnique.TryGetValue(uniqueName, out var cat))
                {
                    int rank = CalculateRank(xp, cat.IsSuitXpCurve, cat.MaxRank);
                    eqMastery += rank * (cat.IsSuitXpCurve ? 200L : 100L);
                }
                else
                {
                    bool isSuit = (uniqueName.Contains("/Powersuits/", StringComparison.OrdinalIgnoreCase) ||
                                   uniqueName.Contains("/Sentinels/", StringComparison.OrdinalIgnoreCase) ||
                                   uniqueName.Contains("/Pets/", StringComparison.OrdinalIgnoreCase) ||
                                   uniqueName.Contains("/Hoverboard/", StringComparison.OrdinalIgnoreCase) ||
                                   uniqueName.Contains("/Mech/", StringComparison.OrdinalIgnoreCase)) &&
                                  !uniqueName.Contains("/Weapons/", StringComparison.OrdinalIgnoreCase);
                    int rank = CalculateRank(xp, isSuit, 30);
                    eqMastery += rank * (isSuit ? 200L : 100L);
                }
            }
            long rawTotal = eqMastery + _lastIntrinsicMasteryXp + _lastMissionMasteryXp;
            long minForRank = GetRankThresholdXp(PlayerMasteryRank);
            EstimatedMasteryXp = Math.Max(rawTotal, minForRank);
            HasMasteryXpEstimate = true;
        }
        else
        {
            EstimatedMasteryXp = 0;
            HasMasteryXpEstimate = false;
        }
    }

    /// <summary>
    /// Warframe 官方标准等级经验曲线：
    /// 战甲/同伴/曲翼/机甲：XP = 1000 * Rank^2 (30级 = 900,000；40级 = 1,600,000)
    /// 武器/守护武器/增幅器：XP = 500 * Rank^2  (30级 = 450,000；40级 = 800,000)
    /// </summary>
    public static int CalculateRank(long xp, bool isSuitCurve, int maxRank)
    {
        if (xp <= 0) return 0;
        double coeff = isSuitCurve ? 1000.0 : 500.0;
        int rank = (int)Math.Floor(Math.Sqrt(xp / coeff));
        return Math.Clamp(rank, 0, maxRank);
    }

    /// <summary>
    /// 供核桃助手判断某件 Prime 部件所属主体装备是否已满级精通
    /// </summary>
    public bool IsEquipmentMasteredForPart(string itemOrPartEn)
    {
        return !string.IsNullOrWhiteSpace(itemOrPartEn) && _masteredEnNames.Contains(MasteryEquipmentName(itemOrPartEn));
    }

    internal bool HasMasteryEquipmentForPart(string itemOrPartEn) =>
        FindCatalogByEnglishName(MasteryEquipmentName(itemOrPartEn)) != null;

    private static string MasteryEquipmentName(string name)
    {
        int prime = name.IndexOf("Prime", StringComparison.OrdinalIgnoreCase);
        return (prime > 0 ? name[..(prime + 5)] : name).Trim();
    }

    public List<AccountEquipmentProgress> QueryProgress(string category, string searchQuery, string statusFilter)
    {
        IEnumerable<MasteryCatalogItem> src = _catalog;
        if (!string.IsNullOrEmpty(category) && category != "全部")
            src = src.Where(x => x.Category == category);

        if (!string.IsNullOrWhiteSpace(searchQuery))
        {
            var q = searchQuery.Trim();
            var qCompact = string.Concat(q.Where(c => !char.IsWhiteSpace(c)));
            src = src.Where(x => x.NameZh.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                                 x.NameEn.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                                 string.Concat(x.NameZh.Where(c => !char.IsWhiteSpace(c))).Contains(qCompact, StringComparison.OrdinalIgnoreCase) ||
                                 string.Concat(x.NameEn.Where(c => !char.IsWhiteSpace(c))).Contains(qCompact, StringComparison.OrdinalIgnoreCase));
        }

        var list = src.Select(item =>
        {
            long xp = _xpByUniqueName.GetValueOrDefault(item.UniqueName, 0);
            int r = CalculateRank(xp, item.IsSuitXpCurve, item.MaxRank);
            return new AccountEquipmentProgress
            {
                Item = item,
                CurrentXp = xp,
                CurrentRank = r
            };
        });

        list = statusFilter switch
        {
            "未精通" => list.Where(x => !x.IsMastered),
            "已精通" => list.Where(x => x.IsMastered),
            "升级中" => list.Where(x => !x.IsMastered && x.CurrentXp > 0),
            _ => list
        };

        return list
            .OrderBy(x => x.IsMastered)
            .ThenByDescending(x => x.CurrentRank)
            .ThenBy(x => x.Item.NameZh)
            .ToList();
    }

    public (int Done, int Total, double Percent) GetGroupStats(params string[] categories)
    {
        var set = new HashSet<string>(categories, StringComparer.OrdinalIgnoreCase);
        var items = _catalog.Where(c => set.Contains(c.Category)).ToList();
        if (items.Count == 0) return (0, 0, 0);
        int done = items.Count(item =>
        {
            long xp = _xpByUniqueName.GetValueOrDefault(item.UniqueName, 0);
            return CalculateRank(xp, item.IsSuitXpCurve, item.MaxRank) >= item.MaxRank;
        });
        return (done, items.Count, Math.Round(done * 100.0 / items.Count, 1));
    }
}

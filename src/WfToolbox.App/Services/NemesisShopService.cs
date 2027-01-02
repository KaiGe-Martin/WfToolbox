using System.Drawing;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using WfToolbox.App.Models;

namespace WfToolbox.App.Services;

public enum NemesisShopKind
{
    CodaEleanor = 0,
    TenetGlast = 1
}

public sealed record NemesisShopWeapon(
    string NameEn,
    string NameZh,
    string Category,
    NemesisShopKind Shop,
    string Batch,
    string AssetToken,
    string IconFile = "");

public sealed record NemesisCycleInfo(
    NemesisShopKind Shop,
    string CycleId,
    string Batch,
    DateTime StartUtc,
    DateTime EndUtc)
{
    public TimeSpan Remaining(DateTime utcNow) => EndUtc > utcNow ? EndUtc - utcNow : TimeSpan.Zero;
}

public sealed record NemesisOfferEntry(
    string WeaponEn,
    string Element,
    double Bonus,
    int ConfirmCount = 1,
    string Source = "静默采集",
    DateTimeOffset? UpdatedAt = null)
{
    public bool IsConfirmed => ConfirmCount >= 2;
    public string BonusDisplay => Math.Abs(Bonus - Math.Round(Bonus)) < 0.05
        ? $"{Math.Round(Bonus):0}%"
        : $"{Bonus:0.0}%";
    public string StatusText => ConfirmCount >= 2
        ? $"已确认 · {ConfirmCount}人"
        : string.IsNullOrWhiteSpace(Source) ? "静默采集 · 待核验" : Source;
}

public sealed record NemesisShopCaptureResult(
    NemesisShopKind Shop,
    string WeaponEn,
    string WeaponZh,
    string Element,
    double Bonus,
    TimeSpan? RemainingHint = null);

public sealed class NemesisShopState
{
    public int HighBonusThreshold { get; set; } = 50;
    public string LastSeenCodaCycleId { get; set; } = "";
    public string ReporterId { get; set; } = "";
    public Dictionary<string, List<NemesisOfferEntry>> OffersByCycleKey { get; set; } = new(StringComparer.Ordinal);
}

public static partial class NemesisShopService
{
    public const string CloudApiEndpoint = "https://wftoolbox-update.martin-portfolio-private-deployment.workers.dev/nemesis-shop";
    private static readonly HttpClient CloudHttp = new() { Timeout = TimeSpan.FromSeconds(6) };
    private static long _lastCloudSyncTick;

    public static readonly string[] Elements = ["火焰", "冰冻", "电击", "毒素", "磁力", "辐射", "冲击"];

    // 2026-12-30 实机游戏截图精确校准（00:00 UTC 换轮）：
    // - 埃莉诺终幕商店：2026-12-30 00:00 UTC ~ 2027-01-03 00:00 UTC 为 B 组（倒计时 3天 8小时 17分）
    //   故锚点 2026-12-26 00:00 UTC（index 0 = A 组，index 1 = B 组）每 4 天交替。
    // - 尔格·格拉斯特信条商店：2026-12-29 00:00 UTC ~ 2027-01-02 00:00 UTC（倒计时 2天 8小时 22分）
    //   每 4 天刷新属性与效价（与终幕商店错开 1 天）。
    private static readonly DateTime CodaAnchorUtc = new(2026, 12, 26, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime TenetAnchorUtc = new(2026, 12, 29, 0, 0, 0, DateTimeKind.Utc);
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };
    private static readonly object StateFileLock = new();
    private static string StatePath => Path.Combine(AppPaths.ConfigDir, "nemesis-shop-offers.json");

    public static IReadOnlyList<NemesisShopWeapon> Weapons { get; } =
    [
        // 1999 终幕武器 · 埃莉诺 A 组（7 把）
        new("Coda Hema", "终幕·血肢", "主武器", NemesisShopKind.CodaEleanor, "A", "CodaHema", "CodaHema.png"),
        new("Coda Sporothrix", "终幕·孢丝感染枪", "主武器", NemesisShopKind.CodaEleanor, "A", "CodaSporothrix", "CodaSporothrix.png"),
        new("Coda Catabolyst", "终幕·异化者", "副武器", NemesisShopKind.CodaEleanor, "A", "CodaCatabolyst", "CodaCatabolyst.png"),
        new("Coda Pox", "终幕·脓痘", "副武器", NemesisShopKind.CodaEleanor, "A", "CodaPox", "CodaPox.png"),
        new("Dual Coda Torxica", "终幕·孢蚀双枪", "副武器", NemesisShopKind.CodaEleanor, "A", "1999InfSporePistol", "1999InfSporePistolWeapon.png"),
        new("Coda Mire", "终幕·米尔", "近战武器", NemesisShopKind.CodaEleanor, "A", "CodaMire", "CodaMire.png"),
        new("Coda Motovore", "终幕·噬轮", "近战武器", NemesisShopKind.CodaEleanor, "A", "InfLichHammerWeapon", "InfLichHammerWeapon.png"),

        // 1999 终幕武器 · 埃莉诺 B 组（7 把）
        new("Coda Bassocyst", "终幕·低音爆囊", "主武器", NemesisShopKind.CodaEleanor, "B", "1999InfShotgunWeapon", "1999InfShotgunWeapon.png"),
        new("Coda Bubonico", "终幕·横痃重炮", "主武器", NemesisShopKind.CodaEleanor, "B", "CodaBubonico", "CodaBubonico.png"),
        new("Coda Synapse", "终幕·突触生化枪", "主武器", NemesisShopKind.CodaEleanor, "B", "CodaSynapse", "CodaSynapse.png"),
        new("Coda Tysis", "终幕·啐沫者", "副武器", NemesisShopKind.CodaEleanor, "B", "CodaTysis", "CodaTysis.png"),
        new("Coda Caustacyst", "终幕·灼蚀变体镰", "近战武器", NemesisShopKind.CodaEleanor, "B", "CodaCaustacyst", "CodaCaustacyst.png"),
        new("Coda Hirudo", "终幕·蚂蟥", "近战武器", NemesisShopKind.CodaEleanor, "B", "CodaHirudo", "CodaHirudo.png"),
        new("Coda Pathocyst", "终幕·病囊飞刃", "近战武器", NemesisShopKind.CodaEleanor, "B", "CodaPathocyst", "CodaPathocyst.png"),

        // 中继站佩兰数列 · 尔格·格拉斯特 信条商店（固定 5 把）
        new("Tenet Ferrox", "信条·铁晶磁轨炮", "主武器", NemesisShopKind.TenetGlast, "", "CrpBEFerrox", "TenetFerrox.png"),
        new("Tenet Grigori", "信条·格里高利", "近战武器", NemesisShopKind.TenetGlast, "", "CrpBriefcaseScythe", "CrpBriefcaseScythe.png"),
        new("Tenet Livia", "信条·莉薇娅", "近战武器", NemesisShopKind.TenetGlast, "", "CrpBriefcase2HKatana", "CrpBriefcase2HKatana.png"),
        new("Tenet Exec", "信条·枢密", "近战武器", NemesisShopKind.TenetGlast, "", "CrpBigSlash", "CrpBigSlash.png"),
        new("Tenet Agendus", "信条·集议", "近战武器", NemesisShopKind.TenetGlast, "", "CrpHammerShield", "CrpHammerShield.png")
    ];

    public static IReadOnlyList<NemesisShopWeapon> WeaponsFor(NemesisShopKind shop, string? batch = null) =>
        Weapons.Where(w => w.Shop == shop && (string.IsNullOrEmpty(batch) || w.Batch == batch)).ToList();

    public static NemesisShopWeapon? MatchAssetTokenInLogLine(string line)
    {
        if (string.IsNullOrEmpty(line)) return null;
        foreach (var w in Weapons)
        {
            if (line.Contains(w.AssetToken, StringComparison.OrdinalIgnoreCase))
                return w;
        }
        return null;
    }

    public static NemesisCycleInfo GetCycleInfo(NemesisShopKind shop, DateTime utcNow)
    {
        var anchor = shop == NemesisShopKind.CodaEleanor ? CodaAnchorUtc : TenetAnchorUtc;
        long totalDays = (long)Math.Floor((utcNow - anchor).TotalDays);
        long index = totalDays >= 0 ? totalDays / 4 : (totalDays - 3) / 4;
        var start = anchor.AddDays(index * 4);
        var end = start.AddDays(4);
        string batch = shop == NemesisShopKind.CodaEleanor
            ? ((index % 2 + 2) % 2 == 0 ? "A" : "B")
            : "";
        string prefix = shop == NemesisShopKind.CodaEleanor ? "coda" : "tenet";
        string cycleId = batch.Length > 0 ? $"{prefix}-{start:yyyyMMdd}-{batch}" : $"{prefix}-{start:yyyyMMdd}";
        return new NemesisCycleInfo(shop, cycleId, batch, start, end);
    }

    public static string ElementColorKey(string element) => element switch
    {
        "火焰" => "AccentRed",
        "冰冻" => "AccentCyan",
        "电击" => "AccentGold",
        "毒素" => "AccentGreen",
        "磁力" => "AccentPurple",
        "辐射" => "FissureNeo",
        "冲击" => "TextSecondary",
        _ => "TextMuted"
    };

    public static string FormatCountdown(TimeSpan remaining)
    {
        if (remaining <= TimeSpan.Zero) return "即将刷新";
        int days = (int)remaining.TotalDays;
        int hours = remaining.Hours;
        int mins = remaining.Minutes;
        return days > 0 ? $"剩 {days} 天 {hours} 小时" : $"剩 {hours} 小时 {mins} 分";
    }

    private static NemesisShopState? _cachedState;
    private static DateTime _cachedStateWriteUtc;
    private static long _cachedStateLength = -1;
    private static long _stateVersion;
    public static long StateVersion => Volatile.Read(ref _stateVersion);

    public static NemesisShopState LoadState()
    {
        lock (StateFileLock)
        {
            try
            {
                var info = new FileInfo(StatePath);
                if (info.Exists)
                {
                    if (_cachedState == null || _cachedStateWriteUtc != info.LastWriteTimeUtc || _cachedStateLength != info.Length)
                    {
                        var loaded = JsonSerializer.Deserialize<NemesisShopState>(File.ReadAllText(StatePath), JsonOptions);
                        if (loaded != null)
                        {
                            loaded.OffersByCycleKey ??= new(StringComparer.Ordinal);
                            loaded.HighBonusThreshold = Math.Clamp(loaded.HighBonusThreshold, 25, 60);
                            _cachedState = loaded;
                            _cachedStateWriteUtc = info.LastWriteTimeUtc;
                            _cachedStateLength = info.Length;
                        }
                    }
                    if (_cachedState != null) return _cachedState;
                }
                else
                {
                    _cachedState = null;
                    _cachedStateWriteUtc = default;
                    _cachedStateLength = -1;
                }
            }
            catch { }
            return new NemesisShopState();
        }
    }

    public static void SaveState(NemesisShopState state)
    {
        lock (StateFileLock)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(StatePath)!);
                if (state.OffersByCycleKey.Count > 12)
                {
                    var keep = state.OffersByCycleKey.Keys.OrderByDescending(k => k, StringComparer.Ordinal).Take(12).ToHashSet();
                    foreach (var oldKey in state.OffersByCycleKey.Keys.Where(k => !keep.Contains(k)).ToList())
                        state.OffersByCycleKey.Remove(oldKey);
                }
                File.WriteAllText(StatePath, JsonSerializer.Serialize(state, JsonOptions));
                var info = new FileInfo(StatePath);
                _cachedState = state;
                _cachedStateWriteUtc = info.Exists ? info.LastWriteTimeUtc : default;
                _cachedStateLength = info.Exists ? info.Length : -1;
                Interlocked.Increment(ref _stateVersion);
            }
            catch { }
        }
    }

    public static IReadOnlyList<NemesisOfferEntry> GetOffers(NemesisShopState state, string cycleId) =>
        state.OffersByCycleKey.TryGetValue(cycleId, out var list) ? list : [];

    public static string GetOrCreateReporterId(string? preferredId)
    {
        if (!string.IsNullOrWhiteSpace(preferredId))
        {
            string trimmed = preferredId.Trim();
            if (trimmed.Length is >= 8 and <= 64)
                return trimmed;
        }
        lock (StateFileLock)
        {
            var state = LoadState();
            if (!string.IsNullOrWhiteSpace(state.ReporterId) && state.ReporterId.Length is >= 8 and <= 64)
                return state.ReporterId;
            state.ReporterId = Guid.NewGuid().ToString("N");
            SaveState(state);
            return state.ReporterId;
        }
    }

    /// <summary>
    /// 从云端全服众包接口拉取当期轮换商店数值并合并入本机（默认 60 秒节流，静默容错）。
    /// 返回是否产生了新数据或更新。
    /// </summary>
    public static async Task<bool> SyncFromCloudAsync(DateTime utcNow, bool force = false, CancellationToken cancellationToken = default)
    {
        long nowTick = Environment.TickCount64;
        long prevTick = Volatile.Read(ref _lastCloudSyncTick);
        if (!force && prevTick != 0 && nowTick - prevTick < 60_000)
            return false;

        Volatile.Write(ref _lastCloudSyncTick, nowTick);
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, CloudApiEndpoint);
            req.Headers.UserAgent.ParseAdd("WfToolbox-ShopSync/1.0");
            using var resp = await CloudHttp.SendAsync(req, cancellationToken).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return false;
            string json = await resp.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return MergeCloudJson(json, utcNow);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 解析云端返回 JSON 并按当前有效周期白名单安全合入本机缓存。
    /// </summary>
    public static bool MergeCloudJson(string json, DateTime utcNow)
    {
        if (string.IsNullOrWhiteSpace(json)) return false;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("cycles", out var cyclesEl) || cyclesEl.ValueKind != JsonValueKind.Object)
                return false;

            var codaCycle = GetCycleInfo(NemesisShopKind.CodaEleanor, utcNow);
            var tenetCycle = GetCycleInfo(NemesisShopKind.TenetGlast, utcNow);
            var validCycles = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal)
            {
                [codaCycle.CycleId] = WeaponsFor(NemesisShopKind.CodaEleanor, codaCycle.Batch)
                    .Select(w => w.NameEn).ToHashSet(StringComparer.OrdinalIgnoreCase),
                [tenetCycle.CycleId] = WeaponsFor(NemesisShopKind.TenetGlast)
                    .Select(w => w.NameEn).ToHashSet(StringComparer.OrdinalIgnoreCase)
            };

            bool anyChanged = false;
            lock (StateFileLock)
            {
                var state = LoadState();
                foreach (var cycleProp in cyclesEl.EnumerateObject())
                {
                    if (!validCycles.TryGetValue(cycleProp.Name, out var allowedWeapons)) continue;
                    if (cycleProp.Value.ValueKind != JsonValueKind.Array) continue;

                    if (!state.OffersByCycleKey.TryGetValue(cycleProp.Name, out var list))
                    {
                        list = [];
                        state.OffersByCycleKey[cycleProp.Name] = list;
                    }

                    foreach (var item in cycleProp.Value.EnumerateArray())
                    {
                        string weaponEn = item.TryGetProperty("weaponEn", out var wp) ? (wp.GetString() ?? "") : "";
                        string element = item.TryGetProperty("element", out var ep) ? (ep.GetString() ?? "") : "";
                        if (!allowedWeapons.Contains(weaponEn) || !Elements.Contains(element, StringComparer.Ordinal))
                            continue;
                        if (!item.TryGetProperty("bonus", out var bp) || bp.ValueKind != JsonValueKind.Number)
                            continue;
                        double bonus = Math.Round(bp.GetDouble(), 1);
                        if (bonus < 25.0 || bonus > 60.0) continue;

                        int confirmCount = item.TryGetProperty("confirmCount", out var cp) && cp.ValueKind == JsonValueKind.Number
                            ? Math.Max(1, cp.GetInt32())
                            : 1;
                        DateTimeOffset? updatedAt = null;
                        if (item.TryGetProperty("updatedAt", out var up) && up.ValueKind == JsonValueKind.String &&
                            DateTimeOffset.TryParse(up.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsedTs))
                            updatedAt = parsedTs;

                        int idx = list.FindIndex(x => x.WeaponEn.Equals(weaponEn, StringComparison.OrdinalIgnoreCase));
                        if (idx < 0)
                        {
                            list.Add(new NemesisOfferEntry(weaponEn, element, bonus, confirmCount, "云端共享", updatedAt ?? DateTimeOffset.UtcNow));
                            anyChanged = true;
                        }
                        else
                        {
                            var prev = list[idx];
                            bool sameVal = string.Equals(prev.Element, element, StringComparison.Ordinal) &&
                                           Math.Abs(prev.Bonus - bonus) < 0.05;
                            if (sameVal)
                            {
                                if (confirmCount > prev.ConfirmCount)
                                {
                                    list[idx] = prev with { ConfirmCount = confirmCount, UpdatedAt = updatedAt ?? prev.UpdatedAt };
                                    anyChanged = true;
                                }
                            }
                            else if (confirmCount >= 2 || confirmCount > prev.ConfirmCount ||
                                     (updatedAt.HasValue && (!prev.UpdatedAt.HasValue || updatedAt.Value > prev.UpdatedAt.Value)))
                            {
                                list[idx] = new NemesisOfferEntry(weaponEn, element, bonus, confirmCount, "云端共享", updatedAt ?? DateTimeOffset.UtcNow);
                                anyChanged = true;
                            }
                        }
                    }
                }

                if (anyChanged)
                    SaveState(state);
            }
            return anyChanged;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 静默上报单把武器采集结果至全服共享接口（白名单结构化数据，绝不含任何隐私信息）。
    /// </summary>
    public static async Task<bool> UploadOfferAsync(
        NemesisCycleInfo cycle,
        string weaponEn,
        string element,
        double bonus,
        string? preferredReporterId,
        CancellationToken cancellationToken = default)
    {
        if (bonus < 25.0 || bonus > 60.0 || !Elements.Contains(element, StringComparer.Ordinal))
            return false;

        try
        {
            string reporterId = GetOrCreateReporterId(preferredReporterId);
            var payload = new
            {
                cycleId = cycle.CycleId,
                shop = cycle.Shop == NemesisShopKind.CodaEleanor ? "coda" : "tenet",
                weaponEn,
                element,
                bonus = Math.Round(bonus, 1),
                installId = reporterId
            };
            using var req = new HttpRequestMessage(HttpMethod.Post, CloudApiEndpoint)
            {
                Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
            };
            req.Headers.UserAgent.ParseAdd("WfToolbox-ShopSync/1.0");
            using var resp = await CloudHttp.SendAsync(req, cancellationToken).ConfigureAwait(false);
            return resp.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 启动静默同步：先拉取云端当期数据，若本机已采但云端尚缺则自动补报，不重复写 KV。
    /// </summary>
    public static async Task<bool> SyncAndBackfillAsync(string? preferredReporterId, DateTime utcNow, CancellationToken cancellationToken = default)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, CloudApiEndpoint);
            req.Headers.UserAgent.ParseAdd("WfToolbox-ShopSync/1.0");
            using var resp = await CloudHttp.SendAsync(req, cancellationToken).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return false;

            string json = await resp.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            Volatile.Write(ref _lastCloudSyncTick, Environment.TickCount64);

            var cloudPresent = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var doc = JsonDocument.Parse(json))
            {
                if (doc.RootElement.TryGetProperty("cycles", out var cyclesEl) && cyclesEl.ValueKind == JsonValueKind.Object)
                {
                    foreach (var cp in cyclesEl.EnumerateObject())
                    {
                        if (cp.Value.ValueKind != JsonValueKind.Array) continue;
                        foreach (var item in cp.Value.EnumerateArray())
                        {
                            string w = item.TryGetProperty("weaponEn", out var wp) ? (wp.GetString() ?? "") : "";
                            if (!string.IsNullOrEmpty(w)) cloudPresent.Add($"{cp.Name}:{w}");
                        }
                    }
                }
            }

            bool merged = MergeCloudJson(json, utcNow);

            var state = LoadState();
            foreach (var shop in new[] { NemesisShopKind.CodaEleanor, NemesisShopKind.TenetGlast })
            {
                var cycle = GetCycleInfo(shop, utcNow);
                foreach (var offer in GetOffers(state, cycle.CycleId))
                {
                    if (!cloudPresent.Contains($"{cycle.CycleId}:{offer.WeaponEn}"))
                        await UploadOfferAsync(cycle, offer.WeaponEn, offer.Element, offer.Bonus, preferredReporterId, cancellationToken).ConfigureAwait(false);
                }
            }

            return merged;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 静默写入单把武器当期效价（自动按当前周期归桶，相同数值不重复刷写）。
    /// 返回是否产生了新增或变更。
    /// </summary>
    public static bool UpsertCapturedOffer(NemesisShopCaptureResult capture, DateTime utcNow)
    {
        if (capture.Bonus < 25.0 || capture.Bonus > 60.0 || string.IsNullOrWhiteSpace(capture.Element))
            return false;

        var cycle = GetCycleInfo(capture.Shop, utcNow);
        lock (StateFileLock)
        {
            var state = LoadState();
            if (!state.OffersByCycleKey.TryGetValue(cycle.CycleId, out var list))
            {
                list = [];
                state.OffersByCycleKey[cycle.CycleId] = list;
            }

            double rounded = Math.Round(capture.Bonus, 1);
            int existingIdx = list.FindIndex(x => x.WeaponEn.Equals(capture.WeaponEn, StringComparison.OrdinalIgnoreCase));
            if (existingIdx >= 0)
            {
                var prev = list[existingIdx];
                if (string.Equals(prev.Element, capture.Element, StringComparison.Ordinal) &&
                    Math.Abs(prev.Bonus - rounded) < 0.05)
                    return false;
                list[existingIdx] = prev with
                {
                    Element = capture.Element,
                    Bonus = rounded,
                    Source = "本机静默采集",
                    UpdatedAt = DateTimeOffset.UtcNow
                };
            }
            else
            {
                list.Add(new NemesisOfferEntry(capture.WeaponEn, capture.Element, rounded, 1, "本机静默采集", DateTimeOffset.UtcNow));
            }

            SaveState(state);
            return true;
        }
    }

    [GeneratedRegex(@"[+\s]*(2[5-9](?:\s*\.\s*\d)?|[3-5]\d(?:\s*\.\s*\d)?|60(?:\s*\.\s*0)?)\s*%", RegexOptions.CultureInvariant)]
    private static partial Regex BonusDecimalRegex();

    [GeneratedRegex(@"(\d+)\s*天\s*(\d+)\s*小时\s*(\d+)\s*分", RegexOptions.CultureInvariant)]
    private static partial Regex RemainingRegex();

    [GeneratedRegex(@"\(\s*\d+\s*/\s*(?:5|7)\s*\)", RegexOptions.CultureInvariant)]
    private static partial Regex DetailIndexRegex();

    private static string NormalizeOcrText(string text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        return text
            .Replace('％', '%')
            .Replace('．', '.')
            .Replace('。', '.')
            .Replace('（', '(')
            .Replace('）', ')')
            .Replace('：', ':')
            .Replace('＋', '+')
            .Replace('－', '-')
            .Replace('−', '-');
    }

    /// <summary>
    /// 截取左半上部动态宽容区域（兼容 16:9 / 16:10 / 21:9 任意分辨率及 50%~100% UI 缩放），
    /// 自动等比缩放到高效识别尺寸（~1024px），并通过双锚点静默提取当前选中武器的元素与精确小数效价。
    /// </summary>
    public static NemesisShopCaptureResult? ParseShopScreen(Bitmap fullScreen, NemesisShopKind? shopHint = null)
    {
        if (fullScreen.Width < 400 || fullScreen.Height < 240) return null;

        // 商店标题 + 轮换倒计时 + 武器详情头 + 加成行全部落在左半上部（高度 0~50% 足够覆盖 100% 与低缩放，
        // 避开下方大量无关武器属性表，OCR 提速 2~3 倍）
        double aspect = fullScreen.Width / (double)fullScreen.Height;
        int cropW = Math.Clamp((int)Math.Round(fullScreen.Width * (aspect > 2.0 ? 0.58 : 0.50)), 320, fullScreen.Width);
        int cropH = Math.Clamp((int)Math.Round(fullScreen.Height * 0.50), 200, fullScreen.Height);

        using var rawCrop = fullScreen.Clone(new Rectangle(0, 0, cropW, cropH), fullScreen.PixelFormat);
        return ParseShopCrop(rawCrop, shopHint);
    }

    /// <summary>
    /// 直接解析已截取好的商店左半上部裁片（供后台极速队列调用，避免分配整屏大位图）。
    /// 两段式极速路径：
    /// 1) 优先精裁中间详情头 + 加成区（避开左侧列表和下方属性表，像素面积和文字行数减少 60%+，OCR 提速约 2.5~3 倍）；
    /// 2) 若极端低 UI 缩放/特殊宽高比或小数点粘连导致快路径未命中，自动无缝回退到完整裁片 + 2.5× 高对比精读兜底。
    /// </summary>
    public static NemesisShopCaptureResult? ParseShopCrop(Bitmap crop, NemesisShopKind? shopHint = null)
    {
        if (crop.Width < 260 || crop.Height < 160) return null;

        // 1. 极速通道：仅裁详情卡片头部与加成区（x: 18%~94%, y: 12%~74%）
        int fx = (int)Math.Round(crop.Width * 0.18);
        int fy = (int)Math.Round(crop.Height * 0.12);
        int fw = Math.Min(crop.Width - fx, (int)Math.Round(crop.Width * 0.76));
        int fh = Math.Min(crop.Height - fy, (int)Math.Round(crop.Height * 0.62));
        if (fw >= 200 && fh >= 110)
        {
            using var detailCrop = crop.Clone(new Rectangle(fx, fy, fw, fh), crop.PixelFormat);
            var fast = ParseBitmapCore(detailCrop, shopHint, maxWidth: 740, enableZoomRetry: true);
            if (fast != null) return fast;
        }

        // 2. 完整裁片兜底（兼容 50% 极小缩放或非标准比例窗口）
        return ParseBitmapCore(crop, shopHint, maxWidth: 1080, enableZoomRetry: true);
    }

    private static NemesisShopCaptureResult? ParseBitmapCore(Bitmap source, NemesisShopKind? shopHint, int maxWidth, bool enableZoomRetry)
    {
        Bitmap working = source;
        bool ownsWorking = false;
        if (source.Width > maxWidth)
        {
            double scale = maxWidth / (double)source.Width;
            working = ZoomBitmap(source, scale);
            ownsWorking = true;
        }

        try
        {
            var lines = ScreenTextOcr.ReadWithBounds(working);
            if (lines.Count == 0) return null;

            var direct = ParseOcrLines(lines, shopHint);
            if (direct != null) return direct;

            if (!enableZoomRetry) return null;

            // 兜底：若「加成」行存在但数字小数点被轻微粘连（如 28.6% 读成 2&6%），对「加成」下方局部条做 2.5× 放大高对比精读
            var bonusHeader = lines.FirstOrDefault(l => l.Text.Replace(" ", "").Contains("加成", StringComparison.Ordinal));
            if (bonusHeader != null && !bonusHeader.Bounds.IsEmpty)
            {
                int rx = Math.Max(0, bonusHeader.Bounds.Left - 30);
                int ry = Math.Max(0, bonusHeader.Bounds.Top - 6);
                int rw = Math.Min(working.Width - rx, Math.Max(320, bonusHeader.Bounds.Width * 9));
                int rh = Math.Min(working.Height - ry, Math.Max(68, bonusHeader.Bounds.Height * 4));
                if (rw >= 60 && rh >= 24)
                {
                    using var strip = working.Clone(new Rectangle(rx, ry, rw, rh), working.PixelFormat);
                    using var zoomed = ZoomBitmap(strip, 2.5);
                    using var enhanced = BuildImageReader.Contrast(zoomed);
                    var retryTexts = ScreenTextOcr.Read(enhanced);
                    if (retryTexts.Count > 0)
                    {
                        var augmented = lines.ToList();
                        int yBase = bonusHeader.Bounds.Bottom + 4;
                        foreach (var t in retryTexts)
                        {
                            augmented.Add(new OcrLineItem
                            {
                                Text = t,
                                Bounds = new Rectangle(bonusHeader.Bounds.Left, yBase, Math.Max(120, bonusHeader.Bounds.Width * 4), bonusHeader.Bounds.Height)
                            });
                            yBase += Math.Max(12, bonusHeader.Bounds.Height);
                        }
                        return ParseOcrLines(augmented, shopHint);
                    }
                }
            }
            return null;
        }
        finally
        {
            if (ownsWorking) working.Dispose();
        }
    }

    private static Bitmap ZoomBitmap(Bitmap source, double scale)
    {
        int w = Math.Max(1, (int)Math.Round(source.Width * scale));
        int h = Math.Max(1, (int)Math.Round(source.Height * scale));
        var dst = new Bitmap(w, h, source.PixelFormat);
        using var g = Graphics.FromImage(dst);
        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
        g.DrawImage(source, 0, 0, w, h);
        return dst;
    }

    internal static NemesisShopCaptureResult? ParseOcrLines(IReadOnlyList<OcrLineItem> lines, NemesisShopKind? shopHint = null)
    {
        if (lines.Count == 0) return null;

        var normalizedLines = lines
            .Select(l => new OcrLineItem { Text = NormalizeOcrText(l.Text), Bounds = l.Bounds })
            .ToArray();

        string joinedAll = string.Join("\n", normalizedLines.Select(l => l.Text));
        string compactAll = joinedAll.Replace(" ", "");

        // 1. 强校验是否在目标武器商店画面中（防误采其它菜单）
        NemesisShopKind? detectedShop = null;
        if (compactAll.Contains("ERGOGLAST", StringComparison.OrdinalIgnoreCase) ||
            compactAll.Contains("TENET", StringComparison.OrdinalIgnoreCase))
            detectedShop = NemesisShopKind.TenetGlast;
        else if (compactAll.Contains("埃莉诺", StringComparison.Ordinal) ||
                 compactAll.Contains("终幕武器", StringComparison.Ordinal) ||
                 compactAll.Contains("CODA", StringComparison.OrdinalIgnoreCase))
            detectedShop = NemesisShopKind.CodaEleanor;

        var shop = detectedShop ?? shopHint;
        if (shop == null) return null;

        bool hasShopAnchor = detectedShop != null ||
                             compactAll.Contains("武器轮换", StringComparison.Ordinal) ||
                             compactAll.Contains("加成", StringComparison.Ordinal);
        if (!hasShopAnchor) return null;

        // 2. 定位「加成」行（所有武器详情卡中紧跟在描述下方）
        int bonusHeaderIdx = -1;
        for (int i = 0; i < normalizedLines.Length; i++)
        {
            if (normalizedLines[i].Text.Replace(" ", "").Contains("加成", StringComparison.Ordinal))
            {
                bonusHeaderIdx = i;
                break;
            }
        }
        if (bonusHeaderIdx < 0) return null;

        var bonusHeader = normalizedLines[bonusHeaderIdx];
        int detailMinX = Math.Max(0, bonusHeader.Bounds.Left - Math.Max(40, bonusHeader.Bounds.Width));

        // 3. 在「加成」同一行或紧邻正下方行提取元素与精确小数效价
        string? element = null;
        double? bonusValue = null;
        var candidateBonusLines = normalizedLines
            .Where(l =>
                l.Bounds.Left >= detailMinX - 40 &&
                l.Bounds.Top >= bonusHeader.Bounds.Top - 8 &&
                l.Bounds.Top <= bonusHeader.Bounds.Bottom + Math.Max(60, bonusHeader.Bounds.Height * 3))
            .OrderBy(l => l.Bounds.Top)
            .ThenBy(l => l.Bounds.Left)
            .ToList();

        // 也兼容没有坐标（纯文本单元测试）的回退
        if (candidateBonusLines.Count == 0 || bonusHeader.Bounds.IsEmpty)
            candidateBonusLines = normalizedLines.Skip(bonusHeaderIdx).Take(3).ToList();

        string bonusWindow = string.Join(" ", candidateBonusLines.Select(l => l.Text));
        string bonusCompact = bonusWindow.Replace(" ", "").Replace('·', '.').Replace(',', '.').Replace('，', '.');
        element = Elements.FirstOrDefault(el => bonusCompact.Contains(el, StringComparison.Ordinal));
        var mBonus = BonusDecimalRegex().Match(bonusCompact);
        if (mBonus.Success &&
            double.TryParse(mBonus.Groups[1].Value.Replace(" ", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out double parsedBonus) &&
            parsedBonus is >= 25.0 and <= 60.0)
        {
            bonusValue = Math.Round(parsedBonus, 1);
        }

        if (element == null || !bonusValue.HasValue) return null;

        // 4. 精准锁定当前选中的武器（优先详情卡片内独有的英文名和 (x/5)/(x/7) 标题，绝不被左侧列表误导）
        var pool = WeaponsFor(shop.Value);
        NemesisShopWeapon? selectedWeapon = null;

        // 4a. 优先匹配详情说明里的英文名，如 "(英文: TENET FERROX)" / "(英文: CODA BASSOCYST)"
        foreach (var line in normalizedLines)
        {
            string lineCompact = line.Text.Replace(" ", "");
            if (!lineCompact.Contains("英文", StringComparison.Ordinal) &&
                !lineCompact.Contains("TENET", StringComparison.OrdinalIgnoreCase) &&
                !lineCompact.Contains("CODA", StringComparison.OrdinalIgnoreCase))
                continue;
            selectedWeapon = MatchWeaponExactOrFuzzy(line.Text, pool);
            if (selectedWeapon != null) break;
        }

        // 4b. 其次匹配带 (1/5) 或 (1/7) 编号的详情标题行
        if (selectedWeapon == null)
        {
            foreach (var line in normalizedLines)
            {
                if (!DetailIndexRegex().IsMatch(line.Text)) continue;
                selectedWeapon = MatchWeaponExactOrFuzzy(line.Text, pool);
                if (selectedWeapon != null) break;
            }
        }

        // 4c. 兜底：在「加成」正上方且 X 坐标位于详情列（过滤掉最左侧武器列表）的行里匹配武器名
        if (selectedWeapon == null)
        {
            var detailLines = normalizedLines
                .Where(l => bonusHeader.Bounds.IsEmpty ||
                            (l.Bounds.Left >= detailMinX && l.Bounds.Bottom <= bonusHeader.Bounds.Top + 10))
                .OrderBy(l => l.Bounds.Top);
            foreach (var line in detailLines)
            {
                selectedWeapon = MatchWeaponExactOrFuzzy(line.Text, pool);
                if (selectedWeapon != null) break;
            }
        }

        if (selectedWeapon == null) return null;

        // 5. 提取可选剩余倒计时
        TimeSpan? remainingHint = null;
        var mRem = RemainingRegex().Match(joinedAll);
        if (mRem.Success &&
            int.TryParse(mRem.Groups[1].Value, out int d) &&
            int.TryParse(mRem.Groups[2].Value, out int h) &&
            int.TryParse(mRem.Groups[3].Value, out int m))
        {
            remainingHint = new TimeSpan(d, h, m, 0);
        }

        return new NemesisShopCaptureResult(shop.Value, selectedWeapon.NameEn, selectedWeapon.NameZh, element, bonusValue.Value, remainingHint);
    }

    public static NemesisShopCaptureResult? ParseShopText(string ocrText, NemesisShopKind? shopHint = null)
    {
        if (string.IsNullOrWhiteSpace(ocrText)) return null;
        var items = ocrText.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(t => new OcrLineItem { Text = t.Trim(), Bounds = Rectangle.Empty })
            .Where(x => x.Text.Length > 0)
            .ToArray();
        return ParseOcrLines(items, shopHint);
    }

    private static NemesisShopWeapon? MatchWeaponExactOrFuzzy(string text, IReadOnlyList<NemesisShopWeapon> candidates)
    {
        string norm = NormalizeWeaponText(text);
        if (norm.Length < 2) return null;

        foreach (var w in candidates)
        {
            string normEn = NormalizeWeaponText(w.NameEn);
            string normZh = NormalizeWeaponText(w.NameZh);
            string shortZh = w.NameZh.Contains('·') ? NormalizeWeaponText(w.NameZh[(w.NameZh.IndexOf('·') + 1)..]) : normZh;
            if (norm.Contains(normEn, StringComparison.OrdinalIgnoreCase) ||
                norm.Contains(normZh, StringComparison.OrdinalIgnoreCase) ||
                (shortZh.Length >= 2 && norm.Contains(shortZh, StringComparison.OrdinalIgnoreCase)))
                return w;
        }
        return null;
    }

    private static string NormalizeWeaponText(string text) =>
        text.Replace("·", "").Replace("・", "").Replace(" ", "").Replace("-", "").Replace("(", "").Replace(")", "").Trim();
}

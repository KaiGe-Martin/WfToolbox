using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using WfToolbox.App.Models;

namespace WfToolbox.App.Services;

public class CycleStatusItem : INotifyPropertyChanged
{
    public string Zone { get; set; } = "";
    public string StateName { get; init; } = "";
    public string NextStateName { get; init; } = "";
    public string StateIcon { get; init; } = "";
    public string StateLabel => $"{StateIcon} {StateName}";
    public event PropertyChangedEventHandler? PropertyChanged;

    public string Countdown
    {
        get
        {
            var left = ExpiryUtc - DateTime.UtcNow;
            if (left <= TimeSpan.Zero) return "切换中";
            return left.TotalHours >= 1 ? $"{(int)left.TotalHours}:{left.Minutes:D2}:{left.Seconds:D2}" : $"{left.Minutes:D2}:{left.Seconds:D2}";
        }
    }

    public void RefreshCountdown() => PropertyChanged?.Invoke(this, new(nameof(Countdown)));
    public DateTime ExpiryUtc { get; set; }
    public string TimeLeftText
    {
        get
        {
            var rem = ExpiryUtc - DateTime.UtcNow;
            if (rem <= TimeSpan.Zero) return "切换中";
            return rem.TotalHours >= 1
                ? $"{(int)rem.TotalHours}h {rem.Minutes:D2}m"
                : $"{rem.Minutes}m {rem.Seconds:D2}s";
        }
    }
}

public class FissureItem : INotifyPropertyChanged
{
    public string Id { get; set; } = "";
    public string NodeZh { get; set; } = "";
    public string PlanetZh { get; set; } = "";
    public string MissionTypeZh { get; set; } = "";
    public string TierZh { get; set; } = "";
    public int TierOrder { get; set; }
    public bool IsSteelPath { get; set; }
    public bool IsStorm { get; set; }
    public DateTime ExpiryUtc { get; set; }
    public bool IsWatchedHighlight { get; set; }

    public event PropertyChangedEventHandler? PropertyChanged;
    public bool IsEndingSoon => (ExpiryUtc - DateTime.UtcNow).TotalMinutes is > 0 and < 5;
    public void RefreshCountdown()
    {
        PropertyChanged?.Invoke(this, new(nameof(TimeLeftText)));
        PropertyChanged?.Invoke(this, new(nameof(IsEndingSoon)));
    }
    public string Location => string.IsNullOrEmpty(PlanetZh) ? NodeZh : $"{PlanetZh} · {NodeZh}";

    public string ModeTag => IsSteelPath ? "钢铁" : (IsStorm ? "风暴" : "普通");
    public string TimeLeftText
    {
        get
        {
            var rem = ExpiryUtc - DateTime.UtcNow;
            return rem <= TimeSpan.Zero ? "已结束" : $"{(int)rem.TotalMinutes}m {rem.Seconds:D2}s";
        }
    }

    /// <summary>
    /// 严格对齐用户指定格式：前缀 + “—” + 节点 - 星球 + 剩余时间（不含派系）
    /// </summary>
    public string DisplayLine
    {
        get
        {
            var star = IsWatchedHighlight ? "⭐ [关注命中] " : "";
            var loc = string.IsNullOrEmpty(PlanetZh) ? NodeZh : $"{NodeZh} - {PlanetZh}";
            return $"{star}[{ModeTag}·{TierZh}] {MissionTypeZh} — {loc}   剩余 {TimeLeftText}";
        }
    }
}

public class BountyJobItem
{
    public string RegionKey { get; init; } = "";
    public string MissionTypeZh { get; init; } = "";
    public string TierKey { get; init; } = "";
    internal string RotationMissionKey { get; init; } = "";
    public string TierLabel => WorldStateService.BountyTiers.GetValueOrDefault(TierKey, "");
    public string WatchDetail => string.Join(" · ", new[] { RegionZh, TierLabel, LevelText == TierLabel ? "" : LevelText }.Where(text => text.Length > 0));
    public string RegionZh { get; set; } = "";
    public string TitleZh { get; set; } = "";
    public string SubDetailZh { get; set; } = "";
    public string LevelText { get; set; } = "";
    public bool IsWatchedHighlight { get; set; }
    public DateTime ExpiryUtc { get; set; }

    public string DisplayLine
    {
        get
        {
            var mark = IsWatchedHighlight ? "★ [关注命中] " : "";
            var sub = string.IsNullOrEmpty(SubDetailZh) ? "" : $" · {SubDetailZh}";
            var lv = string.IsNullOrEmpty(LevelText) ? "" : $" ({LevelText})";
            return $"{mark}[{RegionZh}] {TitleZh}{sub}{lv}";
        }
    }
}

public class ZhNodeInfo
{
    public string NodeZh { get; set; } = "";
    public string NodeEn { get; set; } = "";
    public string SystemZh { get; set; } = "";
    public string MissionZh { get; set; } = "";
}

public class ZhChallengeInfo
{
    public string NameZh { get; set; } = "";
    public string DescZh { get; set; } = "";
}

/// <summary>
/// 直连 DE 官方 api.warframe.com/cdn/worldState.php + 国际服简体中文客户端权威词典
/// </summary>
public partial class WorldStateService : IDisposable
{
    private static readonly HttpClient Http = CreateClient();

    private static readonly Dictionary<string, (string Zh, int Order)> ModifierTierMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["VoidT1"] = ("古纪", 1),
        ["VoidT2"] = ("前纪", 2),
        ["VoidT3"] = ("中纪", 3),
        ["VoidT4"] = ("后纪", 4),
        ["VoidT5"] = ("安魂", 5),
        ["VoidT6"] = ("全能", 6)
    };

    // 国际服简体中文客户端双衍王境五大心情循环（2 小时一轮）
    private static readonly string[] DuviriMoodsZh = { "喜悦", "愤怒", "嫉妒", "悲伤", "恐惧" };

    private readonly AppSettings _settings;
    private readonly Dictionary<string, ZhNodeInfo> _nodes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _missionTypes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _bountyTitles = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ZhChallengeInfo> _challenges = new(StringComparer.OrdinalIgnoreCase);

    private readonly HashSet<string> _seenFissures = new();
    private System.Threading.Timer? _pollTimer;
    private bool _firstFetch = true;

    public List<CycleStatusItem> Cycles { get; private set; } = new();
    public ResurgenceRotation? Resurgence { get; private set; }
    public List<FissureItem> Fissures { get; private set; } = new();
    public List<BountyJobItem> Bounties { get; private set; } = new();
    public DateTime LastUpdated { get; private set; }

    public event Action? Updated;
    public event Action<FissureItem>? WatchedFissureSpawned;

    public WorldStateService(AppSettings settings)
    {
        _settings = settings;
        _lastArbitrationHour = _arbHours.Keys.DefaultIfEmpty().Max();
        LoadZhWorldDict();
        ComputeDeterministicCycles(null);
    }

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("WfToolbox/2.0");
        return c;
    }

    private void LoadZhWorldDict()
    {
        var path = Path.Combine(AppPaths.DataDir, "zh_world_dict.json");
        if (!File.Exists(path)) return;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var root = doc.RootElement;
            var opts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };

            if (root.TryGetProperty("nodes", out var nEl))
            {
                var dict = JsonSerializer.Deserialize<Dictionary<string, ZhNodeInfo>>(nEl.GetRawText(), opts);
                if (dict != null)
                    foreach (var kv in dict) _nodes[kv.Key] = kv.Value;
            }
            if (root.TryGetProperty("missionTypes", out var mEl))
            {
                var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(mEl.GetRawText(), opts);
                if (dict != null)
                    foreach (var kv in dict) _missionTypes[kv.Key] = kv.Value;
            }
            if (root.TryGetProperty("bounties", out var bEl))
            {
                var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(bEl.GetRawText(), opts);
                if (dict != null)
                    foreach (var kv in dict) _bountyTitles[kv.Key] = kv.Value;
            }
            if (root.TryGetProperty("challenges", out var cEl))
            {
                var dict = JsonSerializer.Deserialize<Dictionary<string, ZhChallengeInfo>>(cEl.GetRawText(), opts);
                if (dict != null)
                    foreach (var kv in dict) _challenges[kv.Key] = kv.Value;
            }
        }
        catch { }
    }

    public void Start()
    {
        _ = RefreshAsync();
        _pollTimer = new System.Threading.Timer(_ => _ = RefreshAsync(), null, TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(60));
    }

    private int _refreshing;
    public async Task RefreshAsync()
    {
        if (Interlocked.Exchange(ref _refreshing, 1) != 0) return;
        try
        {
            var wsTask = Http.GetStringAsync("https://api.warframe.com/cdn/worldState.php");
            var invasionTask = TryGetInvasionsAsync();
            string? hubBountyJson = null;
            try
            {
                hubBountyJson = await Http.GetStringAsync("https://oracle.browse.wf/bounty-cycle");
            }
            catch { }

            var wsJson = await wsTask;
            ParseOfficialWorldState(wsJson, hubBountyJson, await invasionTask);
            LastUpdated = DateTime.Now;
            Updated?.Invoke();
        }
        catch
        {
            ComputeDeterministicCycles(null);
            Updated?.Invoke();
        }
        finally { Volatile.Write(ref _refreshing, 0); }
    }

    private static async Task<string?> TryGetInvasionsAsync()
    {
        try { return await Http.GetStringAsync("https://oracle.browse.wf/invasions"); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { return null; }
    }

    public void ReapplyFilterLocally()
    {
        foreach (var job in Bounties)
            job.IsWatchedHighlight = MatchesBountyWatch(job, _settings.BountyWatch);
        foreach (var f in Fissures)
            f.IsWatchedHighlight = MatchesWatchFilter(f, _settings.FissureWatch);

        Fissures = Fissures
            .OrderByDescending(f => f.IsWatchedHighlight)
            .ThenByDescending(f => f.IsSteelPath)
            .ThenBy(f => f.TierOrder)
            .ToList();
        Updated?.Invoke();
    }

    public void ParseOfficialWorldState(string worldStateJson, string? hubBountyJson = null, string? invasionsJson = null)
    {
        using var doc = JsonDocument.Parse(worldStateJson);
        var root = doc.RootElement;
        var nowUtc = DateTime.UtcNow;
        ReadTasks(root, invasionsJson, nowUtc);
        Resurgence = ResurgenceRotation.Read(root, nowUtc);

        var cetusBountyExpiry = ReadBounties(root, hubBountyJson, nowUtc);

        // 3. 更新四大开放世界周期时钟（夜灵平野、奥布山谷、魔胎之境、双衍王境）
        ComputeDeterministicCycles(cetusBountyExpiry);

        // 4. 解析当前虚空裂隙（普通 + 钢铁之路 ActiveMissions，以及九重天 VoidStorms）
        var fissures = new List<FissureItem>();
        if (root.TryGetProperty("ActiveMissions", out var amArr) && amArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var m in amArr.EnumerateArray())
            {
                var expiry = ReadMongoDateUtc(m, "Expiry");
                if (expiry <= nowUtc) continue;

                var id = ReadMongoOid(m, "_id");
                var nodeKey = m.TryGetProperty("Node", out var np) ? (np.GetString() ?? "") : "";
                var mtKey = m.TryGetProperty("MissionType", out var mp) ? (mp.GetString() ?? "") : "";
                var modKey = m.TryGetProperty("Modifier", out var modp) ? (modp.GetString() ?? "") : "";
                bool isHard = m.TryGetProperty("Hard", out var hp) && hp.ValueKind == JsonValueKind.True;

                var (nodeZh, planetZh, defaultMissionZh) = ResolveNode(nodeKey);
                var missionZh = _missionTypes.TryGetValue(mtKey, out var mZh) ? mZh : defaultMissionZh;
                var (tierZh, tierOrder) = ModifierTierMap.TryGetValue(modKey, out var tInfo) ? tInfo : (modKey, 9);

                var item = new FissureItem
                {
                    Id = id,
                    NodeZh = nodeZh,
                    PlanetZh = planetZh,
                    MissionTypeZh = missionZh,
                    TierZh = tierZh,
                    TierOrder = tierOrder,
                    IsSteelPath = isHard,
                    IsStorm = false,
                    ExpiryUtc = expiry
                };
                item.IsWatchedHighlight = MatchesWatchFilter(item, _settings.FissureWatch);
                fissures.Add(item);
                NotifyIfNewWatched(item);
            }
        }

        if (root.TryGetProperty("VoidStorms", out var vsArr) && vsArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var s in vsArr.EnumerateArray())
            {
                var expiry = ReadMongoDateUtc(s, "Expiry");
                if (expiry <= nowUtc) continue;

                var id = ReadMongoOid(s, "_id");
                var nodeKey = s.TryGetProperty("Node", out var np) ? (np.GetString() ?? "") : "";
                var modKey = s.TryGetProperty("ActiveMissionTier", out var modp) ? (modp.GetString() ?? "") : "";

                var (nodeZh, planetZh, missionZh) = ResolveNode(nodeKey);
                var (tierZh, tierOrder) = ModifierTierMap.TryGetValue(modKey, out var tInfo) ? tInfo : (modKey, 9);

                var item = new FissureItem
                {
                    Id = id,
                    NodeZh = nodeZh,
                    PlanetZh = planetZh,
                    MissionTypeZh = string.IsNullOrEmpty(missionZh) ? "前哨战" : missionZh,
                    TierZh = tierZh,
                    TierOrder = tierOrder,
                    IsSteelPath = false,
                    IsStorm = true,
                    ExpiryUtc = expiry
                };
                item.IsWatchedHighlight = MatchesWatchFilter(item, _settings.FissureWatch);
                fissures.Add(item);
                NotifyIfNewWatched(item);
            }
        }

        Fissures = fissures
            .OrderByDescending(f => f.IsWatchedHighlight)
            .ThenByDescending(f => f.IsSteelPath)
            .ThenBy(f => f.TierOrder)
            .ToList();

        _firstFetch = false;
    }

    private void NotifyIfNewWatched(FissureItem item)
    {
        if (_seenFissures.Add(item.Id) && !_firstFetch && item.IsWatchedHighlight)
        {
            WatchedFissureSpawned?.Invoke(item);
        }
    }

    private (string NodeZh, string PlanetZh, string MissionZh) ResolveNode(string nodeKey)
    {
        if (_nodes.TryGetValue(nodeKey, out var info))
            return (info.NodeZh, info.SystemZh, info.MissionZh);
        return (nodeKey, "", "未知任务");
    }

    private string ResolveBountyJobTitle(string jobTypePath)
    {
        if (_bountyTitles.TryGetValue(jobTypePath, out var zh) && !string.IsNullOrEmpty(zh))
            return zh;
        var last = jobTypePath.Split('/').LastOrDefault() ?? "赏金任务";
        return string.IsNullOrWhiteSpace(last) ? "赏金任务" : last;
    }

    private void ComputeDeterministicCycles(DateTime? cetusNightEndUtc)
    {
        var now = DateTime.UtcNow;

        // 1 & 3. 夜灵平野 (100m 白昼 + 50m 夜晚) 与 魔胎之境 (100m Fass + 50m Vome) 同步时钟
        DateTime nightEnd;
        if (cetusNightEndUtc.HasValue && cetusNightEndUtc.Value > now)
        {
            nightEnd = cetusNightEndUtc.Value;
        }
        else
        {
            // 基准纪元校准
            var cetusEpoch = new DateTime(2020, 1, 1, 0, 13, 48, DateTimeKind.Utc);
            double cycleSec = 9000.0; // 150 mins
            double pos = (((now - cetusEpoch).TotalSeconds % cycleSec) + cycleSec) % cycleSec;
            nightEnd = now.AddSeconds(cycleSec - pos);
        }

        var remToNightEnd = nightEnd - now;
        bool isDay = remToNightEnd.TotalMinutes > 50.0;
        DateTime cetusPhaseEnd = isDay ? nightEnd.AddMinutes(-50.0) : nightEnd;

        // 2. 奥布山谷 (400s 温暖 + 1200s 寒冷 = 1600s)
        var vallisEpoch = new DateTime(2018, 11, 10, 8, 13, 48, DateTimeKind.Utc);
        double vPos = (((now - vallisEpoch).TotalSeconds % 1600.0) + 1600.0) % 1600.0;
        bool isWarm = vPos < 400.0;
        DateTime vallisPhaseEnd = now.AddSeconds(isWarm ? (400.0 - vPos) : (1600.0 - vPos));

        // 4. 双衍王境五大心情 (7200s = 2h 一轮：喜悦 -> 愤怒 -> 嫉妒 -> 悲伤 -> 恐惧)
        long nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        long duvOffset = nowUnix - 1682524800L;
        int moodIdx = (int)(((duvOffset / 7200L) % 5 + 5) % 5);
        long remDuvSec = 7200L - (((duvOffset % 7200L) + 7200L) % 7200L);
        string duvMoodZh = DuviriMoodsZh[moodIdx];
        string nextDuvMoodZh = DuviriMoodsZh[(moodIdx + 1) % DuviriMoodsZh.Length];

        Cycles = new List<CycleStatusItem>
        {
            new() { Zone = "夜灵平野", StateIcon = isDay ? "☀" : "🌙", StateName = isDay ? "白昼" : "夜晚", ExpiryUtc = cetusPhaseEnd },
            new() { Zone = "奥布山谷", StateIcon = isWarm ? "🔥" : "❄", StateName = isWarm ? "温暖" : "寒冷", ExpiryUtc = vallisPhaseEnd },
            new() { Zone = "魔胎之境", StateIcon = isDay ? "🔶" : "🔷", StateName = isDay ? "Fass" : "Vome", ExpiryUtc = cetusPhaseEnd },
            new()
            {
                Zone = "双衍王境", StateIcon = "🎭", StateName = duvMoodZh,
                NextStateName = nextDuvMoodZh, ExpiryUtc = now.AddSeconds(remDuvSec)
            }
        };
    }

    private static string[] ExtraFissureMissions(FissureWatchFilter filter) =>
        filter.ExtraCustomTypes?.Split([',', '，', '、', '/', ' ', '\t', '\r', '\n'],
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [];

    internal static bool HasFissureWatchSelection(FissureWatchFilter filter) =>
        filter.WatchedModes.Count > 0 && filter.WatchedTiers.Count > 0;

    private static string FissureMissionKey(string name) => name == "虚空级联" ? "虚空覆涌" : name;

    private static readonly string[] FissureMissions =
    [
        "歼灭", "捕获", "破坏", "防御", "生存", "中断", "移动防御", "拦截", "虚空覆涌",
        "挖掘", "救援", "间谍", "强袭", "虚空洪流", "元素转换", "护送", "前哨战", "爆发"
    ];

    // 保留旧配置中的额外选项，轮换出现新类型时直接采用解析后的任务名称。
    internal IEnumerable<string> FissureMissionOptions(FissureWatchFilter watch) =>
        FissureMissions.Concat(Fissures.Select(f => f.MissionTypeZh))
            .Concat(watch.WatchedMissionTypes).Concat(ExtraFissureMissions(watch))
            .Where(name => !string.IsNullOrWhiteSpace(name)).Select(FissureMissionKey)
            .Distinct(StringComparer.OrdinalIgnoreCase);

    internal static bool WatchesFissureMission(FissureWatchFilter filter, string mission) =>
        filter.WatchedMissionTypes.Concat(ExtraFissureMissions(filter)).Any(type =>
            string.Equals(FissureMissionKey(type), FissureMissionKey(mission), StringComparison.OrdinalIgnoreCase));

    internal static void ToggleFissureMission(FissureWatchFilter filter, string mission)
    {
        if (!WatchesFissureMission(filter, mission))
        {
            filter.WatchedMissionTypes.Add(mission);
            return;
        }
        bool Matches(string type) => string.Equals(FissureMissionKey(type), FissureMissionKey(mission), StringComparison.OrdinalIgnoreCase);
        filter.WatchedMissionTypes.RemoveAll(Matches);
        var extra = ExtraFissureMissions(filter);
        if (extra.Any(Matches)) filter.ExtraCustomTypes = string.Join("、", extra.Where(type => !Matches(type)));
    }

    public static bool MatchesWatchFilter(FissureItem f, FissureWatchFilter filter) =>
        filter.WatchedModes.Contains(f.ModeTag) && filter.WatchedTiers.Contains(f.TierZh) &&
        ((filter.WatchedMissionTypes.Count == 0 && ExtraFissureMissions(filter).Length == 0) ||
         WatchesFissureMission(filter, f.MissionTypeZh));

    public CycleStatusItem[] GetMiniBarCycles() =>
        Cycles.Where(c => _settings.MiniBarWorlds.Contains(c.Zone)).ToArray();

    private static DateTime ReadMongoDateUtc(JsonElement parent, string prop)
    {
        if (parent.TryGetProperty(prop, out var p) &&
            p.TryGetProperty("$date", out var d) &&
            d.TryGetProperty("$numberLong", out var nl))
        {
            var s = nl.ValueKind == JsonValueKind.String ? nl.GetString() : nl.ToString();
            if (long.TryParse(s, out long ms))
                return DateTimeOffset.FromUnixTimeMilliseconds(ms).UtcDateTime;
        }
        return DateTime.UtcNow.AddMinutes(10);
    }

    private static string ReadMongoOid(JsonElement parent, string prop)
    {
        if (parent.TryGetProperty(prop, out var p) && p.TryGetProperty("$oid", out var oid))
            return oid.GetString() ?? Guid.NewGuid().ToString("N");
        return Guid.NewGuid().ToString("N");
    }

    public void Dispose()
    {
        _pollTimer?.Dispose();
    }
}

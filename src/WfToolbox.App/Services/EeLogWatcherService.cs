using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace WfToolbox.App.Services;

public enum GameScene
{
    Offline,
    Orbiter,
    Hub,
    InMission
}

public class LogDetectionEvent
{
    public DateTime Timestamp { get; init; } = DateTime.Now;
    public string Kind { get; init; } = "";
    public string Detail { get; init; } = "";
    public string? FolderCode { get; init; }
    public string? VariantCode { get; init; }
    public string? CustomHud { get; init; }
}

/// <summary>
/// 无锁增量读取 %LOCALAPPDATA%\Warframe\EE.log（绝不与 WFInfo 争抢 DBWIN_BUFFER）
/// </summary>
public class EeLogWatcherService : IDisposable
{
    private static readonly Dictionary<string, string> MissionTypeNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["MT_SURVIVAL"] = "生存",
        ["MT_EXTERMINATION"] = "歼灭",
        ["MT_CAPTURE"] = "捕获",
        ["MT_DEFENSE"] = "防御",
        ["MT_MOBILE_DEFENSE"] = "移动防御",
        ["MT_SABOTAGE"] = "破坏",
        ["MT_RESCUE"] = "救援",
        ["MT_INTEL"] = "间谍",
        ["MT_ASSASSINATION"] = "刺杀",
        ["MT_EXCAVATE"] = "挖掘",
        ["MT_TERRITORY"] = "拦截",
        ["MT_ARTIFACT"] = "中断",
        ["MT_VOID_CASCADE"] = "虚空覆涌",
        ["MT_CORRUPTION"] = "虚空洪流",
        ["MT_ARMAGEDDON"] = "虚空决战",
        ["MT_ALCHEMY"] = "元素转换",
        ["MT_RACKET"] = "黑产",
        ["MT_MAYHEM"] = "作乱",
        ["MT_ESCORT"] = "护送",
        ["MT_RETRIEVAL"] = "劫持",
        ["MT_HIVE"] = "清巢",
        ["MT_LEGACY_HARVEST"] = "传承种收割",
        ["MT_LANDSCAPE"] = "开放世界",
        ["MT_ENDLESS_EXTERMINATION"] = "圣殿突袭",
        ["MT_ARENA"] = "竞技场"
    };

    private static readonly Lazy<Dictionary<string, string>> NodeDisplayNames = new(LoadNodeDisplayNames);

    private static Dictionary<string, string> LoadNodeDisplayNames()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var path = Path.Combine(Models.AppPaths.DataDir, "zh_world_dict.json");
            if (!File.Exists(path)) return map;
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
            if (doc.RootElement.TryGetProperty("nodes", out var nodes) && nodes.ValueKind == System.Text.Json.JsonValueKind.Object)
            {
                foreach (var prop in nodes.EnumerateObject())
                {
                    if (prop.Value.ValueKind == System.Text.Json.JsonValueKind.Object)
                    {
                        var sys = prop.Value.TryGetProperty("systemZh", out var s) ? s.GetString() : "";
                        var node = prop.Value.TryGetProperty("nodeZh", out var n) ? n.GetString() : "";
                        if (!string.IsNullOrWhiteSpace(sys) && !string.IsNullOrWhiteSpace(node))
                            map[prop.Name] = $"{sys} · {node}";
                        else if (!string.IsNullOrWhiteSpace(node))
                            map[prop.Name] = node;
                    }
                    else if (prop.Value.ValueKind == System.Text.Json.JsonValueKind.String)
                    {
                        var val = prop.Value.GetString();
                        if (!string.IsNullOrWhiteSpace(val)) map[prop.Name] = val;
                    }
                }
            }
        }
        catch { }
        return map;
    }

    internal static string ResolveNodeLabel(string nodeCode) =>
        !string.IsNullOrWhiteSpace(nodeCode) && NodeDisplayNames.Value.TryGetValue(nodeCode, out var label)
            ? label
            : "";

    private static readonly Regex RxLoggedIn = new(@"^(?:[\d.]+ )?Sys \[Info\]: Logged in (.+)$", RegexOptions.Compiled);
    private static readonly Regex RxCachedMissionName = new(@"ThemedSquadOverlay\.lua: Cached mission name=(.+)$", RegexOptions.Compiled);
    private static readonly Regex RxTrailingNodeTag = new(@"\s*\((?:Tau|Sol|Clan|Settlement|Event)Node[A-Za-z0-9_]+\)\s*$", RegexOptions.Compiled);
    private static readonly Regex RxMissionName = new(@"ThemedSquadOverlay\.lua: Mission name:\s*(.+)$", RegexOptions.Compiled);
    private static readonly Regex RxMissionType = new(@"SyncAutoPopulatedConsumables for mission (\S+) with location (\S+)", RegexOptions.Compiled);
    private static readonly Regex RxConnectedLevel = new(@"===\[\s*Game successfully connected to:\s*(\S+)\s*\]===", RegexOptions.Compiled);
    private static readonly Regex RxCustomHud = new(@"Created /Lotus/Interface/PowerSuitCustomHuds/([A-Za-z0-9_]+)\.swf", RegexOptions.Compiled);
    private static readonly Regex RxWhisperTab = new(@"ChatRedux\.lua:\s*ChatRedux::AddTab:\s*Adding tab with channel name:\s*F(.+?)\s+to index\s+\d+", RegexOptions.Compiled);

    private readonly string _logPath;
    private System.Threading.Timer? _tailTimer;
    private long _lastOffset;
    private readonly byte[] _readBuffer = new byte[65536];
    private readonly MemoryStream _unfinishedLine = new();
    private long? _relicClockOffsetMs;
    private volatile bool _disposed;
    private readonly WarframeCatalog _catalog;
    private int _reading;
    private readonly LocalAvatarLoadout _localLoadout;
    private bool _restoring;
    private LogDetectionEvent? _restoredSuit;
    private LogDetectionEvent? _restoredScene;
    internal bool IsArsenalOpen => _localLoadout.ArsenalOpen;
    internal string? ConfirmedWarframeFamily => _localLoadout.ConfirmedFolder;
    internal WarframeInfo? LastConfirmedWarframe => _localLoadout.LastConfirmedWarframe;

    public string PlayerName { get; private set; } = "";
    public GameScene CurrentScene { get; private set; } = GameScene.Offline;
    public string CurrentMissionName { get; private set; } = "";
    public string CurrentMissionType { get; private set; } = "";
    public string CurrentNodeCode { get; private set; } = "";
    public string CurrentLevelPath { get; private set; } = "";
    public bool IsSteelPath { get; private set; }
    public bool IsRelicRewardOpen { get; private set; }
    public bool IsRivenRerollScreenOpen { get; private set; }
    private volatile bool _isModStationOpen;
    public bool IsModStationOpen => _isModStationOpen;
    private bool _pendingRivenCycleDialog;
    private readonly HashSet<string> _relicRewardPlayers = new(StringComparer.Ordinal);
    internal int RelicRewardCount { get; private set; }

    private readonly DojoTradeReader _dojo = new();
    internal event Action<DojoTrade, string>? TradeConfirmed;
    internal event Action<NemesisShopKind?>? NemesisShopOpened;
    internal event Action<NemesisShopKind, string>? NemesisShopWeaponPreviewed;
    internal event Action? NemesisShopClosed;
    private bool _nemesisShopOpen;
    public event Action<LogDetectionEvent>? DetectionRaised;
    public MissionRunJournal? TaskJournal { get; init; }
    public event Action? StateUpdated;

    public EeLogWatcherService(string logPath, WarframeCatalog? catalog = null)
    {
        _logPath = logPath;
        _catalog = catalog ?? new WarframeCatalog();
        _localLoadout = new LocalAvatarLoadout(_catalog);
    }

    public void Start(bool replayExistingTail = true)
    {
        if (replayExistingTail && File.Exists(_logPath))
        {
            ReadIncremental(initialReplay: true);
        }
        if (!_disposed)
            _tailTimer = new System.Threading.Timer(_ => ReadIncremental(false), null, 350, 350);
    }

    private readonly RelicTiming _relicTiming = new();
    internal event Action<RelicRound?>? RelicChanged;

    internal void ReadIncremental(bool initialReplay)
    {
        if (Interlocked.Exchange(ref _reading, 1) != 0) return;
        var previousRound = _relicTiming.Current;
        try
        {
            var info = new FileInfo(_logPath);
            if (!info.Exists) return;
            if (!initialReplay && info.Length == _lastOffset) return;

            using var fs = new FileStream(_logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (fs.Length < _lastOffset)
            {
                // 游戏重新启动覆盖了 EE.log，自动复位状态并从头读取
                ResetStateForRestart();
                _lastOffset = 0;
            }

            if (fs.Length == _lastOffset) return;

            fs.Seek(_lastOffset, SeekOrigin.Begin);
            _restoring = initialReplay;
            // 只推进到完整换行。跨轮询拆开的 UTF-8 玩家名与半行留到下次一起解码。
            _unfinishedLine.SetLength(0);
            int count;
            while ((count = fs.Read(_readBuffer, 0, _readBuffer.Length)) > 0)
            {
                int start = 0;
                for (int i = 0; i < count; i++)
                {
                    if (_readBuffer[i] != (byte)'\n') continue;
                    string line;
                    if (_unfinishedLine.Length == 0)
                        line = Encoding.UTF8.GetString(_readBuffer, start, i - start);
                    else
                    {
                        _unfinishedLine.Write(_readBuffer, start, i - start);
                        line = Encoding.UTF8.GetString(_unfinishedLine.GetBuffer(), 0, (int)_unfinishedLine.Length);
                        _unfinishedLine.SetLength(0);
                    }
                    ProcessLine(line.TrimEnd('\r'), isReplay: initialReplay);
                    start = i + 1;
                }
                _unfinishedLine.Write(_readBuffer, start, count - start);
                _lastOffset = fs.Position - _unfinishedLine.Length;
            }
            if (initialReplay)
            {
                _restoring = false;
                if (_restoredSuit != null) Raise(_restoredSuit);
                if (_restoredScene != null) Raise(_restoredScene);
                NotifyState();
            }
        }
        catch
        {
            // 忽略文件切换瞬间的共享异常
        }
        finally
        {
            _restoring = false;
            try
            {
                if (!initialReplay && previousRound != _relicTiming.Current)
                    RelicChanged?.Invoke(_relicTiming.Current);
            }
            finally { Volatile.Write(ref _reading, 0); }
        }
    }

    private void ResetStateForRestart()
    {
        _dojo.Reset();
        Coda.Reset();
        Hunt.ResetSession();
        Thralls.Reset();
        Duels.Reset();
        EquippedRequiems = [];
        RequiemsChanged?.Invoke();
        _lichStartAt = null;
        EquippedAntivirus = [];
        AntivirusChanged?.Invoke();
        LichScreenClosed?.Invoke();
        _relicTiming.Reset();
        _relicClockOffsetMs = null;
        TaskJournal?.ResetSession();
        ResetLocalAvatar();
        PlayerName = "";
        _restoredScene = _restoredSuit = null;
        CurrentScene = GameScene.Offline;
        CurrentMissionName = "";
        CurrentMissionType = "";
        CurrentNodeCode = "";
        CurrentLevelPath = "";
        IsSteelPath = false;
        IsRelicRewardOpen = false;
        RelicRewardCount = 0;
        _relicRewardPlayers.Clear();
        IsRivenRerollScreenOpen = false;
        _isModStationOpen = false;
        _pendingRivenCycleDialog = false;
        NotifyState();
    }

    internal CodaLog Coda { get; } = new();
    internal KuvaHuntLog Hunt { get; } = new();
    internal LichDuelLog Duels { get; } = new();
    internal ThrallLog Thralls { get; } = new();
    internal event Action<int>? LichIntro;
    internal event Action<int>? LichScreenOpened;
    internal event Action? LichScreenClosed;
    internal event Action? AntivirusChanged;
    internal int[] EquippedAntivirus { get; private set; } = [];
    private bool _manualScreen;

    internal event Action? RequiemsChanged;
    internal string[] EquippedRequiems { get; private set; } = [];

    private void ObserveRequiem(string line, bool replay)
    {
        const string prefix = "DiegeticUpgradeCards.lua: mod: ";
        if (!line.Contains("/Mods/Immortal/Immortal", StringComparison.Ordinal)) return;
        int start = line.IndexOf(prefix, StringComparison.Ordinal);
        if (start < 0) return;
        start += prefix.Length;
        int end = line.IndexOf(" - installed: ", start, StringComparison.Ordinal);
        if (end <= start) return;
        var name = line[start..end];
        if (name is not ("Lohk" or "Xata" or "Jahu" or "Vome" or "Ris" or "Fass" or "Netra" or "Khra" or "Oull")) return;
        // 安装事件没有槽位编号，只保留卡名集合。
        var remaining = EquippedRequiems.Where(x => x != name);
        EquippedRequiems = line.Contains(" - installed: true ", StringComparison.Ordinal)
            ? remaining.Append(name).TakeLast(3).ToArray() : remaining.ToArray();
        if (!replay) RequiemsChanged?.Invoke();
    }

    private void ObserveAntivirus(string line, bool replay)
    {
        const string prefix = " (/Lotus/Upgrades/Mods/Immortal/Antivirus";
        int pos = line.IndexOf(prefix, StringComparison.Ordinal);
        if (pos < 0 || !line.EndsWith("Mod)", StringComparison.Ordinal)) return;
        int id = line[(pos + prefix.Length)..^4] switch
        {
            "One" => 0, "Two" => 1, "Three" => 2, "Four" => 3,
            "Five" => 4, "Six" => 5, "Seven" => 6, "Eight" => 7, _ => -1
        };
        if (id < 0) return;
        var action = line.AsSpan(0, pos);
        if (action.EndsWith("installed: true") && !EquippedAntivirus.Contains(id))
            EquippedAntivirus = EquippedAntivirus.Append(id).TakeLast(3).ToArray();
        else if (action.EndsWith("installed: false") && EquippedAntivirus.Contains(id))
            EquippedAntivirus = EquippedAntivirus.Where(x => x != id).ToArray();
        else return;
        if (!replay) AntivirusChanged?.Invoke();
    }

    private double? _lichStartAt;
    private bool _hasNemesisPopup;
    private string? _lastShopPreviewWeapon;
    private long _lastShopPreviewTick;

    private void ObserveNemesisShop(string line, bool replay)
    {
        if (replay) return;
        if (line.Contains("DErgoGlastSpecialPerrin", StringComparison.Ordinal))
        {
            _nemesisShopOpen = true;
            _lastShopPreviewWeapon = null;
            NemesisShopOpened?.Invoke(NemesisShopKind.TenetGlast);
            return;
        }
        if (line.Contains("DOpenStore", StringComparison.Ordinal) && line.Contains("Eleanor", StringComparison.Ordinal))
        {
            _nemesisShopOpen = true;
            _lastShopPreviewWeapon = null;
            NemesisShopOpened?.Invoke(NemesisShopKind.CodaEleanor);
            return;
        }
        if (line.Contains("Created /Lotus/Interface/ModularWeaponCrafting.swf", StringComparison.Ordinal))
        {
            if (!_nemesisShopOpen)
            {
                _nemesisShopOpen = true;
                _lastShopPreviewWeapon = null;
                NemesisShopOpened?.Invoke(null);
            }
            return;
        }
        if (!_nemesisShopOpen) return;

        if (line.Contains("ActivateActionSet: Warframe", StringComparison.Ordinal) ||
            line.Contains("TennoHubInputFilter", StringComparison.Ordinal) ||
            line.Contains("CmdShowPauseMenu", StringComparison.Ordinal))
        {
            _nemesisShopOpen = false;
            _lastShopPreviewWeapon = null;
            NemesisShopClosed?.Invoke();
            return;
        }

        // 点击武器瞬间会立刻写出 ResourceLoader（比 Resource load completed 早 150~200ms，界面文字已先切换）
        // 同时保留 Resource load completed 兜底，并对同一武器 400ms 内去重避免重复触发
        if ((line.Contains("ResourceLoader ", StringComparison.Ordinal) ||
             line.Contains("Resource load completed", StringComparison.Ordinal)) &&
            line.Contains("/Lotus/Weapons/", StringComparison.Ordinal) &&
            NemesisShopService.MatchAssetTokenInLogLine(line) is { } weapon)
        {
            long now = Environment.TickCount64;
            if (string.Equals(_lastShopPreviewWeapon, weapon.NameEn, StringComparison.OrdinalIgnoreCase) &&
                now - _lastShopPreviewTick < 400)
                return;

            _lastShopPreviewWeapon = weapon.NameEn;
            _lastShopPreviewTick = now;
            NemesisShopWeaponPreviewed?.Invoke(weapon.Shop, weapon.NameEn);
        }
    }

    private void ObserveLichIntro(string line, bool replay)
    {
        int space = line.IndexOf(' ');
        if (space < 1 || !double.TryParse(line.AsSpan(0, space), System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out double time)) return;
        if (line.EndsWith("NemesisTest.lua: DBG: HudVis 0", StringComparison.Ordinal))
        {
            _lichStartAt = null;
            if (!replay) LichScreenClosed?.Invoke();
            return;
        }
        bool manual = line.EndsWith("Created /Lotus/Interface/Test/NemesisTest.swf", StringComparison.Ordinal);
        if (manual || line.EndsWith("NemesisShipTransmissions.lua: personal", StringComparison.Ordinal))
        {
            _manualScreen = manual;
            _lichStartAt = time;
            _hasNemesisPopup = false;
            return;
        }
        if (_lichStartAt is not double start || time - start is < 0 or > 6) return;
        if (line.EndsWith("Created /Lotus/Interface/NemesisPopup.swf", StringComparison.Ordinal))
            _hasNemesisPopup = true;
        const string marker = "SetupNemesis.lua: mission, faction, ally; false, ";
        int pos = line.IndexOf(marker, StringComparison.Ordinal);
        if ((!_manualScreen && !_hasNemesisPopup) || pos < 0) return;
        _lichStartAt = null;
        int mode = line[(pos + marker.Length)..] switch
        {
            "Grineer, false" => 0,
            "Corpus, false" => 1,
            "Techrot, false" => 2,
            _ => -1
        };
        if (mode < 0) return;
        if (!_manualScreen && mode == 2 && TaskJournal != null) Coda.Start(TaskJournal.TimeOf(line));
        if (replay) return;
        if (_manualScreen) LichScreenOpened?.Invoke(mode);
        else LichIntro?.Invoke(mode);
    }

    private int EstimateRelicLineAgeMs(string line, long nowTick)
    {
        if (TryParseLogSecondsMs(line, out long logMs))
        {
            long offset = nowTick - logMs;
            if (_relicClockOffsetMs is not long current || offset < current || offset - current > 120_000)
                _relicClockOffsetMs = offset;
            return (int)Math.Clamp(nowTick - (_relicClockOffsetMs.Value + logMs), 0, 60000);
        }
        var time = TaskJournal?.TimeOf(line) ?? default;
        return time == default ? 0 : (int)Math.Clamp((DateTime.UtcNow - time).TotalMilliseconds, 0, 60000);
    }

    private static bool TryParseLogSecondsMs(string line, out long logMs)
    {
        logMs = 0;
        if (line.Length < 4 || !char.IsAsciiDigit(line[0])) return false;
        int space = line.IndexOf(' ');
        if (space < 1 || !double.TryParse(line.AsSpan(0, space), System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out double seconds) || !double.IsFinite(seconds) || seconds < 0)
            return false;
        logMs = (long)Math.Round(seconds * 1000.0);
        return true;
    }

    public void ProcessLine(string line, bool isReplay = false)
    {
        if (string.IsNullOrWhiteSpace(line)) return;
        if (!isReplay && TryParseLogSecondsMs(line, out long sampleLogMs))
        {
            long sampleOffset = Environment.TickCount64 - sampleLogMs;
            if (_relicClockOffsetMs is not long cur || sampleOffset < cur || sampleOffset - cur > 120_000)
                _relicClockOffsetMs = sampleOffset;
        }
        TaskJournal?.Observe(line, PlayerName, isReplay);
        if (!isReplay && _dojo.Observe(line, line.Contains("Dialog.lua: Dialog::Create", StringComparison.Ordinal)
            ? TaskJournal?.TimeOf(line) ?? default : default, false) is { } trade && PlayerName.Length > 0)
            TradeConfirmed?.Invoke(trade, PlayerName);
        Coda.Observe(line, PlayerName, TaskJournal, isReplay);
        Hunt.Observe(line, isReplay);
        Thralls.Observe(line, isReplay);
        if (TaskJournal != null) Duels.Observe(line, PlayerName, TaskJournal, isReplay);
        if (line.Contains("DiegeticUpgradeCards.lua: mod:", StringComparison.Ordinal))
        {
            ObserveAntivirus(line, isReplay);
            ObserveRequiem(line, isReplay);
        }
        ObserveNemesisShop(line, isReplay);
        if (line.Contains("Nemesis", StringComparison.Ordinal)) ObserveLichIntro(line, isReplay);
        if (!isReplay && (line.Contains("VoidProjections:", StringComparison.Ordinal) ||
            line.Contains("ProjectionRewardChoice.", StringComparison.Ordinal) ||
            line.Contains("ProjectionsCountdown.lua: Initialize timer", StringComparison.Ordinal)))
        {
            long nowTick = Environment.TickCount64;
            int age = EstimateRelicLineAgeMs(line, nowTick);
            _relicTiming.Observe(line, nowTick, age);
        }
        if (line.Contains("DiegeticArtifactCards.lua: DBG: HudVis 1", StringComparison.Ordinal) ||
            line.Contains("Sys [Info]: Created /Lotus/Interface/DiegeticArtifactCards.swf", StringComparison.Ordinal) ||
            line.Contains("Sys [Info]: Created /Lotus/Interface/OmegaRerollSelection.swf", StringComparison.Ordinal))
        {
            _isModStationOpen = true;
        }
        else if (line.Contains("DiegeticArtifactCards.lua: DBG: HudVis 0", StringComparison.Ordinal))
        {
            bool hadModStation = _isModStationOpen || IsRivenRerollScreenOpen;
            _isModStationOpen = false;
            IsRivenRerollScreenOpen = _pendingRivenCycleDialog = false;
            if (!isReplay && hadModStation)
                Raise(new LogDetectionEvent { Kind = "RivenRerollClosed", Detail = "关闭 MOD 仓库" });
            return;
        }

        // 0. 实时私聊会话标签创建监听（启动回放历史日志时不触发提醒）
        if (!isReplay && line.Contains("ChatRedux::AddTab: Adding tab with channel name: F", StringComparison.Ordinal))
        {
            var mWhisper = RxWhisperTab.Match(line);
            if (mWhisper.Success)
            {
                var rawSender = mWhisper.Groups[1].Value;
                var cleanSender = new string(rawSender.Where(c => c < '\uE000' || c > '\uF8FF').ToArray()).Trim();
                if (!string.IsNullOrEmpty(cleanSender))
                {
                    Raise(new LogDetectionEvent
                    {
                        Kind = "WhisperTabAdded",
                        Detail = cleanSender
                    });
                }
                return;
            }
        }

        // 1. 登录玩家识别
        if (line.Contains("Logged in ", StringComparison.Ordinal))
        {
            var mLogin = RxLoggedIn.Match(line);
            if (mLogin.Success)
            {
                ResetLocalAvatar();
                _restoredSuit = null;
                PlayerName = LocalAvatarLoadout.PlayerKey(mLogin.Groups[1].Value);
                NotifyState();
                return;
            }
        }

        var confirmedFamily = _localLoadout.ConfirmedFolder;
        if (_localLoadout.Read(line, PlayerName) is { } ownedSuit)
        {
            Raise(ownedSuit);
            return;
        }
        if (confirmedFamily != null && _localLoadout.ConfirmedFolder == null)
            Raise(new LogDetectionEvent { Kind = "LocalAvatarSuitPending" });
        // 3. 任务显示名称与钢铁之路识别
        if (line.Contains("Cached mission name=", StringComparison.Ordinal))
        {
            var mCached = RxCachedMissionName.Match(line);
            if (mCached.Success)
            {
                var cachedName = RxTrailingNodeTag.Replace(mCached.Groups[1].Value.Trim(), "").Trim();
                if (!string.IsNullOrEmpty(cachedName) && !cachedName.StartsWith("/Lotus/", StringComparison.OrdinalIgnoreCase))
                {
                    CurrentMissionName = cachedName;
                    IsSteelPath = CurrentMissionName.Contains("钢铁之路", StringComparison.OrdinalIgnoreCase) ||
                                  CurrentMissionName.Contains("Steel Path", StringComparison.OrdinalIgnoreCase);
                    NotifyState();
                }
                return;
            }
        }

        if (line.Contains("Mission name:", StringComparison.Ordinal))
        {
            var mMission = RxMissionName.Match(line);
            if (mMission.Success)
            {
                var rawMission = mMission.Groups[1].Value.Trim();
                // TAU 熔城赏金等任务会在 Cached mission name 之后紧跟一条原始 /Lotus/Language/... 挑战路径，忽略原始路径避免覆盖已汉化的任务名
                if (rawMission.StartsWith("/Lotus/", StringComparison.OrdinalIgnoreCase))
                {
                    if (string.IsNullOrEmpty(CurrentMissionName) || CurrentMissionName.StartsWith("/Lotus/", StringComparison.OrdinalIgnoreCase))
                    {
                        var fallback = ResolveNodeLabel(CurrentNodeCode);
                        if (!string.IsNullOrEmpty(fallback))
                        {
                            CurrentMissionName = fallback;
                            NotifyState();
                        }
                    }
                    return;
                }
                CurrentMissionName = rawMission;
                IsSteelPath = CurrentMissionName.Contains("钢铁之路", StringComparison.OrdinalIgnoreCase) ||
                              CurrentMissionName.Contains("Steel Path", StringComparison.OrdinalIgnoreCase);
                NotifyState();
                return;
            }
        }

        if (line.Contains("_Hard\"", StringComparison.Ordinal) || line.Contains("_Hard", StringComparison.Ordinal) && line.Contains("Pending mission:", StringComparison.Ordinal))
        {
            IsSteelPath = true;
        }

        // 4. 精确任务类型识别
        if (line.Contains("SyncAutoPopulatedConsumables for mission ", StringComparison.Ordinal))
        {
            var mType = RxMissionType.Match(line);
            if (mType.Success)
            {
                var rawType = mType.Groups[1].Value;
                CurrentNodeCode = mType.Groups[2].Value;
                CurrentMissionType = MissionTypeNames.TryGetValue(rawType, out var zh) ? zh : rawType;
                if (string.IsNullOrEmpty(CurrentMissionName) || CurrentMissionName.StartsWith("/Lotus/", StringComparison.OrdinalIgnoreCase))
                {
                    var nodeLabel = ResolveNodeLabel(CurrentNodeCode);
                    if (!string.IsNullOrEmpty(nodeLabel))
                        CurrentMissionName = nodeLabel;
                }
                NotifyState();
                return;
            }
        }

        // 5. 地图连接完成 -> 场景切换（飞船 / 主城 / 战斗任务中）
        if (line.Contains("Game successfully connected to:", StringComparison.Ordinal))
        {
            var mConn = RxConnectedLevel.Match(line);
            if (mConn.Success)
            {
                if (_isModStationOpen)
                {
                    _isModStationOpen = false;
                    IsRivenRerollScreenOpen = _pendingRivenCycleDialog = false;
                    if (!isReplay)
                        Raise(new LogDetectionEvent { Kind = "RivenRerollClosed", Detail = "地图切换，关闭 MOD 仓库" });
                }
                var level = mConn.Groups[1].Value;
                CurrentLevelPath = level;
                var prevScene = CurrentScene;
                _relicTiming.Reset();
                var hadRelicReward = IsRelicRewardOpen;
                IsRelicRewardOpen = false;

                if (level.Contains("TNWDrifterCampMain", StringComparison.OrdinalIgnoreCase) ||
                    level.Contains("Liset", StringComparison.OrdinalIgnoreCase) ||
                    level.Contains("Orbiter", StringComparison.OrdinalIgnoreCase))
                {
                    CurrentScene = GameScene.Orbiter;
                    CurrentMissionName = "";
                    CurrentMissionType = "";
                    IsSteelPath = false;
                }
                else if (level.Contains("Hub", StringComparison.OrdinalIgnoreCase) ||
                         level.Contains("Relay", StringComparison.OrdinalIgnoreCase) ||
                         level.Contains("Dojo", StringComparison.OrdinalIgnoreCase))
                {
                    CurrentScene = GameScene.Hub;
                }
                else
                {
                    CurrentScene = GameScene.InMission;
                }

                Raise(new LogDetectionEvent
                {
                    Kind = CurrentScene == GameScene.InMission ? "EnteredMission" : "EnteredSafeZone",
                    Detail = $"地图加载完成：{CurrentScene} ({ (string.IsNullOrEmpty(CurrentMissionName) ? Path.GetFileName(level) : CurrentMissionName) })"
                });

                if (prevScene != CurrentScene || hadRelicReward)
                    NotifyState();
                return;
            }
        }

        // 6. 航道星舰的本人角色使用通用飞行控制器，出生时用本地专属 HUD 补足战甲系列。
        if (line.Contains("PowerSuitCustomHuds/", StringComparison.Ordinal))
        {
            var mHud = RxCustomHud.Match(line);
            if (mHud.Success)
            {
                var hudName = mHud.Groups[1].Value;
                var localHud = _catalog.ResolveFromCustomHud(hudName);
                if (localHud != null && _localLoadout.ConfirmLocalHud(hudName, localHud, line) is { } spaceSuit)
                {
                    Raise(spaceSuit);
                    return;
                }

                if (localHud != null && (ConfirmedWarframeFamily == null || ConfirmedWarframeFamily == localHud.FolderCode))
                {
                    Raise(new LogDetectionEvent
                    {
                        Kind = "CustomHudSuit",
                        CustomHud = hudName, FolderCode = localHud.FolderCode,
                        Detail = $"本地专属 HUD 创建：{hudName}"
                    });
                }
                return;
            }
        }

        // 7. 军械库界面事件。加载技能、强化卡或兼容表情不能确认已装备战甲。
        if (!isReplay && line.Contains("LoadOutRedux.lua: Background::ScreenOpened(screenName=LoadOut)", StringComparison.Ordinal))
        {
            Raise(new LogDetectionEvent { Kind = "ArsenalOpened", Detail = "打开军械库界面" });
            return;
        }

        // 8. 虚空裂隙选核桃阶段追踪
        if (!isReplay && ((line.Contains("\"descText\"", StringComparison.Ordinal) &&
                           line.Contains(" Fissure\"", StringComparison.Ordinal)) ||
                          line.EndsWith("Received Transmission: /Lotus/Sounds/Dialog/VoidRelics/DVRCFissureFoundLotus", StringComparison.Ordinal)))
        {
            Raise(new LogDetectionEvent { Kind = "FissureStarted" });
            return;
        }

        if (line.EndsWith("Created /Lotus/Interface/ProjectionRewardChoice.swf", StringComparison.Ordinal))
        {
            var wasOpen = IsRelicRewardOpen;
            IsRelicRewardOpen = false;
            RelicRewardCount = 0;
            _relicRewardPlayers.Clear();
            if (wasOpen) NotifyState();
            if (!isReplay) Raise(new LogDetectionEvent { Kind = "RelicRewardPreparing" });
            return;
        }

        const string clientReward = "VoidProjections: Client got reward info from ";
        const string hostReward = "VoidProjections: Host got reward info from ";
        int rewardPlayer = line.IndexOf(clientReward, StringComparison.Ordinal);
        int rewardPrefixLen = clientReward.Length;
        if (rewardPlayer < 0)
        {
            rewardPlayer = line.IndexOf(hostReward, StringComparison.Ordinal);
            rewardPrefixLen = hostReward.Length;
        }
        if (rewardPlayer >= 0)
        {
            _relicRewardPlayers.Add(line[(rewardPlayer + rewardPrefixLen)..].Trim());
            return;
        }

        if (line.Contains("VoidProjections: Client has reward info for all players now", StringComparison.Ordinal) ||
            line.Contains("VoidProjections: Host has reward info for all players now", StringComparison.Ordinal))
        {
            RelicRewardCount = _relicRewardPlayers.Count is >= 1 and <= 4 ? _relicRewardPlayers.Count : 0;
            return;
        }

        if (line.Contains("ProjectionRewardChoice.lua:", StringComparison.Ordinal))
        {
            if (line.EndsWith("Got rewards", StringComparison.Ordinal))
            {
                if (!IsRelicRewardOpen)
                {
                    IsRelicRewardOpen = true;
                    NotifyState();
                }
                return;
            }
            if (line.EndsWith("Reward choice force closed", StringComparison.Ordinal) ||
                line.EndsWith("Selection countdown done", StringComparison.Ordinal) ||
                line.EndsWith("Relic reward screen shut down", StringComparison.Ordinal))
            {
                IsRelicRewardOpen = false;
                NotifyState();
                return;
            }
        }

        if (line.EndsWith("Destroyed /Lotus/Interface/ProjectionRewardChoice.swf", StringComparison.Ordinal))
        {
            IsRelicRewardOpen = false;
            NotifyState();
            return;
        }

        // 8.5 游戏内紫卡查看与洗紫卡（Kuva 循环）状态机（中英文客户端完全通用）
        if (!isReplay)
        {
            if (line.Contains("ThemedDetailedPurchaseDialog.lua: PopulateInfo->/Lotus/StoreItems/Upgrades/Mods/Randomized/", StringComparison.Ordinal))
            {
                Raise(new LogDetectionEvent { Kind = "ChatRivenOpened", Detail = "打开聊天栏或详情页裂罅紫卡预览" });
                return;
            }

            if (line.Contains("ThemedDetailedPurchaseDialog.lua: DBG: HudVis 0", StringComparison.Ordinal))
            {
                Raise(new LogDetectionEvent { Kind = "ChatRivenClosed", Detail = "关闭裂罅紫卡预览界面" });
                return;
            }

            bool newRerollScreen = line.Contains("Sys [Info]: Created /Lotus/Interface/OmegaRerollSelection.swf", StringComparison.Ordinal);
            if (newRerollScreen ||
                line.Contains("OmegaRerollSelection.lua: Diorama setup", StringComparison.Ordinal) ||
                line.Contains("Creating script instance for /Lotus/Interface/OmegaRerollSelection.swf", StringComparison.Ordinal))
            {
                _isModStationOpen = true;
                if (IsRivenRerollScreenOpen && !newRerollScreen) return;
                IsRivenRerollScreenOpen = true;
                _pendingRivenCycleDialog = false;
                Raise(new LogDetectionEvent { Kind = "RivenRerollOpened", Detail = newRerollScreen ? "新建赤毒洗紫卡界面" : "进入赤毒洗紫卡界面" });
                return;
            }

            if (IsRivenRerollScreenOpen && line.Contains("Dialog.lua: Dialog::CreateOkCancel(description=", StringComparison.Ordinal))
            {
                // 洗卡消耗赤毒确认框 或 选定新旧词条确认框
                _pendingRivenCycleDialog = line.Contains("赤毒", StringComparison.Ordinal) ||
                    line.Contains("Kuva", StringComparison.OrdinalIgnoreCase) ||
                    line.Contains("循环", StringComparison.Ordinal) ||
                    line.Contains("Reroll", StringComparison.OrdinalIgnoreCase);
                return;
            }

            if (IsRivenRerollScreenOpen && _pendingRivenCycleDialog && line.Contains("Dialog.lua: Dialog::SendResult(", StringComparison.Ordinal))
            {
                _pendingRivenCycleDialog = false;
                if (line.Contains("Dialog::SendResult(4)", StringComparison.Ordinal))
                    Raise(new LogDetectionEvent { Kind = "RivenRerollConfirmed", Detail = "确认洗卡循环或确认选定词条" });
                return;
            }

            if (_isModStationOpen && line.Contains("UIConsoleTrigger::Close", StringComparison.Ordinal))
            {
                _isModStationOpen = false;
                IsRivenRerollScreenOpen = false;
                _pendingRivenCycleDialog = false;
                Raise(new LogDetectionEvent { Kind = "RivenRerollClosed", Detail = "退出 MOD 台与洗紫卡界面" });
                return;
            }
        }

        // 9. 任务会话结束 / 返回飞船 / 游戏关闭
        if (line.Contains("MatchingService::EndSession", StringComparison.Ordinal) ||
            line.Contains("EndOfMatch.lua: ReturnedToShip", StringComparison.Ordinal))
        {
            _relicTiming.Reset();
            IsRelicRewardOpen = false;
            IsRivenRerollScreenOpen = _pendingRivenCycleDialog = false;
            _isModStationOpen = false;
            Raise(new LogDetectionEvent { Kind = "SessionEnded", Detail = "任务结束退出战局" });
            NotifyState();
            return;
        }

        if (line.Contains("Main Shutdown Complete", StringComparison.Ordinal))
        {
            CurrentScene = GameScene.Offline;
            CurrentMissionName = "";
            _relicTiming.Reset();
            CurrentMissionType = "";
            IsRelicRewardOpen = false;
            IsRivenRerollScreenOpen = _pendingRivenCycleDialog = false;
            _isModStationOpen = false;
            Raise(new LogDetectionEvent { Kind = "GameShutdown", Detail = "Warframe 客户端已退出" });
            NotifyState();
        }
    }

    private void NotifyState()
    {
        if (!_restoring) StateUpdated?.Invoke();
    }

    private void ResetLocalAvatar()
    {
        var hadConfirmation = LastConfirmedWarframe != null;
        _localLoadout.ResetSession();
        if (hadConfirmation) Raise(new LogDetectionEvent { Kind = "LocalAvatarSuitPending" });
    }

    private void Raise(LogDetectionEvent ev)
    {
        if (!_restoring)
        {
            DetectionRaised?.Invoke(ev);
            return;
        }

        // 启动只恢复最终结果，避免历史换甲、离场和私聊触发实时联动。
        if (ev.Kind == "LocalAvatarSuit")
            _restoredSuit = ev;
        else if (ev.Kind == "LocalAvatarSuitPending")
            _restoredSuit = null;
        else if (ev.Kind is "EnteredMission" or "EnteredSafeZone" or "SessionEnded" or "GameShutdown")
            _restoredScene = ev;
    }

    internal string FormatMiniBarScene()
    {
        var warframe = LastConfirmedWarframe?.NameEn;
        if (CurrentScene == GameScene.InMission && CurrentMissionName.Length > 0)
            return warframe == null ? CurrentMissionName : $"{warframe} · {CurrentMissionName}";

        var scene = CurrentScene switch
        {
            GameScene.Orbiter => "飞船",
            GameScene.Hub => "主城",
            _ => "待机"
        };
        return warframe == null ? scene : $"{warframe} ({scene})";
    }

    public string FormatSceneSummary(string warframeName)
    {
        var wfText = string.IsNullOrWhiteSpace(warframeName) ? "未识别战甲" : warframeName;
        return CurrentScene switch
        {
            GameScene.Offline => $"游戏未进图 ({wfText})",
            GameScene.Orbiter => $"{wfText} · 飞船/营地",
            GameScene.Hub => $"{wfText} · 主城/道场",
            GameScene.InMission => !string.IsNullOrEmpty(CurrentMissionName)
                ? $"{wfText} · {CurrentMissionName}" + (!string.IsNullOrEmpty(CurrentMissionType) ? $" [{CurrentMissionType}]" : "")
                : $"{wfText} · 战斗任务中",
            _ => wfText
        };
    }

    public void Dispose()
    {
        _disposed = true;
        _tailTimer?.Dispose();
        _unfinishedLine.Dispose();
    }
}

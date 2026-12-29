using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WfToolbox.App.Services;

public sealed record LoggedRun(string Player, DateTime Started, DateTime Finished, string Node, string Mode, string Activity, string Side)
{
    public string MissionType { get; init; } = "";
    public string InvasionRole { get; init; } = "";
    public long? ConquestActivation { get; init; }
    public int? ConquestStage { get; init; }
}
public sealed record TaskMark(string Player, string Key, DateTime Until);
public sealed class MissionRunJournal
{
    private sealed record ExchangePurchase(string Player, string Offer, DateTime PurchasedAt);
    private sealed record History(List<LoggedRun> Runs, List<TaskMark> Marks)
    {
        public List<ExchangePurchase> Exchanges { get; init; } = [];
    }
    private readonly WeeklyExchangeLog _exchangeLog = new();
    private readonly object _gate = new();
    private readonly string? _path;
    private History _data = new([], []);
    private DateTime _epoch;
    private long _lastPlayTicks;
    public DateTime LastPlayedUtc => new(Interlocked.Read(ref _lastPlayTicks), DateTimeKind.Utc);
    private volatile LoggedRun? _run;
    private string _namedMode = "";
    private bool _readingInfo;
    private bool _readingClientInvasionInfo;
    private DateTime _icebindRoomStreamAt;
    private bool _icebindExtractionReady;
    private bool _descendiaBossDefeated;
    private readonly Dictionary<string, DateTime> _calendarCompletions = new(StringComparer.Ordinal);
    private bool _calendarMissionEnded;

    private const string DescendiaBossDefeated =
        "Sys [Info]: TRANSMISSION: Received Transmission: /Lotus/Sounds/Dialog/Descendia/DHellDeath2430Roathe";
    private const string CalendarChallengeCompleted = "Sys [Info]: LotusProfileData::NotifyWorldStateChallengeCompleted for calendar challenge ";
    private const string CalendarUpload = "Sys [Info]: UnlockChallengeProgressUploadPostInventoryUpdate:";
    private const string LabConquestStage = "LabConquest.lua: Set Conquest CurrentMissionCount: ";
    private const string HexConquestStage = "HexConquest.lua: Set Conquest CurrentMissionCount: ";
    private static readonly Regex ClientSortieId = new(@"^\s*""sortieId""\s*:\s*""([^""]+)""\s*,?\s*$");
    private static readonly Regex ClientInvasionField = new(@"^\s*""(invasionId|invasionAllyFaction|missionType)""\s*:\s*""([^""]+)""\s*,?\s*$");
    private const string IcebindHub = "/Lotus/Levels/IceBlade/TWWMountainPeakHub/GA.lp";
    private const string IcebindRoom = "/Lotus/Levels/Zariman/IntMelicaLabTreasureRoom.level";
    private const string IcebindExtraction = "ExtractionTimer.lua: Valid ExtractionTrigger for KuvaPath with tag TreasureRoomExtractionTrigger";
    public event Action? Changed;

    public MissionRunJournal(string? path = null)
    {
        _path = path;
        if (path != null && File.Exists(path))
            try { _data = JsonSerializer.Deserialize<History>(File.ReadAllText(path)) ?? _data; }
            catch (Exception ex) when (ex is IOException or JsonException) { }
    }

    public void ResetSession()
    {
        _epoch = default;
        _exchangeLog.Reset();
        _namedMode = "";
        _icebindRoomStreamAt = default;
        ClearCalendarCompletions();
        ClearRun();
    }

    private void ClearRun()
    {
        _run = null;
        _readingInfo = false;
        _readingClientInvasionInfo = false;
        _icebindExtractionReady = false;
        _descendiaBossDefeated = false;
    }

    private static bool NearMissionLoad(DateTime stream, DateTime load) =>
        stream != default && load != default && (stream - load).Duration() <= TimeSpan.FromSeconds(30);

    private static bool IdentifiesIcebind(string text) =>
        text.Contains("The Icebind", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("冰缚", StringComparison.Ordinal) ||
        text.Contains("SixStack", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("Glacial Defiance", StringComparison.OrdinalIgnoreCase);

    public void Observe(string line, string player, bool replay)
    {
        if (line.Contains("Sys [Diag]: Current time:", StringComparison.Ordinal))
        {
            ResetSession();
            var stamp = Regex.Match(line, @"\[UTC: (.+?)\]");
            DateTime.TryParseExact(Regex.Replace(stamp.Groups[1].Value.Trim(), @"\s+", " "),
                "ddd MMM d HH:mm:ss yyyy", CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out _epoch);
            return;
        }
        if (_epoch != default && player.Length > 0 && line.Length > 0 && char.IsAsciiDigit(line[0]))
        {
            var activity = TimeOf(line);
            if (activity.Ticks > Interlocked.Read(ref _lastPlayTicks)) Interlocked.Exchange(ref _lastPlayTicks, activity.Ticks);
        }
        if (_epoch != default && player.Length > 0 && _exchangeLog.Observe(line) is { } offer)
            RecordExchange(player, offer, TimeOf(line), replay);

        ObserveCalendar(line, player, replay);
        const string nameMarker = "ThemedSquadOverlay.lua: Mission name:";
        int nameIndex = line.IndexOf(nameMarker, StringComparison.Ordinal);
        if (nameIndex >= 0)
        {
            ClearRun();
            _icebindRoomStreamAt = default;
            string title = line[(nameIndex + nameMarker.Length)..];
            _namedMode = IdentifiesIcebind(title) ? "icebind" :
                title.Contains("钢铁侵袭") || title.Contains("Steel Path Incursion", StringComparison.OrdinalIgnoreCase) ? "incursion" :
                title.Contains("执刑官猎杀") || title.Contains("Archon Hunt", StringComparison.OrdinalIgnoreCase) ? "archon" :
                title.Contains("仲裁") || title.Contains("Arbitration", StringComparison.OrdinalIgnoreCase) ? "arbitration" :
                title.Contains("突击") || title.Contains("Sortie", StringComparison.OrdinalIgnoreCase) ? "sortie" : "";
            if (!replay) Changed?.Invoke();
        }
        if (line.Contains("Logged in ", StringComparison.Ordinal) ||
            line.Contains("OnSquadMissionLoad " + IcebindHub, StringComparison.Ordinal) ||
            line.Contains("Client finished loading " + IcebindHub, StringComparison.Ordinal))
        {
            bool wasIcebind = _run?.Mode == "icebind";
            ClearRun();
            _namedMode = "";
            _icebindRoomStreamAt = default;
            if (wasIcebind && !replay) Changed?.Invoke();
        }

        if (line.Contains("ClientImpl::StreamRegion: " + IcebindRoom, StringComparison.Ordinal) ||
            line.Contains("LevelLoader, added batch " + IcebindRoom, StringComparison.Ordinal))
        {
            var streamed = TimeOf(line);
            _icebindRoomStreamAt = streamed;
            // On a squad member's log this stream may appear on either side of the nameless mission load.
            if (_run is { Mode: "" } pending && NearMissionLoad(streamed, pending.Started))
            {
                _run = pending with { Mode = "icebind" };
                _icebindRoomStreamAt = default;
                if (!replay) Changed?.Invoke();
            }
        }

        int missionInfo = line.IndexOf(" with MissionInfo:", StringComparison.Ordinal);
        if (missionInfo >= 0)
        {
            ClearRun();
            var node = Regex.Match(line, @"""name""\s*:\s*""([A-Za-z0-9]+)(?:_([^""]+))?""");
            bool clientLoad = line.Contains("Sys [Info]: Client loaded ", StringComparison.Ordinal);
            string named = _namedMode;
            _namedMode = "";
            var streamed = _icebindRoomStreamAt;
            _icebindRoomStreamAt = default;
            if ((!node.Success && !clientLoad) || _epoch == default || player.Length == 0) return;
            var started = TimeOf(line);
            if (ReadConquest(line, missionInfo) is { } conquest)
            {
                _run = new(player, started, default, "", conquest.Mode, "", "") { ConquestActivation = conquest.Activation };
                return;
            }
            var mode = node.Groups[2].Value;
            string kind = mode switch {
                "" or "Hard" when node.Groups[1].Value == WorldStateService.DescendiaNode => "descendia",
                "InvasionAttacker" or "InvasionDefender" => "invasion",
                "Sortie" => "sortie", "LiteSortie" or "ArchonHunt" => "archon",
                "EliteAlert" or "Arbitration" => "arbitration", "SteelPathDaily" => "incursion",
                "Alert" => "alert", _ => named };
            if (IdentifiesIcebind(line) || kind == "" && NearMissionLoad(streamed, started)) kind = "icebind";
            if (kind == "arbitration") return;
            _readingClientInvasionInfo = clientLoad && kind == "invasion";
            _readingInfo = node.Success && !_readingClientInvasionInfo;
            string invasionRole = mode switch
            {
                "InvasionAttacker" => "Attacker",
                "InvasionDefender" => "Defender",
                _ => ""
            };
            _run = new(player, started, default, node.Groups[1].Value, kind, "", "") { InvasionRole = invasionRole };
            if (!replay && kind != "") Changed?.Invoke();
            return;
        }
        var previousRun = _run;
        if (_readingClientInvasionInfo && _run != null)
        {
            if (line.TrimEnd() == "}") _readingClientInvasionInfo = false;
            else if (ClientInvasionField.Match(line) is { Success: true } field)
                _run = ApplyMissionInfo(_run, field.Groups[1].Value, field.Groups[2].Value);
        }
        else if (_readingInfo && _run != null)
        {
            var field = line.Trim();
            if (field.Contains(" [") || line.TrimEnd() == "}") _readingInfo = false;
            if (_readingInfo && _run.Mode != "icebind" && IdentifiesIcebind(field))
            {
                _run = _run with { Mode = "icebind" };
                if (!replay) Changed?.Invoke();
            }
            var pair = field.Split('=', 2);
            if (_readingInfo && pair.Length == 2)
                _run = ApplyMissionInfo(_run, pair[0], pair[1]);
        }
        if (_run == null) return;
        // Squad clients report the hub name in MissionInfo. The initialized mode identifies the actual run.
        if (_run.Mode != "netracell" &&
            line.TrimEnd().EndsWith(" Game [Info]: OnStateStarted, mission type=MT_VAULTS", StringComparison.Ordinal))
        {
            _run = _run with { Mode = "netracell", Node = WorldStateService.NetracellNode };
            if (!replay) Changed?.Invoke();
        }
        if (_run.Mode == "netracell" && (line.Contains("MatchingService::EndSession", StringComparison.Ordinal) ||
            line.Contains("EndOfMatch.lua: ReturnedToShip", StringComparison.Ordinal)))
        {
            ClearRun();
            if (!replay) Changed?.Invoke();
            return;
        }
        if (!replay && _run is { Mode: "invasion", Activity.Length: > 0 } && (_run.Side.Length > 0 || _run.InvasionRole.Length > 0) && _run != previousRun)
            Changed?.Invoke();
        // Client MissionInfo is written as JSON with nested arrays; its sortieId can follow them.
        if (_run is { Mode: "sortie", Activity.Length: 0 } sortie && line.Contains("\"sortieId\"", StringComparison.Ordinal))
        {
            var match = ClientSortieId.Match(line);
            if (match.Success) _run = sortie with { Activity = match.Groups[1].Value };
        }
        if (_run.Mode == "icebind" && line.Contains(IcebindExtraction, StringComparison.Ordinal))
            _icebindExtractionReady = true;
        LoggedRun completed;
        bool success;
        if (_run.Mode == "descendia")
        {
            if (line.TrimEnd().EndsWith(DescendiaBossDefeated, StringComparison.Ordinal))
            {
                _descendiaBossDefeated = true;
                return;
            }
            if (line.Contains("EndOfMatch.lua: ReturnedToShip", StringComparison.Ordinal) ||
                line.Contains("MatchingService::EndSession", StringComparison.Ordinal))
            {
                ClearRun();
                return;
            }
            if (line.Contains("GiveMissionRewards. success=", StringComparison.Ordinal))
            {
                if (_descendiaBossDefeated)
                {
                    if (line.TrimEnd().EndsWith("success=true", StringComparison.Ordinal))
                        _run = _run with { Finished = TimeOf(line) };
                    else
                        ClearRun();
                }
                return;
            }
            if (_run.Finished == default || !line.Contains("EndOfMatch.lua: DbUpdateComplete", StringComparison.Ordinal)) return;
            completed = _run with { Finished = TimeOf(line) };
            success = true;
        }
        else if (line.Contains("GiveMissionRewards. success=", StringComparison.Ordinal))
        {
            success = line.TrimEnd().EndsWith("success=true", StringComparison.Ordinal);
            // The same results script can report success before the squad reaches the actual extraction.
            if (_run.Mode == "icebind" && success && !_icebindExtractionReady) return;
            completed = _run with { Finished = TimeOf(line) };
            // The conquest script reports the zero-based stage just after a successful reward result.
            if (success && completed.ConquestActivation.HasValue)
            {
                _run = completed;
                return;
            }
        }
        else if (_run is { ConquestActivation: not null } conquest && conquest.Finished != default)
        {
            string marker = conquest.Mode == "CT_HEX" ? HexConquestStage : LabConquestStage;
            int index = line.IndexOf(marker, StringComparison.Ordinal);
            if (index < 0 || !int.TryParse(line.AsSpan(index + marker.Length),
                    NumberStyles.Integer, CultureInfo.InvariantCulture, out int stage) || stage < 0) return;
            completed = conquest with { ConquestStage = stage };
            success = true;
        }
        else return;
        ClearRun();
        _icebindRoomStreamAt = default;
        if (!success || completed.Mode == "" ||
            completed.Started == default || completed.Finished < completed.Started ||
            completed.Finished < DateTime.UtcNow.AddDays(-15)) { if (!replay && completed.Mode != "") Changed?.Invoke(); return; }
        lock (_gate)
        {
            int i = _data.Runs.FindIndex(r => r.Player == completed.Player && r.Started == completed.Started);
            if (i < 0) _data.Runs.Add(completed);
            else
            {
                var saved = _data.Runs[i];
                if (saved.Mode != "invasion" || completed.Mode != "invasion" || saved.Node != completed.Node) return;
                var repaired = saved with
                {
                    Activity = saved.Activity.Length == 0 ? completed.Activity : saved.Activity,
                    Side = saved.Side.Length == 0 ? completed.Side : saved.Side,
                    InvasionRole = saved.InvasionRole.Length == 0 ? completed.InvasionRole : saved.InvasionRole,
                    MissionType = saved.MissionType.Length == 0 ? completed.MissionType : saved.MissionType
                };
                if (repaired == saved) return;
                _data.Runs[i] = repaired;
            }
            Save();
        }
        if (!replay) Changed?.Invoke();
    }

    private static LoggedRun ApplyMissionInfo(LoggedRun run, string key, string value) => key switch
    {
        "invasionId" => run with { Mode = "invasion", Activity = value },
        "invasionAllyFaction" => run with { Side = value },
        "missionType" when run.Mode == "invasion" && run.MissionType.Length == 0 => run with { MissionType = value },
        "sortieId" when run.Mode != "archon" => run with { Mode = "sortie", Activity = value },
        "liteSortieId" => run with { Mode = "archon", Activity = value },
        "alertId" => run with { Mode = "alert", Activity = value },
        _ => run
    };

    private void ClearCalendarCompletions()
    {
        _calendarCompletions.Clear();
        _calendarMissionEnded = false;
    }

    private void ObserveCalendar(string line, string player, bool replay)
    {
        if (_epoch == default || player.Length == 0) return;
        int challenge = line.IndexOf(CalendarChallengeCompleted, StringComparison.Ordinal);
        if (challenge >= 0)
        {
            var path = line[(challenge + CalendarChallengeCompleted.Length)..].Trim();
            if (path.StartsWith("/Lotus/Types/Challenges/Calendar1999/", StringComparison.Ordinal) && TimeOf(line) is { Ticks: > 0 } completed)
                _calendarCompletions.TryAdd(path, completed);
            return;
        }
        if (_calendarCompletions.Count == 0) return;
        if (line.Contains(" with MissionInfo:", StringComparison.Ordinal) ||
            line.Contains("Logged in ", StringComparison.Ordinal) ||
            line.Contains("GiveMissionRewards. success=false", StringComparison.Ordinal))
        {
            ClearCalendarCompletions();
            return;
        }
        // 快速退出没有普通任务结算，日历仍须同时匹配完成通知和上传数量。
        if (line.Contains("GiveMissionRewards. success=true", StringComparison.Ordinal) ||
            (line.Contains("TopMenu.lua: Abort: ", StringComparison.Ordinal) &&
             !line.Contains("Abort: in hub", StringComparison.Ordinal)))
            _calendarMissionEnded = true;
        if (!line.Contains(CalendarUpload, StringComparison.Ordinal)) return;

        var count = Regex.Match(line, @"\bcalendarCompletions = (\d+)\b");
        var finished = TimeOf(line);
        bool saved = false;
        if (_calendarMissionEnded && int.TryParse(count.Groups[1].Value, out int reported) &&
            reported == _calendarCompletions.Count && finished >= DateTime.UtcNow.AddDays(-15))
        {
            lock (_gate)
            {
                foreach (var (path, started) in _calendarCompletions)
                {
                    if (started > finished || _data.Runs.Any(r => r.Player == player && r.Mode == "calendar" &&
                            r.Activity == path && r.Started == started)) continue;
                    _data.Runs.Add(new(player, started, finished, "", "calendar", path, ""));
                    saved = true;
                }
                if (saved) Save();
            }
        }
        ClearCalendarCompletions();
        if (saved && !replay) Changed?.Invoke();
    }

    private static (string Mode, long Activation)? ReadConquest(string line, int missionInfo)
    {
        if (!line.Contains("\"conquestData\"", StringComparison.Ordinal)) return null;
        int start = line.IndexOf('{');
        if (start < 0 || start >= missionInfo) return null;
        try
        {
            using var load = JsonDocument.Parse(line.AsMemory(start, missionInfo - start));
            if (load.RootElement.GetProperty("conquestData").GetString() is not string json) return null;
            using var conquest = JsonDocument.Parse(json);
            var data = conquest.RootElement;
            string? mode = data.GetProperty("Type").GetString();
            if (mode is not ("CT_LAB" or "CT_HEX")) return null;
            var stamp = data.GetProperty("Activation").GetProperty("$date").GetProperty("$numberLong");
            return long.TryParse(stamp.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long activation)
                ? (mode, activation) : null;
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return null;
        }
    }

    internal DateTime TimeOf(string line)
    {
        if (_epoch == default) return default;
        int i = line.IndexOf(' ');
        return i > 0 && double.TryParse(line.AsSpan(0,i), NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds)
            ? _epoch.AddSeconds(seconds) : default;
    }

    private static int ResolveInvasionSideDelta(LoggedRun r, TaskLine task)
    {
        if (r.Side.Length > 0)
            return r.Side == task.Side ? 1 : -1;
        if (r.InvasionRole.Length > 0 && task.InvasionRole.Length > 0)
            return r.InvasionRole == task.InvasionRole ? 1 : -1;
        if (task.IsSingleSidedInvasion)
            return 1;
        return 0;
    }

    private static bool MatchesInvasionSide(LoggedRun r, TaskLine task) =>
        task.Side.Length == 0 || ResolveInvasionSideDelta(r, task) > 0;

    internal string? LoggedInvasionType(TaskLine task, string player)
    {
        if (task.Mode != "invasion" || task.Id.Length == 0 || player.Length == 0) return null;
        bool Matches(LoggedRun r) => r.Mode == "invasion" && r.Player == player && r.Node == task.Node &&
            r.Activity == task.Id && MatchesInvasionSide(r, task) && r.Started >= task.Start && r.Started < task.End && r.MissionType.Length > 0;

        lock (_gate)
        {
            if (_run is { } active && Matches(active)) return active.MissionType;
            return _data.Runs.Where(Matches).MaxBy(r => r.Started)?.MissionType;
        }
    }

    public (string Text, bool Manual, bool Done) Status(TaskLine task, string player) =>
        Status(task, player, out _);

    internal (string Text, bool Manual, bool Done) Status(TaskLine task, string player, out int invasionProgress)
    {
        invasionProgress = 0;
        if (task.Mode is "arbitration" or "event") return ("", false, false);
        lock (_gate)
        {
            if (_data.Marks.Any(m => task.MatchesMark(m.Key) && m.Player == player)) return ("已手动确认", true, true);
            if (task.Mode == "calendar")
            {
                if (task.CalendarTaskKey is { } key && _data.Marks.Any(m => m.Player == player && m.Key == key))
                    return ("已完成", false, true);
                bool done = task.CalendarChallenges.Length > 0 && task.CalendarChallenges.All(path =>
                    _data.Runs.Any(r => r.Player == player && r.Mode == "calendar" && r.Activity == path &&
                        r.Started >= task.Start && r.Finished < task.End));
                return done ? ("日志已完成", false, true) : ("待确认", false, false);
            }
            bool Matches(LoggedRun r) => r.Player == player && r.Mode == task.Mode &&
                r.Started >= task.Start && r.Started < task.End &&
                (task.ConquestStage is int stage
                    ? r.ConquestStage == stage && r.ConquestActivation == new DateTimeOffset(task.Start).ToUnixTimeMilliseconds()
                    : r.Node == task.Node && (r.Activity == task.Id ||
                        (task.Mode == "sortie" && r.Activity == $"{task.Node}_{task.Id}") ||
                        (r.Activity == "" && task.Mode != "invasion")));
            if (task.Mode == "icebind")
            {
                int completed = _data.Runs.Count(r => r.Player == player && r.Mode == task.Mode &&
                    r.Finished >= task.Start && r.Finished < task.End);
                bool running = _run is { Mode: "icebind" } run && run.Player == player;
                return ($"{(running ? "进行中 · " : "")}本周已刷 {completed} 次", false, completed >= 3);
            }
            if (task.Mode == "netracell")
            {
                bool done = _data.Runs.Any(r => r.Player == player && r.Mode == task.Mode && r.Node == task.Node &&
                    r.Finished >= task.Start && r.Finished < task.End);
                bool running = _run is { Mode: "netracell" } netracell && netracell.Player == player;
                return done ? ("日志已完成", false, true) : (running ? "进行中" : "待确认", false, false);
            }
            if (task.Mode == "descendia")
                return _data.Runs.Any(r => Matches(r) && r.Finished < task.End)
                    ? ("日志已完成", false, true) : ("待确认", false, false);

            var runs = _data.Runs.Where(Matches);
            bool active = _run is { } current && Matches(current) && MatchesInvasionSide(current, task);
            if (task.Mode == "invasion")
            {
                // 双方共用一个进度，以进攻方为正，改投防守方先抵消已有进度。
                var reference = task.InvasionChoices.FirstOrDefault() ?? task;
                int count = 0;
                foreach (var r in runs.OrderBy(r => r.Started))
                {
                    int delta = ResolveInvasionSideDelta(r, reference);
                    if (delta == 0) continue;
                    count = Math.Clamp(count + delta, -3, 3);
                }
                if (task.InvasionChoices.Length == 2 && count != 0)
                {
                    invasionProgress = count;
                    string side = task.InvasionChoices[count > 0 ? 0 : 1].Detail;
                    return ($"{(active ? "进行中 · " : "")}{side} {Math.Abs(count)}/3", false, Math.Abs(count) == 3);
                }
                invasionProgress = count = Math.Max(0, count);
                return (active ? $"进行中 · {count}/3" : $"日志 {count}/3", false, count == 3);
            }
            return runs.Any() ? ("日志已完成", false, true) : (active ? "进行中" : "待确认", false, false);
        }
    }

    public void Toggle(TaskLine task, string player)
    {
        if (task.Mode is "arbitration" or "icebind" or "event") return;
        lock (_gate)
        {
            if (_data.Marks.RemoveAll(m => task.MatchesMark(m.Key) && m.Player == player) == 0)
                _data.Marks.Add(new(player, task.Key, task.End));
            Save();
        }
        Changed?.Invoke();
    }

    private void RecordExchange(string player, string offer, DateTime at, bool replay)
    {
        if (at < WeeklyExchanges.WeekStart(DateTime.UtcNow)) return;
        lock (_gate)
        {
            if (_data.Exchanges.Any(purchase => purchase.Offer == offer && purchase.PurchasedAt == at &&
                purchase.Player.Equals(player, StringComparison.OrdinalIgnoreCase))) return;
            _data.Exchanges.Add(new(player, offer, at));
            Save();
        }
        if (!replay) Changed?.Invoke();
    }

    internal HashSet<string> ExchangeKeys(string player, DateTime utcNow) => ExchangeKeys(player, utcNow, out _);

    internal HashSet<string> ExchangeKeys(string player, DateTime utcNow, out int ayaCount)
    {
        ayaCount = 0;
        var start = WeeklyExchanges.WeekStart(utcNow);
        var end = start.AddDays(7);
        var keys = new HashSet<string>(StringComparer.Ordinal);
        int rivenPacks = 0;
        lock (_gate)
        {
            foreach (var purchase in _data.Exchanges)
            {
                if (purchase.PurchasedAt < start || purchase.PurchasedAt >= end ||
                    !purchase.Player.Equals(player, StringComparison.OrdinalIgnoreCase)) continue;
                if (purchase.Offer.StartsWith("catulast/aya", StringComparison.Ordinal))
                {
                    // 三档可以任意顺序购买。缺少数量时只记笔数，三笔齐全才自动勾满。
                    if (purchase.Offer == "catulast/aya" || keys.Add($"{start:yyyy-MM-dd}/{purchase.Offer}"))
                        ayaCount = Math.Min(3, ayaCount + 1);
                }
                else if (purchase.Offer == "palladino/riven")
                {
                    if (++rivenPacks <= 2) keys.Add($"{start:yyyy-MM-dd}/palladino/riven-{rivenPacks}");
                }
                else keys.Add($"{start:yyyy-MM-dd}/{purchase.Offer}");
            }
        }
        if (ayaCount == 3)
            foreach (int amount in new[] { 5, 10, 15 }) keys.Add($"{start:yyyy-MM-dd}/catulast/aya-{amount}");
        return keys;
    }

    private void Save()
    {
        if (_path == null) return;
        _data.Runs.RemoveAll(r => r.Finished < DateTime.UtcNow.AddDays(-15));
        _data.Marks.RemoveAll(m => m.Until < DateTime.UtcNow);
        _data.Exchanges.RemoveAll(p => p.PurchasedAt < WeeklyExchanges.WeekStart(DateTime.UtcNow));
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temp = _path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(_data));
        File.Move(temp, _path, true);
    }
}

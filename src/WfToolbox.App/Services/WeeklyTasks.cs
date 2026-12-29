using System.IO;
using System.Text.Json;
using WfToolbox.App.Models;

namespace WfToolbox.App.Services;

public record TaskLine(string Title, string Detail = "", bool Priority = false, string Node = "", string Mode = "",
    string Id = "", string Side = "", DateTime Start = default, DateTime End = default, string Key = "")
{
    public string[] Rewards { get; init; } = [];
    public string[] RewardKinds { get; init; } = [];
    public string Condition { get; init; } = "";
    public string Tier { get; init; } = "";
    public string ArbitrationMission { get; init; } = "";
    public string ArbitrationLocation { get; init; } = "";
    public FissureItem? Fissure { get; init; }
    public bool MatchesWatch(AppSettings settings) => Mode switch
    {
        "invasion" => settings.InvasionRewards.Count == 0 || RewardKinds.Any(settings.InvasionRewards.Contains),
        "arbitration" => settings.ArbitrationMissions.Count == 0 || settings.ArbitrationMissions.Contains(ArbitrationMission),
        _ => true
    };

    internal bool NoticeDue(AppSettings settings, DateTime now) =>
        now < End && MatchesWatch(settings) && Mode switch
        {
            "invasion" => Start <= now && settings.NotifyInvasion,
            "arbitration" when Start > now => settings.NotifyArbStart && Start - now <= TimeSpan.FromMinutes(10),
            "arbitration" => settings.NotifyArbEnd && End - now <= TimeSpan.FromMinutes(10),
            _ => false
        };

    public int GuideOrder { get; init; }
    public int? ConquestStage { get; init; }
    public TaskLine[] Stages { get; init; } = [];
    public string[] CalendarChallenges { get; init; } = [];
    public string? CalendarTaskKey { get; init; }
    public TaskLine[] InvasionChoices { get; init; } = [];
    public string? CalendarRewardKey { get; init; }
    internal bool MatchesMark(string key) => Key == key || CalendarRewardKey == key || InvasionChoices.Any(side => side.Key == key);
    public string? InvasionLocation { get; init; }
    public string? InvasionMissionLabel { get; init; }
    public string InvasionRole { get; init; } = "";
    public bool IsSingleSidedInvasion { get; init; }
}
public enum ArchonShard { Crimson, Azure, Amber }
public record TaskSection(string Name, List<TaskLine> Rows)
{
    public ArchonShard? Shard { get; init; }
}
public record TraderVisit(string Relay, DateTime Start, DateTime End)
{
    public string Countdown(DateTime now)
    {
        if (now >= End) return "已离开";
        var span = (now < Start ? Start : End) - now;
        return $"{(now < Start ? "距抵达" : "距离开")} {span.Days}天 {span.Hours:D2}:{span.Minutes:D2}:{span.Seconds:D2}";
    }
}

public partial class WorldStateService
{
    internal const string AlertsAndEventsSection = "警报与活动";
    internal const string DescendiaNode = "SolNode253";
    internal const string NetracellNode = "SolNode720";

    public TraderVisit? Trader { get; private set; }
    public List<TaskSection> Weekly { get; private set; } = [];
    public List<TaskSection> Recommended { get; private set; } = [];
    private readonly Dictionary<string,string> _taskNames = LoadMap("labels.json");
    private readonly Dictionary<string,string> _defenseFactions = LoadMap("defense-factions.json");
    private readonly Dictionary<long,string> _incursionDays = LoadSchedule("sp-incursions.txt", ';');
    private readonly Dictionary<long,string> _arbHours = LoadSchedule("arbys.txt", ',');
    private readonly long _lastArbitrationHour;
    private static string TaskPath(string file)
    {
        var project = Path.Combine(AppPaths.DataDir, "world_tasks", file);
        return File.Exists(project) ? project : Path.Combine(AppContext.BaseDirectory,"assets","data","world_tasks",file);
    }
    private static Dictionary<string,string> LoadMap(string file) => File.Exists(TaskPath(file))
        ? JsonSerializer.Deserialize<Dictionary<string,string>>(File.ReadAllText(TaskPath(file))) ?? [] : [];
    private static Dictionary<long,string> LoadSchedule(string file, char separator)
    {
        var result = new Dictionary<long,string>();
        if (File.Exists(TaskPath(file)))
            foreach (var line in File.ReadLines(TaskPath(file)))
            {
                var fields = line.Split(separator, 2);
                if (fields.Length == 2 && long.TryParse(fields[0], out long time)) result[time] = fields[1];
            }
        return result;
    }
    private static JsonElement Prop(JsonElement el, string k) =>
        el.ValueKind == JsonValueKind.Object && el.TryGetProperty(k, out var v) ? v : default;
    private static string Str(JsonElement el, string k) => Prop(el,k).ToString();
    private static IEnumerable<JsonElement> Rows(JsonElement el, string k) =>
        Prop(el,k) is { ValueKind: JsonValueKind.Array } arr ? arr.EnumerateArray() : [];
    private static DateTime Stamp(JsonElement el, string k) =>
        long.TryParse(Str(Prop(Prop(el,k),"$date"),"$numberLong"), out var ts)
        ? DateTimeOffset.FromUnixTimeMilliseconds(ts).UtcDateTime : default;
    private string TaskName(string id)
    {
        if (_missionTypes.TryGetValue(id,out var mt)) return mt;
        return _taskNames.GetValueOrDefault(id) ?? _taskNames.GetValueOrDefault(id.Replace("/StoreItems/","/")) ?? _taskNames.GetValueOrDefault(id.Split('/').Last()) ?? id.Split('/').Last();
    }
    private string Place(string node)
    {
        var (name, planet, _) = ResolveNode(node);
        return planet == "" ? name : $"{planet} · {name}";
    }

    internal string ShowTaskTitle(TaskLine task, MissionRunJournal? journal, string player)
    {
        if (task.InvasionLocation is not { } location || journal?.LoggedInvasionType(task, player) is not { } logged ||
            !_missionTypes.TryGetValue(logged, out var mission)) return task.Title;
        return $"{location}　·　{mission}（实战）";
    }
    internal string InvasionMission(TaskLine choice, MissionRunJournal? journal, string player) =>
        journal?.LoggedInvasionType(choice, player) is { } logged && _missionTypes.TryGetValue(logged, out var actual)
            ? $"{actual}（实战）" : choice.InvasionMissionLabel ?? choice.Title;

    private string[] RewardLabels(JsonElement reward)
    {
        var items = Rows(reward,"countedItems").Select(x => $"{TaskName(Str(x,"ItemType"))} ×{Str(x,"ItemCount")}").ToList();
        items.AddRange(Rows(reward,"items").Select(x => TaskName(x.ToString())));
        if (int.TryParse(Str(reward,"credits"),out var credits) && credits > 0) items.Add($"{credits:N0} 现金");
        return items.ToArray();
    }

    internal static DateTime WeeklyReset(DateTime utcNow) =>
        utcNow.Date.AddDays(-(((int)utcNow.DayOfWeek + 6) % 7));

    public static TaskSection IcebindWeek(DateTime utcNow)
    {
        var start = WeeklyReset(utcNow);
        return new("六人副本",
        [
            new("冰缚", "每周发放 3 个冰铃", Mode: "icebind", Start: start, End: start.AddDays(7),
                Key: $"icebind/{start:yyyy-MM-dd}") { Rewards = ["紫卡拼接器"] }
        ]);
    }

    internal static TaskSection DescendiaWeek(DateTime utcNow)
    {
        var start = WeeklyReset(utcNow);
        return new("沉沦之地",
        [
            new("沉沦之地", "打完最终首领后自动同步", Node: DescendiaNode, Mode: "descendia", Start: start,
                End: start.AddDays(7), Key: $"descendia/{start:yyyy-MM-dd}")
        ]);
    }

    internal static TaskLine NetracellWeek(DateTime utcNow)
    {
        var start = WeeklyReset(utcNow);
        return new("衰退室", "本周通关一次后自动同步", Node: NetracellNode, Mode: "netracell", Start: start,
            End: start.AddDays(7), Key: $"netracell/{start:yyyy-MM-dd}");
    }

    internal IEnumerable<TaskLine> UpcomingHighValueArbitrations(DateTime now, int? hourLimit = null)
    {
        const long secondsPerHour = 3600;
        long currentHour = new DateTimeOffset(now).ToUnixTimeSeconds() / secondsPerHour * secondsPerHour;
        long lastHour = hourLimit is int hours
            ? Math.Min(_lastArbitrationHour, currentHour + (hours - 1) * secondsPerHour)
            : _lastArbitrationHour;
        for (long timestamp = currentHour; timestamp <= lastHour; timestamp += secondsPerHour)
        {
            if (!_arbHours.TryGetValue(timestamp, out var node)) continue;
            var (name, planet, mission) = ResolveNode(node);
            var (tier, order) = ArbitrationGrade(planet, mission, _defenseFactions.GetValueOrDefault(node, ""));
            if (tier.Length == 0) continue;

            var start = DateTimeOffset.FromUnixTimeSeconds(timestamp);
            var end = start.AddHours(1);
            bool current = timestamp == currentHour;
            string location = planet.Length == 0 ? name : $"{planet} · {name}";
            yield return new TaskLine($"{mission}　·　{location}",
                $"{(current ? "当前开放　" : "")}{start.ToLocalTime():MM-dd HH:mm}–{end.ToLocalTime():HH:mm}　·　{mission}",
                current, node, "arbitration", Start: start.UtcDateTime, End: end.UtcDateTime,
                Key: $"arb/{timestamp}/{node}") { Tier = tier, GuideOrder = order, ArbitrationLocation = location, ArbitrationMission = mission.Contains("生存") ? "生存" : mission };
        }
    }

    private void ReadTasks(JsonElement root, string? oracle, DateTime now)
    {
        IEnumerable<JsonElement> Active(string key) => Rows(root,key).Where(x =>
            Stamp(x,"Activation") <= now && (Stamp(x,"Expiry") == default || now < Stamp(x,"Expiry")));
        var visits = Rows(root,"VoidTraders").Where(x => Str(x,"Character").Contains("Baro",StringComparison.OrdinalIgnoreCase)
            && Stamp(x,"Expiry") > now && Stamp(x,"Activation") != default).OrderBy(x => Stamp(x,"Activation"));
        Trader = visits.Select(x => new TraderVisit(Place(Str(x,"Node")),Stamp(x,"Activation"),Stamp(x,"Expiry"))).FirstOrDefault();

        var weekly = new List<TaskSection>();
        var daily = new List<TaskSection>();
        List<TaskLine> Section(List<TaskSection> page, string name)
        {
            var rows = new List<TaskLine>(); page.Add(new(name, rows)); return rows;
        }
        TaskLine Line(JsonElement period,string mode,string slot,string title,string detail = "",string node = "",string side = "")
        {
            var start = Stamp(period,"Activation"); var end = Stamp(period,"Expiry");
            var id = Str(Prop(period,"_id"),"$oid");
            return new(title,detail,Node:node,Mode:mode,Id:id,Side:side,Start:start,
                End:end == default ? DateTime.MaxValue : end,Key:$"{mode}/{id}/{start.Ticks}/{slot}");
        }
        var alertsAndEvents = Section(weekly, AlertsAndEventsSection);
        foreach (var x in Active("Alerts"))
        {
            var info = Prop(x, "MissionInfo");
            string node = Str(info, "location");
            string mission = TaskName(Str(info, "missionType"));
            alertsAndEvents.Add(Line(x, "alert", node, Place(node),
                mission.Length > 0 ? $"警报 · {mission}" : "警报", node)
                with { Rewards = RewardLabels(Prop(info, "missionReward")) });
        }
        foreach (var x in Active("Goals"))
        {
            string tag = Str(x, "Tag");
            string description = Str(x, "Desc");
            string node = Str(x, "Node");
            string victimNode = Str(x, "VictimNode");
            bool isRazorback = tag is "CorpusRazorbackProject" or "FriendlyFireTacAlert" ||
                description.Contains("Razorback", StringComparison.OrdinalIgnoreCase);
            bool isFomorian = !isRazorback && (tag.Contains("Fomorian", StringComparison.OrdinalIgnoreCase) ||
                description.Contains("Fomorian", StringComparison.OrdinalIgnoreCase) ||
                Prop(x, "Fomorian").ValueKind == JsonValueKind.True);
            string title = tag switch
            {
                "HeatFissure" => "热美亚裂缝",
                "GhoulEmergence" => "食尸鬼清剿",
                "PlagueStar" => "瘟疫之星",
                "WaterFight" or "DogDays" => "三伏天",
                _ when isRazorback => "利刃豺狼舰队",
                _ when isFomorian => "巨人战舰破坏",
                _ => TaskName(description.Length > 0 ? description : tag)
            };
            string resolvedNode = node.StartsWith("EventNode", StringComparison.OrdinalIgnoreCase) && victimNode.Length > 0
                ? victimNode : node;
            string location = tag == "HeatFissure" ? "金星 · 奥布山谷" : Place(resolvedNode);
            alertsAndEvents.Add(Line(x, "event", tag, title.Length > 0 ? title : "限时活动",
                location.Length > 0 ? $"活动 · {location}" : "活动", resolvedNode)
                with { Rewards = RewardLabels(Prop(x, "Reward")) });
        }
        void Stages(List<TaskSection> page,string title,string key,string stages,string mode)
        {
            var rows = new List<TaskLine>();
            ArchonShard? shard = null;
            foreach (var x in Active(key).OrderByDescending(x => Stamp(x, "Activation")))
            {
                if (mode == "archon" && rows.Count == 0)
                {
                    shard = Str(x, "Boss") switch
                    {
                        "SORTIE_BOSS_AMAR" => ArchonShard.Crimson,
                        "SORTIE_BOSS_BOREAL" => ArchonShard.Azure,
                        "SORTIE_BOSS_NIRA" => ArchonShard.Amber,
                        _ => null
                    };
                }
                int i = 0;
                foreach (var m in Rows(x,stages))
                {
                    var node = Str(m,"node");
                    var modifier = TaskName(Str(m,"modifierType"));
                    rows.Add(Line(x,mode,(++i).ToString(),$"{i}　{TaskName(Str(m,"missionType"))}　·　{Place(node)}",
                        "",node) with { Condition = modifier });
                }
            }
            page.Add(new TaskSection(title, rows) { Shard = shard });
        }
        Stages(weekly,"每周执刑官猎杀","LiteSorties","Missions","archon");
        var circuit = Section(weekly,"无尽回廊");
        foreach (var x in Active("EndlessXpSchedule"))
            foreach (var c in Rows(x,"CategoryChoices"))
            {
                string key = Str(c,"Category");
                circuit.Add(Line(x,"circuit",key,key == "EXC_HARD" ? "钢铁之路 · 灵化之源" : "普通 · 战甲",
                    "") with { Rewards = Rows(c,"Choices").Select(a=>CircuitName(a.ToString())).ToArray() });
            }
        var calendar = Section(weekly,"1999 日历");
        foreach (var x in Active("KnownCalendarSeasons"))
        {
            var pendingRewards = new Queue<TaskLine>();
            foreach (var d in Rows(x,"Days").OrderBy(o => Prop(o,"day").GetInt32()))
                foreach (var group in Rows(d,"events").Where(o=>Str(o,"type") is "CET_CHALLENGE" or "CET_REWARD").GroupBy(o=>Str(o,"type")))
                {
                    string slot = Str(d,"day") + group.Key;
                    if (group.Key == "CET_CHALLENGE")
                    {
                        var challenges = group.Select(e=>Str(e,"challenge")).Where(path=>path.Length>0).ToArray();
                        var task = Line(x,"calendar",slot,"任务",string.Join("、",challenges.Select(TaskName)))
                            with { CalendarChallenges = challenges };
                        calendar.Add(task);
                        pendingRewards.Enqueue(task);
                    }
                    else
                    {
                        pendingRewards.TryDequeue(out var task);
                        calendar.Add(Line(x,"calendar",slot,$"奖励 · {group.Count()} 选 1") with
                        {
                            Rewards = group.Select(e=>TaskName(Str(e,"reward"))).ToArray(),
                            CalendarChallenges = task?.CalendarChallenges ?? [],
                            CalendarTaskKey = task?.Key
                        });
                    }
                }
        }
        foreach (var type in new[]{"CT_HEX","CT_LAB"})
        {
            var rows = Section(weekly,TaskName(type));
            foreach (var x in Active("Conquests").Where(x=>Str(x,"Type")==type))
            {
                int index=0;
                foreach(var m in Rows(x,"Missions"))
                {
                    var variants=Rows(m,"difficulties").Select(d =>
                        (Str(d,"type")=="CD_HARD"?"精英":"普通")+" · "+string.Join(" / ",Rows(d,"risks").Select(r=>TaskName(r.ToString()))));
                    int stage = index++;
                    rows.Add(Line(x,type,index.ToString(),$"{index}　{TaskName(Str(m,"missionType"))}",string.Join("　｜　",variants.Prepend(TaskName("MissionVariant_" + (type == "CT_HEX" ? "HexConquest_" : "LabConquest_") + Str(Rows(m,"difficulties").FirstOrDefault(),"deviation")))))
                        with { ConquestStage = stage });
                }
            }
        }
        daily.Add(IcebindWeek(now));
        Stages(daily,"每日突击","Sorties","Variants","sortie");
        var invasions=Section(daily,"入侵");
        var missions = new Dictionary<(string,string,string),string>();
        if (!string.IsNullOrWhiteSpace(oracle))
            try
            {
                using var doc = JsonDocument.Parse(oracle);
                var feed=doc.RootElement;
                var epoch=new DateTimeOffset(now).ToUnixTimeSeconds();
                if(long.TryParse(Str(feed,"activation"),out var from) && from<=epoch &&
                   long.TryParse(Str(feed,"expiry"),out var end) && end>epoch)
                    foreach(var r in Rows(feed,"invasions"))
                        missions[(Str(r,"id"),Str(r,"node"),Str(r,"ally"))]=Rows(r,"missions").FirstOrDefault().ToString();
            }
            catch(JsonException) { }
        foreach(var x in Active("Invasions").Where(x=>Prop(x,"Completed").ValueKind!=JsonValueKind.True))
        {
            var node=Str(x,"Node"); var id=Str(Prop(x,"_id"),"$oid");
            var sides = new[]
            {
                (SideKey: "Faction", RewardKey: "AttackerReward", InfoKey: "AttackerMissionInfo", Role: "Attacker"),
                (SideKey: "DefenderFaction", RewardKey: "DefenderReward", InfoKey: "DefenderMissionInfo", Role: "Defender")
            };
            var activeSides = sides
                .Select(s => (s.SideKey, s.InfoKey, s.Role, Payout: Prop(x, s.RewardKey), Rewards: RewardLabels(Prop(x, s.RewardKey))))
                .Where(s => s.Rewards.Length > 0)
                .ToArray();
            bool singleSided = activeSides.Length == 1;
            var choices = new List<TaskLine>(2);
            var location = Place(node);
            foreach(var (side, infoKey, role, payout, reward) in activeSides)
            {
                var ally=Str(x,side);
                var forecast = missions.GetValueOrDefault((id,node,ally));
                bool predicted = !string.IsNullOrEmpty(forecast);
                var mission = TaskName(predicted ? forecast! : Str(Prop(x,infoKey),"missionType"));
                string faction = ally switch
                {
                    "FC_CORPUS" => "科普斯",
                    "FC_GRINEER" => "克隆尼",
                    "FC_INFESTATION" => "感染者",
                    _ => TaskName(ally)
                };
                var label = mission.Length == 0 ? "任务类型待更新" : predicted ? $"{mission}（预测）" : mission;
                choices.Add(Line(x, "invasion", ally, singleSided ? $"{location}　·　{label}" : label,
                    $"支援{faction}", node, ally) with
                {
                    InvasionLocation = location,
                    InvasionMissionLabel = label,
                    InvasionRole = role,
                    IsSingleSidedInvasion = singleSided,
                    Priority = mission is "歼灭" or "捕获" or "破坏",
                    Rewards = reward,
                    RewardKinds = Rows(payout,"countedItems").Select(r=>RewardCategory(Str(r,"ItemType"))).Concat(Rows(payout,"items").Select(r=>RewardCategory(r.ToString()))).Distinct().ToArray()
                });
            }
            if (singleSided) invasions.Add(choices[0]);
            else if (choices.Count == 2)
            {
                invasions.Add(Line(x, "invasion", node, $"{location} · 奖励二选一", node: node) with
                {
                    InvasionChoices = choices.ToArray(),
                    Priority = choices.Any(c => c.Priority),
                    Rewards = choices.Select(c => $"{c.Detail}：{string.Join("、", c.Rewards)}").ToArray(),
                    RewardKinds = choices.SelectMany(c => c.RewardKinds).Distinct().ToArray()
                });
            }
        }
        var incursions=Section(daily,"钢铁侵袭");
        var today = new DateTimeOffset(now.Date).ToUnixTimeSeconds();
        if (_incursionDays.TryGetValue(today,out var nodes))
            foreach(var n in nodes.Split(','))
            {
                var (_,_,mission)=ResolveNode(n);
                incursions.Add(new(Place(n),mission,mission is "歼灭" or "捕获" or "破坏",n,"incursion",
                    Start:now.Date,End:now.Date.AddDays(1),Key:$"sp/{today}/{n}"));
            }
        var arb=Section(daily,"高价值仲裁 · 未来 24 小时");
        long hour=new DateTimeOffset(now).ToUnixTimeSeconds()/3600*3600;
        arb.AddRange(UpcomingHighValueArbitrations(now, 24));
        if (!_incursionDays.ContainsKey(today)) incursions.Add(new("当前日期暂无社区排期"));
        if (!_arbHours.ContainsKey(hour)) arb.Add(new("当前日期暂无社区排期"));
        Weekly = weekly;
        Recommended = daily.Select(section => section with { Rows = section.Name.StartsWith("高价值仲裁")
            ? section.Rows.OrderBy(r=>r.GuideOrder).ThenBy(r=>r.Start).ToList()
            : section.Rows.OrderByDescending(row => row.Priority).ToList() }).ToList();
    }
}

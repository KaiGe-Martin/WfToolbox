using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WfToolbox.App.Models;
using WfToolbox.App.Services;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;

namespace WfToolbox.App.Views;

internal sealed record InvasionChoice(string Reward, string Mission, string Tip, Visibility Divider, bool Selected);
internal sealed record InvasionCard(string Title, InvasionChoice[] Choices, string Progress, TaskLine? Clock);

internal sealed class TaskSectionExpansion : INotifyPropertyChanged
{
    private bool _isExpanded = true;
    private bool? _allDone;

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (_isExpanded == value) return;
            _isExpanded = value;
            PropertyChanged?.Invoke(this, new(nameof(IsExpanded)));
        }
    }

    public void RefreshCompletion(bool allDone)
    {
        if (_allDone == allDone) return;
        _allDone = allDone;
        IsExpanded = !allDone;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

public partial class MainWindow
{
    internal const string VaultWeeklySectionName = "其他周常";
    internal const string ResearchSectionName = "科研与衰退室 · 5 点搜索脉冲";
    private readonly Dictionary<(ItemsControl Page, string Name, string Player), TaskSectionExpansion> _taskSectionExpansion = [];
    private bool _homeTasksDirty = true, _recommendedTasksDirty = true, _exchangeTasksDirty = true;
    private int _lastHomeCols, _lastRecommendedCols, _lastExchangeCols;
    private double _lastHomeWidth, _lastRecommendedWidth, _lastExchangeWidth;

    private void InvalidateTaskPages()
    {
        _homeTasksDirty = _recommendedTasksDirty = _exchangeTasksDirty = true;
        RefreshTaskPages();
    }

    private void UpdateTrader()
    {
        var trader = _worldState.Trader;
        TraderTitle.Text = trader == null ? "虚空商人" : $"虚空商人 · {trader.Relay}";
        TraderClock.Text = trader?.Countdown(DateTime.UtcNow) ??
            (_worldState.LastUpdated == default ? "等待世界状态更新" : "暂无到访时间");
        if (BottomTraderText != null)
        {
            BottomTraderText.Text = trader == null
                ? "虚空商人：待更新"
                : $"虚空商人 · {trader.Countdown(DateTime.UtcNow)}";
        }
    }

    private void OpenHome_Click(object sender, RoutedEventArgs e) => SwitchToTab(12);
    private static InvasionCard BuildInvasionCard(WorldStateService world, TaskLine task, MissionRunJournal? journal,
        string player, int progress, string status)
    {
        TaskLine[] sides = task.IsSingleSidedInvasion ? [task] : task.InvasionChoices;
        var choices = sides.Select((side, index) => new InvasionChoice(
            string.Join("、", side.Rewards), world.InvasionMission(side, journal, player), side.Detail,
            Visible(index > 0), index == 0 ? progress > 0 : progress < 0)).ToArray();
        string counter = status.Length == 0 ? "" : (status.StartsWith("进行中") ? "进行中  " : "") + $"{Math.Abs(progress)}/3";
        return new(sides.FirstOrDefault()?.InvasionLocation ?? task.Title, choices, counter,
            task.End == DateTime.MaxValue ? null : task);
    }

    private bool WatchReward(TaskLine row) => row.RewardKinds.Any(_settings.InvasionRewards.Contains);
    private static string CircuitKey(TaskLine row,string name) =>
        (row.Key.EndsWith("/EXC_HARD",StringComparison.Ordinal) ? "steel/" : "normal/") + name;

    private static List<TaskLine> BuildWatchRows(AppSettings settings, Func<MarketWatchItem, MarketWatchSnapshot?>? watchSnapshot) =>
        settings.MarketWatches.Select(w =>
        {
            var snap = watchSnapshot?.Invoke(w);
            var parts = new List<string> { $"目标 {w.TargetSummary}" };
            if (snap?.CurrentPrice is int cur) parts.Insert(0, $"当前 {cur}p");
            else if (w.SavedPrice is int saved and > 0) parts.Add($"关注时 {saved}p");
            if (snap?.SevenDayAverage is double avg) parts.Add($"7日均 {avg:0.#}p");
            return new TaskLine($"{(w.Selling ? "想卖" : "想买")} · {w.Label}", string.Join(" · ", parts), Mode: "market", Key: w.Label,
                Id: w.Id, Side: w.Selling ? "sell" : "buy");
        }).ToList();

    internal static List<TaskSection> BuildHomeSections(WorldStateService world, AppSettings settings,
        DateTime now, Func<TaskLine, bool> isComplete, string? kahlMission = null,
        Func<MarketWatchItem, MarketWatchSnapshot?>? watchSnapshot = null)
    {
        var result = new List<TaskSection>();
        foreach (var section in CombineRecommendedTasks(now, world.Recommended, world.Weekly, kahlMission))
        {
            var rows = section.Rows.Where(t => (t.Start <= now || t.Mode == "arbitration") &&
                (t.End == default || t.End > now) && t.MatchesWatch(settings)).ToList();
            if (section.Name == "1999 日历") rows = CalendarCards(rows);
            if (section.Name is "入侵" or "钢铁侵袭" or WorldStateService.AlertsAndEventsSection)
                rows = rows.OrderBy(isComplete).ToList();
            if (rows.Count > 0 || section.Rows.Count == 0 || section.Rows.Any(t => !t.MatchesWatch(settings)))
                result.Add(section with { Rows = rows });
        }
        if (settings.MarketWatches.Count > 0)
            result.Add(new("交易市场 · 我的关注", BuildWatchRows(settings, watchSnapshot)));
        if (WorldStateService.HasFissureWatchSelection(settings.FissureWatch))
        {
            var fissures = world.Fissures.Where(f => f.IsWatchedHighlight && f.ExpiryUtc > now)
                .Select(f => new TaskLine(f.MissionTypeZh, $"{f.TierZh} · {f.ModeTag}　{f.Location}",
                    Mode: "fissure", End: f.ExpiryUtc) { Fissure = f }).ToList();
            if (fissures.Count > 0) result.Add(new("关注的裂隙", fissures));
        }
        if (world.Weekly.Count == 0) result.Add(new("世界任务", [new("等待世界状态更新")]));
        return result.OrderBy(s => IsWeeklyGroup(s) &&
            s.Rows.Count > 0 && s.Rows.All(isComplete)).ToList();
    }

    private static bool IsWeeklyGroup(TaskSection section) =>
        section.Name is "每周执刑官猎杀" or ResearchSectionName or VaultWeeklySectionName;

    private static List<TaskLine> CalendarCards(List<TaskLine> rows)
    {
        var cards = new List<TaskLine>();
        int number = 0;
        foreach (var row in rows)
        {
            if (row.CalendarTaskKey != null && rows.Any(t => t.Key == row.CalendarTaskKey)) continue;
            var reward = rows.FirstOrDefault(t => t.CalendarTaskKey == row.Key);
            var card = row.Rewards.Length > 0 ? row : row with
            {
                Title = $"任务 {++number:00}",
                Rewards = reward?.Rewards ?? [],
                CalendarRewardKey = reward?.Key
            };
            cards.Add(card with { Rewards = card.Rewards.Select(r => r == "CalendarVosforPack" ? "荧尘包" : r).ToArray() });
        }
        return cards;
    }

    internal static List<TaskSection> CombineRecommendedTasks(DateTime now,
        IEnumerable<TaskSection> daily, IEnumerable<TaskSection> weekly, string? kahlMission = null)
    {
        var icebind = WorldStateService.IcebindWeek(now);
        var descendia = WorldStateService.DescendiaWeek(now);
        var week = descendia.Rows[0];
        descendia.Rows.Insert(0, icebind.Rows[0] with { Title = "六人副本 · 冰缚" });
        descendia.Rows.Add(new("切片哥 · 击溃合一众", kahlMission ?? "卡尔驻军每周任务", Mode: "kahl", Start: week.Start,
            End: week.End, Key: $"kahl/{week.Start:yyyy-MM-dd}") { Rewards = ["存货储备"] });
        var source = daily.Concat(weekly).ToList();
        var research = new TaskSection(ResearchSectionName, []);
        foreach (var mode in new[] { "CT_LAB", "CT_HEX" })
        {
            var stages = source.SelectMany(section => section.Rows).Where(row => row.Mode == mode)
                .OrderBy(row => row.ConquestStage).ToArray();
            if (stages.Length == 0) continue;
            research.Rows.Add(new(mode == "CT_LAB" ? "深层科研" : "时光科研", Mode: mode,
                Start: stages[0].Start, End: stages[0].End) { Stages = stages });
        }
        research.Rows.Add(WorldStateService.NetracellWeek(now));
        var sections = source.Where(section => section.Name != icebind.Name && section.Name != descendia.Name &&
                section.Name is not ("深层科研" or "时光科研") && !section.Rows.Any(row => row.Mode is "CT_LAB" or "CT_HEX"))
            .Append(research).Append(descendia with { Name = VaultWeeklySectionName });
        return sections
            .OrderBy(section => section.Name switch
            {
                WorldStateService.AlertsAndEventsSection => 0,
                "每日突击" => 2,
                "每周执刑官猎杀" => 3,
                ResearchSectionName => 4,
                VaultWeeklySectionName => 6,
                "无尽回廊" => 7,
                "入侵" => 8,
                "钢铁侵袭" => 9,
                "高价值仲裁 · 未来 24 小时" => 10,
                "1999 日历" => 11,
                _ => 12
            }).ToList();
    }

    private List<TaskLine> _homeWatchRows = [];

    internal static bool IsLiveArbitration(TaskLine task, DateTime now) =>
        task.Mode == "arbitration" && task.Start <= now && now < task.End;

    internal static DateTime NextTaskBoundary(TaskLine task, DateTime now) =>
        task.Mode == "arbitration" && task.Start > now ? task.Start : task.End;

    private void RefreshTaskPages(bool force = false)
    {
        bool home = Page12.Visibility == Visibility.Visible;
        bool exchanges = Page14.Visibility == Visibility.Visible;
        if (!home && !exchanges && Page11.Visibility != Visibility.Visible) return;
        FrameworkElement page = home ? Page12 : exchanges ? Page14 : Page11;
        // 首次显示时由 SizeChanged 按实际宽度生成卡片，避免先排成一列再整体重建。
        if (page.ActualWidth <= 0) return;
        // Reserve the scrollbar width so changes in card height cannot cause the columns to alternate.
        double width = Math.Max(1, page.ActualWidth - SystemParameters.VerticalScrollBarWidth);
        bool weekly = !exchanges && _settings.HomeTaskCategory == "weekly";
        int columns = Math.Clamp((int)(width/224), 1, exchanges || weekly || _settings.HomeTaskCategory == "1999" ? 3 : 4);
        var now = DateTime.UtcNow;
        bool isDirty = home ? (_homeTasksDirty || columns != _lastHomeCols || Math.Abs(width - _lastHomeWidth) >= 16 || now >= _homeTasksRefreshAt)
            : exchanges ? (_exchangeTasksDirty || columns != _lastExchangeCols || Math.Abs(width - _lastExchangeWidth) >= 16)
            : (_recommendedTasksDirty || columns != _lastRecommendedCols || Math.Abs(width - _lastRecommendedWidth) >= 16);
        if (!force && !isDirty)
        {
            if (!home || _homeWatchRows.SequenceEqual(BuildWatchRows(_settings, OrderManager.GetWatchSnapshot))) return;
        }
        if (home) { _homeTasksDirty = false; _lastHomeCols = columns; _lastHomeWidth = width; }
        else if (exchanges) { _exchangeTasksDirty = false; _lastExchangeCols = columns; _lastExchangeWidth = width; }
        else { _recommendedTasksDirty = false; _lastRecommendedCols = columns; _lastRecommendedWidth = width; }

        _icebindResetAt = WorldStateService.IcebindWeek(now).Rows[0].End;
        var player = _logWatcher.PlayerName;
        var kahl = _inventory.Standing?.KahlWeek(WorldStateService.WeeklyReset(now));
        int ayaCount = 0;
        var loggedExchanges = exchanges ? _logWatcher.TaskJournal?.ExchangeKeys(player, now, out ayaCount) : null;
        (string Text, bool Manual, bool Done) Status(TaskLine task)
        {
            if (task.Stages.Length > 0)
            {
                int count = task.Stages.Count(stage => Status(stage).Done);
                bool allStagesDone = count == task.Stages.Length;
                bool anyManual = task.Stages.Any(stage => Status(stage).Manual);
                return (allStagesDone ? "已完成" : "待确认", anyManual, allStagesDone);
            }
            if (task.Mode == "exchange")
            {
                if (task.Key.EndsWith("/reminder", StringComparison.Ordinal))
                    return _settings.WeeklyExchanges.Contains(task.Key)
                        ? ("✓ 已查看", true, true) : ("标记已查看", false, false);
                if (loggedExchanges?.Contains(task.Key) == true) return ("✓ 日志已兑换", false, true);
                return _settings.WeeklyExchanges.Contains(task.Key)
                    ? ("✓ 已兑换", true, true)
                    : ("标记已兑换", false, false);
            }

            var status = _logWatcher.TaskJournal?.Status(task, player) ?? (Text: "待确认", Manual: false, Done: false);
            if (task.Mode != "kahl" || status.Manual) return status;
            return kahl?.Done switch { true => ("库存已完成", false, true), false => ("待完成", false, false), _ => status };
        }
        static bool IsNatahgasa(TaskLine task) => task.Key.EndsWith("/natahgasa/reminder", StringComparison.Ordinal);
        var list = home ? HomeTasks : exchanges ? ExchangeTasks : RecommendedTasks;
        double tileWidth = Math.Max(1,Math.Floor(width/columns)-7);
        List<TaskSection> sections;
        if (exchanges)
        {
            var currentWeek = WeeklyExchanges.ForWeek(now, ayaCount);
            _exchangeResetAt = currentWeek.Rows[0].End;
            sections = [currentWeek];
        }
        else
        {
            sections = BuildHomeSections(_worldState, _settings, now,
                task => Status(task).Done, kahl?.Mission, OrderManager.GetWatchSnapshot);
            _homeWatchRows = sections.FirstOrDefault(s => s.Name == "交易市场 · 我的关注")?.Rows ?? [];
            _homeTasksRefreshAt = sections.SelectMany(section => section.Rows).Select(task => NextTaskBoundary(task, now))
                .Where(end => end > now).DefaultIfEmpty(DateTime.MaxValue).Min();
        }
        if (!exchanges) sections = FilterTaskSections(sections);
        var firstWeekly = sections.FirstOrDefault(IsWeeklyGroup);
        var cards = sections.Select(section =>
        {
            bool alertsAndEvents = section.Name == WorldStateService.AlertsAndEventsSection;
            var rows = section.Rows;
            var period = rows.FirstOrDefault();
            var sectionClock = !alertsAndEvents && period != null && period.Mode is not ("arbitration" or "fissure") &&
                period.End != default && period.End != DateTime.MaxValue && rows.All(r => r.End == period.End) ? period : null;
            if (weekly && IsWeeklyGroup(section))
                sectionClock = section == firstWeekly ? WorldStateService.IcebindWeek(now).Rows[0] : null;
            int rowCount = rows.Count;
            if (rowCount == 0)
                rows = [new(alertsAndEvents ? "当前暂无警报或活动" :
                    section.Name.Contains("仲裁") ? "当前排期暂无匹配的仲裁" :
                    section.Name == "入侵" ? "当前暂无匹配的入侵" : "当前暂无活动")];

            var states = rows.Select(task =>
            {
                int progress = 0;
                var status = task.Mode == "invasion" && _logWatcher.TaskJournal is { } journal
                    ? journal.Status(task, player, out progress) : Status(task);
                return (Task: task, Status: status, Progress: progress);
            }).ToList();
            var counted = period?.Mode == "calendar"
                ? states.Where(r => r.Task.CalendarRewardKey != null || r.Task.Rewards.Length == 0).ToList() : states;
            int done = counted.Count(row => row.Status.Done);
            if (rowCount > 0) rowCount = counted.Count;
            bool allDone = rowCount > 0 && done == rowCount;
            bool collapsible = weekly || exchanges;
            string completion = rowCount > 0 && (weekly || period?.Mode is "calendar" or "incursion")
                ? $"已完成 {done}/{rowCount}" : "";
            TaskSectionExpansion? expansion = null;
            if (collapsible)
            {
                var key = (list, section.Name, player);
                if (!_taskSectionExpansion.TryGetValue(key, out expansion))
                    _taskSectionExpansion[key] = expansion = new TaskSectionExpansion();
                if (exchanges) expansion.RefreshCompletion(allDone);
            }
            string? shardLabel = section.Shard switch
            {
                ArchonShard.Crimson => "深红执刑官源力石",
                ArchonShard.Azure => "蔚蓝执刑官源力石",
                ArchonShard.Amber => "琥珀执刑官源力石",
                _ => null
            };
            var shardIcon = section.Shard is { } color
                ? $"pack://application:,,,/WfToolbox;component/Assets/CodexIcons/ArchonShard{color}.png" : null;
            static string WatchLabel(string title, int count) => title + " · " + (count == 0 ? "全部" : count.ToString()) + "   ▾";
            string action = section.Name switch
            {
                "入侵" => WatchLabel("关注奖励", _settings.InvasionRewards.Count),
                "高价值仲裁 · 未来 24 小时" => WatchLabel("关注任务", _settings.ArbitrationMissions.Count),
                "无尽回廊" => "设置关注",
                _ => ""
            };
            return new { section.Name, Expansion=expansion, OwnSizeScope=!weekly, Collapsible=collapsible, Completion=completion, CompletionVisibility=Visible(completion.Length>0),
                CompletionColor=FindResource(allDone ? "AccentGreen" : "TextSecondary"),
                SectionClock=sectionClock, Action=action, ActionVisibility=Visible(action.Length>0),
                ShardIcon=shardIcon, ShardLabel=shardLabel, ShardVisibility=Visible(shardIcon!=null),
                Rows=(exchanges ? states.OrderBy(row => IsNatahgasa(row.Task) ? (row.Status.Done ? 3 : 0) : (row.Status.Done ? 2 : 1))
                    : states.AsEnumerable()).Select(row =>
                {
                    var (task, status, progress) = row;
                    bool arbitration = task.Mode == "arbitration";
                    bool informational = arbitration || task.Mode is "event" or "fissure";
                    bool showClock = arbitration || task.Mode is "event" or "fissure" or "alert";
                    bool watched=WatchReward(task), market=task.Mode=="market";
                    bool exchange=task.Mode=="exchange";
                    bool wide = exchange && IsNatahgasa(task);
                    double cardWidth = wide ? (tileWidth + 5) * columns - 5 : tileWidth;
                    bool completed = status.Done;
                    bool canMark = market || (exchange
                        ? !status.Done || status.Manual
                        : task.Mode != "icebind" && player.Length > 0 && (!status.Done || status.Manual) && task.Start <= now);
                    var steps = task.Stages.Length == 0 ? null : task.Stages.Select((stage, index) =>
                    {
                        var state = Status(stage);
                        return new { Stage=stage, Number=index+1, Tip=state.Text,
                            Connector=Visible(index>0), Color=FindResource(state.Done ? "AccentGreen" : "TextSecondary"),
                            CanMark=player.Length>0 && (!state.Done || state.Manual) && stage.Start<=now };
                    }).ToArray();
                    bool invasion = task.Mode == "invasion";
                    var card = invasion ? BuildInvasionCard(_worldState, task, _logWatcher.TaskJournal, player, progress, status.Text) : null;
                    string title = arbitration ? task.ArbitrationLocation : card?.Title ?? task.Title;
                    string detail = invasion || arbitration || task.Fissure != null ? "" : task.Detail;
                    if ((task.Mode is "sortie" or "archon") && title.Split("　·　", 2) is [var mission, var place])
                        (title, detail) = (mission, place);
                    var rewards = card != null ? [] : task.Rewards.Select(name => new
                    {
                        Name = name, Watched = task.Mode == "circuit" && _settings.CircuitRewards.Contains(CircuitKey(task, name))
                    }).ToArray();
                    string label = task.Mode == "calendar" && task.CalendarRewardKey != null
                        ? (rewards.Length > 1 ? $"奖励 · {rewards.Length} 选 1" : "奖励") : "";
                    string statusText = market ? "查看报价" : status.Text;
                    if (card != null && !status.Manual)
                        statusText = (completed ? "✓ 已完成  " : "") + card.Progress;
                    else if (completed && !exchange)
                        statusText = task.Mode == "icebind" ? "✓ " + status.Text : "✓ 已完成";
                    return new {Task=task, Steps=steps, StepsVisibility=Visible(steps!=null), TaskClock=showClock?task:null,
                        Title=title, Detail=detail, Choices=card?.Choices, LiveArbitration=IsLiveArbitration(task, now),
                        RewardLabel=label, RewardLabelVisibility=Visible(label.Length>0), Rewards=rewards,
                        Tier=watched ? "★" : task.Tier, TierTip=watched ? "已关注" : null, task.Condition,
                        TileWidth=cardWidth, ContentWidth=Math.Max(1,cardWidth-26),
                        WideExchange=wide, PossibleRewards=wide ? WeeklyExchanges.NatahgasaRewards : null,
                        RewardColumns=Math.Max(1, Math.Min(5, (int)((cardWidth-24)/160))),
                        GradeVisibility=Visible(watched || task.Tier.Length>0),ConditionVisibility=Visible(task.Condition.Length>0),
                        DetailVisibility=Visible(detail.Length>0),
                        Edge = FindResource(exchange ? "BorderSubtle" : completed ? "AccentGreen" : watched ? "AccentGold" : "BorderSubtle"),
                        GradeColor=FindResource(watched ? "AccentGold" : task.Tier=="S" ? "AccentPurple" : task.Tier=="A+" ? "AccentCyan" : "FissureNeo"),
                        Accent=FindResource(completed?"AccentGreen":watched || (task.Priority && !arbitration)?"AccentGold":"TextPrimary"),
                        Status=statusText, TaskDone=completed && !exchange,
                        StatusColor=FindResource(completed ? "AccentGreen" : exchange ? "AccentGold" : "TextPrimary"),
                        ExchangeDone=exchange && completed,
                        CanMark=canMark,
                        MarkVisibility=Visible(!informational && task.Mode!="icebind" && (exchange || !completed || status.Manual) && (task.Key.Length>0 || task.Stages.Length>0)),
                        ReadOnlyStatusVisibility=Visible(task.Mode=="icebind" || (!exchange && completed && !status.Manual))};
                }).ToList()};
        }).ToList();
        if (list == RecommendedTasks && list.ItemsSource == null)
            SetProgressiveCards(list, cards, 3);
        else
            list.ItemsSource = cards;
    }

    private static Visibility Visible(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    private void TaskSectionAction_Click(object sender,RoutedEventArgs e)
    {
        if (sender is not Button button) return;
        if (button.Tag as string=="无尽回廊")
        {
            BuildCircuitChoices();
            SwitchToTab(7);
            SettingsTabs.SelectedItem=CircuitWatchTab;
            return;
        }
        bool invasion = button.Tag as string == "入侵";
        var choices = invasion ? _settings.InvasionRewards : _settings.ArbitrationMissions;
        string[] options = invasion ? WorldStateService.InvasionCategories : ["防御", "镜像防御", "生存", "拦截", "中断"];
        var anchor = button.TranslatePoint(new System.Windows.Point(0, button.ActualHeight + 4), this);
        var menu = new System.Windows.Controls.ContextMenu
        {
            PlacementTarget = this,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Relative,
            PlacementRectangle = new Rect(anchor, new System.Windows.Size(0, 0)),
            Style = (Style)FindResource("TaskWatchMenu")
        };
        foreach (string key in options)
        {
            var item = new MenuItem
            {
                Header = key,
                IsCheckable = true,
                IsChecked = choices.Contains(key),
                Style = (Style)FindResource("TaskWatchItem"),
                StaysOpenOnClick = true
            };
            item.Click += (_, _) =>
            {
                SaveWatch(choices, key, item.IsChecked);
                InvalidateTaskPages();
                RefreshWorldSidebar(DateTime.UtcNow);
            };
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    private void BuildCircuitChoices()
    {
        foreach (var (panel,steel) in new[]{(FrameWatchChoices,false),(WeaponWatchChoices,true)})
        {
            panel.Children.Clear();
            var current=_worldState.Weekly.SelectMany(s=>s.Rows).FirstOrDefault(r=>r.Mode=="circuit" &&
                r.Key.EndsWith(steel?"EXC_HARD":"EXC_NORMAL"))?.Rewards ?? [];
            int week=0;
            var weeks=_worldState.CircuitWeeks(steel).ToList();
            var additional=current.Except(weeks.SelectMany(names=>names)).ToArray();
            if (additional.Length>0) weeks.Add(additional);
            foreach (var names in weeks)
            {
                var row=new DockPanel { Margin=new Thickness(0,2,0,2) };
                string label=names==additional ? "新增奖励" : $"第 {++week:00} 周";
                row.Children.Add(new TextBlock { Text=label+(names.Any(current.Contains)?" · 本期":""), Width=116,
                    Margin=new Thickness(0,0,10,0), FontWeight=FontWeights.SemiBold,
                    VerticalAlignment=VerticalAlignment.Center,Foreground=(System.Windows.Media.Brush)FindResource("TextSecondary") });
                var items=new WrapPanel();
                foreach (var name in names)
                {
                    string key=(steel?"steel/":"normal/")+name;
                    var nameText = new TextBlock { Text=name, FontWeight=FontWeights.SemiBold, TextTrimming=TextTrimming.CharacterEllipsis };
                    var button=new Button { Content=nameText, ToolTip=name, Margin=new Thickness(0,2,5,2),Width=110,Height=29 };
                    void Paint()
                    {
                        bool selected = _settings.CircuitRewards.Contains(key);
                        button.Style = (Style)FindResource(selected ? "CircuitWatchedBtn" : "SegPillBtn");
                        nameText.Text = selected ? "✓ " + name : name;
                    }
                    Paint();
                    button.Click+=(_,_)=>{ SaveWatch(_settings.CircuitRewards,key,!_settings.CircuitRewards.Contains(key)); Paint(); };
                    items.Children.Add(button);
                }
                row.Children.Add(items);
                panel.Children.Add(row);
            }
        }
    }

    private DateTime _icebindResetAt = DateTime.MaxValue;
    private DateTime _homeTasksRefreshAt = DateTime.MaxValue;
    private DateTime _exchangeResetAt = DateTime.MaxValue;
    private readonly HashSet<TextBlock> _taskClocks = [];
    private void TaskClockLoaded(object sender,RoutedEventArgs e)
    {
        if (sender is TextBlock block) { _taskClocks.Add(block); UpdateTaskClock(block,DateTime.UtcNow); }
    }
    private void TaskClockUnloaded(object sender,RoutedEventArgs e) => _taskClocks.Remove((TextBlock)sender);
    private static void UpdateTaskClock(TextBlock block, DateTime now)
    {
        if (block.Tag is not TaskLine task) { block.Text=""; block.Visibility=Visibility.Collapsed; return; }
        var left = task.End - now;
        bool current = task.Start <= now && task.End != DateTime.MaxValue && left > TimeSpan.Zero;
        if (task.Mode == "arbitration")
        {
            string prefix = block.Name == "TaskRowClock" ? "进行中 · 剩余" : "剩余";
            block.Text = task.Start > now ? $"{task.Start.ToLocalTime():MM-dd HH:mm}–{task.End.ToLocalTime():HH:mm}" : current ? $"{prefix} {left:mm\\:ss}" : "已结束";
        }
        else if (current && (task.Mode is "icebind" or "descendia" or "kahl" or "netracell"))
        {
            string remaining = left.Days > 0 ? $"{left.Days}天 {left.Hours}时 {left.Minutes}分" : $"{left.Hours}时 {left.Minutes}分";
            block.Text = $"距每周重置 {remaining}";
        }
        else if (task.Mode is "fissure" or "bounty")
        {
            block.Text = current ? $"剩余 {(int)left.TotalMinutes}m {left.Seconds:D2}s" : "";
        }
        else
        {
            block.Text = current
                ? "剩余 " + (left.Days > 0 ? $"{left.Days}天 {left.Hours}时 {left.Minutes}分" : left.ToString(@"hh\:mm\:ss"))
                : "";
        }
        block.Visibility=Visible(block.Text.Length>0);
    }

    private void NoticeVolume_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_settings == null || _settings.NotificationVolume == (int)e.NewValue) return;
        _settings.NotificationVolume = (int)e.NewValue;
        AppPaths.SaveSettings(_settings);
    }

    private void NoticeOptions_Click(object sender,RoutedEventArgs e) => AppPaths.SaveSettings(_settings);

    private void SaveWatch(List<string> choices,string key,bool enabled)
    {
        if (enabled && !choices.Contains(key)) choices.Add(key);
        if (!enabled) choices.Remove(key);
        AppPaths.SaveSettings(_settings);
    }

    private void TaskProgress_Click(object sender,RoutedEventArgs e)
    {
        if (sender is not Button {Tag:TaskLine task}) return;
        if (task.Mode=="market")
        {
            var watch=_settings.MarketWatches.FirstOrDefault(w=>w.Id==task.Id && w.Label==task.Key && w.Selling==(task.Side=="sell"));
            if (watch!=null)
            {
                _pendingScreenMarketQuote = null;
                SwitchToTab(3);
                OrderManager.OpenWatched(watch);
            }
        }
        else if (task.Mode=="exchange")
        {
            string period=task.Key.Split('/',2)[0]+"/";
            _settings.WeeklyExchanges.RemoveAll(key => !key.StartsWith(period,StringComparison.Ordinal));
            SaveWatch(_settings.WeeklyExchanges,task.Key,!_settings.WeeklyExchanges.Contains(task.Key));
            InvalidateTaskPages();
        }
        else if (_logWatcher.PlayerName.Length>0)
        {
            if (task.Stages.Length > 0)
            {
                var journal = _logWatcher.TaskJournal;
                if (journal != null)
                {
                    bool allDone = task.Stages.All(s => journal.Status(s, _logWatcher.PlayerName).Done);
                    foreach (var stage in task.Stages)
                    {
                        var st = journal.Status(stage, _logWatcher.PlayerName);
                        if (!allDone && !st.Done)
                            journal.Toggle(stage, _logWatcher.PlayerName);
                        else if (allDone && st.Manual)
                            journal.Toggle(stage, _logWatcher.PlayerName);
                    }
                }
            }
            else
            {
                _logWatcher.TaskJournal?.Toggle(task, _logWatcher.PlayerName);
            }
        }
    }
}

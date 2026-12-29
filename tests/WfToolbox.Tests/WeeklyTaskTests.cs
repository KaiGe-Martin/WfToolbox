using System.Globalization;
using System.IO;
using System.Text.Json;
using WfToolbox.App.Models;
using WfToolbox.App.Services;
using WfToolbox.App.Views;
using Xunit;

namespace WfToolbox.Tests;

public class WeeklyTaskTests
{
    [Fact]
    public void SidebarHidesCompletedAlertsForCurrentPlayerAndKeepsActiveEvents()
    {
        var now = DateTime.UtcNow;
        var settings = AppSettings.CreateDefault();
        using var world = new WorldStateService(settings);
        var mars = new TaskLine("Olympus", Node: "SolNode30", Mode: "alert", Key: "a",
            Start: now.AddDays(-3), End: now.AddDays(5));
        var tau = mars with { Title = "熔城", Node = "TauNode124", Key = "b" };
        var section = new TaskSection(WorldStateService.AlertsAndEventsSection, [mars, tau]);
        world.Weekly.Add(section);
        var path = Path.GetTempFileName();
        try
        {
            var run = new LoggedRun("Tenno", now.AddDays(-2), now.AddDays(-2).AddMinutes(5), mars.Node, "alert", "", "");
            File.WriteAllText(path, JsonSerializer.Serialize(new { Runs = new[] { run }, Marks = Array.Empty<TaskMark>() }));
            var journal = new MissionRunJournal(path);
            string[] Visible(string player) => MainWindow.BuildWorldSidebar(world, settings, now, journal, player)
                .Groups.Where(g => g.Title == section.Name).SelectMany(g => g.Rows).Cast<WorldSidebarRow>()
                .Select(r => r.Title).ToArray();
            Assert.Equal(new[] { tau.Title }, Visible("Tenno"));
            journal.Toggle(tau, "Tenno");
            Assert.Empty(Visible("Tenno"));
            Assert.Equal(2, Visible("Other").Length);
            section.Rows.Add(new("热美亚裂缝", Mode: "event", End: now.AddDays(1)));
            Assert.Equal(new[] { "热美亚裂缝" }, Visible("Tenno"));
            section.Rows.Add(mars with { Key = "new", Start = now.AddHours(-1) });
            Assert.Equal(2, Visible("Tenno").Length);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void TaskNoticesRespectWatchSwitchesAndBothTenMinuteWindows()
    {
        var s = AppSettings.CreateDefault();
        var start = DateTime.UtcNow;
        var end = start.AddHours(1);
        var arb = new TaskLine("防御", Mode: "arbitration", Start: start, End: end) { ArbitrationMission = "防御" };
        var invasion = new TaskLine("部件", Mode: "invasion", Start: start, End: end) { RewardKinds = ["武器部件"] };
        Assert.False(arb.NoticeDue(s, start.AddMinutes(-11)));
        Assert.True(arb.NoticeDue(s, start.AddMinutes(-10)));
        Assert.False(arb.NoticeDue(s, start));
        Assert.True(arb.NoticeDue(s, end.AddMinutes(-10)));
        Assert.False(arb.NoticeDue(s, end));
        s.NotifyArbStart = false;
        Assert.False(arb.NoticeDue(s, start.AddMinutes(-1)));
        Assert.True(arb.NoticeDue(s, end.AddMinutes(-1)));
        s.NotifyArbEnd = false;
        Assert.False(arb.NoticeDue(s, end.AddMinutes(-1)));
        s.NotifyArbStart = s.NotifyArbEnd = true;
        s.ArbitrationMissions = ["生存"];
        Assert.False(arb.NoticeDue(s, start.AddMinutes(-1)));
        Assert.False(arb.NoticeDue(s, end.AddMinutes(-1)));
        Assert.False(invasion.NoticeDue(s, start.AddSeconds(-1)));
        Assert.True(invasion.NoticeDue(s, start));
        Assert.False(invasion.NoticeDue(s, end));
        s.InvasionRewards = ["Forma"];
        Assert.False(invasion.NoticeDue(s, start));
        s.InvasionRewards.Add("武器部件");
        Assert.True(invasion.NoticeDue(s, start));
        s.NotifyInvasion = false;
        Assert.False(invasion.NoticeDue(s, start));
    }

    [Fact]
    public void LiveArbitrationChangesAtTheSlotBoundaryEvenWhenThePreviousSlotWasFiltered()
    {
        var start = DateTime.UtcNow.Date.AddHours(14);
        var slot = new TaskLine("生存", Mode: "arbitration", Start: start, End: start.AddHours(1));
        Assert.False(MainWindow.IsLiveArbitration(slot, start.AddTicks(-1)));
        Assert.True(MainWindow.IsLiveArbitration(slot, start));
        Assert.False(MainWindow.IsLiveArbitration(slot, slot.End));
        Assert.False(MainWindow.IsLiveArbitration(slot with { Mode = "alert" }, start));
        Assert.Equal(start, MainWindow.NextTaskBoundary(slot, start.AddMinutes(-10)));
        Assert.Equal(slot.End, MainWindow.NextTaskBoundary(slot, start));
    }

    [Fact]
    public void HomeKeepsUpcomingWatchedArbitrationsInRecommendedOrder()
    {
        var settings = AppSettings.CreateDefault();
        settings.ArbitrationMissions = ["防御"];
        using var world = new WorldStateService(settings);
        var now = DateTime.UtcNow;
        var live = new TaskLine("生存", Mode: "arbitration", Start: now, End: now.AddHours(1)) { ArbitrationMission = "生存" };
        var defense = live with { Title = "防御", ArbitrationMission = "防御", Start = now.AddHours(3), End = now.AddHours(4) };
        var later = defense with { Start = now.AddHours(15), End = now.AddHours(16) };
        const string title = "高价值仲裁 · 未来 24 小时";
        world.Recommended.Add(new(title, [live, later, defense]));
        world.Recommended.Add(new("入侵", [defense with { Mode = "invasion" }]));
        var home = MainWindow.BuildHomeSections(world, settings, now, _ => false);
        Assert.Equal(new[] { later, defense }, Assert.Single(home, s => s.Name == title).Rows);
        Assert.DoesNotContain(home, s => s.Name == "入侵");
    }

    [Fact]
    public void TaskWatchesFilterActiveRowsAndClearingRestoresAll()
    {
        var settings = AppSettings.CreateDefault();
        using var world = new WorldStateService(settings);
        var now = DateTime.UtcNow;
        var defense = new TaskLine("防御", Mode: "arbitration", End: now.AddMinutes(30)) { ArbitrationMission = "防御" };
        var mirror = defense with { Title = "镜像防御", ArbitrationMission = "镜像防御" };
        var forma = new TaskLine("Forma", Mode: "invasion", End: now.AddHours(1)) { RewardKinds = ["Forma"] };
        var part = forma with { Title = "部件", RewardKinds = ["武器部件"] };
        world.Recommended.Add(new("高价值仲裁 · 未来 24 小时", [defense, mirror]));
        world.Recommended.Add(new("入侵", [forma, part]));
        TaskLine[] Home() => MainWindow.BuildHomeSections(world, settings, now, _ => false)
            .SelectMany(section => section.Rows).Where(t => t.Mode is "invasion" or "arbitration").ToArray();
        settings.ArbitrationMissions = ["防御"];
        settings.InvasionRewards = ["武器部件"];
        Assert.Equal(new[] { part, defense }, Home());
        settings.ArbitrationMissions = ["生存"];
        Assert.Equal(part, Assert.Single(Home()));
        settings.ArbitrationMissions.Clear();
        settings.InvasionRewards.Clear();
        Assert.Equal(new[] { forma, part, defense, mirror }, Home());
    }

    [Fact]
    public void WorldSidebarPrioritizesActiveGroupsAndSkipsUnwatchedEntries()
    {
        var settings = AppSettings.CreateDefault();
        settings.InvasionRewards = ["电磁力场装置"];
        settings.FissureWatch.WatchedModes = ["钢铁"];
        settings.FissureWatch.WatchedTiers = ["前纪"];
        settings.FissureWatch.WatchedMissionTypes = ["防御"];
        using var world = new WorldStateService(settings);
        var now = new DateTime(2026, 12, 6, 12, 0, 0, DateTimeKind.Utc);
        object Stamp(DateTime time) => new Dictionary<string, object>
        {
            ["$date"] = new Dictionary<string, string> { ["$numberLong"] = new DateTimeOffset(time).ToUnixTimeMilliseconds().ToString() }
        };
        var expiry = Stamp(DateTime.UtcNow.AddDays(7));
        var activation = Stamp(now.AddHours(-1));
        world.ParseOfficialWorldState(JsonSerializer.Serialize(new
        {
            Goals = new[] { new { Tag = "HeatFissure", Activation = activation, Expiry = expiry } },
            VoidTraders = new[] { new { Character = "Baro", Node = "MercuryHUB", Activation = activation, Expiry = expiry } },
            ActiveMissions = new[]
            {
                new { Node="SolNode100", MissionType="MT_DEFENSE", Modifier="VoidT2", Hard=true, Expiry=expiry },
                new { Node="SolNode100", MissionType="MT_DEFENSE", Modifier="VoidT2", Hard=false, Expiry=expiry }
            },
            Invasions = new[]
            {
                new { Node="SolNode100", Faction="FC_CORPUS", DefenderFaction="FC_GRINEER", Activation=activation,
                    AttackerReward=new { countedItems = new[] { new { ItemType="/Lotus/Types/Items/Research/EnergyComponent", ItemCount=3 } } },
                    DefenderReward=new { credits=100 }, Completed=false }
            }
        }));
        var sidebar = MainWindow.BuildWorldSidebar(world, settings, now);
        Assert.Equal(new[] { "警报与活动", "虚空商人", "关注的入侵", "关注的裂隙", "高价值仲裁" },
            sidebar.Groups.Select(group => group.Title));
        Assert.Equal("热美亚裂缝", Assert.IsType<WorldSidebarRow>(Assert.Single(sidebar.Groups[0].Rows)).Title);
        Assert.True(sidebar.Groups[2].SeparateCards);
        Assert.True(sidebar.Groups[4].SeparateCards);
        Assert.All(sidebar.Groups.Where(g => g != sidebar.Groups[2] && g != sidebar.Groups[4]), group => Assert.False(group.SeparateCards));
        var invasion = Assert.IsType<InvasionCard>(Assert.Single(sidebar.Groups[2].Rows));
        Assert.DoesNotContain("二选一", invasion.Title);
        Assert.Equal(2, invasion.Choices.Length);
        Assert.Contains("电磁力场装置", invasion.Choices[0].Reward);
        Assert.All(invasion.Choices, c => Assert.DoesNotContain("支援", c.Reward));
        Assert.Equal("支援科普斯", invasion.Choices[0].Tip);
        Assert.Empty(invasion.Progress);
        Assert.True(Assert.IsType<FissureItem>(Assert.Single(sidebar.Groups[3].Rows)).IsSteelPath);

        settings.InvasionRewards.Clear();
        Assert.Contains(MainWindow.BuildWorldSidebar(world, settings, now).Groups, g => g.Title == "关注的入侵");
        settings.InvasionRewards.Add("Forma");
        settings.FissureWatch.WatchedTiers.Clear();
        var filtered = MainWindow.BuildWorldSidebar(world, settings, now);
        Assert.Equal(new[] { "警报与活动", "虚空商人", "高价值仲裁" }, filtered.Groups.Select(g => g.Title));
        var beforeVisit = MainWindow.BuildWorldSidebar(world, settings, now.AddHours(-2));
        Assert.DoesNotContain(beforeVisit.Groups, g => g.Title == "虚空商人");
    }

    [Fact]
    public void WorldSidebarShowsThreeArbitrationsSortedByStartAndIncludesTheLiveSlot()
    {
        using var world = new WorldStateService(AppSettings.CreateDefault());
        var day = new DateTime(2026, 12, 6, 0, 0, 0, DateTimeKind.Utc);
        foreach (bool hasLiveSlot in new[] { true, false })
        {
            var now = Enumerable.Range(0, 24).Select(hour => day.AddHours(hour).AddMinutes(5))
                .First(time => world.UpcomingHighValueArbitrations(time, 1).Any() == hasLiveSlot);
            var (groups, refreshAt) = MainWindow.BuildWorldSidebar(world, AppSettings.CreateDefault(), now);
            var rows = Assert.Single(groups).Rows.Cast<ArbitrationCard>().ToArray();
            var expected = world.UpcomingHighValueArbitrations(now).Take(3).ToArray();
            Assert.Equal(3, rows.Length);
            Assert.Equal(expected.Select(task => task.Title), rows.Select(row => row.Task.Title));
            Assert.All(rows, row =>
            {
                Assert.NotEmpty(row.Task.ArbitrationLocation);
                Assert.EndsWith("　·　" + row.Task.ArbitrationLocation, row.Task.Title);
                Assert.Contains(row.Task.ArbitrationMission, row.Task.Title.Split("　·　")[0]);
            });
            Assert.Equal(hasLiveSlot, rows[0].Clock != null);
            Assert.All(rows.Skip(1), row => Assert.Null(row.Clock));
            Assert.Equal(hasLiveSlot ? expected[0].End : expected[0].Start, refreshAt);
        }
    }

    [Fact]
    public void RecommendedTasksKeepTheThreeWeeklyCardsTogetherInOrder()
    {
        var now = DateTime.UtcNow;
        var icebind = WorldStateService.IcebindWeek(now);
        var sections = MainWindow.CombineRecommendedTasks(now,
            [new("入侵", []), icebind, new("每日突击", []), new("高价值仲裁 · 未来 24 小时", []), new("钢铁侵袭", [])],
            [new(WorldStateService.AlertsAndEventsSection, []), new("深层科研", [new("阶段", Mode: "CT_LAB")]), new("1999 日历", []),
             new("无尽回廊", []), new("时光科研", [new("阶段", Mode: "CT_HEX")]), new("每周执刑官猎杀", [])]);
        Assert.Equal(new[] { WorldStateService.AlertsAndEventsSection, "每日突击", "每周执刑官猎杀",
            MainWindow.ResearchSectionName, MainWindow.VaultWeeklySectionName, "无尽回廊", "入侵", "钢铁侵袭", "高价值仲裁 · 未来 24 小时", "1999 日历" },
            sections.Select(s => s.Name));
        var research = sections.Single(s => s.Name == MainWindow.ResearchSectionName);
        Assert.Equal(new[] { "深层科研", "时光科研", "衰退室" }, research.Rows.Select(r => r.Title));
        Assert.Equal(new[] { "CT_LAB", "CT_HEX", "netracell" }, research.Rows.Select(r => r.Mode));
        var grouped = sections.Single(s => s.Name == MainWindow.VaultWeeklySectionName);
        Assert.Equal(new[] { "icebind", "descendia", "kahl" }, grouped.Rows.Select(r => r.Mode));
        Assert.Equal(new[] { "六人副本 · 冰缚", "沉沦之地", "切片哥 · 击溃合一众" }, grouped.Rows.Select(r => r.Title));
        Assert.Single(grouped.Rows.Select(r => r.End).Distinct());
    }

    [Fact]
    public void TaskTabsKeepCompletedTasksAndAllCircuitChoices()
    {
        var settings = AppSettings.CreateDefault();
        settings.InvasionRewards = ["电磁力场装置"];
        settings.CircuitRewards = ["steel/TestGenesis"];
        settings.MarketWatches = [new("id", "slug", "测试物品", null, null, null, null, null)];
        settings.FissureWatch.WatchedTiers = ["前纪"];
        settings.FissureWatch.WatchedMissionTypes = ["防御"];
        using var world = new WorldStateService(settings);
        var now = DateTime.UtcNow;
        object Stamp(DateTime time) => new Dictionary<string, object>
        {
            ["$date"] = new Dictionary<string, string> { ["$numberLong"] = new DateTimeOffset(time).ToUnixTimeMilliseconds().ToString() }
        };
        var activation = Stamp(now.AddHours(-1));
        var expiry = Stamp(now.AddHours(1));
        world.ParseOfficialWorldState(JsonSerializer.Serialize(new
        {
            Goals = new[] { new { Tag = "HeatFissure", Activation = activation, Expiry = expiry } },
            ActiveMissions = new[]
            {
                new { Node="SolNode100", MissionType="MT_DEFENSE", Modifier="VoidT2", Hard=true, Expiry=expiry },
                new { Node="SolNode100", MissionType="MT_DEFENSE", Modifier="VoidT2", Hard=false, Expiry=expiry },
                new { Node="SolNode100", MissionType="MT_DEFENSE", Modifier="VoidT2", Hard=true, Expiry=Stamp(now.AddMinutes(-1)) }
            },
            Invasions = new[]
            {
                new { Node="SolNode100", Faction="FC_CORPUS", DefenderFaction="FC_GRINEER", Activation=activation, Expiry=expiry,
                    AttackerReward=new { countedItems = new[] { new { ItemType="/Lotus/Types/Items/Research/EnergyComponent", ItemCount=3 } } },
                    DefenderReward=new { credits=100 }, Completed=false }
            },
            EndlessXpSchedule = new[] { new { Activation = activation, Expiry = expiry,
                CategoryChoices = new[] { new { Category = "EXC_HARD", Choices = new[] { "TestGenesis", "OtherGenesis" } } } } }
        }));

        var home = MainWindow.BuildHomeSections(world, settings, now, task => task.Mode == "icebind");
        Assert.Contains(home, section => section.Name == "交易市场 · 我的关注");
        Assert.Equal("fissure", Assert.Single(home.Single(s => s.Name == "关注的裂隙").Rows).Mode);
        Assert.Equal(new[] { "TestGenesis", "OtherGenesis" }, Assert.Single(home.Single(s => s.Name == "无尽回廊").Rows).Rewards);
        Assert.Contains(home.SelectMany(s => s.Rows), t => t.Mode == "icebind");
        Assert.Contains(home, section => section.Name == MainWindow.ResearchSectionName && section.Rows.Any(row => row.Mode == "netracell"));
        var completed = MainWindow.BuildHomeSections(world, settings, now, _ => true);
        Assert.Single(completed.Single(s => s.Name == "入侵").Rows);
        Assert.Equal(3, completed.Single(s => s.Name == MainWindow.VaultWeeklySectionName).Rows.Count);
    }

    [Fact]
    public void TaskTabsSortIndependentRowsAndWeeklyGroupsWithoutReorderingStages()
    {
        var settings = AppSettings.CreateDefault();
        using var world = new WorldStateService(settings);
        var now = DateTime.UtcNow;
        TaskLine[] Rows(string mode) => new[] { "1", "2", "3" }.Select(n =>
            new TaskLine(n, Mode: mode, End: now.AddDays(1))).ToArray();
        world.Recommended.Add(new("每日突击", [.. Rows("sortie")]));
        world.Recommended.Add(new("钢铁侵袭", [.. Rows("incursion")]));
        world.Recommended.Add(new("入侵", [.. Rows("invasion")]));
        world.Weekly.Add(new("每周执刑官猎杀", [.. Rows("archon")]));
        var home = MainWindow.BuildHomeSections(world, settings, now, t => t.Title == "1" || t.Mode == "archon");
        foreach (var name in new[] { "入侵", "钢铁侵袭" })
            Assert.Equal(new[] { "2", "3", "1" }, home.Single(g => g.Name == name).Rows.Select(t => t.Title));
        Assert.Equal(new[] { "1", "2", "3" }, home.Single(g => g.Name == "每日突击").Rows.Select(t => t.Title));
        Assert.True(home.FindIndex(g => g.Name == "每周执刑官猎杀") > home.FindIndex(g => g.Name == MainWindow.VaultWeeklySectionName));
    }

    [Fact]
    public void CalendarMergesByKeyKeepsUnpairedRowsAndSupportsOldMarks()
    {
        var settings = AppSettings.CreateDefault();
        using var world = new WorldStateService(settings);
        var now = DateTime.UtcNow;
        var task = new TaskLine("任务", "完成挑战", Mode: "calendar", End: now.AddDays(1), Key: "a");
        var reward = task with { Title = "奖励", Detail = "", Key = "r", CalendarTaskKey = "a", Rewards = ["Forma", "CalendarVosforPack"] };
        world.Weekly.Add(new("1999 日历", [task, task with { Key = "b" }, reward, reward with { Key = "extra", CalendarTaskKey = null }]));
        var rows = MainWindow.BuildHomeSections(world, settings, now, _ => true).Single(g => g.Name == "1999 日历").Rows;
        Assert.Equal(new[] { "a", "b", "extra" }, rows.Select(t => t.Key));
        Assert.Equal("完成挑战", rows[0].Detail);
        Assert.Equal(new[] { "Forma", "荧尘包" }, rows[0].Rewards);
        var journal = new MissionRunJournal();
        journal.Toggle(reward, "Tenno");
        Assert.True(journal.Status(rows[0], "Tenno").Manual);
        journal.Toggle(rows[0], "Tenno");
        Assert.False(journal.Status(reward, "Tenno").Done);
    }

    [Fact]
    public void IndependentStandingUsesRankThresholdsAndKeepsRankAndTodaySeparate()
    {
        var now = new DateTime(2026, 12, 7, 4, 0, 0, DateTimeKind.Utc);
        using var profile = JsonDocument.Parse("""
            {"Affiliations":[{"Tag":"ZarimanSyndicate","Title":3,"Standing":83000},
              {"Tag":"NecraloidSyndicate","Title":2,"Standing":71000},
              {"Tag":"LibrarySyndicate","Standing":51421},{"Tag":"NightcapJournalSyndicate","Title":3},
              {"Tag":"KahlSyndicate","Title":3}],"DailyAffiliationZariman":0,"DailyAffiliationLibrary":26367}
            """);
        using var inventory = JsonDocument.Parse("""
            {"Affiliations":[{"Tag":"KahlSyndicate","Title":3}],
             "NokkoColony":{"JournalEntries":[{"EntryType":"/Lotus/Types/Items/MushroomJournal/PlainMushroomJournalItem","Progress":4},
              {"EntryType":"/Lotus/Types/Items/MushroomJournal/GasMushroomJournalItem","Progress":18}]},
             "MiscItems":[{"ItemType":"/Lotus/Types/Items/MiscItems/KahlCreds","ItemCount":40}]}
            """);
        var account = StandingSnapshot.Read(profile.RootElement, now)!;
        var local = StandingSnapshot.Read(inventory.RootElement, now.AddMinutes(-2))!;
        var rows = StandingSnapshot.DisplayRows(account, local, now);
        var zariman = rows.Single(r => r.Tag == "ZarimanSyndicate");
        Assert.Equal(("3 / 5", "0", $"{12000:N0} / {70000:N0}"), (zariman.Rank, zariman.Today, zariman.Balance));
        var necraloid = rows.Single(r => r.Tag == "NecraloidSyndicate");
        Assert.Equal("2 / 3", necraloid.Rank);
        var simaris = rows.Single(r => r.Tag == "LibrarySyndicate");
        Assert.Equal(("无等级", $"{26367:N0}", $"{51421:N0} / {125000:N0}"), (simaris.Rank, simaris.Today, simaris.Balance));
        Assert.Equal("1 / 16 种", rows.Single(r => r.Tag == "NightcapJournalSyndicate").Balance);
        Assert.Equal("40 存货储备", rows.Single(r => r.Tag == "KahlSyndicate").Balance);
        Assert.Equal("待同步", StandingSnapshot.DisplayRows(account, local, now.AddDays(1)).Single(r => r.Tag == "LibrarySyndicate").Today);
    }

    [Fact]
    public void KahlUsesTheWeeklyRecordRatherThanTheAccountRank()
    {
        var week = new DateTime(2025, 6, 16, 0, 0, 0, DateTimeKind.Utc);
        var pending = new StandingSnapshot(week.AddHours(2), [], [], null, 40, [new(589, 1, true), new(592, 2, false)]);
        Assert.Equal((false, "越狱"), pending.KahlWeek(week));
        Assert.Null(pending.KahlWeek(week.AddDays(7)).Done);
        var advanced = pending with { KahlMissions = [new(589, 1, true), new(593, 2, false)] };
        Assert.True(advanced.KahlWeek(week).Done);
    }

    [Theory]
    [InlineData("""{"hubMission":"SolNode720","name":"DeimosHub_HUB"}""")]
    [InlineData("""{"name":"SolNode720"}""")]
    public void NetracellRequiresTheInitializedModeAndSuccessfulSettlement(string launch)
    {
        var now = DateTime.UtcNow;
        var task = WorldStateService.NetracellWeek(now);
        var journal = new MissionRunJournal();
        const string player = "Tenno";
        string epoch = task.Start.AddMinutes(1).ToString("ddd MMM d HH:mm:ss yyyy", CultureInfo.InvariantCulture);

        void Read(string line) => journal.Observe(line, player, true);
        void Enter(int timestamp, string mode)
        {
            Read($"{timestamp} Sys [Info]: Client loaded {launch} with MissionInfo:");
            Read($"    \"missionType\" : \"{mode}\",");
            Read("}");
            Read($"{timestamp}.01 Game [Info]: OnStateStarted, mission type={mode}");
        }

        Read($"0.1 Sys [Diag]: Current time: sample [UTC: {epoch}]");
        Enter(1, "MT_SABOTAGE");
        Read("4 Script [Info]: EndOfMatch.lua: GiveMissionRewards. success=true");
        Assert.False(journal.Status(task, player).Done);

        Enter(10, "MT_VAULTS");
        Assert.Equal("进行中", journal.Status(task, player).Text);
        Read("11 Sys [Info]: TRANSMISSION: Received Transmission: /Lotus/Sounds/Dialog/EntratiNetracells/DLootPickedUp0330Tagfer");
        Assert.False(journal.Status(task, player).Done);
        Read("12 Script [Info]: EndOfMatch.lua: GiveMissionRewards. success=false");
        Assert.False(journal.Status(task, player).Done);

        Enter(20, "MT_VAULTS");
        Read("22 Net [Info]: MatchingService::EndSession");
        Read("23 Script [Info]: EndOfMatch.lua: GiveMissionRewards. success=true");
        Assert.False(journal.Status(task, player).Done);

        Enter(30, "MT_VAULTS");
        Read("36 Script [Info]: EndOfMatch.lua: EndOfMatch.lua: GiveMissionRewards. success=true");
        Assert.Equal(("日志已完成", false, true), journal.Status(task, player));
        Assert.False(journal.Status(task, "OtherTenno").Done);
        Assert.False(journal.Status(WorldStateService.NetracellWeek(task.End), player).Done);
    }


    [Fact]
    public void DescendiaManualCompletionResetsWithTheWeeklyTask()
    {
        var reset = new DateTime(2026, 12, 7, 0, 0, 0, DateTimeKind.Utc);
        var previous = Assert.Single(WorldStateService.DescendiaWeek(reset.AddSeconds(-1)).Rows);
        var current = Assert.Single(WorldStateService.DescendiaWeek(reset).Rows);
        Assert.Equal(reset, previous.End);
        Assert.Equal(reset, current.Start);
        Assert.Equal(reset.AddDays(7), current.End);
        var journal = new MissionRunJournal();
        journal.Toggle(previous, "Tenno");
        Assert.True(journal.Status(previous, "Tenno").Done);
        Assert.False(journal.Status(current, "Tenno").Done);
    }

    [Theory]
    [InlineData("SolNode253")]
    [InlineData("SolNode253_Hard")]
    public void DescendiaRequiresTheFinalBossAndSuccessfulSettlement(string missionName)
    {
        var now = DateTime.UtcNow;
        var row = Assert.Single(WorldStateService.DescendiaWeek(now).Rows);
        var journal = new MissionRunJournal();
        void Read(string line) => journal.Observe(line, "Tenno", true);
        void Load(int time, string mission) => Read($$"""{{time}} Sys [Info]: Client loaded {"name":"{{mission}}"} with MissionInfo:""");
        void Boss(int time) => Read($"{time} Sys [Info]: TRANSMISSION: Received Transmission: /Lotus/Sounds/Dialog/Descendia/DHellDeath2430Roathe");
        void Reward(int time, bool success) => Read($"{time} Script [Info]: EndOfMatch.lua: GiveMissionRewards. success={success.ToString().ToLowerInvariant()}");
        void Save(int time) => Read($"{time} Script [Info]: EndOfMatch.lua: DbUpdateComplete");
        string Status() => journal.Status(row, "Tenno").Text;
        var epoch = now < row.Start.AddMinutes(1) ? row.Start : now.AddMinutes(-1);
        Read($"0.1 Sys [Diag]: Current time: test [UTC: {epoch.ToString("ddd MMM d HH:mm:ss yyyy", CultureInfo.InvariantCulture)}]");

        Load(1, "SolNode252_Hard");
        Boss(2);
        Reward(3, true);
        Save(4);
        Assert.Equal("待确认", Status());

        Load(5, missionName);
        Read("6 Sys [Info]: ClientImpl::StreamRegion: /Lotus/Levels/DevilTower/BossArenaUriel.level");
        Reward(7, true);
        Save(8);
        Assert.Equal("待确认", Status());
        Boss(9);
        Reward(10, false);
        Save(11);
        Assert.Equal("待确认", Status());

        Load(12, missionName);
        Boss(13);
        Save(14);
        Assert.Equal("待确认", Status());
        Reward(15, true);
        Assert.Equal("待确认", Status());
        Save(16);
        Assert.Equal("日志已完成", Status());
        Assert.False(journal.Status(row, "OtherTenno").Done);
        Assert.False(journal.Status(Assert.Single(WorldStateService.DescendiaWeek(row.End).Rows), "Tenno").Done);
    }

    [Fact]
    public void CompletingASectionClosesItOnceAndAllowsManualReopening()
    {
        var expansion = new TaskSectionExpansion();
        expansion.RefreshCompletion(false);
        Assert.True(expansion.IsExpanded);
        expansion.IsExpanded = false;
        expansion.RefreshCompletion(false);
        Assert.False(expansion.IsExpanded);
        expansion.IsExpanded = true;
        expansion.RefreshCompletion(true);
        Assert.False(expansion.IsExpanded);
        expansion.IsExpanded = true;
        expansion.RefreshCompletion(true);
        Assert.True(expansion.IsExpanded);
        expansion.IsExpanded = false;
        expansion.RefreshCompletion(false);
        Assert.True(expansion.IsExpanded);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ActiveGoalsShareTheAlertSectionEvenWhenThereAreNoAlerts(bool hasAlert)
    {
        using var ws = new WorldStateService(AppSettings.CreateDefault());
        var now = DateTimeOffset.UtcNow;
        object Stamp(DateTimeOffset time) => new Dictionary<string, object>
        {
            ["$date"] = new Dictionary<string, string> { ["$numberLong"] = time.ToUnixTimeMilliseconds().ToString() }
        };
        var feed = new
        {
            Alerts = hasAlert ? new object[]
            {
                new { Activation = Stamp(now.AddHours(-1)), Expiry = Stamp(now.AddHours(1)),
                    MissionInfo = new { location = "SolNode45", missionType = "MT_EXTERMINATION", missionReward = new { credits = 1000 } } }
            } : [],
            Goals = new object[]
            {
                new { Tag = "HeatFissure", Node = "SolNode129", Activation = Stamp(now.AddHours(-1)), Expiry = Stamp(now.AddDays(7)),
                    Reward = new { items = new[] { "/Lotus/StoreItems/Weapons/Corpus/LongGuns/CrpBFG/Vandal/VandalCrpBFG" } } },
                new { Tag = "FriendlyFireTacAlert", Desc = "/Lotus/Language/Menu/CorpusRazorbackProject", Node = "EventNode5", VictimNode = "SaturnHUB",
                    Fomorian = true, Activation = Stamp(now.AddHours(-1)), Expiry = Stamp(now.AddDays(3)),
                    Reward = new { credits = 200000, items = new[] { "/Lotus/StoreItems/Types/Items/MiscItems/OrokinCatalyst" } } },
                new { Tag = "Fomorian", Activation = Stamp(now.AddDays(-2)), Expiry = Stamp(now.AddDays(-1)) },
                new { Tag = "GhoulEmergence", Activation = Stamp(now.AddDays(1)), Expiry = Stamp(now.AddDays(3)) }
            }
        };
        ws.ParseOfficialWorldState(JsonSerializer.Serialize(feed));
        var rows = ws.Weekly.Single(s => s.Name == WorldStateService.AlertsAndEventsSection).Rows;
        Assert.Equal(hasAlert ? new[] { "alert", "event", "event" } : new[] { "event", "event" }, rows.Select(r => r.Mode));
        var fractures = rows.First(r => r.Mode == "event");
        Assert.Equal("热美亚裂缝", fractures.Title);
        Assert.Equal("活动 · 金星 · 奥布山谷", fractures.Detail);
        var razorback = rows.Last();
        Assert.Equal("利刃豺狼舰队", razorback.Title);
        Assert.Contains("土星", razorback.Detail);
        Assert.Equal(now.AddDays(7).ToUnixTimeMilliseconds(), new DateTimeOffset(fractures.End).ToUnixTimeMilliseconds());
        Assert.Contains("奥堤克光子枪·破坏者", fractures.Rewards);
        var journal = new MissionRunJournal();
        journal.Toggle(fractures, "Tenno");
        Assert.False(journal.Status(fractures, "Tenno").Done);
    }

    [Fact]
    public void ExchangesFollowMondayAndKeysExpireWithEachWeek()
    {
        var anchor=new DateTime(2026,12,7,0,0,0,DateTimeKind.Utc);
        var first=WeeklyExchanges.ForWeek(anchor);
        Assert.Equal(13, first.Rows.Count);
        var tau = Assert.Single(first.Rows.OfType<WeeklyExchangeLine>(), row => row.Vendor == "娜塔喀萨");
        Assert.EndsWith("/natahgasa/reminder", tau.Key);
        Assert.DoesNotContain(WeeklyExchanges.ForWeek(anchor.AddDays(7)).Rows, row => row.Key == tau.Key);
        Assert.Equal(14, WeeklyExchanges.NatahgasaRewards.Select(item => item.Icon).Distinct().Count());
        var reminder = Assert.Single(first.Rows.OfType<WeeklyExchangeLine>(), r => r.Vendor == "言录使");
        Assert.EndsWith("/acrithis/reminder", reminder.Key);
        Assert.DoesNotContain(WeeklyExchanges.ForWeek(anchor.AddDays(7)).Rows, r => r.Key == reminder.Key);
        var featured = Assert.IsType<WeeklyExchangeLine>(first.Rows[0]);
        Assert.Equal("泰辛", featured.Vendor);
        Assert.Equal("中继站", featured.Location);
        Assert.All(new[] { 0, 2, 3, 6 }, week =>
            Assert.Equal("裂罅 MOD", WeeklyExchanges.ForWeek(anchor.AddDays(week * 7)).Rows[0].Title));
        Assert.Contains("30,000 内融核心", WeeklyExchanges.ForWeek(anchor.AddDays(7)).Rows[0].Title);
        Assert.Contains("Forma ×3", WeeklyExchanges.ForWeek(anchor.AddDays(-7)).Rows[0].Title);
        Assert.Equal(first.Rows[0].Title, WeeklyExchanges.ForWeek(anchor.AddDays(56)).Rows[0].Title);
        Assert.All(first.Rows,row=>Assert.Equal(anchor.AddDays(7),row.End));
        Assert.NotEqual(first.Rows[0].Key,WeeklyExchanges.ForWeek(anchor.AddDays(7)).Rows[0].Key);
    }

    [Theory]
    [InlineData("CT_LAB", "深层科研", "LabConquest", "SolNode722", "DeimosHub_HUB")]
    [InlineData("CT_HEX", "时光科研", "HexConquest", "SolNode860", "1999Hub_HUB")]
    public void ArchimedeaRequiresSuccessfulRewardsAndMatchesTheReportedModeStageAndWeek(
        string mode, string title, string script, string hubMission, string hub)
    {
        var now = DateTimeOffset.UtcNow;
        var activation = now.AddDays(-1).ToUnixTimeMilliseconds();
        var expiry = now.AddDays(6).ToUnixTimeMilliseconds();
        string Stamp(long milliseconds) => $$$"""{"$date":{"$numberLong":"{{{milliseconds}}}"}}""";
        string Conquest(long starts) => $$"""
            {"Type":"{{mode}}","Activation":{{Stamp(starts)}},"Expiry":{{Stamp(expiry)}},
             "Missions":[{"missionType":"MT_EXTERMINATION"},{"missionType":"MT_ARTIFACT"},{"missionType":"MT_ALCHEMY"}]}
            """;
        using var world = new WorldStateService(AppSettings.CreateDefault());
        world.ParseOfficialWorldState($$"""{"Conquests":[{{Conquest(activation)}}]}""");
        var rows = world.Weekly.Single(s => s.Name == title).Rows;
        Assert.Equal(new int?[] { 0, 1, 2 }, rows.Select(row => row.ConquestStage));

        var journal = new MissionRunJournal();
        void Read(string line) => journal.Observe(line, "Tenno", true);
        void Load(int time, long starts) => Read($$"""
            {{time}} Sys [Info]: Client loaded {"hubMission":"{{hubMission}}_{{script}}","name":"{{hub}}","conquestData":{{JsonSerializer.Serialize(Conquest(starts))}} } with MissionInfo:
            """);
        void Rewards(int time, bool success) => Read($"{time} Script [Info]: EndOfMatch.lua: GiveMissionRewards. success={success.ToString().ToLowerInvariant()}");
        void Stage(int time, int stage) => Read($"{time} Script [Info]: {script}.lua: Set Conquest CurrentMissionCount: {stage}");
        bool Done(TaskLine row) => journal.Status(row, "Tenno").Done;

        Read($"0.1 Sys [Diag]: Current time: test [UTC: {now.AddMinutes(-5).ToString("ddd MMM d HH:mm:ss yyyy", CultureInfo.InvariantCulture)}]");
        Load(1, activation);
        Stage(2, 0);
        Rewards(3, false);
        Stage(4, 0);
        Assert.All(rows, row => Assert.False(Done(row)));

        Load(10, activation - (long)TimeSpan.FromDays(7).TotalMilliseconds);
        Rewards(11, true);
        Stage(12, 0);
        Assert.All(rows, row => Assert.False(Done(row)));

        Load(20, activation);
        Rewards(21, true);
        string otherScript = script == "HexConquest" ? "LabConquest" : "HexConquest";
        Read($"21.5 Script [Info]: {otherScript}.lua: Set Conquest CurrentMissionCount: 1");
        Assert.All(rows, row => Assert.False(Done(row)));
        Stage(22, 1);
        Stage(23, 2);
        Assert.Equal(new[] { false, true, false }, rows.Select(Done));
        Assert.False(journal.Status(rows[1], "Other").Done);
        var home = MainWindow.BuildHomeSections(world, AppSettings.CreateDefault(), now.UtcDateTime, Done);
        var card = Assert.Single(home.SelectMany(section => section.Rows), task => task.Mode == mode);
        Assert.Empty(card.Detail);
        Assert.Equal(new[] { false, true, false }, card.Stages.Select(Done));

        Load(30, activation);
        Rewards(31, true);
        Stage(32, 0);
        Load(40, activation);
        Rewards(41, true);
        Stage(42, 2);
        Assert.All(rows, row => Assert.True(Done(row)));
        home = MainWindow.BuildHomeSections(world, AppSettings.CreateDefault(), now.UtcDateTime, Done);
        Assert.All(Assert.Single(home.SelectMany(section => section.Rows), task => task.Mode == mode).Stages, stage => Assert.True(Done(stage)));
    }

    [Fact]
    public void IcebindResetsMondayAtEightInUtcPlusEight()
    {
        var reset = new DateTimeOffset(2026, 12, 7, 8, 0, 0, TimeSpan.FromHours(8)).UtcDateTime;
        var screenshot = new DateTimeOffset(2026, 12, 6, 2, 56, 41, TimeSpan.FromHours(8)).UtcDateTime;
        var endingWeek = Assert.Single(WorldStateService.IcebindWeek(screenshot).Rows);
        Assert.Equal(new TimeSpan(1, 5, 3, 19), endingWeek.End - screenshot);
        Assert.Equal(reset.AddDays(-7), endingWeek.Start);
        Assert.Equal(reset, endingWeek.End);
        Assert.Equal(endingWeek.Key, Assert.Single(WorldStateService.IcebindWeek(reset.AddSeconds(-1)).Rows).Key);
        var newWeek = Assert.Single(WorldStateService.IcebindWeek(reset).Rows);
        Assert.Equal(reset, newWeek.Start);
        Assert.Equal(reset.AddDays(7), newWeek.End);
        Assert.NotEqual(endingWeek.Key, newWeek.Key);
    }

    [Fact]
    public void IcebindCountsOnlyFinishedRunsInCurrentUtcWeek()
    {
        var journal = new MissionRunJournal();
        var now = DateTime.UtcNow;
        var row = Assert.Single(WorldStateService.IcebindWeek(now).Rows);
        Assert.Equal(DayOfWeek.Monday, row.Start.DayOfWeek);
        Assert.Equal(TimeSpan.FromDays(7), row.End-row.Start);
        string Header(DateTime start) => "0.1 Sys [Diag]: Current time: test [UTC: " +
            start.ToString("ddd MMM d HH:mm:ss yyyy", CultureInfo.InvariantCulture)+"]";
        void Observe(string line) => journal.Observe(line, "Tenno", true);
        void Start(int seconds, string tag)
        {
            Observe($$"""{{seconds}} Script [Info]: Host loading {"name":"SolNode181_{{tag}}"} with MissionInfo:""");
        }
        void Finish(int seconds, string ok) => Observe($"{seconds} Script [Info]: EndOfMatch.lua: GiveMissionRewards. success={ok}");
        void Extract(int seconds) => Observe($"{seconds} Script [Info]: ExtractionTimer.lua: Valid ExtractionTrigger for KuvaPath with tag TreasureRoomExtractionTrigger");

        Observe(Header(row.Start.AddMinutes(-5)));
        Start(1,"SixStack"); Extract(2); Finish(3,"true");
        Observe(Header(row.Start));
        Observe("1 Script [Info]: SixStackSetup.lua: Cryobell lobby opened");
        Start(5,"Normal"); Finish(6,"true");
        Start(10,"SixStack"); Finish(11,"false");
        Assert.False(journal.Status(row,"Tenno").Done);
        Start(20,"SixStack"); Extract(21); Finish(22,"true"); Finish(23,"true");
        Observe(Header(row.End.AddMinutes(-1)));
        Start(30,"SixStack"); Extract(31); Finish(32,"true");
        Assert.Equal("本周已刷 2 次", journal.Status(row,"Tenno").Text);
        Assert.False(journal.Status(row, "Tenno").Done);
        Start(40, "SixStack"); Extract(41); Finish(42, "true");
        Assert.Equal("本周已刷 3 次", journal.Status(row, "Tenno").Text);
        Assert.True(journal.Status(row, "Tenno").Done);
        Assert.Equal("本周已刷 0 次", journal.Status(row,"Other").Text);
        var next = Assert.Single(WorldStateService.IcebindWeek(row.End).Rows);
        Assert.Equal("本周已刷 0 次", journal.Status(next,"Tenno").Text);
    }

    [Fact]
    public void IcebindSquadMemberRequiresTheTreasureRoomExtractionBeforeCountingSuccess()
    {
        var journal = new MissionRunJournal();
        var week = WorldStateService.IcebindWeek(DateTime.UtcNow).Rows[0];
        void Read(string line, bool replay = false) => journal.Observe(line, "Tenno", replay);
        string Status() => journal.Status(week, "Tenno").Text;
        const string client = "Sys [Info]: Client loaded  with MissionInfo:";
        const string room = "Sys [Info]: ClientImpl::StreamRegion: /Lotus/Levels/Zariman/IntMelicaLabTreasureRoom.level, layer=255";
        const string ready = "Script [Info]: ExtractionTimer.lua: Valid ExtractionTrigger for KuvaPath with tag TreasureRoomExtractionTrigger";
        const string success = "Script [Info]: EndOfMatch.lua: EndOfMatch.lua: GiveMissionRewards. success=true";
        const string failure = "Script [Info]: EndOfMatch.lua: EndOfMatch.lua: GiveMissionRewards. success=false";
        const string hub = "Sys [Info]: OnSquadMissionLoad /Lotus/Levels/IceBlade/TWWMountainPeakHub/GA.lp, from lobby=0";
        string epoch = $"0.093 Sys [Diag]: Current time: test [UTC: {week.Start.ToString("ddd MMM d HH:mm:ss yyyy", CultureInfo.InvariantCulture)}]";
        string[] failed = [$"1382.267 {client}", $"1383.437 {room}", $"1667.992 {success}", $"2030.142 {failure}", $"2041.157 {hub}"];
        string[] completed = [$"2261.058 {room}", $"2261.059 {client}", $"2876.773 {ready}", $"2891.947 {success}", $"2903.211 {hub}"];

        Read(epoch);
        Read(failed[0]);
        Assert.Equal("本周已刷 0 次", Status());
        Read(failed[1]);
        Assert.Equal("进行中 · 本周已刷 0 次", Status());
        Read(failed[2]);
        Assert.Equal("进行中 · 本周已刷 0 次", Status());
        Read(failed[3]);
        Read(failed[4]);
        Assert.Equal("本周已刷 0 次", Status());

        Read(completed[0]);
        Read(completed[1]);
        Assert.Equal("进行中 · 本周已刷 0 次", Status());
        Read(completed[2]);
        Read(completed[3]);
        Read(completed[4]);
        Assert.Equal("本周已刷 1 次", Status());

        Read($"3000.000 {room}");
        Read($"3040.000 {client}");
        Read($"3041.000 {success}");
        Assert.Equal("本周已刷 1 次", Status());
        Read($"3080.000 {client}");
        Read($"3081.000 {room}");
        Assert.Equal("进行中 · 本周已刷 1 次", Status());
        Read($"3090.000 {hub}");
        Assert.Equal("本周已刷 1 次", Status());

        foreach (var line in new[] { epoch }.Concat(failed).Concat(completed)) Read(line, replay: true);
        Assert.Equal("本周已刷 1 次", Status());
    }

    [Theory]
    [InlineData("SORTIE_BOSS_AMAR", ArchonShard.Crimson)]
    [InlineData("SORTIE_BOSS_BOREAL", ArchonShard.Azure)]
    [InlineData("SORTIE_BOSS_NIRA", ArchonShard.Amber)]
    [InlineData("UNKNOWN_BOSS", null)]
    public void HuntBossChoosesShardAndStageCardsKeepOnlyMissionInformation(string boss, ArchonShard? shard)
    {
        using var world = new WorldStateService(AppSettings.CreateDefault());
        long expiry = DateTimeOffset.UtcNow.AddHours(12).ToUnixTimeMilliseconds();
        world.ParseOfficialWorldState($$"""
            {
              "LiteSorties": [{"Boss":"{{boss}}","Expiry":{"$date":{"$numberLong":"{{expiry}}"} },
                  "Missions":[{"missionType":"MT_EXTERMINATION","node":"SolNode45"}]}],
              "Sorties": [{"Boss":"SORTIE_BOSS_RUK","Expiry":{"$date":{"$numberLong":"{{expiry}}"} },
                  "Variants":[{"missionType":"MT_SURVIVAL","node":"SolNode213","modifierType":"SORTIE_MODIFIER_BOW_ONLY"}]}]
            }
            """);
        var hunt = world.Weekly.Single(section => section.Name == "每周执刑官猎杀");
        Assert.Equal(shard, hunt.Shard);
        Assert.Empty(Assert.Single(hunt.Rows).Detail);
        var sortie = Assert.Single(world.Recommended.Single(section => section.Name == "每日突击").Rows);
        Assert.Empty(sortie.Detail);
        Assert.Equal("仅限弓箭", sortie.Condition);
    }

    [Fact]
    public void ArbitrationNeverRequiresConfirmation()
    {
        var journal=new MissionRunJournal();
        var task=new TaskLine("仲裁",Mode:"arbitration",Start:DateTime.UtcNow.AddMinutes(-10),
            End:DateTime.UtcNow.AddMinutes(50),Key:"arb/1");
        journal.Toggle(task,"Tenno");
        Assert.Equal(("",false,false),journal.Status(task,"Tenno"));
    }

    [Theory]
    [InlineData("火星","防御","FC_GRINEER","A+")]
    [InlineData("火星","防御","FC_CORPUS","")]
    [InlineData("火卫二","镜像防御","FC_MITW","S")]
    [InlineData("金星","防御","FC_INFESTATION","A+")]
    [InlineData("金星","防御","FC_CORPUS","A")]
    [InlineData("赛德娜","中断","FC_GRINEER","S")]
    public void ArbitrationUsesMapMissionAndFaction(string map,string mission,string faction,string tier) =>
        Assert.Equal(tier, WorldStateService.ArbitrationGrade(map,mission,faction).Tier);

    [Theory]
    [InlineData("/Lotus/Types/Recipes/Components/FormaBlueprint","Forma")]
    [InlineData("/Lotus/Types/Recipes/Weapons/WeaponParts/DeraVandalStock","武器部件")]
    [InlineData("/Lotus/Types/Items/Research/EnergyComponent","电磁力场装置")]
    public void RewardWatchUsesInternalItemIdentity(string path,string category) =>
        Assert.Equal(category,WorldStateService.RewardCategory(path));

    [Fact]
    public void UnifiedDispositionSeparatesRollGradeFromMaximumMagnitude()
    {
        var analyzer = new RivenAnalyzerService();
        var report = analyzer.AnalyzeRivenLines(["信条 · 典客","+174.4% 暴击几率","+108.6% 毒气伤害","+100.8% 毒素伤害","-50.5% 变焦"])!;
        Assert.Equal(1.2, report.Weapon.Disposition);
        Assert.Equal(8, report.DetectedRank);
        var crit = report.Stats[0];
        Assert.InRange(crit.UpperLimitPercent,93.9,94.1);
        Assert.InRange(crit.QualityPercent,66,68);
        Assert.InRange(report.Stats[3].QualityPercent,80,85);
        Assert.DoesNotContain(report.Stats,s=>s.Grade=="待核");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SortieMatchesItsLoggedNodeAndBatchForHostsAndClients(bool client)
    {
        var now = DateTime.UtcNow;
        var row = new TaskLine("救援", Node: "SolNode212", Mode: "sortie", Id: "batch",
            Start: now.AddHours(-1), End: now.AddHours(1));
        var journal = new MissionRunJournal();
        void Read(string line) => journal.Observe(line, "Tenno", true);
        Read($"0.1 Sys [Diag]: Current time: test [UTC: {now.AddMinutes(-5).ToString("ddd MMM d HH:mm:ss yyyy", CultureInfo.InvariantCulture)}]");
        string source = client ? "Sys [Info]: Client loaded" : "Script [Info]: ThemedSquadOverlay.lua: Host loading";
        Read($$"""10 {{source}} {"name":"SolNode212_Sortie"} with MissionInfo:""");
        if (client)
        {
            Read("""    "factions" : [ ],""");
            Read("""    "sortieId" : "SolNode212_batch",""");
        }
        else
        {
            Read("    sortieId=SolNode212_batch");
        }

        Read("19 Script [Info]: EndOfMatch.lua: GiveMissionRewards. success=true");
        Assert.True(journal.Status(row, "Tenno").Done);
        Assert.False(journal.Status(row with { Id = "another-batch" }, "Tenno").Done);
        Assert.False(journal.Status(row with { Node = "SolNode97" }, "Tenno").Done);
    }

    [Fact]
    public void CalendarPreservesChoicesAndOrderAndTraderMovesFromArrivalToDeparture()
    {
        using var ws = new WorldStateService(AppSettings.CreateDefault());
        var now=DateTime.UtcNow;
        object Stamp(DateTime time) => new Dictionary<string,object> {
            ["$date"] = new Dictionary<string,string>{["$numberLong"]=new DateTimeOffset(time).ToUnixTimeMilliseconds().ToString()} };
        var feed = new {
            VoidTraders=new[]{new{Character="Baro'Ki Teel",Node="MercuryHUB",Activation=Stamp(now.AddHours(1)),Expiry=Stamp(now.AddDays(1))}},
            KnownCalendarSeasons=new[]{new{Activation=Stamp(now.AddDays(-1)),Expiry=Stamp(now.AddDays(1)),Days=new object[]{
                new{day=4,events=new[]{new{type="CET_REWARD",reward="Forma"},new{type="CET_REWARD",reward="Arcane"}}},
                new{day=2,events=new[]{new{type="CET_CHALLENGE",challenge="A"}}},
                new{day=3,events=new[]{new{type="CET_UPGRADE",upgrade="Skip"}}}}}}};
        ws.ParseOfficialWorldState(JsonSerializer.Serialize(feed));
        Assert.Contains("距抵达",ws.Trader!.Countdown(now));
        Assert.Contains("距离开",ws.Trader.Countdown(now.AddHours(2)));
        Assert.Equal("已离开",ws.Trader.Countdown(now.AddDays(2)));
        var cal=ws.Weekly.Single(s=>s.Name=="1999 日历").Rows;
        Assert.Equal(new[]{"任务","奖励 · 2 选 1"},cal.Select(x=>x.Title));
        Assert.Contains("Forma",cal[1].Rewards);
        Assert.Contains("Arcane",cal[1].Rewards);
        Assert.Equal(cal[0].Key, cal[1].CalendarTaskKey);
        Assert.Equal(new[] { "A" }, cal[1].CalendarChallenges);
    }

    [Fact]
    public void CalendarQuickExitRequiresACompletedChallengeAndMatchingUpload()
    {
        const string path = "/Lotus/Types/Challenges/Calendar1999/CalendarDestroyPropsEasy";
        var now = DateTime.UtcNow;
        var task = new TaskLine("任务", Mode: "calendar", Start: now.AddHours(-1), End: now.AddDays(1), Key: "task")
            { CalendarChallenges = [path] };
        var journal = new MissionRunJournal();
        void Read(string line) => journal.Observe(line, "Tenno", false);
        void Complete() => Read($"10 Sys [Info]: LotusProfileData::NotifyWorldStateChallengeCompleted for calendar challenge {path}");
        void Exit() => Read("11 Script [Info]: TopMenu.lua: Abort: host/no session");
        void Upload(int count) => Read($"12 Sys [Info]: UnlockChallengeProgressUploadPostInventoryUpdate: pending = 2 calendarCompletions = {count} seasonCompletions = 0");
        Read($"0.1 Sys [Diag]: Current time: test [UTC: {now.AddMinutes(-5).ToString("ddd MMM d HH:mm:ss yyyy", CultureInfo.InvariantCulture)}]");
        Complete();
        Exit();
        Upload(0);
        Assert.False(journal.Status(task, "Tenno").Done);
        Complete();
        Read("11 Script [Info]: Dialog.lua: Dialog::CreateOkCancel(description=/Lotus/Language/Menu/AbortMissionConfirm");
        Upload(1);
        Assert.False(journal.Status(task, "Tenno").Done);
        Complete();
        Exit();
        Assert.False(journal.Status(task, "Tenno").Done);
        Upload(1);
        Assert.True(journal.Status(task, "Tenno").Done);
        Assert.True(journal.Status(task with { Key = "reward", CalendarTaskKey = task.Key }, "Tenno").Done);
    }

    [Fact]
    public void CalendarMarksThePairedRewardAfterASettledChallengeAndKeepsSeasonsSeparate()
    {
        const string challenge = "/Lotus/Types/Challenges/Calendar1999/CalendarDestroyPropsEasy";
        var now = DateTime.UtcNow;
        var start = now.AddMinutes(-10);
        var end = now.AddDays(6);
        var task = new TaskLine("任务", Mode: "calendar", Start: start, End: end, Key: "task")
            { CalendarChallenges = [challenge] };
        var reward = task with { Key = "reward", CalendarTaskKey = task.Key };
        var other = task with { Key = "other", CalendarChallenges = [challenge + "Other"] };
        var journal = new MissionRunJournal();
        void Read(string line) => journal.Observe(line, "Tenno", true);
        void Complete(int secs) => Read($"{secs} Sys [Info]: LotusProfileData::NotifyWorldStateChallengeCompleted for calendar challenge {challenge}");
        void Settle(int secs, bool success) => Read($"{secs} Script [Info]: EndOfMatch.lua: GiveMissionRewards. success={success.ToString().ToLowerInvariant()}");
        void Upload(int secs, int count) => Read($"{secs} Sys [Info]: UnlockChallengeProgressUploadPostInventoryUpdate: pending = 4 calendarCompletions = {count} seasonCompletions = 0 evolutions = 0");

        Read($"0.1 Sys [Diag]: Current time: test [UTC: {now.AddMinutes(-5).ToString("ddd MMM d HH:mm:ss yyyy", CultureInfo.InvariantCulture)}]");
        Complete(1);
        Upload(2, 1);
        Assert.False(journal.Status(task, "Tenno").Done);
        Complete(3);
        Settle(4, false);
        Upload(5, 1);
        Assert.False(journal.Status(reward, "Tenno").Done);
        Complete(6);
        Settle(7, true);
        Upload(8, 0);
        Assert.False(journal.Status(task, "Tenno").Done);
        Complete(9);
        Settle(10, true);
        Assert.False(journal.Status(task, "Tenno").Done);
        Upload(11, 1);

        Assert.True(journal.Status(task, "Tenno").Done);
        Assert.True(journal.Status(reward, "Tenno").Done);
        Assert.False(journal.Status(other, "Tenno").Done);
        Assert.False(journal.Status(task, "SomeoneElse").Done);
        Assert.False(journal.Status(task with { Start = end, End = end.AddDays(7) }, "Tenno").Done);
    }

    [Fact]
    public void InvasionTypesRequireACurrentFeedAndMatchingAlly()
    {
        using var ws = new WorldStateService(AppSettings.CreateDefault());
        const string official = """
        {"Invasions":[{"_id":{"$oid":"id"},"Node":"SolNode181","Faction":"FC_CORPUS","DefenderFaction":"FC_GRINEER",
            "AttackerReward":{"credits":100},"DefenderReward":{"credits":100},"Completed":false}]}
        """;
        var now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        string Feed(long expiry) => JsonSerializer.Serialize(new { activation=now-60, expiry,
            invasions=new[]{new {id="id", node="SolNode181",ally="FC_GRINEER",missions=new[]{"Capture","Defense"}}}});
        ws.ParseOfficialWorldState(official,null,Feed(now+60));
        var inv = Assert.Single(ws.Recommended.Single(s => s.Name == "入侵").Rows);
        Assert.True(inv.Priority);
        Assert.Contains("待更新", Assert.Single(inv.InvasionChoices, c => c.Side == "FC_CORPUS").Title);
        Assert.True(Assert.Single(inv.InvasionChoices, c => c.Side == "FC_GRINEER").Priority);
        ws.ParseOfficialWorldState(official,null,Feed(now-1));
        Assert.All(ws.Recommended.Single(s=>s.Name=="入侵").Rows,x=>Assert.False(x.Priority));
    }

    [Fact]
    public void InvasionChoicesShareOneTaskNoticeAndProgress()
    {
        var settings = AppSettings.CreateDefault();
        using var world = new WorldStateService(settings);
        world.ParseOfficialWorldState("""
        {"Invasions":[{"_id":{"$oid":"choice"},"Node":"SolNode131","Faction":"FC_CORPUS","DefenderFaction":"FC_GRINEER",
          "AttackerReward":{"countedItems":[{"ItemType":"/Lotus/Types/Recipes/Components/UtilityUnlockerBlueprint","ItemCount":1}]},
          "DefenderReward":{"countedItems":[{"ItemType":"/Lotus/Types/Recipes/Components/FormaBlueprint","ItemCount":1}]}}]}
        """);
        var task = Assert.Single(world.Recommended.Single(s => s.Name == "入侵").Rows);
        Assert.Contains("二选一", task.Title);
        Assert.Contains("支援科普斯：战甲特殊功能槽连接器 蓝图", task.Rewards[0]);
        Assert.Contains("支援克隆尼：Forma 蓝图", task.Rewards[1]);
        foreach (string kind in new[] { "Forma", "特殊功能槽连接器" })
        {
            settings.InvasionRewards = [kind];
            Assert.True(task.NoticeDue(settings, DateTime.UtcNow));
            Assert.Single(MainWindow.BuildWorldSidebar(world, settings, DateTime.UtcNow).Groups.Single(g => g.Title == "关注的入侵").Rows);
        }
        settings.InvasionRewards = ["武器部件"];
        Assert.False(task.NoticeDue(settings, DateTime.UtcNow));
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(dir.FullName, "journal.json");
            var runs = Enumerable.Range(1, 3).Select(i => new LoggedRun("Tenno", DateTime.UtcNow.AddMinutes(-i),
                DateTime.UtcNow, task.Node, "invasion", task.Id, "FC_GRINEER")).ToList();
            File.WriteAllText(path, JsonSerializer.Serialize(new { Runs = runs, Marks = Array.Empty<TaskMark>() }));
            var journal = new MissionRunJournal(path);
            Assert.True(journal.Status(task, "Tenno").Done);
            runs.Add(runs[0] with { Started = DateTime.UtcNow, Side = "FC_CORPUS" });
            File.WriteAllText(path, JsonSerializer.Serialize(new { Runs = runs, Marks = Array.Empty<TaskMark>() }));
            journal = new MissionRunJournal(path);
            Assert.Contains("克隆尼 2/3", journal.Status(task, "Tenno", out int progress).Text);
            Assert.Equal(-2, progress);
            settings.InvasionRewards.Clear();
            var group = MainWindow.BuildWorldSidebar(world, settings, DateTime.UtcNow, journal, "Tenno")
                .Groups.Single(g => g.Title == "关注的入侵");
            var card = Assert.IsType<InvasionCard>(Assert.Single(group.Rows));
            Assert.Equal("2/3", card.Progress);
            Assert.False(card.Choices[0].Selected);
            Assert.True(card.Choices[1].Selected);
            journal.Toggle(task.InvasionChoices[0], "Tenno");
            Assert.True(journal.Status(task, "Tenno").Manual);
            journal.Toggle(task, "Tenno");
            Assert.False(journal.Status(task, "Tenno").Done);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void InvasionProgressRequiresItsIdSideAndSuccessAndSurvivesReplay()
    {
        var dir=Directory.CreateTempSubdirectory();
        try
        {
            var path=Path.Combine(dir.FullName,"progress.json");
            var journal=new MissionRunJournal(path);
            var start=DateTime.UtcNow.AddHours(-1);
            string header="0.1 Sys [Diag]: Current time: test [UTC: "+start.ToString("ddd MMM d HH:mm:ss yyyy",CultureInfo.InvariantCulture)+"]";
            var row=new TaskLine("入侵",Node:"SolNode181",Mode:"invasion",Id:"abc",Side:"FC_CORPUS",Start:start.AddHours(-1),End:start.AddHours(4),Key:"abc-a");
            void Load(int seconds)
            {
                journal.Observe(seconds+" Script [Info]: ThemedSquadOverlay.lua: Host loading {\"name\":\"SolNode181_InvasionAttacker\"} with MissionInfo:", "Tenno",true);
                journal.Observe("    invasionId=abc","Tenno",true);
                journal.Observe("    invasionAllyFaction=FC_CORPUS","Tenno",true);
            }
            for(int replay=0; replay<2; replay++)
            {
                journal.Observe(header,"Tenno",true);Load(10);
                journal.Observe("12 Script [Info]: EndOfMatch.lua: GiveMissionRewards. success=false","Tenno",true);
                Load(20); Assert.Contains("进行中",journal.Status(row,"Tenno").Text);
                journal.Observe("22 Script [Info]: EndOfMatch.lua: GiveMissionRewards. success=true","Tenno",true);
                journal.Observe("23 Script [Info]: EndOfMatch.lua: GiveMissionRewards. success=true","Tenno",true);
            }
            var reopened=new MissionRunJournal(path);
            Assert.Equal("日志 1/3",reopened.Status(row,"Tenno").Text);
            Assert.Equal("日志 0/3",reopened.Status(row with {Id="other"},"Tenno").Text);
            Assert.Equal("日志 0/3",reopened.Status(row,"another").Text);
            reopened.Toggle(row,"Tenno");
            Assert.True(new MissionRunJournal(path).Status(row,"Tenno").Manual);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void InvasionReplayRepairsPreviouslySavedClientRunsAndShowsActualMissionType()
    {
        var path = Path.GetTempFileName();
        try
        {
            const string player = "Tenno";
            var start = DateTime.UtcNow.AddMinutes(-10);
            var epoch = start.ToString("ddd MMM d HH:mm:ss yyyy", CultureInfo.InvariantCulture);
            var row = new TaskLine("赛德娜 · Adaro · 破坏（预测）", Node: "SolNode181", Mode: "invasion", Id: "abc",
                Side: "FC_CORPUS", Start: start.AddHours(-1), End: start.AddHours(1)) { InvasionLocation = "赛德娜 · Adaro" };

            void Replay(MissionRunJournal journal, bool includeClientFields)
            {
                void Read(string line) => journal.Observe(line, player, true);
                Read($"0.1 Sys [Diag]: Current time: test [UTC: {epoch}]");
                Read("10 Script [Info]: ThemedSquadOverlay.lua: Host loading {\"name\":\"SolNode181_InvasionAttacker\"} with MissionInfo:");
                Read("    missionType=MT_TERRITORY");
                Read("    invasionId=abc");
                Read("    invasionAllyFaction=FC_CORPUS");
                Read("20 Script [Info]: EndOfMatch.lua: GiveMissionRewards. success=true");
                foreach (int t in new[] { 30, 50 })
                {
                    Read($$"""{{t}} Sys [Info]: Client loaded {"name":"SolNode181_InvasionAttacker"} with MissionInfo:""");
                    if (includeClientFields)
                    {
                        Read("{");
                        Read("    \"missionType\" : \"MT_TERRITORY\",");
                        Read("    \"transmissions\" : [");
                        Read("        {");
                        Read("        }");
                        Read("    ],");
                        Read("    \"invasionId\" : \"abc\",");
                        Read("    \"invasionAllyFaction\" : \"FC_CORPUS\"");
                        Read("}");
                        Assert.Equal("MT_TERRITORY", journal.LoggedInvasionType(row, player));
                    }
                    Read($"{t + 10} Script [Info]: EndOfMatch.lua: GiveMissionRewards. success=true");
                }
            }

            var legacy = new MissionRunJournal(path);
            Replay(legacy, includeClientFields: false);
            Assert.Equal("日志 1/3", legacy.Status(row, player).Text);

            var repaired = new MissionRunJournal(path);
            Replay(repaired, includeClientFields: true);
            Replay(repaired, includeClientFields: true);
            var restored = new MissionRunJournal(path);
            Assert.Equal(("日志 3/3", false, true), restored.Status(row, player));
            using var world = new WorldStateService(AppSettings.CreateDefault());
            Assert.Contains("拦截（实战）", world.ShowTaskTitle(row, restored, player));
            Assert.Equal(row.Title, world.ShowTaskTitle(row with { Side = "FC_GRINEER" }, restored, player));
            Assert.Equal(row.Title, world.ShowTaskTitle(row with { Id = "other" }, restored, player));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void InfestedInvasionWithoutAllyFactionCountsRunsRepairsHistoryAndSyncsWorldSidebar()
    {
        var path = Path.GetTempFileName();
        try
        {
            const string player = "Test-Tenno";
            var now = DateTime.UtcNow;
            var start = now.AddHours(-3);
            var end = now.AddHours(12);
            var settings = AppSettings.CreateDefault();
            settings.InvasionRewards = ["突变原聚合物"];
            using var world = new WorldStateService(settings);

            object Stamp(DateTime time) => new Dictionary<string, object>
            {
                ["$date"] = new Dictionary<string, string> { ["$numberLong"] = new DateTimeOffset(time).ToUnixTimeMilliseconds().ToString() }
            };
            var official = JsonSerializer.Serialize(new
            {
                Invasions = new[]
                {
                    new
                    {
                        _id = new Dictionary<string, string> { ["$oid"] = "6b169c3f875f2ca98c91eecf" },
                        Node = "SolNode113",
                        Faction = "FC_INFESTATION",
                        DefenderFaction = "FC_GRINEER",
                        Activation = Stamp(start),
                        Expiry = Stamp(end),
                        AttackerReward = new { },
                        DefenderReward = new
                        {
                            countedItems = new[] { new { ItemType = "/Lotus/Types/Items/Research/BioComponent", ItemCount = 1 } }
                        },
                        Completed = false
                    }
                }
            });
            var oracle = JsonSerializer.Serialize(new
            {
                activation = new DateTimeOffset(start).ToUnixTimeSeconds(),
                expiry = new DateTimeOffset(end).ToUnixTimeSeconds(),
                invasions = new[]
                {
                    new { id = "6b169c3f875f2ca98c91eecf", node = "SolNode113", ally = "FC_GRINEER", missions = new[] { "MT_DEFENSE" } }
                }
            });
            world.ParseOfficialWorldState(official, null, oracle);
            var task = Assert.Single(world.Recommended.Single(s => s.Name == "入侵").Rows);
            Assert.Equal("Defender", task.InvasionRole);
            Assert.True(task.IsSingleSidedInvasion);

            // Legacy saved run where Side and InvasionRole were both empty should still match single-sided Infested invasion.
            var legacyHistory = JsonSerializer.Serialize(new
            {
                Runs = new[]
                {
                    new LoggedRun(player, now.AddMinutes(-24), now.AddMinutes(-18), "SolNode113", "invasion", "6b169c3f875f2ca98c91eecf", "")
                    {
                        MissionType = "MT_MOBILE_DEFENSE"
                    }
                },
                Marks = Array.Empty<TaskMark>()
            });
            File.WriteAllText(path, legacyHistory);

            var journal = new MissionRunJournal(path);
            Assert.Equal(("日志 1/3", false, false), journal.Status(task, player));
            Assert.Contains("移动防御（实战）", world.ShowTaskTitle(task, journal, player));

            var sidebarInProgress = MainWindow.BuildWorldSidebar(world, settings, now, journal, player);
            var watchedGroup = Assert.Single(sidebarInProgress.Groups, g => g.Title == "关注的入侵");
            var watchedRow = Assert.IsType<InvasionCard>(Assert.Single(watchedGroup.Rows));
            Assert.Equal(task.InvasionLocation, watchedRow.Title);
            Assert.Equal("移动防御（实战）", Assert.Single(watchedRow.Choices).Mission);
            Assert.Equal("1/3", watchedRow.Progress);

            // Replay all 3 runs from EE.log without invasionAllyFaction (1 host mobile defense + 2 host exterminations).
            var epoch = now.AddMinutes(-26).ToString("ddd MMM d HH:mm:ss yyyy", CultureInfo.InvariantCulture);
            void Read(string line) => journal.Observe(line, player, true);
            Read($"0.1 Sys [Diag]: Current time: test [UTC: {epoch}]");
            Read("120 Script [Info]: ThemedSquadOverlay.lua: Mission name: 战神区 (火星) - 入侵 (Grineer)");
            Read("120 Script [Info]: ThemedSquadOverlay.lua: Host loading {\"difficulty\":\"\",\"name\":\"SolNode113_InvasionDefender\",\"quest\":\"\"} with MissionInfo:");
            Read("info={");
            Read("    missionType=MT_MOBILE_DEFENSE");
            Read("    faction=FC_INFESTATION");
            Read("    location=SolNode113");
            Read("    invasionId=6b169c3f875f2ca98c91eecf");
            Read("}");
            Read("480 Script [Info]: EndOfMatch.lua: GiveMissionRewards. success=true");

            foreach (int t in new[] { 1080, 1260 })
            {
                Read($"{t} Script [Info]: ThemedSquadOverlay.lua: Host loading {{\"name\":\"SolNode113_InvasionDefender\"}} with MissionInfo:");
                Read("info={");
                Read("    missionType=MT_EXTERMINATION");
                Read("    faction=FC_INFESTATION");
                Read("    location=SolNode113");
                Read("    invasionId=6b169c3f875f2ca98c91eecf");
                Read("}");
                Read($"{t + 120} Script [Info]: EndOfMatch.lua: GiveMissionRewards. success=true");
            }

            var reopened = new MissionRunJournal(path);
            Assert.Equal(("日志 3/3", false, true), reopened.Status(task, player));
            Assert.Contains("歼灭（实战）", world.ShowTaskTitle(task, reopened, player));

            // Completed 3/3 invasions are automatically cleared from the right sidebar's watched invasions list.
            var sidebarDone = MainWindow.BuildWorldSidebar(world, settings, now, reopened, player);
            Assert.DoesNotContain(sidebarDone.Groups, g => g.Title == "关注的入侵");
        }
        finally { File.Delete(path); }
    }
}

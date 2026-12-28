using WfToolbox.App.Models;
using WfToolbox.App.Services;

namespace WfToolbox.App.Views;

internal sealed record WorldSidebarGroup(string Title, IReadOnlyList<object> Rows);
internal sealed record WorldSidebarRow(string Title, string Detail, TaskLine? Clock = null);

public partial class MainWindow
{
    private DateTime _worldSidebarRefreshAt = DateTime.MaxValue;

    private void RefreshWorldSidebar(DateTime now)
    {
        if (!SidePanelTimers.IsVisible) return;

        var (groups, refreshAt) = BuildWorldSidebar(_worldState, _settings, now, _logWatcher.TaskJournal, _logWatcher.PlayerName);
        WorldSidebarGroups.ItemsSource = groups;
        _worldSidebarRefreshAt = refreshAt;
    }

    internal static (List<WorldSidebarGroup> Groups, DateTime RefreshAt) BuildWorldSidebar(
        WorldStateService world, AppSettings settings, DateTime now, MissionRunJournal? journal = null, string player = "")
    {
        var groups = new List<WorldSidebarGroup>();
        var refreshAt = DateTime.MaxValue;

        void WatchBoundary(DateTime time)
        {
            if (time > now && time < refreshAt) refreshAt = time;
        }

        bool IsActive(TaskLine task) => task.Start <= now && now < task.End;

        WorldSidebarRow TaskRow(TaskLine task, string? statusSuffix = null)
        {
            WatchBoundary(task.End);
            var parts = world.ShowTaskRewards(task, journal, player).Prepend(task.Detail).Where(text => text.Length > 0);
            if (!string.IsNullOrEmpty(statusSuffix)) parts = parts.Append(statusSuffix);
            string detail = string.Join(" · ", parts);
            return new(world.ShowTaskTitle(task, journal, player), detail, task.End == DateTime.MaxValue ? null : task);
        }

        void AddGroup(string title, IReadOnlyList<object> rows)
        {
            if (rows.Count > 0) groups.Add(new(title, rows));
        }

        var alertsAndEvents = world.Weekly.Where(section => section.Name == WorldStateService.AlertsAndEventsSection)
            .SelectMany(section => section.Rows).Where(IsActive)
            .Where(task => task.Mode != "alert" || journal == null || player.Length == 0 || !journal.Status(task, player).Done)
            .Select(task => TaskRow(task)).ToArray();
        AddGroup(WorldStateService.AlertsAndEventsSection, alertsAndEvents);

        if (world.Trader is { } trader)
        {
            WatchBoundary(trader.Start);
            WatchBoundary(trader.End);
            if (trader.Start <= now && now < trader.End)
            {
                var visit = new TaskLine(trader.Relay, "正在访问", Mode: "trader", Start: trader.Start, End: trader.End);
                AddGroup("虚空商人", [TaskRow(visit)]);
            }
        }

        var invasions = world.Recommended.Where(section => section.Name == "入侵")
            .SelectMany(section => section.Rows)
            .Where(task => IsActive(task) && task.MatchesWatch(settings))
            .Select(task =>
            {
                if (journal == null || player.Length == 0) return (Done: false, Row: TaskRow(task));
                var status = journal.Status(task, player);
                return (status.Done, Row: TaskRow(task, status.Text));
            })
            .Where(entry => !entry.Done)
            .Select(entry => entry.Row)
            .ToArray();
        AddGroup("关注的入侵", invasions);

        if (WorldStateService.HasFissureWatchSelection(settings.FissureWatch))
        {
            var fissures = world.Fissures.Where(fissure => fissure.IsWatchedHighlight && fissure.ExpiryUtc > now).ToArray();
            foreach (var fissure in fissures) WatchBoundary(fissure.ExpiryUtc);
            AddGroup("关注的裂隙", fissures);
        }

        var bounties = world.Bounties.Where(job => job.ExpiryUtc > now &&
            WorldStateService.MatchesBountyWatch(job, settings.BountyWatch)).Select(job =>
        {
            WatchBoundary(job.ExpiryUtc);
            return new WorldSidebarRow(job.TitleZh, job.WatchDetail, new TaskLine(job.TitleZh, Mode: "bounty", End: job.ExpiryUtc));
        }).ToArray();
        AddGroup("关注的赏金", bounties);

        var arbitrations = world.UpcomingHighValueArbitrations(now).Where(task => task.MatchesWatch(settings)).Take(3).Select(task =>
        {
            WatchBoundary(task.Start);
            WatchBoundary(task.End);
            if (IsActive(task))
                return new WorldSidebarRow(task.Title, $"进行中 · {task.Tier}", task);

            return new WorldSidebarRow(task.Title, $"{task.Tier} · {task.Start.ToLocalTime():MM-dd HH:mm}–{task.End.ToLocalTime():HH:mm}");
        }).ToArray();
        AddGroup("高价值仲裁", arbitrations);

        return (groups, refreshAt);
    }
}

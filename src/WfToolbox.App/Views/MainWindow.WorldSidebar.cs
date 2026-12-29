using WfToolbox.App.Models;
using WfToolbox.App.Services;

namespace WfToolbox.App.Views;

internal sealed record WorldSidebarGroup(string Title, IReadOnlyList<object> Rows)
{
    public bool SeparateCards => Rows.FirstOrDefault() is InvasionCard or ArbitrationCard;
}
internal sealed record ArbitrationCard(TaskLine Task, bool Live)
{
    public TaskLine? Clock => Live ? Task : null;
    public string Period => $"{Task.Start.ToLocalTime():MM-dd HH:mm}–{Task.End.ToLocalTime():HH:mm}";
}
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

        WorldSidebarRow TaskRow(TaskLine task)
        {
            WatchBoundary(task.End);
            string detail = string.Join(" · ", task.Rewards.Prepend(task.Detail).Where(text => text.Length > 0));
            return new(world.ShowTaskTitle(task, journal, player), detail, task.End == DateTime.MaxValue ? null : task);
        }

        void AddGroup(string title, IReadOnlyList<object> rows)
        {
            if (rows.Count > 0) groups.Add(new(title, rows));
        }

        var alertsAndEvents = world.Weekly.Where(section => section.Name == WorldStateService.AlertsAndEventsSection)
            .SelectMany(section => section.Rows).Where(IsActive)
            .Where(task => task.Mode != "alert" || journal == null || player.Length == 0 || !journal.Status(task, player).Done)
            .Select(TaskRow).ToArray();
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

        var invasions = new List<InvasionCard>();
        foreach (var task in world.Recommended.Where(s => s.Name == "入侵").SelectMany(s => s.Rows))
        {
            if (!IsActive(task) || !task.MatchesWatch(settings)) continue;
            int progress = 0;
            string status = "";
            if (journal != null && player.Length > 0)
            {
                var state = journal.Status(task, player, out progress);
                if (state.Done) continue;
                status = state.Text;
            }
            WatchBoundary(task.End);
            invasions.Add(BuildInvasionCard(world, task, journal, player, progress, status));
        }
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
            return new ArbitrationCard(task, IsActive(task));
        }).ToArray();
        AddGroup("高价值仲裁", arbitrations);

        return (groups, refreshAt);
    }
}

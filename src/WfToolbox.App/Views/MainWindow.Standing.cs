using System.Windows;
using System.Windows.Controls;
using WfToolbox.App.Services;
using Button = System.Windows.Controls.Button;

namespace WfToolbox.App.Views;

public partial class MainWindow
{
    internal const string StandingSectionName = "关注的势力声望";
    private DateTime _standingResetAt = DateTime.UtcNow.Date.AddDays(1);

    private StandingRow[] StandingRows(DateTime now) =>
        StandingSnapshot.DisplayRows(_mastery.Standing, _inventory.Standing, now);

    private TaskSection? BuildStandingSection(DateTime now)
    {
        if (_settings.StandingWatches.Count == 0) return null;
        var tasks = StandingRows(now).Where(row => _settings.StandingWatches.Contains(row.Tag)).Select(row =>
        {
            var rank = row.Rank == "无等级" ? "" : $"等级 {row.Rank}　·　";
            var today = row.Today == "—" ? "" : $"\n今日可获取 {row.Today}";
            return new TaskLine(row.Name, $"{rank}{row.Balance}{today}", Mode: "standing");
        }).ToList();
        return tasks.Count == 0 ? null : new(StandingSectionName, tasks);
    }

    private void RefreshStandingViews()
    {
        if (Page7.IsVisible && StandingWatchTab.IsSelected) RefreshStandingSettings();
        InvalidateTaskPages();
    }

    private void RefreshStandingSettings()
    {
        StandingWatchRows.ItemsSource = StandingRows(DateTime.UtcNow).Select(row => new
        {
            row.Tag, row.Name, row.Rank, row.Today, row.Balance,
            IsWatched = _settings.StandingWatches.Contains(row.Tag)
        }).ToList();

        var updates = new List<string>();
        if (_mastery.Standing is { } profile) updates.Add($"档案 {profile.ReadUtc.ToLocalTime():MM-dd HH:mm}");
        if (_inventory.Standing is { } inventory) updates.Add($"库存 {inventory.ReadUtc.ToLocalTime():MM-dd HH:mm}");
        StandingSyncText.Text = updates.Count == 0 ? "等待账号档案或库存同步" : string.Join("　·　", updates);
    }

    private void ToggleStandingWatch_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag }) return;
        SaveWatch(_settings.StandingWatches, tag, !_settings.StandingWatches.Contains(tag));
        RefreshStandingViews();
    }

    private async void SyncStanding_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button) return;
        if (string.IsNullOrWhiteSpace(_mastery.AccountGid))
        {
            SettingsTabs.SelectedItem = MasterySettingsTab;
            GidInputBox.Focus();
            return;
        }

        button.IsEnabled = false;
        StandingSyncText.Text = "正在读取官网档案…";
        try
        {
            var (ok, _) = await _mastery.SyncFromOfficialApiAsync(_mastery.AccountGid);
            if (ok) RefreshStandingSettings();
            else StandingSyncText.Text = "官网档案同步失败，请稍后重试";
        }
        finally { button.IsEnabled = true; }
    }
}


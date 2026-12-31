using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using WfToolbox.App.Services;

namespace WfToolbox.App.Views;

public partial class MainWindow
{
    private bool _checkingUpdate;
    private DispatcherTimer? _updatePollTimer;
    private (string Manifest, UpdatePackage Package)? _pendingUpdate;

    private async Task<string> FetchUpdateManifestAsync()
    {
        if (string.IsNullOrWhiteSpace(_settings.AnonymousInstallId))
        {
            _settings.AnonymousInstallId = Guid.NewGuid().ToString("N");
            Models.AppPaths.SaveSettings(_settings);
        }
        return await UpdateDownloader.Default.ManifestAsync(_settings.AnonymousInstallId);
    }

    private async void CheckUpdate_Click(object sender, RoutedEventArgs e) => await CheckUpdate(manual: true, silentBadgeOnly: false);

    private async void VersionBadge_Click(object sender, RoutedEventArgs e)
    {
        if (_pendingUpdate is { } cached && !_checkingUpdate)
        {
            PromptAndInstallUpdate(cached.Manifest, cached.Package, manual: true);
            return;
        }
        await CheckUpdate(manual: true, silentBadgeOnly: false);
    }

    internal void ScheduleUpdateChecks(bool restarting)
    {
        ContentRendered += AfterRender;
        void AfterRender(object? sender, EventArgs e)
        {
            ContentRendered -= AfterRender;
            // 升级和回滚重启后同样上报当前版本，但不再自动弹出更新对话框。
            _ = Dispatcher.InvokeAsync(() => CheckUpdate(manual: false, silentBadgeOnly: restarting), DispatcherPriority.ApplicationIdle);

            if (_updatePollTimer != null) return;
            _updatePollTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(30) };
            _updatePollTimer.Tick += async (_, _) => await CheckUpdate(manual: false, silentBadgeOnly: true);
            _updatePollTimer.Start();
            Closed += (_, _) => _updatePollTimer?.Stop();
        }
    }

    private void HighlightVersionBadge(string newVersion)
    {
        if (VersionBadgeBorder == null || VersionBadgeText == null || VersionBadgeButton == null) return;
        VersionBadgeBorder.Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x36, 0xF7, 0xC9, 0x48));
        VersionBadgeBorder.BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0xCC, 0xF7, 0xC9, 0x48));
        VersionBadgeText.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "AccentGold");
        VersionBadgeText.Text = $"✨ v{newVersion} 可更新";
        VersionBadgeButton.ToolTip = $"发现新版本 v{newVersion}（当前 {Models.AppPaths.AppVersion}），点击查看更新内容并一键升级重启";

        var pulse = new DoubleAnimation
        {
            From = 1.0,
            To = 0.68,
            Duration = TimeSpan.FromMilliseconds(1100),
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever
        };
        VersionBadgeBorder.BeginAnimation(UIElement.OpacityProperty, pulse);
    }

    private async Task CheckUpdate(bool manual, bool silentBadgeOnly)
    {
        if (_checkingUpdate || !IsLoaded) return;
        _checkingUpdate = true;
        if (manual)
        {
            CheckUpdateButton.IsEnabled = false;
            CheckUpdateButton.Content = "检查中…";
        }
        try
        {
            var manifest = await FetchUpdateManifestAsync();
            var package = UpdatePackage.Read(manifest);
            if (Version.Parse(package.Version) <= UpdatePackage.Current)
            {
                if (manual) AppDialog.Show(this, $"已是最新版本 v{UpdatePackage.Current.ToString(3)}", "检查更新");
                return;
            }

            _pendingUpdate = (manifest, package);
            HighlightVersionBadge(package.Version);

            if (silentBadgeOnly) return;
            if (!IsLoaded || (!manual && (_settings.SkippedUpdate == package.Version || !IsVisible))) return;

            PromptAndInstallUpdate(manifest, package, manual, alreadyLocked: true);
        }
        catch (Exception ex)
        {
            if (manual && IsLoaded && AppDialog.Show(this,
                $"检查更新失败：\n{ex.Message}\n\n是否打开项目下载页？", "WfToolbox 更新",
                MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes)
            {
                try { Process.Start(new ProcessStartInfo(UpdateDownloader.Default.Home) { UseShellExecute = true }); }
                catch (Exception error) { AppDialog.Show(this, error.Message, "无法打开浏览器"); }
            }
        }
        finally
        {
            _checkingUpdate = false;
            CheckUpdateButton.IsEnabled = true;
            CheckUpdateButton.Content = "检查更新";
        }
    }

    private void PromptAndInstallUpdate(string manifest, UpdatePackage package, bool manual, bool alreadyLocked = false)
    {
        if (!alreadyLocked)
        {
            if (_checkingUpdate || !IsLoaded) return;
            _checkingUpdate = true;
            CheckUpdateButton.IsEnabled = false;
        }
        bool accepted = false;
        try
        {
            var standalone = File.Exists(Path.Combine(AppContext.BaseDirectory, "coreclr.dll"));
            var dialog = new UpdateWindow(package, standalone, manifest) { Owner = this };
            if (dialog.ShowDialog() != true)
            {
                if (dialog.Error is { } failure)
                {
                    accepted = true;
                    throw failure;
                }
                if (IsVisible && WindowState != WindowState.Minimized) Activate();
                if (dialog.Skip)
                {
                    _settings.SkippedUpdate = package.Version;
                    Models.AppPaths.SaveSettings(_settings);
                }
                return;
            }
            ((App)System.Windows.Application.Current).ExitApplication();
        }
        catch (Exception ex)
        {
            if (_pendingUpdate is { } p) HighlightVersionBadge(p.Package.Version);
            if ((manual || accepted) && IsLoaded && AppDialog.Show(this,
                $"更新未完成，当前版本仍可使用。\n{ex.Message}\n\n是否打开项目下载页？", "WfToolbox 更新",
                MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes)
            {
                try { Process.Start(new ProcessStartInfo(UpdateDownloader.Default.Home) { UseShellExecute = true }); }
                catch (Exception error) { AppDialog.Show(this, error.Message, "无法打开浏览器"); }
            }
        }
        finally
        {
            if (!alreadyLocked)
            {
                _checkingUpdate = false;
                CheckUpdateButton.IsEnabled = true;
                CheckUpdateButton.Content = "检查更新";
            }
        }
    }
}

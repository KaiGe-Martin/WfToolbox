using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using WfToolbox.App.Services;

namespace WfToolbox.App.Views;

public partial class MainWindow
{
    private const string UpdateProxyBase = "https://wftoolbox-update.martin-portfolio-private-deployment.workers.dev/update.json";
    private static readonly HttpClient UpdateHttp = new() { Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = 65536 };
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
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            var ver = UpdatePackage.Current.ToString(3);
            var proxyUrl = $"{UpdateProxyBase}?v={Uri.EscapeDataString(ver)}&id={Uri.EscapeDataString(_settings.AnonymousInstallId)}";
            var proxyManifest = await UpdateHttp.GetStringAsync(proxyUrl, cts.Token);
            _ = UpdatePackage.Read(proxyManifest);
            return proxyManifest;
        }
        catch
        {
            // 代理通道超时或异常时无缝回退至 GitHub 官方源，不影响更新检查
        }
        return await UpdateHttp.GetStringAsync(UpdatePackage.Releases + "/latest/download/update.json");
    }

    private async void CheckUpdate_Click(object sender, RoutedEventArgs e) => await CheckUpdate(manual: true, silentBadgeOnly: false);

    private async void VersionBadge_Click(object sender, RoutedEventArgs e)
    {
        if (_pendingUpdate is { } cached && !_checkingUpdate)
        {
            await PromptAndInstallUpdateAsync(cached.Manifest, cached.Package, manual: true);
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
        VersionBadgeText.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xFF, 0xDF, 0x6B));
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
                if (manual) System.Windows.MessageBox.Show(this, $"已是最新版本 v{UpdatePackage.Current.ToString(3)}", "检查更新");
                return;
            }

            _pendingUpdate = (manifest, package);
            HighlightVersionBadge(package.Version);

            if (silentBadgeOnly) return;
            if (!IsLoaded || (!manual && (_settings.SkippedUpdate == package.Version || !IsVisible))) return;

            await PromptAndInstallUpdateAsync(manifest, package, manual, alreadyLocked: true);
        }
        catch (Exception ex)
        {
            if (manual && IsLoaded && System.Windows.MessageBox.Show(this,
                $"检查更新失败：\n{ex.Message}\n\n是否打开 GitHub 下载页？", "WfToolbox 更新",
                MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes)
            {
                try { Process.Start(new ProcessStartInfo(UpdatePackage.Releases + "/latest") { UseShellExecute = true }); }
                catch (Exception error) { System.Windows.MessageBox.Show(this, error.Message, "无法打开浏览器"); }
            }
        }
        finally
        {
            _checkingUpdate = false;
            CheckUpdateButton.IsEnabled = true;
            CheckUpdateButton.Content = "检查更新";
        }
    }

    private async Task PromptAndInstallUpdateAsync(string manifest, UpdatePackage package, bool manual, bool alreadyLocked = false)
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
            var dialog = new UpdateWindow(package, standalone) { Owner = this };
            if (dialog.ShowDialog() != true)
            {
                if (IsVisible && WindowState != WindowState.Minimized) Activate();
                if (dialog.Skip)
                {
                    _settings.SkippedUpdate = package.Version;
                    Models.AppPaths.SaveSettings(_settings);
                }
                return;
            }
            accepted = true;
            CheckUpdateButton.Content = "正在下载…";
            VersionBadgeText.Text = "正在下载更新…";
            await UpdateInstaller.Prepare(manifest, async path =>
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(15));
                using var response = await UpdateHttp.GetAsync(package.Url(standalone), HttpCompletionOption.ResponseHeadersRead, timeout.Token);
                response.EnsureSuccessStatusCode();
                await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true);
                await response.Content.CopyToAsync(output, timeout.Token);
                CheckUpdateButton.Content = "正在校验…";
                VersionBadgeText.Text = "正在校验更新…";
            });
            ((App)System.Windows.Application.Current).ExitApplication();
        }
        catch (Exception ex)
        {
            if (_pendingUpdate is { } p) HighlightVersionBadge(p.Package.Version);
            if ((manual || accepted) && IsLoaded && System.Windows.MessageBox.Show(this,
                $"更新未完成，当前版本仍可使用。\n{ex.Message}\n\n是否打开 GitHub 下载页？", "WfToolbox 更新",
                MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes)
            {
                try { Process.Start(new ProcessStartInfo(UpdatePackage.Releases + "/latest") { UseShellExecute = true }); }
                catch (Exception error) { System.Windows.MessageBox.Show(this, error.Message, "无法打开浏览器"); }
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

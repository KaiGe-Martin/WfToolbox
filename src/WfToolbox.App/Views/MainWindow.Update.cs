using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Threading;
using WfToolbox.App.Services;

namespace WfToolbox.App.Views;

public partial class MainWindow
{
    private static readonly HttpClient UpdateHttp = new() { Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = 65536 };
    private bool _checkingUpdate;

    private async void CheckUpdate_Click(object sender, RoutedEventArgs e) => await CheckUpdate(true);

    internal void CheckUpdateAfterRender(object? sender, EventArgs e)
    {
        ContentRendered -= CheckUpdateAfterRender;
        _ = Dispatcher.InvokeAsync(() => CheckUpdate(false), DispatcherPriority.ApplicationIdle);
    }

    private async Task CheckUpdate(bool manual)
    {
        if (_checkingUpdate || !IsLoaded) return;
        _checkingUpdate = true;
        CheckUpdateButton.IsEnabled = false;
        CheckUpdateButton.Content = "检查中…";
        bool accepted = false;
        try
        {
            var manifest = await UpdateHttp.GetStringAsync(UpdatePackage.Releases + "/latest/download/update.json");
            var package = UpdatePackage.Read(manifest);
            if (Version.Parse(package.Version) <= UpdatePackage.Current)
            {
                if (manual) System.Windows.MessageBox.Show(this, $"已是最新版本 v{UpdatePackage.Current.ToString(3)}", "检查更新");
                return;
            }
            if (!IsLoaded || (!manual && (_settings.SkippedUpdate == package.Version || !IsVisible))) return;
            var standalone = File.Exists(Path.Combine(AppContext.BaseDirectory, "coreclr.dll"));
            var dialog = new UpdateWindow(package, standalone) { Owner = this };
            if (dialog.ShowDialog() != true)
            {
                if (dialog.Skip)
                {
                    _settings.SkippedUpdate = package.Version;
                    Models.AppPaths.SaveSettings(_settings);
                }
                return;
            }
            accepted = true;
            CheckUpdateButton.Content = "正在下载…";
            await UpdateInstaller.Prepare(manifest, async path =>
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(15));
                using var response = await UpdateHttp.GetAsync(package.Url(standalone), HttpCompletionOption.ResponseHeadersRead, timeout.Token);
                response.EnsureSuccessStatusCode();
                await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true);
                await response.Content.CopyToAsync(output, timeout.Token);
                CheckUpdateButton.Content = "正在校验…";
            });
            ((App)System.Windows.Application.Current).ExitApplication();
        }
        catch (Exception ex)
        {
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
            _checkingUpdate = false;
            CheckUpdateButton.IsEnabled = true;
            CheckUpdateButton.Content = "检查更新";
        }
    }
}

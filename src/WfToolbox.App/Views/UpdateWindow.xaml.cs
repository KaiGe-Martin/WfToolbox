using System.Windows;
using WfToolbox.App.Services;

namespace WfToolbox.App.Views;

public partial class UpdateWindow : Window
{
    private readonly UpdatePackage _package;
    private readonly bool _standalone;
    private readonly string _manifest;
    private CancellationTokenSource? _download;
    internal bool Skip { get; private set; }
    internal Exception? Error { get; private set; }

    internal UpdateWindow(UpdatePackage package, bool standalone, string manifest)
    {
        InitializeComponent();
        _package = package;
        _standalone = standalone;
        _manifest = manifest;
        Heading.Text = $"发现新版本 v{package.Version}";
        Edition.Text = $"当前 v{UpdatePackage.Current.ToString(3)}　·　{(standalone ? "独立版" : "轻量版")}　·　自动选择下载线路";
        Notes.Text = package.Notes;
        Closing += (_, e) =>
        {
            if (_download == null) return;
            e.Cancel = true;
            if (CancelDownload.IsEnabled) _download.Cancel();
        };
    }

    private void ShowProgress(UpdateProgress p)
    {
        if (!CancelDownload.IsEnabled) return;
        SourceLabel.Text = $"正在下载　·　{p.Source}";
        DownloadBar.IsIndeterminate = p.Total is not > 0;
        DownloadBar.Value = p.Total > 0 ? Math.Min(100, p.Bytes * 100d / p.Total.Value) : 0;
        var size = p.Total > 0 ? $" / {p.Total.Value / 1048576d:F1} MB　{DownloadBar.Value:F0}%" : " MB";
        var speed = p.BytesPerSecond >= 1048576 ? $"{p.BytesPerSecond / 1048576:F1} MB/s" : $"{p.BytesPerSecond / 1024:F0} KB/s";
        Rate.Text = p.Bytes == 0 ? "正在连接…" : $"{p.Bytes / 1048576d:F1}{size}　{speed}";
    }

    private async void Install_Click(object sender, RoutedEventArgs e)
    {
        Actions.Visibility = Visibility.Collapsed;
        Transfer.Visibility = Visibility.Visible;
        using var cancel = new CancellationTokenSource();
        _download = cancel;
        var progress = new Progress<UpdateProgress>(ShowProgress);
        try
        {
            await UpdateInstaller.Prepare(_manifest, async path =>
            {
                await UpdateDownloader.Default.DownloadAsync(_package, _standalone, path, progress, cancel.Token);
                cancel.Token.ThrowIfCancellationRequested();
                CancelDownload.IsEnabled = false;
                SourceLabel.Text = "正在校验并准备重启…";
                DownloadBar.IsIndeterminate = true;
                Rate.Text = "";
            });
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        catch (Exception ex) { Error = ex; }
        finally { _download = null; }
        DialogResult = Error == null && !cancel.IsCancellationRequested;
    }

    private void CancelDownload_Click(object sender, RoutedEventArgs e) => _download?.Cancel();
    private void Skip_Click(object sender, RoutedEventArgs e) { Skip = true; DialogResult = false; }
}

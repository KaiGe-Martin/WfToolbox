using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using WfToolbox.App.Services;

namespace WfToolbox.App.Views;

public partial class MainWindow
{
    private const double OcrProgressTrackWidth = 54.0;
    private DispatcherTimer? _ocrHideTimer;
    private OcrStatusSnapshot _ocrSnapshot = new(OcrEngineState.Ready, 1.0);
    private bool _ocrReadyAtStartup;
    private Action<OcrStatusSnapshot>? _ocrStatusHandler;

    private void InitializeOcrStatusIndicator()
    {
        var initial = OcrModelDownloader.GetSnapshot();
        _ocrReadyAtStartup = initial.State == OcrEngineState.Ready;
        ApplyOcrStatus(initial);

        _ocrStatusHandler = snapshot => Dispatcher.InvokeAsync(() => ApplyOcrStatus(snapshot));
        OcrModelDownloader.StatusChanged += _ocrStatusHandler;
        Closed += (_, _) =>
        {
            if (_ocrStatusHandler != null)
            {
                OcrModelDownloader.StatusChanged -= _ocrStatusHandler;
                _ocrStatusHandler = null;
            }
            _ocrHideTimer?.Stop();
        };
    }

    internal void PreviewOcrStatusForTest(OcrStatusSnapshot snapshot)
    {
        _ocrReadyAtStartup = false;
        ApplyOcrStatus(snapshot);
        _ocrHideTimer?.Stop();
    }

    private void ApplyOcrStatus(OcrStatusSnapshot snapshot)
    {
        _ocrSnapshot = snapshot;
        _ocrHideTimer?.Stop();

        if (snapshot.State == OcrEngineState.Ready && _ocrReadyAtStartup)
        {
            OcrStatusButton.Visibility = Visibility.Collapsed;
            return;
        }

        OcrStatusButton.Visibility = Visibility.Visible;
        OcrProgressTrack.Visibility = Visibility.Collapsed;
        OcrProgressPercent.Visibility = Visibility.Collapsed;

        switch (snapshot.State)
        {
            case OcrEngineState.Ready:
                SetOcrPillTheme("AccentGreenSoft", "AccentGreen", "AccentGreen", "AccentGreen");
                OcrStatusText.Text = "识图引擎：已就绪";
                OcrStatusButton.Cursor = System.Windows.Input.Cursors.Arrow;
                OcrStatusButton.ToolTip = "高精度离线识图引擎（PP-OCRv6）已就绪";
                StartOcrReadyHideTimer();
                break;

            case OcrEngineState.PendingDownload:
                SetOcrPillTheme("AccentGoldSoft", "AccentGold", "AccentGold", "AccentGold");
                OcrStatusText.Text = "识图引擎：待下载";
                OcrProgressTrack.Visibility = Visibility.Visible;
                OcrProgressFill.Width = 0;
                OcrStatusButton.Cursor = System.Windows.Input.Cursors.Hand;
                OcrStatusButton.ToolTip = "高精度离线识图模型尚未下载，点击立即下载（约 31 MB）；下载前暂用系统 OCR";
                break;

            case OcrEngineState.Downloading:
                SetOcrPillTheme("AccentSoft", "AccentBorder", "AccentPrimary", "AccentPrimary");
                OcrStatusText.Text = "识图引擎：下载中";
                double pct = Math.Clamp(snapshot.Progress, 0, 1);
                OcrProgressTrack.Visibility = Visibility.Visible;
                OcrProgressFill.Width = Math.Round(pct * OcrProgressTrackWidth, 1);
                OcrProgressPercent.Visibility = Visibility.Visible;
                OcrProgressPercent.Text = $"{(int)Math.Round(pct * 100)}%";
                OcrStatusButton.Cursor = System.Windows.Input.Cursors.Arrow;
                OcrStatusButton.ToolTip = "正在后台下载高精度离线识图模型（PP-OCRv6，约 31 MB），下载期间暂用系统 OCR 降级运行";
                break;

            case OcrEngineState.DownloadFailed:
                SetOcrPillTheme("AccentGoldSoft", "AccentGold", "AccentGold", "AccentGold");
                OcrStatusText.Text = "识图引擎：下载失败 · 点击重试";
                OcrStatusButton.Cursor = System.Windows.Input.Cursors.Hand;
                OcrStatusButton.ToolTip = string.IsNullOrWhiteSpace(snapshot.Detail)
                    ? "高精度 OCR 模型下载失败，当前暂用系统 OCR。点击立即重新下载。"
                    : $"高精度 OCR 模型下载失败（{snapshot.Detail}），当前暂用系统 OCR。点击立即重新下载。";
                break;

            case OcrEngineState.MissingRuntime:
                SetOcrPillTheme("AccentRedSoft", "AccentRed", "AccentRed", "AccentRed");
                OcrStatusText.Text = "识图引擎：缺环境 · 点此安装";
                OcrStatusButton.Cursor = System.Windows.Input.Cursors.Hand;
                OcrStatusButton.ToolTip = $"缺少 Visual C++ 2015–2022 (x64) 运行库（{snapshot.MissingDlls}），PP-OCRv6 无法启动，当前已降级使用系统 OCR。\n点击前往微软官方下载页面（选择安装 X64 版本），安装后重启工具箱即可恢复高精度识图。";
                break;
        }
    }

    private void SetOcrPillTheme(string bgKey, string borderKey, string dotKey, string textKey)
    {
        OcrStatusButton.SetResourceReference(BackgroundProperty, bgKey);
        OcrStatusButton.SetResourceReference(BorderBrushProperty, borderKey);
        OcrStatusDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, dotKey);
        OcrStatusText.SetResourceReference(TextBlock.ForegroundProperty, textKey);
    }

    private void StartOcrReadyHideTimer()
    {
        _ocrHideTimer ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _ocrHideTimer.Stop();
        _ocrHideTimer.Tick -= OnOcrHideTimerTick;
        _ocrHideTimer.Tick += OnOcrHideTimerTick;
        _ocrHideTimer.Start();
    }

    private void OnOcrHideTimerTick(object? sender, EventArgs e)
    {
        _ocrHideTimer?.Stop();
        if (_ocrSnapshot.State == OcrEngineState.Ready)
            OcrStatusButton.Visibility = Visibility.Collapsed;
    }

    private void OcrStatus_Click(object sender, RoutedEventArgs e)
    {
        switch (_ocrSnapshot.State)
        {
            case OcrEngineState.MissingRuntime:
                try
                {
                    Process.Start(new ProcessStartInfo(OcrRuntimeEnvironment.VcRedistUrl) { UseShellExecute = true });
                }
                catch { }
                break;

            case OcrEngineState.PendingDownload:
            case OcrEngineState.DownloadFailed:
                _ocrReadyAtStartup = false;
                _ = OcrModelDownloader.EnsureModelsAsync();
                break;

            case OcrEngineState.Ready:
                _ocrHideTimer?.Stop();
                OcrStatusButton.Visibility = Visibility.Collapsed;
                break;
        }
    }
}

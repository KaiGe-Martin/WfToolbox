using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using WfToolbox.App.Models;
using WfToolbox.App.Services;
using Size = System.Windows.Size;

namespace WfToolbox.App.Views;

public partial class MainWindow
{
    private Size _unscaledMainMinimum;
    private bool _restoringWindowBounds;

    private void InitializeMainWindowScale()
    {
        DpiChanged += (_, e) =>
        {
            if (ReferenceEquals(e.OriginalSource, this)) SmoothScrollBehavior.ResetViewportScale();
        };
        _unscaledMainMinimum = new Size(MinWidth, MinHeight);
        MainWindowScaleSlider.Value = NormalizeMainWindowScale(_settings.MainWindowScalePercent);
        ApplyMainWindowScale((int)MainWindowScaleSlider.Value, adjustWindowBounds: false);
        RestoreSavedMainWindowBounds();

        SizeChanged += (_, _) => CaptureMainWindowBounds(save: false);
        StateChanged += (_, _) => CaptureMainWindowBounds(save: false);
        Closing += (_, _) => CaptureMainWindowBounds(save: true);
        Closed += (_, _) => CaptureMainWindowBounds(save: true);
    }

    private void RestoreSavedMainWindowBounds()
    {
        _restoringWindowBounds = true;
        try
        {
            var workArea = MainWindowWorkArea();
            if (_settings.MainWindowWidth is > 100 and var savedW &&
                _settings.MainWindowHeight is > 100 and var savedH)
            {
                double w = Math.Clamp(savedW, MinWidth, workArea.Width);
                double h = Math.Clamp(savedH, MinHeight, workArea.Height);
                Width = w;
                Height = h;
            }
            else
            {
                double scale = UiScaleManager.CurrentPercent / 100.0;
                Width = Math.Min(workArea.Width, Math.Round(1360 * scale));
                Height = Math.Min(workArea.Height, Math.Round(830 * scale));
            }
            if (_settings.MainWindowMaximized)
            {
                Loaded += (_, _) => WindowState = WindowState.Maximized;
            }
        }
        finally
        {
            _restoringWindowBounds = false;
        }
    }

    private void CaptureMainWindowBounds(bool save)
    {
        if (_settings == null || _suppressSettingEvents || _restoringWindowBounds || !IsLoaded) return;
        if (WindowState == WindowState.Minimized) return;

        bool maximized = WindowState == WindowState.Maximized;
        double w = maximized ? RestoreBounds.Width : ActualWidth;
        double h = maximized ? RestoreBounds.Height : ActualHeight;
        bool changed = false;
        if (double.IsFinite(w) && w >= MinWidth && Math.Abs((_settings.MainWindowWidth ?? 0) - w) >= 1)
        {
            _settings.MainWindowWidth = Math.Round(w);
            changed = true;
        }
        if (double.IsFinite(h) && h >= MinHeight && Math.Abs((_settings.MainWindowHeight ?? 0) - h) >= 1)
        {
            _settings.MainWindowHeight = Math.Round(h);
            changed = true;
        }
        if (_settings.MainWindowMaximized != maximized)
        {
            _settings.MainWindowMaximized = maximized;
            changed = true;
        }
        if (save && changed)
            AppPaths.SaveSettings(_settings);
    }

    private static int NormalizeMainWindowScale(double value) =>
        UiScaleManager.NormalizePercent(value);

    private void MainWindowScale_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (sender is Slider { IsMouseCaptureWithin: false }) CommitMainWindowScale();
    }

    private void MainWindowScale_DragCompleted(object sender, DragCompletedEventArgs e) =>
        CommitMainWindowScale();

    private void CommitMainWindowScale()
    {
        if (_settings == null || _suppressSettingEvents) return;
        int percent = NormalizeMainWindowScale(MainWindowScaleSlider.Value);
        ApplyMainWindowScale(percent, adjustWindowBounds: true);
        if (WindowState == WindowState.Normal && double.IsFinite(Width) && double.IsFinite(Height))
        {
            _settings.MainWindowWidth = Math.Round(Width);
            _settings.MainWindowHeight = Math.Round(Height);
        }
        if (_settings.MainWindowScalePercent == percent) return;
        _settings.MainWindowScalePercent = percent;
        AppPaths.SaveSettings(_settings);
    }

    /// <summary>
    /// 使用原生整数字号与布局尺寸缩放（无 ScaleTransform），既保留用户自由缩放，又保证所有文字 100% 锐利。
    /// </summary>
    private void ApplyMainWindowScale(int percent, bool adjustWindowBounds = true)
    {
        int previousPercent = UiScaleManager.CurrentPercent;
        var metrics = UiScaleManager.ApplyScale(percent);
        SmoothScrollBehavior.ResetViewportScale();

        MainWindowChrome.CaptionHeight = metrics.TitleBarHeight;
        NavRailCol.Width = new GridLength(_navExpanded ? metrics.NavExpandedWidth : metrics.NavCollapsedWidth);
        if (RightDrawerBorder.Visibility == Visibility.Visible)
            RightDrawerCol.Width = new GridLength(metrics.RightDrawerWidth);

        var workArea = MainWindowWorkArea();
        double scale = metrics.Percent / 100.0;
        MinWidth = Math.Min(Math.Round(_unscaledMainMinimum.Width * scale), workArea.Width);
        MinHeight = Math.Min(Math.Round(_unscaledMainMinimum.Height * scale), workArea.Height);

        if (!adjustWindowBounds || WindowState != WindowState.Normal || previousPercent == metrics.Percent)
            return;

        double ratio = metrics.Percent / (double)Math.Max(UiScaleManager.MinPercent, previousPercent);
        double nextW = Math.Clamp(Math.Round(Width * ratio), MinWidth, workArea.Width);
        double nextH = Math.Clamp(Math.Round(Height * ratio), MinHeight, workArea.Height);
        Width = nextW;
        Height = nextH;
        if (double.IsFinite(Left)) Left = Math.Clamp(Left, workArea.Left, Math.Max(workArea.Left, workArea.Right - nextW));
        if (double.IsFinite(Top)) Top = Math.Clamp(Top, workArea.Top, Math.Max(workArea.Top, workArea.Bottom - nextH));
    }

    private Rect MainWindowWorkArea()
    {
        var source = PresentationSource.FromVisual(this);
        if (source?.CompositionTarget == null) return SystemParameters.WorkArea;
        var bounds = System.Windows.Forms.Screen.FromHandle(new WindowInteropHelper(this).Handle).WorkingArea;
        var toLogical = source.CompositionTarget.TransformFromDevice;
        return new Rect(toLogical.Transform(new System.Windows.Point(bounds.Left, bounds.Top)),
            toLogical.Transform(new System.Windows.Point(bounds.Right, bounds.Bottom)));
    }
}

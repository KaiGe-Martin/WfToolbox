using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using WfToolbox.App.Models;
using Size = System.Windows.Size;

namespace WfToolbox.App.Views;

public partial class MainWindow
{
    private Size _unscaledMainMinimum;
    private bool _restoringWindowBounds;

    private void InitializeMainWindowScale()
    {
        // 虚拟卡片中新建的 Image 也会冒泡 DpiChanged，不能因此释放滚动视口缓存。
        DpiChanged += (_, e) =>
        {
            if (ReferenceEquals(e.OriginalSource, this)) SmoothScrollBehavior.ResetViewportScale();
        };
        _unscaledMainMinimum = new Size(MinWidth, MinHeight);
        MainWindowScaleSlider.Value = NormalizeMainWindowScale(_settings.MainWindowScalePercent);
        ApplyMainWindowScale((int)MainWindowScaleSlider.Value);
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
                // 恢复用户自定义窗口尺寸后释放固定内容宽高，让主工作区自然铺满新尺寸
                MainContentGrid.Width = double.NaN;
                MainContentGrid.Height = double.NaN;
                MainContentViewport.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
                MainContentViewport.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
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
        (int)Math.Round(Math.Clamp(value, 100, 150) / 5) * 5;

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
        ApplyMainWindowScale(percent);
        if (WindowState == WindowState.Normal && double.IsFinite(Width) && double.IsFinite(Height))
        {
            _settings.MainWindowWidth = Math.Round(Width);
            _settings.MainWindowHeight = Math.Round(Height);
        }
        if (_settings.MainWindowScalePercent == percent) return;
        _settings.MainWindowScalePercent = percent;
        AppPaths.SaveSettings(_settings);
    }

    private void ApplyMainWindowScale(int percent)
    {
        double previous = MainContentScale.ScaleX;
        double scale = percent / 100.0;
        if (scale == previous) return;
        SmoothScrollBehavior.ResetViewportScale();

        // Keep the workspace measured in the same units as before zooming.
        bool arranged = MainContentViewport.ActualWidth > 0 && MainContentViewport.ActualHeight > 0;
        double titleHeight = MainTitleBar.Height;
        double contentWidth = arranged ? MainContentGrid.ActualWidth : Width / previous;
        double contentHeight = arranged ? MainContentGrid.ActualHeight : Height / previous - titleHeight;
        double frameWidth = arranged ? Math.Max(0, ActualWidth - MainContentViewport.ActualWidth) : 0;
        double frameHeight = arranged ? Math.Max(0, ActualHeight - MainContentViewport.ActualHeight - titleHeight * previous) : 0;
        var workArea = MainWindowWorkArea();
        double width = Math.Min(workArea.Width, contentWidth * scale + frameWidth);
        double height = Math.Min(workArea.Height, (contentHeight + titleHeight) * scale + frameHeight);
        bool normal = WindowState == WindowState.Normal;
        double viewportWidth = normal ? width - frameWidth : MainContentViewport.ActualWidth;
        double viewportHeight = normal ? height - frameHeight - titleHeight * scale
            : MainContentViewport.ActualHeight + titleHeight * (previous - scale);
        bool pinContent = !normal || contentWidth * scale - viewportWidth > .5 || contentHeight * scale - viewportHeight > .5;
        var scrollbar = pinContent ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        MainContentViewport.HorizontalScrollBarVisibility = scrollbar;
        MainContentViewport.VerticalScrollBarVisibility = scrollbar;
        MainContentGrid.Width = pinContent ? contentWidth : double.NaN;
        MainContentGrid.Height = pinContent ? contentHeight : double.NaN;
        MainTitleScale.ScaleX = MainTitleScale.ScaleY = scale;
        MainContentScale.ScaleX = MainContentScale.ScaleY = scale;
        MainWindowChrome.CaptionHeight = titleHeight * scale;

        MinWidth = Math.Min(_unscaledMainMinimum.Width * scale, workArea.Width);
        MinHeight = Math.Min(_unscaledMainMinimum.Height * scale, workArea.Height);
        if (!normal) return;
        Width = width;
        Height = height;
        if (double.IsFinite(Left)) Left = Math.Clamp(Left, workArea.Left, Math.Max(workArea.Left, workArea.Right - width));
        if (double.IsFinite(Top)) Top = Math.Clamp(Top, workArea.Top, Math.Max(workArea.Top, workArea.Bottom - height));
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

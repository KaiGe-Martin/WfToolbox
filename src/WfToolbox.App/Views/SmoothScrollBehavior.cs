using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using TextBox = System.Windows.Controls.TextBox;

namespace WfToolbox.App.Views;

/// <summary>
/// 全局平滑鼠标滚轮行为：拦截 ScrollViewer 滚轮事件，通过帧同步指数缓动（CompositionTarget.Rendering）
/// 将离散台阶式滚动平滑插值为 60/120/144Hz 浏览器级丝滑滚动；静止时自动解绑渲染回调，零后台 CPU 占用。
/// </summary>
public static class SmoothScrollBehavior
{
    private const double PixelsPerNotch = 115.0;
    private const double SmoothRate = 14.5;
    private const double StopThreshold = 0.35;

    private static bool _installed;
    private static long _lastRenderTimestamp;
    private static readonly ConditionalWeakTable<ScrollViewer, ScrollState> States = new();
    private static readonly List<WeakReference<ScrollViewer>> Active = new();

    private sealed class ScrollState
    {
        public BitmapCache? ViewportCache;
        public double PixelScale;
        public double TargetOffset;
        public double CurrentOffset;
        public double LastAppliedOffset;
        public bool IsAnimating;
    }

    public static void Install()
    {
        if (_installed) return;
        _installed = true;
        EventManager.RegisterClassHandler(
            typeof(ScrollViewer),
            UIElement.PreviewMouseWheelEvent,
            new MouseWheelEventHandler(OnPreviewMouseWheel));
        EventManager.RegisterClassHandler(
            typeof(TextBox),
            UIElement.PreviewMouseLeftButtonDownEvent,
            new MouseButtonEventHandler(OnTextBoxPreviewMouseLeftButtonDown));
    }

    private static void OnTextBoxPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2 && sender is TextBox tb && !tb.AcceptsReturn && tb.Text.Length > 0)
        {
            tb.Focus();
            tb.SelectAll();
            e.Handled = true;
        }
    }

    private static void OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (e.Handled || e.Delta == 0) return;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) return;
        if (sender is not ScrollViewer sv || !sv.IsVisible) return;

        // 嵌套 ScrollViewer 保护：PreviewMouseWheel 自外向内冒泡，若内部有更近的可滚动容器且未到边界，则交给内部处理
        if (FindInnerScrollViewer(e.OriginalSource as DependencyObject, sv) is { } inner &&
            CanScrollInDirection(inner, e.Delta))
            return;

        if (!CanScrollInDirection(sv, e.Delta))
            return;

        var state = States.GetOrCreateValue(sv);

        // 若用户拖动过滚动条或外部代码跳转过偏移量，则从当前实际偏移重新起步，避免回弹
        if (!state.IsAnimating || Math.Abs(sv.VerticalOffset - state.LastAppliedOffset) > 2.5)
        {
            state.CurrentOffset = sv.VerticalOffset;
            state.TargetOffset = sv.VerticalOffset;
            state.LastAppliedOffset = sv.VerticalOffset;
        }

        double deltaPx = -(e.Delta / 120.0) * PixelsPerNotch;
        state.TargetOffset = Math.Clamp(state.TargetOffset + deltaPx, 0.0, sv.ScrollableHeight);
        e.Handled = true;

        if (!state.IsAnimating)
        {
            // 主窗口还有独立的界面缩放，不能只按显示器 DPI 取整。
            state.PixelScale = VisualTreeHelper.GetDpi(sv).DpiScaleY;
            if (PresentationSource.FromVisual(sv)?.RootVisual is Visual root)
                state.PixelScale *= sv.TransformToAncestor(root).TransformBounds(new Rect(0, 0, 1, 1)).Height;
            // 只缓存裁剪后的视口。停下时切回直接绘制会令部分字形跳动一个像素。
            if (sv.CacheMode == null)
            {
                // WPF 的 BitmapCache 已计入系统 DPI，只补偿当前屏幕和界面缩放的差值。
                state.ViewportCache = new BitmapCache(state.PixelScale * 96.0 / GetDpiForSystem())
                {
                    SnapsToDevicePixels = true
                };
                sv.CacheMode = state.ViewportCache;
                sv.IsVisibleChanged += OnViewportVisibilityChanged;
            }
            state.IsAnimating = true;
            Active.Add(new WeakReference<ScrollViewer>(sv));
            if (Active.Count == 1)
            {
                _lastRenderTimestamp = Stopwatch.GetTimestamp();
                CompositionTarget.Rendering += OnRendering;
            }
        }
    }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForSystem();

    private static void OnViewportVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is false && sender is ScrollViewer sv && States.TryGetValue(sv, out var state))
            ReleaseViewport(sv, state);
    }

    internal static void ResetViewportScale()
    {
        foreach (var (sv, state) in States)
            if (state.ViewportCache != null) ReleaseViewport(sv, state);
    }

    private static void ReleaseViewport(ScrollViewer sv, ScrollState state)
    {
        sv.IsVisibleChanged -= OnViewportVisibilityChanged;
        if (sv.CacheMode == state.ViewportCache) sv.ClearValue(UIElement.CacheModeProperty);
        state.ViewportCache = null;
    }

    private static ScrollViewer? FindInnerScrollViewer(DependencyObject? source, ScrollViewer outer)
    {
        var cur = source;
        while (cur != null && cur != outer)
        {
            if (cur is ScrollViewer candidate && candidate.IsVisible && candidate.ScrollableHeight > 0.5)
                return candidate;
            cur = cur is FrameworkContentElement fce ? fce.Parent : VisualTreeHelper.GetParent(cur);
        }
        return null;
    }

    private static bool CanScrollInDirection(ScrollViewer sv, int wheelDelta)
    {
        if (!IsPixelScrollViewer(sv)) return false;
        double max = sv.ScrollableHeight;
        if (max <= 0.5) return false;
        double current = States.TryGetValue(sv, out var st) && st.IsAnimating ? st.TargetOffset : sv.VerticalOffset;
        if (wheelDelta > 0) return current > 0.5 || sv.VerticalOffset > 0.5;
        return current < max - 0.5 || sv.VerticalOffset < max - 0.5;
    }

    private static bool IsPixelScrollViewer(ScrollViewer sv)
    {
        if (!sv.CanContentScroll) return true;
        // VirtualizingTilePanel 采用像素级偏移；标准 VirtualizingStackPanel 采用条目索引偏移，跳过以免步进过大
        return ContainsVirtualizingTilePanel(sv, 0);
    }

    private static bool ContainsVirtualizingTilePanel(DependencyObject node, int depth)
    {
        if (depth > 5) return false;
        int count = VisualTreeHelper.GetChildrenCount(node);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(node, i);
            if (child is VirtualizingTilePanel) return true;
            if (ContainsVirtualizingTilePanel(child, depth + 1)) return true;
        }
        return false;
    }

    // 保留缓动的亚像素精度，仅将实际显示位置对齐到物理像素，末端仍可滚到底。
    internal static double AlignOffset(double offset, double max, double scale) =>
        offset >= max ? max : Math.Min(max, Math.Round(offset * scale) / scale);

    private static void OnRendering(object? sender, EventArgs e)
    {
        long now = Stopwatch.GetTimestamp();
        double dt = Stopwatch.GetElapsedTime(_lastRenderTimestamp, now).TotalSeconds;
        _lastRenderTimestamp = now;
        dt = Math.Clamp(dt, 0.001, 0.05);
        double alpha = 1.0 - Math.Exp(-SmoothRate * dt);

        for (int i = Active.Count - 1; i >= 0; i--)
        {
            if (!Active[i].TryGetTarget(out var sv) || !States.TryGetValue(sv, out var state))
            {
                Active.RemoveAt(i);
                continue;
            }

            // 用户中途手动拖拽滚动条滑块时立即交出控制权
            if (!sv.IsVisible || Math.Abs(sv.VerticalOffset - state.LastAppliedOffset) > 2.5)
            {
                state.IsAnimating = false;
                Active.RemoveAt(i);
                continue;
            }

            double max = sv.ScrollableHeight;
            state.TargetOffset = Math.Clamp(state.TargetOffset, 0.0, max);

            double diff = state.TargetOffset - state.CurrentOffset;
            bool finished = Math.Abs(diff) <= StopThreshold;
            state.CurrentOffset = finished ? state.TargetOffset : state.CurrentOffset + diff * alpha;
            double offset = AlignOffset(state.CurrentOffset, max, state.PixelScale);
            if (offset != state.LastAppliedOffset)
            {
                state.LastAppliedOffset = offset;
                sv.ScrollToVerticalOffset(offset);
            }
            if (finished)
            {
                state.IsAnimating = false;
                Active.RemoveAt(i);
            }
        }

        if (Active.Count == 0)
            CompositionTarget.Rendering -= OnRendering;
    }
}

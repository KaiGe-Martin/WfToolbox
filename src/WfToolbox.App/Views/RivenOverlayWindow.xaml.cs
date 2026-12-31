using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Controls.Primitives;
using WfToolbox.App.Models;
using Rectangle = System.Drawing.Rectangle;
using System.Windows.Media;
using System.Windows.Threading;
using Brush = System.Windows.Media.Brush;
using MediaColor = System.Windows.Media.Color;

namespace WfToolbox.App.Views;

public class RivenOverlayStatRowVm
{
    public string TagDot { get; init; } = "●";
    public Brush DotColor { get; init; } = null!;
    public string StatText { get; init; } = "";
    public string RangeTip { get; init; } = "";
    public string PercentText { get; init; } = "";
    public double Disposition { get; init; }
    public Brush PillBg { get; init; } = null!;
    public Brush PillBorder { get; init; } = null!;
}

public class RivenSimilarCardVm
{
    public string SimilarityText { get; init; } = "";
    public string PriceText { get; init; } = "";
    public string AttrLinesText { get; init; } = "";
    public string WhisperCommand { get; init; } = "";
}

public class RivenRecommendTagVm
{
    public string Label { get; init; } = "";
    public Brush TagBg { get; init; } = null!;
    public Brush TagBorder { get; init; } = null!;
    public Brush TagFg { get; init; } = null!;
    public FontWeight TagWeight { get; init; } = FontWeights.Normal;
}

public class RivenOverlayPanelVm
{
    public string WeaponTitleZh { get; init; } = "";
    public string SlotSideLabel { get; init; } = "";
    public bool IsPreview { get; init; }
    public Func<bool>? OpenListing { get; internal set; }
    public string DispositionAndRankText { get; init; } = "";
    public string OverallGrade { get; init; } = "A";
    public Brush OverallGradeBg { get; init; } = null!;
    public string SimilarStatusText { get; set; } = "查询中…";
    public string ArchetypeHintText { get; init; } = "";
    public List<RivenOverlayStatRowVm> StatRows { get; init; } = new();
    public List<RivenSimilarCardVm> SimilarCards { get; set; } = new();
    public List<RivenRecommendTagVm> GoodRollTags { get; init; } = new();
    public List<RivenRecommendTagVm> BestNegativeTags { get; init; } = new();
}

public partial class RivenOverlayWindow : Window
{
    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hwnd, int index);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hwnd, int index, int newStyle);

    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_NOACTIVATE = 0x08000000;

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out NativeRect rect);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    private enum PanelSlot { Single, Old, New }

    private readonly AppSettings _settings;
    private RivenOverlayWindow? _other;
    private Rectangle _gameRect;
    private PanelSlot _slot;
    private event Action? CloseRequested;
    private readonly DispatcherTimer _autoHideTimer;
    private readonly DispatcherTimer _focusTimer = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private RivenOverlayWindow? _primary;
    internal bool ListingActive { get; private set; }

    public event Action? RescanRequested;
    public event Action<string>? WhisperCopied;

    public RivenOverlayWindow(AppSettings? settings = null)
    {
        _settings = settings ?? AppSettings.CreateDefault();
        InitializeComponent();
        SizeChanged += (_, _) => PlacePanel();
        Closed += (_, _) => { _focusTimer.Stop(); _other?.Close(); };
        _focusTimer.Tick += (_, _) =>
        {
            if (!Services.WhisperAlertService.IsWarframeOrToolboxInForeground()) HideOverlay();
        };
        _autoHideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(45) };
        _autoHideTimer.Tick += (_, _) => HideOverlay();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        var style = GetWindowLong(hwnd, GWL_EXSTYLE);
        // 不抢夺游戏焦点，但允许鼠标点击浮层上的复制私聊、重扫与关闭按钮
        SetWindowLong(hwnd, GWL_EXSTYLE, style | WS_EX_NOACTIVATE);
    }

    public void ShowSinglePanel(RivenOverlayPanelVm panel, Rectangle gameRect, int autoHideSeconds = 40, bool preview = false, bool trackForeground = false)
    {
        _other?.HideOverlay();
        ShowPanel(panel, gameRect, PanelSlot.Single, preview);
        if (trackForeground && !ListingActive) _focusTimer.Start();
        ResetAutoHide(autoHideSeconds);
    }

    public void ShowDualRerollPanels(RivenOverlayPanelVm leftOldPanel, RivenOverlayPanelVm rightNewPanel,
        Rectangle gameRect, int autoHideSeconds = 60, bool preview = false)
    {
        var other = GetOtherPanel();
        ShowPanel(leftOldPanel, gameRect, PanelSlot.Old, preview);
        other.ShowPanel(rightNewPanel, gameRect, PanelSlot.New, preview);
        ResetAutoHide(autoHideSeconds);
    }

    private RivenOverlayWindow GetOtherPanel()
    {
        if (_other != null) return _other;
        _other = new RivenOverlayWindow(_settings) { _primary = this };
        _other.CloseRequested += HideOverlay;
        _other.RescanRequested += () => RescanRequested?.Invoke();
        _other.WhisperCopied += cmd => WhisperCopied?.Invoke(cmd);
        return _other;
    }

    internal void PreparePreview(RivenOverlayPanelVm single, RivenOverlayPanelVm right)
    {
        PreparePanel(single);
        GetOtherPanel().PreparePanel(right);
    }

    private void PreparePanel(RivenOverlayPanelVm panel)
    {
        if (IsVisible) return;
        new WindowInteropHelper(this).EnsureHandle();
        PanelHost.Content = panel;
        PanelHost.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
    }

    private IntPtr Handle => new WindowInteropHelper(this).Handle;

    private void ShowPanel(RivenOverlayPanelVm panel, Rectangle rect, PanelSlot slot, bool preview)
    {
        if ((_primary ?? this).ListingActive) return;
        _focusTimer.Stop();
        _gameRect = rect;
        _slot = slot;
        PanelHost.Tag = Visibility.Visible;
        PanelHost.Content = panel;
        // 首次显示前先把 HWND 放到目标屏幕，使 WPF 使用该屏的 DPI 来测量卡片。
        if (!IsVisible)
        {
            new WindowInteropHelper(this).EnsureHandle();
            MoveTo(rect.Left, rect.Top);
        }
        ApplyScale();
        Show();
        UpdateLayout();
        PlacePanel();
    }

    public void RefreshScale()
    {
        if (IsVisible)
        {
            ApplyScale();
            UpdateLayout();
            PlacePanel();
        }
        _other?.RefreshScale();
    }

    private void ApplyScale()
    {
        var factor = Math.Clamp(_settings.RivenOverlayScalePercent, 60, 150) / 100.0;
        PanelHost.LayoutTransform = new ScaleTransform(factor, factor);
    }

    private void MoveTo(int x, int y) =>
        SetWindowPos(Handle, IntPtr.Zero, x, y, 0, 0, 0x0015); // NOSIZE | NOZORDER | NOACTIVATE

    private void PlacePanel()
    {
        if (!IsVisible || _gameRect.IsEmpty || !GetWindowRect(Handle, out var bounds)) return;
        var position = _slot switch
        {
            PanelSlot.Old => _settings.RivenOldPosition,
            PanelSlot.New => _settings.RivenNewPosition,
            _ => _settings.RivenSinglePosition
        };
        var x = Math.Clamp(position?.X ?? (_slot == PanelSlot.New ? 0.975 : 0.025), 0, 1);
        var y = Math.Clamp(position?.Y ?? 0.14, 0, 1);
        MoveTo(_gameRect.Left + (int)Math.Round(x * Math.Max(0, _gameRect.Width - (bounds.Right - bounds.Left))),
               _gameRect.Top + (int)Math.Round(y * Math.Max(0, _gameRect.Height - (bounds.Bottom - bounds.Top))));
    }

    private void Title_DragDelta(object sender, DragDeltaEventArgs e)
    {
        if (!GetWindowRect(Handle, out var bounds)) return;
        var dpi = VisualTreeHelper.GetDpi(this);
        MoveTo(bounds.Left + (int)Math.Round(e.HorizontalChange * dpi.DpiScaleX),
               bounds.Top + (int)Math.Round(e.VerticalChange * dpi.DpiScaleY));
    }

    private void Title_DragCompleted(object sender, DragCompletedEventArgs e)
    {
        if (e.Canceled)
        {
            PlacePanel();
            return;
        }
        if (!GetWindowRect(Handle, out var bounds)) return;
        var position = new RivenPanelPosition(
            Math.Clamp((double)(bounds.Left - _gameRect.Left) / Math.Max(1, _gameRect.Width - (bounds.Right - bounds.Left)), 0, 1),
            Math.Clamp((double)(bounds.Top - _gameRect.Top) / Math.Max(1, _gameRect.Height - (bounds.Bottom - bounds.Top)), 0, 1));
        switch (_slot)
        {
            case PanelSlot.Old: _settings.RivenOldPosition = position; break;
            case PanelSlot.New: _settings.RivenNewPosition = position; break;
            default: _settings.RivenSinglePosition = position; break;
        }
        PlacePanel();
        AppPaths.SaveSettings(_settings);
    }

    private void ResetAutoHide(int seconds)
    {
        if (ListingActive) return;
        _autoHideTimer.Stop();
        if (seconds > 0)
        {
            _autoHideTimer.Interval = TimeSpan.FromSeconds(seconds);
            _autoHideTimer.Start();
        }
    }

    internal void ShowSelection(RivenOverlayPanelVm panel, Rectangle rect, bool trackForeground)
    {
        if (trackForeground &&
            !Services.WhisperAlertService.IsWarframeOrToolboxInForeground()) return;
        ShowSinglePanel(panel, rect, autoHideSeconds: 35, trackForeground: trackForeground);

    }

    internal void UpdateSelection(RivenOverlayPanelVm original, RivenOverlayPanelVm quoted)
    {
        if (!ListingActive && IsVisible && PanelHost.Content == original) PanelHost.Content = quoted;
    }

    private void ListRiven_Click(object sender, RoutedEventArgs e)
    {
        if (PanelHost.Content is not RivenOverlayPanelVm { OpenListing: { } open }) return;
        var root = _primary ?? this;
        if (root.ListingActive) return;
        bool timed = root._autoHideTimer.IsEnabled, watched = root._focusTimer.IsEnabled;
        root.ListingActive = true;
        root._autoHideTimer.Stop();
        root._focusTimer.Stop();
        bool posted = false;
        try { posted = open(); }
        finally
        {
            root.ListingActive = false;
            if (posted) root.HideOverlay();
            else if (root.IsVisible)
            {
                if (timed) root._autoHideTimer.Start();
                if (watched) root._focusTimer.Start();
            }
        }
    }

    public void HideOverlay()
    {
        if ((_primary ?? this).ListingActive) return;
        _focusTimer.Stop();
        _autoHideTimer.Stop();
        _other?.HideOverlay();
        Hide();
    }

    private void RescanBtn_Click(object sender, RoutedEventArgs e)
    {
        if (PanelHost.Content is RivenOverlayPanelVm { IsPreview: true }) RefreshScale();
        else RescanRequested?.Invoke();
    }

    private void CloseBtn_Click(object sender, RoutedEventArgs e)
    {
        if (CloseRequested != null) CloseRequested();
        else HideOverlay();
    }

    private async void SimilarAuctionCard_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.Tag is string cmd && !string.IsNullOrWhiteSpace(cmd))
        {
            bool ok = await WfToolbox.App.Services.WhisperClipboard.CopyAsync(cmd);
            if (ok) WhisperCopied?.Invoke(cmd); else btn.ToolTip = WfToolbox.App.Services.WhisperClipboard.Busy;
        }
    }

    public static SolidColorBrush FreezeColor(byte a, byte r, byte g, byte b)
    {
        var br = new SolidColorBrush(MediaColor.FromArgb(a, r, g, b));
        br.Freeze();
        return br;
    }
}

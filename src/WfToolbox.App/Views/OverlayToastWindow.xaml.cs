using WfToolbox.App.Models;
using WfToolbox.App.Services;
using System.Windows.Documents;
using System.Windows.Input;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace WfToolbox.App.Views;

public partial class OverlayToastWindow : Window
{
    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hwnd, int index);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hwnd, int index, int newStyle);

    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_NOACTIVATE = 0x08000000;

    private readonly DispatcherTimer _hideTimer;
    private string _whisperText = "";
    private Action? _primaryAction;
    private bool _anchoredToSelection;

    private readonly AppSettings? _settings;
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left,Top,Right,Bottom; }
    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr handle,out NativeRect rect);
    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr handle,IntPtr after,int x,int y,int width,int height,uint flags);

    public OverlayToastWindow(AppSettings? settings=null)
    {
        _settings=settings;
        InitializeComponent();
        _hideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
        _hideTimer.Tick += (_, _) => { _hideTimer.Stop(); Hide(); };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        var style = GetWindowLong(hwnd, GWL_EXSTYLE);
        SetWindowLong(hwnd, GWL_EXSTYLE, style | WS_EX_NOACTIVATE);
    }

    public void ShowResult(
        string title,
        string body,
        double screenX,
        double screenY,
        string? whisperCmd = null,
        string accentHex = "#38BDF8",
        int autoHideSeconds = 9,
        string? copyButtonLabel = null,
        string? primaryActionLabel = null,
        Action? onPrimaryAction = null,
        System.Drawing.Rectangle? selection = null)
    {
        BodyBlock.Text = body;
        ShowToast(title, screenX, screenY, whisperCmd, accentHex, autoHideSeconds,
            copyButtonLabel, primaryActionLabel, onPrimaryAction, selection);
    }

    internal void ShowScreenQuotes(IReadOnlyList<(string Label, MarketItemEntry Item, MarketPriceResult? Price, string? SourceSummary)> quotes,
        System.Drawing.Rectangle selection, string? whisperCmd, Action? onOpenWiki = null)
    {
        BodyBlock.Inlines.Clear();
        foreach (var (label, item, price, sourceSummary) in quotes)
        {
            if (BodyBlock.Inlines.Count > 0) BodyBlock.Inlines.Add(new LineBreak());
            BodyBlock.Inlines.Add(new Run(label));
            BodyBlock.Inlines.Add(new LineBreak());
            BodyBlock.Inlines.Add(new Run("→  "));
            AppendCurrencyIcon("IconPlatinum", "白金");

            var available = price is { LowestPlatinum: > 0 } ? price : null;
            BodyBlock.Inlines.Add(new Run(available == null
                ? " 暂无在线报价"
                : $" 最低 {available.LowestPlatinum}p（均 {available.Top5AvgPlatinum:0.##}p）"));
            if (item.IsDucatPrimeEquipmentPart)
            {
                BodyBlock.Inlines.Add(new Run("  ·  "));
                AppendCurrencyIcon("IconDucats", "杜卡德");
                var ratio = available == null ? "" : $"（{available.DucatsPerPlat:0.#}/p）";
                BodyBlock.Inlines.Add(new Run($" {item.Ducats}{ratio}")
                {
                    Foreground = (System.Windows.Media.Brush)FindResource("AccentGold")
                });
            }
            if (!string.IsNullOrWhiteSpace(sourceSummary))
            {
                BodyBlock.Inlines.Add(new LineBreak());
                BodyBlock.Inlines.Add(new Run($"📖 出处：{sourceSummary}")
                {
                    Foreground = (System.Windows.Media.Brush)FindResource("TextSecondary")
                });
            }
        }
        ShowToast("💰 截图查价与出处", selection.Left, selection.Bottom + 8, whisperCmd,
            "#38BDF8", 11, null, onOpenWiki != null ? "📖 展开 Wiki 出处" : null, onOpenWiki, selection);
    }

    private void AppendCurrencyIcon(string key, string title)
    {
        BodyBlock.Inlines.Add(new InlineUIContainer(new System.Windows.Controls.Image
        {
            Source = (ImageSource)FindResource(key),
            Width = 15,
            Height = 15,
            ToolTip = title
        }) { BaselineAlignment = BaselineAlignment.Center });
    }

    private void ShowToast(string title, double screenX, double screenY, string? whisperCmd, string accentHex,
        int autoHideSeconds, string? copyButtonLabel, string? primaryActionLabel, Action? onPrimaryAction,
        System.Drawing.Rectangle? selection)
    {
        _anchoredToSelection = selection.HasValue;
        TitleBlock.Text = title;
        _whisperText = whisperCmd ?? "";
        _primaryAction = onPrimaryAction;

        CopyWhisperBtn.Content = string.IsNullOrWhiteSpace(copyButtonLabel)
            ? "📋 复制 /w 交易私聊"
            : copyButtonLabel;
        CopyWhisperBtn.Visibility = string.IsNullOrWhiteSpace(_whisperText) ? Visibility.Collapsed : Visibility.Visible;

        PrimaryActionBtn.Content = string.IsNullOrWhiteSpace(primaryActionLabel) ? "🎮 切回游戏" : primaryActionLabel;
        PrimaryActionBtn.Visibility = _primaryAction != null ? Visibility.Visible : Visibility.Collapsed;

        ActionPanel.Visibility = (_primaryAction != null || !string.IsNullOrWhiteSpace(_whisperText))
            ? Visibility.Visible
            : Visibility.Collapsed;

        try
        {
            RootBorder.BorderBrush = (SolidColorBrush)new BrushConverter().ConvertFromString(accentHex)!;
        }
        catch { }

        // 转换物理屏幕像素至 WPF 逻辑坐标
        var source = PresentationSource.FromVisual(this);
        double dpiX = source?.CompositionTarget?.TransformFromDevice.M11 ?? 1.0;
        double dpiY = source?.CompositionTarget?.TransformFromDevice.M22 ?? 1.0;

        Left = Math.Max(12, screenX * dpiX);
        Top = Math.Max(12, screenY * dpiY);

        Show();
        UpdateLayout();
        if (selection is { } selected)
            PlaceNearSelection(selected);
        else if (_settings?.AlertPosition is {} saved)
            PlaceToast(System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(saved.X,saved.Y)).WorkingArea,
                saved.X, saved.Y);

        _hideTimer.Stop();
        _hideTimer.Interval = TimeSpan.FromSeconds(autoHideSeconds);
        _hideTimer.Start();
    }

    private void PlaceNearSelection(System.Drawing.Rectangle selection)
    {
        var area = System.Windows.Forms.Screen.FromRectangle(selection).WorkingArea;
        PlaceToast(area, selection.Left, selection.Bottom + 8, selection.Top - 8);
    }

    private void PlaceToast(System.Drawing.Rectangle area, int x, int y, int? above = null)
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (!GetWindowRect(handle, out var rect)) return;
        int width = rect.Right - rect.Left, height = rect.Bottom - rect.Top;
        if (above is int top && y + height > area.Bottom && top - height >= area.Top) y = top - height;
        x = Math.Clamp(x, area.Left, Math.Max(area.Left, area.Right - width));
        y = Math.Clamp(y, area.Top, Math.Max(area.Top, area.Bottom - height));
        SetWindowPos(handle, IntPtr.Zero, x, y, 0, 0, 0x0015);
    }

    public void ShowFissure(FissureItem f)
    {
        string color=f.IsSteelPath ? "#E8A6EE" : f.IsStorm ? "#F2C57C" : "#80DBBF";
        string detail=$" {f.Location}  |  剩余 {f.TimeLeftText}";
        ShowResult($"{f.TierZh} · {f.MissionTypeZh}",f.ModeTag+detail,880,70,accentHex:color,autoHideSeconds:10);
        BodyBlock.Inlines.Clear();
        BodyBlock.Inlines.Add(new Run(f.ModeTag) { Foreground=(SolidColorBrush)new BrushConverter().ConvertFromString(color)!,FontWeight=FontWeights.Bold });
        BodyBlock.Inlines.Add(new Run(detail));
    }

    public void ShowBounty(BountyJobItem bounty)
    {
        var left = bounty.ExpiryUtc - DateTime.UtcNow;
        if (left <= TimeSpan.Zero) return;
        string detail = $"{bounty.WatchDetail}  |  剩余 {(int)left.TotalMinutes}m {left.Seconds:D2}s";
        if (bounty.SubDetailZh.Length > 0) detail += "\n" + bounty.SubDetailZh;
        ShowResult($"关注的赏金 · {bounty.TitleZh}", detail, 880, 70, accentHex: "#80DBBF", autoHideSeconds: 10);
    }

    private void DragToast(object sender,MouseButtonEventArgs e)
    {
        if (e.LeftButton!=MouseButtonState.Pressed) return;
        var handle=new WindowInteropHelper(this).Handle;
        if (!GetWindowRect(handle,out var before)) return;
        _hideTimer.Stop();
        try
        {
            DragMove();
            if (!_anchoredToSelection && GetWindowRect(handle,out var after) && (after.Left!=before.Left || after.Top!=before.Top))
                SavePosition(after.Left,after.Top);
        }
        finally { if (IsVisible) _hideTimer.Start(); }
    }

    private void SavePosition(int x,int y)
    {
        if (_settings==null) return;
        _settings.AlertPosition=new ToastPosition(x,y);
        AppPaths.SaveSettings(_settings);
    }

    private void PrimaryActionBtn_Click(object sender, RoutedEventArgs e)
    {
        var act = _primaryAction;
        _hideTimer.Stop();
        Hide();
        act?.Invoke();
    }

    private async void CopyWhisperBtn_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(_whisperText))
        {
            bool ok = await WfToolbox.App.Services.WhisperClipboard.CopyAsync(_whisperText);
            CopyWhisperBtn.Content = ok ? "✅ 已复制指令" : WfToolbox.App.Services.WhisperClipboard.Busy;
        }
    }

    private void CloseBtn_Click(object sender, RoutedEventArgs e)
    {
        _hideTimer.Stop();
        Hide();
    }
}

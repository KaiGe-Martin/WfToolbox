using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace WfToolbox.App.Views;

public class RelicOverlayCardVm
{
    public IReadOnlyList<Services.ScreenRelic> GridRelics { get; set; } = [];
    public bool IsGridQuote { get; init; }
    public bool ShowPartStatus { get; init; } = true;
    public double CardWidth { get; set; } = 230;
    public Visibility CardVisibility { get; init; } = Visibility.Visible;
    public string PartNameZh { get; set; } = "";
    public string PlatinumText { get; set; } = "";
    public Visibility PlatinumIconVisibility { get; init; } = Visibility.Visible;
    public string DucatsText { get; set; } = "";
    public string OwnedStockText { get; set; } = "";
    public string OwnedStockColorHex { get; set; } = "#34D399";
    private const string Green = "#34D399";
    private const string Red = "#F87171";
    public double? Ratio { get; init; }
    public string RatioText => Ratio?.ToString("0.#") ?? "";
    public string RatioColor => Ratio switch { > 10 => Green, >= 5 => "#FBB061", _ => Red };
    public string AveragePriceText { get; init; } = "";
    public Visibility QuoteVisibility => Ratio.HasValue ? Visibility.Visible : Visibility.Collapsed;
    public Visibility NoQuoteVisibility => Ratio.HasValue ? Visibility.Collapsed : Visibility.Visible;
    public string NoQuoteText { get; init; } = "";
    public string RecommendBadge { get; set; } = "";
    public Visibility DucatBadgeVisibility { get; init; } = Visibility.Collapsed;
    public bool IsVaulted { get; init; }
    public string VaultText => IsVaulted ? "已入库" : "出库";
    public string VaultColor => IsVaulted ? Red : Green;
    public bool IsMastered { get; init; }
    public string MasteryText => IsMastered ? "已精通" : "未精通";
    public string MasteryColor => IsMastered ? Green : Red;
    public string BorderHex { get; set; } = "#2A3548";
    public string BadgeColorHex { get; set; } = "#94A3B8";
    public double BorderWidth { get; set; } = 1.2;
}

public partial class RelicRewardOverlayWindow : Window
{
    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hwnd, int index);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hwnd, int index, int newStyle);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private static readonly IntPtr HwndTopMost = new(-1);
    private const uint MoveWithoutActivation = 0x0001 | 0x0004 | 0x0010;
    private const uint MoveTopMostWithoutActivation = 0x0001 | 0x0010;

    private readonly DispatcherTimer _autoHideTimer;
    private double _logicalSlotWidth;

    public RelicRewardOverlayWindow()
    {
        InitializeComponent();
        _autoHideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(14) };
        _autoHideTimer.Tick += (_, _) => HideOverlay();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        var style = GetWindowLong(hwnd, GWL_EXSTYLE);
        // 鼠标穿透 + 不抢焦点，绝不挡玩家点击选择核桃奖励
        SetWindowLong(hwnd, GWL_EXSTYLE, style | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT);
    }

    internal void PreparePreview(List<RelicOverlayCardVm> cards)
    {
        if (IsVisible) return;
        new WindowInteropHelper(this).EnsureHandle();
        CardsItemsControl.ItemsSource = cards;
        CardsItemsControl.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
    }

    public void ShowCards(List<RelicOverlayCardVm> cards, double centerScreenX, double topScreenY,
        double physicalSlotWidth, int autoHideSeconds = 14)
    {
        if (cards.Count == 0) return;
        var handle = new WindowInteropHelper(this).EnsureHandle();
        var left = (int)Math.Round(centerScreenX - cards.Count * physicalSlotWidth / 2.0);
        var top = (int)Math.Round(topScreenY);
        SetWindowPos(handle, HwndTopMost, left, top, 0, 0, MoveTopMostWithoutActivation);
        _logicalSlotWidth = physicalSlotWidth / System.Windows.Media.VisualTreeHelper.GetDpi(this).DpiScaleX;
        SetCards(cards);
        Show();
        SetWindowPos(handle, HwndTopMost, left, top, 0, 0, MoveTopMostWithoutActivation);
        _autoHideTimer.Stop();
        _autoHideTimer.Interval = TimeSpan.FromSeconds(autoHideSeconds);
        _autoHideTimer.Start();
    }

    internal void UpdateCards(List<RelicOverlayCardVm> cards, double centerScreenX, double topScreenY,
        double physicalSlotWidth)
    {
        if (!IsVisible) return;
        bool realign = CardsItemsControl.Items.Count != cards.Count;
        SetCards(cards);
        if (realign)
        {
            var handle = new WindowInteropHelper(this).Handle;
            var left = (int)Math.Round(centerScreenX - cards.Count * physicalSlotWidth / 2.0);
            SetWindowPos(handle, IntPtr.Zero, left, (int)Math.Round(topScreenY), 0, 0, MoveWithoutActivation);
        }
    }

    private void SetCards(List<RelicOverlayCardVm> cards)
    {
        foreach (var card in cards) card.CardWidth = Math.Max(1, _logicalSlotWidth - 10);
        CardsItemsControl.ItemsSource = cards;
    }

    public void HideOverlay()
    {
        _autoHideTimer.Stop();
        Hide();
    }
}

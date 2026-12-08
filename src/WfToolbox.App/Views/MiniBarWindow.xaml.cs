using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using WfToolbox.App.Models;
using WfToolbox.App.Services;
using MediaColor = System.Windows.Media.Color;

namespace WfToolbox.App.Views;

public partial class MiniBarWindow : Window
{
    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hwnd, int index);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hwnd, int index, int newStyle);

    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private double? _anchorCenterX;
    private bool _dragging;

    public const double DuviriMoodRowHeight = 16;
    public TranslateTransform DuviriMoodScroll { get; } = new();

    public event Action? RequestToggleMainWindow;
    public event Action? RequestChat;
    public event Action<double, double>? PositionChanged;

    public MiniBarWindow()
    {
        InitializeComponent();
        IsVisibleChanged += (_, _) => UpdateDuviriRotation();
        SizeChanged += (_, e) =>
        {
            if (!e.WidthChanged || _dragging || e.NewSize.Width <= 0) return;
            if (_anchorCenterX is double center)
                Left = center - e.NewSize.Width / 2;
            else if (double.IsFinite(Left))
                RememberPosition(e.NewSize.Width);
        };
    }

    internal void SetInitialPosition(double? center, double? legacyLeft, double top)
    {
        _anchorCenterX = center;
        if (center == null && legacyLeft == null)
            _anchorCenterX = SystemParameters.PrimaryScreenWidth / 2;
        Left = center ?? legacyLeft ?? SystemParameters.PrimaryScreenWidth / 2;
        Top = top;
    }

    private void RememberPosition(double width)
    {
        var center = Left + width / 2;
        _anchorCenterX = center;
        PositionChanged?.Invoke(center, Top);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        var style = GetWindowLong(hwnd, GWL_EXSTYLE);
        SetWindowLong(hwnd, GWL_EXSTYLE, style | WS_EX_NOACTIVATE);
    }

    public void UpdateDisplay(
        bool gameRunning,
        string warframeAndSceneText,
        CycleStatusItem[] cycles)
    {
        GameDot.Fill = new SolidColorBrush(gameRunning
            ? MediaColor.FromRgb(34, 197, 94)
            : MediaColor.FromRgb(100, 116, 139));

        WarframeLabel.Text = warframeAndSceneText;

        if (WorldChips.ItemsSource is not CycleStatusItem[] current || !current.SequenceEqual(cycles))
        {
            WorldChips.ItemsSource = cycles;
            UpdateDuviriRotation();
        }
        foreach (var cycle in cycles)
            cycle.RefreshCountdown();
    }

    private void UpdateDuviriRotation()
    {
        bool showDuviri = IsVisible && WorldChips.ItemsSource is CycleStatusItem[] cycles &&
            cycles.Any(cycle => cycle.NextStateName.Length > 0);

        DuviriMoodRotation.SetActive(DuviriMoodScroll, DuviriMoodRowHeight, showDuviri);
    }

    private void Bar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            try
            {
                _dragging = true;
                DragMove();
                RememberPosition(ActualWidth);
            }
            catch { }
            finally { _dragging = false; }
        }
    }

    private void ChatBtn_Click(object sender, RoutedEventArgs e) => RequestChat?.Invoke();
    private void OpenMainBtn_Click(object sender, RoutedEventArgs e) => RequestToggleMainWindow?.Invoke();
}

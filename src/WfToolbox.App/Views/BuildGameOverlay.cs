using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WfToolbox.App.Services;
using Brushes = System.Windows.Media.Brushes;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;
using Image = System.Windows.Controls.Image;

namespace WfToolbox.App.Views;

internal sealed class BuildGameOverlay : IDisposable
{
    private const int ReferenceWidth = BuildLayout.Width, ReferenceHeight = BuildLayout.Height;
    private const int CloseWidth = 116, CloseHeight = 42;
    private const int HintWidth = 196, HintHeight = 40;
    private const int ExtendedStyle = -20, NoActivate = 0x08000000, MouseTransparent = 0x20;
    private const uint NoActivatePosition = 0x0010;
    private static readonly IntPtr Topmost = new(-1);
    private static readonly SolidColorBrush PanelBrush = new(Color.FromArgb(224, 22, 31, 45));
    private static readonly SolidColorBrush EdgeBrush = new(Color.FromRgb(83, 119, 147));
    private static readonly SolidColorBrush DetailBrush = new(Color.FromRgb(142, 212, 232));
    private readonly Window _cards, _close;
    private readonly DispatcherTimer _timer;
    private readonly int _closeX, _closeY;
    private System.Drawing.Rectangle _lastClient;
    internal bool IsDisposed { get; private set; }

    internal BuildGameOverlay(IEnumerable<BuildSlot> slots, BuildLayout layout)
    {
        (_closeX, _closeY) = layout.CloseButtonOrigin;
        // The canvas uses reference pixels; WPF scales it to the physical client rectangle.
        var canvas = new Canvas { Width = ReferenceWidth, Height = ReferenceHeight };
        var cards = BuildSlot.Complete(slots);
        foreach (var target in layout.Slots)
        {
            var slot = cards[target.Position];
            if (string.IsNullOrWhiteSpace(slot.Name)) continue;
            var card = MakeCard(slot);
            Canvas.SetLeft(card, target.X - card.Width / 2);
            // Arcane centers anchor the emblem; mod centers anchor the middle of a taller card.
            int distanceFromCenter = slot.IsArcane ? 54 : 82;
            Canvas.SetTop(card, target.Y - distanceFromCenter - card.Height);
            canvas.Children.Add(card);
        }
        _cards = CreateWindow(new Viewbox { Stretch = Stretch.Fill, Child = canvas }, passThrough: true);

        var close = new Button { Content = "关闭配装", Focusable = false, Cursor = System.Windows.Input.Cursors.Hand,
            Width = CloseWidth, Height = CloseHeight, FontSize = 17, FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(Color.FromRgb(46, 29, 12)) };
        var border = new FrameworkElementFactory(typeof(Border), "CloseSurface");
        border.SetValue(Border.BackgroundProperty, new SolidColorBrush(Color.FromRgb(255, 207, 133)));
        border.SetValue(Border.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(84, 48, 21)));
        border.SetValue(Border.BorderThicknessProperty, new Thickness(2));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetValue(FrameworkElement.HorizontalAlignmentProperty, System.Windows.HorizontalAlignment.Center);
        content.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(content);
        var template = new ControlTemplate(typeof(Button)) { VisualTree = border };
        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BackgroundProperty, Brushes.White, "CloseSurface"));
        template.Triggers.Add(hover);
        close.Template = template;
        close.Click += (_, _) => Dispose();
        _close = CreateWindow(new Viewbox { Child = close }, passThrough: false);

        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(200) };
        _timer.Tick += (_, _) => Refresh();
        Refresh();
        _timer.Start();
    }

    private static Border MakeCard(BuildSlot slot)
    {
        var name = new TextBlock { Text = slot.Name, FontSize = 17, FontWeight = FontWeights.SemiBold,
            Foreground = Brushes.White, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        var meta = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center, Margin = new Thickness(0, 1, 0, 0) };
        TextBlock Detail(string text) => new() { Text = text, Foreground = DetailBrush, FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center };
        void Polarity(string label, BuildPolarity polarity)
        {
            meta.Children.Add(Detail(label + " "));
            meta.Children.Add(polarity.Icon is { } icon
                ? new Image { Source = new BitmapImage(new Uri(icon)), Width = 13, Height = 13, VerticalAlignment = VerticalAlignment.Center }
                : Detail(polarity.Mark));
        }
        meta.Children.Add(Detail(slot.RankLabel));
        if (!slot.IsArcane)
        {
            Polarity("　卡", slot.Native);
            Polarity("　槽", slot.SocketBadge);
        }
        var content = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        content.Children.Add(name);
        content.Children.Add(meta);
        return new Border { Width = HintWidth, Height = HintHeight, Padding = new Thickness(7, 1, 7, 1), BorderThickness = new Thickness(1),
            Background = PanelBrush, BorderBrush = EdgeBrush, CornerRadius = new CornerRadius(7), Child = content };
    }

    internal static Window CreateWindow(System.Windows.UIElement content, bool passThrough)
    {
        var window = new Window { WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent,
            ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false, Topmost = true,
            IsHitTestVisible = !passThrough, Content = content };
        window.SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(window).Handle;
            int style = GetWindowLong(handle, ExtendedStyle);
            SetWindowLong(handle, ExtendedStyle, style | NoActivate | (passThrough ? MouseTransparent : 0));
            if (!passThrough)
            {
                // Clicks on the independent close control must keep the game focused.
                HwndSource.FromHwnd(handle)?.AddHook(KeepGameFocus);
            }
        };
        return window;
    }

    private static IntPtr KeepGameFocus(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message != 0x0021) return IntPtr.Zero; // WM_MOUSEACTIVATE
        handled = true;
        return new IntPtr(3); // MA_NOACTIVATE
    }

    private void Refresh()
    {
        var game = WhisperAlertService.ForegroundGameWindow();
        var origin = new NativePoint();
        if (game == IntPtr.Zero || !GetClientRect(game, out var client) || client.Right <= 0 || client.Bottom <= 0 ||
            !ClientToScreen(game, ref origin))
        {
            if (_cards.IsVisible) { _close.Hide(); _cards.Hide(); }
            return;
        }

        var bounds = new System.Drawing.Rectangle(origin.X, origin.Y, client.Right, client.Bottom);
        if (_cards.IsVisible && _lastClient == bounds) return;
        _lastClient = bounds;
        int ScaleX(int x) => (int)Math.Round(x * (bounds.Width / (double)ReferenceWidth));
        int ScaleY(int y) => (int)Math.Round(y * (bounds.Height / (double)ReferenceHeight));
        Place(_cards, bounds.X, bounds.Y, bounds.Width, bounds.Height);
        Place(_close, bounds.X + ScaleX(_closeX), bounds.Y + ScaleY(_closeY), ScaleX(CloseWidth), ScaleY(CloseHeight));
    }

    private static void Place(Window window, int x, int y, int width, int height)
    {
        var handle = new WindowInteropHelper(window).EnsureHandle();
        SetWindowPos(handle, Topmost, x, y, width, height, NoActivatePosition);
        if (!window.IsVisible)
        {
            window.Show();
            SetWindowPos(handle, Topmost, x, y, width, height, NoActivatePosition);
        }
    }

    public void Dispose()
    {
        if (IsDisposed) return;
        IsDisposed = true;
        _timer.Stop();
        _close.Close();
        _cards.Close();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr window, out NativeRect rect);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr window, ref NativePoint point);
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr window, int index);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr window, int index, int style);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int cx, int cy, uint flags);
}

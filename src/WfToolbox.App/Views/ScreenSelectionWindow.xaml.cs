using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using WfToolbox.App.Services;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace WfToolbox.App.Views;

public partial class ScreenSelectionWindow : Window
{
    private System.Windows.Point _startPt;
    private bool _dragging;

    public Rectangle SelectedScreenRect { get; private set; }
    public bool Confirmed { get; private set; }

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);

    internal static Bitmap? SelectFrozen(bool rivenMode, out Rectangle rect, string? hint = null)
    {
        var desktop = System.Windows.Forms.SystemInformation.VirtualScreen;
        using var frame = LocalOcrService.CaptureScreenRegion(desktop);
        var window = new ScreenSelectionWindow(rivenMode, desktop, frame);
        if (hint != null) window.HintText.Text = hint;
        window.ShowDialog();
        rect = Rectangle.Intersect(desktop, window.SelectedScreenRect);
        window.Background = null;
        return window.Confirmed && !rect.IsEmpty ? CropFrozen(frame, desktop, rect) : null;
    }

    internal static Bitmap CropFrozen(Bitmap frame, Rectangle desktop, Rectangle rect)
    {
        rect.Offset(-desktop.X, -desktop.Y);
        return frame.Clone(rect, frame.PixelFormat);
    }

    private ScreenSelectionWindow(bool rivenMode, Rectangle desktop, Bitmap frame)
    {
        InitializeComponent();
        var pixels = frame.LockBits(new Rectangle(System.Drawing.Point.Empty, frame.Size),
            System.Drawing.Imaging.ImageLockMode.ReadOnly, frame.PixelFormat);
        try
        {
            var source = BitmapSource.Create(frame.Width, frame.Height, 96, 96, PixelFormats.Bgr32,
                null, pixels.Scan0, pixels.Stride * frame.Height, pixels.Stride);
            source.Freeze();
            Background = new ImageBrush(source) { Stretch = Stretch.Fill };
        }
        finally { frame.UnlockBits(pixels); }

        // Win32 的虚拟桌面坐标和截图均为物理像素，包括左侧副屏的负坐标。
        SourceInitialized += (_, _) => SetWindowPos(new WindowInteropHelper(this).Handle, IntPtr.Zero,
            desktop.Left, desktop.Top, desktop.Width, desktop.Height, 0x0004);

        if (rivenMode)
        {
            HintText.Text = "🔮 紫卡洗卡评级模式：请框选整张紫卡（含标题、词条与底部段位，ESC 取消）";
            SelectBox.Stroke = new SolidColorBrush(System.Windows.Media.Color.FromRgb(168, 85, 247));
            SelectBox.Fill = new SolidColorBrush(System.Windows.Media.Color.FromArgb(36, 168, 85, 247));
        }
    }

    private void Window_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Confirmed = false;
            Close();
        }
    }

    private void Canvas_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        Hint.Visibility = Visibility.Collapsed;
        _dragging = true;
        _startPt = e.GetPosition(SelectionCanvas);
        Canvas.SetLeft(SelectBox, _startPt.X);
        Canvas.SetTop(SelectBox, _startPt.Y);
        SelectBox.Width = 0;
        SelectBox.Height = 0;
        SelectBox.Visibility = Visibility.Visible;
        SelectionCanvas.CaptureMouse();
    }

    private void Canvas_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_dragging) return;
        var cur = e.GetPosition(SelectionCanvas);
        double x = Math.Min(_startPt.X, cur.X);
        double y = Math.Min(_startPt.Y, cur.Y);
        double w = Math.Abs(cur.X - _startPt.X);
        double h = Math.Abs(cur.Y - _startPt.Y);

        Canvas.SetLeft(SelectBox, x);
        Canvas.SetTop(SelectBox, y);
        SelectBox.Width = w;
        SelectBox.Height = h;
    }

    private void Canvas_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging) return;
        _dragging = false;
        SelectionCanvas.ReleaseMouseCapture();

        var cur = e.GetPosition(SelectionCanvas);
        double x = Math.Min(_startPt.X, cur.X);
        double y = Math.Min(_startPt.Y, cur.Y);
        double w = Math.Abs(cur.X - _startPt.X);
        double h = Math.Abs(cur.Y - _startPt.Y);

        if (w < 16 || h < 12)
        {
            Confirmed = false;
            Close();
            return;
        }

        // 转换为物理屏幕像素矩形
        var tl = PointToScreen(new System.Windows.Point(x, y));
        var br = PointToScreen(new System.Windows.Point(x + w, y + h));
        SelectedScreenRect = new Rectangle(
            (int)Math.Round(tl.X),
            (int)Math.Round(tl.Y),
            (int)Math.Round(br.X - tl.X),
            (int)Math.Round(br.Y - tl.Y));

        Confirmed = true;
        Close();
    }
}

using System.Drawing;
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

    public ScreenSelectionWindow(bool rivenMode)
    {
        InitializeComponent();
        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;
        Width = SystemParameters.VirtualScreenWidth;
        Height = SystemParameters.VirtualScreenHeight;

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

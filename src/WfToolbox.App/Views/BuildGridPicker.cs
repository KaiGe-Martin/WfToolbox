using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Rectangle = System.Windows.Shapes.Rectangle;
using Brush = System.Windows.Media.Brush;
using Point = System.Windows.Point;

namespace WfToolbox.App.Views;

internal sealed class BuildGridPicker : Window
{
    public System.Drawing.RectangleF Area { get; private set; }

    public BuildGridPicker(BitmapSource image, int rows, int columns)
    {
        Title = $"框住 {rows} 行 {columns} 列普通槽位的外沿";
        Width = Math.Min(SystemParameters.WorkArea.Width * .9, image.PixelWidth + 48);
        Height = Math.Min(SystemParameters.WorkArea.Height * .9, image.PixelHeight + 110);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = (Brush)FindResource("BgDeep");
        var panel = new DockPanel { Margin = new Thickness(8) };
        var confirm = new System.Windows.Controls.Button { Content = "使用选区", IsEnabled = false, Style = (Style)FindResource("PrimaryBtn"),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right, Margin = new Thickness(0,6,0,0) };
        confirm.Click += (_, _) => this.Accept();
        DockPanel.SetDock(confirm, Dock.Bottom); panel.Children.Add(confirm);
        var canvas = new Canvas { Width = image.PixelWidth, Height = image.PixelHeight, Cursor = System.Windows.Input.Cursors.Cross, ClipToBounds = true };
        canvas.Children.Add(new System.Windows.Controls.Image { Source = image, Width = canvas.Width, Height = canvas.Height });
        var outline = new Rectangle { Stroke = (Brush)FindResource("AccentCyan"), StrokeThickness = Math.Max(2,image.PixelWidth / 500.0),
            Fill = new SolidColorBrush(System.Windows.Media.Color.FromArgb(48,96,205,255)), IsHitTestVisible = false };
        canvas.Children.Add(outline);
        Point start = default;
        void Update(Point end)
        {
            var rect = new Rect(start, new Point(Math.Clamp(end.X,0,canvas.Width), Math.Clamp(end.Y,0,canvas.Height)));
            Canvas.SetLeft(outline,rect.X); Canvas.SetTop(outline,rect.Y); outline.Width = rect.Width; outline.Height = rect.Height;
            Area = new((float)rect.X,(float)rect.Y,(float)rect.Width,(float)rect.Height);
            confirm.IsEnabled = rect.Width >= 100 && rect.Height >= 40;
        }
        canvas.MouseLeftButtonDown += (_, e) => { start = e.GetPosition(canvas); canvas.CaptureMouse(); Update(start); };
        canvas.MouseMove += (_, e) => { if (canvas.IsMouseCaptured) Update(e.GetPosition(canvas)); };
        canvas.MouseLeftButtonUp += (_, e) => { if (canvas.IsMouseCaptured) { Update(e.GetPosition(canvas)); canvas.ReleaseMouseCapture(); } };
        panel.Children.Add(new Viewbox { Child = canvas }); Content = panel;
    }
}

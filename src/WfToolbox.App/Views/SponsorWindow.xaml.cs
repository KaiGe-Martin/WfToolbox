using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;

namespace WfToolbox.App.Views;

public partial class SponsorWindow : Window
{
    private readonly Action? _onHideSponsorButton;

    public SponsorWindow(Action? onHideSponsorButton = null)
    {
        InitializeComponent();
        _onHideSponsorButton = onHideSponsorButton;
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                if (ZoomOverlay.Visibility == Visibility.Visible)
                    ZoomOverlay.Visibility = Visibility.Collapsed;
                else
                    Close();
            }
        };
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left) DragMove();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void HideSponsorBtn_Click(object sender, RoutedEventArgs e)
    {
        _onHideSponsorButton?.Invoke();
        Close();
    }

    private void ZoomWeChat_Click(object sender, RoutedEventArgs e) => ShowZoom("微信赞赏 · 打开微信扫一扫", "pack://application:,,,/WfToolbox;component/Assets/Sponsor/wechat_qr.png");

    private void ZoomAlipay_Click(object sender, RoutedEventArgs e) => ShowZoom("支付宝 · 打开支付宝扫一扫", "pack://application:,,,/WfToolbox;component/Assets/Sponsor/alipay_qr.png");

    private void ShowZoom(string title, string packUri)
    {
        ZoomTitleText.Text = title;
        ZoomQrImage.Source = new BitmapImage(new Uri(packUri));
        ZoomOverlay.Visibility = Visibility.Visible;
    }

    private void CloseZoom_Click(object sender, MouseButtonEventArgs e) => ZoomOverlay.Visibility = Visibility.Collapsed;
}

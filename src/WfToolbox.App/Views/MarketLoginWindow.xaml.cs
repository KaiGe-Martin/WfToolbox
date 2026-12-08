using System.Windows;

namespace WfToolbox.App.Views;

public partial class MarketLoginWindow : Window
{
    private readonly MarketOrdersView _orders;
    public MarketLoginWindow(MarketOrdersView orders)
    {
        InitializeComponent();
        _orders = orders;
        Loaded += (_, _) => Email.Focus();
    }

    private async void Login_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(Email.Text) || Secret.Password.Length == 0)
        {
            Feedback.Text = "请输入市场账号的邮箱和密码。";
            return;
        }
        Submit.IsEnabled = false;
        Feedback.Text = "正在登录…";
        var login = _orders.SignInAsync(Email.Text.Trim(), Secret.Password);
        Secret.Clear();
        await login;
        if (!IsVisible) return;
        if (_orders.Connected) this.Accept();
        else { Submit.IsEnabled = true; Feedback.Text = _orders.StatusMessage; }
    }
}

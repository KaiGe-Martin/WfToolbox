using System.Windows;
using System.Windows.Input;
using System.Windows.Shell;

namespace WfToolbox.App.Views;

public partial class AppDialog : Window
{
    private AppDialog() => InitializeComponent();

    internal static void StyleWindow(Window window)
    {
        window.WindowStyle = WindowStyle.None;
        window.AllowsTransparency = true;
        window.Background = System.Windows.Media.Brushes.Transparent;
        window.Template = (System.Windows.Controls.ControlTemplate)window.FindResource("TitledDialog");
        WindowChrome.SetWindowChrome(window, new WindowChrome
        {
            CaptionHeight = 38, GlassFrameThickness = new Thickness(0),
            ResizeBorderThickness = new Thickness(window.ResizeMode == ResizeMode.NoResize ? 0 : 5),
            UseAeroCaptionButtons = false
        });
        window.CommandBindings.Add(new CommandBinding(SystemCommands.MinimizeWindowCommand, (_, _) => window.WindowState = WindowState.Minimized));
        window.CommandBindings.Add(new CommandBinding(SystemCommands.MaximizeWindowCommand, (_, _) =>
            window.WindowState = window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized));
        window.CommandBindings.Add(new CommandBinding(SystemCommands.CloseWindowCommand, (_, _) => window.Close()));
    }

    internal static MessageBoxResult Show(string message, string title = "WfToolbox") =>
        Show(null, message, title);

    internal static MessageBoxResult Show(Window? owner, string message, string title = "WfToolbox",
        MessageBoxButton buttons = MessageBoxButton.OK, MessageBoxImage image = MessageBoxImage.None,
        MessageBoxResult defaultResult = MessageBoxResult.None)
    {
        var dialog = new AppDialog { Title = title };
        if (owner?.IsVisible == true) dialog.Owner = owner;
        else
        {
            dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            dialog.ShowInTaskbar = true;
        }
        dialog.Heading.Text = title;
        dialog.Body.Text = message;
        if (image is MessageBoxImage.Warning or MessageBoxImage.Error)
            dialog.Heading.Foreground = (System.Windows.Media.Brush)dialog.FindResource("AccentGold");
        bool yesNo = buttons == MessageBoxButton.YesNo;
        if (buttons == MessageBoxButton.OK)
        {
            dialog.Cancel.Visibility = Visibility.Collapsed;
            dialog.Confirm.IsCancel = true;
        }
        bool negativeDefault = defaultResult == MessageBoxResult.No;
        dialog.Confirm.IsDefault = !negativeDefault;
        dialog.Cancel.IsDefault = negativeDefault;
        dialog.Loaded += (_, _) => (negativeDefault ? dialog.Cancel : dialog.Confirm).Focus();
        bool accepted = dialog.ShowDialog() == true;
        if (yesNo) return accepted ? MessageBoxResult.Yes : MessageBoxResult.No;
        return accepted || buttons == MessageBoxButton.OK ? MessageBoxResult.OK : MessageBoxResult.Cancel;
    }

    private void DragHeader(object sender, MouseButtonEventArgs e)
    {
        if (!e.Handled && e.LeftButton == MouseButtonState.Pressed) DragMove();
    }

    private void Accept(object sender, RoutedEventArgs e) => DialogResult = true;
    private void Dismiss(object sender, RoutedEventArgs e) => DialogResult = false;
}

using System.Windows;

namespace WfToolbox.App.Views;

public partial class QuickOrderDialog : Window
{
    internal bool GoOnline { get; private set; }

    internal QuickOrderDialog(string title, int price, int quantity, bool invisible)
    {
        InitializeComponent();
        ItemTitle.Text = title;
        Summary.Text = $"单价 {price:N0} 白金   ×   {quantity:N0} 件    合计 {(long)price * quantity:N0} 白金";
        if (!invisible) Notice.Visibility = PostOnly.Visibility = Visibility.Collapsed;
    }

    private void Confirm(object sender, RoutedEventArgs e)
    {
        GoOnline = sender != PostOnly && Notice.Visibility == Visibility.Visible;
        DialogResult = true;
    }
}

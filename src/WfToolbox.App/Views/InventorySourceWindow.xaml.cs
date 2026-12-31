using System.Windows;

namespace WfToolbox.App.Views;

public partial class InventorySourceWindow : Window
{
    public bool UseAlecaFrame => AlecaOption.IsChecked == true;

    public InventorySourceWindow(bool useAlecaFrame)
    {
        InitializeComponent();
        (useAlecaFrame ? AlecaOption : HelperOption).IsChecked = true;
    }

    private void Accept_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}

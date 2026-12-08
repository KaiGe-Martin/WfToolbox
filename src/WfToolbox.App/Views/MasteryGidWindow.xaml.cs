using System.Diagnostics;
using System.Windows;

namespace WfToolbox.App.Views;

public partial class MasteryGidWindow : Window
{
    public MasteryGidWindow() => InitializeComponent();
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
    private void Settings_Click(object sender, RoutedEventArgs e) => this.Accept();
    private void Website_Click(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo("https://www.warframe.com/") { UseShellExecute = true });
}

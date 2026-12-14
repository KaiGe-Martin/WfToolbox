using System.Windows;
using WfToolbox.App.Services;

namespace WfToolbox.App.Views;

public partial class UpdateWindow : Window
{
    internal bool Skip { get; private set; }

    internal UpdateWindow(UpdatePackage package, bool standalone)
    {
        InitializeComponent();
        Heading.Text = $"发现新版本 v{package.Version}";
        Edition.Text = $"当前 v{UpdatePackage.Current.ToString(3)}　·　{(standalone ? "独立版" : "轻量版")}　·　GitHub Releases";
        Notes.Text = package.Notes;
    }

    private void Install_Click(object sender, RoutedEventArgs e) => DialogResult = true;
    private void Skip_Click(object sender, RoutedEventArgs e) { Skip = true; DialogResult = false; }
}

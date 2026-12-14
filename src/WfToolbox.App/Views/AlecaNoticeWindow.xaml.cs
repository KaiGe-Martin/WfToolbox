using System.Diagnostics;
using System.Windows;

namespace WfToolbox.App.Views;

public partial class AlecaNoticeWindow : Window
{
    public AlecaNoticeWindow() => InitializeComponent();

    private void Website_Click(object sender, RoutedEventArgs e)
    {
        const string website = "https://alecaframe.com/";
        try
        {
            Process.Start(new ProcessStartInfo(website) { UseShellExecute = true });
            Close();
        }
        catch (System.ComponentModel.Win32Exception)
        {
            System.Windows.MessageBox.Show(this, $"无法打开浏览器，请手动访问 {website}", Title);
        }
    }
}

using System.Windows;

namespace WfToolbox.App.Views;

public partial class DeleteBuildWindow : Window
{
    public DeleteBuildWindow(string name)
    {
        InitializeComponent();
        Prompt.Text = $"永久删除「{name}」？";
        Loaded+=(_,_)=>CancelButton.Focus();
    }
    private void Cancel_Click(object sender,RoutedEventArgs e)=>Close();
    private void Delete_Click(object sender,RoutedEventArgs e)=>this.Accept();
}

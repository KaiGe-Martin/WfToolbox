using System.Windows;
using System.Windows.Documents;

namespace WfToolbox.App.Views;

public partial class DeleteBuildWindow : Window
{
    public DeleteBuildWindow(string name, bool sheetOnly = false)
    {
        InitializeComponent();
        Title = Heading.Text = sheetOnly ? $"移除{name}" : "删除整套配装";
        ConfirmButton.Content = sheetOnly ? "确认移除" : "永久删除";
        Prompt.Inlines.Add(sheetOnly ? "仅移除 " : "永久删除整套配装 ");
        var target = new Run($"「{name}」");
        target.SetResourceReference(Run.ForegroundProperty, sheetOnly ? "AccentCyan" : "AccentRed");
        Prompt.Inlines.Add(target);
        Prompt.Inlines.Add("？");
        if (sheetOnly) Description.Text = "会移除本组原图与卡槽。其他配卡、备注和紫卡属性均保留。";
        Loaded+=(_,_)=>CancelButton.Focus();
    }
    private void Cancel_Click(object sender,RoutedEventArgs e)=>Close();
    private void Delete_Click(object sender,RoutedEventArgs e)=>this.Accept();
}

using System.Windows;
using System.Windows.Input;
using WfToolbox.App.Services;

namespace WfToolbox.App.Views;

public partial class RelicDetailsWindow : Window
{
    public RelicDetailsWindow(IReadOnlyList<RelicNodeRow> sources)
    {
        InitializeComponent();
        BestSource.Content=sources[0];
        SourceRows.ItemsSource=sources;
        SourceArrow.Text=sources.Count>1 ? $"展开 {sources.Count} 处 ▴" : "";
        PreviewSource.IsEnabled=sources.Count>1;
        PreviewSource.ToolTip=sources.Count>1 ? $"点击展开或收起全部 {sources.Count} 个出处" : null;
        PreviewKeyDown+=(_,e)=>{ if (e.Key==Key.Escape) Close(); };
    }
    private void Source_Click(object sender,RoutedEventArgs e)
    {
        SourceScroller.Visibility=SourceScroller.IsVisible ? Visibility.Collapsed : Visibility.Visible;
        SourceArrow.Text=SourceScroller.Visibility==Visibility.Visible ? "收起 ▾" : $"展开 {SourceRows.Items.Count} 处 ▴";
        SourceScroller.ScrollToTop();
    }
    private void Header_Down(object sender,MouseButtonEventArgs e) { if (e.LeftButton==MouseButtonState.Pressed) DragMove(); }
    private void Close_Click(object sender,RoutedEventArgs e)=>Close();
}

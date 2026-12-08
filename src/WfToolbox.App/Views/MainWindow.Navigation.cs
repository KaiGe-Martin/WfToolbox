using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using WfToolbox.App.Models;
using Button = System.Windows.Controls.Button;
using Point = System.Windows.Point;
using DragEventArgs = System.Windows.DragEventArgs;

namespace WfToolbox.App.Views;

public partial class MainWindow
{
    private const string NavDragFormat = "WfToolbox.Navigation";
    private Button? _heldNav;
    private Point _navDown;
    private long _navDownTime;

    private void InitNavigationOrder()
    {
        var original = NavigationItems.Children.Cast<UIElement>().ToArray();
        var buttons=original.OfType<Button>().ToDictionary(b=>b.Name);
        var defaults=new Dictionary<string,List<string>>();
        var group="";
        foreach (var entry in original)
        {
            if (entry is TextBlock title) { group=title.Text; defaults[group]=[]; continue; }
            if (entry is not Button b) continue;
            defaults[group].Add(b.Name);
            var parts=((string)b.Content).Split("   ",2);
            var content=new StackPanel { Orientation=System.Windows.Controls.Orientation.Horizontal,IsHitTestVisible=false };
            content.Children.Add(new TextBlock {Text=parts[0], Width=23,TextAlignment=TextAlignment.Center,VerticalAlignment=VerticalAlignment.Center});
            content.Children.Add(new TextBlock {Text=parts[^1],Margin=new Thickness(5,0,0,0),VerticalAlignment=VerticalAlignment.Center});
            b.Content=content;
            b.PreviewMouseLeftButtonDown+=(_,e)=>{ _heldNav=b; _navDown=e.GetPosition(NavigationItems); _navDownTime=Stopwatch.GetTimestamp(); };
            b.PreviewMouseLeftButtonUp+=(_,_)=>_heldNav=null;
            b.PreviewMouseMove+=(_,e)=>
            {
                if (_heldNav!=b || e.LeftButton!=MouseButtonState.Pressed || Stopwatch.GetElapsedTime(_navDownTime).TotalMilliseconds<400 ||
                    (e.GetPosition(NavigationItems)-_navDown).Length<SystemParameters.MinimumVerticalDragDistance) return;
                _heldNav=null;
                b.ReleaseMouseCapture();
                System.Windows.DragDrop.DoDragDrop(b,new System.Windows.DataObject(NavDragFormat,b.Name),System.Windows.DragDropEffects.Move);
                e.Handled=true;
            };
        }
        var assigned=new HashSet<string>();
        var byGroup=defaults.Keys.ToDictionary(k=>k,k=>new List<string>());
        foreach (var key in defaults.Keys)
            if (_settings.NavigationGroups.TryGetValue(key,out var saved))
                foreach(var id in saved.Where(buttons.ContainsKey)) if(assigned.Add(id)) byGroup[key].Add(id);
        if (!assigned.Contains(nameof(NavPlannerBtn)))
            foreach (var ids in byGroup.Values)
                if (ids.IndexOf(nameof(NavInventoryBtn)) is var pos && pos>=0)
                { ids.Insert(pos+1,nameof(NavPlannerBtn)); assigned.Add(nameof(NavPlannerBtn)); break; }
        foreach(var (key,ids) in defaults) foreach(var id in ids) if(assigned.Add(id)) byGroup[key].Add(id);
        NavigationItems.Children.Clear();
        foreach(var header in original.OfType<TextBlock>())
        {
            NavigationItems.Children.Add(header);
            foreach(var id in byGroup[header.Text]) NavigationItems.Children.Add(buttons[id]);
        }
        NavigationItems.PreviewDragOver+=(_,e)=>
        {
            if (!e.Data.GetDataPresent(NavDragFormat)) return;
            e.Effects=System.Windows.DragDropEffects.Move; e.Handled=true;
        };
        NavigationItems.Drop+=NavDrop;
        foreach (var page in new[] { Page12, Page11, Page14 })
            page.SizeChanged += (_, e) => { if (e.WidthChanged && page.IsVisible) RefreshTaskPages(force: true); };
        SettingsTabs.SelectionChanged += (_,e)=>
        {
            if (e.OriginalSource != SettingsTabs) return;
            if (SettingsTabs.SelectedItem is TabItem tab) tab.BringIntoView();
            if (CircuitWatchTab.IsSelected) BuildCircuitChoices();
            if (StandingWatchTab.IsSelected) RefreshStandingSettings();
        };
        BuildCircuitChoices();
    }

    private void NavDrop(object sender,DragEventArgs e)
    {
        if(e.Data.GetData(NavDragFormat) is not string id || FindName(id) is not Button source ||
            !NavigationItems.Children.Contains(source)) return;
        var target=e.OriginalSource as DependencyObject;
        while (target != null)
        {
            var parent = target is FrameworkContentElement content ? content.Parent : VisualTreeHelper.GetParent(target);
            if (parent == NavigationItems) break;
            target = parent;
        }
        if(target is not FrameworkElement row || row==source) return;
        bool after=row is TextBlock || e.GetPosition(row).Y>=row.ActualHeight/2;
        MoveNavRow(source,row,after);
        e.Handled=true;
    }

    private void MoveNavRow(Button source,FrameworkElement row,bool after)
    {
        NavigationItems.Children.Remove(source);
        NavigationItems.Children.Insert(NavigationItems.Children.IndexOf(row)+(after?1:0),source);
        var groups=new Dictionary<string,List<string>>();
        string group="";
        foreach(var item in NavigationItems.Children)
        {
            if(item is TextBlock label){group=label.Text;groups[group]=[];}
            if(item is Button b) groups[group].Add(b.Name);
        }
        _settings.NavigationGroups=groups;
        AppPaths.SaveSettings(_settings);
    }
}

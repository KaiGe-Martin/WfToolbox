using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using WfToolbox.App.Models;
using Button = System.Windows.Controls.Button;
using Point = System.Windows.Point;
using DragEventArgs = System.Windows.DragEventArgs;

namespace WfToolbox.App.Views;

public partial class MainWindow
{
    private const string NavDragFormat = "WfToolbox.Navigation";
    private const int WmAppCommand = 0x0319;
    private const int AppCommandBrowserBackward = 1;
    private const int AppCommandBrowserForward = 2;
    private const int MaxNavHistory = 50;

    private readonly record struct NavHistoryEntry(int TabIndex, string? WikiQuery);
    private readonly List<NavHistoryEntry> _navBackStack = new();
    private readonly List<NavHistoryEntry> _navForwardStack = new();
    private bool _isNavigatingHistory;
    private bool _suppressNextAppCommand;
    private string? _currentWikiArticleName;

    private Button? _heldNav;
    private Point _navDown;
    private long _navDownTime;

    private void InitNavigationHistory()
    {
        PreviewMouseDown += (_, e) =>
        {
            if (e.ChangedButton == MouseButton.XButton1)
            {
                _suppressNextAppCommand = true;
                if (NavigateBack())
                    e.Handled = true;
            }
            else if (e.ChangedButton == MouseButton.XButton2)
            {
                _suppressNextAppCommand = true;
                if (NavigateForward())
                    e.Handled = true;
            }
        };

        PreviewMouseUp += (_, e) =>
        {
            if (e.ChangedButton is MouseButton.XButton1 or MouseButton.XButton2)
                e.Handled = true;
        };

        PreviewKeyDown += (_, e) =>
        {
            if (Keyboard.Modifiers != ModifierKeys.Alt) return;
            if (e.SystemKey == Key.Left && NavigateBack())
                e.Handled = true;
            else if (e.SystemKey == Key.Right && NavigateForward())
                e.Handled = true;
        };

        SourceInitialized += (_, _) =>
        {
            if (PresentationSource.FromVisual(this) is HwndSource source)
                source.AddHook(NavAppCommandHook);
        };
    }

    private IntPtr NavAppCommandHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmAppCommand)
        {
            int cmd = (int)((lParam.ToInt64() >> 16) & 0x0FFF);
            if (cmd is AppCommandBrowserBackward or AppCommandBrowserForward)
            {
                // Windows 在松开鼠标侧键（WM_XBUTTONUP）后会自动补发 WM_APPCOMMAND，
                // 若按下阶段已通过 PreviewMouseDown 执行过跳转，这里直接吞掉防止一次点击退两步。
                if (_suppressNextAppCommand)
                {
                    _suppressNextAppCommand = false;
                    handled = true;
                    return IntPtr.Zero;
                }

                bool moved = cmd == AppCommandBrowserBackward ? NavigateBack() : NavigateForward();
                if (moved)
                    handled = true;
            }
        }
        return IntPtr.Zero;
    }

    private NavHistoryEntry CaptureCurrentNavEntry()
    {
        string? wikiQuery = _activeTabIndex == 2
            ? (_currentWikiArticleName ?? DropArticle.Current?.NameZh ?? DropCodexInput.Text?.Trim())
            : null;
        return new NavHistoryEntry(_activeTabIndex, string.IsNullOrWhiteSpace(wikiQuery) ? null : wikiQuery);
    }

    private void RecordWikiArticleTransition(string newArticleName)
    {
        if (!_isNavigatingHistory &&
            _activeTabIndex == 2 &&
            !string.IsNullOrWhiteSpace(_currentWikiArticleName) &&
            !string.Equals(_currentWikiArticleName, newArticleName, StringComparison.OrdinalIgnoreCase))
        {
            PushBackHistory(new NavHistoryEntry(2, _currentWikiArticleName));
        }
        _currentWikiArticleName = newArticleName;
    }

    private void PushBackHistory(NavHistoryEntry entry)
    {
        if (_isNavigatingHistory || entry.TabIndex < 0) return;
        if (_navBackStack.Count > 0 && _navBackStack[^1] == entry) return;
        _navBackStack.Add(entry);
        if (_navBackStack.Count > MaxNavHistory)
            _navBackStack.RemoveAt(0);
        _navForwardStack.Clear();
    }

    public bool NavigateBack()
    {
        if (_navBackStack.Count == 0) return false;
        var current = CaptureCurrentNavEntry();
        var target = _navBackStack[^1];
        _navBackStack.RemoveAt(_navBackStack.Count - 1);
        if (current.TabIndex >= 0 && (_navForwardStack.Count == 0 || _navForwardStack[^1] != current))
            _navForwardStack.Add(current);
        RestoreNavEntry(target);
        return true;
    }

    public bool NavigateForward()
    {
        if (_navForwardStack.Count == 0) return false;
        var current = CaptureCurrentNavEntry();
        var target = _navForwardStack[^1];
        _navForwardStack.RemoveAt(_navForwardStack.Count - 1);
        if (current.TabIndex >= 0 && (_navBackStack.Count == 0 || _navBackStack[^1] != current))
            _navBackStack.Add(current);
        RestoreNavEntry(target);
        return true;
    }

    private void RestoreNavEntry(NavHistoryEntry entry)
    {
        _isNavigatingHistory = true;
        try
        {
            SwitchToTab(entry.TabIndex);
            if (entry.TabIndex == 2 && !string.IsNullOrWhiteSpace(entry.WikiQuery))
            {
                _codexPageInitialized = true;
                DropCodexInput.Text = entry.WikiQuery;
                StopFilter(DropCodexInput);
                var exact = _dropCodex.FindExact(entry.WikiQuery) ?? _dropCodex.Search(entry.WikiQuery, 1).FirstOrDefault();
                if (exact != null)
                    CommitDropCandidate(exact);
                else
                    RefreshDropCodexSearch();
            }
        }
        finally
        {
            _isNavigatingHistory = false;
        }
    }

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
            content.Children.Add(new TextBlock {Text=parts[0], FontFamily=(System.Windows.Media.FontFamily)FindResource("FluentIcons"), FontSize=15, Width=23,TextAlignment=TextAlignment.Center,VerticalAlignment=VerticalAlignment.Center});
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
        if (!assigned.Contains(nameof(NavCraftPlannerBtn)))
            foreach (var ids in byGroup.Values)
                if (ids.IndexOf(nameof(NavMasteryBtn)) is var pos && pos >= 0)
                { ids.Insert(pos + 1, nameof(NavCraftPlannerBtn)); assigned.Add(nameof(NavCraftPlannerBtn)); break; }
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

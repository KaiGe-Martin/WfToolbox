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
            if (e.Key == Key.Escape && WorldWatchEditor.IsVisible)
            {
                SetWorldWatchOpen(false);
                e.Handled = true;
                return;
            }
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

    private System.Windows.Threading.DispatcherTimer? _taskResizeTimer;

    private void InitNavigationOrder()
    {
        _taskResizeTimer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(55)
        };
        _taskResizeTimer.Tick += (_, _) =>
        {
            _taskResizeTimer.Stop();
            RefreshTaskPages(force: false);
        };
        foreach (var page in new FrameworkElement[] { Page12, Page11, Page14 })
            page.SizeChanged += (_, e) =>
            {
                if (!e.WidthChanged || !page.IsVisible) return;
                if (e.PreviousSize.Width <= 0)
                    RefreshTaskPages(force: false);
                else
                {
                    _taskResizeTimer.Stop();
                    _taskResizeTimer.Start();
                }
            };
        SettingsTabs.SelectionChanged += (_, e) =>
        {
            if (e.OriginalSource != SettingsTabs) return;
            if (SettingsTabs.SelectedItem is TabItem tab) tab.BringIntoView();
            if (CircuitWatchTab.IsSelected) BuildCircuitChoices();
            if (StandingWatchTab.IsSelected) RefreshStandingSettings();
        };
        BuildCircuitChoices();
    }
}

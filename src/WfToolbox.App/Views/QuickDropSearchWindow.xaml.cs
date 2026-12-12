using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using WfToolbox.App.Models;
using WfToolbox.App.Services;

namespace WfToolbox.App.Views;

public partial class QuickDropSearchWindow : Window
{
    private const uint MoveWithoutActivation = 0x0015; // NOSIZE | NOZORDER | NOACTIVATE
    private readonly AppSettings _settings;
    private readonly DropCodexService _codex;

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr handle, IntPtr insertAfter, int x, int y, int width, int height, uint flags);

    private readonly System.Windows.Threading.DispatcherTimer _filterTimer = new(System.Windows.Threading.DispatcherPriority.Background)
        { Interval = TimeSpan.FromMilliseconds(180) };

    public QuickDropSearchWindow(
        AppSettings settings,
        DropCodexService codex,
        MarketService? market = null,
        LocalInventoryService? inventory = null,
        ItemVisualService? visuals = null,
        Action<MarketItemEntry>? onTrade = null)
    {
        InitializeComponent();
        _settings = settings;
        _codex = codex;
        _codex.Ready += () => Dispatcher.InvokeAsync(RefreshQuery);
        Article.AttachServices(market, inventory, visuals, onTrade == null ? null : item =>
        {
            Hide();
            onTrade(item);
        });
        _filterTimer.Tick += (_, _) => RefreshQuery();
        Article.LinkOpened += () => CandidatesList.Visibility = Visibility.Collapsed;
    }

    public void TogglePopup()
    {
        if (IsVisible)
        {
            Hide();
            return;
        }

        var saved = _settings.QuickDropSearchPosition;
        if (saved == null || !System.Windows.Forms.Screen.AllScreens.Any(screen => screen.WorkingArea.Contains(saved.X + 32, saved.Y + 32)))
        {
            saved = null;
            Left = (SystemParameters.PrimaryScreenWidth - Width) / 2.0;
            Top = Math.Max(80, SystemParameters.PrimaryScreenHeight * 0.14);
        }

        Show();
        if (saved != null)
            SetWindowPos(new WindowInteropHelper(this).Handle, IntPtr.Zero, saved.X, saved.Y, 0, 0, MoveWithoutActivation);
        Activate();
        QueryBox.Focus();
        QueryBox.SelectAll();
    }

    private void DragHandle_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        var before = PointToScreen(new System.Windows.Point());
        DragMove();
        var after = PointToScreen(new System.Windows.Point());
        if (after == before) return;
        _settings.QuickDropSearchPosition = new((int)after.X, (int)after.Y);
        AppPaths.SaveSettings(_settings);
    }

    private void QueryBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        _filterTimer.Stop();
        _filterTimer.Start();
    }

    private void RefreshQuery()
    {
        _filterTimer.Stop();
        var q = QueryBox.Text.Trim();
        CandidatesList.ItemsSource = null;
        if (string.IsNullOrEmpty(q))
        {
            CandidatesList.Visibility = Visibility.Collapsed;
            Article.ShowMessage("");
            ResultPanel.Visibility = Visibility.Collapsed;
            return;
        }

        if (!_codex.IsLoaded)
        {
            CandidatesList.Visibility = Visibility.Collapsed;
            ResultPanel.Visibility = Visibility.Visible;
            Article.ShowMessage("正在加载离线百科，完成后将自动查询。");
            return;
        }
        var hits = _codex.Search(q, 18);
        if (hits.Count == 0)
        {
            CandidatesList.Visibility = Visibility.Collapsed;
            ResultPanel.Visibility = Visibility.Visible;
            Article.ShowMessage($"本地暂无「{q}」的记录。可按 Ctrl+W 用原词搜索灰机 Wiki。");
            return;
        }

        CandidatesList.ItemsSource = hits;
        CandidatesList.SelectedIndex = 0;
        CandidatesList.Visibility = hits.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void DisplayEntry(DropCodexEntry entry)
    {
        Article.ShowEntry(entry, _codex);
        ResultPanel.Visibility = Visibility.Visible;
    }

    private void CandidatesList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CandidatesList.SelectedItem is DropCodexEntry entry)
            DisplayEntry(entry);
    }

    private void CandidatesList_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source &&
            ItemsControl.ContainerFromElement(CandidatesList, source) is ListBoxItem { Content: DropCodexEntry entry })
            CommitCandidate(entry);
    }

    private void CommitCandidate(DropCodexEntry entry)
    {
        QueryBox.Text = entry.NameZh;
        _filterTimer.Stop();
        QueryBox.CaretIndex = QueryBox.Text.Length;
        DisplayEntry(entry);
        CandidatesList.Visibility = Visibility.Collapsed;
    }

    private void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Hide();
            return;
        }

        if (_filterTimer.IsEnabled && e.Key is Key.W or Key.Enter or Key.Up or Key.Down) RefreshQuery();

        if (e.Key == Key.W && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
        {
            e.Handled = true;
            OpenCurrentInWiki();
            return;
        }

        if (Keyboard.FocusedElement is System.Windows.Documents.Hyperlink or System.Windows.Controls.Primitives.ButtonBase) return;
        if (e.Key == Key.Down && CandidatesList.Items.Count > 0)
        {
            e.Handled = true;
            CandidatesList.Visibility = Visibility.Visible;
            CandidatesList.SelectedIndex = Math.Min(CandidatesList.Items.Count - 1, CandidatesList.SelectedIndex + 1);
            CandidatesList.ScrollIntoView(CandidatesList.SelectedItem);
            return;
        }

        if (e.Key == Key.Up && CandidatesList.Items.Count > 0)
        {
            e.Handled = true;
            CandidatesList.SelectedIndex = Math.Max(0, CandidatesList.SelectedIndex - 1);
            CandidatesList.ScrollIntoView(CandidatesList.SelectedItem);
            return;
        }

        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            if (CandidatesList.SelectedItem is DropCodexEntry sel)
            {
                CommitCandidate(sel);
            }
            else if (!string.IsNullOrWhiteSpace(QueryBox.Text))
            {
                var top = _codex.Search(QueryBox.Text, 1).FirstOrDefault();
                if (top != null)
                    DisplayEntry(top);
            }
        }
    }

    private void WikiBtn_Click(object sender, RoutedEventArgs e) => OpenCurrentInWiki();

    private void OpenCurrentInWiki()
    {
        var kw = Article.FollowingLink ? Article.Current!.NameZh : QueryBox.Text;
        DropCodexService.OpenInHuijiWiki(kw, kw == Article.Current?.NameZh);
        Hide();
    }

    private void Window_Deactivated(object sender, EventArgs e)
    {
        if (IsVisible)
            Hide();
    }
}

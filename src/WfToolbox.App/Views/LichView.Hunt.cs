using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using WfToolbox.App.Services;
using WfToolbox.App.Models;
using Brush = System.Windows.Media.Brush;

namespace WfToolbox.App.Views;

public partial class LichView
{
    private Round Kuva => _rounds[0];
    internal AppSettings? HuntSettings { get; init; }
    private Window? _huntWindow;
    private readonly DispatcherTimer _huntFocus = new();

    private void InitHunt()
    {
        _huntFocus.Interval = TimeSpan.FromMilliseconds(300);
        _huntFocus.Tick += (_, _) => RefreshHuntVisibility();
    }

    private void HuntChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        Kuva.Hunting = Hunting.IsChecked == true;
        HideHunt();
        UpdateHuntNote();
        WriteRounds();
    }

    private void ClearHunt(object sender, RoutedEventArgs e)
    {
        Kuva.Seen.Clear();
        UpdateHuntNote();
        WriteRounds();
    }

    private IEnumerable<MasteryCatalogItem> KuvaItems => _catalog.Where(w => w.NameZh.StartsWith("赤毒·", StringComparison.Ordinal));
    private string HuntProgress()
    {
        int count = KuvaItems.Count();
        return $"本轮已见 {Kuva.Seen.Count}/{count} 把 · 估计剩余 {Math.Max(0, count - Kuva.Seen.Count)} 把";
    }

    private void UpdateHuntNote()
    {
        HuntNote.Text = Kuva.Hunting ? HuntProgress() + "，仅供参考" : "开启后提醒幼体出现，击杀后请在游戏内查看武器。";
    }

    internal void StopHunt()
    {
        HideHunt();
        if (!Kuva.Hunting && Kuva.Seen.Count == 0) return;
        Kuva.Hunting = false;
        Hunting.IsChecked = false;
        Kuva.Seen.Clear();
        UpdateHuntNote();
        WriteRounds();
    }

    internal void OnHunt(HuntEvent ev, string? frame)
    {
        if (ev.Stage == HuntStage.Close) { HideHunt(); return; }
        if (!Kuva.Hunting) return;
        var item = KuvaItems.FirstOrDefault(w => w.UniqueName == ev.Weapon);
        if (ev.Stage == HuntStage.Complete)
        {
            if (item != null && Kuva.Seen.Add(item.UniqueName))
            {
                UpdateHuntNote();
                WriteRounds();
            }
            return;
        }
        var goal = KuvaItems.FirstOrDefault(w => w.UniqueName == Kuva.Target);
        var target = goal?.NameZh ?? "赤毒武器";
        var current = $"预计 · {frame ?? "战甲待确认"} · {KuvaHuntLog.Element(frame) ?? "属性待确认"}";
        var recommendation = goal == null ? null : WeaponElement.For(goal.NameEn)?.Element;
        string source = recommendation == null ? current : $"{current}    社区推荐 · {recommendation}";
        bool ready = ev.Stage == HuntStage.Ready;
        ShowHunt(ready ? "赤毒狩猎" : "玄骸已生成，请击杀后查看武器", target, source,
            ready ? "留意闪灯，随后快速击杀敌人。" : "靠近倒地的幼体，确认武器后再按 X 处决。",
            ready ? "AccentCyan" : "AccentGreen");
    }

    private void HideHunt()
    {
        if (_overlay == null && _prompt == null) _huntFocus.Stop();
        _huntWindow?.Close();
        _huntWindow = null;
    }

    private void ShowHunt(string title, string name, string source, string hint, string accent)
    {
        var card = BuildHuntCard(title, name, source, hint, accent);
        if (_huntWindow == null) _huntWindow = CreateHuntWindow(card);
        else _huntWindow.Content = card;
        _huntFocus.Start();
        RefreshHuntVisibility();
    }

    private void RefreshHuntVisibility()
    {
        var foreground = WhisperAlertService.IsWarframeOrToolboxInForeground();
        if (_overlay != null && _mode != 2)
        {
            if (!foreground && _overlay.IsVisible) _overlay.Hide();
            else if (foreground && !_overlay.IsVisible) _overlay.Show();
        }
        if (_prompt != null && _promptMode != 2)
        {
            if (!foreground && _prompt.IsVisible) _prompt.Hide();
            else if (foreground && !_prompt.IsVisible) _prompt.Show();
        }
        if (_huntWindow is not { } window) return;
        if (!foreground)
        {
            if (window.IsVisible) window.Hide();
            return;
        }
        if (window.IsVisible) return;
        if (!double.IsFinite(window.Left)) PositionHuntWindow(window);
        window.Show();
    }

    private void PositionHuntWindow(Window window, bool decrypt = false)
    {
        var hwnd = WhisperAlertService.ForegroundGameWindow();
        if (hwnd == IntPtr.Zero && System.Windows.Application.Current.MainWindow is Window main)
            hwnd = new System.Windows.Interop.WindowInteropHelper(main).Handle;
        var screen = Screen.FromHandle(hwnd);
        new System.Windows.Interop.WindowInteropHelper(window).EnsureHandle();
        var scale = System.Windows.Media.VisualTreeHelper.GetDpi(window);
        var left = decrypt ? HuntSettings?.DecryptLeft ?? HuntSettings?.HuntLeft : HuntSettings?.HuntLeft;
        var top = decrypt ? HuntSettings?.DecryptTop ?? HuntSettings?.HuntTop : HuntSettings?.HuntTop;
        if (left is double x && top is double y && Screen.AllScreens.Any(s =>
            s.WorkingArea.Contains((int)((x + window.Width / 2) * scale.DpiScaleX), (int)((y + 18) * scale.DpiScaleY))))
        {
            window.Left = x;
            window.Top = y;
        }
        else
        {
            window.Left = screen.WorkingArea.Right / scale.DpiScaleX - window.Width - 24;
            window.Top = screen.WorkingArea.Top / scale.DpiScaleY + 100;
        }
    }

    private Window CreateHuntWindow(Border card)
    {
        var window = BuildGameOverlay.CreateWindow(card, passThrough: false);
        window.Width = 362;
        window.FontFamily = FontFamily;
        window.SizeToContent = SizeToContent.Height;
        EnableDrag(window);
        return window;
    }

    private void EnableDrag(Window window)
    {
        window.MouseLeftButtonDown += (_, e) =>
        {
            if (e.LeftButton != System.Windows.Input.MouseButtonState.Pressed) return;
            try { window.DragMove(); }
            catch (InvalidOperationException) { return; }
            if (HuntSettings == null) return;
            if (window == _overlay)
            {
                HuntSettings.DecryptLeft = window.Left;
                HuntSettings.DecryptTop = window.Top;
            }
            else if (window == _huntWindow)
            {
                HuntSettings.HuntLeft = window.Left;
                HuntSettings.HuntTop = window.Top;
            }
            else return;
            try { AppPaths.SaveSettings(HuntSettings); }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
            { Error.Text = "狩猎浮窗位置未能保存到本机。"; }
        };
    }

    private Border BuildHuntCard(string title, string name, string source, string hint, string accent)
    {
        var panel = new StackPanel();
        void Line(string content, string color, int size) => panel.Children.Add(new TextBlock
        {
            Text = content, Foreground = (Brush)FindResource(color), FontSize = size,
            FontWeight = size >= 14 ? FontWeights.Bold : FontWeights.Normal,
            Margin = new Thickness(0, 2, 0, 2), TextWrapping = TextWrapping.Wrap
        });
        Line(title, accent, 14);
        Line(name, "AccentGold", 18);
        Line(source, "TextPrimary", 13);
        Line(hint, accent, 14);
        Line(HuntProgress(), "TextSecondary", 12);
        return new Border { Style = (Style)FindResource("CardBox"), Child = panel, BorderBrush = (Brush)FindResource(accent) };
    }
}

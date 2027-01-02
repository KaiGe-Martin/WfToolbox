using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using WfToolbox.App.Models;
using WfToolbox.App.Services;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;
using Cursors = System.Windows.Input.Cursors;
using Image = System.Windows.Controls.Image;
using Orientation = System.Windows.Controls.Orientation;

namespace WfToolbox.App.Views;

public partial class OverlayToastWindow : Window
{
    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hwnd, int index);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hwnd, int index, int newStyle);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr handle, out NativeRect rect);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr handle, IntPtr after, int x, int y, int width, int height, uint flags);

    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const int MaxSimultaneousCards = 4;

    private readonly AppSettings? _settings;
    private readonly List<ToastCardEntry> _cards = new();
    private bool _anchoredToSelection;
    private bool _isDragging;

    private sealed class ToastCardEntry
    {
        public required Border Root { get; init; }
        public required DispatcherTimer Timer { get; init; }
        public required string DedupKey { get; init; }
        public bool IsClosing { get; set; }
    }

    public OverlayToastWindow(AppSettings? settings = null)
    {
        _settings = settings;
        InitializeComponent();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        var style = GetWindowLong(hwnd, GWL_EXSTYLE);
        SetWindowLong(hwnd, GWL_EXSTYLE, style | WS_EX_NOACTIVATE);
    }

    public void ShowResult(
        string title,
        string body,
        double screenX,
        double screenY,
        string? whisperCmd = null,
        string accentHex = "#38BDF8",
        int autoHideSeconds = 9,
        string? copyButtonLabel = null,
        string? primaryActionLabel = null,
        Action? onPrimaryAction = null,
        System.Drawing.Rectangle? selection = null)
    {
        var bodyBlock = CreateBodyBlock();
        bodyBlock.Text = body;
        AddToastCard(title, bodyBlock, $"{title}|{body}", screenX, screenY, whisperCmd, accentHex,
            autoHideSeconds, copyButtonLabel, primaryActionLabel, onPrimaryAction, selection);
    }

    internal Action<MarketWhisper> ShowWhisper(string title, string body, string sender, double x, double y, MarketWhisper? initial = null)
    {
        var block = CreateBodyBlock();
        block.Text = body;
        void Fill(MarketWhisper trade)
        {
            block.Inlines.Clear();
            block.Inlines.Add(new Run(trade.Buying ? "对方想买  " : "对方想卖  ") { Foreground = (Brush)FindResource("AccentCyan") });
            block.Inlines.Add(new Run($"{trade.Item.NameZh} ×{trade.Quantity}") { FontSize = 15, FontWeight = FontWeights.Bold });
            block.Inlines.Add(new LineBreak());
            block.Inlines.Add(new Run($"消息报价  {trade.Platinum} 白金") { Foreground = (Brush)FindResource("AccentGold"), FontWeight = FontWeights.Bold });
            if (trade.Rank.HasValue) block.Inlines.Add(new Run($"  ·  等级 {trade.Rank}"));
            block.Inlines.Add(new Run("  ·  识图参考") { Foreground = (Brush)FindResource("TextSecondary") });
        }
        if (initial != null) Fill(initial);
        AddToastCard(title, block, $"{title}|{body}", x, y, $"/invite {sender}", "#10B981", 20,
            $"📋 复制 /invite {sender}", "🎮 切回游戏", WhisperAlertService.BringWarframeToForeground, null);
        return trade =>
        {
            if (!block.IsLoaded || _anchoredToSelection) return;
            Fill(trade);
            UpdateLayout();
            if (!_isDragging) RepositionWindow(null);
        };
    }

    internal void ShowScreenQuotes(
        IReadOnlyList<(string Label, MarketItemEntry Item, MarketPriceResult? Price, string? SourceSummary, ScreenRelic[] Relics)> quotes,
        System.Drawing.Rectangle selection,
        string? whisperCmd,
        Action? onOpenWiki = null,
        string? headerActionLabel = null,
        string? headerActionTooltip = null,
        Func<Task<(bool Ok, string Message)>>? onHeaderAction = null)
    {
        var bodyBlock = CreateBodyBlock();
        foreach (var (label, item, price, sourceSummary, relics) in quotes)
        {
            if (bodyBlock.Inlines.Count > 0) bodyBlock.Inlines.Add(new LineBreak());
            bodyBlock.Inlines.Add(new Run(label));
            bodyBlock.Inlines.Add(new LineBreak());
            bodyBlock.Inlines.Add(new Run("→  "));
            AppendCurrencyIcon(bodyBlock, "IconPlatinum", "白金");

            var available = price is { LowestPlatinum: > 0 } ? price : null;
            bodyBlock.Inlines.Add(new Run(available == null
                ? " 暂无在线报价"
                : $" 最低 {available.LowestPlatinum}p（均 {available.Top5AvgPlatinum:0.##}p）"));
            if (item.IsDucatPrimeEquipmentPart)
            {
                bodyBlock.Inlines.Add(new Run("  ·  "));
                AppendCurrencyIcon(bodyBlock, "IconDucats", "杜卡德");
                var ratio = available == null ? "" : $"（{available.DucatsPerPlat:0.#}/p）";
                bodyBlock.Inlines.Add(new Run($" {item.Ducats}{ratio}")
                {
                    Foreground = (Brush)FindResource("AccentGold")
                });
            }
            if (relics.Length > 0)
            {
                bodyBlock.Inlines.Add(new LineBreak());
                bodyBlock.Inlines.Add(new Run("📖 出处  ") { Foreground = (Brush)FindResource("AccentGold"), FontWeight = FontWeights.Bold });
                bodyBlock.Inlines.Add(new Run("遗物 "));
                for (int i = 0; i < relics.Length; i++)
                {
                    if (i > 0) bodyBlock.Inlines.Add(new Run(" / "));
                    bodyBlock.Inlines.Add(new Run(relics[i].Label)
                    {
                        Foreground = ParseBrush(relics[i].Color, "#F1F5F9"), FontWeight = FontWeights.SemiBold
                    });
                }
            }
            else if (!string.IsNullOrWhiteSpace(sourceSummary))
            {
                bodyBlock.Inlines.Add(new LineBreak());
                bodyBlock.Inlines.Add(new Run("📖 出处  ")
                {
                    Foreground = (Brush)FindResource("AccentGold"), FontWeight = FontWeights.Bold
                });
                bodyBlock.Inlines.Add(new Run(sourceSummary)
                {
                    Foreground = Brushes.LightCyan, FontWeight = FontWeights.SemiBold
                });
            }
        }
        AddToastCard("💰 截图查价与出处", bodyBlock, $"quote|{selection.Left},{selection.Top}",
            selection.Left, selection.Bottom + 8, whisperCmd, "#38BDF8", 11, null,
            onOpenWiki != null ? "📖 展开 Wiki 出处" : null, onOpenWiki, selection,
            headerActionLabel, headerActionTooltip, onHeaderAction);
    }

    public void ShowFissure(FissureItem f)
    {
        string color = f.IsSteelPath ? "#E8A6EE" : f.IsStorm ? "#F2C57C" : "#80DBBF";
        string detail = $" {f.Location}  |  剩余 {f.TimeLeftText}";
        var bodyBlock = CreateBodyBlock();
        bodyBlock.Inlines.Add(new Run(f.ModeTag)
        {
            Foreground = ParseBrush(color, "#80DBBF"),
            FontWeight = FontWeights.Bold
        });
        bodyBlock.Inlines.Add(new Run(detail));
        AddToastCard($"{f.TierZh} · {f.MissionTypeZh}", bodyBlock, $"fissure|{f.Id}|{f.Location}",
            880, 70, null, color, 10, null, null, null, null);
    }

    public void ShowBounty(BountyJobItem bounty)
    {
        var left = bounty.ExpiryUtc - DateTime.UtcNow;
        if (left <= TimeSpan.Zero) return;
        string detail = $"{bounty.WatchDetail}  |  剩余 {(int)left.TotalMinutes}m {left.Seconds:D2}s";
        if (bounty.SubDetailZh.Length > 0) detail += "\n" + bounty.SubDetailZh;
        var bodyBlock = CreateBodyBlock();
        bodyBlock.Text = detail;
        AddToastCard($"关注的赏金 · {bounty.TitleZh}", bodyBlock, $"bounty|{bounty.TitleZh}|{bounty.WatchDetail}",
            880, 70, null, "#80DBBF", 10, null, null, null, null);
    }

    private static TextBlock CreateBodyBlock() => new()
    {
        Foreground = ParseBrush("#F1F5F9", "#F1F5F9"),
        FontSize = 13,
        TextWrapping = TextWrapping.Wrap,
        LineHeight = 20
    };

    private void AppendCurrencyIcon(TextBlock target, string key, string title)
    {
        target.Inlines.Add(new InlineUIContainer(new Image
        {
            Source = (ImageSource)FindResource(key),
            Width = 15,
            Height = 15,
            ToolTip = title
        }) { BaselineAlignment = BaselineAlignment.Center });
    }

    private static SolidColorBrush ParseBrush(string hex, string fallbackHex)
    {
        try { return (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!; }
        catch { return (SolidColorBrush)new BrushConverter().ConvertFromString(fallbackHex)!; }
    }

    private void AddToastCard(
        string title,
        TextBlock bodyBlock,
        string dedupKey,
        double screenX,
        double screenY,
        string? whisperCmd,
        string accentHex,
        int autoHideSeconds,
        string? copyButtonLabel,
        string? primaryActionLabel,
        Action? onPrimaryAction,
        System.Drawing.Rectangle? selection,
        string? headerActionLabel = null,
        string? headerActionTooltip = null,
        Func<Task<(bool Ok, string Message)>>? onHeaderAction = null)
    {
        bool isSelection = selection.HasValue;

        // 框选查价为独立锚定浮窗；若之前显示的是普通提醒或旧查价，先清空保持画面聚焦
        if (isSelection || _anchoredToSelection)
            ClearAllCardsImmediate();

        _anchoredToSelection = isSelection;

        // 同一内容提醒若已在屏幕上，直接刷新倒计时避免重复堆积
        if (!isSelection && _cards.FirstOrDefault(c => !c.IsClosing && c.DedupKey == dedupKey) is { } existing)
        {
            existing.Timer.Stop();
            existing.Timer.Interval = TimeSpan.FromSeconds(Math.Max(2, autoHideSeconds));
            existing.Timer.Start();
            return;
        }

        // 超过最大并发数时立即移除最早一条，防止横向超出屏幕
        while (!isSelection && _cards.Count(c => !c.IsClosing) >= MaxSimultaneousCards)
        {
            var oldest = _cards.First(c => !c.IsClosing);
            RemoveCardImmediate(oldest);
        }

        var accentBrush = ParseBrush(accentHex, "#38BDF8");
        var cardStack = new StackPanel { MaxWidth = isSelection ? 520 : 360, MinWidth = isSelection ? 240 : 260 };

        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
        var closeBtn = new Button
        {
            Style = (Style)FindResource("DialogCloseButton"),
            Width = 24, Height = 24,
            Margin = new Thickness(8, 0, 0, 0)
        };
        DockPanel.SetDock(closeBtn, Dock.Right);
        header.Children.Add(closeBtn);

        ToastCardEntry? entryRef = null;
        TextBlock? headerFeedback = null;
        if (onHeaderAction != null && !string.IsNullOrWhiteSpace(headerActionLabel))
        {
            var headerBtn = new Button
            {
                Content = headerActionLabel,
                ToolTip = headerActionTooltip,
                Style = (Style)FindResource("PillBtn"),
                Background = ParseBrush("#2410B981", "#2410B981"),
                BorderBrush = ParseBrush("#34D399", "#34D399"),
                Foreground = ParseBrush("#A7F3D0", "#A7F3D0"),
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Padding = new Thickness(9, 3, 9, 3),
                Margin = new Thickness(12, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            headerFeedback = new TextBlock
            {
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 5, 0, 0),
                Visibility = Visibility.Collapsed
            };
            bool submitted = false;
            headerBtn.Click += async (_, _) =>
            {
                if (submitted || !headerBtn.IsEnabled) return;
                headerBtn.IsEnabled = false;
                headerBtn.Content = "上架中…";
                entryRef?.Timer.Stop();
                headerFeedback.Visibility = Visibility.Collapsed;
                try
                {
                    var (ok, message) = await onHeaderAction();
                    if (ok)
                    {
                        submitted = true;
                        headerBtn.Content = "✅ 已上架";
                        headerFeedback.Text = "✅ " + message;
                        headerFeedback.Foreground = ParseBrush("#34D399", "#34D399");
                        headerFeedback.Visibility = Visibility.Visible;
                        if (entryRef is { IsClosing: false })
                        {
                            entryRef.Timer.Interval = TimeSpan.FromSeconds(5);
                            entryRef.Timer.Start();
                        }
                    }
                    else
                    {
                        headerBtn.Content = headerActionLabel;
                        headerBtn.IsEnabled = true;
                        headerFeedback.Text = "⚠ " + message;
                        headerFeedback.Foreground = ParseBrush("#F87171", "#F87171");
                        headerFeedback.Visibility = Visibility.Visible;
                        if (entryRef is { IsClosing: false })
                        {
                            entryRef.Timer.Interval = TimeSpan.FromSeconds(8);
                            entryRef.Timer.Start();
                        }
                    }
                }
                catch (Exception ex)
                {
                    headerBtn.Content = headerActionLabel;
                    headerBtn.IsEnabled = true;
                    headerFeedback.Text = "⚠ " + ex.Message;
                    headerFeedback.Foreground = ParseBrush("#F87171", "#F87171");
                    headerFeedback.Visibility = Visibility.Visible;
                    if (entryRef is { IsClosing: false })
                    {
                        entryRef.Timer.Interval = TimeSpan.FromSeconds(8);
                        entryRef.Timer.Start();
                    }
                }
                finally
                {
                    if (IsVisible)
                    {
                        UpdateLayout();
                        if (!_isDragging) RepositionWindow(selection);
                    }
                }
            };
            DockPanel.SetDock(headerBtn, Dock.Right);
            header.Children.Add(headerBtn);
        }

        header.Children.Add(new TextBlock
        {
            Text = title,
            FontWeight = FontWeights.Bold,
            FontSize = 14,
            Foreground = accentBrush,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        });
        cardStack.Children.Add(header);
        cardStack.Children.Add(bodyBlock);
        if (headerFeedback != null)
            cardStack.Children.Add(headerFeedback);

        string whisper = whisperCmd ?? "";

        if (onPrimaryAction != null || !string.IsNullOrWhiteSpace(whisper))
        {
            var actionPanel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
            if (onPrimaryAction != null)
            {
                var primaryBtn = new Button
                {
                    Content = string.IsNullOrWhiteSpace(primaryActionLabel) ? "🎮 切回游戏" : primaryActionLabel,
                    Style = (Style)FindResource("PrimaryBtn"),
                    Margin = new Thickness(0, 0, 8, 0)
                };
                primaryBtn.Click += (_, _) =>
                {
                    if (entryRef != null) DismissCard(entryRef);
                    onPrimaryAction();
                };
                actionPanel.Children.Add(primaryBtn);
            }
            if (!string.IsNullOrWhiteSpace(whisper))
            {
                var copyBtn = new Button
                {
                    Content = string.IsNullOrWhiteSpace(copyButtonLabel) ? "📋 复制 /w 交易私聊" : copyButtonLabel,
                    Style = (Style)FindResource("PillBtn")
                };
                copyBtn.Click += async (_, _) =>
                {
                    bool ok = await WhisperClipboard.CopyAsync(whisper);
                    copyBtn.Content = ok ? "✅ 已复制指令" : WhisperClipboard.Busy;
                };
                actionPanel.Children.Add(copyBtn);
            }
            cardStack.Children.Add(actionPanel);
        }

        var slideTransform = new TranslateTransform { X = _cards.Count > 0 ? -36 : -18 };
        var scaleTransform = new ScaleTransform { ScaleX = 0.94, ScaleY = 0.94 };
        var transformGroup = new TransformGroup();
        transformGroup.Children.Add(scaleTransform);
        transformGroup.Children.Add(slideTransform);

        var cardBorder = new Border
        {
            Background = ParseBrush("#EE1D222D", "#EE1D222D"),
            BorderBrush = accentBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14, 10, 14, 10),
            Margin = new Thickness(0, 0, 10, 8),
            Opacity = 0,
            RenderTransformOrigin = new System.Windows.Point(0, 0.5),
            RenderTransform = transformGroup,
            Effect = new DropShadowEffect
            {
                BlurRadius = 18,
                ShadowDepth = 4,
                Opacity = 0.6,
                Color = Color.FromRgb(0, 0, 0)
            },
            Child = cardStack
        };
        cardBorder.MouseLeftButtonDown += DragToast;

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(Math.Max(2, autoHideSeconds)) };
        var entry = new ToastCardEntry { Root = cardBorder, Timer = timer, DedupKey = dedupKey };
        entryRef = entry;

        timer.Tick += (_, _) => DismissCard(entry);
        closeBtn.Click += (_, _) => DismissCard(entry);

        // 鼠标悬停阅读或点击按钮时暂停该卡片自动消失
        cardBorder.MouseEnter += (_, _) => { if (!entry.IsClosing) entry.Timer.Stop(); };
        cardBorder.MouseLeave += (_, _) => { if (!entry.IsClosing && !_isDragging) entry.Timer.Start(); };

        bool wasHidden = !IsVisible || _cards.Count == 0;
        _cards.Add(entry);
        ToastStrip.Children.Add(cardBorder);

        if (wasHidden)
        {
            var source = PresentationSource.FromVisual(this);
            double dpiX = source?.CompositionTarget?.TransformFromDevice.M11 ?? 1.0;
            double dpiY = source?.CompositionTarget?.TransformFromDevice.M22 ?? 1.0;
            Left = Math.Max(12, screenX * dpiX);
            Top = Math.Max(12, screenY * dpiY);
            Show();
        }

        UpdateLayout();
        RepositionWindow(selection);
        PlaySlideRightEntrance(cardBorder, slideTransform, scaleTransform);
        timer.Start();
    }

    private static void PlaySlideRightEntrance(Border card, TranslateTransform slide, ScaleTransform scale)
    {
        var dur = TimeSpan.FromMilliseconds(260);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        card.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, dur) { EasingFunction = ease });
        slide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(slide.X, 0, dur) { EasingFunction = ease });
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.94, 1.0, dur) { EasingFunction = ease });
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.94, 1.0, dur) { EasingFunction = ease });
    }

    private void DismissCard(ToastCardEntry entry)
    {
        if (entry.IsClosing) return;
        entry.IsClosing = true;
        entry.Timer.Stop();

        var fade = new DoubleAnimation(entry.Root.Opacity, 0, TimeSpan.FromMilliseconds(170))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
        };
        fade.Completed += (_, _) => RemoveCardImmediate(entry);
        entry.Root.BeginAnimation(OpacityProperty, fade);
    }

    private void RemoveCardImmediate(ToastCardEntry entry)
    {
        entry.Timer.Stop();
        _cards.Remove(entry);
        ToastStrip.Children.Remove(entry.Root);
        if (_cards.Count == 0)
        {
            Hide();
            return;
        }
        UpdateLayout();
        if (!_anchoredToSelection)
            RepositionWindow(null);
    }

    internal void DismissScreenQuotes()
    {
        if (!_anchoredToSelection) return;
        ClearAllCardsImmediate();
        _anchoredToSelection = false;
        Hide();
    }

    private void ClearAllCardsImmediate()
    {
        foreach (var c in _cards)
            c.Timer.Stop();
        _cards.Clear();
        ToastStrip.Children.Clear();
    }

    private void RepositionWindow(System.Drawing.Rectangle? selection)
    {
        if (selection is { } selected)
        {
            var area = System.Windows.Forms.Screen.FromRectangle(selected).WorkingArea;
            PlaceToast(area, selected.Left, selected.Bottom + 8, selected.Top - 8);
        }
        else if (_settings?.AlertPosition is { } saved)
        {
            var area = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(saved.X, saved.Y)).WorkingArea;
            PlaceToast(area, saved.X, saved.Y);
        }
        else
        {
            var handle = new WindowInteropHelper(this).Handle;
            if (GetWindowRect(handle, out var rect))
            {
                var area = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(rect.Left, rect.Top)).WorkingArea;
                PlaceToast(area, rect.Left, rect.Top);
            }
        }
    }

    private void PlaceToast(System.Drawing.Rectangle area, int x, int y, int? above = null)
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (!GetWindowRect(handle, out var rect)) return;
        int width = rect.Right - rect.Left, height = rect.Bottom - rect.Top;
        if (above is int top && y + height > area.Bottom && top - height >= area.Top) y = top - height;
        x = Math.Clamp(x, area.Left, Math.Max(area.Left, area.Right - width));
        y = Math.Clamp(y, area.Top, Math.Max(area.Top, area.Bottom - height));
        SetWindowPos(handle, IntPtr.Zero, x, y, 0, 0, 0x0015);
    }

    private void DragToast(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed) return;
        var handle = new WindowInteropHelper(this).Handle;
        if (!GetWindowRect(handle, out var before)) return;
        _isDragging = true;
        foreach (var c in _cards) c.Timer.Stop();
        try
        {
            DragMove();
            if (!_anchoredToSelection && GetWindowRect(handle, out var after) && (after.Left != before.Left || after.Top != before.Top))
                SavePosition(after.Left, after.Top);
        }
        finally
        {
            _isDragging = false;
            if (IsVisible)
            {
                foreach (var c in _cards)
                    if (!c.IsClosing) c.Timer.Start();
            }
        }
    }

    private void SavePosition(int x, int y)
    {
        if (_settings == null) return;
        _settings.AlertPosition = new ToastPosition(x, y);
        AppPaths.SaveSettings(_settings);
    }
}

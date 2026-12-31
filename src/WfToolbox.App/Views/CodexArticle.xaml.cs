using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using WfToolbox.App.Services;
using Brush = System.Windows.Media.Brush;
using MediaColor = System.Windows.Media.Color;

namespace WfToolbox.App.Views;

public partial class CodexArticle : System.Windows.Controls.UserControl
{
    private const int BatchSize = 25;

    private static Brush CardBg => ThemeManager.IsLightTheme ? Freeze(250, 252, 254) : FreezeA(135, 25, 33, 47);
    private static Brush CardBorder => ThemeManager.IsLightTheme ? FreezeA(28, 15, 23, 42) : FreezeA(36, 255, 255, 255);
    private static Brush DetailBg => ThemeManager.IsLightTheme ? FreezeA(24, 2, 132, 199) : FreezeA(36, 96, 205, 255);
    private static Brush DetailFg => ThemeManager.IsLightTheme ? Freeze(3, 105, 161) : Freeze(186, 230, 253);

    private static (Brush Bg, Brush Border, Brush Fg) BadgeRelic => ThemeManager.IsLightTheme
        ? (FreezeA(32, 217, 119, 6), FreezeA(90, 217, 119, 6), Freeze(161, 98, 7))
        : (FreezeA(45, 245, 158, 11), FreezeA(115, 251, 191, 36), Freeze(253, 224, 71));
    private static (Brush Bg, Brush Border, Brush Fg) BadgeEnemy => ThemeManager.IsLightTheme
        ? (FreezeA(26, 220, 38, 38), FreezeA(85, 220, 38, 38), Freeze(185, 28, 28))
        : (FreezeA(45, 239, 68, 68), FreezeA(110, 248, 113, 113), Freeze(252, 165, 165));
    private static (Brush Bg, Brush Border, Brush Fg) BadgeMission => ThemeManager.IsLightTheme
        ? (FreezeA(26, 2, 132, 199), FreezeA(85, 2, 132, 199), Freeze(3, 105, 161))
        : (FreezeA(42, 56, 189, 248), FreezeA(105, 96, 205, 255), Freeze(125, 211, 252));
    private static (Brush Bg, Brush Border, Brush Fg) BadgeBounty => ThemeManager.IsLightTheme
        ? (FreezeA(26, 5, 150, 105), FreezeA(85, 5, 150, 105), Freeze(4, 120, 87))
        : (FreezeA(45, 16, 185, 129), FreezeA(110, 52, 211, 153), Freeze(110, 231, 183));
    private static (Brush Bg, Brush Border, Brush Fg) BadgeBoss => ThemeManager.IsLightTheme
        ? (FreezeA(26, 124, 58, 237), FreezeA(85, 124, 58, 237), Freeze(109, 40, 217))
        : (FreezeA(48, 168, 85, 247), FreezeA(115, 192, 132, 252), Freeze(216, 180, 254));
    private static (Brush Bg, Brush Border, Brush Fg) BadgeCraft => ThemeManager.IsLightTheme
        ? (FreezeA(24, 71, 85, 105), FreezeA(75, 100, 116, 139), Freeze(51, 65, 85))
        : (FreezeA(42, 148, 163, 184), FreezeA(95, 203, 213, 225), Freeze(226, 232, 240));

    private readonly Stack<(DropCodexEntry Entry, int Rows, double Offset)> _history = new();
    private DropCodexService? _codex;
    private MarketService? _market;
    private LocalInventoryService? _inventory;
    private ItemVisualService? _visuals;
    private Action<MarketItemEntry>? _onTrade;
    private MarketItemEntry? _matchedMarketItem;

    public DropCodexEntry? Current { get; private set; }
    public bool FollowingLink => _history.Count > 0;
    public event Action? LinkOpened;
    public event Action<DropCodexEntry>? EntryShown;

    public CodexArticle() => InitializeComponent();

    public void AttachServices(
        MarketService? market,
        LocalInventoryService? inventory,
        ItemVisualService? visuals,
        Action<MarketItemEntry>? onTrade = null)
    {
        _market = market;
        _inventory = inventory;
        _visuals = visuals;
        _onTrade = onTrade;
    }

    public void ShowEntry(DropCodexEntry entry, DropCodexService codex)
    {
        _history.Clear();
        _codex = codex;
        Render(entry);
    }

    public void ShowMessage(string message)
    {
        _history.Clear();
        Current = null;
        _matchedMarketItem = null;
        Lines.Children.Clear();
        More.Visibility = BackButton.Visibility = TradeJumpButton.Visibility = Visibility.Collapsed;
        CategoryPill.Visibility = OwnedPill.Visibility = IconFrame.Visibility = Visibility.Collapsed;

        if (string.IsNullOrWhiteSpace(message))
        {
            HeaderCard.Visibility = Visibility.Collapsed;
            Heading.Text = "";
            SubHeading.Text = "";
        }
        else
        {
            HeaderCard.Visibility = Visibility.Visible;
            Heading.Text = message;
            SubHeading.Text = "";
        }
    }

    private void Render(DropCodexEntry entry, int rows = BatchSize, double offset = 0)
    {
        Current = entry;
        HeaderCard.Visibility = Visibility.Visible;
        IconFrame.Visibility = Visibility.Visible;

        Heading.Text = entry.NameZh;
        bool distinctEn = !string.Equals(entry.NameZh, entry.NameEn, StringComparison.OrdinalIgnoreCase);
        SubHeading.Text = distinctEn
            ? $"{entry.NameEn}  ·  共 {entry.Sources.Count} 条获取与关联记录"
            : $"共 {entry.Sources.Count} 条获取与关联记录";

        if (!string.IsNullOrEmpty(entry.Category))
        {
            CategoryText.Text = entry.Category;
            CategoryPill.Visibility = Visibility.Visible;
        }
        else
        {
            CategoryPill.Visibility = Visibility.Collapsed;
        }

        _matchedMarketItem = ResolveMarketItem(entry);
        TradeJumpButton.Visibility = _matchedMarketItem != null && _onTrade != null
            ? Visibility.Visible
            : Visibility.Collapsed;

        UpdateHeaderVisualAndStock(entry, _matchedMarketItem);

        Lines.Children.Clear();
        AppendRows(rows);
        BackButton.Visibility = FollowingLink ? Visibility.Visible : Visibility.Collapsed;
        Scroller.ScrollToVerticalOffset(offset);
        EntryShown?.Invoke(entry);
    }

    private MarketItemEntry? ResolveMarketItem(DropCodexEntry entry)
    {
        if (_market == null) return null;
        return _market.FindByEnglishName(entry.NameEn)
            ?? (entry.NameEn.EndsWith(" Blueprint", StringComparison.OrdinalIgnoreCase)
                ? _market.ResolvePartItem(entry.NameEn[..^10].Trim())
                : _market.ResolvePartItem(entry.NameEn));
    }

    private void UpdateHeaderVisualAndStock(DropCodexEntry entry, MarketItemEntry? mkt)
    {
        if (_visuals != null)
        {
            string hint = entry.Category switch
            {
                "MOD" => "MOD",
                "赋能" => "赋能",
                "虚空遗物" => entry.NameEn,
                _ => entry.NameEn
            };
            EntryIcon.Source = _visuals.GetImmediateOrCachedImage(mkt?.Slug, hint, img =>
            {
                if (Current == entry) EntryIcon.Source = img;
            });
        }
        else if (TryFindResource("IconEquipmentDefault") is ImageSource fallback)
        {
            EntryIcon.Source = fallback;
        }

        if (_inventory is { HasSnapshot: true })
        {
            long? owned = TryResolveOwnedCount(entry, mkt);
            if (owned.HasValue)
            {
                OwnedText.Text = $"仓库持有 ×{owned.Value:N0}";
                OwnedPill.Visibility = Visibility.Visible;
            }
            else
            {
                OwnedPill.Visibility = Visibility.Collapsed;
            }
        }
        else
        {
            OwnedPill.Visibility = Visibility.Collapsed;
        }
    }

    private long? TryResolveOwnedCount(DropCodexEntry entry, MarketItemEntry? mkt) =>
        mkt != null ? _inventory?.ScreenOwned(mkt) : _inventory?.CodexOwned(entry);

    private void AppendRows(int count)
    {
        if (Current == null) return;
        var textPrimary = (Brush)FindResource("TextPrimary");
        var accentCyan = (Brush)FindResource("AccentCyan");
        var linkWave = (TextDecorationCollection)FindResource("LinkWave");

        foreach (var source in Current.Sources.Skip(Lines.Children.Count).Take(count))
        {
            var badgeColors = GetKindStyle(source.Kind);

            var card = new Border
            {
                Background = CardBg,
                BorderBrush = CardBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10, 7, 10, 7),
                Margin = new Thickness(0, 0, 4, 5)
            };

            var rowPanel = new DockPanel();

            // 左侧：渠道类别彩色徽章
            var kindBadge = new Border
            {
                Background = badgeColors.Bg,
                BorderBrush = badgeColors.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(7, 2, 7, 2),
                Margin = new Thickness(0, 0, 10, 0),
                VerticalAlignment = VerticalAlignment.Center,
                MinWidth = 76
            };
            var kindText = new TextBlock
            {
                Text = source.Kind,
                FontWeight = FontWeights.SemiBold,
                Foreground = badgeColors.Fg,
                TextAlignment = TextAlignment.Center
            };
            kindText.SetResourceReference(TextBlock.FontSizeProperty, UiScaleManager.FontSizeBadgeKey);
            kindBadge.Child = kindText;
            DockPanel.SetDock(kindBadge, Dock.Left);
            rowPanel.Children.Add(kindBadge);

            // 右侧：掉率 / 轮次 / 材料数量高亮胶囊
            if (!string.IsNullOrWhiteSpace(source.Detail))
            {
                bool isGoldenHighlight = source.Detail.Contains("金/稀有", StringComparison.Ordinal) ||
                                         source.Detail.Contains("光辉 10%", StringComparison.Ordinal);
                var detailBadge = new Border
                {
                    Background = isGoldenHighlight ? BadgeRelic.Bg : DetailBg,
                    BorderBrush = isGoldenHighlight ? BadgeRelic.Border : FreezeA(70, 96, 205, 255),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(8, 2, 8, 2),
                    Margin = new Thickness(10, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                var detailText = new TextBlock
                {
                    Text = source.Detail,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = isGoldenHighlight ? BadgeRelic.Fg : DetailFg
                };
                detailText.SetResourceReference(TextBlock.FontSizeProperty, UiScaleManager.FontSizeMetaKey);
                detailBadge.Child = detailText;
                DockPanel.SetDock(detailBadge, Dock.Right);
                rowPanel.Children.Add(detailBadge);
            }

            // 中部：出处地点 + 波浪线关联词条跳转
            var whereText = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                Foreground = textPrimary,
                VerticalAlignment = VerticalAlignment.Center
            };
            whereText.SetResourceReference(TextBlock.FontSizeProperty, UiScaleManager.FontSizeBodyKey);

            var target = _codex?.FindExact(source.Target);
            var label = source.LinkText ?? source.Where;
            var start = string.IsNullOrEmpty(label) ? -1 : source.Where.IndexOf(label, StringComparison.Ordinal);
            if (target != null && start >= 0)
            {
                if (start > 0)
                    whereText.Inlines.Add(source.Where[..start]);

                var link = new Hyperlink(new Run(label))
                {
                    Foreground = accentCyan,
                    FontWeight = FontWeights.SemiBold,
                    TextDecorations = linkWave,
                    ToolTip = $"点击跳转查看「{target.NameZh}」的出处详情"
                };
                link.Click += (_, _) =>
                {
                    _history.Push((Current!, Lines.Children.Count, Scroller.VerticalOffset));
                    Render(target);
                    LinkOpened?.Invoke();
                };
                whereText.Inlines.Add(link);

                int tailStart = start + label.Length;
                if (tailStart < source.Where.Length)
                    whereText.Inlines.Add(source.Where[tailStart..]);
            }
            else
            {
                whereText.Inlines.Add(source.Where);
            }

            rowPanel.Children.Add(whereText);
            card.Child = rowPanel;
            Lines.Children.Add(card);
        }

        int remaining = Current.Sources.Count - Lines.Children.Count;
        if (remaining > 0)
        {
            More.Content = $"展开更多获取渠道（剩余 {remaining} 条）";
            More.Visibility = Visibility.Visible;
        }
        else
        {
            More.Visibility = Visibility.Collapsed;
        }
    }

    private static (Brush Bg, Brush Border, Brush Fg) GetKindStyle(string kind) => kind switch
    {
        "虚空遗物" or "内含奖励" => BadgeRelic,
        "敌人掉落" or "对手系统" or "对手系统 / 模块组装" => BadgeEnemy,
        "开放世界赏金" or "采集" or "采集节点" or "集团声望兑换" or "商人/阵营兑换" or "开放世界兑换" or "保育复活" => BadgeBounty,
        "特殊目标/首领" or "召唤" or "祭坛" or "虚空商人" or "双衍王境" or "主线任务" or "系列任务" or "周年活动" or "每日签到" => BadgeBoss,
        "任务轮次" or "任务结算" or "星图节点" or "任务" or "出现地点" or "保底兑换 / 任务" or "任务 / 兑换" or "航道星舰" or "限时活动" or "派系入侵 / 虚空商人" => BadgeMission,
        _ => BadgeCraft
    };

    private void TradeJump_Click(object sender, RoutedEventArgs e)
    {
        if (_matchedMarketItem != null)
            _onTrade?.Invoke(_matchedMarketItem);
    }

    private void Back_Click(object sender, RoutedEventArgs e)
    {
        if (_history.TryPop(out var page)) Render(page.Entry, page.Rows, page.Offset);
    }

    private void More_Click(object sender, RoutedEventArgs e) => AppendRows(BatchSize);

    private static SolidColorBrush Freeze(byte r, byte g, byte b)
    {
        var br = new SolidColorBrush(MediaColor.FromRgb(r, g, b));
        br.Freeze();
        return br;
    }

    private static SolidColorBrush FreezeA(byte a, byte r, byte g, byte b)
    {
        var br = new SolidColorBrush(MediaColor.FromArgb(a, r, g, b));
        br.Freeze();
        return br;
    }
}

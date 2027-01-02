using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WfToolbox.App.Services;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Orientation = System.Windows.Controls.Orientation;

namespace WfToolbox.App.Views;

public partial class NemesisShopView : System.Windows.Controls.UserControl
{
    private const double SideBySideMinWidth = 760;

    private static readonly Brush DarkThumbHighBg = CreateFrozenRadial(Color.FromRgb(0x4F, 0x3B, 0x17), Color.FromRgb(0x10, 0x19, 0x24));
    private static readonly Brush DarkThumbNormalBg = CreateFrozenRadial(Color.FromRgb(0x26, 0x3A, 0x4F), Color.FromRgb(0x10, 0x19, 0x24));
    private static readonly Brush DarkThumbHighBorder = CreateFrozenSolid(Color.FromRgb(0x7A, 0x5D, 0x24));
    private static readonly Brush DarkThumbNormalBorder = CreateFrozenSolid(Color.FromRgb(0x2D, 0x42, 0x59));

    private static Brush CreateFrozenRadial(Color inner, Color outer)
    {
        var br = new RadialGradientBrush(inner, outer) { RadiusX = 0.78, RadiusY = 0.78 };
        br.Freeze();
        return br;
    }

    private static Brush CreateFrozenSolid(Color color)
    {
        var br = new SolidColorBrush(color);
        br.Freeze();
        return br;
    }

    private IReadOnlyList<MasteryCatalogItem> _catalog = [];
    private Dictionary<string, MasteryCatalogItem> _catalogByEn = new(StringComparer.OrdinalIgnoreCase);
    private LocalInventoryService? _inventory;
    private bool _previewOtherCodaGroup;
    private bool _uiSyncing;
    private bool _isStackedLayout;
    private bool _boardDirty = true;
    private (long StateVersion, DateTimeOffset? SyncedAt, string ThemeId, bool PreviewOther, string CodaCycle, string TenetCycle) _lastBoardKey;

    public NemesisShopView()
    {
        InitializeComponent();
        RefreshBoard();
    }

    internal void BindInventory(IReadOnlyList<MasteryCatalogItem> catalog, LocalInventoryService inventory)
    {
        _catalog = catalog;
        _catalogByEn = _catalog
            .GroupBy(c => c.NameEn, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        _inventory = inventory;
        _boardDirty = true;
        RefreshBoard();
    }

    internal void MarkDirty() => _boardDirty = true;

    internal void RefreshBoardIfNeeded()
    {
        var utcNow = DateTime.UtcNow;
        var key = (
            NemesisShopService.StateVersion,
            _inventory?.SyncedAt,
            ThemeManager.CurrentThemeId,
            _previewOtherCodaGroup,
            NemesisShopService.GetCycleInfo(NemesisShopKind.CodaEleanor, utcNow).CycleId,
            NemesisShopService.GetCycleInfo(NemesisShopKind.TenetGlast, utcNow).CycleId);
        if (!_boardDirty && key == _lastBoardKey) return;
        RefreshBoard();
    }

    internal void RefreshBoard()
    {
        if (CodaWeaponsList == null || TenetWeaponsList == null) return;
        var utcNow = DateTime.UtcNow;
        var state = NemesisShopService.LoadState();
        _boardDirty = false;
        _lastBoardKey = (
            NemesisShopService.StateVersion,
            _inventory?.SyncedAt,
            ThemeManager.CurrentThemeId,
            _previewOtherCodaGroup,
            NemesisShopService.GetCycleInfo(NemesisShopKind.CodaEleanor, utcNow).CycleId,
            NemesisShopService.GetCycleInfo(NemesisShopKind.TenetGlast, utcNow).CycleId);

        _uiSyncing = true;
        try
        {
            int[] thresholds = [45, 50, 55, 58];
            if (ThresholdCombo.Items.Count == 0)
            {
                foreach (int t in thresholds)
                    ThresholdCombo.Items.Add($"≥ {t}%");
            }
            int selectedIdx = Array.IndexOf(thresholds, state.HighBonusThreshold);
            ThresholdCombo.SelectedIndex = selectedIdx >= 0 ? selectedIdx : 1;
        }
        finally { _uiSyncing = false; }

        var snapshot = _inventory?.SyncedAt;
        var catalogByEn = _catalogByEn;

        var highSummaries = new List<string>();
        RenderCodaSection(utcNow, state, snapshot, catalogByEn, highSummaries);
        RenderTenetSection(utcNow, state, snapshot, catalogByEn, highSummaries);

        if (highSummaries.Count > 0)
        {
            GlobalHighBanner.Visibility = Visibility.Visible;
            GlobalHighBannerText.Text = $"🔥 本轮高数值（≥{state.HighBonusThreshold}%）：{string.Join("  ·  ", highSummaries)}";
        }
        else
        {
            GlobalHighBanner.Visibility = Visibility.Collapsed;
        }
    }

    private void RenderCodaSection(
        DateTime utcNow,
        NemesisShopState state,
        DateTimeOffset? snapshot,
        Dictionary<string, MasteryCatalogItem> catalogByEn,
        List<string> highSummaries)
    {
        var cycle = NemesisShopService.GetCycleInfo(NemesisShopKind.CodaEleanor, utcNow);
        string activeGroup = _previewOtherCodaGroup ? (cycle.Batch == "A" ? "B" : "A") : cycle.Batch;

        CodaMetaText.Text =
            $"霍瓦尼亚商场 · 活体心肌细胞 · 每 4 天轮换 · {NemesisShopService.FormatCountdown(cycle.Remaining(utcNow))}";

        CodaGroupText.Text = _previewOtherCodaGroup ? $"预览 {activeGroup} 组（下轮）" : $"当期 {activeGroup} 组";
        CodaGroupBadge.SetResourceReference(Border.BackgroundProperty, _previewOtherCodaGroup ? "BgSubtle" : "AccentSoft");
        CodaGroupBadge.SetResourceReference(Border.BorderBrushProperty, _previewOtherCodaGroup ? "BorderStrong" : "AccentBorder");
        CodaGroupText.SetResourceReference(TextBlock.ForegroundProperty, _previewOtherCodaGroup ? "TextSecondary" : "AccentPrimary");
        CodaToggleGroupBtn.Content = _previewOtherCodaGroup
            ? $"返回当期 {cycle.Batch} 组"
            : $"预览 {(cycle.Batch == "A" ? "B" : "A")} 组";

        bool rotated = !string.IsNullOrEmpty(state.LastSeenCodaCycleId) &&
                       !string.Equals(state.LastSeenCodaCycleId, cycle.CycleId, StringComparison.Ordinal);
        CodaRotatedBadge.Visibility = rotated && !_previewOtherCodaGroup ? Visibility.Visible : Visibility.Collapsed;
        CodaRotatedBadge.Tag = $"✨ 已轮换至 {cycle.Batch} 组";
        if (string.IsNullOrEmpty(state.LastSeenCodaCycleId))
        {
            state.LastSeenCodaCycleId = cycle.CycleId;
            NemesisShopService.SaveState(state);
        }

        var offers = _previewOtherCodaGroup ? [] : NemesisShopService.GetOffers(state, cycle.CycleId);
        var weapons = NemesisShopService.WeaponsFor(NemesisShopKind.CodaEleanor, activeGroup);

        RenderWeaponList(CodaWeaponsList, weapons, offers, state.HighBonusThreshold,
            snapshot, catalogByEn, highSummaries, isPreview: _previewOtherCodaGroup,
            minCardHeight: 74, iconBoxW: 78, iconBoxH: 58);
    }

    private void RenderTenetSection(
        DateTime utcNow,
        NemesisShopState state,
        DateTimeOffset? snapshot,
        Dictionary<string, MasteryCatalogItem> catalogByEn,
        List<string> highSummaries)
    {
        var cycle = NemesisShopService.GetCycleInfo(NemesisShopKind.TenetGlast, utcNow);
        TenetMetaText.Text =
            $"任意中继站 · 40 堕落全息密钥 · 每 4 天刷新 · {NemesisShopService.FormatCountdown(cycle.Remaining(utcNow))}";

        var offers = NemesisShopService.GetOffers(state, cycle.CycleId);
        var weapons = NemesisShopService.WeaponsFor(NemesisShopKind.TenetGlast);

        RenderWeaponList(TenetWeaponsList, weapons, offers, state.HighBonusThreshold,
            snapshot, catalogByEn, highSummaries, isPreview: false,
            minCardHeight: 92, iconBoxW: 88, iconBoxH: 68);
    }

    private void RenderWeaponList(
        System.Windows.Controls.Primitives.UniformGrid list,
        IReadOnlyList<NemesisShopWeapon> weapons,
        IReadOnlyList<NemesisOfferEntry> offers,
        int threshold,
        DateTimeOffset? snapshot,
        Dictionary<string, MasteryCatalogItem> catalogByEn,
        List<string> highSummaries,
        bool isPreview,
        double minCardHeight,
        double iconBoxW,
        double iconBoxH)
    {
        var offerMap = offers.ToDictionary(o => o.WeaponEn, StringComparer.OrdinalIgnoreCase);

        foreach (var item in weapons
            .Select(w => (Weapon: w, Offer: offerMap.GetValueOrDefault(w.NameEn)))
            .Where(x => x.Offer != null && x.Offer.Bonus >= threshold)
            .OrderByDescending(x => x.Offer!.Bonus))
        {
            string el = string.IsNullOrEmpty(item.Offer!.Element) ? "" : item.Offer.Element + " ";
            highSummaries.Add($"{item.Weapon.NameZh} {el}+{item.Offer.BonusDisplay}");
        }

        list.Children.Clear();
        list.Rows = weapons.Count;
        bool isDarkTheme = IsDarkThemeActive();

        foreach (var weapon in weapons)
        {
            offerMap.TryGetValue(weapon.NameEn, out var offer);
            catalogByEn.TryGetValue(weapon.NameEn, out var catalogItem);
            bool owned = snapshot != null && catalogItem != null && _inventory!.IsEquipmentOwnedBuilt(catalogItem.UniqueName);
            bool hasStock = snapshot != null;
            var rec = WeaponElement.For(weapon.NameEn);
            bool isHigh = offer != null && offer.Bonus >= threshold;
            bool matchRec = offer != null && rec != null && string.Equals(offer.Element, rec.Element, StringComparison.Ordinal);

            list.Children.Add(BuildWeaponRowCard(
                weapon, offer, rec, owned, hasStock, isHigh, matchRec, isPreview,
                isDarkTheme, minCardHeight, iconBoxW, iconBoxH));
        }
    }

    private Border BuildWeaponRowCard(
        NemesisShopWeapon weapon,
        NemesisOfferEntry? offer,
        WeaponElement? rec,
        bool owned,
        bool hasStock,
        bool isHigh,
        bool matchRec,
        bool isPreview,
        bool isDarkTheme,
        double minHeight,
        double iconBoxW,
        double iconBoxH)
    {
        var card = new Border
        {
            MinHeight = minHeight,
            BorderThickness = new Thickness(isHigh ? 1.5 : 1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(8, 6, 12, 6),
            Margin = new Thickness(0, 3, 0, 3)
        };
        card.SetResourceReference(Border.BackgroundProperty, isHigh ? "AccentGoldSoft" : "BgSubtle");
        card.SetResourceReference(Border.BorderBrushProperty, isHigh ? "AccentGold" : "BorderSubtle");

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(iconBoxW + 8) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        // 1. 左侧：官方高清透明武器立绘 + 柔光底托（深浅主题分别自适应，确保深色终幕武器轮廓清晰）
        var thumbBox = new Border
        {
            Width = iconBoxW,
            Height = iconBoxH,
            CornerRadius = new CornerRadius(7),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Padding = new Thickness(3)
        };
        if (isDarkTheme)
        {
            thumbBox.Background = isHigh ? DarkThumbHighBg : DarkThumbNormalBg;
            thumbBox.BorderBrush = isHigh ? DarkThumbHighBorder : DarkThumbNormalBorder;
        }
        else
        {
            thumbBox.SetResourceReference(Border.BackgroundProperty, isHigh ? "AccentGoldSoft" : "BgCard");
            thumbBox.SetResourceReference(Border.BorderBrushProperty, isHigh ? "AccentGold" : "BorderSubtle");
        }

        if (GetWeaponImage(weapon.IconFile) is { } weaponBmp)
        {
            var img = new System.Windows.Controls.Image
            {
                Source = weaponBmp,
                Stretch = Stretch.Uniform
            };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            thumbBox.Child = img;
        }
        grid.Children.Add(thumbBox);

        // 2. 中间：武器名 + 库存状态 + 分类与社区推荐属性
        var mid = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(4, 0, 8, 0)
        };

        var titleRow = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        var nameText = new TextBlock
        {
            Text = weapon.NameZh,
            FontWeight = FontWeights.Bold,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        };
        nameText.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimary");
        nameText.SetResourceReference(TextBlock.FontSizeProperty, UiScaleManager.FontSizeCardTitleKey);
        titleRow.Children.Add(nameText);

        if (hasStock)
        {
            var stockBadge = MakePill(
                owned ? "已拥有" : "未拥有",
                owned ? "AccentGreenSoft" : "BgCard",
                owned ? "AccentGreen" : "BorderSubtle",
                owned ? "AccentGreen" : "TextMuted");
            stockBadge.Margin = new Thickness(6, 0, 0, 0);
            titleRow.Children.Add(stockBadge);
        }
        mid.Children.Add(titleRow);

        var subRow = new WrapPanel
        {
            Margin = new Thickness(0, 5, 0, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        var catPrefix = new TextBlock
        {
            Text = rec != null ? $"{weapon.Category} · 推荐 " : weapon.Category,
            VerticalAlignment = VerticalAlignment.Center
        };
        catPrefix.SetResourceReference(TextBlock.ForegroundProperty, "TextMuted");
        catPrefix.SetResourceReference(TextBlock.FontSizeProperty, UiScaleManager.FontSizeBadgeKey);
        subRow.Children.Add(catPrefix);

        if (rec != null)
        {
            subRow.Children.Add(BuildElementDisplay(rec.Element, iconSize: 14, showFormula: false, compactText: true));
            if (matchRec)
            {
                var hitBadge = MakePill("命中推荐", "AccentGreenSoft", "AccentGreen", "AccentGreen");
                hitBadge.Margin = new Thickness(6, 0, 0, 0);
                subRow.Children.Add(hitBadge);
            }
        }
        mid.Children.Add(subRow);
        Grid.SetColumn(mid, 1);
        grid.Children.Add(mid);

        // 3. 右侧（视觉焦点区）：超大效价数字 + 放大官方元素图标（含合成公式）+ 25%~60% 效价进度条
        var right = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right
        };

        if (isPreview)
        {
            var previewText = new TextBlock
            {
                Text = "下轮上架",
                HorizontalAlignment = HorizontalAlignment.Right
            };
            previewText.SetResourceReference(TextBlock.ForegroundProperty, "TextMuted");
            previewText.SetResourceReference(TextBlock.FontSizeProperty, UiScaleManager.FontSizeMetaKey);
            right.Children.Add(previewText);
            right.Children.Add(BuildBonusBar(null, isHigh: false));
        }
        else if (offer != null)
        {
            var numRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };
            if (isHigh)
            {
                var hiTag = new Border
                {
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(5, 1, 5, 1),
                    Margin = new Thickness(0, 0, 6, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                hiTag.SetResourceReference(Border.BackgroundProperty, "AccentGold");
                var hiTxt = new TextBlock
                {
                    Text = "高数值",
                    Foreground = System.Windows.Media.Brushes.Black,
                    FontWeight = FontWeights.Bold
                };
                hiTxt.SetResourceReference(TextBlock.FontSizeProperty, UiScaleManager.FontSizeBadgeKey);
                hiTag.Child = hiTxt;
                numRow.Children.Add(hiTag);
            }

            var pctText = new TextBlock
            {
                Text = "+" + offer.BonusDisplay,
                FontSize = 20,
                FontWeight = FontWeights.ExtraBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            Typography.SetNumeralAlignment(pctText, FontNumeralAlignment.Tabular);
            pctText.SetResourceReference(TextBlock.ForegroundProperty, isHigh ? "AccentGold" : "TextPrimary");
            numRow.Children.Add(pctText);
            right.Children.Add(numRow);

            if (!string.IsNullOrEmpty(offer.Element))
            {
                var elRow = BuildElementDisplay(offer.Element, iconSize: 20, showFormula: true, compactText: false);
                elRow.HorizontalAlignment = HorizontalAlignment.Right;
                elRow.Margin = new Thickness(0, 2, 0, 4);
                right.Children.Add(elRow);
            }

            right.Children.Add(BuildBonusBar(offer.Bonus, isHigh));
        }
        else
        {
            var emptyText = new TextBlock
            {
                Text = "暂无数据",
                HorizontalAlignment = HorizontalAlignment.Right
            };
            emptyText.SetResourceReference(TextBlock.ForegroundProperty, "TextMuted");
            emptyText.SetResourceReference(TextBlock.FontSizeProperty, UiScaleManager.FontSizeMetaKey);
            right.Children.Add(emptyText);
            right.Children.Add(BuildBonusBar(null, isHigh: false));
        }

        Grid.SetColumn(right, 2);
        grid.Children.Add(right);

        card.Child = grid;
        return card;
    }

    private Border MakePill(string text, string bgKey, string borderKey, string fgKey)
    {
        var border = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(5, 1, 5, 1),
            VerticalAlignment = VerticalAlignment.Center
        };
        border.SetResourceReference(Border.BackgroundProperty, bgKey);
        border.SetResourceReference(Border.BorderBrushProperty, borderKey);

        var tb = new TextBlock
        {
            Text = text,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };
        tb.SetResourceReference(TextBlock.ForegroundProperty, fgKey);
        tb.SetResourceReference(TextBlock.FontSizeProperty, UiScaleManager.FontSizeBadgeKey);
        border.Child = tb;
        return border;
    }

    private Border BuildBonusBar(double? bonus, bool isHigh)
    {
        const double barWidth = 124;
        var track = new Border
        {
            Width = barWidth,
            Height = 4,
            CornerRadius = new CornerRadius(2),
            Margin = new Thickness(0, bonus.HasValue ? 0 : 6, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Right
        };
        if (TryFindResource("ProgressTrack") != null)
            track.SetResourceReference(Border.BackgroundProperty, "ProgressTrack");
        else
            track.SetResourceReference(Border.BackgroundProperty, "BorderSubtle");

        if (bonus.HasValue)
        {
            double ratio = Math.Clamp((bonus.Value - 25.0) / 35.0, 0.05, 1.0);
            var fill = new Border
            {
                Width = Math.Max(6, barWidth * ratio),
                Height = 4,
                CornerRadius = new CornerRadius(2),
                HorizontalAlignment = HorizontalAlignment.Left
            };
            fill.SetResourceReference(Border.BackgroundProperty,
                isHigh ? "AccentGold" : (bonus.Value >= 42.0 ? "AccentPrimary" : "TextMuted"));
            track.Child = fill;
        }
        return track;
    }

    /// <summary>
    /// 按 Warframe 游戏内官方原版图标与合成属性公式渲染元素标签：
    /// 单元素如「[火] 火焰」，合成元素如「[辐射] 辐射 ([火] + [电])」、「[磁力] 磁力 ([冰] + [电])」。
    /// </summary>
    private StackPanel BuildElementDisplay(string element, double iconSize, bool showFormula, bool compactText)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var icon = CreateElementIcon(element, iconSize);
        icon.Margin = new Thickness(0, 0, compactText ? 3 : 5, 0);
        panel.Children.Add(icon);

        var name = new TextBlock
        {
            Text = element,
            FontWeight = compactText ? FontWeights.Medium : FontWeights.Bold,
            VerticalAlignment = VerticalAlignment.Center
        };
        name.SetResourceReference(TextBlock.ForegroundProperty, NemesisShopService.ElementColorKey(element));
        name.SetResourceReference(TextBlock.FontSizeProperty, compactText ? UiScaleManager.FontSizeBadgeKey : UiScaleManager.FontSizeBodyKey);
        panel.Children.Add(name);

        if (showFormula)
        {
            (string First, string Second)? components = element switch
            {
                "辐射" => ("火焰", "电击"),
                "磁力" => ("冰冻", "电击"),
                _ => null
            };
            if (components is var (a, b))
            {
                double subSize = Math.Max(14, iconSize - 4);
                panel.Children.Add(MakeFormulaText(" ("));
                panel.Children.Add(CreateElementIcon(a, subSize));
                panel.Children.Add(MakeFormulaText(" + "));
                panel.Children.Add(CreateElementIcon(b, subSize));
                panel.Children.Add(MakeFormulaText(")"));
            }
        }

        return panel;
    }

    private TextBlock MakeFormulaText(string text)
    {
        var tb = new TextBlock
        {
            Text = text,
            VerticalAlignment = VerticalAlignment.Center
        };
        tb.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
        tb.SetResourceReference(TextBlock.FontSizeProperty, UiScaleManager.FontSizeMetaKey);
        return tb;
    }

    private bool IsDarkThemeActive()
    {
        if (TryFindResource("BgCanvas") is SolidColorBrush b)
        {
            double lum = b.Color.R * 0.299 + b.Color.G * 0.587 + b.Color.B * 0.114;
            return lum < 128;
        }
        return true;
    }

    private static readonly Dictionary<string, BitmapImage> ElementIcons = BuildElementIcons();
    private static readonly Dictionary<string, BitmapImage> WeaponIcons = new(StringComparer.OrdinalIgnoreCase);

    private static Dictionary<string, BitmapImage> BuildElementIcons()
    {
        var files = new (string Element, string File)[]
        {
            ("火焰", "Heat.png"),
            ("冰冻", "Cold.png"),
            ("电击", "Electricity.png"),
            ("毒素", "Toxin.png"),
            ("冲击", "Impact.png"),
            ("辐射", "Radiation.png"),
            ("磁力", "Magnetic.png")
        };
        var map = new Dictionary<string, BitmapImage>(StringComparer.Ordinal);
        foreach (var (element, file) in files)
        {
            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.UriSource = new Uri($"pack://application:,,,/WfToolbox;component/Assets/Elements/{file}");
                bmp.DecodePixelWidth = 48;
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.EndInit();
                bmp.Freeze();
                map[element] = bmp;
            }
            catch { }
        }
        return map;
    }

    private static BitmapImage? GetWeaponImage(string iconFile)
    {
        if (string.IsNullOrWhiteSpace(iconFile)) return null;
        if (WeaponIcons.TryGetValue(iconFile, out var cached)) return cached;
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.UriSource = new Uri($"pack://application:,,,/WfToolbox;component/Assets/NemesisWeapons/{iconFile}");
            bmp.DecodePixelWidth = 160;
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.EndInit();
            bmp.Freeze();
            WeaponIcons[iconFile] = bmp;
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    private static FrameworkElement CreateElementIcon(string element, double size)
    {
        var img = new System.Windows.Controls.Image
        {
            Width = size,
            Height = size,
            Stretch = Stretch.Uniform,
            VerticalAlignment = VerticalAlignment.Center,
            Source = ElementIcons.GetValueOrDefault(element)
        };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        return img;
    }

    private void UpdateResponsiveLayout(double width)
    {
        if (ShopsGrid == null || width <= 0) return;
        bool shouldStack = width < SideBySideMinWidth;
        if (shouldStack == _isStackedLayout) return;
        _isStackedLayout = shouldStack;

        if (shouldStack)
        {
            LeftCol.Width = new GridLength(1, GridUnitType.Star);
            MidGapCol.Width = new GridLength(0);
            RightCol.Width = new GridLength(0);
            MidGapRow.Height = new GridLength(10);
            Grid.SetRow(TenetCard, 2);
            Grid.SetColumn(TenetCard, 0);
        }
        else
        {
            LeftCol.Width = new GridLength(1.04, GridUnitType.Star);
            MidGapCol.Width = new GridLength(12);
            RightCol.Width = new GridLength(0.96, GridUnitType.Star);
            MidGapRow.Height = new GridLength(0);
            Grid.SetRow(TenetCard, 0);
            Grid.SetColumn(TenetCard, 2);
        }
    }

    private void View_SizeChanged(object sender, SizeChangedEventArgs e) =>
        UpdateResponsiveLayout(e.NewSize.Width);

    private void View_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsVisible)
        {
            UpdateResponsiveLayout(ActualWidth);
            RefreshBoard();
            _ = TriggerCloudRefreshAsync();
        }
    }

    private async Task TriggerCloudRefreshAsync()
    {
        try
        {
            bool changed = await NemesisShopService.SyncFromCloudAsync(DateTime.UtcNow).ConfigureAwait(false);
            if (changed)
                await Dispatcher.InvokeAsync(RefreshBoard);
        }
        catch { }
    }

    private void Threshold_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_uiSyncing || ThresholdCombo.SelectedIndex < 0) return;
        int[] thresholds = [45, 50, 55, 58];
        if (ThresholdCombo.SelectedIndex < thresholds.Length)
        {
            var state = NemesisShopService.LoadState();
            state.HighBonusThreshold = thresholds[ThresholdCombo.SelectedIndex];
            NemesisShopService.SaveState(state);
            RefreshBoard();
        }
    }

    private void CodaToggleGroup_Click(object sender, RoutedEventArgs e)
    {
        _previewOtherCodaGroup = !_previewOtherCodaGroup;
        RefreshBoard();
    }

    private void CodaRotatedAck_Click(object sender, RoutedEventArgs e)
    {
        var cycle = NemesisShopService.GetCycleInfo(NemesisShopKind.CodaEleanor, DateTime.UtcNow);
        var state = NemesisShopService.LoadState();
        state.LastSeenCodaCycleId = cycle.CycleId;
        NemesisShopService.SaveState(state);
        RefreshBoard();
    }
}

using System.Windows;
using WpfApp = System.Windows.Application;

namespace WfToolbox.App.Services;

/// <summary>
/// 原生无损界面缩放引擎：将语义化字号与关键布局尺寸按缩放比例计算后全部取整为精确整数像素，
/// 写入 Application.Resources 供全软件 DynamicResource 实时响应，彻底消除 ScaleTransform 导致的亚像素字体发虚。
/// </summary>
public static class UiScaleManager
{
    public const int MinPercent = 90;
    public const int MaxPercent = 150;
    public const int DefaultPercent = 100;

    // 语义字号键名（供 XAML DynamicResource 与 C# SetResourceReference 共用）
    public const string FontSizePageTitleKey = "FontSizePageTitle";
    public const string FontSizeSectionTitleKey = "FontSizeSectionTitle";
    public const string FontSizePriceKey = "FontSizePrice";
    public const string FontSizeCardTitleKey = "FontSizeCardTitle";
    public const string FontSizeNavKey = "FontSizeNav";
    public const string FontSizeBodyKey = "FontSizeBody";
    public const string FontSizeMetaKey = "FontSizeMeta";
    public const string FontSizeBadgeKey = "FontSizeBadge";
    public const string FontSizeMicroKey = "FontSizeMicro";

    // 关键布局尺寸键名
    public const string UiTitleBarHeightKey = "UiTitleBarHeight";
    public const string UiTitleChromeBtnWidthKey = "UiTitleChromeBtnWidth";
    public const string UiBottomBarHeightKey = "UiBottomBarHeight";
    public const string UiNavExpandedWidthKey = "UiNavExpandedWidth";
    public const string UiNavCollapsedWidthKey = "UiNavCollapsedWidth";
    public const string UiRightDrawerWidthKey = "UiRightDrawerWidth";

    public sealed record UiScaleMetrics(
        int Percent,
        double PageTitle,
        double SectionTitle,
        double Price,
        double CardTitle,
        double Nav,
        double Body,
        double Meta,
        double Badge,
        double Micro,
        double TitleBarHeight,
        double TitleChromeBtnWidth,
        double BottomBarHeight,
        double NavExpandedWidth,
        double NavCollapsedWidth,
        double RightDrawerWidth);

    public static int CurrentPercent { get; private set; } = DefaultPercent;
    public static UiScaleMetrics Current { get; private set; } = Compute(DefaultPercent);

    public static event Action<UiScaleMetrics>? ScaleChanged;

    public static int NormalizePercent(double value) =>
        (int)Math.Round(Math.Clamp(value, MinPercent, MaxPercent) / 5.0) * 5;

    private static double SnapInt(double basePx, double scale, double minPx) =>
        Math.Max(minPx, Math.Round(basePx * scale, MidpointRounding.AwayFromZero));

    /// <summary>
    /// 按比例计算纯整数像素字号与布局尺寸。
    /// 100% 基准: 18 / 15 / 15 / 14 / 14 / 13 / 12 / 11
    /// 110% 推荐: 20 / 17 / 17 / 15 / 15 / 14 / 13 / 12（与实机对比黄金层次完全一致）
    /// </summary>
    public static UiScaleMetrics Compute(int percent)
    {
        int p = NormalizePercent(percent);
        double s = p / 100.0;
        return new UiScaleMetrics(
            Percent: p,
            PageTitle: SnapInt(18.0, s, 16.0),
            SectionTitle: SnapInt(15.2, s, 14.0),
            Price: SnapInt(15.2, s, 14.0),
            CardTitle: SnapInt(13.8, s, 13.0),
            Nav: SnapInt(13.6, s, 13.0),
            Body: SnapInt(12.8, s, 12.0),
            Meta: SnapInt(11.8, s, 11.0),
            Badge: SnapInt(11.0, s, 10.0),
            Micro: SnapInt(10.0, s, 10.0),
            TitleBarHeight: SnapInt(36.0, s, 34.0),
            TitleChromeBtnWidth: SnapInt(42.0, s, 38.0),
            BottomBarHeight: SnapInt(32.0, s, 30.0),
            NavExpandedWidth: SnapInt(178.0, s, 166.0),
            NavCollapsedWidth: SnapInt(58.0, s, 54.0),
            RightDrawerWidth: SnapInt(292.0, s, 272.0)
        );
    }

    public static UiScaleMetrics ApplyScale(int percent)
    {
        var m = Compute(percent);
        CurrentPercent = m.Percent;
        Current = m;

        var res = WpfApp.Current?.Resources;
        if (res != null)
        {
            res[FontSizePageTitleKey] = m.PageTitle;
            res[FontSizeSectionTitleKey] = m.SectionTitle;
            res[FontSizePriceKey] = m.Price;
            res[FontSizeCardTitleKey] = m.CardTitle;
            res[FontSizeNavKey] = m.Nav;
            res[FontSizeBodyKey] = m.Body;
            res[FontSizeMetaKey] = m.Meta;
            res[FontSizeBadgeKey] = m.Badge;
            res[FontSizeMicroKey] = m.Micro;

            res[UiTitleBarHeightKey] = m.TitleBarHeight;
            res[UiTitleChromeBtnWidthKey] = m.TitleChromeBtnWidth;
            res[UiBottomBarHeightKey] = m.BottomBarHeight;
            res[UiNavExpandedWidthKey] = m.NavExpandedWidth;
            res[UiNavCollapsedWidthKey] = m.NavCollapsedWidth;
            res[UiRightDrawerWidthKey] = m.RightDrawerWidth;
        }

        ScaleChanged?.Invoke(m);
        return m;
    }
}

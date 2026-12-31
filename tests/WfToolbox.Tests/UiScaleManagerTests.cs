using WfToolbox.App.Services;
using Xunit;

namespace WfToolbox.Tests;

public class UiScaleManagerTests
{
    [Theory]
    [InlineData(50, 90)]
    [InlineData(90, 90)]
    [InlineData(92, 90)]
    [InlineData(93, 95)]
    [InlineData(100, 100)]
    [InlineData(110, 110)]
    [InlineData(123, 125)]
    [InlineData(150, 150)]
    [InlineData(200, 150)]
    public void NormalizePercent_ClampsAndRoundsTo5PercentSteps(double raw, int expected)
    {
        Assert.Equal(expected, UiScaleManager.NormalizePercent(raw));
    }

    [Theory]
    [InlineData(90)]
    [InlineData(100)]
    [InlineData(105)]
    [InlineData(110)]
    [InlineData(115)]
    [InlineData(120)]
    [InlineData(130)]
    [InlineData(150)]
    public void Compute_ProducesExactIntegerPixelMetricsAndMonotonicHierarchy(int percent)
    {
        var m = UiScaleManager.Compute(percent);

        double[] values =
        [
            m.PageTitle, m.SectionTitle, m.Price, m.CardTitle, m.Nav, m.Body, m.Meta, m.Badge, m.Micro,
            m.TitleBarHeight, m.TitleChromeBtnWidth, m.BottomBarHeight,
            m.NavExpandedWidth, m.NavCollapsedWidth, m.RightDrawerWidth
        ];

        // 每一项字号和关键布局尺寸都必须是精确整数，杜绝亚像素模糊
        foreach (double v in values)
            Assert.Equal(Math.Truncate(v), v);

        // 验证排版层次单调递减
        Assert.True(m.PageTitle > m.SectionTitle);
        Assert.True(m.SectionTitle >= m.CardTitle);
        Assert.True(m.CardTitle >= m.Body);
        Assert.True(m.Body >= m.Meta);
        Assert.True(m.Meta >= m.Badge);
        Assert.True(m.Badge >= m.Micro);
    }

    [Fact]
    public void Compute_At110Percent_MatchesRecommendedGoldenHierarchy()
    {
        var m = UiScaleManager.Compute(110);
        Assert.Equal(20, m.PageTitle);
        Assert.Equal(17, m.SectionTitle);
        Assert.Equal(15, m.CardTitle);
        Assert.Equal(15, m.Nav);
        Assert.Equal(14, m.Body);
        Assert.Equal(13, m.Meta);
        Assert.Equal(12, m.Badge);
    }
}

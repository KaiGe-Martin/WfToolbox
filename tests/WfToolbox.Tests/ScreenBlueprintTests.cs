using System.Drawing;
using WfToolbox.App.Services;
using Xunit;

namespace WfToolbox.Tests;

public class ScreenBlueprintTests
{
    [Fact]
    public void MatchesWrappedBlueprintsWithinOneColumnAndIgnoresPrices()
    {
        var codex = new DropCodexService();
        OcrLineItem Line(string text, int x, int y, int width) =>
            new() { Text = text, Bounds = new Rectangle(x, y, width, 36) };
        var hits = codex.FindScreenBlueprints([
            Line("195", 83, 27, 63), Line("65", 332, 23, 51),
            Line("Temple系统", 306, 179, 184), Line("Temple 机体", 559, 181, 183),
            Line("Temple头部神", 796, 181, 213), Line("蓝图", 361, 204, 74),
            Line("蓝图", 614, 204, 75), Line("Temple蓝图", 54, 206, 184),
            Line("经光元蓝图", 820, 207, 168)
        ]);
        Assert.Equal(new[] { "Temple Blueprint", "Temple Systems Blueprint", "Temple Chassis Blueprint",
            "Temple Neuroptics Blueprint" }, hits.Select(e => e.NameEn));
        Assert.StartsWith("195 律动心弦", hits[0].Sources[0].Detail);
        Assert.All(hits.Skip(1), entry => Assert.StartsWith("65 律动心弦", entry.Sources[0].Detail));
        Assert.All(hits, entry => Assert.Contains(entry.Sources, s => s.Where.Contains("至日广场")));
        Assert.Empty(codex.FindScreenBlueprints([Line("Temple系统", 306, 179, 184), Line("蓝图", 614, 204, 75)]));
    }
}

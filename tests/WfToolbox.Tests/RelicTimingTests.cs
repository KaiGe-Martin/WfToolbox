using WfToolbox.App.Services;
using Xunit;

namespace WfToolbox.Tests;

public class RelicTimingTests
{
    private const string Open = "Sys [Info]: VoidProjections: OpenVoidProjectionRewardScreenRMI";
    private const string Created = "Sys [Info]: Created /Lotus/Interface/ProjectionRewardChoice.swf";
    private const string Pause = "Script [Info]: ProjectionRewardChoice.lua: Pause countdown done";
    private const string Got = "Script [Info]: ProjectionRewardChoice.lua: Got rewards";
    private const string Close = "Script [Info]: ProjectionRewardChoice.lua: Selection countdown done";

    [Theory]
    [InlineData(5252, 0)]
    [InlineData(5000, 0)]
    [InlineData(209, 4791)]
    public void DelayedOpenUsesGameTimeAndOneRound(int age, int remaining)
    {
        var timing = new RelicTiming();
        timing.Observe(Open, 10000, age);
        timing.Observe(Created, 10000, age);
        var start = timing.Current!;
        Assert.Equal(10000 + remaining, start.ScanAt);
        timing.Observe(Pause, 10000 + remaining, 0);
        timing.Observe(Got, 10700 + remaining, 0);
        Assert.Equal(start.Id, timing.Current!.Id);
        Assert.True(timing.Current.Confirmed);
        Assert.Equal(25700 + remaining, timing.Current.EndAt);
        timing.Observe(Close, 25700 + remaining, 0);
        Assert.Null(timing.Current);
    }

    [Fact]
    public void DelayedRewardCannotReopenExpiredRoundOrTriggerNextRelic()
    {
        var timing = new RelicTiming();
        timing.Observe(Got, 20000, 15082);
        Assert.Null(timing.Current);
        timing.Observe(Created, 20100, 0);
        timing.Observe("ProjectionsCountdown.lua: Initialize timer false\t5", 20100, 0);
        timing.Observe("ProjectionRewardChoice.lua: Relic rewards initialized", 20100, 0);
        Assert.Null(timing.Current);
        timing.Observe(Got, 30000, 12000);
        Assert.Equal(33000, timing.Current!.EndAt);
        timing.Observe("ProjectionRewardChoice.lua: Reward choice force closed", 30500, 0);
        Assert.Null(timing.Current);
    }

    [Fact]
    public void PauseAndRequestCanIndependentlyStartDetectionWithoutCountdown()
    {
        var timing = new RelicTiming();
        timing.Observe(Pause, 100, 15);
        Assert.Equal(100, timing.Current!.ScanAt);
        var id = timing.Current.Id;
        timing.Observe("VoidProjections: GetVoidProjectionRewards", 105, 10);
        Assert.Equal(id, timing.Current.Id);
        timing.Observe("ProjectionsCountdown.lua: Initialize timer false\\t5", 1500, 0);
        Assert.Null(timing.Current);
        timing.Observe("VoidProjections: GetVoidProjectionRewards", 2000, 0);
        Assert.NotEqual(id, timing.Current!.Id);
        Assert.Equal(2000, timing.Current.ScanAt);
    }

    [Fact]
    public void BatchWithBothOpenAndCloseAndStartupReplayDoNotStartOcr()
    {
        var path = Path.GetTempFileName();
        try
        {
            using var watcher = new EeLogWatcherService(path);
            var rounds = new List<RelicRound?>();
            watcher.RelicChanged += rounds.Add;
            File.WriteAllText(path, $"1.0 {Open}\n6.5 {Got}\n");
            watcher.ReadIncremental(true);
            Assert.Empty(rounds);
            File.AppendAllText(path, $"21.5 {Close}\n30.0 {Open}\n35.0 {Pause}\n35.6 {Got}\n50.6 {Close}\n");
            watcher.ReadIncremental(false);
            Assert.Empty(rounds);
            File.AppendAllText(path, $"60.0 {Open}\n60.0 {Created}\n65.0 {Pause}\n");
            watcher.ReadIncremental(false);
            Assert.False(Assert.Single(rounds)!.Confirmed);
            File.AppendAllText(path, $"65.6 {Got}\n80.6 {Close}\n");
            watcher.ReadIncremental(false);
            Assert.Equal(2, rounds.Count);
            Assert.Null(rounds.Last());
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void BlankFrameAndUnstableLayoutCannotPublishSpeculativeCards()
    {
        using var band = new System.Drawing.Bitmap(960, 64);
        Assert.False(RelicOverlayService.HasTextEdges(band));
        using (var graphics = System.Drawing.Graphics.FromImage(band))
            graphics.DrawString("Prime Blueprint", System.Drawing.SystemFonts.DefaultFont, System.Drawing.Brushes.White, 10, 10);
        Assert.True(RelicOverlayService.HasTextEdges(band));
        var slots = new RewardSlots();
        var item = new MarketItemEntry { Slug = "forma_blueprint" };
        Assert.False(slots.Add([item, item], 0));
        Assert.False(slots.Add([item, item, null, null], 0));
        Assert.True(slots.Add([item, item, null, item], 0));
        Assert.Equal(2, slots.Items.Count(x => x != null));
        Assert.True(slots.Add([null, null, item, item], 0));
        Assert.Equal(3, slots.Items.Count(x => x != null));
    }

    [Fact]
    public void MergeMissingSlotsWithoutMixingLayoutsOrReplacingConfidentMatches()
    {
        MarketItemEntry Item(string name) => new() { Slug = name };
        var slots = new RewardSlots();
        slots.Add([Item("a"),Item("b"),null,null], 4);
        slots.Add([Item("other"),null,Item("c"),null], 4);
        slots.Add([null,Item("b"),null,Item("d")], 4);
        Assert.Equal(new[]{"a","b","c","d"}, slots.Items.Select(x=>x?.Slug));
        slots.Add([Item("x"),Item("y")], 2);
        Assert.Equal(new[]{"x","y"}, slots.Items.Select(x=>x?.Slug));
    }

    [Fact]
    public void OnlyCropOneMissingSlotAfterLayoutStabilizes()
    {
        var slots = new RewardSlots();
        var item = new MarketItemEntry { Slug = "part" };
        slots.Add([null, item, item, item], 0);
        Assert.Equal(-1, slots.SingleMissing(0));
        slots.Add([null, item, item, item], 0);
        Assert.Equal(0, slots.SingleMissing(0));
        Assert.Equal(-1, slots.SingleMissing(3));
        slots.Add([item, null, item], 3);
        Assert.Equal(1, slots.SingleMissing(3));
        slots.Add([null, item, null], 3);
        Assert.True(slots.Complete(0));
        Assert.False(slots.Complete(4));
        slots.Add([item, item], 2);
        Assert.False(slots.Complete(0));
        Assert.True(slots.Complete(2));
    }

    [Theory]
    [InlineData(4, 0, -360)]
    [InlineData(4, 2, 120)]
    [InlineData(3, 1, 0)]
    public void MissingSlotKeepsScreenOffset(int count, int slot, int center)
    {
        var crop = RelicOverlayService.SlotBounds(new(-480, 350, 960, 96), 240, count, slot);
        Assert.Equal(new System.Drawing.Rectangle(center - 115, 350, 230, 96), crop);
    }

    [Theory]
    [InlineData("Forma 蓝图", "Forma 蓝图")]
    [InlineData("FORMA BLUEPRINT", "Forma 蓝图")]
    [InlineData("Forma 蓝图 ×2", "Forma 蓝图 ×2")]
    [InlineData("2X Forma Blueprint", "Forma 蓝图 ×2")]
    public void FormaDoesNotBlockOtherRewardsOrInventPrices(string text, string expected)
    {
        var forma = RelicOverlayService.MatchForma(text);
        Assert.NotNull(forma);
        var cards = RelicOverlayService.BuildOverlayCards([
            new(forma, null, false, false, null),
            new(new MarketItemEntry { Slug = "part" }, new MarketPriceResult { LowestPlatinum = 25 }, false, false, null)
        ]);
        Assert.Equal(expected, forma.NameZh);
        Assert.Equal(2, cards.Count);
        Assert.Equal(System.Windows.Visibility.Hidden, cards[0].CardVisibility);
        Assert.Equal(System.Windows.Visibility.Visible, cards[1].CardVisibility);
        Assert.Contains("最高白金", cards[1].RecommendBadge);
        Assert.Null(RelicOverlayService.MatchForma("Aura Forma Blueprint"));
        Assert.Null(RelicOverlayService.MatchForma("Forma"));
    }
}

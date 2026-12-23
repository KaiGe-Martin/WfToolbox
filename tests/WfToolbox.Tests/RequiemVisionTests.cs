using WfToolbox.App.Services;
using Xunit;

namespace WfToolbox.Tests;

public class RequiemVisionTests
{
    [Fact]
    public void BonusAndHistoryNeedIndependentConfirmation()
    {
        var first = new RequiemVision.Trial("Ris", "Netra", "", 1);
        var second = new RequiemVision.Trial("Xata", "Ris", "Netra", 3);
        var a = new RequiemVision.Frame(["", "", ""], ["Ris"], 49, [first, second]);
        var b = new RequiemVision.Frame(["", "", ""], ["Ris"], 46, [first]);
        var partial = RequiemVision.Resolve([a, b], false);
        Assert.Null(partial.Trials);
        Assert.Equal(0, partial.Bonus);
        var confirmed = RequiemVision.Resolve([a, b, a with { Trials = [first, second] }], false);
        Assert.Equal(49, confirmed.Bonus);
        Assert.Null(confirmed.Trials);
        var history = RequiemVision.Resolve([a, b, a, a, a, a, a], false);
        Assert.Equal(new[] { first, second }, history.Trials);
        Assert.Equal("Ris", Assert.Single(confirmed.Known));
        Assert.Empty(confirmed.Slots);
    }

    [Fact]
    public void HistorySurvivesReequipBlankFramesAndIndependentRowAnimation()
    {
        var frames = new List<RequiemVision.Frame>();
        for (int i = 0; i < 12; i++)
        {
            string one = i % 4 == 0 ? "?" : i < 6 ? "Fass" : "Lohk";
            string two = i % 3 == 0 ? "?" : i < 5 ? "Netra" : "Jahu";
            frames.Add(new(["Ris","Fass","Khra"], [], 0, [
                i == 4 ? new("", "", "", -1) : new("Xata", two, "Ris", 2),
                new(one, "Ris", "", 1),
                new(i == 8 ? "Jahu" : "Netra", "", "", 1)
            ]));
        }
        var result = RequiemVision.Resolve(frames, false);
        Assert.Equal(new[] { "Ris", "Fass", "Khra" }, result.Slots);
        Assert.Equal(new RequiemVision.Trial[] {
            new("Xata", "Oull", "Ris", 2), new("Oull", "Ris", "", 1), new("Netra", "", "", 1)
        }, result.Trials);
    }

    [Fact]
    public void CurrentWildcardDoesNotFillUnreadableHistoryOrRedSlots()
    {
        var frames = Enumerable.Range(0, 12).Select(i => new RequiemVision.Frame(
            [i < 6 ? "Ris" : "Fass", "Xata", "Netra"], [], 0,
            [new("?", "Ris", "", 1), new(i < 6 ? "Ris" : "Fass", "", "", 0),
             new("Khra", "Netra", "", 1)])).ToList();
        var result = RequiemVision.Resolve(frames, true);
        Assert.Equal("Oull", result.Slots[0]);
        Assert.Equal("Khra", Assert.Single(result.Trials!).First);
    }

    [Theory]
    [InlineData("Corpus", 1)]
    [InlineData("Grineer", 0)]
    public void ManualDetailsDoNotRequireBirthPopup(string faction, int mode)
    {
        using var watcher = new EeLogWatcherService("unused");
        var events = new List<int>();
        watcher.LichScreenOpened += events.Add;
        watcher.LichIntro += _ => Assert.Fail("Birth prompt");
        watcher.ProcessLine("29290.598 Sys [Info]: Created /Lotus/Interface/Test/NemesisTest.swf");
        watcher.ProcessLine($"29290.875 Script [Info]: SetupNemesis.lua: mission, faction, ally; false, {faction}, false");
        Assert.Equal(mode, Assert.Single(events));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void ChangingSymbolIsOullAndRevealsAreUnordered(int index)
    {
        var frames = new List<RequiemVision.Frame>();
        string[] slots = ["Netra", "Ris", "Xata"];
        for (int i = 0; i < 12; i++)
        {
            var current = slots.ToArray();
            current[index] = new[] { "Xata", "Xata", "", "Vome", "Vome", "Jahu" }[i % 6];
            frames.Add(new(current, i % 2 == 0 ? ["Fass","Ris",""] : ["Ris","Jahu","Fass"]));
        }
        slots[index] = "Oull";
        var result = RequiemVision.Resolve(frames, true);
        Assert.Equal(slots, result.Slots);
        Assert.Equal(new[] { "Fass", "Jahu", "Ris" }, result.Known.Order());
    }

    [Fact]
    public void TransientAndRepeatedReadingsAreNotNewCards()
    {
        var regular = new RequiemVision.Frame(["Netra","Ris","Xata"], ["","",""]);
        var frames = Enumerable.Repeat(regular, 11).ToList();
        frames.Add(new(["Jahu","Ris","Xata"], ["Ris","Ris","Ris"]));
        Assert.Empty(RequiemVision.Resolve([regular], false).Slots);
        Assert.Empty(RequiemVision.Resolve(frames, true).Slots);
        var result = RequiemVision.Resolve(frames, false);
        Assert.Equal(regular.Slots, result.Slots);
        Assert.Empty(result.Known);
    }
}

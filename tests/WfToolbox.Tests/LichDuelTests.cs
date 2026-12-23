using WfToolbox.App.Services;
using Xunit;

namespace WfToolbox.Tests;

public class LichDuelTests
{
    private readonly MissionRunJournal _journal = new(Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json"));
    private readonly LichDuelLog _log = new();
    private readonly List<LichDuel> _events = [];

    public LichDuelTests()
    {
        _log.Changed += _events.Add;
        _journal.Observe("0.000 Sys [Diag]: Current time: [UTC: Wed Dec 23 16:00:00 2026]", "Me", true);
    }

    private void Line(string text) => _log.Observe("1.000 Script [Info]: " + text, "Me", _journal, true);
    private void Start(string who, string faction = "Grineer")
    {
        Line("NemesisMission.lua: target player: " + who);
        Line("SetupNemesis.lua: mission, faction, ally; true, " + faction + ", false");
    }

    [Fact]
    public void OnlyOwnFailedStabEndsAttempt()
    {
        Start("Me");
        Line("KuvaLichFinisher.lua: lich finisher success. passcodenumber: 1 final stab: false flees: false");
        Line("Ending nemesis encounter, next encounter can start in -1 seconds");
        Start("Other");
        Line("KuvaLichFinisher.lua: KuvaLichFinisher ending encounter for wrong stab");
        Assert.Empty(_events);
        Start("Me");
        Line("KuvaLichFinisher.lua: lich finisher success. passcodenumber: 1 final stab: false flees: false");
        Line("KuvaLichFinisher.lua: KuvaLichFinisher ending encounter for wrong stab");
        Line("KuvaLichFinisher.lua: KuvaLichFinisher ending encounter for wrong stab");
        var evt = Assert.Single(_events);
        Assert.Equal(1, evt.Passed);
        Assert.True(evt.Replay);
        Assert.NotEqual(default, evt.Time);
    }

    [Theory]
    [InlineData("Corpus", 1)]
    [InlineData("Grineer", 0)]
    public void FlightAndFinalSettlementAreSeparate(string faction, int mode)
    {
        Start("Me", faction);
        Line("KuvaLichFinisher.lua: lich finisher success. passcodenumber: 3 final stab: true flees: true");
        Assert.False(Assert.Single(_events).Finished);
        foreach (bool success in new[] { false, true })
        {
            Line("SyncAutoPopulatedConsumables for mission MT_RAILJACK with location CrewShipGenericTunnel");
            Start("Me", faction);
            Line("Ending nemesis encounter, next encounter can start in 1 seconds");
            Line("NemesisAssassinate.lua: Lich killed, unlocking door");
            Assert.Single(_events);
            Line("GiveMissionRewards. success=" + (success ? "true" : "false"));
        }
        Assert.Equal(2, _events.Count);
        Assert.Equal(mode, _events.Last().Mode);
        Assert.True(_events.Last().Finished);
    }
}

using WfToolbox.App.Services;
using Xunit;

namespace WfToolbox.Tests;

public class CodaSyncTests
{
    private readonly CodaLog _log = new();
    private readonly MissionRunJournal _clock = new();
    private readonly List<CodaEvent> _events = [];
    private int _second;

    public CodaSyncTests()
    {
        _clock.Observe("0.096 Sys [Diag]: Current time: [UTC: Tue Dec 22 15:30:21 2026]", "Me", true);
        _log.Changed += _events.Add;
    }

    private void Line(string text) => _log.Observe($"{++_second}.123 Script [Info]: {text}", "Me", _clock, false);

    private void Start(string node = "SolNode854")
    {
        Line("SyncAutoPopulatedConsumables for mission MT_EXTERMINATION with location " + node);
        Line("NemesisMission.lua: nemesis profile add for Me");
        Line("NemesisMission.lua: nemesis spawn chance: 0.75");
    }

    private void Stab(string player, string flee)
    {
        Line("NemesisMission.lua: target player: " + player);
        Line("KuvaLichFinisher.lua: reporting simple passcode guess 904");
        Line("KuvaLichFinisher.lua: lich finisher success. passcodenumber: 1 final stab: true flees: " + flee);
    }

    [Fact]
    public void DuplicateRewardsAndOtherPlayersDoNotInflateProgress()
    {
        Start("SolNode855");
        Stab("Me", "true");
        Assert.Empty(_events);
        Start();
        Stab("Other", "true");
        Line("EndOfMatch.lua: GiveMissionRewards. success=true");
        Line("EndOfMatch.lua: GiveMissionRewards. success=true");
        Assert.Equal(5, _events.Sum(e => e.Gain));
        Assert.DoesNotContain(_events, e => e.Step == CodaStep.Fled);
    }

    [Fact]
    public void BoostsCountOnceAndBrokenModCanBeReplaced()
    {
        void Install(string mod, string state) =>
            Line($"DiegeticUpgradeCards.lua: mod: {state} (/Lotus/Upgrades/Mods/DataSpike/Potency/{mod}Mod)");
        const string large = "GainAntivirusLargeOnSingleUse";
        Install(large, "即刻安保 - installed: true");
        Install(large, "即刻安保已损坏 - installed: false");
        Assert.Empty(_log.Boosts);
        Assert.Equal("即刻安保", Assert.Single(_log.Broken));
        Install(large, "即刻安保 - installed: true");
        Install("GainAntivirusOnUse", "免疫护盾 - installed: true");
        Assert.Empty(_log.Broken);
        Start();
        Stab("Me", "false");
        Line("EndOfMatch.lua: GiveMissionRewards. success=true");
        Assert.Equal(35, _events.Sum(e => e.Gain));
        Assert.Equal(3, Assert.Single(_events.Last().Cards!));
    }

    [Fact]
    public void MissAndFinalStabSurviveAborting()
    {
        Start();
        Line("NemesisMission.lua: nemesis roll: 0.967");
        Assert.Equal(CodaStep.Miss, _events.Last().Step);
        Start();
        Line("NemesisMission.lua: nemesis roll: 0.401");
        Assert.Equal(CodaStep.Spawn, _events.Last().Step);
        Stab("Me", "true");
        Line("TopMenu.lua: Abort: host/no session");
        Assert.Equal(CodaStep.Fled, _events.Last().Step);
    }

    [Fact]
    public void PersonalRailjackFinishRequiresPersonalResult()
    {
        Line("InfestedLichBoss.lua: Me: WAITING");
        Line("NemesisMission.lua: target player: Me");
        Line("FinisherAction::Execute for explicit finisher /Lotus/Types/Enemies/InfestedLich/TestFinisherKill");
        Line("InfestedLichBoss.lua: Other: DEFEATED");
        Line("InfestedLichBoss.lua: ModeState = Done (ModeState)");
        Assert.Empty(_events);
        Line("InfestedLichBoss.lua: Me: DEFEATED");
        Assert.True(Assert.Single(_events).Kill);
    }
}

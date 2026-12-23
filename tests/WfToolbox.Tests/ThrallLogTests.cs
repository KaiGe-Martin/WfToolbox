using WfToolbox.App.Services;
using WfToolbox.App.Views;
using Xunit;

namespace WfToolbox.Tests;

public class ThrallLogTests
{
    const string Node = "Set squad mission: {\"name\":\"SolNode26_Nemesis\",\"nemesis\":{\"faction\":0,\"rank\":0}}";
    const string Start = "SyncAutoPopulatedConsumables for mission MT_DEFENSE with location SolNode26";
    [Fact]
    public void RegionReplayIsSilentAndEnemyEventsDoNotRefreshTheView()
    {
        var w = new EeLogWatcherService("unused");
        int changes = 0;
        w.Thralls.RegionChanged += _ => changes++;
        w.ProcessLine(Node, true);
        w.ProcessLine(Start, true);
        w.ProcessLine("LotusGameRules.lua: henchman spawned -- expceted total=5");
        w.ProcessLine("KuvaLichFinisher.lua: Finisher animation failed for TennoAvatar1 on GrineerChargerAvatar2");
        Assert.Equal(0, changes);
        Assert.Equal(EeLogWatcherService.ResolveNodeLabel("SolNode26").Split(" · ")[0], w.Thralls.Region);
    }

    [Fact]
    public void RecommendationsFollowAvailableRequiems()
    {
        Assert.DoesNotContain("生存", LichView.MissionAdvice(0,true,false,0,"地球"));
        Assert.Contains("挖掘", LichView.MissionAdvice(1,true,false,0,"地球"));
        Assert.DoesNotContain("捕获", LichView.MissionAdvice(2,true,false,0,"赛德娜"));
        Assert.Contains("攒低语", LichView.MissionAdvice(2,false,false,0));
        Assert.Contains("找本体", LichView.MissionAdvice(2,true,false,0));
        Assert.Contains("找本体", LichView.MissionAdvice(3,false,false,0));
        Assert.Contains("库存 3", LichView.MissionAdvice(2,true,true,3));
    }
}

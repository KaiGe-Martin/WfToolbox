using System.Windows.Media;
using WfToolbox.App.Services;
using Xunit;

namespace WfToolbox.Tests;

public class CodexLoadingTests
{
    [Fact]
    public async Task NightwaveStoreLinksBothWaysAndKeepsCircuitAndLandingCraft()
    {
        var codex = new DropCodexService(false, new MarketService());
        await codex.IndexReady;
        var store = codex.FindExact("午夜电波商店");
        Assert.NotNull(store);
        Assert.Same(store, codex.FindExact("诺拉商店"));
        Assert.Contains(store, codex.Search("午夜电波"));
        Assert.Contains(codex.FindExact("Nightwave")!.Sources, s => s.Kind == "制作材料");
        var aura = codex.FindExact("腐蚀投射")!;
        Assert.Contains(aura.Sources, s => s.Target == store.NameEn && s.Detail == "20 代币" && s.Kind == "轮换兑换");
        Assert.Contains(aura.Sources, s => s.Where.Contains("无尽回廊 第1阶"));
        Assert.Contains(aura.Sources, s => s.Where.Contains("无尽回廊 第3阶"));
        Assert.Contains(store.Sources, s => s.Target == aura.NameEn);
        foreach (var offer in store.Sources.Where(s => s.Target != null))
            Assert.Single(codex.FindExact(offer.Target)!.Sources, s => s.Target == store.NameEn);
    }

    [Fact]
    public async Task AsyncIndexIncludesTauSourcesAndOldModNames()
    {
        var codex = new DropCodexService(false, new MarketService());
        await codex.IndexReady;
        Assert.True(codex.IsLoaded);
        var mod = codex.FindExact("Caustic Induction");
        Assert.NotNull(mod);
        Assert.Same(mod, codex.FindExact("Caustic Trigger"));
        Assert.Same(mod, codex.Search("caustic trigger", category: "MOD").First());
        Assert.Contains(mod.Sources, s => s.Where.Contains("Sump Captor"));
        Assert.Equal("赋能", codex.FindExact("Secondary Targe")?.Category);
        Assert.DoesNotContain(codex.Entries, e => e.Sources.Any(s => s.Where.StartsWith("TAU 版本 · 熔城 / 佩里塔")));
    }

    [Fact]
    public void RepeatedImageRequestsUseOneSlotAndOldestImageIsEvicted()
    {
        var service = new ItemVisualService();
        var original = new DrawingImage();
        var replacement = new DrawingImage();
        service.RememberImage("first", original);
        for (int i = 1; i < 512; i++)
        {
            Assert.Same(original, service.RememberImage("first", replacement));
            service.RememberImage(i.ToString(), original);
        }
        Assert.Same(original, service.RememberImage("first", replacement));
        service.RememberImage("extra", original);
        Assert.Same(replacement, service.RememberImage("first", replacement));
    }
}

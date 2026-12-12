using System.Windows.Media;
using WfToolbox.App.Services;
using Xunit;

namespace WfToolbox.Tests;

public class CodexLoadingTests
{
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

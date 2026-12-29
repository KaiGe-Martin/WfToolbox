using System.Windows.Media;
using WfToolbox.App.Services;
using Xunit;

namespace WfToolbox.Tests;

public class CodexLoadingTests
{
    [Fact]
    public async Task NormalEquipmentIncludesBlueprintDropsAndArcanesUseClientNames()
    {
        var codex = new DropCodexService(false, new MarketService());
        await codex.IndexReady;
        var ash = codex.FindExact("Ash Systems")!;
        Assert.Contains(ash.Sources, r => r.Kind == "制作材料");
        Assert.Contains(ash.Sources, r => r.Kind == "蓝图来源" && r.Where.Contains("无垠华盖 (生存 · A轮)")
            && r.Detail == "13.33%" && codex.FindExact(r.Target!) != null);
        Assert.Contains(ash.Sources, r => r.Where.Contains("虹桥回声 (歼灭)") && r.Detail == "4.88%");
        Assert.Contains(codex.FindExact("Stahlta")!.Sources, r => r.Kind == "蓝图来源" && r.Where == "豺狼");
        Assert.Contains(codex.FindExact("Mesa Chassis")!.Sources, r => r.Target == "Eris / Mutalist Alad V Assassinate");
        Assert.Contains(codex.FindExact("Trumna Stock")!.Sources, r => r.Where.Contains("父亲"));
        Assert.Contains(codex.FindExact("Volt Systems")!.Sources, r => r.Where.Contains("Tenno 实验室"));
        var missing = codex.Entries.Where(e => !e.NameEn.Contains(" Prime") &&
            new[] { " Systems", " Chassis", " Neuroptics", " Barrel", " Receiver", " Stock", " Blade", " Grip", " Hilt" }
                .Any(suffix => e.NameEn.EndsWith(suffix, StringComparison.Ordinal)) &&
            e.Sources.Count > 0 && e.Sources.All(r => r.Kind is "制作材料" or "制作费用")).Select(e => e.NameEn);
        Assert.Empty(missing);
        Assert.All(codex.FindExact("赋能·电池")!.Sources, r => Assert.Contains("扬升", r.Where));
        Assert.DoesNotContain(codex.Entries, e => e.Sources.Any(r => r.Where.StartsWith("Sister Of Parvos (Ascension")));
        Assert.Same(codex.FindExact("Arcane Transposition"), codex.FindExact("赋能·转化"));
        Assert.Same(codex.FindExact("赋能·移位"), codex.FindExact("赋能·转化"));
    }

    [Fact]
    public void ResourceOcrPrefersTheBaseItemAndKeepsRecipesSeparate()
    {
        var codex = new DropCodexService();
        foreach (var (text, name, region) in new[] {
            ("1,200 × 生 物 质", "生物质", "天王星"), ("铁氧体 × 320", "铁氧体", "地球"),
            ("电磁力场装置 2/5", "电磁力场装置", "入侵任务"),
            ("2× 神经传感器", "神经传感器", "木星"), ("奥罗金电池", "奥罗金电池", "谷神星"),
            ("氩结晶", "氩结晶", "虚空"), ("镓", "镓", "火星"), ("碲", "碲", "天王星"),
            ("虚空光体", "虚空光体", "虚空裂缝"), ("Neurodes", "神经元", "月球") })
        {
            var item = codex.FindScreenEntry([text]);
            Assert.Equal(name, item?.NameZh);
            Assert.Equal("资源与杂项", item!.Category);
            Assert.Contains(region, item.Sources[0].Where);
            Assert.DoesNotContain(item.Sources, s => s.Kind is "制作费用" or "制作材料");
        }
        Assert.Equal("神经传感器", codex.FindScreenEntry(["神经传", "感器"])?.NameZh);
        Assert.Equal("虚空", codex.FindExact("氩结晶")!.Sources[0].Where);
        Assert.Contains(codex.FindExact("氩结晶")!.Sources, s => s.Where.Contains("储藏箱"));
        Assert.Contains(codex.FindScreenEntry(["奥罗金电池蓝图"])!.Sources, s => s.Kind == "制作材料");
    }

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
        Assert.Contains(mod.Sources, s => s.Where.Contains("污沼派捕获兵"));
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

using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using WfToolbox.App.Models;

namespace WfToolbox.App.Services;

public class DropSourceRecord
{
    public string Kind { get; set; } = "";
    public string Where { get; set; } = "";
    public string Detail { get; set; } = "";
    public string? Target { get; set; }
    public string? LinkText { get; set; }
    public string FormattedLine => $"• [{Kind}]  {Where}   —   {Detail}";
}

public class DropCodexEntry
{
    public string NameZh { get; set; } = "";
    public string NameEn { get; set; } = "";
    public string Category { get; set; } = "";
    public string[] Aliases { get; set; } = [];
    public List<DropSourceRecord> Sources { get; set; } = new();

    public string DisplayTitle => string.Equals(NameZh, NameEn, StringComparison.OrdinalIgnoreCase)
        ? NameZh
        : $"{NameZh}  ({NameEn})";

    internal string NormalizedZh { get; set; } = "";
    internal string NormalizedEn { get; set; } = "";
}

/// <summary>
/// 国际服简体中文全量物品出处离线查询引擎（MOD、蓝图、Prime 部件、遗物、赋能、特殊武器、采集与星图节点）
/// 支持后台异步预热加载与按类别秒级筛选。
/// </summary>
public class DropCodexService
{
    public static readonly string[] Categories = ["全部", "MOD", "赋能", "装备与蓝图", "虚空遗物", "资源与杂项", "星图与敌人"];

    private static readonly Regex RxRelicName = new(
        @"^(Lith|Meso|Neo|Axi|Requiem|Vanguard|Omnia)\s+[A-Z0-9]+(?:\s+Relic)?(?:\s+\(.+\))?$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex RxQtyResource = new(
        @"^\d+X?\s+",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private readonly Task<CodexIndex> _indexTask;
    private volatile CodexIndex? _readyIndex;

    public event Action? Ready;

    private sealed record CodexIndex(
        List<DropCodexEntry> Entries,
        Dictionary<string, DropCodexEntry> ByNameEn,
        Dictionary<string, DropCodexEntry> ByNameZh,
        Dictionary<string, DropCodexEntry?> Blueprints);

    public bool IsLoaded => _readyIndex != null;

    public DropCodexService(bool loadSynchronously = true, MarketService? market = null)
    {
        if (loadSynchronously)
        {
            _readyIndex = BuildIndex(market);
            _indexTask = Task.FromResult(_readyIndex);
        }
        else
        {
            _indexTask = Task.Run(() =>
            {
                var idx = BuildIndex(market);
                _readyIndex = idx;
                Ready?.Invoke();
                return idx;
            });
        }
    }

    public Task IndexReady => _indexTask;

    public IReadOnlyList<DropCodexEntry> Entries => _readyIndex?.Entries ?? [];

    public DropCodexEntry? FindExact(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        if (_readyIndex is not { } idx) return null;
        var key = name.Trim();
        return idx.ByNameEn.GetValueOrDefault(key) ?? idx.ByNameZh.GetValueOrDefault(key);
    }

    internal DropCodexEntry? FindScreenEntry(IReadOnlyList<string> lines)
    {
        // 先核对完整名称，避免数量、空格或换行让资源落到模糊匹配的蓝图上。
        for (int i = 0; i < lines.Count; i++)
        {
            var text = lines[i].Trim();
            for (int j = i; j <= Math.Min(i + 1, lines.Count - 1); j++)
            {
                if (j != i) text += " " + lines[j].Trim();
                var name = Regex.Replace(text, @"^[xX×]?\s*\d[\d,，]*\s*[xX×]?\s*|\s*[xX×]?\s*\d[\d,，]*(?:\s*/\s*\d[\d,，]*)?$", "").Trim();
                var entry = FindExact(name) ?? FindExact(Regex.Replace(name, @"\s+", ""));
                if (entry is { Category: "资源与杂项", Sources.Count: > 0 }) return entry;
                if (name.EndsWith("蓝图", StringComparison.Ordinal) && entry is { Sources.Count: > 0 }) return entry;
                if (j == i && FindExact(text) is { Sources.Count: > 0 } exact) return exact;
            }
        }
        return lines.SelectMany(line => Search(line.Trim(), 3)).FirstOrDefault(e => e.Sources.Count > 0);
    }

    internal DropCodexEntry? FindMarketItem(MarketItemEntry item, MarketService market)
    {
        var exact = FindExact(item.NameEn) ?? FindExact(item.NameZh);
        const string suffix = " Blueprint";
        if (exact != null || !item.IsDucatPrimeEquipmentPart || !item.NameEn.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            return exact;

        // 部分遗物掉落表省略了蓝图后缀，只接受能反查回同一市场物品的名称。
        var part = item.NameEn[..^suffix.Length];
        return market.ResolvePartItem(part)?.Slug == item.Slug ? FindExact(part) : null;
    }

    // 只拼同一列相邻的两行，完整蓝图名优先于第一行的成品名。
    internal List<DropCodexEntry> FindScreenBlueprints(IReadOnlyList<OcrLineItem> lines)
    {
        var hits = new List<DropCodexEntry>();
        if (_readyIndex is not { } index) return hits;
        foreach (var line in lines.OrderBy(l => l.Bounds.Left))
        {
            var r = line.Bounds;
            var name = BlueprintKey(line.Text);
            if (!index.Blueprints.TryGetValue(name, out var hit))
            {
                foreach (var other in lines)
                {
                    var b = other.Bounds;
                    int h = Math.Max(r.Height, b.Height);
                    if (b.Top - r.Top < h * .4 || b.Top - r.Top > h * 1.5 ||
                        Math.Abs(r.Left + r.Width / 2 - b.Left - b.Width / 2) > h) continue;
                    if (index.Blueprints.TryGetValue(name + BlueprintKey(other.Text), out hit)) break;
                }
            }
            if (hit != null && !hits.Contains(hit)) hits.Add(hit);
        }
        return hits;
    }

    private static string BlueprintKey(string name) => string.Concat(name.Where(c => !char.IsWhiteSpace(c)));

    private static CodexIndex BuildIndex(MarketService? market)
    {
        var entries = new List<DropCodexEntry>(4096);
        var byEn = new Dictionary<string, DropCodexEntry>(StringComparer.OrdinalIgnoreCase);
        var byZh = new Dictionary<string, DropCodexEntry>(StringComparer.OrdinalIgnoreCase);

        var path = Path.Combine(AppPaths.DataDir, "drop_codex_zh.json");
        if (File.Exists(path))
        {
            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536);
                var opts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                var loaded = JsonSerializer.Deserialize<List<DropCodexEntry>>(fs, opts);
                if (loaded != null)
                {
                    entries.AddRange(loaded);
                }
            }
            catch { }
        }

        // 同一个部件的词条可能同时列出制作费用和遗物，优先展示可获取途径。
        if (market != null)
            foreach (var entry in entries.Where(e => e.Sources.Any(s => s.Kind == "虚空遗物")))
            {
                var part = market.ResolvePartItem(entry.NameEn);
                if (part == null || market.RelicsForPart(part.Slug).Count == 0) continue;
                var active = market.RelicsForPart(part.Slug).Where(r => !r.Vaulted)
                    .Select(r => r.FullNameEn + " Relic").ToHashSet(StringComparer.OrdinalIgnoreCase);
                entry.Sources = entry.Sources.OrderBy(s => s.Kind != "虚空遗物" ? 2 :
                    s.Target != null && active.Contains(s.Target) ? 0 : 1).ToList();
            }

        ApplyCategories(entries, market);
        CompleteSources(entries);
        foreach (var entry in entries)
        {
            entry.NormalizedZh = entry.NameZh.ToLowerInvariant();
            entry.NormalizedEn = entry.NameEn.ToLowerInvariant();
            if (!string.IsNullOrEmpty(entry.NameEn))
                byEn.TryAdd(entry.NameEn, entry);
            foreach (var alias in entry.Aliases) byEn.TryAdd(alias, entry);
            if (!string.IsNullOrEmpty(entry.NameZh))
                byZh.TryAdd(entry.NameZh, entry);
        }

        var blueprints = new Dictionary<string, DropCodexEntry?>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries.Where(e => e.NameEn.EndsWith(" Blueprint", StringComparison.OrdinalIgnoreCase)))
        {
            foreach (var name in new[] { entry.NameZh, entry.NameEn })
            {
                var key = BlueprintKey(name);
                if (key.Length > 0 && !blueprints.TryAdd(key, entry) && blueprints[key] != entry)
                    blueprints[key] = null;
            }
        }
        return new CodexIndex(entries, byEn, byZh, blueprints);
    }

    private static void CompleteSources(List<DropCodexEntry> entries)
    {
        var blueprints = new Dictionary<string, DropCodexEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            if (ArcaneNames.Resolve(entry.NameEn) is { } names)
            {
                entry.Aliases = [.. entry.Aliases, names.Former];
                entry.NameZh = names.Current;
            }
            if (entry.NameEn.EndsWith(" Blueprint", StringComparison.OrdinalIgnoreCase))
                blueprints.TryAdd(entry.NameEn[..^10], entry);
            foreach (var row in entry.Sources)
            {
                row.Where = row.Where switch
                {
                    "Sister Of Parvos (Ascension Mode Steel Path)" => "帕尔沃斯的姐妹（扬升 · 钢铁之路）",
                    "Sister Of Parvos (Ascension Mode)" => "帕尔沃斯的姐妹（扬升 · 普通）",
                    _ => row.Where
                };
                // 掉落表将 Corpus 比邻星域的不同任务一律标成了前哨战。
                var node = row.Kind == "星图节点" ? entry.NameEn : row.Target;
                string? mode = node switch
                {
                    "Venus / Luckless Expanse" or "Neptune / Enkidu Ice Drifts" or "Pluto / Fenton's Field" or "Veil Proxima / Lu-Yan" => "生存",
                    "Venus / Falling Glory" or "Neptune / Arva Vector" or "Pluto / Obol Crossing" or "Veil Proxima / Arc Silver" => "防御",
                    "Venus / Bifrost Echo" or "Neptune / Nu-Gua Mines" or "Pluto / Seven Sirens" or "Veil Proxima / Calabash" => "歼灭",
                    "Venus / Beacon Shield Ring" or "Neptune / Sovereign Grasp" or "Pluto / Profit Margin" or "Veil Proxima / Numina" => "爆发",
                    "Venus / Orvin-Haarc" or "Neptune / Brom Cluster" or "Pluto / Peregrine Axis" or "Veil Proxima / Sabmir Cloud" => "间谍",
                    "Venus / Vesper Strait" or "Neptune / Mammon's Prospect" or "Pluto / Khufu Envoy" or "Veil Proxima / Erato" => "奥影",
                    _ => null
                };
                if (mode == null) continue;
                row.Where = row.Where.Replace("前哨战", mode);
                row.Detail = row.Detail.Replace("前哨战", mode);
                if (row.Where.Contains("比邻星域") || row.LinkText == null) continue;
                row.Where = row.Where.Replace(" - ", "比邻星域 - ");
                row.LinkText = row.LinkText.Replace(" - ", "比邻星域 - ");
            }
        }

        // 仅从同名蓝图补充普通装备的获取路线，保留原有配方与节点链接。
        foreach (var item in entries)
        {
            if (item.NameEn.Contains(" Prime", StringComparison.OrdinalIgnoreCase)) continue;
            if (!blueprints.TryGetValue(item.NameEn, out var blueprint))
            {
                if (item.Sources.Count > 0 && item.Sources.All(r => r.Kind is "制作材料" or "制作费用")
                    && PartSource(item.NameEn) is { } source)
                    item.Sources.Insert(0, source);
                continue;
            }
            if (item.Category != "装备与蓝图") continue;
            var routes = blueprint.Sources.Where(r => r.Kind is not ("制作材料" or "制作费用")
                && !item.Sources.Any(x => x.Where == r.Where && x.Detail == r.Detail));
            item.Sources.InsertRange(0, routes.Select(r => new DropSourceRecord
            {
                Kind = "蓝图来源", Where = r.Where, Detail = r.Detail, Target = r.Target, LinkText = r.LinkText
            }).ToArray());
        }
    }

    // 部分部件的蓝图不在掉落表中。只对没有获取记录的配方使用已核对的途径。
    private static DropSourceRecord? PartSource(string name)
    {
        int split = name.LastIndexOf(' ');
        if (split < 0) return null;
        string part = name[(split + 1)..];
        static DropSourceRecord Source(string where, string detail, string? target = null) =>
            new() { Kind = "蓝图来源", Where = where, Detail = detail, Target = target };
        return name[..split] switch
        {
            "Banshee" or "Nezha" or "Volt" or "Wukong" or "Zephyr" or "Elytron" or "Itzal" or "Amesha"
                => Source("氏族道场 · Tenno 实验室", "研究完成后复制部件蓝图"),
            "Dagath" => Source("氏族道场 · Dagath 的空阁", "复制部件蓝图"),
            "Ghoulsaw" => Source("氏族道场 · 通风小子的拼装实验室", "研究完成后复制部件蓝图"),
            "Atlas" => Source("阋神星 - Jordas 魔像 刺杀", "完成「Jordas 枢律」解锁任务", "Eris / Jordas Golem Assassinate"),
            "Mesa" => Source("阋神星 - 异融 Alad V 刺杀", "使用异融阿拉德 V 刺杀钥匙", "Eris / Mutalist Alad V Assassinate"),
            "Chroma" => Source(part == "Neuroptics" ? "天王星接合点" : part == "Chassis" ? "海王星接合点" : "冥王星接合点",
                "首次完成接合点奖励"),
            "Grendel" => Source("欧罗巴 · Grendel 部件任务",
                "在中继站仲裁商店用 25 生息精华兑换对应部件定位器，完成解锁的任务"),
            "Odonata" => Source("系列任务 · 曲翼", "推进任务并完成挖掘"),
            "Titania" => Source("系列任务 · 落银树庭", "推进任务获得部件蓝图"),
            "Mirage" => Source("系列任务 · 被隐藏的信息", "解谜并完成对应任务"),
            "Limbo" => Source("系列任务 · Limbo 定理", "完成对应部件的挖掘任务"),
            "Inaros" => Source("系列任务 · Inaros 之沙", "推进任务获得部件蓝图"),
            "Baruuk" => Source("福尔图娜 · 小鸭子", "索拉里斯之声声望兑换"),
            "Kompressa" => Source("福尔图娜 · 通风小子", "通风小子声望兑换"),
            "Styanax" => Source("漂泊者营地 · 切片哥", "使用卡尔任务获得的存货储备兑换"),
            "Lavos" or "Zymos" or "Sepulcrum" or "Trumna" or "Keratinos"
                => Source("火卫二 · 殁世幽都 · 父亲", "英择谛声望兑换"),
            "EFV-5 Jupiter" or "EFV-8 Mars" or "Dual Viciss"
                => Source("霍瓦尼亚中央商场 · 米尼娃", "六人组达到第 5 级后用声望兑换"),
            _ => null
        };
    }

    private static void ApplyCategories(List<DropCodexEntry> entries, MarketService? market)
    {
        foreach (var e in entries)
        {
            if (!string.IsNullOrEmpty(e.Category))
                continue;
            e.Category = InferCategory(e, market);
        }
    }

    public static string InferCategory(DropCodexEntry e, MarketService? market)
    {
        var en = e.NameEn;
        var zh = e.NameZh;

        bool hasNodeKind = false;
        bool hasRelicSource = false;
        bool hasRecipeSource = false;
        bool hasEnemyDrop = false;
        bool allHabitatOrQuest = e.Sources.Count > 0;

        foreach (var s in e.Sources)
        {
            if (s.Kind == "星图节点") hasNodeKind = true;
            if (s.Kind == "虚空遗物") hasRelicSource = true;
            if (s.Kind is "制作材料" or "制作费用") hasRecipeSource = true;
            if (s.Kind == "敌人掉落") hasEnemyDrop = true;
            if (s.Kind is not ("出现地点" or "召唤" or "掉落条件" or "任务" or "祭坛"))
                allHabitatOrQuest = false;
        }

        if (hasNodeKind || en.Contains(" / ", StringComparison.Ordinal) || allHabitatOrQuest)
            return "星图与敌人";

        if (RxRelicName.IsMatch(en) || zh.EndsWith("遗物", StringComparison.Ordinal) || zh.Contains("遗物 (", StringComparison.Ordinal))
            return "虚空遗物";

        var mkt = market?.FindByEnglishName(en) ??
                  (en.EndsWith(" Blueprint", StringComparison.OrdinalIgnoreCase)
                      ? market?.FindByEnglishName(en[..^10].Trim())
                      : null);

        if (mkt != null)
        {
            if (mkt.Tags.Contains("relic", StringComparer.OrdinalIgnoreCase)) return "虚空遗物";
            if (mkt.Tags.Contains("arcane_enhancement", StringComparer.OrdinalIgnoreCase)) return "赋能";
            if (mkt.Tags.Contains("mod", StringComparer.OrdinalIgnoreCase)) return "MOD";
            if (mkt.Tags.Contains("scene", StringComparer.OrdinalIgnoreCase) || mkt.Tags.Contains("lens", StringComparer.OrdinalIgnoreCase))
                return "资源与杂项";
            if (mkt.Tags.Contains("component", StringComparer.OrdinalIgnoreCase) ||
                mkt.Tags.Contains("blueprint", StringComparer.OrdinalIgnoreCase) ||
                mkt.Tags.Contains("weapon", StringComparer.OrdinalIgnoreCase) ||
                mkt.Tags.Contains("warframe", StringComparer.OrdinalIgnoreCase) ||
                mkt.Tags.Contains("sentinel", StringComparer.OrdinalIgnoreCase) ||
                mkt.Tags.Contains("archwing", StringComparer.OrdinalIgnoreCase))
                return "装备与蓝图";
        }

        if (en.StartsWith("Arcane ", StringComparison.OrdinalIgnoreCase) ||
            en.StartsWith("Magus ", StringComparison.OrdinalIgnoreCase) ||
            en.StartsWith("Virtuos ", StringComparison.OrdinalIgnoreCase) ||
            en.StartsWith("Exodia ", StringComparison.OrdinalIgnoreCase) ||
            en.StartsWith("Pax ", StringComparison.OrdinalIgnoreCase) ||
            en.StartsWith("Theorem ", StringComparison.OrdinalIgnoreCase) ||
            en.StartsWith("Residual ", StringComparison.OrdinalIgnoreCase) ||
            en.StartsWith("Molt ", StringComparison.OrdinalIgnoreCase) ||
            en.StartsWith("Cascadia ", StringComparison.OrdinalIgnoreCase) ||
            en.StartsWith("Eternal ", StringComparison.OrdinalIgnoreCase) ||
            en.StartsWith("Fractalized ", StringComparison.OrdinalIgnoreCase) ||
            en.StartsWith("Primary ", StringComparison.OrdinalIgnoreCase) ||
            en.StartsWith("Secondary ", StringComparison.OrdinalIgnoreCase) ||
            en.StartsWith("Melee ", StringComparison.OrdinalIgnoreCase) ||
            en.StartsWith("Longbow ", StringComparison.OrdinalIgnoreCase) ||
            en.StartsWith("Shotgun ", StringComparison.OrdinalIgnoreCase) ||
            zh.Contains("赋能", StringComparison.Ordinal) ||
            zh.StartsWith("魔导·", StringComparison.Ordinal) ||
            zh.StartsWith("美德·", StringComparison.Ordinal) ||
            zh.StartsWith("神威·", StringComparison.Ordinal) ||
            zh.StartsWith("蜕化·", StringComparison.Ordinal) ||
            zh.StartsWith("近战·", StringComparison.Ordinal) ||
            zh.StartsWith("主要·", StringComparison.Ordinal) ||
            zh.StartsWith("次要·", StringComparison.Ordinal))
        {
            if (!en.EndsWith(" Blueprint", StringComparison.OrdinalIgnoreCase))
                return "赋能";
        }

        if (RxQtyResource.IsMatch(en) ||
            en.EndsWith(" Endo", StringComparison.OrdinalIgnoreCase) ||
            en.EndsWith(" Credits Cache", StringComparison.OrdinalIgnoreCase) ||
            en.Contains(" Scene", StringComparison.OrdinalIgnoreCase) ||
            zh.Contains("内融核心", StringComparison.Ordinal) ||
            zh.Contains("现金匣", StringComparison.Ordinal) ||
            zh.EndsWith("场景", StringComparison.Ordinal) ||
            e.Sources.Any(s => s.Kind is "采集" or "采集节点" or "蓝图来源"))
            return "资源与杂项";

        if (hasRelicSource || hasRecipeSource ||
            en.EndsWith(" Blueprint", StringComparison.OrdinalIgnoreCase) ||
            zh.EndsWith("蓝图", StringComparison.Ordinal) ||
            en.Contains(" Prime ", StringComparison.OrdinalIgnoreCase) ||
            en.Contains(" Wraith", StringComparison.OrdinalIgnoreCase) ||
            en.Contains(" Vandal", StringComparison.OrdinalIgnoreCase) ||
            en.EndsWith(" Barrel", StringComparison.OrdinalIgnoreCase) ||
            en.EndsWith(" Receiver", StringComparison.OrdinalIgnoreCase) ||
            en.EndsWith(" Stock", StringComparison.OrdinalIgnoreCase) ||
            en.EndsWith(" Blade", StringComparison.OrdinalIgnoreCase) ||
            en.EndsWith(" Handle", StringComparison.OrdinalIgnoreCase) ||
            en.EndsWith(" Hilt", StringComparison.OrdinalIgnoreCase) ||
            en.EndsWith(" Chassis", StringComparison.OrdinalIgnoreCase) ||
            en.EndsWith(" Neuroptics", StringComparison.OrdinalIgnoreCase) ||
            en.EndsWith(" Systems", StringComparison.OrdinalIgnoreCase))
            return "装备与蓝图";

        if (hasEnemyDrop)
            return "MOD";

        return "资源与杂项";
    }

    public List<DropCodexEntry> Search(string query, int maxResults = 30, string category = "全部")
    {
        if (_readyIndex is not { } index) return [];
        var entries = index.Entries;
        bool filterCat = !string.IsNullOrEmpty(category) && category != "全部";

        if (string.IsNullOrWhiteSpace(query))
        {
            if (!filterCat) return new List<DropCodexEntry>();
            return entries
                .Where(e => e.Category == category)
                .Take(maxResults)
                .ToList();
        }

        var q = query.Trim();
        var qLow = q.ToLowerInvariant();
        var tokens = qLow.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        var scored = new List<(DropCodexEntry Entry, int Score)>(64);
        foreach (var e in entries)
        {
            if (filterCat && e.Category != category) continue;
            int score = ComputeMatchScoreFast(e, qLow, tokens);
            if (score > 0) scored.Add((e, score));
        }

        return scored
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Entry.NameZh.Length)
            .Take(maxResults)
            .Select(x => x.Entry)
            .ToList();
    }

    private static int ComputeMatchScoreFast(DropCodexEntry e, string qLow, string[] tokens)
    {
        if (e.NormalizedZh == qLow || e.NormalizedEn == qLow || e.Aliases.Contains(qLow, StringComparer.OrdinalIgnoreCase))
            return 100;

        if (e.NormalizedZh.StartsWith(qLow, StringComparison.Ordinal) ||
            e.NormalizedEn.StartsWith(qLow, StringComparison.Ordinal))
            return 85;

        for (int i = 0; i < tokens.Length; i++)
        {
            var t = tokens[i];
            if (!e.NormalizedZh.Contains(t, StringComparison.Ordinal) &&
                !e.NormalizedEn.Contains(t, StringComparison.Ordinal))
                return 0;
        }
        return 65;
    }

    public static string WikiUrl(string keyword, bool exactTitle)
    {
        var clean = string.IsNullOrWhiteSpace(keyword) ? "Mainpage" : keyword.Trim();
        var value = Uri.EscapeDataString(clean);
        return exactTitle ? $"https://warframe.huijiwiki.com/wiki/{value}" : $"https://warframe.huijiwiki.com/index.php?search={value}";
    }

    public static void OpenInHuijiWiki(string keyword, bool exactTitle = false)
    {
        Process.Start(new ProcessStartInfo
        {
            FileName = WikiUrl(keyword, exactTitle),
            UseShellExecute = true
        });
    }
}

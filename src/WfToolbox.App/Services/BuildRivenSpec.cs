using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using WfToolbox.App.Models;

namespace WfToolbox.App.Services;

/// <summary>
/// 配装库规范紫卡属性模型（3 正面词条 + 1 负面词条）。
/// 对应 Warframe 全部 4 种合法组合：2正0负 / 2正1负 / 3正0负 / 3正1负。
/// 持久化仍复用 SavedBuild.Riven 字符串，与本地旧存档、WFTB1 分享码、推荐配装 JSON 100% 向后兼容。
/// </summary>
public sealed record BuildRivenSpec(
    string Pos1 = "",
    string Pos2 = "",
    string Pos3 = "",
    string Neg = "")
{
    public static readonly BuildRivenSpec Empty = new();

    public IReadOnlyList<string> Positives =>
        new[] { Pos1, Pos2, Pos3 }.Where(s => !string.IsNullOrWhiteSpace(s)).ToArray();

    public bool HasAny => Positives.Count > 0 || !string.IsNullOrWhiteSpace(Neg);

    public string ComboLabel => (Positives.Count, !string.IsNullOrWhiteSpace(Neg)) switch
    {
        (0, false) => "",
        (2, false) => "2正0负",
        (2, true) => "2正1负",
        (3, false) => "3正0负",
        (3, true) => "3正1负",
        (1, false) => "1正（建议至少选2正）",
        (1, true) => "1正1负（建议至少选2正）",
        (0, true) => "仅负面（建议至少选2正）",
        _ => ""
    };

    public bool IsStandardCombo => Positives.Count is 2 or 3;

    public string FormatCanonical()
    {
        var parts = Positives.Select(p => "+" + p).ToList();
        if (!string.IsNullOrWhiteSpace(Neg))
            parts.Add("-" + Neg);
        if (parts.Count == 0) return "";
        string body = string.Join(" / ", parts);
        return IsStandardCombo ? $"{ComboLabel}：{body}" : body;
    }

    public static string NormalizeForStorage(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        if (TryParse(raw, out var spec, out var remainder) && spec.HasAny && string.IsNullOrWhiteSpace(remainder))
            return spec.FormatCanonical();
        return raw.Trim();
    }

    // 游戏内裂罅无法直接洗出复合元素，过滤 WFM 遗留复合元素项
    private static readonly HashSet<string> ExcludedSlugs = new(StringComparer.OrdinalIgnoreCase)
    {
        "blast", "corrosive", "gas", "magnetic", "radiation", "viral"
    };

    // 高频常用词条优先排序（玩家选紫卡时一眼就能找到）
    private static readonly string[] PriorityOrder =
    [
        "暴击率", "暴击伤害", "多重射击", "伤害", "射速/攻击速度",
        "毒素伤害", "冰冻伤害", "电击伤害", "火焰伤害",
        "触发几率", "异常状态伤害", "触发时间",
        "攻击范围", "初始连击", "连击持续时间", "重击效率", "重击准备速度", "在重击时的近战伤害",
        "穿透", "弹匣容量", "装填速度", "投射物速度", "弹药最大值", "弹药效率",
        "弱点伤害", "弱点暴击几率",
        "切割伤害", "穿刺伤害", "冲击伤害",
        "变焦", "武器后坐力",
        "对 Grineer 的伤害", "对 Corpus 的伤害", "对 Infested 的伤害",
        "对奥罗金的伤害", "对炽蛇军的伤害", "对科腐者的伤害",
        "处决伤害", "滑行攻击暴击几率", "震地攻击伤害", "额外连击数几率", "获得连击数几率",
        "招架角度", "收起武器时弹匣每秒自动装填"
    ];

    private static readonly (string Alias, string Canonical)[] Aliases =
    [
        ("的几率来获得连击数", "获得连击数几率"),
        ("几率来获得连击数", "获得连击数几率"),
        ("暴击几率", "暴击率"),
        ("暴率", "暴击率"),
        ("爆率", "暴击率"),
        ("爆伤", "暴击伤害"),
        ("暴伤", "暴击伤害"),
        ("基伤", "伤害"),
        ("基础伤害", "伤害"),
        ("近战伤害", "伤害"),
        ("多重", "多重射击"),
        ("射速", "射速/攻击速度"),
        ("攻速", "射速/攻击速度"),
        ("攻击速度", "射速/攻击速度"),
        ("火伤", "火焰伤害"),
        ("冰伤", "冰冻伤害"),
        ("电伤", "电击伤害"),
        ("毒伤", "毒素伤害"),
        ("触发率", "触发几率"),
        ("触发", "触发几率"),
        ("异常状态几率", "触发几率"),
        ("异况伤", "异常状态伤害"),
        ("触发伤害", "异常状态伤害"),
        ("范围", "攻击范围"),
        ("连击时间", "连击持续时间"),
        ("连击持续", "连击持续时间"),
        ("初连", "初始连击"),
        ("弹匣", "弹匣容量"),
        ("装填", "装填速度"),
        ("后坐力", "武器后坐力"),
        ("后座力", "武器后坐力"),
        ("弹道速度", "投射物速度"),
        ("飞行速度", "投射物速度"),
        ("切伤", "切割伤害"),
        ("切割", "切割伤害"),
        ("穿刺", "穿刺伤害"),
        ("冲击", "冲击伤害"),
        ("负冲", "冲击伤害"),
        ("负穿", "穿刺伤害"),
        ("负切", "切割伤害"),
        ("负变焦", "变焦"),
        ("g伤", "对 Grineer 的伤害"),
        ("c伤", "对 Corpus 的伤害"),
        ("i伤", "对 Infested 的伤害"),
        ("o伤", "对奥罗金的伤害")
    ];

    private sealed record StatMeta(string NameZh, bool PositiveOnly, bool NegativeOnly);

    private static readonly Lazy<IReadOnlyList<StatMeta>> Catalog = new(LoadCatalog);

    private static IReadOnlyList<StatMeta> LoadCatalog()
    {
        var list = new List<StatMeta>();
        try
        {
            var path = Path.Combine(AppPaths.DataDir, "riven_data.json");
            if (File.Exists(path))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                if (doc.RootElement.TryGetProperty("attributes", out var attrsEl))
                {
                    foreach (var el in attrsEl.EnumerateArray())
                    {
                        string slug = el.TryGetProperty("slug", out var s) ? s.GetString() ?? "" : "";
                        if (ExcludedSlugs.Contains(slug)) continue;
                        string zh = el.TryGetProperty("nameZh", out var z) ? z.GetString() ?? "" : "";
                        if (string.IsNullOrWhiteSpace(zh)) continue;
                        if (zh == "的几率来获得连击数") zh = "获得连击数几率";
                        bool posOnly = el.TryGetProperty("positiveOnly", out var p) && p.GetBoolean();
                        bool negOnly = el.TryGetProperty("negativeOnly", out var n) && n.GetBoolean();
                        if (list.All(x => !x.NameZh.Equals(zh, StringComparison.Ordinal)))
                            list.Add(new StatMeta(zh, posOnly, negOnly));
                    }
                }
            }
        }
        catch { }

        if (list.Count == 0)
        {
            // 离线或单元测试无 DataDir 时的内置完整兜底字典
            var posOnlySet = new HashSet<string>(StringComparer.Ordinal)
            {
                "毒素伤害", "冰冻伤害", "电击伤害", "火焰伤害", "穿透", "初始连击",
                "重击准备速度", "在重击时的近战伤害", "震地攻击伤害", "额外连击数几率", "招架角度"
            };
            var negOnlySet = new HashSet<string>(StringComparer.Ordinal) { "获得连击数几率" };
            foreach (var name in PriorityOrder)
                list.Add(new StatMeta(name, posOnlySet.Contains(name), negOnlySet.Contains(name)));
        }

        var rankMap = PriorityOrder.Select((name, idx) => (name, idx)).ToDictionary(x => x.name, x => x.idx, StringComparer.Ordinal);
        return list
            .OrderBy(x => rankMap.TryGetValue(x.NameZh, out int r) ? r : int.MaxValue)
            .ThenBy(x => x.NameZh, StringComparer.Ordinal)
            .ToArray();
    }

    public static IReadOnlyList<string> PositiveOptions =>
        Catalog.Value.Where(x => !x.NegativeOnly).Select(x => x.NameZh).ToArray();

    public static IReadOnlyList<string> NegativeOptions =>
        Catalog.Value.Where(x => !x.PositiveOnly).Select(x => x.NameZh).ToArray();

    public static string? ResolveCanonicalName(string? raw, bool allowPositiveOnly)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        string clean = raw.Trim();
        // 剥离偶发数值前缀（如 "+145.2% 暴击率" -> "暴击率"）
        clean = Regex.Replace(clean, @"^[+\-−×]?\s*\d+(?:\.\d+)?\s*(?:%|秒|m)?\s*", "", RegexOptions.CultureInvariant).Trim();
        if (clean.Length == 0) return null;

        var pool = allowPositiveOnly ? PositiveOptions : NegativeOptions;
        var exact = pool.FirstOrDefault(x => x.Equals(clean, StringComparison.OrdinalIgnoreCase));
        if (exact != null) return exact;

        foreach (var (alias, canonical) in Aliases)
        {
            if (clean.Equals(alias, StringComparison.OrdinalIgnoreCase))
                return pool.Contains(canonical, StringComparer.Ordinal) ? canonical : null;
        }
        return null;
    }

    /// <summary>
    /// 解析规范紫卡串（如 "3正1负：+暴击率 / +暴击伤害 / +多重射击 / -变焦"）及常见简洁格式（如 "暴率+爆伤-变焦"）。
    /// 若存在无法映射成标准词条的旧自由文本，将其保留在 unmappedRemainder 中避免丢失用户数据。
    /// </summary>
    public static bool TryParse(string? raw, out BuildRivenSpec spec, out string unmappedRemainder)
    {
        spec = Empty;
        unmappedRemainder = "";
        if (string.IsNullOrWhiteSpace(raw)) return true;

        string text = raw.Trim();
        // 去掉头部组合标注，如 "3正1负："、"2正0负:"
        text = Regex.Replace(text, @"^[1-3]正[01]负\s*[:：]\s*", "", RegexOptions.CultureInvariant);

        // 先按 "/"、"、"、"，"、","、换行拆分；如果只有一段且含 "+" 或 "-"（如 "暴率+爆伤-变焦"），再按符号切分
        var rawTokens = text.Split(['/', '、', '，', ',', '\r', '\n', '；', ';'], StringSplitOptions.RemoveEmptyEntries)
            .Select(t => t.Trim())
            .Where(t => t.Length > 0)
            .ToList();

        if (rawTokens.Count == 1 && (rawTokens[0].Contains('+') || rawTokens[0].Contains('-') || rawTokens[0].Contains('−')))
        {
            rawTokens = SplitSignedCompact(rawTokens[0]);
        }

        var positives = new List<string>();
        string neg = "";
        var unknown = new List<string>();

        foreach (var token in rawTokens)
        {
            bool explicitNeg = token.StartsWith('-') || token.StartsWith('−') || token.StartsWith("负", StringComparison.Ordinal);
            string body = token.TrimStart('+', '-', '−', ' ');
            if (explicitNeg && body.StartsWith("负", StringComparison.Ordinal) && body.Length > 1)
            {
                // 兼容 "负变焦"、"负冲击"
                var asNeg = ResolveCanonicalName(body[1..], allowPositiveOnly: false) ?? ResolveCanonicalName(body, allowPositiveOnly: false);
                if (asNeg != null && string.IsNullOrEmpty(neg) && !positives.Contains(asNeg))
                {
                    neg = asNeg;
                    continue;
                }
            }

            if (explicitNeg)
            {
                var canonical = ResolveCanonicalName(body, allowPositiveOnly: false);
                if (canonical != null && string.IsNullOrEmpty(neg) && !positives.Contains(canonical))
                    neg = canonical;
                else
                    unknown.Add(token);
            }
            else
            {
                var canonical = ResolveCanonicalName(body, allowPositiveOnly: true);
                if (canonical != null && positives.Count < 3 && !positives.Contains(canonical) && canonical != neg)
                    positives.Add(canonical);
                else
                    unknown.Add(token);
            }
        }

        spec = new BuildRivenSpec(
            positives.Count > 0 ? positives[0] : "",
            positives.Count > 1 ? positives[1] : "",
            positives.Count > 2 ? positives[2] : "",
            neg);

        if (unknown.Count > 0)
        {
            // 若完全没解析出任何标准词条，保留整段原始文本作为旧备注
            unmappedRemainder = spec.HasAny ? string.Join(" / ", unknown) : raw.Trim();
            return false;
        }
        return true;
    }

    private static List<string> SplitSignedCompact(string compact)
    {
        var result = new List<string>();
        int start = 0;
        for (int i = 1; i < compact.Length; i++)
        {
            char c = compact[i];
            if (c is '+' or '-' or '−')
            {
                string part = compact[start..i].Trim();
                if (part.Length > 0) result.Add(part);
                start = i;
            }
        }
        string tail = compact[start..].Trim();
        if (tail.Length > 0) result.Add(tail);
        return result;
    }
}

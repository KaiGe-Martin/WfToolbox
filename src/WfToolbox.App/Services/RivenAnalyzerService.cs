using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WfToolbox.App.Services;

public class RivenWeaponEntry
{
    public string Slug { get; set; } = "";
    public string NameEn { get; set; } = "";
    public string NameZh { get; set; } = "";
    public string Group { get; set; } = "";
    public string RivenType { get; set; } = "rifle";
    // DE 44.1.3 起全部武器共用此倍率；旧目录仍含历史倾向。
    public const double UnifiedDisposition = 1.2;
    public double Disposition => UnifiedDisposition;
    public int ReqMasteryRank { get; set; } = 8;
}

public class RivenAttrEntry
{
    public string Slug { get; set; } = "";
    public string NameEn { get; set; } = "";
    public string NameZh { get; set; } = "";
    public string Prefix { get; set; } = "";
    public string Suffix { get; set; } = "";
    public string Unit { get; set; } = "";
    public string[] ExclusiveTo { get; set; } = [];
    public bool PositiveOnly { get; set; }
    public bool NegativeOnly { get; set; }
    public bool PositiveIsNegative { get; set; }
}

public class RivenStatGradeLine
{
    public string AttrNameZh { get; set; } = "";
    public string AttrSlug { get; set; } = "";
    public bool IsCurse { get; set; }
    public double RawValue { get; set; }
    public double MaxRankValue { get; set; }
    public double MinRange { get; set; }
    public double MaxRange { get; set; }
    public bool HasRange { get; set; }
    public double UpperLimitPercent { get; set; }
    public double EquivalentDisposition => RivenWeaponEntry.UnifiedDisposition * UpperLimitPercent / 100;
    public double QualityPercent { get; set; }
    public string Grade { get; set; } = "B";
}

public class RivenGradeReport
{
    public RivenWeaponEntry Weapon { get; set; } = new();
    public int DetectedRank { get; set; } = 8;
    public bool RankInferred { get; set; }
    public List<RivenStatGradeLine> Stats { get; set; } = new();
    public double AverageQuality { get; set; }
    public string OverallGrade { get; set; } = "B";
    public List<string> UnrecognizedLines { get; set; } = new();
    public bool LikelyMissingNegative { get; set; }
}

public sealed record RivenAuctionStat(string Slug, string TextZh, bool IsPositive, string Input)
{
    internal static RivenAuctionStat FromMarket(string slug, string label, string? unit, double value, bool positive)
    {
        string input = value.ToString("+0.####;-0.####;0", CultureInfo.InvariantCulture);
        if (unit == "multiply") input = "×" + value.ToString("0.####", CultureInfo.InvariantCulture);
        var suffix = unit switch { "percent" => "%", "seconds" => " 秒", _ => "" };
        return new(slug, $"{input}{suffix} {label}", positive, input);
    }
}

public class RivenAuctionListing
{
    public string Seller { get; set; } = "";
    public string Status { get; set; } = "";
    public int? BuyoutPrice { get; set; }
    public int StartingPrice { get; set; }
    public int ModRank { get; set; }
    public int ReRolls { get; set; }
    public int MasteryLevel { get; set; }
    public string Polarity { get; set; } = "";
    public string RivenName { get; set; } = "";
    public string AttrSummary { get; set; } = "";
    public string PriceLabel => BuyoutPrice.HasValue ? $"一口价 {BuyoutPrice}p" : $"起拍 {StartingPrice}p";
    private static string Number(int value) => value < 0 ? "?" : value.ToString();
    public string Info => $"段位 {Number(MasteryLevel)}    等级 {Number(ModRank)}    循环 {Number(ReRolls)}";
    public string OnlineLabel => Status == "ingame" ? "游戏中" : "在线";
    public BuildPolarity? Symbol => RivenCardDetails.Symbol(Polarity);
    public List<RivenAuctionStat> ParsedAttrs { get; set; } = new();
    public string WhisperCommand { get; set; } = "";
}

public class RivenProfileStatDef
{
    public string Slug { get; set; } = "";
    public string Zh { get; set; } = "";
}

public class RivenWeaponProfileDef
{
    public string Tier { get; set; } = "";
    public string Archetype { get; set; } = "";
    public List<RivenProfileStatDef> Mandatory { get; set; } = new();
    public List<RivenProfileStatDef> Optional { get; set; } = new();
    public List<RivenProfileStatDef> Negatives { get; set; } = new();
}

public class RivenRollRecommendations
{
    public string SourceNote { get; init; } = "";
    public List<(string NameZh, bool Matched)> Mandatory { get; init; } = new();
    public List<(string NameZh, bool Matched)> Optional { get; init; } = new();
    public List<(string NameZh, bool Matched)> BestNegatives { get; init; } = new();
    public HashSet<string> MandatorySlugs { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> BestNegativeSlugs { get; init; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// 纯本地离线紫卡词条品质（±10% 浮动区间百分位 -> S~F 评级）分析器 + WFM 在线紫卡拍卖查询
/// </summary>
public class RivenAnalyzerService
{
    private static readonly HttpClient Http = MarketHttp.Client;
    private readonly List<RivenWeaponEntry> _weapons = new();
    private readonly List<RivenAttrEntry> _attrs = new();
    private readonly Dictionary<string, string> _attrSlugToZh = new(StringComparer.OrdinalIgnoreCase);

    // 倾向 1.0、满级 (Rank 8)、无组合倍率修正时的各武器类型标准基准值（对齐 DE 官方 ExportUpgrades.json）
    private static readonly Dictionary<string, Dictionary<string, double>> BaseStatTable = new(StringComparer.OrdinalIgnoreCase)
    {
        ["rifle"] = new(StringComparer.OrdinalIgnoreCase)
        {
            ["base_damage_/_melee_damage"] = 165.0,
            ["multishot"] = 90.0,
            ["critical_chance"] = 150.0,
            ["critical_damage"] = 120.0,
            ["heat_damage"] = 90.0, ["cold_damage"] = 90.0, ["electric_damage"] = 90.0, ["toxin_damage"] = 90.0,
            ["status_chance"] = 90.0, ["status_duration"] = 99.99, ["status_damage"] = 90.0,
            ["fire_rate_/_attack_speed"] = 60.03,
            ["magazine_capacity"] = 50.0, ["ammo_maximum"] = 49.95, ["reload_speed"] = 50.0,
            ["recoil"] = 90.0, ["zoom"] = 59.994, ["punch_through"] = 2.7, ["projectile_speed"] = 90.0,
            ["impact_damage"] = 120.0, ["puncture_damage"] = 119.97, ["slash_damage"] = 120.0,
            ["weak_point_damage"] = 225.0, ["weak_point_critical_chance"] = 247.5,
            ["ammo_efficiency"] = 45.0, ["magazine_reloaded_s_when_holstered"] = 90.0
        },
        ["shotgun"] = new(StringComparer.OrdinalIgnoreCase)
        {
            ["base_damage_/_melee_damage"] = 164.7,
            ["multishot"] = 119.7,
            ["critical_chance"] = 90.0, ["critical_damage"] = 90.0,
            ["heat_damage"] = 90.0, ["cold_damage"] = 90.0, ["electric_damage"] = 90.0, ["toxin_damage"] = 90.0,
            ["status_chance"] = 90.0, ["status_duration"] = 99.99, ["status_damage"] = 90.0,
            ["fire_rate_/_attack_speed"] = 90.0,
            ["magazine_capacity"] = 50.0, ["ammo_maximum"] = 90.0, ["reload_speed"] = 50.0,
            ["recoil"] = 90.0, ["zoom"] = 41.994, ["punch_through"] = 2.7, ["projectile_speed"] = 90.0,
            ["impact_damage"] = 120.0, ["puncture_damage"] = 119.97, ["slash_damage"] = 120.0,
            ["weak_point_damage"] = 225.0, ["weak_point_critical_chance"] = 247.5,
            ["ammo_efficiency"] = 45.0, ["magazine_reloaded_s_when_holstered"] = 90.0
        },
        ["pistol"] = new(StringComparer.OrdinalIgnoreCase)
        {
            ["base_damage_/_melee_damage"] = 219.6,
            ["multishot"] = 119.7,
            ["critical_chance"] = 150.0, ["critical_damage"] = 90.0,
            ["heat_damage"] = 90.0, ["cold_damage"] = 90.0, ["electric_damage"] = 90.0, ["toxin_damage"] = 90.0,
            ["status_chance"] = 90.0, ["status_duration"] = 99.99, ["status_damage"] = 90.0,
            ["fire_rate_/_attack_speed"] = 74.7,
            ["magazine_capacity"] = 50.0, ["ammo_maximum"] = 90.0, ["reload_speed"] = 50.0,
            ["recoil"] = 90.0, ["zoom"] = 80.1, ["punch_through"] = 2.7, ["projectile_speed"] = 90.0,
            ["impact_damage"] = 120.0, ["puncture_damage"] = 119.97, ["slash_damage"] = 120.0,
            ["weak_point_damage"] = 225.0, ["weak_point_critical_chance"] = 247.5,
            ["ammo_efficiency"] = 45.0, ["magazine_reloaded_s_when_holstered"] = 90.0
        },
        ["melee"] = new(StringComparer.OrdinalIgnoreCase)
        {
            ["base_damage_/_melee_damage"] = 164.7,
            ["critical_chance"] = 180.0, ["critical_damage"] = 90.0,
            ["heat_damage"] = 90.0, ["cold_damage"] = 90.0, ["electric_damage"] = 90.0, ["toxin_damage"] = 90.0,
            ["status_chance"] = 90.0, ["status_duration"] = 99.99, ["status_damage"] = 90.0,
            ["fire_rate_/_attack_speed"] = 54.9,
            ["range"] = 1.942, ["combo_duration"] = 8.1,
            ["channeling_efficiency"] = 73.44, ["initial_combo"] = 24.5,
            ["critical_chance_on_slide_attack"] = 120.006, ["finisher_damage"] = 119.7,
            ["chance_to_gain_combo_count"] = 104.85, ["chance_to_gain_extra_combo_count"] = 58.77,
            ["melee_damage_on_heavy_attack"] = 119.7, ["heavy_attack_wind_up_speed"] = 119.7,
            ["parry_angle"] = 81.0, ["slam_attack_damage"] = 119.7,
            ["impact_damage"] = 119.7, ["puncture_damage"] = 119.7, ["slash_damage"] = 119.7
        },
        ["archgun"] = new(StringComparer.OrdinalIgnoreCase)
        {
            ["base_damage_/_melee_damage"] = 99.9,
            ["multishot"] = 60.3,
            ["critical_chance"] = 99.9, ["critical_damage"] = 80.1,
            ["heat_damage"] = 119.7, ["cold_damage"] = 119.7, ["electric_damage"] = 119.7, ["toxin_damage"] = 119.7,
            ["status_chance"] = 60.3, ["status_duration"] = 99.99, ["status_damage"] = 90.0,
            ["fire_rate_/_attack_speed"] = 60.03,
            ["magazine_capacity"] = 60.3, ["ammo_maximum"] = 99.9, ["reload_speed"] = 99.9,
            ["recoil"] = 90.0, ["zoom"] = 59.994, ["punch_through"] = 2.7,
            ["impact_damage"] = 90.0, ["puncture_damage"] = 90.0, ["slash_damage"] = 90.0,
            ["weak_point_damage"] = 225.0, ["weak_point_critical_chance"] = 247.5,
            ["ammo_efficiency"] = 45.0
        }
    };

    // 游戏卡面常见描述别名补充（确保 OCR 读出中文卡面如“暴击率 / 暴击几率 / 近战伤害”都能映射到标准属性）
    private static readonly (string Keyword, string Slug)[] ZhStatKeywords =
    {
        ("滑行攻击暴击", "critical_chance_on_slide_attack"),
        ("弱点暴击几率", "weak_point_critical_chance"), ("弱点暴击率", "weak_point_critical_chance"),
        ("弱点伤害", "weak_point_damage"),
        ("异常状态伤害", "status_damage"), ("触发伤害", "status_damage"),
        ("弹药效率", "ammo_efficiency"),
        ("收起武器时弹匣每秒自动装填", "magazine_reloaded_s_when_holstered"), ("收起武器时", "magazine_reloaded_s_when_holstered"),
        ("重击准备速度", "heavy_attack_wind_up_speed"), ("重击充能速度", "heavy_attack_wind_up_speed"),
        ("在重击时的近战伤害", "melee_damage_on_heavy_attack"), ("重击伤害", "melee_damage_on_heavy_attack"),
        ("震地攻击伤害", "slam_attack_damage"), ("震地伤害", "slam_attack_damage"),
        ("招架角度", "parry_angle"),
        ("额外连击数几率", "chance_to_gain_extra_combo_count"), ("额外连击几率", "chance_to_gain_extra_combo_count"),
        ("几率来获得连击数", "chance_to_gain_combo_count"), ("获得连击数", "chance_to_gain_combo_count"),
        ("暴击几率", "critical_chance"), ("暴击率", "critical_chance"),
        ("暴击伤害", "critical_damage"),
        ("多重射击", "multishot"),
        ("触发几率", "status_chance"), ("触发率", "status_chance"), ("异常状态几率", "status_chance"),
        ("触发时间", "status_duration"), ("异常状态持续", "status_duration"),
        ("火焰伤害", "heat_damage"), ("冰冻伤害", "cold_damage"),
        ("电击伤害", "electric_damage"), ("毒素伤害", "toxin_damage"),
        ("爆炸伤害", "blast"), ("腐蚀伤害", "corrosive"), ("毒气伤害", "gas"),
        ("磁力伤害", "magnetic"), ("辐射伤害", "radiation"), ("病毒伤害", "viral"),
        ("攻击速度", "fire_rate_/_attack_speed"), ("射速", "fire_rate_/_attack_speed"),
        ("近战伤害", "base_damage_/_melee_damage"), ("基础伤害", "base_damage_/_melee_damage"),
        ("攻击范围", "range"),
        ("连击持续", "combo_duration"), ("初始连击", "initial_combo"), ("重击效率", "channeling_efficiency"),
        ("弹匣容量", "magazine_capacity"), ("装填速度", "reload_speed"), ("弹药最大", "ammo_maximum"),
        ("后坐力", "recoil"), ("变焦", "zoom"), ("穿透", "punch_through"), ("投射物", "projectile_speed"),
        ("切割伤害", "slash_damage"), ("穿刺伤害", "puncture_damage"), ("冲击伤害", "impact_damage"),
        ("对 Grineer", "damage_vs_grineer"), ("对 Corpus", "damage_vs_corpus"), ("对 Infested", "damage_vs_infested"),
        ("对 Orokin", "damage_to_orokin"), ("对奥罗金", "damage_to_orokin"),
        ("对炽蛇军", "damage_to_scaldra"), ("对 Scaldra", "damage_to_scaldra"),
        ("对科腐者", "damage_to_techrot"), ("对 Techrot", "damage_to_techrot"),
        ("伤害", "base_damage_/_melee_damage")
    };

    public IReadOnlyList<RivenWeaponEntry> Weapons => _weapons;
    public IReadOnlyList<RivenAttrEntry> Attributes => _attrs;

    public RivenAnalyzerService()
    {
        LoadData();
    }


    private void LoadData()
    {
        var path = Path.Combine(Models.AppPaths.DataDir, "riven_data.json");
        if (!File.Exists(path)) return;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var opts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
            if (doc.RootElement.TryGetProperty("weapons", out var wEl))
            {
                var ws = JsonSerializer.Deserialize<List<RivenWeaponEntry>>(wEl.GetRawText(), opts);
                if (ws != null) _weapons.AddRange(ws);
            }
            if (doc.RootElement.TryGetProperty("attributes", out var aEl))
            {
                var at = JsonSerializer.Deserialize<List<RivenAttrEntry>>(aEl.GetRawText(), opts);
                if (at != null)
                {
                    _attrs.AddRange(at);
                    foreach (var a in at)
                        _attrSlugToZh[a.Slug] = a.NameZh;
                }
            }
        }
        catch { }
    }

    internal RivenWeaponEntry? FindEditorWeapon(string input)
    {
        string q = input.Trim();
        if (q.Length == 0) return null;
        var matches = SearchWeapons(q, 2);
        return matches.Count == 1 ? matches[0] : matches.FirstOrDefault(w =>
            new[] { w.NameZh, w.NameEn, w.Slug }.Contains(q, StringComparer.OrdinalIgnoreCase));
    }

    internal RivenAttrEntry[] EditorAttributes(RivenWeaponEntry? weapon) =>
        new[] { new RivenAttrEntry { NameZh = "选择属性" } }.Concat(Attributes
            .Where(a => weapon == null || a.ExclusiveTo.Length == 0 || a.ExclusiveTo.Contains(weapon.RivenType))
            .OrderBy(a => a.NameZh)).ToArray();

    public List<RivenWeaponEntry> SearchWeapons(string query, int max = 25)
    {
        if (string.IsNullOrWhiteSpace(query)) return _weapons.Take(max).ToList();
        var q = query.Trim();
        return _weapons
            .Where(w => w.NameZh.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                        w.NameEn.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                        w.Slug.Contains(q, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(w => w.NameZh.Equals(q, StringComparison.OrdinalIgnoreCase) || w.NameEn.Equals(q, StringComparison.OrdinalIgnoreCase))
            .ThenBy(w => w.NameZh.Length)
            .Take(max)
            .ToList();
    }

    /// <summary>
    /// 从框选紫卡的 OCR 行（或手工粘贴文本）纯本地解析武器、识别正负词条并给出 S~F 品质评级
    /// </summary>
    public static string NormalizeCardLine(string raw)
    {
        var line = raw.Normalize(System.Text.NormalizationForm.FormKC).Trim()
            .Replace('−','-').Replace('–','-').Replace("变隹","变焦");
        // 近战暴击几率的“率”在重击换行提示前可能被 OCR 拆成偏旁和标点。
        line = Regex.Replace(line, @"暴\s*击\s*几[冫〈<‘’'""\s]{0,7}(?=\(\s*重\s*击)", "暴击几率");
        // Windows 简中 OCR 会拆开一段数值，并将小数点读作间隔点。
        line = Regex.Replace(line, @"(?<=\d)\s+(?=\d)", "");
        line = Regex.Replace(line, @"(?<=\d)\s*[·•.,،]\s*(?=\d)", ".");
        return Regex.Replace(line, @"(?<=[\p{IsCJKUnifiedIdeographs}])\s*[·•]\s*(?=[\p{IsCJKUnifiedIdeographs}])", "·");
    }

    // Preserve the Chinese attribute and use the English pass only when the same line corroborates the number.
    public static string ReadBilingualStatLine(OcrLineItem line, IEnumerable<OcrLineItem> english)
    {
        var text = NormalizeCardLine(line.Text);
        var bounds = line.Bounds;
        IEnumerable<string> SameLine() => english.Where(e =>
            Math.Abs((e.Bounds.Top + e.Bounds.Height / 2) - (bounds.Top + bounds.Height / 2)) <= bounds.Height / 2 &&
            e.Bounds.Left < bounds.Right && e.Bounds.Right > bounds.Left)
            .Select(e => NormalizeCardLine(e.Text));

        text = Regex.Replace(text, @"(对\s*)[Il]nfested", "$1Infested", RegexOptions.IgnoreCase);
        var factor = Regex.Match(text, @"^[x×]\s*(?<number>[\dILl.,·•\s]+)(?<label>对\s*(?<faction>Corpus|Grineer|Infested)\s*的伤害)$", RegexOptions.IgnoreCase);
        if (factor.Success && !Regex.IsMatch(factor.Groups["number"].Value.Trim(), @"^\d+\.\d+$"))
        {
            string digits = string.Concat(factor.Groups["number"].Value.Where(char.IsAsciiDigit));
            string faction = factor.Groups["faction"].Value;
            var factionLines = SameLine().Where(value => value.Replace(" ", "").Contains(faction, StringComparison.OrdinalIgnoreCase));
            var englishNumbers = factionLines
                .Select(value => Regex.Match(value, @"^[x×]\s*(\d+\.\d+)", RegexOptions.IgnoreCase))
                .Where(match => match.Success).ToArray();
            var factors = englishNumbers
                .Where(match => digits.Length >= 2 &&
                    string.Concat(match.Groups[1].Value.Where(char.IsAsciiDigit)).EndsWith(digits, StringComparison.Ordinal))
                .Select(match => match.Groups[1].Value).Distinct().ToArray();
            if (factors.Length == 1) return "x" + factors[0] + " " + factor.Groups["label"].Value;
            var faded = Regex.Match(factor.Groups["number"].Value.Trim(), @"^[IlL]\s*[.·•]?\s*(\d{2})$");
            if (faded.Success && englishNumbers.Length == 0 && factionLines.Any())
                return "x1." + faded.Groups[1].Value + " " + factor.Groups["label"].Value;
            return text;
        }

        var damaged = Regex.Match(text, @"^(?<prefix>[^+\-\d%]{0,3})\s*(?<number>\d+(?:\.\d+)?)\s*%(?<label>.+)$");
        if (!damaged.Success) return text;
        var number = damaged.Groups["number"].Value;
        var candidates = SameLine()
            .Select(e => Regex.Match(e, @"^([+-])\1?\s*(\d+(?:\.\d+)?)\s*(?:%|0/0|$)"))
            .Where(m => m.Success && (m.Groups[2].Value == number ||
                (damaged.Groups["prefix"].Value.Any(char.IsLetter) && number.Contains('.') &&
                 m.Groups[2].Value.EndsWith(number, StringComparison.Ordinal))))
            .Select(m => m.Groups[1].Value + m.Groups[2].Value).Distinct().ToArray();
        return candidates.Length == 1 ? candidates[0] + "%" + damaged.Groups["label"].Value : text;
    }

    internal static bool IsConfidentCard(RivenGradeReport? report) =>
        report != null && !string.IsNullOrWhiteSpace(report.Weapon.Slug) &&
        report.Stats.Count(s => !s.IsCurse) is >= 2 and <= 3 &&
        report.Stats.Count(s => s.IsCurse) <= 1 &&
        report.Stats.Select(s => s.AttrSlug).Distinct().Count() == report.Stats.Count;

    internal static bool HasPurpleCardHeader(System.Drawing.Bitmap image)
    {
        if (image.Width < 60 || image.Height < image.Width) return false;
        int top = image.Height / 7;
        int left = image.Width * 2 / 5, right = image.Width * 3 / 5;
        int purple = 0, total = 0;
        for (int y = 0; y < top; y += 3)
            for (int x = left; x < right; x += 3)
            {
                var c = image.GetPixel(x,y);
                if (c.R >= 105 && c.B >= 125 && c.R >= c.G + 18 && c.B >= c.G + 28) purple++;
                total++;
            }
        return total > 0 && purple * 100 >= total * 4;
    }

    public RivenGradeReport? AnalyzeRivenLines(IEnumerable<string> rawLines, RivenWeaponEntry? overrideWeapon = null, int? overrideRank = null)
    {
        var lines = rawLines.Select(NormalizeCardLine).Where(l => !string.IsNullOrEmpty(l)).ToList();
        if (lines.Count == 0) return null;

        var weapon = overrideWeapon ?? DetectWeaponFromLines(lines);
        if (weapon == null) return null;

        // 提取带有 +/- 数值或 x0.58 / x1.45 派系倍率的词条行
        var rxStat = new Regex(@"([+\-−])\s*(\d+(?:\.\d+)?)\s*%?\s*(.+)$");
        var rxMult = new Regex(@"^[x×]\s*(\d+\.\d+)\s*(.+)$", RegexOptions.IgnoreCase);
        var parsedRaw = new List<(double Val, RivenAttrEntry Attr, bool IsCurse)>();
        var unrecognized = new List<string>();

        foreach (var line in lines)
        {
            double signedVal;
            string label;
            var m = rxStat.Match(line);
            bool factionMultiplier = false;
            if (m.Success)
            {
                bool isMinus = m.Groups[1].Value != "+";
                if (!double.TryParse(m.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double mag))
                    continue;
                signedVal = isMinus ? -mag : mag;
                label = m.Groups[3].Value.Trim();
            }
            else
            {
                var mm = rxMult.Match(line);
                if (!mm.Success || !double.TryParse(mm.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double factor))
                {
                    if (line.Any(char.IsDigit) && (line.Contains('%') ||
                        Regex.IsMatch(line, @"^[x×]\s*[\dILl].*对", RegexOptions.IgnoreCase)))
                        unrecognized.Add(line);
                    continue;
                }
                signedVal = Math.Round((factor - 1.0) * 100.0, 2);
                label = mm.Groups[2].Value.Trim();
                factionMultiplier = true;
            }

            var attr = ResolveAttribute(label);
            if (attr == null || factionMultiplier &&
                !attr.Slug.StartsWith("damage_vs_", StringComparison.Ordinal) &&
                !attr.Slug.StartsWith("damage_to_", StringComparison.Ordinal))
            {
                unrecognized.Add(line);
                continue;
            }

            // 后坐力特殊性：负后坐力（减小后坐力）是正面增益，正后坐力（增加后坐力）才是负面诅咒！
            bool isCurse = attr.PositiveIsNegative || attr.Slug == "recoil"
                ? (signedVal > 0)
                : (signedVal < 0);

            parsedRaw.Add((signedVal, attr, isCurse));
        }

        return GradeStats(weapon, parsedRaw, overrideRank, unrecognized);
    }

    internal RivenGradeReport CreatePreviewReport(bool strongRoll)
    {
        var weapon = _weapons.FirstOrDefault(w => w.Slug == "torid")
            ?? new RivenWeaponEntry { Slug = "torid", NameEn = "Torid", NameZh = "托里德" };
        (string Slug, string Name, double Factor, bool Curse)[] sample = strongRoll
            ? [("critical_chance", "暴击几率", 1.06, false), ("critical_damage", "暴击伤害", 1.04, false),
               ("multishot", "多重射击", 1.00, false), ("zoom", "变焦", 0.94, true)]
            : [("base_damage_/_melee_damage", "伤害", 0.97, false), ("toxin_damage", "毒素伤害", 0.94, false),
               ("reload_speed", "装填速度", 1.01, false)];
        GetComboMultipliers(3, strongRoll, out double buff, out double curse);
        var stats = sample.Select(s =>
        {
            double value = LookupBaseStat(weapon.RivenType, s.Slug) * weapon.Disposition * (s.Curse ? -curse : buff) * s.Factor;
            return (Math.Round(value, 1), new RivenAttrEntry { Slug = s.Slug, NameZh = s.Name }, s.Curse);
        }).ToList();
        return GradeStats(weapon, stats, overrideRank: 8);
    }

    public RivenGradeReport GradeStats(RivenWeaponEntry weapon, List<(double Val, RivenAttrEntry Attr, bool IsCurse)> parsedRaw,
        int? overrideRank = null, List<string>? unknown = null)
    {
        var unrecognized = unknown ?? new List<string>();
        if (parsedRaw.Count == 0)
        {
            return new RivenGradeReport
            {
                Weapon = weapon,
                UnrecognizedLines = unrecognized
            };
        }

        int buffCount = parsedRaw.Count(p => !p.IsCurse);
        bool hasCurse = parsedRaw.Any(p => p.IsCurse);
        GetComboMultipliers(buffCount, hasCurse, out double buffMult, out double curseMult);

        // 推断等级 (0 ~ 8)，默认尝试容量推算或按第一条词条落点自动匹配等级
        bool inferred = false;
        int rank = overrideRank ?? InferModRank(weapon, parsedRaw[0].Attr.Slug, Math.Abs(parsedRaw[0].Val), parsedRaw[0].IsCurse ? curseMult : buffMult, out inferred);

        var report = new RivenGradeReport
        {
            Weapon = weapon,
            DetectedRank = rank,
            RankInferred = overrideRank == null && inferred,
            UnrecognizedLines = unrecognized
        };

        (double Center, double Min, double Max) FullRankRange(string slug, double multiplier)
        {
            double center = LookupBaseStat(weapon.RivenType, slug) * weapon.Disposition * multiplier;
            return (center, Math.Round(center * 0.90, 2), Math.Round(center * 1.10, 2));
        }

        double scaleToMax = 9.0 / (rank + 1);
        foreach (var item in parsedRaw)
        {
            double maxValAbs = Math.Round(Math.Abs(item.Val) * scaleToMax, 2);
            double mult = item.IsCurse ? Math.Abs(curseMult) : buffMult;
            var (center, minAbs, maxAbs) = FullRankRange(item.Attr.Slug, mult);

            double quality = 50.0;
            if (center > 0.001 && maxAbs > minAbs)
            {
                double pos = (maxValAbs - minAbs) / (maxAbs - minAbs) * 100.0;
                pos = Math.Clamp(pos, 0.0, 100.0);
                // 负面词条数值越小越温和，因此品质 = 100 - pos
                quality = item.IsCurse ? (100.0 - pos) : pos;
            }
            quality = Math.Round(quality, 1);

            double sign = item.Val < 0 ? -1.0 : 1.0;
            report.Stats.Add(new RivenStatGradeLine
            {
                AttrNameZh = item.Attr.NameZh,
                AttrSlug = item.Attr.Slug,
                IsCurse = item.IsCurse,
                RawValue = item.Val,
                MaxRankValue = Math.Round(maxValAbs * sign, 1),
                MinRange = Math.Round(minAbs * sign, 1),
                MaxRange = Math.Round(maxAbs * sign, 1),
                HasRange = center > 0,
                UpperLimitPercent = maxAbs > 0 ? 100 * maxValAbs / maxAbs : 0,
                QualityPercent = quality,
                Grade = center <= 0 || maxValAbs < minAbs - 0.5 * scaleToMax || maxValAbs > maxAbs + 0.5 * scaleToMax ? "待核" : MapQualityToGrade(quality)
            });
        }

        if (report.Stats.All(s => s.Grade != "待核"))
        {
            report.AverageQuality = Math.Round(report.Stats.Average(s => s.QualityPercent), 1);
            report.OverallGrade = MapQualityToGrade(report.AverageQuality);
        }
        else
        {
            report.OverallGrade = "待核";
            if (buffCount == 3 && !hasCurse && report.Stats.All(s => s.HasRange))
            {
                GetComboMultipliers(3, true, out double withNegative, out _);
                IEnumerable<int> candidateRanks = overrideRank.HasValue ? [rank] : Enumerable.Range(0, 9);
                bool FitsAnyRank(double multiplier) => candidateRanks.Any(candidate =>
                {
                    double rankFactor = (candidate + 1) / 9.0;
                    return parsedRaw.All(item =>
                    {
                        var (_, min, max) = FullRankRange(item.Attr.Slug, multiplier);
                        double observed = Math.Abs(item.Val);
                        return observed >= min * rankFactor - 0.5 && observed <= max * rankFactor + 0.5;
                    });
                });

                report.LikelyMissingNegative = FitsAnyRank(withNegative) && !FitsAnyRank(buffMult);
            }
        }
        return report;
    }

    public static void GetComboMultipliers(int buffCount, bool hasCurse, out double buffMult, out double curseMult)
    {
        if (buffCount >= 3)
        {
            buffMult = hasCurse ? 0.9375 : 0.75;
            curseMult = hasCurse ? 0.75 : 0.0;
        }
        else
        {
            buffMult = hasCurse ? 1.2375 : 0.99;
            curseMult = hasCurse ? 0.495 : 0.0;
        }
    }

    public static string MapQualityToGrade(double q)
    {
        if (q >= 97.5) return "S";
        if (q >= 87.5) return "A+";
        if (q >= 77.5) return "A";
        if (q >= 67.5) return "A-";
        if (q >= 57.5) return "B+";
        if (q >= 42.5) return "B";
        if (q >= 32.5) return "B-";
        if (q >= 22.5) return "C+";
        if (q >= 12.5) return "C";
        if (q >= 2.5) return "C-";
        return "F";
    }

    private int InferModRank(RivenWeaponEntry weapon, string attrSlug, double absObserved, double mult, out bool inferred)
    {
        inferred = true;
        double baseStat = LookupBaseStat(weapon.RivenType, attrSlug);
        if (baseStat <= 0) return 8;

        double fullCenter = baseStat * weapon.Disposition * Math.Abs(mult);
        int bestRank = 8;
        double bestErr = double.MaxValue;
        for (int r = 8; r >= 0; r--)
        {
            double c = fullCenter * (r + 1) / 9.0;
            if (absObserved >= c * 0.88 && absObserved <= c * 1.12)
            {
                return r;
            }
            double err = Math.Abs(absObserved - c);
            if (err < bestErr)
            {
                bestErr = err;
                bestRank = r;
            }
        }
        return bestRank;
    }

    internal static double LookupBaseStat(string rivenType, string slug)
    {
        var key = rivenType.ToLowerInvariant() switch
        {
            "kitgun" => "pistol",
            "zaw" => "melee",
            _ => rivenType.ToLowerInvariant()
        };
        if (!BaseStatTable.TryGetValue(key, out var map))
            map = BaseStatTable["rifle"];

        if (slug == "channeling_damage") slug = "initial_combo";
        if (slug.StartsWith("damage_vs_", StringComparison.OrdinalIgnoreCase) || slug.StartsWith("damage_to_", StringComparison.OrdinalIgnoreCase))
            return 45.0;

        if (slug is "gas" or "blast" or "viral" or "magnetic" or "radiation" or "corrosive")
            return 90.0;
        return map.GetValueOrDefault(slug);
    }

    internal RivenWeaponEntry? FindExactWeaponLabel(IEnumerable<string> labels)
    {
        var names = labels.Select(NormalizeCardLine).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var matches = _weapons.Where(w => (w.NameZh.Length > 0 && names.Contains(w.NameZh)) ||
            (w.NameEn.Length > 0 && names.Contains(w.NameEn))).Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    private RivenWeaponEntry? DetectWeaponFromLines(List<string> lines)
    {
        var joined = string.Join(" ", lines).Replace("冰淞", "冰凇");
        foreach (var w in _weapons.OrderByDescending(x => x.NameZh.Length))
        {
            if ((!string.IsNullOrEmpty(w.NameZh) && joined.Contains(w.NameZh, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrEmpty(w.NameEn) && joined.Contains(w.NameEn, StringComparison.OrdinalIgnoreCase)))
            {
                return w;
            }
        }
        return null;
    }

    private RivenAttrEntry? ResolveAttribute(string text)
    {
        // 选择最长的匹配名称，避免通用“伤害”截走“对 Corpus 伤害”等具体词条。
        RivenAttrEntry? best = null;
        int bestLength = 0;
        void Consider(string keyword, RivenAttrEntry? attr)
        {
            if (attr != null && keyword.Length > bestLength &&
                text.Contains(keyword, StringComparison.OrdinalIgnoreCase))
            {
                best = attr;
                bestLength = keyword.Length;
            }
        }
        foreach (var attr in _attrs)
        {
            Consider(attr.NameZh, attr);
            Consider(attr.NameEn, attr);
        }
        foreach (var (keyword, slug) in ZhStatKeywords)
            Consider(keyword, _attrs.FirstOrDefault(a => a.Slug == slug));
        return best;
    }

    public async Task<List<RivenAuctionListing>> SearchOnlineAuctionsAsync(RivenWeaponEntry weapon)
    {
        var list = new List<RivenAuctionListing>();
        try
        {
            var url = $"https://api.warframe.market/v1/auctions/search?type=riven&weapon_url_name={weapon.Slug}&sort_by=price_asc";
            var json = await Http.GetStringAsync(url);
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("payload", out var payload) ||
                !payload.TryGetProperty("auctions", out var arr) ||
                arr.ValueKind != JsonValueKind.Array)
            {
                return list;
            }

            foreach (var el in arr.EnumerateArray())
            {
                string status = "offline";
                string seller = "";
                if (el.TryGetProperty("owner", out var owner))
                {
                    status = owner.TryGetProperty("status", out var st) ? (st.GetString() ?? "offline") : "offline";
                    seller = owner.TryGetProperty("ingame_name", out var ign) ? (ign.GetString() ?? "") : "";
                }
                if (status != "ingame" && status != "online")
                    continue;

                int? buyout = el.TryGetProperty("buyout_price", out var bp) && bp.ValueKind == JsonValueKind.Number ? bp.GetInt32() : null;
                int start = el.TryGetProperty("starting_price", out var sp) && sp.ValueKind == JsonValueKind.Number ? sp.GetInt32() : 0;

                if (!el.TryGetProperty("item", out var item)) continue;
                int rank = item.TryGetProperty("mod_rank", out var mr) && mr.TryGetInt32(out var mri) ? mri : -1;
                int rolls = item.TryGetProperty("re_rolls", out var rr) && rr.TryGetInt32(out var rri) ? rri : -1;
                int mastery = item.TryGetProperty("mastery_level", out var ml) && ml.TryGetInt32(out var mli) ? mli : -1;
                string pol = item.TryGetProperty("polarity", out var po) ? (po.GetString() ?? "") : "";
                string rName = item.TryGetProperty("name", out var nm) ? (nm.GetString() ?? "") : "";

                var attrParts = new List<string>();
                var parsedAttrs = new List<RivenAuctionStat>();
                if (item.TryGetProperty("attributes", out var atArr) && atArr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var a in atArr.EnumerateArray())
                    {
                        var uName = a.TryGetProperty("url_name", out var un) ? (un.GetString() ?? "") : "";
                        double val = a.TryGetProperty("value", out var vl) && vl.TryGetDouble(out var vld) ? vld : 0;
                        bool isPos = a.TryGetProperty("positive", out var posProp) && posProp.ValueKind == JsonValueKind.True
                            ? true
                            : (a.TryGetProperty("positive", out var negProp) && negProp.ValueKind == JsonValueKind.False ? false : val >= 0);
                        var zh = _attrSlugToZh.TryGetValue(uName, out var z) ? z : uName;
                        var stat = RivenAuctionStat.FromMarket(uName, zh, _attrs.FirstOrDefault(a => a.Slug == uName)?.Unit, val, isPos);
                        attrParts.Add(stat.TextZh);
                        parsedAttrs.Add(stat);
                    }
                }

                var priceStr = buyout.HasValue ? $"{buyout.Value}" : $"{start}";
                list.Add(new RivenAuctionListing
                {
                    Seller = seller,
                    Status = status,
                    BuyoutPrice = buyout,
                    StartingPrice = start,
                    ModRank = rank,
                    ReRolls = rolls,
                    MasteryLevel = mastery,
                    Polarity = pol,
                    RivenName = rName,
                    AttrSummary = string.Join("  |  ", attrParts),
                    ParsedAttrs = parsedAttrs,
                    WhisperCommand = $"/w {seller} Hi! I'd like to buy your {weapon.NameEn} {rName} Riven for {priceStr} platinum. (warframe.market)"
                });

                if (list.Count >= 30) break;
            }
        }
        catch { }
        return list;
    }

    /// <summary>
    /// 按与当前扫描紫卡的词条重合度（Similarity %）排序在线拍卖列表
    /// </summary>
    public static List<(RivenAuctionListing Listing, int SimilarityPercent)> RankSimilarAuctions(
        RivenGradeReport report,
        IEnumerable<RivenAuctionListing> auctions,
        int take = 6)
    {
        var targetPos = report.Stats.Where(s => !s.IsCurse).Select(s => s.AttrSlug).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var targetNeg = report.Stats.Where(s => s.IsCurse).Select(s => s.AttrSlug).ToHashSet(StringComparer.OrdinalIgnoreCase);
        int denom = Math.Max(1, targetPos.Count + targetNeg.Count);

        return auctions
            .Select(a =>
            {
                int matched = 0;
                foreach (var pa in a.ParsedAttrs)
                {
                    if (pa.IsPositive && targetPos.Contains(pa.Slug)) matched++;
                    else if (!pa.IsPositive && targetNeg.Contains(pa.Slug)) matched++;
                }
                int sim = (int)Math.Round(matched * 100.0 / denom);
                int price = a.BuyoutPrice ?? a.StartingPrice;
                return (Listing: a, SimilarityPercent: sim, Price: price);
            })
            .OrderByDescending(x => x.SimilarityPercent)
            .ThenBy(x => x.Price > 0 ? x.Price : int.MaxValue)
            .Take(take)
            .Select(x => (x.Listing, x.SimilarityPercent))
            .ToList();
    }

    public static readonly Lazy<Dictionary<string, RivenWeaponProfileDef>> WeaponProfiles = new(LoadWeaponProfiles);

    private static Dictionary<string, RivenWeaponProfileDef> LoadWeaponProfiles()
    {
        var dict = new Dictionary<string, RivenWeaponProfileDef>(StringComparer.OrdinalIgnoreCase);
        var path = Path.Combine(Models.AppPaths.DataDir, "riven_profiles.json");
        if (!File.Exists(path)) return dict;
        try
        {
            var opts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
            var loaded = JsonSerializer.Deserialize<Dictionary<string, RivenWeaponProfileDef>>(File.ReadAllText(path), opts);
            if (loaded != null)
            {
                foreach (var kv in loaded)
                    dict[kv.Key] = kv.Value;
            }
        }
        catch { }
        return dict;
    }

    internal static string NormalizeAttrSlug(string slug) =>
        slug.Equals("initial_combo", StringComparison.OrdinalIgnoreCase) ? "channeling_damage" : slug;

    internal static string FormatStatValue(string slug, double val)
    {
        if (slug.StartsWith("damage_vs_", StringComparison.OrdinalIgnoreCase) ||
            slug.StartsWith("damage_to_", StringComparison.OrdinalIgnoreCase))
            return $"×{1 + val / 100:0.00}";
        return NormalizeAttrSlug(slug).ToLowerInvariant() switch
        {
            "punch_through" or "range" or "channeling_damage" => $"{val:+0.0;-0.0}",
            "combo_duration" => $"{val:+0.0;-0.0}秒",
            "parry_angle" => $"{val:+0.0;-0.0}°",
            _ => $"{val:+0.0;-0.0}%"
        };
    }

    public static RivenRollRecommendations GetRecommendedRolls(
        RivenGradeReport report,
        IReadOnlyList<RivenAuctionListing>? liveAuctions = null)
    {
        var posSet = report.Stats.Where(s => !s.IsCurse).Select(s => NormalizeAttrSlug(s.AttrSlug)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var negSet = report.Stats.Where(s => s.IsCurse).Select(s => NormalizeAttrSlug(s.AttrSlug)).ToHashSet(StringComparer.OrdinalIgnoreCase);

        (string Slug, string Zh)[] mandatory;
        (string Slug, string Zh)[] optional;
        (string Slug, string Zh)[] bestNeg;
        string sourceNote;

        if (!string.IsNullOrEmpty(report.Weapon.Slug) &&
            WeaponProfiles.Value.TryGetValue(report.Weapon.Slug, out var prof) &&
            prof.Mandatory.Count > 0)
        {
            mandatory = prof.Mandatory.Select(x => (NormalizeAttrSlug(x.Slug), x.Zh)).ToArray();
            optional = prof.Optional.Select(x => (NormalizeAttrSlug(x.Slug), x.Zh)).ToArray();
            bestNeg = prof.Negatives.Select(x => (NormalizeAttrSlug(x.Slug), x.Zh)).ToArray();
            sourceNote = prof.Archetype;
        }
        else
        {
            bool isMelee = report.Weapon.RivenType.Equals("melee", StringComparison.OrdinalIgnoreCase) ||
                           report.Weapon.RivenType.Equals("zaw", StringComparison.OrdinalIgnoreCase);

            mandatory = isMelee
                ? [("critical_damage", "暴击伤害"), ("critical_chance", "暴击几率"), ("fire_rate_/_attack_speed", "攻击速度")]
                : [("multishot", "多重射击"), ("critical_damage", "暴击伤害"), ("critical_chance", "暴击几率")];

            optional = isMelee
                ? [("range", "攻击范围"), ("base_damage_/_melee_damage", "近战伤害"), ("toxin_damage", "毒素伤害"), ("electric_damage", "电击伤害"), ("channeling_damage", "初始连击")]
                : [("base_damage_/_melee_damage", "基础伤害"), ("toxin_damage", "毒素伤害"), ("cold_damage", "冰冻伤害"), ("heat_damage", "火焰伤害"), ("fire_rate_/_attack_speed", "射速")];

            bestNeg = isMelee
                ? [("critical_chance_on_slide_attack", "-滑行暴击"), ("finisher_damage", "-处决伤害"), ("puncture_damage", "-穿刺伤害"), ("impact_damage", "-冲击伤害")]
                : [("zoom", "-变焦"), ("recoil", "+后坐力"), ("puncture_damage", "-穿刺伤害"), ("impact_damage", "-冲击伤害")];
            sourceNote = "通用类别基准规则";
        }

        // A+B 融合动态校验（防玩具卡刻意挂天价干扰）：
        // 仅当该武器有 >= 12 单有效一口价在线挂单（活跃主流武器），先用 IQR 四分位距剔除极端虚高离群单，
        // 若在正常中高价区间 (P65 ~ 上界) 中某备选词条出现率 >= 45%，自动标注「🔥市热门」提示
        var hotSlugs = ExtractAntiOutlierMarketHotStats(liveAuctions);
        if (hotSlugs.Count > 0)
        {
            sourceNote += "  ·  已结合实时市场去噪共识校验";
        }

        string FormatLabel((string Slug, string Zh) item, bool allowHot) =>
            allowHot && hotSlugs.Contains(item.Slug) && !item.Zh.Contains("🔥")
                ? $"{item.Zh}🔥"
                : item.Zh;

        return new RivenRollRecommendations
        {
            SourceNote = sourceNote,
            Mandatory = mandatory.Select(x => (FormatLabel(x, allowHot: false), posSet.Contains(x.Slug))).ToList(),
            Optional = optional.Select(x => (FormatLabel(x, allowHot: true), posSet.Contains(x.Slug))).ToList(),
            BestNegatives = bestNeg.Select(x => (x.Zh, negSet.Contains(x.Slug))).ToList(),
            MandatorySlugs = mandatory.Select(x => x.Slug).ToHashSet(StringComparer.OrdinalIgnoreCase),
            BestNegativeSlugs = bestNeg.Select(x => x.Slug).ToHashSet(StringComparer.OrdinalIgnoreCase)
        };
    }

    /// <summary>
    /// IQR 去离群值市场热门词条提取：彻底屏蔽冷门玩具卡少数人恶意挂几千白金导致的词条污染
    /// </summary>
    public static HashSet<string> ExtractAntiOutlierMarketHotStats(IReadOnlyList<RivenAuctionListing>? auctions)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (auctions == null || auctions.Count < 12) return result;

        var priced = auctions
            .Where(a => a.BuyoutPrice is >= 40 && a.ParsedAttrs.Count >= 2)
            .OrderBy(a => a.BuyoutPrice!.Value)
            .ToList();
        if (priced.Count < 12) return result;

        int q1 = priced[priced.Count / 4].BuyoutPrice!.Value;
        int q3 = priced[priced.Count * 3 / 4].BuyoutPrice!.Value;
        int iqr = Math.Max(50, q3 - q1);
        int maxSanePrice = q3 + (int)(iqr * 2.2); // 剔除超出 Q3 + 2.2*IQR 的离谱天价玩具挂单
        int minTierPrice = priced[(int)(priced.Count * 0.55)].BuyoutPrice!.Value;

        var upperNormalBand = priced
            .Where(a => a.BuyoutPrice!.Value >= minTierPrice && a.BuyoutPrice!.Value <= maxSanePrice)
            .ToList();
        if (upperNormalBand.Count < 5) return result;

        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var listing in upperNormalBand)
        {
            foreach (var attr in listing.ParsedAttrs.Where(p => p.IsPositive))
            {
                counts[attr.Slug] = counts.GetValueOrDefault(attr.Slug) + 1;
            }
        }

        int threshold = Math.Max(3, (int)Math.Ceiling(upperNormalBand.Count * 0.45));
        foreach (var (slug, cnt) in counts)
        {
            if (cnt >= threshold)
                result.Add(slug);
        }
        return result;
    }
}

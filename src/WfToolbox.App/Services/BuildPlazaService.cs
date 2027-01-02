using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using WfToolbox.App.Models;

namespace WfToolbox.App.Services;

public sealed record PlazaEquipmentOption(string NameEn, string NameZh, string Category)
{
    public string DisplayLabel => string.IsNullOrWhiteSpace(NameZh) || string.Equals(NameZh, NameEn, StringComparison.OrdinalIgnoreCase)
        ? NameEn
        : $"{NameZh} ({NameEn})";
}

public sealed record PlazaBuildEntry
{
    public string Id { get; init; } = "";
    public string EquipmentEn { get; init; } = "";
    public string EquipmentZh { get; init; } = "";
    public string Title { get; init; } = "";
    public string Category { get; init; } = "主武器";
    public string Stage { get; init; } = "社区分享";
    public string[] Tags { get; init; } = [];
    public bool IsFeatured { get; init; }
    public string Summary { get; init; } = "";
    public string Acquisition { get; init; } = "";
    public string AuthorName { get; init; } = "匿名天诺";
    public BuildSheet[]? Sheets { get; init; }
    public string? AuraOrStance { get; init; }
    public string? Exilus { get; init; }
    public string[] MainMods { get; init; } = [];
    public string[] Arcanes { get; init; } = [];
    public string? Riven { get; init; }
    public int SheetCount { get; init; } = 1;
    public int SaveCount { get; init; }
    public string PatchTag { get; init; } = "";
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; init; } = DateTimeOffset.UtcNow;
    public bool IsMine { get; init; }
    public bool IsBuiltIn { get; init; }

    [JsonIgnore] public bool HasRiven =>
        !string.IsNullOrWhiteSpace(Riven) ||
        (Sheets?.Any(s => !string.IsNullOrWhiteSpace(s.Riven) || (s.Slots?.Any(slot => slot.IsRivenCard) == true)) == true) ||
        MainMods.Any(m => m.Contains("紫卡", StringComparison.Ordinal) || m.Contains("裂罅", StringComparison.Ordinal) || m.Contains("Riven", StringComparison.OrdinalIgnoreCase));

    [JsonIgnore] public bool IsMultiSheet => SheetCount > 1 || (Sheets?.Length > 1);

    public SavedBuild ToSavedBuild()
    {
        if (Sheets is { Length: > 0 } structured)
        {
            var cloned = structured.Select(s => s with
            {
                Id = Guid.NewGuid(),
                Slots = BuildSlot.Complete(s.Slots),
                ArchonShards = s.ArchonShards?.ToArray()
            }).ToArray();
            var first = cloned[0];
            string firstRiven = string.IsNullOrWhiteSpace(first.Riven)
                ? BuildRivenSpec.NormalizeForStorage(Riven)
                : BuildRivenSpec.NormalizeForStorage(first.Riven);

            return new SavedBuild(first.Id, DateTimeOffset.Now, Title, ComposeFallbackNotes(), firstRiven)
            {
                SheetTitle = string.IsNullOrWhiteSpace(first.Title) ? (string.IsNullOrWhiteSpace(EquipmentZh) ? EquipmentEn : EquipmentZh) : first.Title,
                SheetRole = string.IsNullOrWhiteSpace(first.Role) ? Category : first.Role,
                SheetConfigLabel = first.ConfigLabel,
                SheetHelminth = first.Helminth,
                SheetArchonShards = first.ArchonShards,
                SheetIncarnonTree = first.IncarnonTree,
                SourceTag = "配装广场",
                Layout = first.Layout ?? BuildPlazaService.InferLayoutKind(Category),
                Slots = first.Slots,
                HasReadCardDetails = true,
                NeedsLayout = false,
                AdditionalSheets = cloned.Length > 1 ? cloned.Skip(1).ToArray() : null
            };
        }

        var layoutKind = BuildPlazaService.InferLayoutKind(Category);
        var slots = BuildSlot.Empty();
        var layout = BuildLayout.Find(layoutKind)!;
        var mainSpots = layout.MainSlots.ToArray();
        for (int i = 0; i < Math.Min(MainMods.Length, mainSpots.Length); i++)
        {
            string modName = MainMods[i]?.Trim() ?? "";
            if (modName.Length == 0) continue;
            var matched = BuildModCatalog.Find(modName);
            int pos = mainSpots[i].Position;
            slots[pos] = slots[pos] with { Name = matched?.Name ?? modName, Review = false };
        }

        if (!string.IsNullOrWhiteSpace(AuraOrStance))
        {
            var matched = BuildModCatalog.Find(AuraOrStance.Trim());
            slots[8] = slots[8] with { Name = matched?.Name ?? AuraOrStance.Trim(), Review = false };
        }

        if (!string.IsNullOrWhiteSpace(Exilus))
        {
            var matched = BuildModCatalog.Find(Exilus.Trim());
            slots[9] = slots[9] with { Name = matched?.Name ?? Exilus.Trim(), Review = false };
        }

        var arcaneSpots = layout.Extras.Where(e => slots[e.Position].IsArcane).Select(e => e.Position).ToArray();
        for (int i = 0; i < Math.Min(Arcanes.Length, arcaneSpots.Length); i++)
        {
            string arcName = Arcanes[i]?.Trim() ?? "";
            if (arcName.Length == 0) continue;
            slots[arcaneSpots[i]] = slots[arcaneSpots[i]] with { Name = arcName, Review = false };
        }

        string equipTitle = string.IsNullOrWhiteSpace(EquipmentZh) ? EquipmentEn : EquipmentZh;
        return new SavedBuild(Guid.NewGuid(), DateTimeOffset.Now, Title, ComposeFallbackNotes(), BuildRivenSpec.NormalizeForStorage(Riven))
        {
            SheetTitle = equipTitle,
            SheetRole = BuildPlazaService.InferRoleFromCategory(Category, layoutKind),
            SourceTag = "配装广场",
            Layout = layoutKind,
            Slots = slots,
            HasReadCardDetails = true,
            NeedsLayout = false
        };
    }

    private string ComposeFallbackNotes()
    {
        var lines = new List<string>();
        if (!string.IsNullOrWhiteSpace(Summary)) lines.Add($"配装思路：{Summary.Trim()}");
        if (!string.IsNullOrWhiteSpace(Acquisition)) lines.Add($"获取方式：{Acquisition.Trim()}");
        if (!string.IsNullOrWhiteSpace(AuthorName)) lines.Add($"配装作者：{AuthorName.Trim()}");
        if (!string.IsNullOrWhiteSpace(PatchTag)) lines.Add($"适用版本：{PatchTag.Trim()}");
        return string.Join("\n", lines);
    }
}

public sealed record PlazaPublishRequest(
    Guid LocalBuildId,
    string? ExistingPlazaId,
    string Title,
    string EquipmentEn,
    string EquipmentZh,
    string Category,
    string[] Tags,
    string Summary,
    string AuthorName,
    SavedBuild SourceBuild);

public sealed record PlazaValidationResult(
    bool IsValid,
    string Error,
    string NormalizedTitle,
    string NormalizedSummary,
    string NormalizedAuthor,
    string[] NormalizedTags,
    int FilledCardCount);

public sealed record PlazaQueryOptions(
    string SearchText = "",
    string CategoryFilter = "全部",
    string TagFilter = "",
    string SortBy = "hot",
    string ScopeFilter = "all",
    string RivenFilter = "all");

public sealed class PlazaLocalState
{
    public string LastAuthorName { get; set; } = "";
    public Dictionary<string, string> PublishedIdByLocalBuildId { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> SavedPlazaIds { get; set; } = [];
    public List<string> ReportedPlazaIds { get; set; } = [];
    public List<PlazaBuildEntry> CachedCloudBuilds { get; set; } = [];
    public DateTimeOffset? LastSyncedUtc { get; set; }
}

/// <summary>
/// 双版本共用的「配装广场」客户端服务：
/// - 路线 B（允许简短思路说明 + 客户端前置校验 + 服务端硬规则/关键词拦截 + 群众举报自动隐藏 + 精选标签）；
/// - 复用 Cloudflare Worker (/builds) + D1 存储与匿名 installId 归属权，不上传原图、只传结构化 JSON 卡槽；
/// - 内置 12 套精选配装作为离线兜底，云端未部署或离线时依然完整可用。
/// </summary>
public static partial class BuildPlazaService
{
    public const string CloudApiBase = "https://wftoolbox-update.martin-portfolio-private-deployment.workers.dev/builds";
    public const int MaxTitleLength = 40;
    public const int MaxSummaryLength = 160;
    public const int MaxAuthorLength = 16;
    public const int MaxTagCount = 3;
    public const int MinRequiredCards = 4;

    public static readonly string[] Categories = ["战甲", "主武器", "副武器", "近战", "同伴", "空战与载具"];

    public static readonly string[] PresetTags =
    [
        "常规通用", "钢铁之路", "高波耐力", "深层科研",
        "清图速刷", "Boss攻坚", "刷材料", "萌新开荒", "0极化"
    ];

    public static readonly string[] ReportReasons =
    [
        "广告或引流信息",
        "空配或乱填凑数",
        "版本严重过时",
        "违规或不适内容"
    ];

    private static readonly HttpClient CloudHttp = new() { Timeout = TimeSpan.FromSeconds(8), MaxResponseContentBufferSize = 2 * 1024 * 1024 };
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };
    private static readonly object StateLock = new();
    private static readonly Lazy<IReadOnlyList<PlazaEquipmentOption>> EquipmentCatalogLazy = new(LoadEquipmentCatalog);
    private static readonly Lazy<IReadOnlyList<PlazaBuildEntry>> BuiltInLazy = new(CreateBuiltInEntries);
    private static long _lastSyncTick;

    private static string StatePath => Path.Combine(AppPaths.ConfigDir, "build-plaza-state.json");

    public static string SourceLabel { get; private set; } = "内置精选";
    public static string LastSyncNote { get; private set; } = "";
    public static IReadOnlyList<PlazaEquipmentOption> EquipmentCatalog => EquipmentCatalogLazy.Value;
    public static IReadOnlyList<PlazaBuildEntry> BuiltInFeatured => BuiltInLazy.Value;

    // 客户端前置过滤正则（服务端将执行同源且更严格的二次拦截）
    [GeneratedRegex(@"(https?://|www\.|\b[a-z0-9-]+\.(com|cn|net|org|gg|tv|top|xyz|me|io)\b)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UrlPattern();

    [GeneratedRegex(@"(加\s*[qQ微vV]|[qQ]{2}\s*群|微信\s*[:：]?|[vV][xX]\s*[:：]?|企鹅群|代练|黑金|工作室|私聊领|免费领白金|刷白金)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SpamKeywordPattern();

    [GeneratedRegex(@"(?<!\d)\d{7,12}(?!\d)", RegexOptions.CultureInvariant)]
    private static partial Regex ContactNumberPattern();

    public static string CurrentPatchTag(DateTimeOffset? now = null) =>
        (now ?? DateTimeOffset.UtcNow).ToOffset(TimeSpan.FromHours(8)).ToString("yyyy.MM");

    public static BuildLayoutKind InferLayoutKind(string? category) => category switch
    {
        "战甲" => BuildLayoutKind.Warframe,
        "近战" or "近战武器" => BuildLayoutKind.Melee,
        "同伴" or "守护" => BuildLayoutKind.Companion,
        _ => BuildLayoutKind.Weapon
    };

    public static string InferRoleFromCategory(string? category, BuildLayoutKind layout) => category switch
    {
        "战甲" or "主武器" or "副武器" or "近战" or "同伴" => category,
        _ => BuildSheet.InferRole(layout)
    };

    public static string InferCategoryFromLayout(BuildLayoutKind? layout, string? catalogCategory = null)
    {
        if (!string.IsNullOrWhiteSpace(catalogCategory))
        {
            string mapped = MapCatalogCategory(catalogCategory);
            if (Categories.Contains(mapped, StringComparer.Ordinal)) return mapped;
        }
        return layout switch
        {
            BuildLayoutKind.Warframe => "战甲",
            BuildLayoutKind.Melee => "近战",
            BuildLayoutKind.Companion or BuildLayoutKind.CompanionWeapon => "同伴",
            BuildLayoutKind.Weapon => "主武器",
            _ => "空战与载具"
        };
    }

    private static string MapCatalogCategory(string raw) => raw.Trim() switch
    {
        "战甲" or "Warframes" => "战甲",
        "主武器" or "Primary" => "主武器",
        "副武器" or "Secondary" => "副武器",
        "近战" or "近战武器" or "Melee" => "近战",
        "同伴" or "同伴与守护" or "守护" or "宠物" or "Companions" or "Sentinels" or "SentinelWeapons" => "同伴",
        _ => "空战与载具"
    };

    // 常见战甲/装备社区中文外号映射至官方英文基础名，支持在投稿页输入如「小丑」「毒妈」「mira」秒搜。
    private static readonly (string Alias, string TargetEn)[] EquipmentSearchAliases =
    [
        ("小丑", "Mirage"), ("幻影", "Mirage"),
        ("毒妈", "Saryn"), ("萨琳", "Saryn"),
        ("电男", "Volt"), ("伏特", "Volt"),
        ("牛甲", "Rhino"), ("犀牛", "Rhino"),
        ("猫甲", "Khora"), ("寇拉", "Khora"),
        ("女枪", "Mesa"), ("梅萨", "Mesa"),
        ("花甲", "Wisp"), ("维斯普", "Wisp"),
        ("蝶妹", "Titania"), ("缇坦妮娅", "Titania"),
        ("摸尸", "Nekros"), ("死灵", "Nekros"),
        ("猴子", "Wukong"), ("齐天大圣", "Wukong"),
        ("水男", "Hydroid"),
        ("血妈", "Garuda"), ("迦楼罗", "Garuda"),
        ("鬼甲", "Sevagoth"),
        ("弓妹", "Ivara"),
        ("加速娃", "Nova"), ("诺瓦", "Nova"),
        ("高斯", "Gauss"),
        ("奶妈", "Trinity"),
        ("火鸡", "Ember"),
        ("冰男", "Frost"),
        ("音妈", "Octavia"),
        ("蛆甲", "Nidus"),
        ("沙甲", "Inaros"),
        ("龙甲", "Chroma"),
        ("扶她", "Equinox"), ("阴阳", "Equinox"),
        ("玻璃甲", "Gara"),
        ("主教", "Harrow"),
        ("女汉子", "Hildryn"),
        ("茶妹", "Protea"),
        ("书甲", "Dante"),
        ("玉甲", "Jade"),
        ("狼妹", "Voruna"),
        ("宝石甲", "Citrine"),
        ("电妹", "Gyre"),
        ("磁妹", "Mag"),
        ("咖喱", "Excalibur"), ("黑咖喱", "Excalibur Umbra"),
        ("虚空甲", "Xaku"),
        ("鸟姐", "Zephyr"),
        ("工程", "Vauban"),
        ("瓦喵", "Valkyr"), ("狂战", "Valkyr"),
        ("蛇甲", "Lavos"),
        ("滑板妹", "Yareli"),
        ("鬼马", "Dagath"),
        ("水泥", "Qorvex"),
        ("狙甲", "Cyte-09"),
        ("脑溢血", "Nyx"),
        ("小黑", "Excalibur Umbra"),
        ("托里德", "Torid"),
        ("魔典", "Grimoire"),
    ];

    /// <summary>
    /// 按装备分类与关键字（中文名、英文名或常用社区外号）筛选官方装备候选项，按匹配度排序。
    /// </summary>
    public static IReadOnlyList<PlazaEquipmentOption> FilterEquipment(string? category, string? query)
    {
        string cat = string.IsNullOrWhiteSpace(category) ? "" : MapCatalogCategory(category);
        IEnumerable<PlazaEquipmentOption> pool = string.IsNullOrEmpty(cat)
            ? EquipmentCatalog
            : EquipmentCatalog.Where(e => string.Equals(e.Category, cat, StringComparison.Ordinal));

        string q = (query ?? "").Trim();
        if (q.Length == 0)
            return pool.ToList();

        // 若用户输入命中外号（完整包含或外号包含输入，如输入「小丑」命中 Mirage），追加对应的英文目标词一起匹配。
        var aliasTargets = EquipmentSearchAliases
            .Where(a => a.Alias.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                        q.Contains(a.Alias, StringComparison.OrdinalIgnoreCase))
            .Select(a => a.TargetEn)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        int Score(PlazaEquipmentOption item)
        {
            if (string.Equals(item.NameZh, q, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(item.NameEn, q, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(item.DisplayLabel, q, StringComparison.OrdinalIgnoreCase))
                return 0;
            if (item.NameEn.StartsWith(q, StringComparison.OrdinalIgnoreCase) ||
                item.NameZh.StartsWith(q, StringComparison.OrdinalIgnoreCase))
                return 1;
            if (aliasTargets.Any(t => string.Equals(item.NameEn, t, StringComparison.OrdinalIgnoreCase) ||
                                      item.NameEn.StartsWith(t + " ", StringComparison.OrdinalIgnoreCase)))
                return 2;
            if (item.NameZh.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                item.NameEn.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                item.DisplayLabel.Contains(q, StringComparison.OrdinalIgnoreCase))
                return 3;
            if (aliasTargets.Any(t => item.NameEn.Contains(t, StringComparison.OrdinalIgnoreCase)))
                return 4;
            return int.MaxValue;
        }

        return pool
            .Select(item => (Item: item, Rank: Score(item)))
            .Where(x => x.Rank < int.MaxValue)
            .OrderBy(x => x.Rank)
            .ThenBy(x => x.Item.NameEn.Length)
            .ThenBy(x => x.Item.DisplayLabel, StringComparer.CurrentCultureIgnoreCase)
            .Select(x => x.Item)
            .ToList();
    }

    private static IReadOnlyList<PlazaEquipmentOption> LoadEquipmentCatalog()
    {
        var items = AccountMasteryService.ReadCatalog();
        if (items.Count == 0) return [];
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<PlazaEquipmentOption>(items.Count);
        foreach (var item in items)
        {
            string en = item.NameEn?.Trim() ?? "";
            string zh = item.NameZh?.Trim() ?? "";
            if (en.Length == 0 || !seen.Add(en)) continue;
            list.Add(new PlazaEquipmentOption(en, zh.Length > 0 ? zh : en, MapCatalogCategory(item.Category ?? "")));
        }
        return list.OrderBy(e => e.NameZh, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>
    /// 按配装标题/卡片标题自动推测最匹配的官方装备（优先命中更长的名称，避免短名误匹配）。
    /// </summary>
    public static PlazaEquipmentOption? InferEquipment(SavedBuild build)
    {
        string haystack = $"{build.Name} {build.SheetTitle}".Trim();
        if (haystack.Length == 0) return null;
        string normalized = haystack.ToLowerInvariant();

        PlazaEquipmentOption? best = null;
        int bestLen = 0;
        foreach (var opt in EquipmentCatalog)
        {
            if (opt.NameZh.Length >= 2 && normalized.Contains(opt.NameZh.ToLowerInvariant(), StringComparison.Ordinal))
            {
                if (opt.NameZh.Length > bestLen)
                {
                    best = opt;
                    bestLen = opt.NameZh.Length;
                }
            }
            if (opt.NameEn.Length >= 3 && normalized.Contains(opt.NameEn.ToLowerInvariant(), StringComparison.Ordinal))
            {
                if (opt.NameEn.Length > bestLen)
                {
                    best = opt;
                    bestLen = opt.NameEn.Length;
                }
            }
        }
        return best;
    }

    public static PlazaValidationResult ValidateForPublish(
        string? title,
        string? category,
        IEnumerable<string>? tags,
        string? summary,
        string? authorName,
        SavedBuild build)
    {
        string cleanTitle = CollapseWhitespace(title);
        string cleanSummary = NormalizeMultiline(summary);
        string cleanAuthor = CollapseWhitespace(authorName);
        if (cleanAuthor.Length == 0) cleanAuthor = "匿名天诺";

        string[] cleanTags = (tags ?? [])
            .Where(t => !string.IsNullOrWhiteSpace(t) && PresetTags.Contains(t.Trim(), StringComparer.Ordinal))
            .Select(t => t.Trim())
            .Distinct(StringComparer.Ordinal)
            .Take(MaxTagCount)
            .ToArray();

        int filledCards = CountFilledCards(build);

        if (cleanTitle.Length < 2 || cleanTitle.Length > MaxTitleLength)
            return Invalid($"配装标题需在 2~{MaxTitleLength} 字之间。");

        if (string.IsNullOrWhiteSpace(category) || !Categories.Contains(category.Trim(), StringComparer.Ordinal))
            return Invalid("请选择正确的装备分类。");

        if (filledCards < MinRequiredCards)
            return Invalid($"首组配卡至少需要填写 {MinRequiredCards} 张 MOD 或赋能才可投稿（当前 {filledCards} 张）。");

        if (cleanSummary.Length > MaxSummaryLength)
            return Invalid($"配装思路说明不能超过 {MaxSummaryLength} 字（当前 {cleanSummary.Length} 字）。");

        if (cleanAuthor.Length > MaxAuthorLength)
            return Invalid($"作者署名不能超过 {MaxAuthorLength} 字。");

        if (ContainsBlockedContent(cleanTitle, out var reason) ||
            ContainsBlockedContent(cleanSummary, out reason) ||
            ContainsBlockedContent(cleanAuthor, out reason))
            return Invalid(reason);

        return new PlazaValidationResult(true, "", cleanTitle, cleanSummary, cleanAuthor, cleanTags, filledCards);

        PlazaValidationResult Invalid(string msg) =>
            new(false, msg, cleanTitle, cleanSummary, cleanAuthor, cleanTags, filledCards);
    }

    public static bool ContainsBlockedContent(string text, out string reason)
    {
        reason = "";
        if (string.IsNullOrWhiteSpace(text)) return false;
        if (UrlPattern().IsMatch(text))
        {
            reason = "为防止广告引流，标题/思路/署名中不允许包含网址链接。";
            return true;
        }
        if (SpamKeywordPattern().IsMatch(text))
        {
            reason = "内容触发了防广告过滤规则（禁止群号/联系方式/代练引流）。";
            return true;
        }
        if (ContactNumberPattern().IsMatch(text))
        {
            reason = "请勿在配装说明中填写 7 位以上连续数字（如群号/联系方式）。";
            return true;
        }
        return false;
    }

    public static int CountFilledCards(SavedBuild build)
    {
        var first = build.Sheets.FirstOrDefault();
        if (first?.Slots == null) return 0;
        return first.Slots.Count(s => !string.IsNullOrWhiteSpace(s.Name));
    }

    public static (string? AuraOrStance, string? Exilus, string[] MainMods, string[] Arcanes, int SheetCount) ExtractPreview(SavedBuild build)
    {
        var sheets = build.Sheets.ToList();
        var first = sheets.FirstOrDefault();
        var slots = BuildSlot.Complete(first?.Slots);
        var layout = BuildLayout.Find(first?.Layout);
        var mainSpots = layout?.MainSlots.Select(s => s.Position).ToArray() ?? [0, 1, 2, 3, 4, 5, 6, 7];

        var mainMods = mainSpots
            .Where(p => p >= 0 && p < slots.Length && !string.IsNullOrWhiteSpace(slots[p].Name))
            .Select(p => slots[p].Name.Trim())
            .ToArray();
        string? aura = !string.IsNullOrWhiteSpace(slots[8].Name) ? slots[8].Name.Trim() : null;
        string? exilus = !string.IsNullOrWhiteSpace(slots[9].Name) ? slots[9].Name.Trim() : null;
        var arcanes = new[] { slots[10].Name, slots[11].Name }
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Select(n => n.Trim())
            .ToArray();

        return (aura, exilus, mainMods, arcanes, Math.Max(1, sheets.Count));
    }

    private static PlazaLocalState? _cachedState;
    private static DateTime _cachedWriteUtc;
    private static long _cachedLength = -1;

    public static PlazaLocalState LoadState()
    {
        lock (StateLock)
        {
            try
            {
                var info = new FileInfo(StatePath);
                if (info.Exists)
                {
                    if (_cachedState == null || _cachedWriteUtc != info.LastWriteTimeUtc || _cachedLength != info.Length)
                    {
                        var loaded = JsonSerializer.Deserialize<PlazaLocalState>(File.ReadAllText(StatePath), JsonOptions);
                        if (loaded != null)
                        {
                            loaded.PublishedIdByLocalBuildId ??= new(StringComparer.OrdinalIgnoreCase);
                            loaded.SavedPlazaIds ??= [];
                            loaded.ReportedPlazaIds ??= [];
                            loaded.CachedCloudBuilds ??= [];
                            _cachedState = loaded;
                            _cachedWriteUtc = info.LastWriteTimeUtc;
                            _cachedLength = info.Length;
                        }
                    }
                    if (_cachedState != null) return _cachedState;
                }
                else
                {
                    _cachedState = null;
                    _cachedWriteUtc = default;
                    _cachedLength = -1;
                }
            }
            catch { }
            return new PlazaLocalState();
        }
    }

    public static void SaveState(PlazaLocalState state)
    {
        lock (StateLock)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(StatePath)!);
                File.WriteAllText(StatePath, JsonSerializer.Serialize(state, JsonOptions));
                var info = new FileInfo(StatePath);
                _cachedState = state;
                _cachedWriteUtc = info.Exists ? info.LastWriteTimeUtc : default;
                _cachedLength = info.Exists ? info.Length : -1;
            }
            catch { }
        }
    }

    public static string? GetPublishedPlazaId(Guid localBuildId)
    {
        var state = LoadState();
        return state.PublishedIdByLocalBuildId.TryGetValue(localBuildId.ToString("N"), out var id) && !string.IsNullOrWhiteSpace(id)
            ? id
            : null;
    }

    public static IReadOnlyList<PlazaBuildEntry> GetAllMerged()
    {
        var state = LoadState();
        return MergeBuilds(state.CachedCloudBuilds, BuiltInFeatured, state.ReportedPlazaIds, state.PublishedIdByLocalBuildId.Values);
    }

    public static IReadOnlyList<PlazaBuildEntry> MergeBuilds(
        IEnumerable<PlazaBuildEntry> cloudBuilds,
        IEnumerable<PlazaBuildEntry> builtInBuilds,
        IEnumerable<string>? reportedIds = null,
        IEnumerable<string>? myKnownIds = null)
    {
        var blocked = new HashSet<string>(reportedIds ?? [], StringComparer.OrdinalIgnoreCase);
        var mineSet = new HashSet<string>(myKnownIds ?? [], StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<PlazaBuildEntry>();

        foreach (var raw in cloudBuilds.Concat(builtInBuilds))
        {
            if (string.IsNullOrWhiteSpace(raw.Id) || string.IsNullOrWhiteSpace(raw.Title)) continue;
            if (blocked.Contains(raw.Id)) continue;
            if (!seen.Add(raw.Id)) continue;
            var entry = mineSet.Contains(raw.Id) && !raw.IsMine ? raw with { IsMine = true } : raw;
            result.Add(entry);
        }
        return result;
    }

    public static IReadOnlyList<PlazaBuildEntry> Query(IEnumerable<PlazaBuildEntry> source, PlazaQueryOptions options, DateTimeOffset? now = null)
    {
        var filtered = source.AsEnumerable();

        if (!string.IsNullOrWhiteSpace(options.ScopeFilter) && options.ScopeFilter != "all")
        {
            filtered = options.ScopeFilter switch
            {
                "featured" => filtered.Where(b => b.IsFeatured),
                "multi" => filtered.Where(b => b.IsMultiSheet),
                "mine" => filtered.Where(b => b.IsMine),
                _ => filtered
            };
        }

        if (!string.IsNullOrWhiteSpace(options.CategoryFilter) && options.CategoryFilter != "全部")
        {
            filtered = options.CategoryFilter switch
            {
                "精选" => filtered.Where(b => b.IsFeatured),
                "我的投稿" => filtered.Where(b => b.IsMine),
                "空战与载具" => filtered.Where(b => string.Equals(b.Category, "空战与载具", StringComparison.Ordinal) ||
                                                   string.Equals(b.Category, "其他", StringComparison.Ordinal)),
                _ => filtered.Where(b => string.Equals(b.Category, options.CategoryFilter, StringComparison.Ordinal))
            };
        }

        if (!string.IsNullOrWhiteSpace(options.RivenFilter) && options.RivenFilter != "all")
        {
            filtered = options.RivenFilter switch
            {
                "no_riven" => filtered.Where(b => !b.HasRiven),
                "with_riven" => filtered.Where(b => b.HasRiven),
                _ => filtered
            };
        }

        if (!string.IsNullOrWhiteSpace(options.TagFilter))
        {
            string tag = options.TagFilter.Trim();
            filtered = filtered.Where(b =>
                b.Tags.Contains(tag, StringComparer.Ordinal) ||
                string.Equals(b.Stage, tag, StringComparison.Ordinal));
        }

        if (!string.IsNullOrWhiteSpace(options.SearchText))
        {
            string q = options.SearchText.Trim();
            filtered = filtered.Where(b =>
                b.Title.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                b.EquipmentEn.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                b.EquipmentZh.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                b.AuthorName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                b.Summary.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                b.Tags.Any(t => t.Contains(q, StringComparison.OrdinalIgnoreCase)) ||
                b.MainMods.Any(m => m.Contains(q, StringComparison.OrdinalIgnoreCase)) ||
                b.Arcanes.Any(a => a.Contains(q, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrWhiteSpace(b.AuraOrStance) && b.AuraOrStance.Contains(q, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrWhiteSpace(b.Exilus) && b.Exilus.Contains(q, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrWhiteSpace(b.Riven) && b.Riven.Contains(q, StringComparison.OrdinalIgnoreCase)) ||
                (b.Sheets?.Any(s =>
                    (!string.IsNullOrWhiteSpace(s.Title) && s.Title.Contains(q, StringComparison.OrdinalIgnoreCase)) ||
                    (!string.IsNullOrWhiteSpace(s.Role) && s.Role.Contains(q, StringComparison.OrdinalIgnoreCase)) ||
                    (!string.IsNullOrWhiteSpace(s.Helminth) && s.Helminth.Contains(q, StringComparison.OrdinalIgnoreCase)) ||
                    (!string.IsNullOrWhiteSpace(s.IncarnonTree) && s.IncarnonTree.Contains(q, StringComparison.OrdinalIgnoreCase)) ||
                    (!string.IsNullOrWhiteSpace(s.Riven) && s.Riven.Contains(q, StringComparison.OrdinalIgnoreCase)) ||
                    (s.ArchonShards?.Any(sh => sh.Contains(q, StringComparison.OrdinalIgnoreCase)) == true) ||
                    (s.Slots?.Any(slot => !string.IsNullOrWhiteSpace(slot.Name) && slot.Name.Contains(q, StringComparison.OrdinalIgnoreCase)) == true)) == true));
        }

        var utcNow = now ?? DateTimeOffset.UtcNow;
        return options.SortBy switch
        {
            "saves" => filtered
                .OrderByDescending(b => b.SaveCount)
                .ThenByDescending(b => b.IsFeatured)
                .ThenByDescending(b => b.UpdatedAt)
                .ToList(),
            "latest" => filtered
                .OrderByDescending(b => b.UpdatedAt)
                .ThenByDescending(b => b.SaveCount)
                .ToList(),
            _ => filtered
                .OrderByDescending(b => ComputeHotScore(b, utcNow))
                .ThenByDescending(b => b.UpdatedAt)
                .ToList()
        };
    }

    public static double ComputeHotScore(PlazaBuildEntry entry, DateTimeOffset utcNow)
    {
        double ageDays = Math.Max(0, (utcNow - entry.UpdatedAt).TotalDays);
        double decayedSaves = (entry.SaveCount + 1) / Math.Pow(ageDays + 3.0, 0.75);
        double featuredBoost = entry.IsFeatured ? 1000.0 : 0.0;
        double communityBonus = entry.IsBuiltIn ? 0.0 : 2.0;
        return featuredBoost + communityBonus + decayedSaves * 10.0;
    }

    public static async Task<(bool Connected, string Message)> RefreshFromCloudAsync(bool force = false, CancellationToken ct = default)
    {
        long nowTick = Environment.TickCount64;
        long prevTick = Volatile.Read(ref _lastSyncTick);
        if (!force && prevTick != 0 && nowTick - prevTick < 60_000)
            return (true, LastSyncNote.Length > 0 ? LastSyncNote : "已使用最新广场缓存");

        Volatile.Write(ref _lastSyncTick, nowTick);
        try
        {
            string installId = NemesisShopService.GetOrCreateReporterId(null);
            string url = $"{CloudApiBase}?installId={Uri.EscapeDataString(installId)}";
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.UserAgent.ParseAdd("WfToolbox-BuildPlaza/1.0");
            using var resp = await CloudHttp.SendAsync(req, ct).ConfigureAwait(false);
            if (resp.StatusCode == HttpStatusCode.NotFound)
            {
                SourceLabel = "内置精选（待云端上线）";
                LastSyncNote = "云端配装广场接口尚未部署，当前展示内置精选与本机缓存。";
                return (false, LastSyncNote);
            }
            if (!resp.IsSuccessStatusCode)
            {
                LastSyncNote = $"云端同步暂不可用（HTTP {(int)resp.StatusCode}），已展示缓存与内置精选。";
                return (false, LastSyncNote);
            }

            string json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            var remote = ParseCloudListJson(json);
            var state = LoadState();
            state.CachedCloudBuilds = remote;
            state.LastSyncedUtc = DateTimeOffset.UtcNow;
            SaveState(state);

            SourceLabel = remote.Count > 0 ? $"云端广场 ({remote.Count} 套社区)" : "云端已连 · 精选";
            LastSyncNote = $"已同步配装广场（云端 {remote.Count} 套 + 内置精选 {BuiltInFeatured.Count} 套）";
            return (true, LastSyncNote);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or IOException)
        {
            LastSyncNote = "当前离线或云端暂不可达，已展示内置精选与本地缓存。";
            return (false, LastSyncNote);
        }
    }

    public static List<PlazaBuildEntry> ParseCloudListJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try
        {
            using var doc = JsonDocument.Parse(json);
            JsonElement arr;
            if (doc.RootElement.ValueKind == JsonValueKind.Array)
                arr = doc.RootElement;
            else if (doc.RootElement.TryGetProperty("builds", out var prop) && prop.ValueKind == JsonValueKind.Array)
                arr = prop;
            else
                return [];

            var list = new List<PlazaBuildEntry>();
            foreach (var el in arr.EnumerateArray())
            {
                var entry = JsonSerializer.Deserialize<PlazaBuildEntry>(el.GetRawText(), JsonOptions);
                if (entry == null || string.IsNullOrWhiteSpace(entry.Id) || string.IsNullOrWhiteSpace(entry.Title)) continue;
                list.Add(entry with { IsBuiltIn = false });
            }
            return list;
        }
        catch
        {
            return [];
        }
    }

    public static async Task<(bool Ok, string Message, PlazaBuildEntry? Entry)> PublishAsync(
        PlazaPublishRequest request, CancellationToken ct = default)
    {
        var check = ValidateForPublish(request.Title, request.Category, request.Tags, request.Summary, request.AuthorName, request.SourceBuild);
        if (!check.IsValid)
            return (false, check.Error, null);

        var sheets = request.SourceBuild.Sheets.ToArray();
        var (aura, exilus, mainMods, arcanes, sheetCount) = ExtractPreview(request.SourceBuild);
        string patchTag = CurrentPatchTag();
        string installId = NemesisShopService.GetOrCreateReporterId(null);
        string primaryRiven = request.SourceBuild.FirstNonEmptyRiven;

        var payload = new
        {
            id = string.IsNullOrWhiteSpace(request.ExistingPlazaId) ? null : request.ExistingPlazaId,
            installId,
            title = check.NormalizedTitle,
            equipmentEn = request.EquipmentEn.Trim(),
            equipmentZh = request.EquipmentZh.Trim(),
            category = request.Category.Trim(),
            tags = check.NormalizedTags,
            summary = check.NormalizedSummary,
            authorName = check.NormalizedAuthor,
            sheets,
            auraOrStance = aura,
            exilus,
            mainMods,
            arcanes,
            riven = primaryRiven,
            sheetCount,
            patchTag
        };

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, CloudApiBase)
            {
                Content = new StringContent(JsonSerializer.Serialize(payload, JsonOptions), Encoding.UTF8, "application/json")
            };
            req.Headers.UserAgent.ParseAdd("WfToolbox-BuildPlaza/1.0");
            using var resp = await CloudHttp.SendAsync(req, ct).ConfigureAwait(false);
            string body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

            if (resp.StatusCode == HttpStatusCode.NotFound)
            {
                return (false, "云端配装广场接口（/builds）尚未部署到 Worker，待部署 D1 与接口后即可一键上线。", null);
            }
            if (!resp.IsSuccessStatusCode)
            {
                string serverErr = TryExtractErrorMessage(body);
                return (false, string.IsNullOrWhiteSpace(serverErr) ? $"投稿失败（HTTP {(int)resp.StatusCode}）。" : $"投稿被拒绝：{serverErr}", null);
            }

            string returnedId = TryExtractString(body, "id") ?? request.ExistingPlazaId ?? Guid.NewGuid().ToString("N")[..12];
            var now = DateTimeOffset.UtcNow;
            var state = LoadState();
            var previous = state.CachedCloudBuilds.FirstOrDefault(b => string.Equals(b.Id, returnedId, StringComparison.OrdinalIgnoreCase));
            var entry = new PlazaBuildEntry
            {
                Id = returnedId,
                EquipmentEn = request.EquipmentEn.Trim(),
                EquipmentZh = request.EquipmentZh.Trim(),
                Title = check.NormalizedTitle,
                Category = request.Category.Trim(),
                Stage = "社区分享",
                Tags = check.NormalizedTags,
                IsFeatured = previous?.IsFeatured ?? false,
                Summary = check.NormalizedSummary,
                AuthorName = check.NormalizedAuthor,
                Sheets = sheets,
                AuraOrStance = aura,
                Exilus = exilus,
                MainMods = mainMods,
                Arcanes = arcanes,
                Riven = primaryRiven,
                SheetCount = sheetCount,
                SaveCount = previous?.SaveCount ?? 0,
                PatchTag = patchTag,
                CreatedAt = previous?.CreatedAt ?? now,
                UpdatedAt = now,
                IsMine = true,
                IsBuiltIn = false
            };

            state.LastAuthorName = check.NormalizedAuthor == "匿名天诺" ? "" : check.NormalizedAuthor;
            state.PublishedIdByLocalBuildId[request.LocalBuildId.ToString("N")] = returnedId;
            state.CachedCloudBuilds.RemoveAll(b => string.Equals(b.Id, returnedId, StringComparison.OrdinalIgnoreCase));
            state.CachedCloudBuilds.Insert(0, entry);
            SaveState(state);

            return (true, string.IsNullOrWhiteSpace(request.ExistingPlazaId)
                ? $"已成功发布「{entry.Title}」到配装广场！"
                : $"已更新线上投稿「{entry.Title}」！", entry);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            return (false, $"网络异常，未能连接到配装广场：{ex.Message}", null);
        }
    }

    public static async Task<(bool Ok, string Message)> DeletePublishedAsync(string plazaId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(plazaId)) return (false, "无效的投稿编号。");
        string installId = NemesisShopService.GetOrCreateReporterId(null);
        try
        {
            string url = $"{CloudApiBase}/{Uri.EscapeDataString(plazaId)}?installId={Uri.EscapeDataString(installId)}";
            using var req = new HttpRequestMessage(HttpMethod.Delete, url);
            req.Headers.UserAgent.ParseAdd("WfToolbox-BuildPlaza/1.0");
            using var resp = await CloudHttp.SendAsync(req, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode && resp.StatusCode != HttpStatusCode.NotFound)
            {
                string body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                return (false, TryExtractErrorMessage(body) is { Length: > 0 } err ? err : $"撤回失败（HTTP {(int)resp.StatusCode}）。");
            }

            var state = LoadState();
            state.CachedCloudBuilds.RemoveAll(b => string.Equals(b.Id, plazaId, StringComparison.OrdinalIgnoreCase));
            foreach (var key in state.PublishedIdByLocalBuildId.Where(kv => string.Equals(kv.Value, plazaId, StringComparison.OrdinalIgnoreCase)).Select(kv => kv.Key).ToList())
                state.PublishedIdByLocalBuildId.Remove(key);
            SaveState(state);
            return (true, "已从配装广场撤回该投稿。");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            return (false, $"撤回失败，网络不可达：{ex.Message}");
        }
    }

    public static async Task RecordSaveAsync(PlazaBuildEntry entry, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(entry.Id)) return;
        bool shouldNotifyCloud = false;
        var state = LoadState();
        if (!state.SavedPlazaIds.Contains(entry.Id, StringComparer.OrdinalIgnoreCase))
        {
            state.SavedPlazaIds.Add(entry.Id);
            int idx = state.CachedCloudBuilds.FindIndex(b => string.Equals(b.Id, entry.Id, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0)
                state.CachedCloudBuilds[idx] = state.CachedCloudBuilds[idx] with { SaveCount = state.CachedCloudBuilds[idx].SaveCount + 1 };
            SaveState(state);
            shouldNotifyCloud = !entry.IsBuiltIn;
        }
        if (!shouldNotifyCloud) return;

        try
        {
            string installId = NemesisShopService.GetOrCreateReporterId(null);
            using var req = new HttpRequestMessage(HttpMethod.Post, $"{CloudApiBase}/{Uri.EscapeDataString(entry.Id)}/save")
            {
                Content = new StringContent(JsonSerializer.Serialize(new { installId }, JsonOptions), Encoding.UTF8, "application/json")
            };
            req.Headers.UserAgent.ParseAdd("WfToolbox-BuildPlaza/1.0");
            using var _ = await CloudHttp.SendAsync(req, ct).ConfigureAwait(false);
        }
        catch { }
    }

    public static async Task<(bool Ok, string Message)> ReportAsync(string plazaId, string reason, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(plazaId)) return (false, "无效的配装编号。");
        var state = LoadState();
        if (!state.ReportedPlazaIds.Contains(plazaId, StringComparer.OrdinalIgnoreCase))
        {
            state.ReportedPlazaIds.Add(plazaId);
            SaveState(state);
        }

        try
        {
            string installId = NemesisShopService.GetOrCreateReporterId(null);
            using var req = new HttpRequestMessage(HttpMethod.Post, $"{CloudApiBase}/{Uri.EscapeDataString(plazaId)}/report")
            {
                Content = new StringContent(JsonSerializer.Serialize(new { installId, reason }, JsonOptions), Encoding.UTF8, "application/json")
            };
            req.Headers.UserAgent.ParseAdd("WfToolbox-BuildPlaza/1.0");
            using var resp = await CloudHttp.SendAsync(req, ct).ConfigureAwait(false);
            if (resp.IsSuccessStatusCode)
                return (true, "已提交反馈并在本机隐藏该配装，达到阈值后将自动转入审核。");
            return (true, "已在本机隐藏该配装。");
        }
        catch
        {
            return (true, "已在本机隐藏该配装。");
        }
    }

    private static string CollapseWhitespace(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        return Regex.Replace(value.Trim(), @"\s+", " ");
    }

    private static string NormalizeMultiline(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        return value.Replace("\r\n", "\n").Trim();
    }

    private static string TryExtractErrorMessage(string body)
    {
        return TryExtractString(body, "error") ?? TryExtractString(body, "message") ?? "";
    }

    private static string? TryExtractString(string body, string propName)
    {
        if (string.IsNullOrWhiteSpace(body)) return null;
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty(propName, out var el) && el.ValueKind == JsonValueKind.String)
                return el.GetString();
        }
        catch { }
        return null;
    }

    private static IReadOnlyList<PlazaBuildEntry> CreateBuiltInEntries()
    {
        var baseDate = new DateTimeOffset(2026, 12, 30, 0, 0, 0, TimeSpan.Zero);
        PlazaBuildEntry Make(
            string id, string en, string zh, string title, string stage, string category,
            string[] tags, string? aura, string[] mainMods, string[] arcanes,
            string summary, string acquisition, string? exilus = null, string? riven = null, int saves = 0)
        {
            var raw = new PlazaBuildEntry
            {
                Id = id,
                EquipmentEn = en,
                EquipmentZh = zh,
                Title = title,
                Stage = stage,
                Category = category,
                Tags = tags,
                IsFeatured = true,
                Summary = summary,
                Acquisition = acquisition,
                AuthorName = "官方精选",
                AuraOrStance = aura,
                Exilus = exilus,
                MainMods = mainMods,
                Arcanes = arcanes,
                Riven = riven,
                SheetCount = 1,
                SaveCount = saves,
                PatchTag = "2026.12",
                CreatedAt = baseDate,
                UpdatedAt = baseDate,
                IsBuiltIn = true
            };
            return raw with { Sheets = raw.ToSavedBuild().Sheets.ToArray() };
        }

        return
        [
            Make("builtin-torid-steel", "Torid", "托里德", "托里德·灵化 · 钢铁病毒暴击流", "钢铁进阶", "主武器",
                ["钢铁之路", "清图速刷", "高波耐力"], null,
                ["镀层 分裂膛室", "关键延迟", "弱点感应", "猎人 战备", "低温弹头 Prime", "致命火力", "卑劣加速", "镀层 步枪才能"],
                ["主要·无情"],
                "无需爆头即可快速充能灵化形态，变形后发射自动锁敌连锁激光，高暴高触瞬间融化钢铁之路大群敌人。",
                "本体蓝图在氏族道场「生物实验室」复制；灵化之源在「钢铁之路 · 双衍无尽回廊」对应轮换周刷取安装。",
                riven: "3正1负：+暴击率 / +暴击伤害 / +多重射击 / -变焦", saves: 96),

            Make("builtin-revenant-steel", "Revenant Prime", "Revenant Prime", "Revenant Prime · 钢铁无敌催眠流", "钢铁进阶", "战甲",
                ["钢铁之路", "高波耐力", "深层科研"], "腐蚀投射",
                ["盲怒", "瞬时坚毅", "暗影 聚精会神", "持久力 Prime", "川流不息 Prime", "翻滚防护", "催眠护盾", "延伸"],
                ["赋能·充沛", "蜕化·升腾"],
                "高强度堆叠 2 技能「催眠皮肤」层数，钢铁之路与深层科研全程免疫伤害与异常，容错率全游戏第一。",
                "通过虚空遗物或玩家交易市场获取 Revenant Prime 整套部件（普通版可通过夜灵平野赏金与《Revenant 的面具》任务获取）。",
                saves: 88),

            Make("builtin-glaive-steel", "Glaive Prime", "战刃 Prime", "战刃 Prime · 重击引爆切割流", "钢铁进阶", "近战",
                ["钢铁之路", "清图速刷", "Boss攻坚"], "星界微光",
                ["牺牲 斩铁", "牺牲 压迫点", "并合 肢解", "一击必杀", "邪恶蓄力", "易爆速返", "嗜血 狂暴", "近战元素师"],
                ["近战·暴露"],
                "驱魔之刃的终极上位形态：空中中键引爆触发必中大范围强制流血切割，无视高额护甲，单刷钢铁与高波中断神兵。",
                "虚空遗物产出（入库期间可通过 Prime 重生瓦奇娅兑换或在交易市场向其他玩家购买）。",
                saves: 74),

            Make("builtin-nataruk-story", "Nataruk", "太始弓", "太始弓 · 新纪之战免费毕业弓", "常规通用", "主武器",
                ["常规通用", "0极化", "钢铁之路"], null,
                ["膛线", "分裂膛室", "致命一击", "弱点感应", "猎人 战备", "低温弹头", "致命火力", "卑劣加速"],
                [],
                "主线白送的真正版本级毕业主武器！自带催化剂与 4 个极性槽、无限弹药、超高暴击与无限穿透，完美蓄力一箭融化钢铁侍僧。",
                "完成主线系列任务《新纪之战》后直接免费发放至仓库（自带武器槽位与预装奥罗金催化剂）。",
                saves: 65),

            Make("builtin-xoris-story", "Xoris", "驱魔之刃", "驱魔之刃 · 剧情丢盘子清场", "萌新开荒", "近战",
                ["萌新开荒", "0极化", "清图速刷"], "星界微光",
                ["压迫点", "易爆速返", "邪恶蓄力", "一击必杀", "斩铁", "肢解", "电击触点", "熔岩冲击"],
                [],
                "萌新口中的「最强丢盘子武器」！长按投掷飞盘并在怪堆半空按中键重击引爆，超大范围强制电击清场，零极化通杀星图与仲裁。",
                "完成支线系列任务《僵局协议》（金星解锁）即可免费获取全套蓝图与部件。",
                saves: 61),

            Make("builtin-broken-war-story", "Broken War", "破碎的战争之剑", "破碎的战争之剑 · 剧情单手剑战神", "萌新开荒", "近战",
                ["常规通用", "0极化", "萌新开荒"], "赤红狂舞",
                ["压迫点", "狂怒", "斩铁", "肢解", "剧毒灾害", "北风", "剑风", "热病打击"],
                [],
                "主线免费赠送的顶级单手剑，自带满容量奥罗金催化剂与极性槽！35% 超高基础暴击率配病毒元素，切记别当材料合掉它！",
                "完成主线系列任务《第二场梦》后通过游戏内收件箱直接免费赠送（含武器槽位 + 预装催化剂）。",
                saves: 52),

            Make("builtin-wukong-starter", "Wukong", "Wukong", "Wukong · 极速云行跑图流", "萌新开荒", "战甲",
                ["萌新开荒", "清图速刷", "0极化"], "钢铁充能",
                ["生命力", "钢铁纤维", "持久力", "简化", "川流不息", "聚精会神", "狂暴化", "百折不挠"],
                [],
                "开荒最丝滑的万金油战甲：1 技能分身自动清怪，2 技能筋斗云高速飞行+穿激光门+瞬间回满血，自带 3 次免死被动，全星图通吃。",
                "加入氏族后，在道场「天诺实验室」直接用现金复制总图与全部部件蓝图，零肝度获取。",
                saves: 58),

            Make("builtin-rhino-starter", "Rhino", "Rhino", "Rhino · 铁皮无敌开荒流", "萌新开荒", "战甲",
                ["萌新开荒", "常规通用", "0极化"], "钢铁充能",
                ["钢铁纤维", "聚精会神", "生命力", "简化", "持久力", "川流不息", "延伸", "灵活装甲"],
                [],
                "公认的萌新最稳过渡神甲！2 技能「钢化皮肤」提供海量超宏防护免疫伤害与异常，3 技能「战吼」高额独立增伤，站撸星图 Boss。",
                "金星刺杀（Fossa 节点）击败豺狼掉落部件蓝图，商城直接用现金购买总图，2 段即可制作。",
                saves: 49),

            Make("builtin-volt-starter", "Volt", "Volt", "Volt · 电盾增伤跑图流", "萌新开荒", "战甲",
                ["萌新开荒", "清图速刷", "Boss攻坚"], "能量虹吸",
                ["生命力", "蓄能重划", "持久力", "简化", "聚精会神", "川流不息", "延伸", "电容"],
                [],
                "3 技能电盾挡正面子弹并提供 +200% 暴伤与电伤加成，2 技能加速跑图，4 技能大范围电击清怪，从开荒一直用到打三傻和圣殿。",
                "新手初始三选一；或加入任意氏族后在道场「天诺实验室」直接用现金复制全套蓝图。",
                saves: 46),

            Make("builtin-excalibur-starter", "Excalibur", "Excalibur", "Excalibur · 显赫刀剑开荒流", "萌新开荒", "战甲",
                ["萌新开荒", "0极化"], "钢铁充能",
                ["生命力", "钢铁纤维", "聚精会神", "简化", "持久力", "川流不息", "延伸", "华彩刀剑"],
                [],
                "初始三甲最容易上手的近战战甲。开 4 技能拔出显赫刀剑隔墙挥剑气，配 2 技能致盲控场，装上集团卡「华彩刀剑」伤害直接起飞。",
                "新手初始三选一；或在火星刺杀（War 节点）击败中尉 Lech Kril 刷取部件蓝图。",
                saves: 41),

            Make("builtin-mag-starter", "Mag", "Mag", "Mag · 磁吸护盾爆破流", "萌新开荒", "战甲",
                ["萌新开荒", "清图速刷"], "能量虹吸",
                ["延伸", "简化", "聚精会神", "持久力", "川流不息", "蓄能重划", "生命力", "高压粉碎"],
                [],
                "2 技能磁化罩子把敌人和子弹全部吸进中心引爆，对付高甲重型怪和结合点魅影有奇效；3/4 技能随时回满护盾触发护盾闸保命。",
                "新手初始三选一；或在火卫一刺杀（Iliad 节点）击败中士极速刷取部件蓝图。",
                saves: 38),

            Make("builtin-hek-starter", "Hek", "海克", "海克 · 4段霰弹开荒战神", "萌新开荒", "主武器",
                ["萌新开荒", "0极化"], null,
                ["抵近射击", "地狱弹膛", "散射正义", "烈焰风暴", "急冻控场", "传染蔓延", "过载弹匣", "霰弹弹幕"],
                [],
                "萌新前期最强的平民霰弹枪！基础伤害扎实，装上钢铁防线集团卡「散射正义」（+200% 多重射击 + 正义回血爆发）一路一枪一个。",
                "段位达到 4 级后，直接在飞船商店花费 25,000 现金购买蓝图制造；「散射正义」可在钢铁防线集团兑换或市场十几白金购得。",
                saves: 44)
        ];
    }
}

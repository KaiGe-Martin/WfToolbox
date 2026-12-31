using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using WfToolbox.App.Models;

namespace WfToolbox.App.Services;

public sealed record RecommendedBuildTemplate(
    string EquipmentEn,
    string Title,
    string Stage,
    string Category,
    string Tag,
    string? AuraOrStance,
    string[] MainMods,
    string[] Arcanes,
    string Reason,
    string Acquisition,
    string? Exilus = null,
    string? Author = null,
    string? PatchVersion = null,
    string? Riven = null)
{
    public SavedBuild ToSavedBuild()
    {
        var layoutKind = Category switch
        {
            "战甲" => BuildLayoutKind.Warframe,
            "近战" or "近战武器" => BuildLayoutKind.Melee,
            "同伴" or "守护" => BuildLayoutKind.Companion,
            "殁世机甲" => BuildLayoutKind.Necramech,
            "空战" or "Archwing" => BuildLayoutKind.Archwing,
            _ => BuildLayoutKind.Weapon
        };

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
            int pos = arcaneSpots[i];
            slots[pos] = slots[pos] with { Name = arcName, Review = false };
        }

        var notes = new List<string>();
        if (!string.IsNullOrWhiteSpace(Reason)) notes.Add($"推荐理由：{Reason}");
        if (!string.IsNullOrWhiteSpace(Acquisition)) notes.Add($"获取方式：{Acquisition}");
        if (!string.IsNullOrWhiteSpace(Author)) notes.Add($"配装来源：{Author}");
        if (!string.IsNullOrWhiteSpace(PatchVersion)) notes.Add($"适用版本：{PatchVersion}");

        string normalizedRiven = BuildRivenSpec.NormalizeForStorage(Riven);
        return new SavedBuild(Guid.NewGuid(), DateTimeOffset.Now, Title, string.Join("\n", notes), normalizedRiven)
        {
            Layout = layoutKind,
            Slots = slots,
            HasReadCardDetails = true,
            NeedsLayout = false
        };
    }
}

public sealed record RecommendedBuildsFeed(
    [property: JsonPropertyName("version")] string Version,
    [property: JsonPropertyName("updatedAt")] string UpdatedAt,
    [property: JsonPropertyName("builds")] RecommendedBuildTemplate[] Builds);

/// <summary>
/// 精选萌新开荒、主线剧情神兵、钢铁进阶与社区热门配装模板库。
/// 默认内置离线兜底库，并支持从 GitHub / CNB 静态 JSON 零成本热更新。
/// </summary>
public static class RecommendedBuildCatalog
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8), MaxResponseContentBufferSize = 512 * 1024 };
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };
    private static readonly string CacheFile = Path.Combine(AppPaths.ConfigDir, "recommended-builds-cache.json");
    private static readonly string CnbRepo = typeof(RecommendedBuildCatalog).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "CnbRepository")?.Value ?? "";

    private static IReadOnlyList<RecommendedBuildTemplate>? _active;
    public static string SourceLabel { get; private set; } = "内置精选";
    public static string LastUpdatedText { get; private set; } = "";

    public static IReadOnlyList<RecommendedBuildTemplate> BuiltIn { get; } =
    [
        // ==================== 1. 萌新开荒（零氪/低极化/无需 Prime 卡） ====================
        new(
            "Excalibur",
            "圣剑 (Excalibur) · 显赫刀剑开荒流",
            "萌新开荒",
            "战甲",
            "初始三甲 · 0 极化通星图",
            "钢铁充能",
            ["生命力", "钢铁纤维", "聚精会神", "简化", "持久力", "川流不息", "延伸", "华彩刀剑"],
            [],
            "初始三甲最容易上手的近战战甲。开 4 技能拔出显赫刀剑隔墙挥剑气，配 2 技能致盲控场，全套普通银/金卡即可砍穿全星图。后期有了集团卡「华彩刀剑」伤害直接起飞。",
            "新手初始三选一；或在火星刺杀（War 节点）击败中尉 Lech Kril 刷取部件蓝图。"),

        new(
            "Volt",
            "伏特 (Volt) · 电盾增伤跑图流",
            "萌新开荒",
            "战甲",
            "初始三甲 · 全能速刷",
            "能量虹吸",
            ["生命力", "蓄能重划", "持久力", "简化", "聚精会神", "川流不息", "延伸", "电容"],
            [],
            "3 技能电盾可完全挡住正面子弹并提供 +200% 暴击伤害与电伤加成，2 技能加速跑图，4 技能大范围电击清怪，从开荒一直用到后期打三傻、圣殿和捕获速刷。",
            "新手初始三选一；或加入任意氏族后在道场「天诺实验室」直接用现金复制全套蓝图。"),

        new(
            "Mag",
            "磁力 (Mag) · 磁吸护盾爆破流",
            "萌新开荒",
            "战甲",
            "初始三甲 · 破甲控场",
            "能量虹吸",
            ["延伸", "简化", "聚精会神", "持久力", "川流不息", "蓄能重划", "生命力", "磁场粉碎"],
            [],
            "2 技能磁化罩子能把敌人和子弹全部吸进中心引爆，对付高甲重型怪和星图结合点魅影有奇效；3/4 技能随时瞬间回满护盾并触发护盾闸保命，操作上限极高。",
            "新手初始三选一；或在火卫一刺杀（Iliad 节点）击败中士极速刷取部件蓝图。"),

        new(
            "Rhino",
            "狂野犀牛 (Rhino) · 铁皮无敌开荒流",
            "萌新开荒",
            "战甲",
            "萌新第一套必做甲",
            "钢铁充能",
            ["钢铁纤维", "聚精会神", "生命力", "简化", "持久力", "川流不息", "延伸", "装甲敏捷"],
            [],
            "公认的萌新最稳过渡神甲！2 技能「钢化皮肤」提供海量超宏防护，免疫一切伤害、击倒与异常状态；3 技能「战吼」给全队和自己提供高额独立增伤，轻松站撸星图 Boss 与指数之场。",
            "金星刺杀（Fossa 节点）击败豺狼掉落部件蓝图，商城直接用现金购买总图，2 段即可制作。"),

        new(
            "Wukong",
            "齐天大圣 (Wukong) · 极速云行跑图流",
            "萌新开荒",
            "战甲",
            "道场神甲 · 三条命被动",
            "钢铁充能",
            ["生命力", "钢铁纤维", "持久力", "简化", "川流不息", "聚精会神", "狂暴化", "百折不挠"],
            [],
            "开荒体验最丝滑的万金油战甲：1 技能召唤分身拿枪帮你自动清怪，2 技能筋斗云高速飞行+穿激光门+瞬间回满血，自带 3 次免死被动，间谍/捕获/救援/歼灭全星图通吃。",
            "加入氏族后，在道场「天诺实验室」直接用现金复制总图与全部部件蓝图，零肝度获取。"),

        new(
            "Hek",
            "海克 (Hek) · 4 段霰弹开荒战神",
            "萌新开荒",
            "主武器",
            "4 段即可打造 · 一枪秒怪",
            null,
            ["抵近射击", "地狱弹膛", "分散正义", "烈焰风暴", "急冻控场", "传染蔓延", "过载弹匣", "霰弹弹幕"],
            [],
            "萌新前期最强的平民霰弹枪！基础伤害扎实，装上钢铁防线集团卡「分散正义」（+200% 多重射击 + 正义回血爆发）后，普通星图一路一枪一个小朋友。",
            "段位达到 4 级后，直接在飞船商店花费 25,000 现金购买蓝图制造；「分散正义」可在钢铁防线集团兑换或市场十几白金购得。"),

        // ==================== 2. 主线剧情免费神兵（自带土豆与槽位，砍穿星图） ====================
        new(
            "Broken War",
            "破碎的战争之刃 · 剧情单手剑战神",
            "剧情神兵",
            "近战",
            "《第二场梦》免费送 · 自带催化剂",
            "赤红狂舞",
            ["压迫点", "狂怒", "斩铁", "肢解", "恶毒猛击", "北风", "剑风", "热病打击"],
            [],
            "主线免费赠送的顶级单手剑，自带满容量奥罗金催化剂与极性槽！35% 超高基础暴击率搭配病毒元素（冰+毒），纯普通银卡就能一路轻松砍穿普通全星图，切记千万别当材料合掉它！",
            "完成主线系列任务《第二场梦》后通过游戏内收件箱直接免费赠送（含武器槽位 + 预装奥罗金催化剂）。"),

        new(
            "Xoris",
            "驱魔之刃 (Xoris) · 剧情丢盘子核弹神兵",
            "剧情神兵",
            "近战",
            "《僵局协议》免费送 · 一盘清一屋",
            "星界微光",
            ["压迫点", "易爆快速返回", "腐败打击", "一击必杀", "斩铁", "肢解", "电击触点", "熔岩冲击"],
            [],
            "萌新口中的「最强丢盘子武器」！长按近战投掷飞盘，飞到怪堆半空中按下「重击键（默认鼠标中键）」原地引爆，超大范围强制电击清场！零极化就能秒杀普通星图与仲裁怪群，后期插赋能甚至能打钢铁。",
            "完成支线系列任务《僵局协议》（金星解锁）即可免费获取全套蓝图与部件。"),

        new(
            "Nataruk",
            "太始弓 (Nataruk) · 新纪之战免费毕业弓",
            "剧情神兵",
            "主武器",
            "《新纪之战》免费送 · 直通钢铁",
            null,
            ["膛线", "分裂膛室", "致命一击", "弱点感应", "猎人切骨", "低温弹头", "恶性力场", "卑劣加速"],
            [],
            "主线白送的真正版本级毕业主武器！自带催化剂与 4 个极性槽、无限弹药、超高暴击与无限穿透，蓄力到黄色高亮区松手触发「完美蓄力」一箭融化重甲与钢铁之路侍僧。",
            "完成主线系列任务《新纪之战》后直接免费发放至仓库（自带武器槽位与预装奥罗金催化剂）。"),

        // ==================== 3. 钢铁进阶热门配装 ====================
        new(
            "Revenant Prime",
            "Revenant Prime · 钢铁无敌催眠流",
            "钢铁进阶",
            "战甲",
            "钢铁挂机首选 · 零死亡",
            "腐蚀投射",
            ["盲怒", "瞬时坚毅", "暗影 聚精会神", "持久力 Prime", "川流不息 Prime", "翻滚防护", "催眠护盾", "延伸"],
            ["赋能·充沛", "熔火增幅"],
            "高强度堆叠 2 技能「催眠皮肤」层数，钢铁之路与深层科研全程免疫伤害与异常，容错率全游戏第一。",
            "通过虚空遗物或玩家交易市场获取 Revenant Prime 整套部件（普通版可通过夜灵平野赏金与《Revenant 的面具》任务获取）。"),

        new(
            "Torid",
            "托里德 灵化 · 钢铁病毒暴击流",
            "钢铁进阶",
            "主武器",
            "版本 T0 · 激光链清图",
            null,
            ["镀层膛室", "致命延迟", "弱点感应", "猎人切骨", "低温弹头 Prime", "恶性力场", "卑劣加速", "镀层能力"],
            ["主要·无情"],
            "无需爆头即可快速充能灵化形态，变形后发射自动锁敌连锁激光，高暴高触瞬间融化钢铁之路大群敌人。",
            "本体蓝图在氏族道场「生物实验室」复制；灵化之源在「钢铁之路 · 双衍无尽回廊」对应轮换周刷取安装。"),

        new(
            "Glaive Prime",
            "战刃 Prime · 重击引爆切割流",
            "钢铁进阶",
            "近战",
            "全能核弹 · 强制高额切割",
            "星界微光",
            ["牺牲 斩铁", "牺牲 压迫点", "并合 肢解", "一击必杀", "腐败打击", "易爆快速返回", "狂战士之怒", "近战元素师"],
            ["近战·暴露"],
            "驱魔之刃的终极上位形态：空中中键引爆触发必中大范围强制流血切割，无视高额护甲，单刷钢铁与高波中断神兵。",
            "虚空遗物产出（入库期间可通过 Prime 重生瓦奇娅兑换或在交易市场向其他玩家购买）。")
    ];

    public static IReadOnlyList<RecommendedBuildTemplate> All
    {
        get
        {
            if (_active != null) return _active;
            TryLoadCache();
            return _active ?? BuiltIn;
        }
    }

    private static IEnumerable<string> FeedUrls()
    {
        if (CnbRepo.Length > 0)
            yield return $"https://cnb.cool/{CnbRepo}/-/git/raw/main/recommended-builds.json";
        yield return "https://kaige-martin.github.io/WfToolbox/recommended-builds.json";
        yield return "https://raw.githubusercontent.com/KaiGe-Martin/WfToolbox/main/docs/recommended-builds.json";
    }

    private static void TryLoadCache()
    {
        try
        {
            if (!File.Exists(CacheFile)) return;
            var feed = JsonSerializer.Deserialize<RecommendedBuildsFeed>(File.ReadAllText(CacheFile), JsonOptions);
            if (feed?.Builds is { Length: > 0 })
            {
                _active = MergeWithBuiltIn(feed.Builds);
                SourceLabel = string.IsNullOrWhiteSpace(feed.Version) ? "云端缓存" : $"云端 {feed.Version}";
                LastUpdatedText = feed.UpdatedAt ?? "";
            }
        }
        catch { }
    }

    public static async Task<(bool Updated, string Message)> RefreshFromCloudAsync(CancellationToken ct = default)
    {
        foreach (var url in FeedUrls())
        {
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(5));
                string json = await Http.GetStringAsync(url, timeout.Token).ConfigureAwait(false);
                var feed = JsonSerializer.Deserialize<RecommendedBuildsFeed>(json, JsonOptions);
                if (feed?.Builds is not { Length: > 0 }) continue;

                _active = MergeWithBuiltIn(feed.Builds);
                SourceLabel = string.IsNullOrWhiteSpace(feed.Version) ? "云端同步" : $"云端 {feed.Version}";
                LastUpdatedText = feed.UpdatedAt ?? "";
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(CacheFile)!);
                    File.WriteAllText(CacheFile, json);
                }
                catch { }
                return (true, $"已同步推荐配装（共 {_active.Count} 套）");
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or IOException) { }
        }
        return (false, "当前使用内置精选库（云端清单暂未发布或网络不可达）");
    }

    private static IReadOnlyList<RecommendedBuildTemplate> MergeWithBuiltIn(RecommendedBuildTemplate[] remote)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<RecommendedBuildTemplate>();
        foreach (var item in remote.Concat(BuiltIn))
        {
            if (string.IsNullOrWhiteSpace(item.Title) || item.MainMods == null) continue;
            if (seen.Add(item.Title.Trim()))
                list.Add(item);
        }
        return list;
    }
}

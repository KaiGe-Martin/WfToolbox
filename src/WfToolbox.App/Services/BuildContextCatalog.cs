using System.Text.RegularExpressions;

namespace WfToolbox.App.Services;

/// <summary>
/// 战甲与武器方案 B 附加配置（Helminth 移植技能、执刑官源力石、灵化进化）的统一官方词典与双向解析器。
/// 保证「从游戏同步 -> 本地配装选择器编辑 -> 配装广场投稿与详情展示 -> 收藏回本地」全链路格式 100% 互通。
/// </summary>
public sealed record HelminthAbilityOption(string NameZh, string SourceLabel, string GameClass, string Aliases = "")
{
    public string DisplayLabel => $"{NameZh}（{SourceLabel}）";
}

public sealed record ArchonShardColorDef(string ShortName, string FullName, string HexColor, string[] Stats);

public sealed record ArchonShardEntry(string Color, bool IsTauforged, string Stat)
{
    public string FormatCanonical()
    {
        string shortColor = BuildContextCatalog.FindShardColor(Color)?.ShortName ?? Color;
        string prefix = IsTauforged ? $"陶{shortColor}" : shortColor;
        return string.IsNullOrWhiteSpace(Stat) ? prefix : $"{prefix}·{Stat}";
    }
}

public static partial class BuildContextCatalog
{
    public const int MaxArchonShards = 5;

    /// <summary>
    /// 全量 76 条国际服官方简体中文 Helminth 移植技能（63 战甲移植 + 13 原生专属），
    /// 对照 DE PublicExport ExportWarframes_zh.json 与 ExportAbilities.json 精确校对，高频热门置顶并附社区昵称检索词。
    /// </summary>
    public static readonly HelminthAbilityOption[] HelminthOptions =
    [
        // 高频泛用热门置顶
        new("消化滋养", "Grendel", "DevourerConsumeAbility", "消化 滋养 肥宅 胖子 大嘴 nourish grendel"),
        new("战吼", "Rhino", "RhinoRoarAbility", "牛吼 犀牛 roar rhino"),
        new("黯然失色", "Mirage", "LightAbility", "小丑 日蚀 eclipse mirage harlequin"),
        new("热能抽离", "Gauss", "RunnerTransferAbility", "拍手 高斯 thermal sunder gauss"),
        new("暴怒突进", "Kullervo", "PaxTeleportAbility", "刀哥 斩男刀 盛怒突进 wrathful advance kullervo"),
        new("掠夺", "Hildryn", "IronFrameStripAbility", "盾妈 女汉子 劫掠 pillage hildryn"),
        new("惨淡", "Sevagoth", "WraithGloomAbility", "阴暗 幽影 鬼甲 gloom sevagoth"),
        new("真理密语", "Xaku", "BrokenRotAbility", "虚空 白骨 低语 xata whisper xaku"),
        new("裂口涌流", "Wisp", "WispHarnessAbility", "花妈 花甲 鬼火 breach surge wisp"),
        new("静音", "Banshee", "SilenceAbility", "静默 音叉 silence banshee"),
        new("惊骇", "Nekros", "TerrorTotemAbility", "死灵 摸尸 惊惧 terrify nekros"),
        new("后勤支援", "Protea", "OdaliskDispensaryAbility", "补给器 补给 茶妹 时间甲 dispensary protea"),
        new("束缚陷阱", "Khora", "KhoraTwirlAbility", "猫甲 捆绑 鞭子 ensnare khora"),
        new("幼体", "Nidus", "InfestTendrilsAbility", "蛆甲 幼虫 聚怪 larva nidus"),
        new("战术箭袋", "Ivara", "RangerQuiverAbility", "箭袋 弓妹 蘑菇头 隐身弓 quiver ivara"),
        new("豪勇之击", "Styanax", "HopliteBashAbility", "斯巴达 盾击 破甲 tharros strike styanax"),
        new("火焰冲击", "Ember", "FireBlastAbility", "火鸡 拍地 剥甲 fire blast ember"),
        new("座天使之眼", "Jade", "ChoirEyesAbility", "天使 玉甲 剥甲 ophanim eyes jade"),
        new("暴风雨弹幕", "Hydroid", "CannonBarrageAbility", "水男 船长 腐蚀雨 tempest barrage hydroid"),
        new("闪避", "Cyte-09", "FrumentariusCloakAbility", "狙击 09 隐身 evade cyte09 cyte-09"),
        new("洞察力", "Helminth", "HelminthHackAbility", "破译 自动解锁 骇入 间谍 perspicacity helminth"),
        new("充沛军需", "Helminth", "HelminthEfficiencyAbility", "充能弹药 弹药效率 energized munitions helminth"),
        new("恶疾脉冲", "Helminth", "HelminthMaxStatusAbility", "病态脉冲 异常翻倍 sickening pulse helminth"),
        new("黄金本能", "Helminth", "HelminthTreasureAbility", "寻宝 找雕像 找奖章 golden instinct helminth"),

        // 其余全部战甲移植技能
        new("手里剑", "Ash", "GlaiveAbility", "阿什 忍者 剥甲 shuriken ash"),
        new("石化凝视", "Atlas", "BrawlerGazeAbility", "石甲 拳王 掉落 petrify atlas"),
        new("镇静", "Baruuk", "PacifistWaveAbility", "武僧 和尚 催眠 lull baruuk"),
        new("Sentient 之怒", "Caliban", "SentientStompAbility", "卡利班 踩地 sentient wrath caliban"),
        new("元素之护", "Chroma", "DragonLuckAbility", "龙甲 冰龙 火龙 elemental ward chroma"),
        new("碎裂晶爆", "Citrine", "GeodeShardsAbility", "宝石 晶簇 产球 fractured blast citrine"),
        new("命定镰刃", "Dagath", "DagathVolleyAbility", "无头 恶灵镰刀 病毒 wyrd scythes dagath"),
        new("暗之诗句", "Dante", "PagemasterDeathAbility", "书甲 但丁 暗黑诗篇 dark verse dante"),
        new("暂息－怒气", "Equinox", "YinYangTargetAbility", "阴阳 明暗 催眠 易伤 rest rage equinox"),
        new("广域致盲", "Excalibur", "RadialBlindAbility", "圣剑 致盲 radial blind excalibur"),
        new("冰浪", "Frost", "IceSpikeAbility", "冰男 冰波 ice wave frost"),
        new("光谱盛怒", "Gara", "GlassFragmentAbility", "玻璃 产蓝 spectrorage gara"),
        new("鲜血祭坛", "Garuda", "GarudaSiphonAbility", "血妈 回血 blood altar garuda"),
        new("旋爆视界", "Gyre", "GyreSphereAbility", "电妹 线圈 聚怪 coil horizon gyre"),
        new("责难束缚", "Harrow", "PriestCondemnAbility", "主教 回盾 控场 condemn harrow"),
        new("枯沙竭血", "Inaros", "SandmanBlastAbility", "沙甲 扬沙 致盲 desiccation inaros"),
        new("御守", "Koumei", "KoumeiBlockAbility", "命运 骰子 巫女 omamori koumei"),
        new("药瓶冲撞", "Lavos", "AlchemistVialAbility", "炼金 滑行 冰瓶 vial rush lavos"),
        new("放逐", "Limbo", "BanishAbility", "礼帽 裂隙 banish limbo"),
        new("诱饵", "Loki", "DecoyAbility", "洛基 假身 decoy loki"),
        new("吸引", "Mag", "PullAbility", "磁妹 磁力 拉怪 pull mag"),
        new("靶场", "Mesa", "RussianRouletteAbility", "女枪 缴械 shooting gallery mesa"),
        new("风火飞轮", "Nezha", "NezhaTrailAbility", "哪吒 跑酷 免控 fire walker nezha"),
        new("湮灭流星群", "Nova", "NullStarAbility", "诺娃 减伤 null star nova"),
        new("精神控制", "Nyx", "MindControlAbility", "魅惑 控怪 mind control nyx"),
        new("惩击", "Oberon", "SmiteAbility", "奶爸 龙王 辐射增伤 smite oberon"),
        new("共鸣渲染", "Octavia", "BardCharmAbility", "音妈 音乐球 嘲讽 resonator octavia"),
        new("辐射柱体", "Qorvex", "ConcretePillarAbility", "混凝土 核甲 柱子 chyrinka pillar qorvex"),
        new("精华掠夺", "Revenant", "RevenantAfflictionAbility", "夜灵 穿人 秒杀 reave revenant"),
        new("蜕皮", "Saryn", "ShedAbility", "毒妈 加速 解异常 molt saryn"),
        new("烟火", "Temple", "TempleShredAbility", "吉他 火甲 pyrotechnics temple"),
        new("迷尘", "Titania", "FairyDustAbility", "蝶妹 免异常 产蓝 spellbind titania"),
        new("生命之井", "Trinity", "WellOfLifeAbility", "奶妈 回血 免异常 well of life trinity"),
        new("咆哮", "Valkyr", "BerserkerScreamAbility", "猫甲 攻速 护甲 warcry valkyr"),
        new("特斯拉电激", "Vauban", "ZapTrapAbility", "工程 电球 tesla nervos vauban"),
        new("电击", "Volt", "ShockAbility", "电男 电增伤 shock volt"),
        new("莱卡斯之猎", "Voruna", "WerewolfLeapAbility", "狼妹 狼甲 产球 lycath hunt voruna"),
        new("死命顽抗", "Wukong", "MonkeyDeathNewAbility", "猴甲 猴子 护甲 defy wukong"),
        new("水形之刃", "Yareli", "YareliDisksAbility", "滑板 切割环 aquablades yareli"),
        new("空爆", "Zephyr", "TenguBurstAbility", "鸟姐 聚怪 airburst zephyr"),
        new("网缚之拥", "Oraxia", "OraxiaEntangleAbility", "蜘蛛 蛛网 webbed embrace oraxia"),
        new("亮帽菇", "Nokko", "NokkoPowerShroomAbility", "蘑菇 毒菇 brightbonnet nokko"),
        new("恶魔再生", "Uriel", "DemonFrameHealAbility", "恶魔 回血 remedium uriel"),

        // 其余 Helminth 原生专属技能
        new("强化", "Helminth", "HelminthStrengthAbility", "下次强度 empower helminth"),
        new("死亡标记", "Helminth", "HelminthStunAbility", "标记 核爆 marked for death helminth"),
        new("寄生护甲", "Helminth", "HelminthShieldArmorAbility", "护盾转护甲 parasitic armor helminth"),
        new("重塑护盾", "Helminth", "HelminthShieldsAbility", "重建护盾 秒回盾 rebuild shields helminth"),
        new("感染敏捷性", "Helminth", "HelminthSpeedAbility", "跑酷 加速 infested mobility helminth"),
        new("狰狞抵抗", "Helminth", "HelminthProcBlockAbility", "免异常 hideous resistance helminth"),
        new("瞬时苦痛", "Helminth", "HelminthStatusAbility", "引爆异常 切割引爆 expedite suffering helminth"),
        new("贪婪转移", "Helminth", "HelminthEnergyShareAbility", "回蓝 电池 voracious metastasis helminth"),
        new("主人的召唤", "Helminth", "HelminthCompanionAbility", "救宠物 召唤同伴 master summons helminth")
    ];

    public static readonly string[] HelminthSlotOptions =
    [
        "不指定槽位", "替换 1 技能", "替换 2 技能", "替换 3 技能", "替换 4 技能"
    ];

    public static readonly Dictionary<string, string> HelminthAbilityByGameClass = BuildHelminthGameClassMap();

    /// <summary>
    /// 兼容历史旧版/民间简写名称 -> 官方简体中文全称映射。
    /// </summary>
    private static readonly Dictionary<string, string> LegacyHelminthNameToOfficial = new(StringComparer.OrdinalIgnoreCase)
    {
        ["滋养"] = "消化滋养",
        ["消化"] = "消化滋养",
        ["牛吼"] = "战吼",
        ["阴暗"] = "惨淡",
        ["静默"] = "静音",
        ["补给器"] = "后勤支援",
        ["盛怒突进"] = "暴怒突进",
        ["晶簇冲击"] = "碎裂晶爆",
        ["线圈视界"] = "旋爆视界",
        ["恶灵镰刀"] = "命定镰刃",
        ["暗黑诗篇"] = "暗之诗句",
        ["契林卡石柱"] = "辐射柱体",
        ["莱卡斯的狩猎"] = "莱卡斯之猎",
        ["充能弹药"] = "充沛军需",
        ["洞察"] = "洞察力",
        ["箭袋"] = "战术箭袋",
        ["致盲"] = "广域致盲",
        ["冰波"] = "冰浪",
        ["风暴弹幕"] = "暴风雨弹幕",
        ["暂息-怒气"] = "暂息－怒气"
    };

    /// <summary>
    /// 6 色执刑官源力石精简定义：统一使用单字颜色（红/黄/蓝/紫/绿/橙）与精简词条，确保 5 颗轻松一行排下。
    /// </summary>
    public static readonly ArchonShardColorDef[] ArchonShardColors =
    [
        new("红", "赤红", "#E5484D", ["技能强度", "技能持续", "近战暴伤", "主武触发", "副武暴率"]),
        new("黄", "琥珀", "#F5A623", ["施放速度", "跑酷速度", "初始能量", "蓝球效能", "红球效能"]),
        new("蓝", "蔚蓝", "#38BDF8", ["最大能量", "最大生命", "最大护盾", "护甲", "生命恢复"]),
        new("紫", "紫晶", "#A855F7", ["近战暴伤", "主武电伤", "均衡回蓝", "电击技伤"]),
        new("绿", "翡翠", "#34D399", ["腐蚀上限", "毒素伤", "腐蚀技伤", "毒素回血"]),
        new("橙", "黄玉", "#FB923C", ["副武暴率", "爆炸回盾", "辐射技伤", "火焰生命"])
    ];

    private static readonly Dictionary<string, string> LegacyShardStatToShort = new(StringComparer.OrdinalIgnoreCase)
    {
        ["能量球效能"] = "蓝球效能",
        ["生命球效能"] = "红球效能",
        ["腐蚀叠层上限"] = "腐蚀上限",
        ["毒素异常伤害"] = "毒素伤",
        ["对腐蚀目标技能伤害"] = "腐蚀技伤",
        ["毒素异常回血"] = "毒素回血",
        ["对辐射目标技能伤害"] = "辐射技伤",
        ["爆炸击杀回盾"] = "爆炸回盾",
        ["火焰击杀生命"] = "火焰生命",
        ["主武电击伤害"] = "主武电伤",
        ["均衡回蓝回血"] = "均衡回蓝",
        ["对电击目标技能伤害"] = "电击技伤",
        ["技能持续时间"] = "技能持续"
    };

    public static readonly string[] IncarnonTierChoices = ["—", "1", "2", "3"];

    [GeneratedRegex(@"^(?<name>.+?)[（(]\s*替换\s*(?<slot>[1-4])\s*技能\s*[）)]$", RegexOptions.CultureInvariant)]
    private static partial Regex HelminthWithSlotRegex();

    [GeneratedRegex(@"[1-4]", RegexOptions.CultureInvariant)]
    private static partial Regex IncarnonDigitRegex();

    private static Dictionary<string, string> BuildHelminthGameClassMap()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var opt in HelminthOptions)
            map[opt.GameClass] = opt.NameZh;

        // 兼容历史上可能出现的旧别名类名
        map.TryAdd("HarlequinEclipseAbility", "黯然失色");
        map.TryAdd("RunnerThermalSunderAbility", "热能抽离");
        map.TryAdd("IronFramePillageAbility", "掠夺");
        map.TryAdd("BansheeSilenceAbility", "静音");
        map.TryAdd("KhoraEnsnareAbility", "束缚陷阱");
        map.TryAdd("EmberFireBlastAbility", "火焰冲击");
        map.TryAdd("NekrosTerrifyAbility", "惊骇");
        map.TryAdd("NidusLarvaAbility", "幼体");
        map.TryAdd("ProteaDispensaryAbility", "后勤支援");
        map.TryAdd("XakuXatasWhisperAbility", "真理密语");
        map.TryAdd("WispBreachSurgeAbility", "裂口涌流");
        map.TryAdd("KullervoWrathfulAdvanceAbility", "暴怒突进");
        map.TryAdd("StyanaxTharrosStrikeAbility", "豪勇之击");
        map.TryAdd("SarynMoltAbility", "蜕皮");
        map.TryAdd("HelminthEnergizedMunitions", "充沛军需");
        map.TryAdd("HelminthEmpower", "强化");
        map.TryAdd("HelminthMarkedForDeath", "死亡标记");
        map.TryAdd("HelminthPerspicacity", "洞察力");
        map.TryAdd("HelminthParasiticArmor", "寄生护甲");
        map.TryAdd("HelminthGoldenInstinct", "黄金本能");
        return map;
    }

    public static IReadOnlyList<HelminthAbilityOption> FilterHelminthAbilities(string? query)
    {
        if (string.IsNullOrWhiteSpace(query))
            return HelminthOptions;

        string q = query.Trim();
        return HelminthOptions
            .Select(opt => (Opt: opt, Score: ScoreHelminthMatch(opt, q)))
            .Where(x => x.Score > 0)
            .OrderByDescending(x => x.Score)
            .Select(x => x.Opt)
            .ToList();
    }

    private static int ScoreHelminthMatch(HelminthAbilityOption opt, string q)
    {
        if (string.Equals(opt.NameZh, q, StringComparison.OrdinalIgnoreCase)) return 100;
        if (opt.NameZh.StartsWith(q, StringComparison.OrdinalIgnoreCase)) return 90;
        if (opt.NameZh.Contains(q, StringComparison.OrdinalIgnoreCase)) return 80;
        if (opt.SourceLabel.StartsWith(q, StringComparison.OrdinalIgnoreCase)) return 70;
        if (opt.SourceLabel.Contains(q, StringComparison.OrdinalIgnoreCase)) return 60;
        if (opt.Aliases.Length > 0)
        {
            foreach (string token in opt.Aliases.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (string.Equals(token, q, StringComparison.OrdinalIgnoreCase)) return 88;
                if (token.StartsWith(q, StringComparison.OrdinalIgnoreCase)) return 74;
                if (token.Contains(q, StringComparison.OrdinalIgnoreCase)) return 55;
            }
        }
        return 0;
    }

    public static string NormalizeHelminthName(string? name)
    {
        string clean = (name ?? "").Trim();
        if (clean.Length == 0) return "";
        return LegacyHelminthNameToOfficial.TryGetValue(clean, out var official) ? official : clean;
    }

    public static string FormatHelminthFromGame(string abilityPath, int slotIndexZeroBased)
    {
        string tail = abilityPath.Split('/').LastOrDefault() ?? abilityPath;
        string name = HelminthAbilityByGameClass.TryGetValue(tail, out var zh)
            ? zh
            : (tail.EndsWith("Ability", StringComparison.Ordinal) ? tail[..^"Ability".Length] : tail);
        return FormatHelminth(name, slotIndexZeroBased >= 0 && slotIndexZeroBased <= 3 ? slotIndexZeroBased + 1 : 0);
    }

    public static string FormatHelminth(string? abilityName, int slotNumberOneBased)
    {
        string clean = NormalizeHelminthName(abilityName);
        if (clean.Length == 0) return "";
        return slotNumberOneBased is >= 1 and <= 4
            ? $"{clean}（替换 {slotNumberOneBased} 技能）"
            : clean;
    }

    public static void ParseHelminth(string? raw, out string abilityName, out int slotNumberOneBased)
    {
        abilityName = "";
        slotNumberOneBased = 0;
        if (string.IsNullOrWhiteSpace(raw)) return;
        string text = raw.Trim();
        if (text.StartsWith("移植技能：", StringComparison.Ordinal))
            text = text["移植技能：".Length..].Trim();

        var m = HelminthWithSlotRegex().Match(text);
        if (m.Success)
        {
            abilityName = NormalizeHelminthName(m.Groups["name"].Value);
            if (int.TryParse(m.Groups["slot"].Value, out int slot) && slot is >= 1 and <= 4)
                slotNumberOneBased = slot;
        }
        else
        {
            abilityName = NormalizeHelminthName(text);
        }
    }

    public static ArchonShardColorDef? FindShardColor(string? nameOrLabel)
    {
        if (string.IsNullOrWhiteSpace(nameOrLabel)) return null;
        string s = nameOrLabel.Trim();
        if (s.Contains("黄玉", StringComparison.Ordinal) || s.Contains("橙", StringComparison.Ordinal))
            return ArchonShardColors[5];
        if (s.Contains("赤红", StringComparison.Ordinal) || s.Contains("深红", StringComparison.Ordinal) || s.Contains("红", StringComparison.Ordinal))
            return ArchonShardColors[0];
        if (s.Contains("琥珀", StringComparison.Ordinal) || s.Contains("黄", StringComparison.Ordinal))
            return ArchonShardColors[1];
        if (s.Contains("蔚蓝", StringComparison.Ordinal) || s.Contains("天蓝", StringComparison.Ordinal) || s.Contains("蓝", StringComparison.Ordinal))
            return ArchonShardColors[2];
        if (s.Contains("紫晶", StringComparison.Ordinal) || s.Contains("紫", StringComparison.Ordinal))
            return ArchonShardColors[3];
        if (s.Contains("翡翠", StringComparison.Ordinal) || s.Contains("绿", StringComparison.Ordinal))
            return ArchonShardColors[4];
        return null;
    }

    public static string NormalizeShardStat(string? stat)
    {
        string clean = (stat ?? "").Trim();
        if (clean.Length == 0) return "";
        return LegacyShardStatToShort.TryGetValue(clean, out var shortStat) ? shortStat : clean;
    }

    public static string NormalizeArchonShard(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        return TryParseArchonShard(raw, out var entry) ? entry.FormatCanonical() : raw.Trim();
    }

    public static string FormatArchonShardFromGame(string color, string upgradeType)
    {
        bool tau = color.EndsWith("_MYTHIC", StringComparison.OrdinalIgnoreCase) ||
                   upgradeType.EndsWith("Mythic", StringComparison.OrdinalIgnoreCase);
        string shortColor = color.Replace("_MYTHIC", "", StringComparison.OrdinalIgnoreCase) switch
        {
            "ACC_RED" => "红",
            "ACC_YELLOW" => "黄",
            "ACC_BLUE" => "蓝",
            "ACC_PURPLE" => "紫",
            "ACC_GREEN" => "绿",
            "ACC_ORANGE" => "橙",
            _ => "红"
        };
        string tail = (upgradeType.Split('/').LastOrDefault() ?? "")
            .Replace("ArchonCrystalUpgradeWarframe", "", StringComparison.OrdinalIgnoreCase)
            .Replace("ArchonCrystalUpgradeWeapon", "", StringComparison.OrdinalIgnoreCase)
            .Replace("ArchonCrystalUpgrade", "", StringComparison.OrdinalIgnoreCase)
            .Replace("Mythic", "", StringComparison.OrdinalIgnoreCase);

        string stat = MapGameShardStatTail(tail);
        return new ArchonShardEntry(shortColor, tau, stat).FormatCanonical();
    }

    private static string MapGameShardStatTail(string tail)
    {
        if (string.IsNullOrWhiteSpace(tail)) return "";
        string exact = tail switch
        {
            "AbilityStrength" => "技能强度",
            "AbilityDuration" => "技能持续",
            "MeleeCritDamage" or "CritDamageBoost" => "近战暴伤",
            "PrimaryStatusChance" => "主武触发",
            "SecondaryCritChance" or "SecondaryCritChanceOnHeat" or "CritBoostFromHeat" => "副武暴率",
            "CastingSpeed" => "施放速度",
            "StartingEnergy" => "初始能量",
            "ParkourVelocity" => "跑酷速度",
            "EnergyOrbEffectiveness" => "蓝球效能",
            "HealthOrbEffectiveness" => "红球效能",
            "EnergyMax" => "最大能量",
            "HealthMax" => "最大生命",
            "ShieldMax" => "最大护盾",
            "ArmorMax" => "护甲",
            "HealthRegen" => "生命恢复",
            "CorrosiveStack" or "CorrosiveMaxStacks" => "腐蚀上限",
            "ToxinDamage" or "ToxinStatusDamage" => "毒素伤",
            "ToxinHealthRegen" or "HealthOnToxin" or "ToxinHeal" => "毒素回血",
            "AbilityDamageOnCorrosive" or "CorrosiveAbilityDamage" => "腐蚀技伤",
            "AbilityDamageOnRadiation" or "RadiationAbilityDamage" => "辐射技伤",
            "AbilityDamageOnElectricity" or "ElectricityAbilityDamage" => "电击技伤",
            "PrimaryElectricityDamage" or "PrimaryElectricity" => "主武电伤",
            "Equilibrium" => "均衡回蓝",
            "BlastHealthRegen" or "BlastShieldRegen" or "ShieldOnBlast" => "爆炸回盾",
            "HeatHealthGain" or "HealthOnHeatKill" or "HeatHealth" => "火焰生命",
            _ => ""
        };
        if (exact.Length > 0) return exact;

        // 兜底关键词识别，防止 DE 新路径变体透出英文
        if (tail.Contains("Corrosive", StringComparison.OrdinalIgnoreCase))
            return tail.Contains("Stack", StringComparison.OrdinalIgnoreCase) ? "腐蚀上限" : "腐蚀技伤";
        if (tail.Contains("Toxin", StringComparison.OrdinalIgnoreCase))
            return tail.Contains("Health", StringComparison.OrdinalIgnoreCase) || tail.Contains("Heal", StringComparison.OrdinalIgnoreCase) ? "毒素回血" : "毒素伤";
        if (tail.Contains("Heat", StringComparison.OrdinalIgnoreCase))
            return tail.Contains("Crit", StringComparison.OrdinalIgnoreCase) ? "副武暴率" : "火焰生命";
        if (tail.Contains("Blast", StringComparison.OrdinalIgnoreCase)) return "爆炸回盾";
        if (tail.Contains("Radiation", StringComparison.OrdinalIgnoreCase)) return "辐射技伤";
        if (tail.Contains("Electricity", StringComparison.OrdinalIgnoreCase))
            return tail.Contains("Primary", StringComparison.OrdinalIgnoreCase) ? "主武电伤" : "电击技伤";
        if (tail.Contains("EnergyOrb", StringComparison.OrdinalIgnoreCase)) return "蓝球效能";
        if (tail.Contains("HealthOrb", StringComparison.OrdinalIgnoreCase)) return "红球效能";
        if (tail.Contains("CritDamage", StringComparison.OrdinalIgnoreCase)) return "近战暴伤";
        return tail;
    }

    public static bool TryParseArchonShard(string? raw, out ArchonShardEntry entry)
    {
        entry = new ArchonShardEntry("红", false, "");
        if (string.IsNullOrWhiteSpace(raw)) return false;
        string text = raw.Trim();
        bool tau = text.Contains("陶", StringComparison.Ordinal) ||
                   text.Contains("Tau", StringComparison.OrdinalIgnoreCase);
        var colorDef = FindShardColor(text);
        string colorName = colorDef?.ShortName ?? "红";

        string stat = "";
        int sepIdx = text.IndexOfAny(['·', '・', ':', '：', '-', ' ']);
        if (sepIdx >= 0 && sepIdx + 1 < text.Length)
            stat = NormalizeShardStat(text[(sepIdx + 1)..]);
        else if (colorDef != null)
        {
            foreach (string candidate in colorDef.Stats)
            {
                if (text.Contains(candidate, StringComparison.Ordinal))
                {
                    stat = candidate;
                    break;
                }
            }
        }

        entry = new ArchonShardEntry(colorName, tau, stat);
        return true;
    }

    public static string FormatIncarnonTiers(params int[] tiers)
    {
        int last = tiers.Length - 1;
        while (last >= 0 && tiers[last] <= 0) last--;
        if (last < 0) return "";
        var parts = new List<string>(last + 1);
        for (int i = 0; i <= last; i++)
            parts.Add(tiers[i] > 0 ? tiers[i].ToString() : "1");
        return "灵化进化 " + string.Join("-", parts);
    }

    /// <summary>
    /// 解析游戏库存中的灵化 SkillTree 字符串（如 "02120" / "02212" / "0"）：
    /// 索引 0 恒为进化 I（形态解锁本身），索引 1..4 为进化 II..V 的实际选项（0=未选，1/2/3=对应选项）。
    /// </summary>
    public static string FormatIncarnonFromGameSkillTree(string? skillTree)
    {
        if (string.IsNullOrWhiteSpace(skillTree)) return "";
        var digits = skillTree.Where(char.IsDigit).Select(c => c - '0').ToArray();
        if (digits.Length <= 1) return "";
        // 跳过索引 0（进化 I），读取进化 II..V（最多 4 档）
        var tiers = digits.Skip(1).Take(4).Select(d => d is >= 1 and <= 3 ? d : 0).ToArray();
        return FormatIncarnonTiers(tiers);
    }

    public static bool TryParseIncarnonTiers(string? raw, out int[] tiers)
    {
        tiers = [0, 0, 0, 0];
        if (string.IsNullOrWhiteSpace(raw)) return false;
        string text = raw.Trim();
        string stripped = text.StartsWith("灵化进化", StringComparison.Ordinal)
            ? text["灵化进化".Length..].Trim()
            : text;
        if (!Regex.IsMatch(stripped, @"^[1-3](\s*[-/·\s]\s*[1-3]){0,3}$"))
            return false;

        var matches = IncarnonDigitRegex().Matches(stripped);
        if (matches.Count == 0 || matches.Count > 4) return false;
        for (int i = 0; i < matches.Count; i++)
            tiers[i] = int.Parse(matches[i].Value);
        return true;
    }
}

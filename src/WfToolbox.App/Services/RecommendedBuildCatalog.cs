namespace WfToolbox.App.Services;

public sealed record RecommendedBuildMod(string NameZh, bool IsArcane = false);

public sealed record RecommendedBuildTemplate(
    string Title,
    string Category,
    string Tag,
    string Summary,
    string Notes,
    RecommendedBuildMod[] Mods);

/// <summary>
/// 精选开荒与钢铁之路热门配装模板库（支持点击任意 MOD / 赋能直跳 Wiki 查出处并联动本地库存标缺）。
/// </summary>
public static class RecommendedBuildCatalog
{
    public static IReadOnlyList<RecommendedBuildTemplate> All { get; } =
    [
        new(
            "Revenant Prime · 钢铁无敌催眠流",
            "战甲",
            "钢铁首选 · 零死亡",
            "高强度堆叠催眠皮肤层数，全图免疫伤害与异常状态，萌新过渡钢铁之路最省心。",
            "技能循环：开局施放 2 技能「催眠皮肤」，层数见底前补开即可；3 技能配合 1 技能可百分比秒杀高护甲目标。",
            [
                new("腐蚀投射"), new("盲怒"), new("瞬时坚毅"), new("暗影 聚精会神"),
                new("持久力 Prime"), new("川流不息 Prime"), new("翻滚防护"), new("催眠护盾"),
                new("赋能·充沛", true), new("熔火增幅", true)
            ]),
        new(
            "Wukong Prime · 极速跑图双倍云行流",
            "战甲",
            "捕获 / 歼灭 / 间谍",
            "高持续+低耗蓝云行漫步穿激光无视地形，全星图最快的日常/核桃/入侵速刷配装。",
            "搭配准备就绪开局满蓝，云行穿图同时自动回血并清除异常状态；推荐大嘴移植「黄金本能」或「热能抽离」。",
            [
                new("准备就绪"), new("持久力 Prime"), new("心智偏狭"), new("简化"),
                new("川流不息 Prime"), new("飞驰的专业"), new("预言 启示"), new("百折不挠"),
                new("赋能·充沛", true), new("赋能·加速", true)
            ]),
        new(
            "Gauss Prime · 极速热能清图流",
            "战甲",
            "全能高伤 · 极速手感",
            "保持 4 技能赤限满电池，兼顾近乎 100% 物理元素减伤、超高射速/装填与热能抽离全图清怪。",
            "主堆持续与范围，保持移动或短按 1 技能即可维持电池上限；3 技能冰+火连按实现大范围剥甲清图。",
            [
                new("腐蚀投射"), new("持久力 Prime"), new("延伸"), new("过度延展"),
                new("预言 启示"), new("百折不挠"), new("川流不息 Prime"), new("热能传导"),
                new("赋能·充沛", true), new("熔火增幅", true)
            ]),
        new(
            "托里德 灵化 · 钢铁病毒暴击流",
            "主武器",
            "版本 T0 · 激光链清图",
            "无需爆头即可充能灵化形态，高暴高触连锁激光轻松融化钢铁之路大群敌人。",
            "灵化进化推荐：II 选基础伤害/射速，IV 选双暴提升；配装可根据阵营将病毒微调为腐蚀+爆炸。",
            [
                new("镀层膛室"), new("致命延迟"), new("弱点感应"), new("猎人切骨"),
                new("低温弹头 Prime"), new("恶性力场"), new("卑劣加速"), new("镀层能力"),
                new("主要·无情", true)
            ]),
        new(
            "凤鸣 灵化 · 2000% 非暴直伤流",
            "副武器",
            "执刑官 / 首领通杀",
            "利用灵化进化五阶「非暴击 50% 概率造成 2000% 伤害」，极低暴率打出恐怖直伤爆发。",
            "注意不要上任何暴击率 MOD，进化五阶必选「压倒性损耗」；适合单杀执刑官、爆破使与高难首领。",
            [
                new("镀层扩散"), new("黄蜂蛰刺"), new("致命洪流"), new("镀层射击"),
                new("病原弹头"), new("深层冷冻"), new("灼痕焦点"), new("火焰风暴 Prime"),
                new("次要·无情", true)
            ]),
        new(
            "战刃 Prime · 重击引爆切割流",
            "近战",
            "全能核弹 · 强制切割",
            "投掷空中按中键引爆触发必中大范围强制流血切割，无视高护甲，单刷钢铁神兵。",
            "核心手法：长按近战蓄力投出，飞到怪堆中再按重击键引爆；搭配「易爆快速返回」大幅扩大爆炸半径。",
            [
                new("牺牲 斩铁"), new("牺牲 压迫点"), new("并合 肢解"), new("一击必杀"),
                new("腐败打击"), new("易爆快速返回"), new("狂战士之怒"), new("近战元素师"),
                new("近战·暴露", true)
            ])
    ];
}

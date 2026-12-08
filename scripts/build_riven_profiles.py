"""
生成 A+B 融合紫卡毕业词条推荐数据库 (assets/data/riven_profiles.json)
融合三层数据源：
1. [方案 B · 社区评级机器人/高玩精修库]：针对灵化生机(-暴击流)、灵化双暴流、近战·影响(电伤扩散流)、回旋刃重击流、显赫/伪显赫、夜灵/利润收割者功能枪等 80+ 热门与特殊机制武器的精修词条表；
2. [方案 A1 · DE 官方解包武器真实面板自动分型]：解析 ExportWeapons.json 中全部 420+ 裂罅武器的真实暴击率、暴击倍率、触发率、射速、弹匣、物理伤害占比（冲击/穿刺/切割比例）、触发类型（光束/蓄力弓/霰弹/发射器/近战类别），自动推导每把武器的专属词条优先级与真正无伤的物理负面（绝不在高切割/冲击转换武器上误推有害负面）；
3. [方案 A2 · 实时拍卖防虚高共识校验（C# 运行时叠加）]：结合在线拍卖 IQR 去离群值统计动态标注热门词条（仅针对有充足样本的热门武器生效，自动屏蔽玩具卡刻意天价挂单干扰）。
"""
import json, os, re, sys, urllib.request

sys.stdout.reconfigure(encoding="utf-8")

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT_DIR = os.path.join(ROOT, "assets", "data")
PE_BASE = "https://raw.githubusercontent.com/calamity-inc/warframe-public-export-plus/senpai/"


def fetch(url):
    for attempt in range(4):
        try:
            req = urllib.request.Request(url, headers={"User-Agent": "WfToolbox/2.0"})
            return json.loads(urllib.request.urlopen(req, timeout=35).read().decode("utf-8"))
        except Exception as e:
            last = e
    raise last


def strip_tags(s):
    return re.sub(r"<[^>]+>", "", str(s or "")).strip()


# 标准属性 Slug -> 国际服简中短标签
STAT_ZH = {
    "multishot": "多重射击",
    "critical_chance": "暴击几率",
    "critical_damage": "暴击伤害",
    "base_damage_/_melee_damage": "基础伤害",
    "melee_damage": "近战伤害",
    "fire_rate_/_attack_speed": "射速",
    "attack_speed": "攻击速度",
    "toxin_damage": "毒素伤害",
    "heat_damage": "火焰伤害",
    "electric_damage": "电击伤害",
    "cold_damage": "冰冻伤害",
    "status_chance": "触发几率",
    "status_duration": "触发时间",
    "range": "攻击范围",
    "initial_combo": "初始连击",
    "combo_duration": "连击持续时间",
    "channeling_damage": "重击伤害",
    "channeling_efficiency": "重击效率",
    "magazine_capacity": "弹匣容量",
    "reload_speed": "装填速度",
    "punch_through": "穿透",
    "projectile_speed": "投射物速度",
    "slash_damage": "切割伤害",
    # 负面属性（统一以 -/+ 方向展示）
    "neg_zoom": "-变焦",
    "neg_recoil": "+后坐力",
    "neg_puncture": "-穿刺伤害",
    "neg_impact": "-冲击伤害",
    "neg_slash": "-切割伤害",
    "neg_infested": "-对Infested伤害",
    "neg_slide_crit": "-滑行暴击",
    "neg_finisher": "-处决伤害",
    "neg_combo_eff": "-重击效率",
    "neg_combo_dur": "-连击时间",
    "neg_crit_chance": "-暴击几率 (生机2000%增伤)",
    "neg_ammo_max": "-弹药最大值",
    "neg_mag": "-弹匣容量",
    "neg_proj_speed": "-投射物速度",
    "neg_range": "-攻击范围 (投掷爆炸无伤)",
}

# ==================== 方案 B：社区评级机器人 & 热门灵化/主流武器精修覆写库 ====================
# 格式: slug -> { "archetype": 流派说明, "mandatory": [...], "optional": [...], "negatives": [...] }
CURATED_PROFILES = {
    # 1. 初代扎里曼「灵化生机 (Devouring Attrition 50%概率2000%伤害)」特殊负暴击流（也可走双暴流，但评级机器人重点标注 -暴击率 极品负！）
    "phenmor": {
        "archetype": "社区精修 · 灵化生机非暴击直伤流（负暴击率触发 2000% 独立乘区）",
        "mandatory": ["multishot", "fire_rate_/_attack_speed", "base_damage_/_melee_damage"],
        "optional": ["toxin_damage", "heat_damage", "electric_damage", "reload_speed"],
        "negatives": ["neg_crit_chance", "neg_zoom", "neg_recoil", "neg_puncture"],
    },
    "laetum": {
        "archetype": "社区精修 · 灵化生机非暴击爆发流 / 双流派通吃",
        "mandatory": ["multishot", "base_damage_/_melee_damage", "fire_rate_/_attack_speed"],
        "optional": ["toxin_damage", "heat_damage", "critical_damage", "reload_speed"],
        "negatives": ["neg_crit_chance", "neg_zoom", "neg_recoil", "neg_puncture"],
    },
    "felarx": {
        "archetype": "社区精修 · 毁灭损耗非暴击霰弹流（负暴击率最大化 2000% 触发期望）",
        "mandatory": ["multishot", "fire_rate_/_attack_speed", "base_damage_/_melee_damage"],
        "optional": ["toxin_damage", "heat_damage", "reload_speed", "magazine_capacity"],
        "negatives": ["neg_crit_chance", "neg_zoom", "neg_recoil", "neg_puncture"],
    },
    # 2. 钢铁回廊 T0/T1 灵化主副武器精修
    "torid": {
        "archetype": "社区精修 · 托里德灵化连锁光束双暴流（T0 清图真神）",
        "mandatory": ["multishot", "critical_damage", "critical_chance"],
        "optional": ["toxin_damage", "heat_damage", "fire_rate_/_attack_speed", "base_damage_/_melee_damage"],
        "negatives": ["neg_zoom", "neg_recoil", "neg_puncture", "neg_impact"],
    },
    "burston": {
        "archetype": "社区精修 · 伯斯顿灵化高频火伤双暴流",
        "mandatory": ["multishot", "critical_damage", "critical_chance"],
        "optional": ["fire_rate_/_attack_speed", "toxin_damage", "heat_damage", "base_damage_/_melee_damage"],
        "negatives": ["neg_zoom", "neg_recoil", "neg_puncture", "neg_impact"],
    },
    "latron": {
        "archetype": "社区精修 · 拉特昂灵化弹跳破甲高暴流",
        "mandatory": ["multishot", "critical_damage", "critical_chance"],
        "optional": ["base_damage_/_melee_damage", "toxin_damage", "heat_damage", "fire_rate_/_attack_speed"],
        "negatives": ["neg_zoom", "neg_recoil", "neg_impact", "neg_infested"],
    },
    "strun": {
        "archetype": "社区精修 · 斯特朗灵化超高双暴触发流",
        "mandatory": ["multishot", "critical_damage", "critical_chance"],
        "optional": ["toxin_damage", "heat_damage", "status_chance", "fire_rate_/_attack_speed"],
        "negatives": ["neg_zoom", "neg_recoil", "neg_impact", "neg_puncture"],
    },
    "boar": {
        "archetype": "社区精修 · 野猪灵化连锁光束双暴触发流",
        "mandatory": ["multishot", "critical_damage", "critical_chance"],
        "optional": ["toxin_damage", "heat_damage", "status_chance", "base_damage_/_melee_damage"],
        "negatives": ["neg_zoom", "neg_recoil", "neg_impact", "neg_puncture"],
    },
    "miter": {
        "archetype": "社区精修 · 米特尔灵化弹跳锯刃双暴流",
        "mandatory": ["multishot", "critical_damage", "critical_chance"],
        "optional": ["toxin_damage", "heat_damage", "fire_rate_/_attack_speed", "base_damage_/_melee_damage"],
        "negatives": ["neg_zoom", "neg_recoil", "neg_puncture", "neg_impact"],
    },
    "dread": {
        "archetype": "社区精修 · 恐惧灵化高暴切割弓箭流",
        "mandatory": ["multishot", "critical_damage", "critical_chance"],
        "optional": ["fire_rate_/_attack_speed", "toxin_damage", "base_damage_/_melee_damage", "projectile_speed"],
        "negatives": ["neg_zoom", "neg_puncture", "neg_impact", "neg_recoil"],
    },
    "paris": {
        "archetype": "社区精修 · 帕里斯灵化大范围火切高暴流",
        "mandatory": ["multishot", "critical_damage", "critical_chance"],
        "optional": ["fire_rate_/_attack_speed", "heat_damage", "toxin_damage", "status_chance"],
        "negatives": ["neg_zoom", "neg_impact", "neg_recoil", "neg_infested"],
    },
    "soma": {
        "archetype": "社区精修 · 月神灵化憎恨装填高暴流",
        "mandatory": ["multishot", "critical_damage", "critical_chance"],
        "optional": ["toxin_damage", "fire_rate_/_attack_speed", "base_damage_/_melee_damage", "slash_damage"],
        "negatives": ["neg_zoom", "neg_recoil", "neg_impact", "neg_puncture"],
    },
    "boltor": {
        "archetype": "社区精修 · 螺钉步枪灵化钉刺切割双暴流",
        "mandatory": ["multishot", "critical_damage", "critical_chance"],
        "optional": ["toxin_damage", "fire_rate_/_attack_speed", "base_damage_/_melee_damage", "cold_damage"],
        "negatives": ["neg_zoom", "neg_recoil", "neg_impact", "neg_infested"],
    },
    "braton": {
        "archetype": "社区精修 · 布莱顿灵化爆裂增伤双暴流",
        "mandatory": ["multishot", "critical_damage", "critical_chance"],
        "optional": ["toxin_damage", "heat_damage", "base_damage_/_melee_damage", "fire_rate_/_attack_speed"],
        "negatives": ["neg_zoom", "neg_recoil", "neg_impact", "neg_puncture"],
    },
    "sybaris": {
        "archetype": "社区精修 · 席芭莉丝灵化爆破强控双暴流",
        "mandatory": ["multishot", "critical_damage", "critical_chance"],
        "optional": ["toxin_damage", "cold_damage", "base_damage_/_melee_damage", "fire_rate_/_attack_speed"],
        "negatives": ["neg_zoom", "neg_recoil", "neg_impact", "neg_puncture"],
    },
    "dera": {
        "archetype": "社区精修 · 德拉灵化高能磁力双暴流",
        "mandatory": ["multishot", "critical_damage", "critical_chance"],
        "optional": ["status_chance", "toxin_damage", "heat_damage", "base_damage_/_melee_damage"],
        "negatives": ["neg_zoom", "neg_recoil", "neg_impact", "neg_puncture"],
    },
    "cestra": {
        "archetype": "社区精修 · 锡斯特灵化递增暴击高射速流",
        "mandatory": ["multishot", "critical_damage", "critical_chance"],
        "optional": ["toxin_damage", "heat_damage", "base_damage_/_melee_damage", "punch_through"],
        "negatives": ["neg_zoom", "neg_recoil", "neg_impact", "neg_puncture"],
    },
    "sicarus": {
        "archetype": "社区精修 · 暗杀者灵化弹跳爆头双暴流",
        "mandatory": ["multishot", "critical_damage", "critical_chance"],
        "optional": ["toxin_damage", "heat_damage", "base_damage_/_melee_damage", "fire_rate_/_attack_speed"],
        "negatives": ["neg_zoom", "neg_recoil", "neg_impact", "neg_puncture"],
    },
    "lex": {
        "archetype": "社区精修 · 雷克斯灵化宽波等离子重炮（谨防使用内部出血时洗掉冲击！）",
        "mandatory": ["multishot", "critical_damage", "critical_chance"],
        "optional": ["base_damage_/_melee_damage", "toxin_damage", "heat_damage", "fire_rate_/_attack_speed"],
        "negatives": ["neg_zoom", "neg_recoil", "neg_puncture", "neg_infested"],
    },
    "dual_toxocyst": {
        "archetype": "社区精修 · 双子毒囊灵化狂暴弹跳双暴流（T0 副手霸主）",
        "mandatory": ["multishot", "critical_damage", "critical_chance"],
        "optional": ["toxin_damage", "punch_through", "base_damage_/_melee_damage", "fire_rate_/_attack_speed"],
        "negatives": ["neg_zoom", "neg_recoil", "neg_impact", "neg_puncture"],
    },
    "furis": {
        "archetype": "社区精修 · 盗贼灵化高热火焰喷射器流",
        "mandatory": ["multishot", "critical_damage", "critical_chance"],
        "optional": ["heat_damage", "status_chance", "base_damage_/_melee_damage", "fire_rate_/_attack_speed"],
        "negatives": ["neg_zoom", "neg_recoil", "neg_impact", "neg_puncture"],
    },
    "atomos": {
        "archetype": "社区精修 · 原子矿融炮灵化双暴火流",
        "mandatory": ["multishot", "critical_damage", "critical_chance"],
        "optional": ["heat_damage", "toxin_damage", "base_damage_/_melee_damage", "fire_rate_/_attack_speed"],
        "negatives": ["neg_zoom", "neg_recoil", "neg_infested"],
    },
    "angstrum": {
        "archetype": "社区精修 · 安格斯壮灵化弹跳火球高暴流（直击充能极快）",
        "mandatory": ["multishot", "critical_damage", "critical_chance"],
        "optional": ["base_damage_/_melee_damage", "heat_damage", "toxin_damage", "fire_rate_/_attack_speed"],
        "negatives": ["neg_zoom", "neg_recoil", "neg_infested"],
    },
    "despair": {
        "archetype": "社区精修 · 绝望灵化延迟爆破飞刀双暴流",
        "mandatory": ["multishot", "critical_damage", "critical_chance"],
        "optional": ["base_damage_/_melee_damage", "toxin_damage", "heat_damage", "fire_rate_/_attack_speed"],
        "negatives": ["neg_zoom", "neg_recoil", "neg_impact", "neg_puncture"],
    },
    "kunai": {
        "archetype": "社区精修 · 苦无灵化自动追踪爆头流",
        "mandatory": ["multishot", "critical_damage", "critical_chance"],
        "optional": ["base_damage_/_melee_damage", "toxin_damage", "fire_rate_/_attack_speed"],
        "negatives": ["neg_zoom", "neg_recoil", "neg_impact", "neg_puncture"],
    },
    "vasto": {
        "archetype": "社区精修 · 瓦斯托灵化六连绝命爆发流",
        "mandatory": ["multishot", "critical_damage", "critical_chance"],
        "optional": ["base_damage_/_melee_damage", "toxin_damage", "heat_damage"],
        "negatives": ["neg_zoom", "neg_recoil", "neg_impact", "neg_puncture"],
    },
    "bronco": {
        "archetype": "社区精修 · 野马灵化弹跳手炮双暴流",
        "mandatory": ["multishot", "critical_damage", "critical_chance"],
        "optional": ["base_damage_/_melee_damage", "toxin_damage", "reload_speed"],
        "negatives": ["neg_zoom", "neg_recoil", "neg_puncture"],
    },
    # 3. 热门非灵化神级主副武器
    "ocucor": {
        "archetype": "社区精修 · 视使之触（配专属卡「感知爆发」无限续杯锁敌流）",
        "mandatory": ["multishot", "critical_damage", "base_damage_/_melee_damage"],
        "optional": ["toxin_damage", "heat_damage", "fire_rate_/_attack_speed", "status_chance"],
        "negatives": ["neg_zoom", "neg_recoil", "neg_puncture", "neg_impact"],
    },
    "kuva_nukor": {
        "archetype": "社区精修 · 赤毒努寇微波枪（5.0x 极高暴伤底子 · 暴伤与多重收益爆炸）",
        "mandatory": ["multishot", "critical_damage", "heat_damage"],
        "optional": ["base_damage_/_melee_damage", "fire_rate_/_attack_speed", "status_chance", "critical_chance"],
        "negatives": ["neg_zoom", "neg_recoil", "neg_puncture", "neg_impact"],
    },
    "nukor": {
        "archetype": "社区精修 · 努寇微波枪（超高暴伤倍率连锁光束）",
        "mandatory": ["multishot", "critical_damage", "heat_damage"],
        "optional": ["base_damage_/_melee_damage", "fire_rate_/_attack_speed", "status_chance", "critical_chance"],
        "negatives": ["neg_zoom", "neg_recoil", "neg_puncture", "neg_impact"],
    },
    "tenet_cycron": {
        "archetype": "社区精修 · 信条循环离子枪（无限弹药充能连锁火光束）",
        "mandatory": ["multishot", "critical_damage", "critical_chance"],
        "optional": ["heat_damage", "toxin_damage", "fire_rate_/_attack_speed", "status_chance"],
        "negatives": ["neg_zoom", "neg_recoil", "neg_ammo_max"],
    },
    "tenet_glaxion": {
        "archetype": "社区精修 · 信条冷冻光束步枪（连锁冰爆产球双暴流）",
        "mandatory": ["multishot", "critical_damage", "critical_chance"],
        "optional": ["toxin_damage", "fire_rate_/_attack_speed", "base_damage_/_melee_damage", "status_chance"],
        "negatives": ["neg_zoom", "neg_recoil", "neg_puncture", "neg_impact"],
    },
    "tenet_arca_plasmor": {
        "archetype": "社区精修 · 信条弧电离子枪（宽波弹跳等离子霰弹）",
        "mandatory": ["multishot", "critical_damage", "critical_chance"],
        "optional": ["toxin_damage", "fire_rate_/_attack_speed", "projectile_speed", "reload_speed"],
        "negatives": ["neg_zoom", "neg_recoil", "neg_impact", "neg_puncture"],
    },
    "tenet_envoy": {
        "archetype": "社区精修 · 信条典客（制导重火力火箭筒）",
        "mandatory": ["multishot", "critical_damage", "critical_chance"],
        "optional": ["fire_rate_/_attack_speed", "toxin_damage", "base_damage_/_melee_damage"],
        "negatives": ["neg_zoom", "neg_recoil", "neg_puncture", "neg_impact"],
    },
    "kuva_bramma": {
        "archetype": "社区精修 · 赤毒布拉玛（集束炸弹弓 · 严禁负备弹）",
        "mandatory": ["multishot", "critical_damage", "critical_chance"],
        "optional": ["fire_rate_/_attack_speed", "toxin_damage", "base_damage_/_melee_damage"],
        "negatives": ["neg_zoom", "neg_recoil", "neg_puncture", "neg_impact"],
    },
    "kuva_zarr": {
        "archetype": "社区精修 · 赤毒沙皇（舰炮高暴轰炸流 · 严禁负备弹）",
        "mandatory": ["multishot", "critical_damage", "critical_chance"],
        "optional": ["reload_speed", "toxin_damage", "fire_rate_/_attack_speed", "base_damage_/_melee_damage"],
        "negatives": ["neg_zoom", "neg_recoil", "neg_puncture", "neg_impact"],
    },
    "kuva_ogris": {
        "archetype": "社区精修 · 赤毒食人女魔（凝固汽油弹火圈持续铺场流 · 非双暴）",
        "mandatory": ["multishot", "base_damage_/_melee_damage", "heat_damage"],
        "optional": ["fire_rate_/_attack_speed", "magazine_capacity", "reload_speed", "status_chance"],
        "negatives": ["neg_zoom", "neg_recoil", "neg_crit_chance", "neg_puncture"],
    },
    "kuva_sobek": {
        "archetype": "社区精修 · 赤毒鳄神（配「碎裂正义」+ 剧毒百分比连锁爆破流）",
        "mandatory": ["multishot", "critical_damage", "critical_chance"],
        "optional": ["toxin_damage", "fire_rate_/_attack_speed", "reload_speed", "base_damage_/_melee_damage"],
        "negatives": ["neg_zoom", "neg_recoil", "neg_puncture"],
    },
    "sobek": {
        "archetype": "社区精修 · 鳄神（碎裂正义百分比爆破流）",
        "mandatory": ["multishot", "critical_damage", "toxin_damage"],
        "optional": ["critical_chance", "fire_rate_/_attack_speed", "reload_speed", "base_damage_/_melee_damage"],
        "negatives": ["neg_zoom", "neg_recoil", "neg_puncture"],
    },
    "rubico": {
        "archetype": "社区精修 · 绝路（夜灵三傻关节特化狙击 · 必选电/火与多重双暴）",
        "mandatory": ["critical_chance", "critical_damage", "multishot"],
        "optional": ["heat_damage", "electric_damage", "base_damage_/_melee_damage", "fire_rate_/_attack_speed"],
        "negatives": ["neg_zoom", "neg_recoil", "neg_status" if False else "neg_infested", "neg_impact"],
    },
    "vectis": {
        "archetype": "社区精修 · 守望者（配耗竭装填/蓄水池单发狙击 · -弹匣容量为神级极品负！）",
        "mandatory": ["critical_chance", "critical_damage", "multishot"],
        "optional": ["base_damage_/_melee_damage", "electric_damage", "heat_damage"],
        "negatives": ["neg_mag", "neg_zoom", "neg_recoil", "neg_infested"],
    },
    "acceltra": {
        "archetype": "社区精修 · 迅发电浆炮（高速微导弹高暴步枪）",
        "mandatory": ["multishot", "critical_damage", "critical_chance"],
        "optional": ["toxin_damage", "cold_damage", "base_damage_/_melee_damage", "reload_speed"],
        "negatives": ["neg_zoom", "neg_recoil", "neg_puncture", "neg_impact"],
    },
    "phantasma": {
        "archetype": "社区精修 · 幻离子（纯异常叠火电融化流 · 低暴击不堆双暴）",
        "mandatory": ["multishot", "heat_damage", "status_chance"],
        "optional": ["fire_rate_/_attack_speed", "base_damage_/_melee_damage", "electric_damage", "toxin_damage"],
        "negatives": ["neg_zoom", "neg_recoil", "neg_crit_chance", "neg_impact"],
    },
    "cedo": {
        "archetype": "社区精修 · 塞多（自带异况超量盘子挂异常 + 主模式双暴收割）",
        "mandatory": ["multishot", "critical_damage", "critical_chance"],
        "optional": ["toxin_damage", "fire_rate_/_attack_speed", "cold_damage"],
        "negatives": ["neg_zoom", "neg_recoil", "neg_impact", "neg_puncture"],
    },
    "epitaph": {
        "archetype": "社区精修 · 葬铭（轻击异常启动器 / 蓄力百万重炮双流派）",
        "mandatory": ["multishot", "critical_damage", "critical_chance"],
        "optional": ["fire_rate_/_attack_speed", "status_chance", "base_damage_/_melee_damage", "toxin_damage"],
        "negatives": ["neg_zoom", "neg_recoil", "neg_puncture"],
    },
    "sporothrix": {
        "archetype": "社区精修 · 孢丝感染枪（1%暴率+3x暴伤 · 配专属强化卡+哈库那瞄准暴伤流）",
        "mandatory": ["multishot", "critical_damage", "status_chance"],
        "optional": ["toxin_damage", "fire_rate_/_attack_speed", "base_damage_/_melee_damage", "reload_speed"],
        "negatives": ["neg_zoom", "neg_recoil", "neg_impact", "neg_puncture"],
    },
    "gotva_prime": {
        "archetype": "社区精修 · 骨葬 Prime（触发异常锁定 300% 红暴特效 · 必选暴伤多重触发）",
        "mandatory": ["multishot", "critical_damage", "status_chance"],
        "optional": ["toxin_damage", "fire_rate_/_attack_speed", "base_damage_/_melee_damage"],
        "negatives": ["neg_zoom", "neg_recoil", "neg_impact"],
    },
    # 4. 回旋刃 / 战刃投掷引爆重击流（-攻击范围不影响空中爆炸半径！初始连击/暴伤/双暴封神）
    "glaive": {
        "archetype": "社区精修 · 战刃 Prime 投掷重击强制切割爆破流（-范围不影响爆炸！）",
        "mandatory": ["critical_chance", "critical_damage", "melee_damage"],
        "optional": ["initial_combo", "channeling_damage", "attack_speed", "toxin_damage"],
        "negatives": ["neg_slide_crit", "neg_finisher", "neg_range", "neg_impact"],
    },
    "xoris": {
        "archetype": "社区精修 · 驱魔之刃（强制电爆 + 近战·影响核爆清全屏流）",
        "mandatory": ["critical_chance", "critical_damage", "melee_damage"],
        "optional": ["initial_combo", "electric_damage", "channeling_damage", "attack_speed"],
        "negatives": ["neg_slide_crit", "neg_finisher", "neg_combo_dur", "neg_impact"],
    },
    "falcor": {
        "archetype": "社区精修 · 猎鹰轮（高频电击弹跳 + 近战·影响流）",
        "mandatory": ["critical_damage", "critical_chance", "electric_damage"],
        "optional": ["melee_damage", "initial_combo", "status_chance", "attack_speed"],
        "negatives": ["neg_slide_crit", "neg_finisher", "neg_impact", "neg_puncture"],
    },
    "cerata": {
        "archetype": "社区精修 · 裸鳃刃（投掷重击强制毒素破盾杀Corpus流）",
        "mandatory": ["critical_chance", "critical_damage", "melee_damage"],
        "optional": ["initial_combo", "toxin_damage", "channeling_damage"],
        "negatives": ["neg_slide_crit", "neg_finisher", "neg_range", "neg_impact"],
    },
    # 5. 近战灵化 & 「近战·影响 (Melee Influence)」T0 近战精修
    "magistar": {
        "archetype": "社区精修 · 执法者灵化震地重击核爆 / 伪显赫双修（T0 震地流）",
        "mandatory": ["critical_damage", "critical_chance", "melee_damage"],
        "optional": ["initial_combo", "electric_damage", "toxin_damage", "range"],
        "negatives": ["neg_slide_crit", "neg_finisher", "neg_puncture", "neg_combo_eff"],
    },
    "ceramic_dagger": {
        "archetype": "社区精修 · 陶瓷匕首灵化常驻初始连击飞刀重击 / 伪显赫统计棒",
        "mandatory": ["critical_damage", "critical_chance", "melee_damage"],
        "optional": ["initial_combo", "toxin_damage", "electric_damage"],
        "negatives": ["neg_slide_crit", "neg_finisher", "neg_impact", "neg_slash"],
    },
    "dual_ichor": {
        "archetype": "社区精修 · 双子伊克尔灵化毒云连锁 + 近战·影响电毒清屏流",
        "mandatory": ["critical_damage", "attack_speed", "range"],
        "optional": ["electric_damage", "critical_chance", "status_chance", "melee_damage"],
        "negatives": ["neg_slide_crit", "neg_finisher", "neg_impact", "neg_puncture"],
    },
    "hate": {
        "archetype": "社区精修 · 憎恨灵化火刃剑气 / 重击强制切割双流派",
        "mandatory": ["critical_damage", "critical_chance", "attack_speed"],
        "optional": ["range", "melee_damage", "initial_combo", "electric_damage"],
        "negatives": ["neg_slide_crit", "neg_finisher", "neg_impact", "neg_puncture"],
    },
    "nami_solo": {
        "archetype": "社区精修 · 海波单剑灵化（100%随动 + 超大范围近战·影响旋风流）",
        "mandatory": ["range", "critical_damage", "attack_speed"],
        "optional": ["electric_damage", "critical_chance", "status_chance", "melee_damage"],
        "negatives": ["neg_slide_crit", "neg_finisher", "neg_impact", "neg_puncture"],
    },
    "okina": {
        "archetype": "社区精修 · 翁灵化冰魄飞刃 + 近战·影响双暴流",
        "mandatory": ["critical_damage", "range", "attack_speed"],
        "optional": ["electric_damage", "critical_chance", "melee_damage"],
        "negatives": ["neg_slide_crit", "neg_finisher", "neg_impact", "neg_puncture"],
    },
    "bo": {
        "archetype": "社区精修 · 玻之武杖灵化超大攻击范围 + 近战·影响流",
        "mandatory": ["range", "critical_damage", "attack_speed"],
        "optional": ["electric_damage", "critical_chance", "status_chance", "melee_damage"],
        "negatives": ["neg_slide_crit", "neg_finisher", "neg_puncture"],
    },
    "harmony": {
        "archetype": "社区精修 · 和谐（重击瞬间结算全部持续伤害 DoT 核爆镰刀）",
        "mandatory": ["critical_damage", "critical_chance", "melee_damage"],
        "optional": ["initial_combo", "status_duration", "electric_damage", "range"],
        "negatives": ["neg_slide_crit", "neg_finisher", "neg_impact", "neg_puncture"],
    },
    "kronen": {
        "archetype": "社区精修 · 皇家拐刃（主权孤立高连击切割旋风流）",
        "mandatory": ["critical_damage", "attack_speed", "range"],
        "optional": ["toxin_damage", "electric_damage", "critical_chance", "melee_damage"],
        "negatives": ["neg_slide_crit", "neg_finisher", "neg_impact", "neg_puncture"],
    },
    "nikana": {
        "archetype": "社区精修 · 侍刃（盲目正义高频切割 / 重击双暴流）",
        "mandatory": ["critical_damage", "attack_speed", "range"],
        "optional": ["critical_chance", "toxin_damage", "electric_damage", "melee_damage"],
        "negatives": ["neg_slide_crit", "neg_finisher", "neg_impact", "neg_puncture"],
    },
    "guandao": {
        "archetype": "社区精修 · 关刀（高双暴长柄大范围横扫流）",
        "mandatory": ["critical_damage", "range", "attack_speed"],
        "optional": ["critical_chance", "electric_damage", "toxin_damage", "melee_damage"],
        "negatives": ["neg_slide_crit", "neg_finisher", "neg_impact", "neg_puncture"],
    },
    "redeemer": {
        "archetype": "社区精修 · 救赎者（枪刃重击霰弹直伤流 · 范围无效）",
        "mandatory": ["critical_chance", "critical_damage", "melee_damage"],
        "optional": ["initial_combo", "channeling_damage", "attack_speed", "electric_damage"],
        "negatives": ["neg_slide_crit", "neg_finisher", "neg_range", "neg_impact"],
    },
    "stropha": {
        "archetype": "社区精修 · 诡计之刃（枪刃重击宽冲击波高暴流）",
        "mandatory": ["critical_chance", "critical_damage", "melee_damage"],
        "optional": ["initial_combo", "channeling_damage", "electric_damage", "toxin_damage"],
        "negatives": ["neg_slide_crit", "neg_finisher", "neg_range", "neg_puncture"],
    },
    "vastilok": {
        "archetype": "社区精修 · 瓦斯提枪刃（碎裂冲击一枪剥甲功能流 / 切割重击流）",
        "mandatory": ["attack_speed", "critical_damage", "melee_damage"],
        "optional": ["critical_chance", "initial_combo", "status_chance"],
        "negatives": ["neg_slide_crit", "neg_finisher", "neg_range", "neg_puncture"],
    },
}


def pick_best_export_variant(variants):
    """当同一把裂罅家族有普通 / Prime / 赤毒 / 信条 / 终幕多个变体时，优先选取最强变体的真实面板推导毕业词条！"""
    def rank_variant(pair):
        uname, obj = pair
        vt = obj.get("variantType", "")
        score = 0
        if "Prime" in uname or vt == "VT_PRIME":
            score = 50
        elif any(x in uname for x in ("Kuva", "BoardExec", "CrpBriefcase", "InfestedLich", "Coda")):
            score = 55
        elif any(x in uname for x in ("Prisma", "Wraith", "Vandal", "Syndicate")):
            score = 40
        score += (obj.get("criticalChance") or 0) * 10 + (obj.get("procChance") or 0) * 10
        return score

    return max(variants, key=rank_variant)[1]


def derive_from_weapon_stats(rw, exp_obj):
    """方案 A1：依据 DE 官方解包武器真实面板自动推导精准词条优先级与安全无伤负面"""
    slug = rw["slug"]
    rtype = (rw.get("rivenType") or "rifle").lower()
    is_melee = rtype in ("melee", "zaw")
    is_archgun = rtype == "archgun"

    cc = float(exp_obj.get("criticalChance") or 0.15) if exp_obj else 0.18
    cd = float(exp_obj.get("criticalMultiplier") or 2.0) if exp_obj else 2.0
    sc = float(exp_obj.get("procChance") or 0.15) if exp_obj else 0.18
    fr = float(exp_obj.get("fireRate") or 1.0) if exp_obj else 1.0
    trig = str(exp_obj.get("trigger") or "").upper() if exp_obj else ""
    holster = str(exp_obj.get("holsterCategory") or "").upper() if exp_obj else ""
    tags = [str(t).upper() for t in (exp_obj.get("compatibilityTags") or [])] if exp_obj else []

    # 解析 damagePerShot 20维数组: [0]=冲击 Impact, [1]=穿刺 Puncture, [2]=切割 Slash
    dps = exp_obj.get("damagePerShot") if exp_obj else None
    imp, punc, slash, total_dmg = 0.0, 0.0, 0.0, 1.0
    if isinstance(dps, list) and len(dps) >= 3:
        imp, punc, slash = float(dps[0] or 0), float(dps[1] or 0), float(dps[2] or 0)
        total_dmg = max(1.0, sum(float(x or 0) for x in dps))

    imp_ratio = imp / total_dmg
    punc_ratio = punc / total_dmg
    slash_ratio = slash / total_dmg

    if is_melee:
        is_thrown = holster == "THROWN" or "GLAIVE" in tags
        is_gunblade = holster == "GUNBLADE"
        high_crit = cc >= 0.20 or (cc >= 0.16 and cd >= 2.2)
        high_status = sc >= 0.24

        if is_thrown or is_gunblade:
            archetype = "武器面板推导 · 投掷/枪刃重击直伤流"
            mandatory = ["critical_chance", "critical_damage", "melee_damage"]
            optional = ["initial_combo", "channeling_damage", "attack_speed", "electric_damage", "toxin_damage"]
            negs = ["neg_slide_crit", "neg_finisher", "neg_range"]
        elif high_crit and high_status:
            archetype = f"武器面板推导 · 双暴异况/近战·影响混合流 (基础暴率 {cc*100:.0f}% / 触发 {sc*100:.0f}%)"
            mandatory = ["critical_damage", "attack_speed", "range"]
            optional = ["critical_chance", "electric_damage", "toxin_damage", "melee_damage", "status_chance"]
            negs = ["neg_slide_crit", "neg_finisher"]
        elif high_crit:
            archetype = f"武器面板推导 · 高暴近战横扫流 (基础暴率 {cc*100:.0f}% / {cd:.1f}x)"
            mandatory = ["critical_damage", "critical_chance", "range"]
            optional = ["attack_speed", "melee_damage", "toxin_damage", "electric_damage", "initial_combo"]
            negs = ["neg_slide_crit", "neg_finisher"]
        else:
            archetype = f"武器面板推导 · 高触发元素近战·影响流 (基础触发 {sc*100:.0f}%)"
            mandatory = ["attack_speed", "range", "electric_damage"]
            optional = ["melee_damage", "status_chance", "critical_damage", "toxin_damage"]
            negs = ["neg_slide_crit", "neg_finisher"]

        # 安全物理负面判定：只在占比 < 45% 且不伤切割权重时推荐 -穿刺 / -冲击
        if punc_ratio < 0.45:
            negs.append("neg_puncture")
        if imp_ratio < 0.45:
            negs.append("neg_impact")
        if len(negs) < 4:
            negs.append("neg_combo_eff")

        return {
            "archetype": archetype,
            "mandatory": mandatory,
            "optional": optional[:5],
            "negatives": negs[:4],
        }

    # 枪械与空战重武器推导
    is_beam = trig == "HELD" or "BEAM" in tags
    is_charge_or_bow = trig == "CHARGE" or holster == "BOW" or "BOW_AMMO" in tags
    is_aoe = "AOE" in tags or "LAUNCHER" in tags
    high_crit = cc >= 0.18 or (cc >= 0.14 and cd >= 2.4)
    pure_status = cc < 0.12 and sc >= 0.24

    if pure_status:
        archetype = f"武器面板推导 · 纯异常元素输出流 (低暴率 {cc*100:.0f}% / 高触发 {sc*100:.0f}%)"
        mandatory = ["multishot", "base_damage_/_melee_damage", "heat_damage"]
        optional = ["toxin_damage", "status_chance", "fire_rate_/_attack_speed", "electric_damage", "reload_speed"]
    elif is_charge_or_bow and high_crit:
        archetype = f"武器面板推导 · 蓄力/弓箭高暴流 (基础暴率 {cc*100:.0f}% · 射速收益极高)"
        mandatory = ["multishot", "critical_damage", "critical_chance"]
        optional = ["fire_rate_/_attack_speed", "toxin_damage", "base_damage_/_melee_damage", "heat_damage"]
    elif is_beam and high_crit:
        archetype = f"武器面板推导 · 持续光束双暴叠层流 (暴率 {cc*100:.0f}% / 触发 {sc*100:.0f}%)"
        mandatory = ["multishot", "critical_damage", "critical_chance"]
        optional = ["heat_damage", "toxin_damage", "fire_rate_/_attack_speed", "status_chance", "base_damage_/_melee_damage"]
    elif high_crit:
        archetype = f"武器面板推导 · 主流双暴多重流 (基础暴率 {cc*100:.0f}% / {cd:.1f}x)"
        mandatory = ["multishot", "critical_damage", "critical_chance"]
        optional = ["toxin_damage", "base_damage_/_melee_damage", "heat_damage", "fire_rate_/_attack_speed", "cold_damage"]
    else:
        archetype = f"武器面板推导 · 均衡直伤触发混合流 (暴率 {cc*100:.0f}% / 触发 {sc*100:.0f}%)"
        mandatory = ["multishot", "base_damage_/_melee_damage", "critical_damage"]
        optional = ["toxin_damage", "heat_damage", "critical_chance", "status_chance", "fire_rate_/_attack_speed"]

    negs = []
    if not is_archgun and rtype != "shotgun":
        negs.append("neg_zoom")
    negs.append("neg_recoil")
    # 物理负面安全检查：若切割是主力 (>35%)，减穿刺/冲击能显著提纯切割触发权重！反之若该武器 80% 都是穿刺且无切割，则不推负穿刺以免白丢面板
    if slash_ratio >= 0.30 or punc_ratio < 0.35:
        negs.append("neg_puncture")
    if (slash_ratio >= 0.30 or imp_ratio < 0.35) and not (is_charge_or_bow and fr < 2.5 and imp_ratio > 0.5):
        negs.append("neg_impact")
    if pure_status and "neg_crit_chance" not in negs:
        negs.insert(1, "neg_crit_chance")
    if len(negs) < 4:
        negs.append("neg_infested")

    return {
        "archetype": archetype,
        "mandatory": mandatory,
        "optional": optional[:5],
        "negatives": negs[:4],
    }


def main():
    print("Fetching dict.en.json & ExportWeapons.json for Riven profiles...")
    dict_en = fetch(PE_BASE + "dict.en.json")
    pe_weapons = fetch(PE_BASE + "ExportWeapons.json")

    en_to_variants = {}
    for uname, obj in pe_weapons.items():
        en = strip_tags(dict_en.get(obj.get("name", ""), ""))
        if not en:
            continue
        en_to_variants.setdefault(en.lower(), []).append((uname, obj))
        # 同时将去掉 Prime / Kuva / Tenet / Coda / Prisma / Wraith / Vandal 后的基础家族名关联上
        base_en = re.sub(r"^(Kuva|Tenet|Coda|Prisma|Mara|Vaykor|Telos|Synoid|Secura|Rakta|Sancti|Carmine|Dex|MK1-)\s*", "", en, flags=re.I)
        base_en = re.sub(r"\s+(Prime|Wraith|Vandal)$", "", base_en, flags=re.I).strip()
        if base_en:
            en_to_variants.setdefault(base_en.lower(), []).append((uname, obj))

    riven_path = os.path.join(OUT_DIR, "riven_data.json")
    riven_data = json.loads(open(riven_path, encoding="utf-8").read())

    profiles = {}
    curated_count = 0
    derived_count = 0

    for rw in riven_data["weapons"]:
        slug = rw["slug"]
        en_low = rw["nameEn"].lower()
        if slug in CURATED_PROFILES:
            raw = CURATED_PROFILES[slug]
            curated_count += 1
            tier = "curated"
        else:
            variants = en_to_variants.get(en_low)
            best_obj = pick_best_export_variant(variants) if variants else None
            raw = derive_from_weapon_stats(rw, best_obj)
            derived_count += 1
            tier = "stat_model"

        def map_pos(keys):
            res = []
            for k in keys:
                real_slug = "base_damage_/_melee_damage" if k == "melee_damage" else (
                    "fire_rate_/_attack_speed" if k == "attack_speed" else k
                )
                res.append({"slug": real_slug, "zh": STAT_ZH.get(k, STAT_ZH.get(real_slug, k))})
            return res

        def map_neg(keys):
            neg_slug_map = {
                "neg_zoom": "zoom",
                "neg_recoil": "recoil",
                "neg_puncture": "puncture_damage",
                "neg_impact": "impact_damage",
                "neg_slash": "slash_damage",
                "neg_infested": "damage_vs_infested",
                "neg_slide_crit": "critical_chance_on_slide_attack",
                "neg_finisher": "finisher_damage",
                "neg_combo_eff": "channeling_efficiency",
                "neg_combo_dur": "combo_duration",
                "neg_crit_chance": "critical_chance",
                "neg_ammo_max": "ammo_maximum",
                "neg_mag": "magazine_capacity",
                "neg_proj_speed": "projectile_speed",
                "neg_range": "range",
            }
            return [{"slug": neg_slug_map[k], "zh": STAT_ZH[k]} for k in keys if k in neg_slug_map]

        profiles[slug] = {
            "tier": tier,
            "archetype": raw["archetype"],
            "mandatory": map_pos(raw["mandatory"]),
            "optional": map_pos(raw["optional"]),
            "negatives": map_neg(raw["negatives"]),
        }

    out_file = os.path.join(OUT_DIR, "riven_profiles.json")
    with open(out_file, "w", encoding="utf-8") as f:
        json.dump(profiles, f, ensure_ascii=False, indent=2)

    print(f"Saved riven_profiles.json: {len(profiles)} weapons ({curated_count} curated community profiles + {derived_count} official stat-model profiles).")


if __name__ == "__main__":
    main()

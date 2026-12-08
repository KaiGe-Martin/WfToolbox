"""补充掉落表未描述的制作、召唤、植物采集、氏族研发、商店直购、集团/NPC 兑换与全量历史遗物关系。"""
import re
from collections import Counter

# 地形与出现条件依据 The Silver Grove；材料名称和数量以 Public Export 为准。
# https://wiki.warframe.com/w/The_Silver_Grove
GROVE = {
    "Nightfall Apothic": ("无赖魅影", "Knave Specter", "SpecterSummonKnaveLokiBlueprint"),
    "Twilight Apothic": ("兰花魅影", "Orphid Specter", "SpecterSummonOrphidSarynBlueprint"),
    "Sunrise Apothic": ("精灵之王魅影", "Feyarch Specter", "SpecterSummonFeyarchOberonBlueprint"),
}
PLANTS = {
    "Dusklight Sarracenia": "谷神星 · Grineer 船坞，在污水池附近寻找",
    "Moonlight Dragonlily": "地球 · Grineer 森林，仅在森林夜间出现",
    "Sunlight Threshcone": "地球 · Grineer 森林，仅在森林白天出现",
    "Moonlight Jadeleaf": "地球 · Grineer 森林，仅在森林夜间出现",
    "Ruk's Claw": "火星 · Grineer 定居点，在墙边和角落寻找",
    "Lunar Pitcher": "月球 · Orokin 月球地形，在容器或瓦砾间寻找",
    "Sunlight Jadeleaf": "地球 · Grineer 森林，仅在森林白天出现",
    "Frostleaf": "Corpus 前哨站，在冰雪悬崖边缘寻找",
    "Vestan Moss": "Grineer 小行星基地，在岩石地面上寻找",
}

PLANT_NODES = {
    "Dusklight Sarracenia": "Ceres / Pallas", "Ruk's Claw": "Mars / Ara",
    "Lunar Pitcher": "Lua / Copernicus", "Frostleaf": "Venus / Venera",
    "Vestan Moss": "Mercury / Elion",
}

SYNDICATE_LOC_ZH = {
    "Steel Meridian": "钢铁防线",
    "Arbiters of Hexis": "均衡仲裁者",
    "Cephalon Suda": "中枢苏达",
    "The Perrin Sequence": "佩兰数列",
    "Red Veil": "血色面纱",
    "New Loka": "新世间",
    "Cephalon Simaris": "中枢 Simaris（中继站圣殿）",
    "Conclave": "武形秘仪（泰辛）",
    "Arbitrations": "仲裁荣誉商店（中继站均衡仲裁者）",
    "Ostron (Hok)": "希图斯 · Hok 铁砧",
    "Ostron (Master Teasonai)": "希图斯 · 蒂索奈大师",
    "Ostron (Old Man Suumbat)": "希图斯 · 老苏巴特",
    "The Quills": "希图斯 · 夜羽（翁可）",
    "Solaris United (Rude Zuud)": "福尔图娜 · 粗鲁的祖德",
    "Solaris United (Legs)": "福尔图娜 · 双腿",
    "Solaris United (The Business)": "福尔图娜 · 商业小子",
    "Solaris United (Smokefinger)": "福尔图娜 · 烟指",
    "Vox Solaris": "福尔图娜 · 索拉里斯之声（Little Duck）",
    "Ventkids": "福尔图娜 · 通风小子（洛奇）",
    "Entrati (Father)": "死灵郡 · 父亲",
    "Entrati (Mother)": "死灵郡 · 母亲",
    "Entrati (Son)": "死灵郡 · 儿子",
    "Entrati (Daughter)": "死灵郡 · 女儿",
    "Entrati (Otak)": "死灵郡 · 奥塔克",
    "Entrati (Grandmother)": "死灵郡 · 祖母",
    "NecraLoid (Loid)": "死灵郡 · 殁世械灵（Loid）",
    "The Holdfasts (Cavalero)": "扎里曼号 · 卡瓦莱罗",
    "The Holdfasts (Hombask)": "扎里曼号 · 霍姆巴斯克",
    "The Holdfasts (Archimedean Yonta)": "扎里曼号 · 学者永塔",
    "The Holdfasts (Quinn)": "扎里曼号 · 奎因",
    "Kahl's Garrison (Chipper)": "漂泊者营地 · 卡尔驻军（切片哥）",
    "Cavia (Bird 3)": "解剖圣所 · 鸟三（科维兽）",
    "The Hex (Eleanor)": "霍瓦尼亚 · 埃莉诺（六人组）",
    "The Hex (Amir)": "霍瓦尼亚 · 阿米尔（六人组）",
    "The Hex (Aoi)": "霍瓦尼亚 · 葵（六人组）",
    "The Hex (Quincy)": "霍瓦尼亚 · 昆西（六人组）",
    "The Hex (Lettie)": "霍瓦尼亚 · 莱蒂（六人组）",
    "The Hex (Arthur)": "霍瓦尼亚 · 亚瑟（六人组）",
}

SYNDICATE_RANK_ZH = {
    "Neutral": "中立",
    "Brave": "勇敢 (1级)", "Valiant": "英勇 (2级)", "Defender": "防卫者 (3级)", "Protector": "守护者 (4级)", "General": "将军 (5级)",
    "Principled": "律己 (1级)", "Authentic": "真挚 (2级)", "Lawful": "守法 (3级)", "Crusader": "十字军 (4级)", "Maxim": "格言 (5级)",
    "Competent": "胜任 (1级)", "Intriguing": "好奇 (2级)", "Intelligent": "聪慧 (3级)", "Genius": "天才 (4级)", "Wise": "智者 (5级)",
    "Associate": "合伙人 (1级)", "Senior Associate": "高级合伙人 (2级)", "Executive": "执行官 (3级)", "Senior Executive": "高级执行官 (4级)", "Partner": "股东 (5级)",
    "Respected": "受敬 (1级)", "Honored": "尊荣 (2级)", "Esteemed": "崇敬 (3级)", "Revered": "敬畏 (4级)", "Exalted": "崇高 (5级)",
    "Humane": "仁慈 (1级)", "Bountiful": "丰饶 (2级)", "Benevolent": "博爱 (3级)", "Pure": "纯净 (4级)", "Flawless": "无瑕 (5级)",
    "Mistral": "微风", "Whirlwind": "旋风", "Tempest": "暴风", "Hurricane": "飓风", "Typhoon": "台风",
    "Instrument": "工具", "Adherent": "信徒", "Proper": "得体", "Trusted": "信赖", "angel": "天使", "Angel": "天使",
}

# 特殊非掉落装备/战甲精确获取渠道映射（覆盖任务赠送、签到里程碑、保底商店兑换、创始人限定等）
SPECIAL_EQUIP_SOURCES = {
    "excalibur prime": ("绝版限定", "创始人礼包限定", "2013 年创始人专属战甲，现已绝版不再产出"),
    "lato prime": ("绝版限定", "创始人礼包限定", "2013 年宗师创始人专属副武器，现已绝版"),
    "skana prime": ("绝版限定", "创始人礼包限定", "2013 年大师创始人专属近战武器，现已绝版"),
    "excalibur umbra": ("主线任务", "系列任务「牺牲」", "推进并完成主线任务「牺牲」后直接获得满级成品"),
    "skiajati": ("主线任务", "系列任务「牺牲」", "推进主线任务「牺牲」随 Excalibur Umbra 一同获得"),
    "nataruk": ("主线任务", "系列任务「新纪之战」", "完成主线任务「新纪之战」自动赠送（附带催化器与专属槽位）"),
    "sirocco": ("主线任务", "系列任务「新纪之战」", "完成主线任务「新纪之战」自动赠送"),
    "rumblejack": ("主线任务", "系列任务「新纪之战」", "完成主线任务「新纪之战」自动赠送"),
    "grimoire": ("主线任务", "系列任务「墙中低语」", "推进主线任务「墙中低语」免费获得"),
    "xoris": ("系列任务", "系列任务「死锁协议」", "任务途中赠送蓝图与全部部件；遗失可在中枢 Simaris 处用声望重购"),
    "broken war": ("主线任务", "系列任务「第二场梦」", "完成任务直接赠送；后续也可通过暗影追猎者掉落蓝图与部件制作"),
    "broken scepter": ("主线任务", "系列任务「内战」", "完成主线任务「内战」自动赠送"),
    "paracesis": ("主线任务", "序章任务「奇美拉序曲」", "观看奇美拉序曲后直接获得心智之殁蓝图（需 1000 杜卡德金币铸造）"),
    "sun & moon": ("主线任务", "系列任务「双衍悖论」", "完成「双衍悖论」系列任务后免费获得蓝图"),
    "azima": ("每日签到", "登录里程碑奖励", "累计登录达 100 / 300 / 500 / 700 天时在里程碑武器池中选择领取"),
    "zenistar": ("每日签到", "登录里程碑奖励", "累计登录达 100 / 300 / 500 / 700 天时在里程碑武器池中选择领取"),
    "zenith": ("每日签到", "登录里程碑奖励", "累计登录达 100 / 300 / 500 / 700 天时在里程碑武器池中选择领取"),
    "sigma & octantis": ("每日签到", "登录里程碑奖励", "累计登录达 300 / 500 / 700 天时在里程碑武器池中选择领取"),
    "citrine": ("保底兑换 / 任务", "火星 · 泰安那通道（镜像防御） / 死灵郡奥塔克", "C 轮概率掉落蓝图与部件，或用任务产出的贝里克/拉尼亚水晶找死灵郡奥塔克直接保底兑换"),
    "voruna": ("保底兑换 / 任务", "月球 · 联结生存（尤瓦尔 / 瑟库拉） / 扎里曼号永塔", "C 轮掉落蓝图与部件，或用月球联结生存产出的鲁亚龙质找扎里曼号学者永塔保底兑换"),
    "kullervo": ("开放世界兑换", "双衍王境 · 酷勒沃的牢房（悲伤/恐惧/愤怒情绪）", "击败酷勒沃获取「酷勒沃的灾祸」，在双衍王境/寝区找阿克里蒂斯直接兑换总图与各部件"),
    "yareli": ("系列任务 / 道场", "系列任务「驭浪者」 + 氏族道场通风小子实验室", "完成福尔图娜「驭浪者」滑板任务获得总图；头部、机体、系统在氏族道场「通风小子拼装实验室」复制蓝图"),
    "styanax": ("集团兑换", "漂泊者营地 · 卡尔驻军（切片哥）", "使用卡尔每周破障任务获得的「存货储备」在切片哥商店直接兑换总图与全部部件"),
    "afentis": ("集团兑换", "漂泊者营地 · 卡尔驻军（切片哥）", "使用卡尔每周破障任务获得的「存货储备」在切片哥商店兑换蓝图"),
    "aergit": ("集团兑换", "漂泊者营地 · 卡尔驻军（切片哥）", "使用「存货储备」在切片哥商店兑换蓝图"),
    "aegrit": ("集团兑换", "漂泊者营地 · 卡尔驻军（切片哥）", "使用「存货储备」在切片哥商店兑换蓝图"),
    "slaytra": ("集团兑换", "漂泊者营地 · 卡尔驻军（切片哥）", "使用「存货储备」在切片哥商店兑换蓝图"),
    "felarx": ("集团兑换", "扎里曼号 · 卡瓦莱罗（坚守者）", "坚守者声望达到「天使」级后，使用声望兑换逐枭蓝图"),
    "innodem": ("集团兑换", "扎里曼号 · 卡瓦莱罗（坚守者）", "坚守者声望提升后，使用声望兑换清刚蓝图"),
    "laetum": ("集团兑换", "扎里曼号 · 卡瓦莱罗（坚守者）", "坚守者声望提升后，使用声望兑换奏凯蓝图"),
    "phenmor": ("集团兑换", "扎里曼号 · 卡瓦莱罗（坚守者）", "坚守者声望提升后，使用声望兑换灵神蓝图"),
    "praedos": ("集团兑换", "扎里曼号 · 卡瓦莱罗（坚守者）", "坚守者声望提升后，使用声望兑换双雄蓝图"),
    "thalys": ("集团兑换", "扎里曼号 / 解剖圣所灵化武器库", "通过对应阵营武器商人兑换蓝图并铸造"),
    "ruvox": ("保底兑换 / 任务", "解剖圣所 · 科维兽中断（Armatus） / Loid", "中断轮次概率掉落，或用任务产出的血管毛细管在解剖圣所 Loid 处保底兑换"),
    "onos": ("保底兑换 / 任务", "解剖圣所 · 科维兽中断（Armatus） / Loid", "中断轮次概率掉落，或用任务产出的血管毛细管在解剖圣所 Loid 处保底兑换"),
    "dante": ("保底兑换 / 任务", "解剖圣所 · 科维兽中断（Armatus） / Loid", "中断轮次概率掉落，或用血管毛细管在解剖圣所 Loid 处保底兑换"),
    "ekhein": ("集团兑换", "解剖圣所 · 鸟三（科维兽）", "科维兽声望提升后，在鸟三处使用声望兑换映声战锤蓝图"),
    "mandonel": ("任务 / 兑换", "解剖圣所赏金与炼金术轮次", "解剖圣所任务轮次与赏金掉落总图及枪管、枪机、枪托"),
    "mausolon": ("成品附赠", "铸造任意殁世机甲（虚空锐将 / 骨骸寡妇）", "完成任意一台殁世机甲铸造并领取时，免费自动附赠一把成品惩戒者重型武器"),
    "morgha": ("集团兑换", "死灵郡 · 殁世械灵（Loid）", "使用殁世械灵声望向 Loid 兑换置灵者蓝图与枪管、枪机、枪托"),
    "cortège": ("集团兑换", "死灵郡 · 殁世械灵（Loid）", "使用殁世械灵声望向 Loid 兑换送葬者蓝图与部件"),
    "cortege": ("集团兑换", "死灵郡 · 殁世械灵（Loid）", "使用殁世械灵声望向 Loid 兑换送葬者蓝图与部件"),
    "ax-52": ("集团兑换", "霍瓦尼亚 (1999) · 昆西 / 六人组声望商店", "在 1999 霍瓦尼亚中央商场找六人组声望商人兑换蓝图（或往期 TennoCon / Baro 返场）"),
    "vesper 77": ("任务 / 兑换", "霍瓦尼亚 (1999) 赏金与六人组商店", "霍瓦尼亚赏金掉落蓝图与部件，或在六人组商人阿米尔/昆西处用声望兑换"),
    "reconifex": ("任务 / 兑换", "霍瓦尼亚 (1999) 赏金与六人组商店", "霍瓦尼亚赏金掉落蓝图与部件，或在六人组商人处用声望兑换"),
    "harmony": ("保底兑换 / 任务", "天王星 · 布鲁图斯（扬升模式） / 水星中继站奥迪斯", "扬升任务掉落蓝图，或用不稳定微粒在中继站奥迪斯处保底兑换（Jade 伴生镰刀）"),
    "evensong": ("保底兑换 / 任务", "天王星 · 布鲁图斯（扬升模式） / 水星中继站奥迪斯", "扬升任务掉落蓝图，或用不稳定微粒在中继站奥迪斯处保底兑换（Jade 伴生弓）"),
    "cantare": ("保底兑换 / 任务", "天王星 · 布鲁图斯（扬升模式） / 水星中继站奥迪斯", "扬升任务掉落蓝图，或用不稳定微粒在中继站奥迪斯处保底兑换（Jade 伴生飞刀）"),
    "jade": ("保底兑换 / 任务", "天王星 · 布鲁图斯（扬升模式） / 水星中继站奥迪斯", "扬升任务掉落部件，或用不稳定微粒在中继站奥迪斯处保底兑换"),
    "dorrclave": ("氏族道场", "氏族道场 · 达伽斯（Dagath）的空阁房间", "在氏族道场建造「达伽斯的空阁」后直接复制怒斩总图与部件蓝图，刷深渊区域获取浮华荆棘铸造"),
    "dagath": ("氏族道场", "氏族道场 · 达伽斯（Dagath）的空阁房间", "在氏族道场建造「达伽斯的空阁」后直接复制总图与部件蓝图，通过集团购买深渊信标刷取浮华荆棘铸造"),
    "rauta": ("开放世界兑换", "双衍王境 · 阿克里蒂斯", "使用双衍王境任务产出的「悲怆箍」在阿克里蒂斯商店兑换锐铁总图与部件"),
    "sampotes": ("双衍王境", "双衍王境 · 洞穴武器柜 / 游戏内商店", "在双衍王境蒂辛洞穴右侧用「悲怆箍」直接解锁三宝聚（主世界铸造厂同步赠送蓝图）"),
    "syam": ("双衍王境", "双衍王境 · 洞穴武器柜", "在双衍王境蒂辛洞穴右侧用「悲怆箍」直接解锁业珀（主世界铸造厂同步赠送蓝图）"),
    "azothane": ("双衍王境", "双衍王境 · 洞穴武器柜", "在双衍王境蒂辛洞穴右侧用「悲怆箍」直接解锁溶灵尊（主世界铸造厂同步赠送蓝图）"),
    "edun": ("双衍王境", "双衍王境 · 洞穴武器柜", "在双衍王境蒂辛洞穴右侧用「悲怆箍」直接解锁雷石祭（主世界铸造厂同步赠送蓝图）"),
    "argo & vel": ("双衍王境", "双衍王境 · 洞穴武器柜", "在双衍王境蒂辛洞穴右侧用「悲怆箍」直接解锁星舟 & 帆（主世界铸造厂同步赠送蓝图）"),
    "cinta": ("双衍王境", "双衍王境 · 谜题（Enigma Gyrum）掉落", "解开双衍王境猫头鹰圆盘谜题，开启谜题宝箱概率掉落遂心总图与弓臂、弓身、弓弦"),
    "gotva prime": ("虚空商人", "虚空商人 Baro Ki'Teer", "在中继站虚空商人 Baro Ki'Teer 到访时使用杜卡德金币与现金兑换成品"),
    "vastilok": ("虚空商人", "虚空商人 Baro Ki'Teer", "在中继站虚空商人 Baro Ki'Teer 到访时使用杜卡德金币与现金兑换成品"),
    "vericres": ("虚空商人", "虚空商人 Baro Ki'Teer", "在中继站虚空商人 Baro Ki'Teer 到访时使用杜卡德金币与现金兑换成品"),
    "vitrica": ("系列任务 / 商店", "午夜电波玻璃匠首领战 / 午夜电波代币商店", "击败玻璃匠虚无使获取蓝图，或在午夜电波代币商店轮换时直接兑换蓝图"),
    "plexus": ("系统自带", "航道星舰（九重天）自带核心模块", "解锁航道星舰或作为船员参与任意九重天任务即可免费使用并获取精通经验"),
    "venari": ("战甲伴生", "装备战甲 Khora 时自动解锁", "铸造并装备 Khora 战甲后自带薇娜丽同伴，随战甲共同升级提供独立精通经验"),
    "venari prime": ("战甲伴生", "装备战甲 Khora Prime 时自动解锁", "铸造并装备 Khora Prime 战甲后自带薇娜丽 Prime 同伴，提供独立精通经验"),
    "mote prism": ("系列任务", "希图斯 · 夜羽（翁可）初次拜访", "完成「萨娅的守夜」与「内战」后，以指挥官形态进入希图斯夜羽密室免费获赠微尘增幅器"),
    "thornbak": ("系列任务", "新手教学系列任务「老师」", "完成 MOD 教学支线任务后直接赠送"),
}


def format_wfcd_syndicate_location(loc_en: str) -> tuple[str, str, str] | None:
    """将 WFCD 的集团/商人 location 翻译为简中 (kind, where, detail_prefix)"""
    if not loc_en:
        return None
    parts = [p.strip() for p in loc_en.split(",", 1)]
    head = parts[0]
    rank = parts[1] if len(parts) > 1 else ""
    zh_head = SYNDICATE_LOC_ZH.get(head)
    if not zh_head:
        for prefix, zh_val in SYNDICATE_LOC_ZH.items():
            if head.startswith(prefix):
                zh_head = zh_val
                break
    if not zh_head:
        return None
    rank_zh = SYNDICATE_RANK_ZH.get(rank, rank)
    detail = f"声望等级：{rank_zh}" if rank_zh else "声望 / 代币商店直接兑换"
    kind = "集团声望兑换" if head in (
        "Steel Meridian", "Arbiters of Hexis", "Cephalon Suda",
        "The Perrin Sequence", "Red Veil", "New Loka", "Conclave", "Cephalon Simaris", "Arbitrations"
    ) else "商人/阵营兑换"
    return kind, zh_head, detail


def add_acquisition(ensure, recipes, names, mastery_list=None, wfcd_bundles=None, relic_data=None):
    def row(owner, kind, where, detail, target=None, score=110):
        item = ensure(owner)
        if not item:
            return
        source = dict(kind=kind, where=where, detail=detail, sortScore=score)
        if target:
            source["target"] = target
        item["sources"].append(source)

    for plant, habitat in PLANTS.items():
        row(plant, "采集", habitat, "靠近植物，按住互动键采集。")
        node = PLANT_NODES.get(plant, "Earth / Mantle")
        row(plant, "采集节点", ensure(node)["nameZh"], "进入任务后按上述地形寻找植物。", node)
    row("Mimic", "出现地点", "面纱比邻星域 · Sentient 异常点", "登上 Sentient 战舰寻找。拟态者也会在「牺牲」任务中出现。")
    row("Kuva Jester", "出现地点", "赤毒虹吸器", "赤毒小丑会随赤毒守卫出现，也可在赤毒要塞的赤毒生存任务遇到。")
    quest = "The Silver Grove"
    row(quest, "任务", "中继站 · 新世间", "段位达到 7 并完成「第二场梦」后，找新世间首领接取任务。")
    row(quest, "祭坛", "地球 · Grineer 森林", "任务完成后，在森林任务中找到林间祭坛，从装备栏使用对应药剂召唤魅影。")
    special = {}
    for potion, (specter_zh, specter, recipe) in GROVE.items():
        ensure(specter)["nameZh"] = specter_zh
        row(specter, "召唤", ensure(potion)["nameZh"], "将药剂放进装备栏，在地球森林的祭坛使用。", potion)
        row(specter, "掉落条件", ensure(quest)["nameZh"], "先完成此系列任务，再回到祭坛召唤并击败魅影。", quest)
        row(potion, "蓝图来源", ensure(quest)["nameZh"], "推进任务可取得可重复使用的药剂蓝图。", quest)
        special[recipe] = potion

    # 构建配方索引：既记录铸造材料，也识别氏族实验室路径与商店现金蓝图
    counts = Counter(r.get("resultType") for r in recipes.values())
    recipe_by_result = {}
    for key, recipe in recipes.items():
        rt = recipe.get("resultType")
        if rt:
            recipe_by_result.setdefault(rt, []).append((key, recipe))

        potion = special.get(key.rsplit("/", 1)[-1])
        result = names.get(rt)
        if not potion and (not result or recipe.get("codexSecret") or recipe.get("excludeFromCodex") or counts[rt] != 1):
            continue
        owner = potion or result[0]
        entry = ensure(owner)
        if result and not potion:
            entry["nameZh"] = result[1]

        # 识别氏族道场实验室蓝图路径
        if "/ClanTech/Bio/" in key:
            row(owner, "氏族道场", "氏族道场 · 生物实验室", "在生物实验室完成研发后，花费现金复制蓝图", score=115)
        elif "/ClanTech/Chem/" in key:
            row(owner, "氏族道场", "氏族道场 · 化学实验室", "在化学实验室完成研发后，花费现金复制蓝图", score=115)
        elif "/ClanTech/Energy/" in key:
            row(owner, "氏族道场", "氏族道场 · 能量实验室", "在能量实验室完成研发后，花费现金复制蓝图", score=115)
        elif "/ClanTech/Tenno/" in key or "/Research/Tenno" in key:
            row(owner, "氏族道场", "氏族道场 · 天诺实验室", "在天诺实验室完成研发后，花费现金复制蓝图", score=115)
        elif not recipe.get("excludeFromMarket") and recipe.get("creditsCost"):
            row(owner, "商店蓝图", "游戏内商店（飞船市场台）", f"直接购买蓝图：{recipe['creditsCost']:,} 现金", score=112)

        ingredients = recipe.get("ingredients") or []
        if not ingredients or any(i.get("ItemType") not in names or i.get("ItemCount", 0) < 1 for i in ingredients):
            continue
        cost = recipe.get("buildPrice", 0)
        if cost:
            row(owner, "制作费用", "铸造厂", f"{cost:,} 现金", score=95)
        for ingredient in ingredients:
            name, zh = names[ingredient["ItemType"]]
            row(owner, "制作材料", zh, f"×{ingredient['ItemCount']}", name, score=90)

    # ==================== P2: WFCD 强化卡、集团商店、赋能与商店价格补全 ====================
    wfcd_by_en = {}
    if wfcd_bundles:
        for category_name, items in wfcd_bundles.items():
            for w_item in items:
                en_name = (w_item.get("name") or "").strip()
                if not en_name or en_name.startswith("Riven ") or " Riven Mod" in en_name:
                    continue
                wfcd_by_en[en_name.lower()] = w_item

                # 提取 WFCD 中的集团/NPC 兑换掉落（如 211 张技能强化卡、集团武器、双衍/扎里曼赋能等）
                for d in (w_item.get("drops") or []):
                    loc = (d.get("location") or "").strip()
                    syn_info = format_wfcd_syndicate_location(loc)
                    if syn_info:
                        s_kind, s_where, s_detail = syn_info
                        row(en_name, s_kind, s_where, s_detail, score=115)
                    elif loc.startswith("Duviri"):
                        it_entry = ensure(en_name)
                        if it_entry and not any("双衍王境" in s["where"] for s in it_entry["sources"]):
                            ch = d.get("chance")
                            ch_txt = f"{round(float(ch) * (100 if float(ch) <= 1 else 1), 2)}%" if ch else "轮次/传送门掉落"
                            sp_tag = "（钢铁之路无尽回廊 / 额外地穴传送门）" if "Hard" in loc or "Steel Path" in loc else "（双衍王境无尽回廊 / 体验）"
                            row(en_name, "双衍王境", f"双衍王境 · 地穴与阿克里蒂斯{sp_tag}", ch_txt, score=85)

                # 若 WFCD 标记了 bpCost（商店现金蓝图）或道场特征且该物品目前没有任何获取途径，补上蓝图购买说明
                bp_cost = w_item.get("bpCost")
                if bp_cost and category_name in ("Primary", "Secondary", "Melee", "Warframes", "Sentinels", "Arch-Gun", "Arch-Melee", "Archwing"):
                    cur = ensure(en_name)
                    if cur and not any(s["kind"] in ("商店蓝图", "氏族道场", "虚空遗物", "敌人掉落", "任务轮次", "任务结算", "开放世界赏金") for s in cur["sources"]):
                        wikia_url = w_item.get("wikiaUrl") or ""
                        # 区分商店直购蓝图与道场复制蓝图
                        is_dojo = any(t in (w_item.get("tags") or []) for t in ("clantech", "dojo")) or "Clan" in (w_item.get("description") or "")
                        if is_dojo:
                            row(en_name, "氏族道场", "氏族道场实验室研发", f"复制蓝图费用：{int(bp_cost):,} 现金", score=108)
                        else:
                            row(en_name, "商店蓝图", "游戏内商店 / 氏族道场实验室", f"蓝图价格：{int(bp_cost):,} 现金", score=105)

    # ==================== P1: 100% 兜底补齐全量 935 件可精通装备的获取途径 ====================
    if mastery_list:
        for m in mastery_list:
            en = m["nameEn"]
            zh = m["nameZh"]
            uname = m["uniqueName"]
            entry = ensure(en)
            if not entry:
                continue
            entry["nameZh"] = zh

            low_en = en.lower()
            # 1. 优先写入精修特殊渠道表
            if low_en in SPECIAL_EQUIP_SOURCES:
                sk, sw, sd = SPECIAL_EQUIP_SOURCES[low_en]
                row(en, sk, sw, sd, score=120)

            # 若已有有效产出渠道则跳过通用规则推导
            if any(s["kind"] not in ("制作费用", "制作材料") for s in entry["sources"]):
                continue

            # 2. 按游戏内部路径 / 装备前缀精确推导获取方式
            if "/KuvaLich/" in uname or en.startswith("Kuva ") or zh.startswith("赤毒·"):
                if en == "Kuva Grattler" or en == "Kuva Ayanga" or "Heavy" in uname:
                    row(en, "对手系统", "赤毒玄骸（Kuva Lich）击杀战利品", "在土星卡西尼（Cassini）等 20+ 级 Grineer 节点处决赤毒幼体生成玄骸，破译安魂密语并在土星比邻星域对决击杀后直接在铸造厂领取成品", score=118)
                else:
                    row(en, "对手系统", "赤毒玄骸（Kuva Lich）击杀战利品", "在 20+ 级 Grineer 任务（推荐土星 Cassini 捕获）处决赤毒幼体生成对应武器玄骸，使用安魂 MOD 破译并在土星比邻星域击杀后领取成品", score=118)
            elif "/BoardExec/" in uname or "CrpBriefcase" in uname or en.startswith("Tenet ") or zh.startswith("信条·"):
                if en in ("Tenet Exec", "Tenet Grigori", "Tenet Livia", "Tenet Ferrox", "Tenet Agendus"):
                    row(en, "商人/阵营兑换", "中继站 · 佩兰数列（Ergo Glast）", "使用九重天虚空风暴产出的「堕落全息密钥 ×40」在任意中继站佩兰数列房间向 Ergo Glast 直接兑换（每 4 天轮换属性加成）", score=118)
                else:
                    row(en, "对手系统", "帕尔沃斯姐妹（Sisters of Parvos）击杀战利品", "在 Corpus 战舰地图投入顶冠金币进入格拉努虚空达 1 阶以上，返回后处决候选人生成帕尔沃斯姐妹，破译并在海王星比邻星域击杀后领取成品", score=118)
            elif "/InfestedLich/" in uname or en.startswith("Coda ") or "Coda " in en or zh.startswith("终幕·"):
                row(en, "对手系统", "科腐者双尾（Technocyte Coda）兑换", "在霍瓦尼亚 (1999) 任务拾取杀毒芯片生成科腐者对手，在地球比邻星域完成终局演唱会击败后获取「活体心脏电池」，前往霍瓦尼亚商场找埃莉诺（Eleanor）直接兑换成品武器", score=118)
            elif "/MK1Series/" in uname or en.startswith("MK1-") or en in ("Braton", "Lato", "Aklato", "Strun", "Lex", "Sicarus"):
                row(en, "商店直购", "游戏内商店（飞船市场台）", "无需蓝图铸造，直接在商店花费现金（15,000 ~ 50,000 现金）购买现成武器即买即用", score=118)
            elif "/Syndicates/SteelMeridian/" in uname or en.startswith("Vaykor "):
                row(en, "集团声望兑换", "钢铁防线（将军 5级）", "消耗 100,000 ~ 125,000 钢铁防线声望直接兑换成品（未满 1 级且未插极化的空枪支持玩家间交易）", score=118)
            elif "/Syndicates/ArbitersOfHexis/" in uname or en.startswith("Telos "):
                row(en, "集团声望兑换", "均衡仲裁者（格言 5级）", "消耗 100,000 ~ 125,000 均衡仲裁者声望直接兑换成品（支持玩家间交易）", score=118)
            elif "/Syndicates/CephalonSuda/" in uname or en.startswith("Synoid "):
                row(en, "集团声望兑换", "中枢苏达（智者 5级）", "消耗 100,000 ~ 125,000 中枢苏达声望直接兑换成品（支持玩家间交易）", score=118)
            elif "/Syndicates/PerrinSequence/" in uname or en.startswith("Secura "):
                row(en, "集团声望兑换", "佩兰数列（股东 5级）", "消耗 100,000 ~ 125,000 佩兰数列声望直接兑换成品（支持玩家间交易）", score=118)
            elif "/Syndicates/RedVeil/" in uname or en.startswith("Rakta "):
                row(en, "集团声望兑换", "血色面纱（崇高 5级）", "消耗 100,000 ~ 125,000 血色面纱声望直接兑换成品（支持玩家间交易）", score=118)
            elif "/Syndicates/NewLoka/" in uname or en.startswith("Sancti "):
                row(en, "集团声望兑换", "新世间（无瑕 5级）", "消耗 100,000 ~ 125,000 新世间声望直接兑换成品（支持玩家间交易）", score=118)
            elif "/VoidTrader/" in uname or en.startswith("Prisma ") or en.startswith("Mara ") or zh.startswith("棱晶"):
                row(en, "虚空商人", "虚空商人 Baro Ki'Teer", "每两周周五至周日到访中继站时，使用杜卡德金币与现金直接购买成品（未升级空武器支持玩家间交易）", score=118)
            elif en.startswith("Dex ") or "/Dex" in uname:
                row(en, "周年活动", "星际战甲周年庆典警报活动", "每年 3~4 月周年庆期间完成限时纪念警报免费赠送（自带武器槽位与奥罗金催化剂）", score=118)
            elif en.endswith(" Wraith") or en.endswith(" Vandal") or zh.endswith("·亡魂") or zh.endswith("·破坏者"):
                if en == "Opticor Vandal":
                    row(en, "限时活动", "金星 · 奥布山谷「热美亚裂缝」常驻活动", "累计封印 100 分热美亚裂缝直接赠送成品（自带槽位与催化剂）", score=118)
                elif en == "Ignis Wraith":
                    row(en, "氏族道场", "氏族道场 · 化学实验室（氏族等级 ≥10）", "在达到 10 级的氏族化学实验室直接花费现金复制蓝图，或在中继站虚空商人/星舰任务获取", score=118)
                elif en in ("Braton Vandal", "Lato Vandal"):
                    row(en, "任务轮次", "精英圣殿突袭（ESO）轮次奖励", "中枢 Simaris 精英圣殿突袭 A/B/C 轮次稀有掉落总图与各部件（可交易）", score=118)
                elif en == "Glaxion Vandal" or en == "Spectra Vandal":
                    row(en, "航道星舰", "航道星舰（九重天）Corpus 比邻星域兴趣点目标", "完成面纱/冥王星/海王星比邻星域废弃战舰或主要设施目标概率掉落总图与部件", score=115)
                else:
                    row(en, "派系入侵 / 虚空商人", "星图派系入侵任务奖励 / 虚空商人 Baro Ki'Teer", "完成 Grineer 或 Corpus 入侵支援满 3 次获取对应亡魂/破坏者部件与蓝图，或通过虚空商人及玩家市场交易获取", score=115)
            elif "/ZanukaPets/" in uname:
                row(en, "对手系统 / 模块组装", "帕尔沃斯姐妹击杀赠品 / 福尔图娜「双腿（Legs）」", "击败或感化帕尔沃斯姐妹会直接获赠一只完整猎犬与猎犬蓝图；集齐部件后找福尔图娜的双腿组装，满级镀金后提供精通经验", score=116)
            elif "/MoaPets/" in uname:
                row(en, "模块组装", "福尔图娜 · 双腿（Legs）", "使用索拉里斯联盟声望兑换恐鸟型号（头部）与核心/陀螺仪/脚架蓝图，铸造后找福尔图娜的双腿组装，满级镀金后提供精通经验", score=116)
            elif "PredatorKubrow" in uname or "InfestedCatbrow" in uname:
                row(en, "保育复活", "火卫二 · 魔胎之境（死灵郡「儿子」）", "在魔胎之境麻醉捕获对应受伤的扑猎达赛或狐帕菲拉亚种，使用抗原与诱变剂在死灵郡「儿子」处复活，满级镀金后提供精通经验", score=116)
            elif "/KubrowPet/" in uname:
                if "Charger" in uname:
                    row(en, "孵化培育", "飞船孵化器（感染 Helminth 囊肿）", "获得库狛蛋与孵化器动力核心后，在战甲颈部粉色囊肿成熟（7天）时选择「排干囊肿」孵化出 Helminth 疾冲者", score=116)
                else:
                    row(en, "孵化培育", "飞船孵化器（地球野生库狛巢穴掉落库狛蛋）", "破坏地球森林地图的野生库狛巢穴获取库狛蛋，在飞船孵化器随机孵化（或使用对应亚种基因印记定向孵化）", score=116)
            elif "/CatbrowPet/" in uname:
                if "Vampire" in uname:
                    row(en, "孵化培育", "飞船孵化器（夜灵平野夜晚噬血型库娃印记）", "携带任意库娃在夜晚进入夜灵平野被野生噬血型库娃咬伤后提取 2 份噬血印记，配合 10 个库娃遗传密码孵化", score=116)
                else:
                    row(en, "孵化培育", "飞船孵化器（火卫二遗迹扫描野生库娃获取遗传密码）", "在火卫二常规任务（非魔胎之境）扫描隐身的野生库娃收集 10 个「库娃遗传密码」，在飞船孵化器培育", score=116)
            elif "/InfKitGun/" in uname or "/Modular" in uname:
                row(en, "模块组装", "福尔图娜（祖德） / 死灵郡（父亲） / 希图斯（Hok）", "使用开放世界集团声望兑换对应枪膛/击锤（主部件决定精通经验）蓝图，铸造后组装并在 30 级后镀金获取精通经验", score=115)
            elif "/SentinelWeapons/" in uname:
                if "Prime" in en:
                    base_sent = en.replace(" Prime", "")
                    row(en, "守护伴生", "铸造对应 Prime 守护时自动附赠", "收集对应 Prime 守护（如赫利俄斯/载具/死亡魔方/守护者/鹦鹉螺 Prime）遗物部件并在铸造厂领取守护时同步获得该守护武器", score=116)
                else:
                    row(en, "守护伴生", "铸造对应常规守护时自动附赠", "在游戏商店或氏族道场购买守护蓝图（100,000 现金）并铸造领取守护时，免费自带该守护专属武器", score=116)
            elif "/Sentinels/" in uname:
                row(en, "商店 / 航道星舰", "游戏内商店 / 氏族道场实验室 / 比邻星域", "在商店花费 100,000 现金购买守护设计图（鹦鹉螺来自海王星比邻星域冰矿点，赫利俄斯/巨浪来自道场实验室）", score=114)
            elif "Prime" in en:
                row(en, "虚空遗物 / Prime 重生", "开启对应纪元虚空遗物或瓦奇娅御品阿耶兑换", "总图与各部件产出自虚空遗物（若当前已入库，可等待中继站/商店瓦奇娅「Prime 重生」轮换，或通过 Warframe.Market 向玩家购买整套）", score=114)
            else:
                # 尝试检查是否有对应配方
                recs = recipe_by_result.get(uname) or []
                added = False
                for r_key, r_obj in recs:
                    if r_obj.get("creditsCost") and not r_obj.get("excludeFromMarket"):
                        row(en, "商店蓝图", "游戏内商店（飞船市场台）", f"直接购买蓝图：{r_obj['creditsCost']:,} 现金", score=112)
                        added = True
                        break
                if not added:
                    w_hit = wfcd_by_en.get(low_en)
                    if w_hit and w_hit.get("marketCost") and not w_hit.get("bpCost"):
                        row(en, "游戏商店 / 任务", "具体新版本节点保底商店或游戏内市场", f"任务节点产出蓝图，或商店直接购买（{w_hit['marketCost']} 白金）", score=102)
                    else:
                        row(en, "铸造 / 活动商店", "对应版本星图节点保底兑换 / 氏族道场研发", "可通过对应版本军械商人保底材料兑换、氏族道场实验室复制蓝图或点击右上角查看灰机 Wiki 详细流程", score=100)

    # ==================== P3: 补齐全量 800+ 历史/入库/出库遗物词条 ====================
    if relic_data:
        era_zh_map = {"Lith": "古纪", "Meso": "前纪", "Neo": "中纪", "Axi": "后纪", "Requiem": "安魂", "Vanguard": "先锋"}
        for era_en, codes in relic_data.items():
            if not isinstance(codes, dict):
                continue
            ez = era_zh_map.get(era_en, era_en)
            for code, robj in codes.items():
                if not isinstance(robj, dict):
                    continue
                relic_en = f"{era_en} {code} Relic"
                relic_zh = f"{ez} {code} 遗物"
                r_entry = ensure(relic_en)
                if not r_entry:
                    continue
                r_entry["nameZh"] = relic_zh
                vaulted = bool(robj.get("vaulted"))

                if vaulted and not any(s["kind"] in ("任务轮次", "任务结算", "开放世界赏金", "入库状态") for s in r_entry["sources"]):
                    row(relic_en, "入库状态", "宝库已入库（当前星图不直接掉落）", "可通过瓦奇娅「Prime 重生」使用阿耶精华兑换，或通过 Warframe.Market 与玩家交易获取", score=125)

                for slot, ch_intact, ch_rad, r_zh in [
                    ("rare1", 2, 10, "金/稀有"),
                    ("uncommon1", 11, 20, "银/罕见"),
                    ("uncommon2", 11, 20, "银/罕见"),
                    ("common1", 25.33, 16.67, "铜/常见"),
                    ("common2", 25.33, 16.67, "铜/常见"),
                    ("common3", 25.33, 16.67, "铜/常见"),
                ]:
                    p_en = robj.get(slot)
                    if not p_en:
                        continue
                    p_entry = ensure(p_en)
                    p_zh = p_entry["nameZh"] if p_entry else p_en
                    row(
                        relic_en,
                        "内含奖励",
                        p_zh,
                        f"{r_zh}（完整 {ch_intact}% / 光辉 {ch_rad}%）",
                        target=p_en,
                        score=20 + ch_rad if not vaulted else 10 + ch_rad,
                    )

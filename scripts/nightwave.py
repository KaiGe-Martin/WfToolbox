"""午夜电波代币商店的常驻商品与轮换池，不代表当周库存。
来源 https://wiki.warframe.com/w/Nightwave/Offerings
"""

STORE = "Nightwave Cred Offerings"
OFFERS = [
    ("光环 MOD", "20 代币", [
        ("Corrosive Projection", "腐蚀投射"),
        ("Dead Eye", "死亡之眼"),
        ("Dreamer's Bond", "梦者羁绊"),
        ("Emp Aura", "电磁脉冲场"),
        ("Enemy Radar", "侦敌雷达"),
        ("Energy Siphon", "能量虹吸"),
        ("Holster Amp", "切换增幅"),
        ("Infested Impedance", "感染者阻抗"),
        ("Loot Detector", "战利品探测器"),
        ("Physique", "体魄"),
        ("Pistol Scavenger", "手枪弹药搜集者"),
        ("Rejuvenation", "返老还童"),
        ("Rifle Amp", "步枪增幅"),
        ("Rifle Scavenger", "步枪弹药搜集者"),
        ("Shield Disruption", "护盾瓦解"),
        ("Shotgun Scavenger", "霰弹枪弹药搜集者"),
        ("Sniper Scavenger", "狙击枪弹药搜集者"),
        ("Sprint Boost", "冲刺提升"),
        ("Steel Charge", "钢铁充能"),
    ]),
    ("常驻资源", "15 代币 / 5 个", [
        ("Nitain Extract", "泥炭萃取物"),
    ]),
    ("常驻资源", "50 代币 / 10,000 赤毒", [
        ("Kuva", "赤毒"),
    ]),
    ("常驻成品", "75 代币", [
        ("Orokin Catalyst", "奥罗金催化剂"),
        ("Orokin Reactor", "奥罗金反应堆"),
    ]),
    ("常驻蓝图", "25 代币", [
        ("Vauban Chassis", "Vauban 机体"),
        ("Vauban Neuroptics", "Vauban 头部神经光元"),
        ("Vauban Systems", "Vauban 系统"),
    ]),
    ("常驻蓝图", "35 代币", [
        ("Nightwave", "午夜电波"),
        ("Nightwave Avionics", "午夜电波飞航系统"),
        ("Nightwave Engines", "午夜电波引擎"),
        ("Nightwave Fuselage", "午夜电波机身"),
    ]),
    ("召唤道具", "50 代币", [("Wolf Beacon", "狼之信标")]),
    ("武器蓝图", "50 代币", [
        ("Ceramic Dagger", "陶瓷匕首"),
        ("Dark Dagger", "暗黑匕首"),
        ("Dark Sword", "暗黑长剑"),
        ("Glaive", "战刃"),
        ("Heat Dagger", "烈焰匕首"),
        ("Heat Sword", "烈焰长剑"),
        ("Jaw Sword", "蛇颚刀"),
        ("Pangolin Sword", "鲮鲤剑"),
        ("Plasma Sword", "等离子长剑"),
    ]),
    ("战甲强化", "20 代币", [
        ("Deceptive Bond", "虚伪连结"),
        ("Purging Slash", "净化斩"),
        ("Purifying Flames", "净化烈焰"),
        ("Power Of Three", "三幂之力"),
        ("Prism Guard", "棱镜护卫"),
        ("Recharge Barrier", "充能电幕"),
        ("Rumbled", "轰隆石者"),
        ("Singularity", "奇异点"),
    ]),
    ("武器强化", "20 代币", [
        ("Ambush Optics", "伏击光子"),
        ("Biotic Rounds", "生化弹药"),
        ("Brain Storm", "头脑风暴"),
        ("Bursting Mass", "爆发质量"),
        ("Clip Delegation", "弹能过继"),
        ("Critical Mutation", "关键突变"),
        ("Critical Precision", "致命精准"),
        ("Combat Reload", "战斗装填"),
        ("Deadly Maneuvers", "致命机动"),
        ("Directed Convergence", "定向汇聚"),
        ("Dizzying Rounds", "晕眩弹药"),
        ("Double Tap", "双重连击"),
        ("Efficient Beams", "高效光束"),
        ("Exposing Harpoon", "暴露鱼叉"),
        ("Eximus Advantage", "卓越者优势"),
        ("Focused Acceleration", "聚焦加速"),
        ("Leaded Gas", "毒气铅弹"),
        ("Metamorphic Magazine", "异变弹匣"),
        ("Meticulous Aim", "细心瞄准"),
        ("Napalm Grenades", "凝固汽油榴弹"),
        ("Photon Overcharge", "光子过载"),
        ("Precision Strike", "精准打击"),
        ("Range Advantage", "优势距离"),
        ("Sentient Barrage", "Sentient 猛攻"),
        ("Sentient Surge", "Sentient 涌现"),
        ("Shrapnel Rounds", "破片弹头"),
        ("Skull Shots", "头颅射击"),
        ("Spring-Loaded Broadhead", "簧压猎箭"),
        ("Vile Discharge", "邪恶释放"),
        ("Volatile Variant", "易爆变体"),
        ("Wild Frenzy", "猛烈发狂"),
    ]),
]


def add_nightwave(entries):
    by_name = {item["nameEn"].casefold(): item for item in entries}
    store = by_name.get(STORE.casefold())
    if store is None:
        store = {"nameEn": STORE, "nameZh": "午夜电波商店",
                 "aliases": ["午夜电波代币商店", "诺拉商店", "电波商店", "Nightwave Offerings", "Cred Offerings"]}
        entries.append(store)
    store["sources"] = [
        dict(kind="兑换入口", where="星图 → 午夜电波 → 代币商店", detail="使用当期代币"),
        dict(kind="轮换说明", where="部分商品每周轮换，实际库存见游戏内商店", detail="常见兑换物品"),
    ]
    for group, price, items in OFFERS:
        for en, zh in items:
            item = by_name.get(en.casefold())
            if item is None:
                item = {"nameEn": en, "nameZh": zh, "sources": []}
                entries.append(item)
            blueprint = group.endswith("蓝图")
            name = item["nameZh"] + (" 蓝图" if blueprint else "")
            store["sources"].append(dict(kind=group, where=name, detail=price, target=item["nameEn"]))
            kind = "常驻兑换" if group.startswith("常驻") else "轮换兑换"
            detail = price
            if blueprint:
                detail = "蓝图 · " + price
            elif group == "常驻成品":
                detail = "成品 · " + price
            row = dict(kind=kind, where=store["nameZh"], detail=detail, target=STORE)
            item["sources"] = [row] + [s for s in item["sources"] if s.get("target") != STORE]

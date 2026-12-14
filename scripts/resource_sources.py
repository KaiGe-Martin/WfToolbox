"""星图常规资源池不在任务轮次掉落表里，单独维护。"""
# https://wiki.warframe.com/w/Resources#Resources_By_Planet
# https://wiki.warframe.com/w/Argon_Crystal
# https://www.warframe.com/en/guides/quest-guide/rising-tide
REGIONS = {
    'Alloy Plate': ('合金板', '金星、火卫一、谷神星、木星、冥王星、赛德娜、扎里曼号'),
    'Ferrite': ('铁氧体', '水星、地球、月球、海王星、虚空、扎里曼号'),
    'Nano Spores': ('纳米孢子', '火卫二、土星、海王星、阋神星'),
    'Salvage': ('回收金属', '火星、木星、赛德娜、赤毒要塞'),
    'Circuits': ('电路', '金星、谷神星、赤毒要塞'),
    'Hexenon': ('六醇燃剂', '木星'),
    'Plastids': ('生物质', '火卫一、土星、天王星、冥王星、阋神星'),
    'Polymer Bundle': ('聚合物束', '水星、金星、天王星'),
    'Rubedo': ('红化结晶', '地球、月球、火卫一、欧罗巴、冥王星、赛德娜、虚空'),
    'Voidgel Orb': ('虚空胶丸', '扎里曼号'),
    'Argon Crystal': ('氩结晶', '虚空'),
    'Control Module': ('控制模块', '欧罗巴、海王星、虚空'),
    'Gallium': ('镓', '火星、天王星'),
    'Morphics': ('非晶态合金', '水星、火星、火卫一、欧罗巴、冥王星'),
    'Neural Sensors': ('神经传感器', '木星、赤毒要塞'),
    'Neurodes': ('神经元', '地球、月球、火卫二、阋神星'),
    'Orokin Cell': ('奥罗金电池', '谷神星、土星、火卫二'),
    'Detonite Ampule': ('爆燃安瓿', '水星、地球、月球、谷神星、土星、天王星、赛德娜、赤毒要塞'),
    'Fieldron Sample': ('电磁力场装置样本', '金星、火星、木星、欧罗巴、海王星、冥王星'),
    'Mutagen Sample': ('样本突变原', '火卫二、阋神星'),
}

TIPS = {
    'Argon Crystal': '击杀敌人、打开容器或打碎氩伟晶岩。其他地区的储藏箱属于额外奖励',
    'Neural Sensors': '击杀敌人、破坏神经阵列，或在木星 Themisto 击败 阿拉德 V',
    'Orokin Cell': '寻找电池阵列，或在谷神星 Gabii、土星 Helene 刷怪',
    'Plastids': '可在天王星 Ophelia 或土星 Piscinas 生存任务刷取',
    'Ferrite': '可在虚空 Ani 或 Mot 生存任务刷取',
    'Nano Spores': '可在火卫二 Terrorem 生存或阋神星 Akkad 防御任务刷取',
    'Polymer Bundle': '可在天王星 Ophelia 或 Assur 生存任务刷取',
    'Mutagen Sample': '可在火卫二 Terrorem 生存任务刷取',
}

SPECIAL = {
    'Detonite Injector': ('爆燃喷射器', '入侵任务 · 战斗报酬', '选择提供此物品的一方完成 3 次任务，或在氏族道场化学实验室复制蓝图'),
    'Fieldron': ('电磁力场装置', '入侵任务 · 战斗报酬', '选择提供此物品的一方完成 3 次任务，或在氏族道场能源实验室复制蓝图'),
    'Mutagen Mass': ('突变原聚合物', '入侵任务 · 战斗报酬', '选择提供此物品的一方完成 3 次任务，或在氏族道场生物实验室复制蓝图'),
    'Tellurium': ('碲', '曲翼任务、天王星水下实验室、赤毒要塞', '击杀敌人有机会获得，可前往天王星 Ophelia'),
    'Cryotic': ('永冻晶矿', '挖掘任务', '保护挖掘机并供能，每台完整挖掘可获得 100 个'),
    'Oxium': ('奥席金属', 'Corpus 任务 · 奥席金属鱼鹰', '在鱼鹰自爆前将其击毁'),
    'Entrati Lanthorn': ('英择谛灯笼', '扎里曼号、火卫二圣所解剖室', '打开容器或击杀敌人，也可完成相关赏金'),
    'Stela': ('虚空石块', '火卫二 · 圣所解剖室', '破坏石棺或击杀喃喃者'),
    'Entrati Obols': ('英择谛硬币', '火卫二 · 圣所解剖室', '击杀敌人或打开容器'),
    'Necracoil': ('殁世线圈', '火卫二 · 圣所解剖室', '击杀敌人或打开容器'),
    'Void Traces': ('虚空光体', '虚空裂缝、虚空风暴', '收集 10 个反应物，不装备遗物也可获得'),
    'Thrax Plasm': ('凶魂浆质', '扎里曼号 · 虚空覆涌等任务', '击败凶魂单位'),
    'Lua Thrax Plasm': ('月球凶魂浆质', '月球 · 联结生存', '在 Yuvarium 或 Circulus 完成轮次并击败凶魂单位'),
    'Carbides': ('碳化物', '航道星舰、谷神星造船厂', '可在谷神星 Seimeni 击杀 Grineer 卓越者'),
    'Cubic Diodes': ('立方二极管', '航道星舰、欧罗巴冰原', '可在欧罗巴 Larzac 击杀 Corpus 卓越者'),
    'Titanium': ('钛', '航道星舰 · 比邻星域', '摧毁太空中的小行星和资源容器'),
    'Ticor Plate': ('钛核甲片', '航道星舰 · 比邻星域', '摧毁敌舰并收集掉落物'),
    'Corrupted Holokey': ('堕落全息密钥', '航道星舰 · 虚空风暴', '完成虚空风暴有机会获得，也可通过击败帕尔沃斯的姐妹获得'),
    'Steel Essence': ('钢铁精华', '钢铁之路', '击败追随者或完成每日钢铁之路突袭任务'),
    'Riven Sliver': ('裂罅碎块', '卓越者、安魂遗物', '击杀高等级卓越者有机会掉落，也可开启安魂遗物'),
}

def add_resources(entries):
    index = {item['nameEn']: item for item in entries}
    for en, (zh, where, *tip) in {**REGIONS, **SPECIAL}.items():
        if en not in index:
            index[en] = {'nameZh': zh, 'nameEn': en, 'sources': []}
            entries.append(index[en])
        item = index[en]
        item['category'] = '资源与杂项'
        sources = item['sources']
        recipe = [s for s in sources if s['kind'] in ('制作费用', '制作材料')]
        if recipe and en + ' Blueprint' not in index:
            entries.append({'nameZh': zh + ' 蓝图', 'nameEn': en + ' Blueprint',
                            'category': '装备与蓝图', 'aliases': [zh + '蓝图'], 'sources': recipe})
        detail = tip[0] if tip else TIPS.get(en, '在对应区域击杀敌人或搜寻资源容器')
        item['sources'] = [{'kind': '星图资源' if en in REGIONS else '主要来源',
                            'where': where, 'detail': detail}]
        for source in sources:
            if source in recipe or source['kind'] in ('星图资源', '主要来源'):
                continue
            if en in ('Oxium', 'Cryotic') and source['kind'] in ('敌人掉落', '任务模式'):
                continue
            source['where'] = source['where'].replace(' (Caches)', '').replace(
                'Hallowed Flame Mission Caches', '万圣之焰活动储藏箱').replace(
                'Hallowed Flame Endurance Caches', '万圣之焰耐久挑战储藏箱')
            item['sources'].append(source)

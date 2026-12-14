import urllib.request, json, os, re, sys
sys.stdout.reconfigure(encoding='utf-8')

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT_DIR = os.path.join(ROOT, 'assets', 'data')
GID_FILE = os.path.join(ROOT, '玩家GID.txt')
os.makedirs(OUT_DIR, exist_ok=True)

def fetch(url):
    for attempt in range(4):
        try:
            req = urllib.request.Request(url, headers={'User-Agent': 'WfToolbox/2.0'})
            raw = urllib.request.urlopen(req, timeout=35).read().decode('utf-8')
            return json.loads(raw)
        except Exception as e:
            last = e
    raise last

PE_BASE = 'https://raw.githubusercontent.com/calamity-inc/warframe-public-export-plus/senpai/'
DD_BASE = 'https://raw.githubusercontent.com/WFCD/warframe-drop-data/gh-pages/data/'

print('1. Fetching dict.zh.json & dict.en.json...')
dict_zh = fetch(PE_BASE + 'dict.zh.json')
dict_en = fetch(PE_BASE + 'dict.en.json')

def strip_tags(s):
    if not s: return ''
    s = re.sub(r'<[^>]+>', '', str(s))
    return s.strip()

# Build exact English -> Official International Simplified Chinese map from matching /Lotus/Language/ keys!
en_to_zh = {}
for k, en_val in dict_en.items():
    zh_val = dict_zh.get(k)
    if not en_val or not zh_val:
        continue
    ec = strip_tags(en_val)
    zc = strip_tags(zh_val)
    if ec and zc and '\n' not in ec and len(ec) < 90:
        # Prefer Item / Location / Game / Mod / Upgrade / Bounty language namespaces over generic descriptions
        if ec.lower() not in en_to_zh or any(ns in k for ns in ['/Items/', '/Locations/', '/Mods/', '/Upgrades/', '/Primes/', '/Game/', '/Missions/', '/Relics/']):
            en_to_zh[ec.lower()] = zc

def tr_en_to_zh(en_str):
    if not en_str: return ''
    s = strip_tags(en_str)
    low = s.lower()
    if low in en_to_zh:
        return en_to_zh[low]
    # Handle quantity-prefixed rewards like "80 Endo", "240X Polymer Bundle", "3,000 Credits Cache"
    m_qty = re.match(r'^(\d[\d,]*)\s*(X)?\s+(.+)$', s, re.I)
    if m_qty:
        qty_num = m_qty.group(1)
        has_x = bool(m_qty.group(2))
        rest = m_qty.group(3).strip()
        if rest.lower() == 'endo':
            return f'{qty_num} 内融核心'
        if rest.lower() in ('credits cache', 'credits'):
            return f'{qty_num} 现金匣' if 'cache' in rest.lower() else f'{qty_num} 现金'
        rzh = tr_en_to_zh(rest)
        if rzh == rest and rest.endswith('s') and len(rest) > 4:
            rzh_sing = tr_en_to_zh(rest[:-1])
            if rzh_sing != rest[:-1]:
                rzh = rzh_sing
        if rzh != rest:
            return f'{qty_num}× {rzh}' if has_x else f'{qty_num} {rzh}'
    # Handle "(Level XX - YY)" suffix in enemy names
    m_lvl = re.match(r'^(.+?)\s*\(Level\s*(\d+\s*-\s*\d+)\)$', s, re.I)
    if m_lvl:
        base_zh = tr_en_to_zh(m_lvl.group(1))
        return f'{base_zh} (Lv.{m_lvl.group(2)})'
    # Handle "<Item> Blueprint" and Prime/Weapon component suffixes
    for suf_en, suf_zh in [
        (' Blueprint', ' 蓝图'),
        (' Neuroptics Blueprint', ' 头部神经光元 蓝图'),
        (' Chassis Blueprint', ' 机体 蓝图'),
        (' Systems Blueprint', ' 系统 蓝图'),
        (' Neuroptics', ' 头部神经光元'),
        (' Chassis', ' 机体'),
        (' Systems', ' 系统'),
        (' Barrel', ' 枪管'),
        (' Receiver', ' 枪机'),
        (' Stock', ' 枪托'),
        (' Blade', ' 刀刃'),
        (' Hilt', ' 剑柄'),
        (' Handle', ' 握柄'),
        (' Gauntlet', ' 拳套'),
        (' Guard', ' 护手'),
        (' Upper Limb', ' 上弓臂'),
        (' Lower Limb', ' 下弓臂'),
        (' Grip', ' 弓身'),
        (' String', ' 弓弦'),
        (' Pouch', ' 镖袋'),
        (' Stars', ' 星标'),
        (' Carapace', ' 外壳'),
        (' Cerebrum', ' 脑池'),
    ]:
        if s.endswith(suf_en):
            base = s[:-len(suf_en)].strip()
            bzh = tr_en_to_zh(base)
            if bzh and bzh != base:
                return f'{bzh}{suf_zh}'
    # Handle Relic names like "Lith A1 Relic" / "Meso K9 Relic"
    m_rel = re.match(r'^(Lith|Meso|Neo|Axi|Requiem|Vanguard|Omnia)\s+([A-Z0-9]+)(?:\s+Relic)?(?:\s+\((.+)\))?$', s, re.I)
    if m_rel:
        era_map = {'lith': '古纪', 'meso': '前纪', 'neo': '中纪', 'axi': '后纪', 'requiem': '安魂', 'vanguard': '先锋', 'omnia': '全能'}
        ref_map = {'intact': '完整', 'exceptional': '优良', 'flawless': '无暇', 'radiant': '光辉'}
        era = era_map.get(m_rel.group(1).lower(), m_rel.group(1))
        code = m_rel.group(2).upper()
        ref = m_rel.group(3)
        ref_zh = f' ({ref_map.get(ref.lower(), ref)})' if ref else ''
        return f'{era} {code} 遗物{ref_zh}'
    return s

print('2. Building zh_world_dict.json (Regions, MissionTypes, Bounties, Duviri)...')
regions = fetch(PE_BASE + 'ExportRegions.json')
mission_types_pe = fetch(PE_BASE + 'ExportMissionTypes.json')
bounties_pe = fetch(PE_BASE + 'ExportBounties.json')

nodes_dict = {}
planet_en_to_zh = {}
node_en_to_zh = {}
for node_key, r in regions.items():
    n_zh = strip_tags(dict_zh.get(r.get('name', ''), '')) or node_key
    n_en = strip_tags(dict_en.get(r.get('name', ''), '')) or node_key
    sys_zh = strip_tags(dict_zh.get(r.get('systemName', ''), ''))
    sys_en = strip_tags(dict_en.get(r.get('systemName', ''), ''))
    mt_zh = strip_tags(dict_zh.get(r.get('missionName', ''), ''))
    nodes_dict[node_key] = {
        'nodeZh': n_zh,
        'nodeEn': n_en,
        'systemZh': sys_zh,
        'missionZh': mt_zh
    }
    if sys_en and sys_zh:
        planet_en_to_zh[sys_en.lower()] = sys_zh
    if n_en and n_zh:
        node_en_to_zh[n_en.lower()] = (n_zh, sys_zh)

mt_dict = {}
for mt_key, mobj in mission_types_pe.items():
    if isinstance(mobj, dict) and 'name' in mobj:
        zh = strip_tags(dict_zh.get(mobj['name'], ''))
        if zh:
            mt_dict[mt_key] = zh
# Ensure newest mission types have exact International Simplified Chinese client strings
mt_fallbacks = {
    'MT_SURVIVAL': '生存', 'MT_EXTERMINATION': '歼灭', 'MT_CAPTURE': '捕获',
    'MT_DEFENSE': '防御', 'MT_MOBILE_DEFENSE': '移动防御', 'MT_SABOTAGE': '破坏',
    'MT_RESCUE': '救援', 'MT_INTEL': '间谍', 'MT_ASSASSINATION': '刺杀',
    'MT_EXCAVATE': '挖掘', 'MT_TERRITORY': '拦截', 'MT_ARTIFACT': '中断',
    'MT_VOID_CASCADE': '虚空覆涌', 'MT_CORRUPTION': '虚空洪流', 'MT_ARMAGEDDON': '虚空决战',
    'MT_ALCHEMY': '元素转换', 'MT_RETRIEVAL': '劫持', 'MT_EVACUATION': '叛逃',
    'MT_HIVE': '清巢', 'MT_ASSAULT': '强袭', 'MT_RAILJACK': '前哨战',
    'MT_LANDSCAPE': '自由探索', 'MT_ENDLESS_CAPTURE': '传承种收割'
}
for k, v in mt_fallbacks.items():
    mt_dict.setdefault(k, v)
for key in ('MT_VOID_CASCADE', 'MT_ARMAGEDDON'):
    mt_dict[key] = mt_fallbacks[key]

bounty_dict = {}
for b_key, bobj in bounties_pe.items():
    zh_title = strip_tags(dict_zh.get(bobj.get('name', ''), ''))
    if zh_title:
        bounty_dict[b_key] = zh_title

# Also inspect live worldState.php SyndicateMissions to ensure Zariman/EntratiLab/Hex jobTypes or challenges map cleanly!
ws_live = fetch('https://api.warframe.com/cdn/worldState.php')
for syn in ws_live.get('SyndicateMissions', []):
    if syn.get('Tag') in ('ZarimanSyndicate', 'EntratiLabSyndicate', 'HexSyndicate'):
        print('Live Hub Syndicate FULL:', syn.get('Tag'), json.dumps(syn, ensure_ascii=False)[:350])

# Scan dict_zh for any job title keys used in Zariman / Lab / Hex
for k, v in dict_zh.items():
    if any(x in k for x in ['Job', 'Bounty', 'Zariman', 'EntratiLab', '1999', 'Hex']) and len(v) < 60:
        pass

zh_world = {
    'nodes': nodes_dict,
    'missionTypes': mt_dict,
    'bounties': bounty_dict,
    'duviriMoods': [
        {'key': 'joy', 'zh': '喜悦'},
        {'key': 'anger', 'zh': '愤怒'},
        {'key': 'envy', 'zh': '嫉妒'},
        {'key': 'sorrow', 'zh': '悲伤'},
        {'key': 'fear', 'zh': '恐惧'}
    ],
    'openWorldSyndicates': {
        'CetusSyndicate': '夜灵平野 · 希图斯',
        'SolarisSyndicate': '奥布山谷 · 福尔图娜',
        'EntratiSyndicate': '魔胎之境 · 死灵郡',
        'ZarimanSyndicate': '扎里曼号 · 坚守者',
        'EntratiLabSyndicate': '解剖圣所 · 科维兽',
        'HexSyndicate': '霍瓦尼亚 (1999) · 六人组'
    }
}
# Public Export Plus 可能晚于游戏更新。缺少整条记录时保留本地数据。
def previous(filename, default):
    path = os.path.join(OUT_DIR, filename)
    if not os.path.isfile(path):
        return default
    with open(path, encoding='utf-8') as f:
        return json.load(f)

def merge_world(world, old, challenges, translations):
    for key in ('nodes', 'missionTypes', 'bounties', 'openWorldSyndicates', 'regions', 'syndicates'):
        world[key] = {**old.get(key, {}), **world.get(key, {})}
    nodes = world['nodes']
    required = {102:'刺杀', 104:'虚空覆涌', 112:'作乱', 120:'黑产', 122:'间谍', 124:'生存',
                151:'歼灭', 152:'生存', 153:'刺杀', 154:'移动防御', 155:'防御', 156:'护送'}
    if 'TauNode104' in nodes:
        nodes['TauNode104']['missionZh'] = world['missionTypes']['MT_VOID_CASCADE']
    for number, mission in required.items():
        key = f'TauNode{number}'
        if nodes.get(key, {}).get('missionZh') != mission:
            raise ValueError(f'{key} 缺失或任务类型变更，请复核 {mission}')
    for key, node in nodes.items():
        if key.startswith('TauNode') and not all(node.get(k) for k in ('nodeZh','nodeEn','systemZh','missionZh')):
            raise ValueError(f'{key} 节点信息不全')
    world['challenges'] = old.get('challenges', {}).copy()
    for key, item in challenges.items():
        def translate(field):
            value = strip_tags(translations.get(item.get(field), ''))
            return (value.replace('|COUNT|', str(item.get('requiredCount', 1)))
                    .replace('|COLOR|', '').replace('|NO_COLOR|', '')
                    .replace('|OPEN_COLOR|', '').replace('|CLOSE_COLOR|', '').replace('|ALLY|', '盟友'))
        name = translate('name')
        if name:
            world['challenges'][key] = {'nameZh': name, 'descZh': translate('description')}

merge_world(zh_world, previous('zh_world_dict.json', {}), fetch(PE_BASE + 'ExportChallenges.json'), dict_zh)
with open(os.path.join(OUT_DIR, 'zh_world_dict.json'), 'w', encoding='utf-8') as f:
    json.dump(zh_world, f, ensure_ascii=False)

print('3. Building mastery_catalog_zh.json (All Mastery-granting equipment)...')
pe_warframes = fetch(PE_BASE + 'ExportWarframes.json')
pe_weapons = fetch(PE_BASE + 'ExportWeapons.json')
pe_sentinels = fetch(PE_BASE + 'ExportSentinels.json')

mastery_items = {}

def add_mastery_item(uname, obj, default_cat):
    name_key = obj.get('name', '')
    zh = strip_tags(dict_zh.get(name_key, ''))
    en = strip_tags(dict_en.get(name_key, ''))
    if not zh and not en:
        return
    # Skip non-player / decorative / duplicate exalted weapons that don't grant mastery unless tracked
    if obj.get('excludeFromCodex') and 'Prime' not in en and 'Coda' not in uname and 'Kuva' not in uname:
        return
    pcat = obj.get('productCategory', '')
    cat_map = {
        'Suits': '战甲',
        'SpaceSuits': '曲翼与机甲',
        'MechSuits': '曲翼与机甲',
        'LongGuns': '主武器',
        'Pistols': '副武器',
        'Melee': '近战武器',
        'SpaceGuns': '曲翼与机甲',
        'SpaceMelee': '曲翼与机甲',
        'Sentinels': '同伴与守护',
        'SentinelWeapons': '同伴与守护',
        'KubrowPets': '同伴与守护',
        'SpecialItems': default_cat
    }
    cat = cat_map.get(pcat, default_cat)
    max_lvl = obj.get('maxLevelCap') or 30
    if any(k in uname for k in ['/KuvaLich/', '/InfestedLich/', '/BoardExec/', 'CrpTenet', 'NechroTech', 'EntratiMech', 'SentHeavyBlade']):
        if max_lvl < 40:
            max_lvl = 40
    is_suit_xp = pcat in ('Suits', 'SpaceSuits', 'MechSuits', 'Sentinels', 'KubrowPets') or '/Hoverboard/' in uname or 'PowerSuit' in uname or 'Harness' in uname
    mastery_items[uname] = {
        'uniqueName': uname,
        'nameZh': zh or en,
        'nameEn': en or zh,
        'category': cat,
        'maxRank': max_lvl,
        'isSuitXpCurve': is_suit_xp
    }

for u, o in pe_warframes.items():
    add_mastery_item(u, o, '战甲')
for u, o in pe_weapons.items():
    # Exclude exalted weapons (e.g. Garuda Talons, Baruuk Desert Wind) unless Khora Venari
    if o.get('productCategory') == 'SpecialItems' and 'Hoverboard' not in u and 'Amplifier' not in u:
        continue
    default_c = '增幅器与滑板' if ('Hoverboard' in u or 'Amplifier' in u) else '近战武器'
    add_mastery_item(u, o, default_c)
for u, o in pe_sentinels.items():
    add_mastery_item(u, o, '同伴与守护')

# Cross-check with user's actual 玩家GID.txt XPInfo to verify coverage!
if os.path.exists(GID_FILE):
    gid_data = json.loads(open(GID_FILE, encoding='utf-8').read())
    xp_list = gid_data['Results'][0]['LoadOutInventory']['XPInfo']
    matched = sum(1 for x in xp_list if x['ItemType'] in mastery_items)
    unmatched = [x['ItemType'] for x in xp_list if x['ItemType'] not in mastery_items]
    print(f'User GID XPInfo items: {len(xp_list)}, matched in catalog: {matched}, unmatched: {len(unmatched)} -> {unmatched[:10]}')
    # Check if unmatched are modular parts/amps/pets in ExportCustoms/ExportResources/ExportRecipes or excluded codex items
    for u, o in pe_weapons.items():
        if u in unmatched:
            name_key = o.get('name', '')
            zh = strip_tags(dict_zh.get(name_key, '')) or u.split('/')[-1]
            en = strip_tags(dict_en.get(name_key, '')) or zh
            mastery_items[u] = {
                'uniqueName': u,
                'nameZh': zh,
                'nameEn': en,
                'category': '增幅器与滑板' if ('Amp' in u or 'Modular' in u or 'Hoverboard' in u) else '主武器',
                'maxRank': o.get('maxLevelCap') or 30,
                'isSuitXpCurve': 'Hoverboard' in u
            }

# Add Venari & Railjack Plexus explicitly so 100% of mastery items match
mastery_items['/Lotus/Powersuits/Khora/Kavat/KhoraKavatPowerSuit'] = {
    'uniqueName': '/Lotus/Powersuits/Khora/Kavat/KhoraKavatPowerSuit',
    'nameZh': '薇娜丽', 'nameEn': 'Venari', 'category': '同伴与守护', 'maxRank': 30, 'isSuitXpCurve': True
}
mastery_items['/Lotus/Types/Game/CrewShip/RailJack/DefaultHarness'] = {
    'uniqueName': '/Lotus/Types/Game/CrewShip/RailJack/DefaultHarness',
    'nameZh': '航道星舰 (整合器)', 'nameEn': 'Plexus', 'category': '曲翼与机甲', 'maxRank': 30, 'isSuitXpCurve': True
}

mastery_list = sorted(mastery_items.values(), key=lambda x: (x['category'], x['nameZh']))
with open(os.path.join(OUT_DIR, 'mastery_catalog_zh.json'), 'w', encoding='utf-8') as f:
    json.dump(mastery_list, f, ensure_ascii=False)

print('4. Building drop_codex_zh.json (Mods, Blueprints, Relics, Arcanes, Resources, Enemies, Bounties)...')
pe_enemies = fetch(PE_BASE + 'ExportEnemies.json')
for av in pe_enemies.get('avatars', {}).values():
    nk = av.get('name', '')
    en = strip_tags(dict_en.get(nk, ''))
    zh = strip_tags(dict_zh.get(nk, ''))
    if en and zh:
        en_to_zh[en.lower()] = zh

# Curated Railjack Commander / Special Boss habitat hints (International Simplified Chinese client nodes!)
ENEMY_HABITAT_ZH = {
    'pyr captain': '航道星舰 · 面纱比邻星域（弗雷莎 Flexa / 卡希欧的安息处等节点暗杀战舰指挥官）',
    'blite captain': '航道星舰 · 土星/面纱比邻星域（战舰指挥官）',
    'glacik commander': '航道星舰 · 海王星/冥王星/面纱比邻星域（Corpus 主力舰指挥官）',
    'lektro commander': '航道星舰 · 地球/土星比邻星域（战舰指挥官）',
    'profit-taker': '金星 · 奥布山谷（利润收割者圆蛛赏金第 4 阶段）',
    'exploiter orb': '金星 · 奥布山谷（12 号甲板剥削者圆蛛）',
    'eidolon teralyst': '地球 · 夜灵平野（夜晚兆力使）',
    'eidolon gantulyst': '地球 · 夜灵平野（夜晚巨力使）',
    'eidolon hydrolyst': '地球 · 夜灵平野（夜晚水力使）',
    'ropalolyst': '木星 · 振翅高飞（蝠力使刺杀）',
    'thermic raknoid': '金星 · 奥布山谷（热美亚裂缝蜘蛛）',
    'kela de thaym': '赛德娜 · Merrow（Kela De Thaym 刺杀）',
    'tyl regor': '天王星 · Titania（Tyl Regor 刺杀）',
    'sargas ruk': '土星 · Tethys（Sargas Ruk 刺杀）',
    'lech kril': '火星 · War / 谷神星 · Exta（Lech Kril 刺杀）',
    'corrupted vor': '虚空 · 高阶节点（堕落 Vor 乱入）'
}

codex = {}  # key: lower en name -> {'nameZh':..., 'nameEn':..., 'sources': [ {'type':..., 'where':..., 'chance':...} ]}

def ensure_item(en_name):
    clean_en = strip_tags(en_name).strip()
    if not clean_en: return None
    k = clean_en.lower()
    if k not in codex:
        codex[k] = {
            'nameEn': clean_en,
            'nameZh': tr_en_to_zh(clean_en),
            'sources': []
        }
    return codex[k]

def tr_planet(p_en):
    p_map = {
        'Earth': '地球', 'Venus': '金星', 'Mercury': '水星', 'Mars': '火星',
        'Phobos': '火卫一', 'Deimos': '火卫二', 'Ceres': '谷神星', 'Jupiter': '木星',
        'Europa': '欧罗巴', 'Saturn': '土星', 'Uranus': '天王星', 'Neptune': '海王星',
        'Pluto': '冥王星', 'Sedna': '赛德娜', 'Eris': '阋神星', 'Void': '虚空',
        'Kuva Fortress': '赤毒要塞', 'Lua': '月球', 'Zariman': '扎里曼号',
        'Duviri': '双衍王境', 'Höllvania': '霍瓦尼亚',
        'Earth Proxima': '地球比邻星域', 'Venus Proxima': '金星比邻星域',
        'Saturn Proxima': '土星比邻星域', 'Neptune Proxima': '海王星比邻星域',
        'Pluto Proxima': '冥王星比邻星域', 'Veil Proxima': '面纱比邻星域'
    }
    return p_map.get(p_en, planet_en_to_zh.get(p_en.lower(), p_en))

def tr_gamemode(gm):
    gm_map = {
        'Survival': '生存', 'Defense': '防御', 'Exterminate': '歼灭', 'Capture': '捕获',
        'Rescue': '救援', 'Sabotage': '破坏', 'Spy': '间谍', 'Mobile Defense': '移动防御',
        'Interception': '拦截', 'Excavation': '挖掘', 'Disruption': '中断',
        'Assassination': '刺杀', 'Hijack': '劫持', 'Defection': '叛逃',
        'Infested Salvage': 'Infested 资源回收', 'Sanctuary Onslaught': '圣殿突袭',
        'Elite Sanctuary Onslaught': '精英圣殿突袭', 'Skirmish': '前哨战',
        'Volatile': '爆发', 'Orphix': '奥影', 'Void Cascade': '虚空覆涌',
        'Void Flood': '虚空洪流', 'Void Armageddon': '虚空决战', 'Alchemy': '元素转换',
        'Caches': '储藏箱', 'Conclave': '武形秘仪', 'Arena': '竞技场'
    }
    return gm_map.get(gm, tr_en_to_zh(gm))

# 4a. Mod enemy drops
ml = fetch(DD_BASE + 'modLocations.json').get('modLocations', [])
for entry in ml:
    it = ensure_item(entry.get('modName', ''))
    if not it: continue
    for en in entry.get('enemies', []):
        ename_en = en.get('enemyName', '')
        ename_zh = tr_en_to_zh(ename_en)
        hab = ENEMY_HABITAT_ZH.get(ename_en.lower(), '')
        md_ch = float(en.get('enemyModDropChance') or 100)
        raw_ch = float(en.get('chance') or 0)
        eff = round((md_ch / 100.0) * raw_ch, 3)
        where = f'{ename_zh}' + (f'（{hab}）' if hab else '')
        it['sources'].append({
            'kind': '敌人掉落',
            'where': where, 'target': ename_en, 'linkText': ename_zh,
            'detail': f'词条池概率 {raw_ch}% · 综合掉率 {eff}%',
            'sortScore': eff
        })

# 4b. Blueprint / Part enemy drops
bl = fetch(DD_BASE + 'blueprintLocations.json').get('blueprintLocations', [])
for entry in bl:
    it = ensure_item(entry.get('blueprintName') or entry.get('itemName', ''))
    if not it: continue
    for en in entry.get('enemies', []):
        ename_en = en.get('enemyName', '')
        ename_zh = tr_en_to_zh(ename_en)
        hab = ENEMY_HABITAT_ZH.get(ename_en.lower(), '')
        p_drop = float(en.get('enemyItemDropChance') or en.get('enemyBlueprintDropChance') or 100)
        raw_ch = float(en.get('chance') or 0)
        eff = round((p_drop / 100.0) * raw_ch, 3)
        where = f'{ename_zh}' + (f'（{hab}）' if hab else '')
        it['sources'].append({
            'kind': '敌人掉落',
            'where': where, 'target': ename_en, 'linkText': ename_zh,
            'detail': f'部件池 {raw_ch}% · 综合掉率 {eff}%',
            'sortScore': eff
        })

# 4c. Mission rotation rewards
mr = fetch(DD_BASE + 'missionRewards.json').get('missionRewards', {})
for planet_en, nodes in mr.items():
    p_zh = tr_planet(planet_en)
    for node_en, info in nodes.items():
        n_zh = node_en_to_zh.get(node_en.lower(), (node_en, p_zh))[0]
        gm_zh = tr_gamemode(info.get('gameMode', ''))
        node_target = f"{planet_en} / {node_en}" if node_en.lower() in node_en_to_zh else None
        if node_target:
            node = ensure_item(node_target)
            node['nameZh'] = f"{p_zh} - {n_zh}"
            node['sources'].append(dict(kind='星图节点', where=p_zh, detail=f"{n_zh} · {gm_zh}", sortScore=100))
        rewards = info.get('rewards', {})
        if isinstance(rewards, dict):
            for rot, rlist in rewards.items():
                for rw in rlist:
                    it = ensure_item(rw.get('itemName', ''))
                    if not it: continue
                    ch = rw.get('chance', 0)
                    it['sources'].append({
                        'kind': '任务轮次',
                        'target': node_target, 'linkText': f'{p_zh} - {n_zh}',
                        'where': f'{p_zh} - {n_zh} ({gm_zh} · {rot}轮)',
                        'detail': f'{ch}%',
                        'sortScore': ch
                    })
        elif isinstance(rewards, list):
            for rw in rewards:
                it = ensure_item(rw.get('itemName', ''))
                if not it: continue
                ch = rw.get('chance', 0)
                it['sources'].append({
                    'kind': '任务结算',
                    'target': node_target, 'linkText': f'{p_zh} - {n_zh}',
                    'where': f'{p_zh} - {n_zh} ({gm_zh})',
                    'detail': f'{ch}%',
                    'sortScore': ch
                })

# 4d. Open-World & Hub Bounties
bounty_sources = [
    ('cetusBountyRewards.json', 'cetusBountyRewards', '地球 · 夜灵平野赏金'),
    ('solarisBountyRewards.json', 'solarisBountyRewards', '金星 · 奥布山谷赏金'),
    ('deimosRewards.json', 'deimosRewards', '火卫二 · 魔胎之境赏金'),
    ('zarimanRewards.json', 'zarimanRewards', '扎里曼号 · 赏金'),
    ('entratiLabRewards.json', 'entratiLabRewards', '火卫二 · 解剖圣所赏金'),
    ('hexRewards.json', 'hexRewards', '霍瓦尼亚 (1999) · 赏金')
]
for fname, top_key, label_zh in bounty_sources:
    try:
        bdata = fetch(DD_BASE + fname).get(top_key, [])
        for tier in bdata:
            blvl = tr_en_to_zh(tier.get('bountyLevel', ''))
            rewards = tier.get('rewards', {})
            if isinstance(rewards, dict):
                for rot, rlist in rewards.items():
                    for rw in rlist:
                        it = ensure_item(rw.get('itemName', ''))
                        if not it: continue
                        ch = rw.get('chance', 0)
                        st = rw.get('stage', '')
                        it['sources'].append({
                            'kind': '开放世界赏金',
                            'where': f'{label_zh} — {blvl} ({rot}轮)',
                            'detail': f'{ch}% {st}'.strip(),
                            'sortScore': ch
                        })
    except Exception as e:
        print('Bounty skip:', fname, e)

# 4e. Transient / Boss / Special objective rewards (e.g. Nightmare, Corrupted Vaults, Arbitrations, Kuva, Proxima POI!)
tr_list = fetch(DD_BASE + 'transientRewards.json').get('transientRewards', [])
for tr in tr_list:
    obj_en = tr.get('objectiveName', '')
    obj_zh = tr_en_to_zh(obj_en)
    for rw in tr.get('rewards', []):
        it = ensure_item(rw.get('itemName', ''))
        if not it: continue
        ch = rw.get('chance', 0)
        rot = rw.get('rotation', '')
        rot_str = f' · {rot}轮' if rot else ''
        it['sources'].append({
            'kind': '特殊目标/首领',
            'where': f'{obj_zh}{rot_str}',
            'detail': f'{ch}%',
            'sortScore': ch
        })

# 4f. Relic contents -> Prime parts!
relic_path = os.path.join(OUT_DIR, 'relic_data.json')
if os.path.exists(relic_path):
    rdata = json.loads(open(relic_path, encoding='utf-8').read())
    era_zh_map = {'Lith': '古纪', 'Meso': '前纪', 'Neo': '中纪', 'Axi': '后纪', 'Vanguard': '先锋'}
    for era_en, codes in rdata.items():
        if not isinstance(codes, dict): continue
        ez = era_zh_map.get(era_en, era_en)
        for code, robj in codes.items():
            if not isinstance(robj, dict): continue
            vaulted = bool(robj.get('vaulted'))
            v_tag = '已入库' if vaulted else '当前出库'
            for slot, ch_intact, ch_rad, r_zh in [
                ('rare1', 2, 10, '金/稀有'),
                ('uncommon1', 11, 20, '银/罕见'),
                ('uncommon2', 11, 20, '银/罕见'),
                ('common1', 25.33, 16.67, '铜/常见'),
                ('common2', 25.33, 16.67, '铜/常见'),
                ('common3', 25.33, 16.67, '铜/常见')
            ]:
                p_en = robj.get(slot)
                if not p_en: continue
                it = ensure_item(p_en)
                if not it: continue
                it['sources'].append({
                    'kind': '虚空遗物',
                    'where': f'{ez} {code} 遗物 [{v_tag}]', 'target': f'{era_en} {code} Relic', 'linkText': f'{ez} {code} 遗物',
                    'detail': f'{r_zh}（完整 {ch_intact}% / 光辉 {ch_rad}%）',
                    'sortScore': (50 if not vaulted else 15) + ch_rad
                })

from codex_acquisition import add_acquisition
resources = fetch(PE_BASE + 'ExportResources.json')
upgrades = fetch(PE_BASE + 'ExportUpgrades.json')
recipes = fetch(PE_BASE + 'ExportRecipes.json')
for u_obj in upgrades.values():
    nk = u_obj.get('name', '')
    en_u = strip_tags(dict_en.get(nk, ''))
    zh_u = strip_tags(dict_zh.get(nk, ''))
    if en_u and zh_u:
        en_to_zh[en_u.lower()] = zh_u
# Also enrich en_to_zh from local market_items.json so all mods/arcanes/sets have exact Simplified Chinese
mkt_path = os.path.join(OUT_DIR, 'market_items.json')
if os.path.exists(mkt_path):
    for m_it in json.loads(open(mkt_path, encoding='utf-8').read()):
        men = (m_it.get('nameEn') or '').strip()
        mzh = (m_it.get('nameZh') or '').strip()
        if men and mzh and men.lower() not in en_to_zh:
            en_to_zh[men.lower()] = mzh

names = {}
for table in (resources, pe_weapons, pe_warframes, pe_sentinels):
    for path, obj in table.items():
        key = obj.get('name')
        if key in dict_en and key in dict_zh:
            names[path] = (strip_tags(dict_en[key]), strip_tags(dict_zh[key]))
# 星图上可进入但没有任务结算奖励表的节点也可作为采集地点。
for key, region in regions.items():
    if not key.startswith('SolNode') or not region.get('missionName'):
        continue
    n_en, p_en = dict_en.get(region.get('name')), dict_en.get(region.get('systemName'))
    n_zh, p_zh = dict_zh.get(region.get('name')), dict_zh.get(region.get('systemName'))
    mission = dict_zh.get(region['missionName'])
    if all((n_en, p_en, n_zh, p_zh, mission)):
        node = ensure_item(f"{p_en} / {n_en}")
        if not node['sources']:
            node['nameZh'] = f"{p_zh} - {n_zh}"
            node['sources'].append(dict(kind='星图节点', where=p_zh, detail=f"{n_zh} · {mission}", sortScore=100))

WFCD_BASE = 'https://raw.githubusercontent.com/WFCD/warframe-items/master/data/json/'
wfcd_bundles = {}
for w_cat in ('Mods', 'Arcanes', 'Primary', 'Secondary', 'Melee', 'Warframes', 'Sentinels', 'Arch-Gun', 'Arch-Melee', 'Archwing'):
    try:
        wfcd_bundles[w_cat] = fetch(f'{WFCD_BASE}{w_cat}.json')
    except Exception as e:
        print('WFCD skip:', w_cat, e)

rdata_for_codex = json.loads(open(relic_path, encoding='utf-8').read()) if os.path.exists(relic_path) else None
add_acquisition(ensure_item, recipes, names, mastery_list=mastery_list, wfcd_bundles=wfcd_bundles, relic_data=rdata_for_codex)
# Re-apply tr_en_to_zh to any entries created before upgrades/market dict enrichment
for item in codex.values():
    if item['nameZh'] == item['nameEn']:
        item['nameZh'] = tr_en_to_zh(item['nameEn'])
# Keep all distinct sources. The UI renders them in batches.
final_codex = []
for k, item in codex.items():
    if not item['sources']:
        continue
    seen = set()
    dedup = []
    for s in sorted(item['sources'], key=lambda x: -x['sortScore']):
        sig = (s['kind'], s['where'], s['detail'])
        if sig in seen: continue
        seen.add(sig)
        record = {key: s[key] for key in ('kind', 'where', 'detail')}
        target = codex.get((s.get('target') or '').lower())
        if target and target['sources'] and target is not item:
            record['target'] = target['nameEn']
            if s.get('linkText'):
                record['linkText'] = s['linkText']
        dedup.append(record)
    final_codex.append({
        'nameZh': item['nameZh'],
        'nameEn': item['nameEn'],
        'sources': dedup
    })

# 更新时保留人工核对的 TAU 条目，避免旧名或泛化出处覆盖它们。
def merge_codex(entries, old):
    verified = [x for x in old if x.get('verifiedTau')]
    if len(verified) < 44:
        raise ValueError('TAU 人工核对条目不足 44 条，请检查原字典')
    names = set()
    for item in verified:
        if not item.get('nameZh') or not item.get('nameEn') or not item.get('sources') or any(
                not all(s.get(k) for k in ('kind','where','detail')) for s in item['sources']):
            raise ValueError(f'TAU 出处缺失 {item.get("nameEn")}')
        names.update([item['nameEn'], *item.get('aliases', [])])
    return [x for x in entries if x['nameEn'] not in names] + verified

final_codex = merge_codex(final_codex, previous('drop_codex_zh.json', []))
from nightwave import add_nightwave
add_nightwave(final_codex)
# https://wiki.warframe.com/w/Temple
for entry in final_codex:
    if entry['nameEn'] in ('Temple Blueprint', 'Temple Systems Blueprint', 'Temple Chassis Blueprint', 'Temple Neuroptics Blueprint'):
        cost = 195 if entry['nameEn'] == 'Temple Blueprint' else 65
        vendor = {'kind': '商人/阵营兑换', 'where': '霍瓦尼亚商场 · 弗莱尔', 'detail': f'{cost} 律动心弦 · 六人组等级 4'}
        entry['sources'] = [vendor] + [s for s in entry['sources'] if s['where'] != vendor['where']]
from resource_sources import add_resources
add_resources(final_codex)
with open(os.path.join(OUT_DIR, 'drop_codex_zh.json'), 'w', encoding='utf-8') as f:
    json.dump(final_codex, f, ensure_ascii=False)

print(f'Saved zh_world_dict.json ({len(nodes_dict)} nodes), mastery_catalog_zh.json ({len(mastery_list)} items), drop_codex_zh.json ({len(final_codex)} items).')
# Verify 熔岩弹膛!
mc = [x for x in final_codex if '熔岩弹膛' in x['nameZh'] or x['nameEn'].lower() == 'magma chamber']
print('Verify 熔岩弹膛:', json.dumps(mc, ensure_ascii=False, indent=2))

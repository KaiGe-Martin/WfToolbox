"""从游戏公开导出的简中 JSON 生成配装识别词典，可传入两个本地导出文件。"""
import json
import re
import sys
from pathlib import Path
from urllib.request import urlopen

mirror = "https://raw.githubusercontent.com/calamity-inc/warframe-public-export/HEAD/"
root = Path(__file__).resolve().parents[1]


def read_json(index, filename):
    raw = Path(sys.argv[index]).read_bytes() if len(sys.argv) > index else urlopen(mirror + filename, timeout=45).read()
    return json.loads(raw, strict=False)


def clean(text):
    return re.sub(r"<[^>]+>", "", text).replace("\r", "").strip()


upgrades_doc = read_json(1, "ExportUpgrades_zh.json")
arcanes_doc = read_json(2, "ExportRelicArcane_zh.json")

# 过滤官方导出中的未实装/重复占位条目，避免同名冲突清空正常卡的基础容量与满级说明。
excluded_unique = {
    "/Lotus/Upgrades/Mods/Melee/WeaponMeleeDamageOnHeavyKillMod",
}

items = []
standard_names = set()
sources = [
    ("UPGRADE", upgrades_doc.get("ExportUpgrades", [])),
    ("AVIONIC", upgrades_doc.get("ExportAvionics", [])),
    ("ARCANE", arcanes_doc.get("ExportRelicArcane", [])),
]
for source, rows in sources:
    for row in sorted(rows, key=lambda item: "/Expert/" in item.get("uniqueName", "")):
        levels = row.get("levelStats", [])
        if source == "ARCANE" and not levels:
            continue
        path = row.get("uniqueName", "")
        name = (row.get("name") or "").strip()
        if not name or path in excluded_unique or any(part in path for part in ["/Beginner/", "/Intermediate/"]):
            continue
        if name == "未融合过的神器":
            continue
        if "/Expert/" in path and name in standard_names:
            continue
        standard_names.add(name)
        base_drain = row.get("baseDrain")
        max_rank = row.get("fusionLimit")
        if source == "ARCANE":
            kind = "ARCANE"
            stat_entry = levels[-1]["stats"] if levels else []
        elif source == "AVIONIC":
            kind = "AURA" if isinstance(base_drain, int) and base_drain < 0 else "RAILJACK"
            idx = min(max_rank, len(levels) - 1) if isinstance(max_rank, int) and max_rank >= 0 and levels else len(levels) - 1
            stat_entry = levels[idx]["stats"] if levels and idx >= 0 else []
        else:
            kind = row.get("type", "")
            stat_entry = levels[-1]["stats"] if levels else []
        info = [*row.get("description", []), *stat_entry]
        items.append(dict(Name=name, Type=kind, Utility=row.get("isUtility", False),
                          Polarity=row.get("polarity", ""), BaseDrain=base_drain, MaxRank=max_rank,
                          Rarity=row.get("rarity", ""), UniqueName=path,
                          Stats="\n".join(dict.fromkeys(filter(None, (line.strip() for text in info for line in clean(text).splitlines()))))))

# 显赫近战武器内置架势不在公开导出 JSON 内，固定补全以免词典更新时丢失。
exalted_stances = [
    dict(Name="狂化爆发", Type="STANCE", Utility=False, Polarity="AP_TACTIC", BaseDrain=-2, MaxRank=3, Rarity="COMMON", UniqueName="/Lotus/Weapons/Tenno/Melee/MeleeTrees/BerserkerMeleeTree", Stats="Valkyr 显赫利爪专属架势。"),
    dict(Name="显赫刀剑", Type="STANCE", Utility=False, Polarity="", BaseDrain=-2, MaxRank=3, Rarity="COMMON", UniqueName="/Lotus/Weapons/Tenno/Melee/MeleeTrees/ExcaliburMeleeTree", Stats="Excalibur 显赫刀剑专属架势。"),
    dict(Name="原始狂怒", Type="STANCE", Utility=False, Polarity="", BaseDrain=-2, MaxRank=3, Rarity="COMMON", UniqueName="/Lotus/Weapons/Tenno/Melee/MeleeTrees/MonkeyKingMeleeTree", Stats="Wukong 铁箍专属架势。"),
    dict(Name="宁静风暴", Type="STANCE", Utility=False, Polarity="", BaseDrain=-2, MaxRank=3, Rarity="COMMON", UniqueName="/Lotus/Weapons/Tenno/Melee/MeleeTrees/PacifistMeleeTree", Stats="Baruuk 沙漠之风专属架势。"),
    dict(Name="暗影利爪", Type="STANCE", Utility=False, Polarity="", BaseDrain=-2, MaxRank=3, Rarity="COMMON", UniqueName="/Lotus/Weapons/Tenno/Melee/MeleeTrees/ReaperMeleeTree", Stats="Sevagoth 阴影利爪专属架势。"),
    dict(Name="铁箍", Type="STANCE", Utility=False, Polarity="", BaseDrain=-2, MaxRank=3, Rarity="COMMON", UniqueName="/Lotus/Weapons/Tenno/Melee/MeleeTrees/WukongStaffMeleeTree", Stats="Wukong 显赫近战架势。"),
]
for stance in exalted_stances:
    if stance["Name"] not in standard_names:
        items.append(stance)

out = root / "src/WfToolbox.App/Assets/build-mods.json"
out.write_text(json.dumps(items, ensure_ascii=False, separators=(",", ":")), encoding="utf8")
print(f"{len(items)} records")

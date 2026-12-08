"""从游戏公开导出的简中 JSON 生成配装识别词典，可传入两个本地导出文件。"""
import json
import re
import sys
from pathlib import Path
from urllib.request import urlopen

mirror = "https://raw.githubusercontent.com/calamity-inc/warframe-public-export/HEAD/"
root = Path(__file__).resolve().parents[1]


def read(index, filename, key):
    raw = Path(sys.argv[index]).read_bytes() if len(sys.argv) > index else urlopen(mirror + filename, timeout=45).read()
    return json.loads(raw, strict=False)[key]


def clean(text):
    return re.sub(r"<[^>]+>", "", text).replace("\r", "").strip()


items = []
standard_names = set()
for arcane, rows in [(False, read(1, "ExportUpgrades_zh.json", "ExportUpgrades")),
                     (True, read(2, "ExportRelicArcane_zh.json", "ExportRelicArcane"))]:
    for row in sorted(rows, key=lambda item: "/Expert/" in item["uniqueName"]):
        levels = row.get("levelStats", [])
        if arcane and not levels:
            continue
        path = row["uniqueName"]
        if any(part in path for part in ["/Beginner/", "/Intermediate/"]) or not row.get("name"):
            continue
        if "/Expert/" in path and row["name"] in standard_names:
            continue
        standard_names.add(row["name"])
        kind = "ARCANE" if arcane else row.get("type", "")
        info = [*row.get("description", []), *(levels[-1]["stats"] if levels else [])]
        items.append(dict(Name=row["name"].strip(), Type=kind, Utility=row.get("isUtility", False),
                          Polarity=row.get("polarity", ""), BaseDrain=row.get("baseDrain"), MaxRank=row.get("fusionLimit"),
                          Rarity=row.get("rarity", ""), Stats="\n".join(dict.fromkeys(filter(None, (line.strip() for text in info for line in clean(text).splitlines()))))))
out = root / "src/WfToolbox.App/Assets/build-mods.json"
out.write_text(json.dumps(items, ensure_ascii=False, separators=(",", ":")), encoding="utf8")
print(f"{len(items)} records")

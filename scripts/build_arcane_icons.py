"""从 DE PublicExport ExportManifest 拉取所有赋能的透明投影图案，
压缩为 64x64 纯白透明通道 PNG（与 Assets/Polarities/*.png 同风格）并写入 build-mods.json 的 Icon 字段。"""
from concurrent.futures import ThreadPoolExecutor, as_completed
import io
import json
from pathlib import Path
from urllib.request import Request, urlopen
from PIL import Image

MANIFEST_URL = "https://raw.githubusercontent.com/calamity-inc/warframe-public-export/HEAD/ExportManifest.json"
CDN_BASE = "https://content.warframe.com/PublicExport"
ROOT = Path(__file__).resolve().parents[1]
MODS_JSON = ROOT / "src" / "WfToolbox.App" / "Assets" / "build-mods.json"
OUT_DIR = ROOT / "src" / "WfToolbox.App" / "Assets" / "Arcanes"


def fetch_bytes(url: str) -> bytes:
    req = Request(url, headers={"User-Agent": "WfToolbox-AssetBuilder/1.0"})
    with urlopen(req, timeout=30) as resp:
        return resp.read()


def to_white_watermark_png(raw_bytes: bytes, size: int = 64) -> bytes:
    im = Image.open(io.BytesIO(raw_bytes)).convert("RGBA")
    # 裁剪透明边缘并居中留 4px 安全边距，让不同赋能投影图案在 64x64 画布上视觉大小一致
    alpha = im.getchannel("A")
    bbox = alpha.getbbox()
    if bbox:
        cropped = im.crop(bbox)
        cw, ch = cropped.size
        side = max(cw, ch)
        pad = max(1, int(round(side * 0.08)))
        canvas = Image.new("RGBA", (side + pad * 2, side + pad * 2), (0, 0, 0, 0))
        canvas.paste(cropped, ((side - cw) // 2 + pad, (side - ch) // 2 + pad))
        im = canvas

    im = im.resize((size, size), Image.Resampling.LANCZOS)
    a = im.getchannel("A")
    # 输出 64x64 LA（纯白 255 + 原始透明通道），与 Polarities/*.png 完全一致且体积最小
    white = Image.new("L", (size, size), 255)
    out_im = Image.merge("LA", (white, a))
    buf = io.BytesIO()
    out_im.save(buf, format="PNG", optimize=True)
    return buf.getvalue()


def main() -> None:
    OUT_DIR.mkdir(parents=True, exist_ok=True)
    manifest_doc = json.loads(fetch_bytes(MANIFEST_URL))
    manifest_by_unique = {
        entry["uniqueName"]: entry["textureLocation"]
        for entry in manifest_doc.get("Manifest", [])
        if entry.get("uniqueName") and entry.get("textureLocation")
    }

    mods = json.loads(MODS_JSON.read_text(encoding="utf-8"))
    arcanes = [m for m in mods if m.get("Type") == "ARCANE"]
    stem_to_tex: dict[str, str] = {}
    matched_count = 0

    for m in arcanes:
        un = m.get("UniqueName") or ""
        tex = manifest_by_unique.get(un)
        if not tex:
            continue
        # 例如 /Lotus/Interface/Icons/.../ArcaneProjectionBI.png!00_xxx -> ArcaneProjectionBI
        filename = tex.split("/")[-1].split("!")[0]
        stem = Path(filename).stem
        if not stem:
            continue
        m["Icon"] = stem
        stem_to_tex[stem] = tex
        matched_count += 1

    print(f"Matched arcanes: {matched_count}/{len(arcanes)}, unique icons: {len(stem_to_tex)}")

    # 清理旧的未引用 png
    for existing in OUT_DIR.glob("*.png"):
        if existing.stem not in stem_to_tex:
            existing.unlink()

    def download_one(stem: str, tex: str) -> tuple[str, int]:
        out_path = OUT_DIR / f"{stem}.png"
        raw = fetch_bytes(CDN_BASE + tex)
        png = to_white_watermark_png(raw, 64)
        out_path.write_bytes(png)
        return stem, len(png)

    total_bytes = 0
    failed = []
    with ThreadPoolExecutor(max_workers=12) as pool:
        futs = {pool.submit(download_one, s, t): s for s, t in stem_to_tex.items()}
        for fut in as_completed(futs):
            stem = futs[fut]
            try:
                _, size = fut.result()
                total_bytes += size
            except Exception as ex:
                failed.append((stem, str(ex)))

    MODS_JSON.write_text(json.dumps(mods, ensure_ascii=False, separators=(",", ":")), encoding="utf-8")
    print(f"Saved {len(stem_to_tex) - len(failed)} icons, total size = {total_bytes / 1024:.1f} KB, failed = {len(failed)}")
    if failed:
        for s, e in failed[:10]:
            print("  FAIL:", s, e)


if __name__ == "__main__":
    main()

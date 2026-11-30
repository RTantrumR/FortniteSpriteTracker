"""Dev tool: download sprite icons from the Fortnite wiki into data/icons.

Writes <relic_id lowercased>.png (owned look) and <id>_dim.png (missing look), SIZE px.
Needs Pillow; the tracker itself only loads the finished PNGs.
Usage: python tools/fetch_icons.py CATALOG.json
"""
import io
import json
import re
import sys
import time
import urllib.parse
import urllib.request
from pathlib import Path

from PIL import Image, ImageEnhance

ROOT = Path(__file__).resolve().parent.parent
DATA = json.loads((ROOT / "data" / "sprites.json").read_text(encoding="utf-8"))
CURRENCY = "Currency_ExtractionPoints"


def parse_relic(relic_id):
    """'WhiteTiger_Variant_Jeweled' -> ('whitetiger', 'WhiteTiger', 'Fortune'); same rule as the app."""
    parts = re.split(r"_Variat(?:ion|ed)?_|_Variant_", relic_id, maxsplit=1, flags=re.I)
    var_raw = parts[1] if len(parts) > 1 else "A"
    return parts[0].lower(), parts[0], DATA["variants"].get(var_raw.lower(), var_raw)


SIZE = 30
OUT = ROOT / "data" / "icons"
BASE = "https://fortnite.weirdgloop.org/images/thumb/{f}/60px-{f}"
PREFIX = {"Normal": "", "Fortune": "Fortune_", "Cursed": "Cursed_", "Gold": "Gold_"}


def main(catalog_path):
    cat = json.load(open(catalog_path, encoding="utf-8"))
    OUT.mkdir(parents=True, exist_ok=True)
    for rid in sorted(cat):
        if rid == CURRENCY:
            continue
        key, raw, variant = parse_relic(rid)
        name = DATA["families"].get(key, {}).get("name")
        dst = OUT / f"{rid.lower()}.png"
        if not name or variant not in PREFIX or dst.exists():
            print("skip", rid)
            continue
        f = urllib.parse.quote(f"{PREFIX[variant]}{name.replace(' ', '_')}_-_Item_-_Fortnite.png")
        req = urllib.request.Request(BASE.format(f=f), headers={"User-Agent": "Mozilla/5.0"})
        try:
            raw_png = urllib.request.urlopen(req, timeout=30).read()
        except Exception as e:
            print("FAIL", rid, e)
            continue
        im = Image.open(io.BytesIO(raw_png)).convert("RGBA")
        im.thumbnail((SIZE, SIZE), Image.LANCZOS)
        canvas = Image.new("RGBA", (SIZE, SIZE), (0, 0, 0, 0))
        canvas.paste(im, ((SIZE - im.width) // 2, (SIZE - im.height) // 2))
        canvas.save(dst)
        dim = ImageEnhance.Brightness(ImageEnhance.Color(canvas).enhance(0.0)).enhance(0.75)
        dim.putalpha(canvas.getchannel("A").point(lambda a: a * 2 // 5))
        dim.save(OUT / f"{rid.lower()}_dim.png")
        print("ok", rid)
        time.sleep(0.3)


if __name__ == "__main__":
    main(sys.argv[1])

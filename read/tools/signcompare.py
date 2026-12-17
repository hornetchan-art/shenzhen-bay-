"""Side-by-side comparison of the road signs at the CI places: CI shot | baked face | references.

Per spot of autoshot mode sign (AutoShotSigns.cs) it writes <out>/<spot>.jpg with captioned panels:
  - the `<spot>_face.jpg` shot cropped to the panel rect logged in status.txt (+20 %);
  - the baked face(s) of the sign, cropped from the atlas pages by the UV rects in signs.json;
  - the reference images listed for the spot in <refs>/refs.json, captioned with their source and
    licence from <refs>/SOURCES.txt.
The sign of each spot is the one status.txt names ('sign <spot>: #<id> ...'); without a status.txt
(or with --faces-only) the expected sign ids of bake out04 are used. --faces-only skips the shots.

    python signcompare.py <shots dir> <refs dir> <bake OUT> <out dir> [--faces-only] [--font PATH]
<shots dir> = the `sign/` folder of the signshot-<branch> branch; <bake OUT> holds signs.json and
sign_atlas_0/1.png (road_signs.py output).
"""
import argparse, json, os, re, sys
from PIL import Image, ImageDraw, ImageFont

# the 14 spots of autoshot mode sign (plan 'CI places and comparison', the two deck-mount spots and
# the Shenzhen expressway gantry sz_beihuan_g107), in shot order, with the sign each one is expected
# to show in bake out04 (None: no sign there, sz_side_link_70's limit stands inside the Side Link
# tunnel and is dropped)
SPOTS = [
    ("sz_dongbin_shahe", "direction", 0), ("sz_keyuan_dengliang", "street", 256),
    ("sz_side_link_70", "speed", None), ("sz_beihuan_g107", "direction", 62), ("sz_bay_bridge_100", "speed", 5432), ("hk_kswh_80", "speed", 5455),
    ("hk_ha_tsuen", "direction", 5), ("hk_ylh_route3", "direction", 9), ("hk_tlh_route9", "direction", 8),
    ("hk_wkh_deck_shatin", "direction", 22), ("hk_wkh_taikoktsui", "direction", 27),
    ("hk_whc_central", "direction", 35), ("hk_eastern_st", "street", 582), ("hk_robinson_garden", "street", 591),
]
H = 360            # panel image height in the composite
CAP = 22           # caption line height
DEFAULT_FONTS = ["/projects/sandbox/work/signs/fonts/NotoSansSC[wght].ttf"]


def load_font(path, size):
    for p in ([path] if path else []) + DEFAULT_FONTS:
        if p and os.path.exists(p):
            return ImageFont.truetype(p, size)
    return ImageFont.load_default()


def parse_status(path):
    """status.txt -> {spot: (id or None, rect or None, line)}"""
    out = {}
    if not os.path.exists(path):
        return out
    for line in open(path, encoding="utf-8"):
        m = re.match(r"sign (\S+): (.*)$", line.strip())
        if not m or " full view:" in line:
            continue
        name, rest = m.groups()
        mid = re.search(r"#(\d+)", rest)
        mr = re.search(r"rect=(-?\d+),(-?\d+),(-?\d+),(-?\d+)", rest)
        out[name] = (int(mid.group(1)) if mid else None, tuple(int(v) for v in mr.groups()) if mr else None, rest)
    return out


def sources(refs_dir):
    """SOURCES.txt rows 'title | author | licence | URL'"""
    rows = []
    p = os.path.join(refs_dir, "SOURCES.txt")
    if os.path.exists(p):
        for line in open(p, encoding="utf-8"):
            parts = [s.strip() for s in line.split("|")]
            if len(parts) == 4 and parts[3].startswith("http"):
                rows.append(parts)
    return rows


def source_of(fname, rows):
    """the SOURCES.txt row that best matches a reference file name (tokens of its stem)"""
    def norm(s):
        return re.sub(r"[\s_\-']", "", s.lower().replace("%27", "'"))
    toks = [t for t in os.path.splitext(fname)[0].lower().split("_") if t not in ("gb", "hk", "sz") and len(t) > 1]
    best, score = None, 0
    for r in rows:
        hay = norm(r[0] + " " + r[3])
        sc = sum(1 for t in toks if norm(t) in hay)
        if sc > score:
            best, score = r, sc
    return f"{best[1]}, {best[2]}" if best else "source: see SOURCES.txt"


def fit(img, h=H):
    img = img.convert("RGB")
    w = max(1, round(img.width * h / max(1, img.height)))
    return img.resize((w, h), Image.LANCZOS)


def crop_shot(path, rect):
    img = Image.open(path)
    x0, y0, x1, y1 = rect
    gw, gh = (x1 - x0) * 0.1, (y1 - y0) * 0.1        # +20 % in each dimension
    box = (max(0, int(x0 - gw)), max(0, int(y0 - gh)), min(img.width, int(x1 + gw + 1)), min(img.height, int(y1 + gh + 1)))
    if box[2] - box[0] < 2 or box[3] - box[1] < 2:
        return None
    return img.crop(box)


def crop_faces(sign, pages):
    out = []
    for p in sign.get("panels", []):
        page = pages[p["page"]]
        W, Hh = page.size
        box = (round(p["u0"] * W), round((1 - p["v1"]) * Hh), round(p["u1"] * W), round((1 - p["v0"]) * Hh))   # v is up
        out.append(page.crop(box))
    return out


def compose(panels, font, title, tfont):
    """panels: [(image or None, [caption lines])] -> one image, captions under each panel"""
    pad = 12
    imgs = [(fit(im) if im is not None else Image.new("RGB", (H, H), (60, 60, 60)), cap, im is None) for im, cap in panels]
    ncap = max(len(c) for _, c, _ in imgs)
    widths = []
    for im, cap, _ in imgs:
        tw = max([font.getlength(c) for c in cap] + [0])
        widths.append(max(im.width, int(tw) + 4))
    W = sum(widths) + pad * (len(imgs) + 1)
    Ht = pad + 34 + H + ncap * CAP + pad * 2
    canvas = Image.new("RGB", (W, Ht), (32, 32, 34))
    d = ImageDraw.Draw(canvas)
    d.text((pad, pad), title, font=tfont, fill=(240, 240, 240))
    x = pad
    for (im, cap, empty), w in zip(imgs, widths):
        canvas.paste(im, (x, pad + 34))
        if empty:
            d.text((x + 10, pad + 34 + H // 2), "no image", font=font, fill=(200, 200, 200))
        for i, c in enumerate(cap):
            d.text((x, pad + 34 + H + 6 + i * CAP), c, font=font, fill=(220, 220, 220))
        x += w + pad
    return canvas


def main():
    ap = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    ap.add_argument("shots"); ap.add_argument("refs"); ap.add_argument("bake"); ap.add_argument("out")
    ap.add_argument("--faces-only", action="store_true", help="no CI shots: baked faces and references only")
    ap.add_argument("--font", help="TTF for the captions (default Noto Sans SC in the signs work dir)")
    a = ap.parse_args()

    signs = {s["id"]: s for s in json.load(open(os.path.join(a.bake, "signs.json"), encoding="utf-8"))["signs"]}
    pages = [Image.open(os.path.join(a.bake, f"sign_atlas_{i}.png")).convert("RGB") for i in range(2)]
    refs = json.load(open(os.path.join(a.refs, "refs.json"), encoding="utf-8"))
    rows = sources(a.refs)
    status = {} if a.faces_only else parse_status(os.path.join(a.shots, "status.txt"))
    if not a.faces_only and not status:
        print(f"no sign lines in {os.path.join(a.shots, 'status.txt')}; using the expected sign ids", file=sys.stderr)
    font, tfont = load_font(a.font, 16), load_font(a.font, 22)
    os.makedirs(a.out, exist_ok=True)
    n = 0
    for spot, kind, want in SPOTS:
        sid, rect, line = status.get(spot, (want, None, None))
        if sid is None:
            sid = want                                  # 'NO <kind> sign within 400 m': show the expected face
        s = signs.get(sid)
        region = s["region"] if s else "?"
        panels = []
        if not a.faces_only:
            shot = os.path.join(a.shots, f"{spot}_face.jpg")
            im = crop_shot(shot, rect) if rect and os.path.exists(shot) else None
            panels.append((im, ["CI shot " + (f"rect {rect[0]},{rect[1]},{rect[2]},{rect[3]} +20 %" if rect else "(no rect)"),
                                (line or "no status line")[:70]]))
        if s:
            texts = " / ".join(" ".join(v for v in (t.get("zh"), t.get("en")) if v) for t in s.get("texts", []))
            for i, im in enumerate(crop_faces(s, pages)):
                panels.append((im, [f"baked #{sid} panel {i}: {s['mount']}, {s.get('style') or ''}",
                                    texts[:60] or (f"{s.get('value')} km/h" if s.get("value") else "")]))
        else:
            panels.append((None, [f"sign #{sid} not in signs.json"]))
        for f in refs.get("spots", {}).get(spot, []):
            p = os.path.join(a.refs, f)
            if not os.path.exists(p):
                continue
            desc = refs.get("standard_drawings", {}).get(f, "photo, same sign type in the same city")
            panels.append((Image.open(p), [f"ref {f}", desc[:60], source_of(f, rows)[:60]]))
        if not refs.get("spots", {}).get(spot):
            panels.append((None, ["no reference available", "(see refs.json 'unavailable')"]))
        title = f"{spot}  |  {kind}  |  {region}  |  sign #{sid}"
        compose(panels, font, title, tfont).save(os.path.join(a.out, f"{spot}.jpg"), quality=88)
        n += 1
    print(f"{n} composites in {a.out}")


if __name__ == "__main__":
    main()

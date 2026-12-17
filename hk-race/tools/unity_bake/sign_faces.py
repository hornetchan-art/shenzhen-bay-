"""Road sign faces for the 深港 corridor world: layout and atlas packing (used by road_signs.py).

Every face is laid out in metres from the character heights of the plan (road_signs.py passes them),
drawn with Pillow at 3x and box-filtered down to the atlas density:
  direction (去向牌)   Hong Kong: TD / UK Worboys style, English above traditional Chinese, green on
                      expressways, blue elsewhere, amber route shields with black numerals, exit
                      numbers white on black; Shenzhen: GB 5768.2-2022, simplified Chinese above
                      English, green on expressways, blue elsewhere, G/S route shields, exit number
                      panel with the number in a white ellipse
  street name (路名牌) Hong Kong: white plate, black border and end caps, black legend, English above
                      Chinese (HyD H2206); Shenzhen: blue plate, white border and legend, Chinese above
                      English
  speed limit (限速)   white disc, red ring, black numerals, no unit (both regions)
Fonts (SIL Open Font License, rendered into the textures only): Noto Sans SC / TC at weight 700 and
Noto Sans at width 75, weight 600 / 700, static instances made with fontTools.varLib.instancer and
cached in FONTS/static.
pack(): shelf packing into 4096 x 4096 pages with an 8 px gutter of edge colour around every face; a
page that overflows lowers its density in 10 % steps.
    python sign_faces.py OUT [FONTS]     writes OUT/faces_samples.jpg (every kind x region)
"""
import json, math, os, re, sys
import numpy as np
from PIL import Image, ImageDraw, ImageFont

FONTS = os.environ.get('SIGN_FONTS', '/projects/sandbox/work/signs/fonts')
SS = 3                 # supersampling of every face (box filter down)
PAGE = 4096
GUTTER = 8

# ---------------------------------------------------------------- text check
# Every text line on a face must be a name: not only brackets, punctuation or one Latin letter
# (the '()' / 'A' / 'w' lines of bake out01), and a bilingual line needs both sides. road_signs.py
# checks every placed sign with text_problems() and exits 1 if any line fails.
_HAN = re.compile(r'[\u3400-\u9fff\uf900-\ufaff]')

def text_ok(s):
    """a drawable name: not empty, not only brackets/punctuation, not a single Latin letter"""
    core = re.sub(r'[\W_]', '', s or '')
    return bool(core) and (len(core) > 1 or bool(_HAN.search(core)) or core.isdigit())

def text_problems(zh, en):
    """what is wrong with one text line (empty list = fine)"""
    out = []
    for side, v in (('zh', zh), ('en', en)):
        if v and not text_ok(v):
            out.append(f'{side} {v!r} is not a name')
    if bool(zh) != bool(en):
        out.append('only ' + ('zh' if zh else 'en'))
    return out

# ---------------------------------------------------------------- colours (sRGB) and their sources
# Hong Kong (TD): Commons File:HK Route9.svg (public domain) for the amber; green / blue / red as the
# UK TSRGD colours the TD signs use (BS 381C 'traffic green' 00703C, 'traffic blue' 1D5CA9 measured on
# the TD direction-sign diagrams of Commons Category:Diagrams of road signs of Hong Kong)
HK_GREEN = (0, 112, 60)
HK_BLUE = (29, 82, 160)
HK_AMBER = (247, 177, 70)          # #F7B146, HK_Route9.svg
HK_RED = (200, 16, 46)
# Shenzhen (GB 5768.2-2022): Commons File:China Expwy G18 sign with name.svg (public domain):
# green #08963B, red #E71F20; blue as the GB 5768.2 guide-sign blue of the Commons diagrams
# (Category:Diagrams of guide signs of China); yellow GB 5768 'yellow'
GB_GREEN = (8, 150, 59)            # #08963B
GB_RED = (231, 31, 32)             # #E71F20
GB_BLUE = (16, 76, 160)
GB_YELLOW = (252, 196, 0)
WHITE = (255, 255, 255)
BLACK = (20, 20, 20)
SPEED_RED = (214, 32, 39)          # prohibition ring red (GB 5768.2 / TSRGD red)

# character heights (m): Chinese, English cap height (plan "Mounts, offsets, sizes")
SIZES = {('hk', 'expressway'): (0.45, 0.30), ('hk', 'urban'): (0.30, 0.20),
         ('sz', 'expressway'): (0.60, 0.36), ('sz', 'urban'): (0.40, 0.24),
         ('hk', 'street'): (0.12, 0.08), ('sz', 'street'): (0.12, 0.08)}

# ---------------------------------------------------------------- fonts
_STATIC = {'sc': ('NotoSansSC[wght].ttf', {'wght': 700}, 'NotoSansSC-Bold.ttf'),
           'tc': ('NotoSansTC[wght].ttf', {'wght': 700}, 'NotoSansTC-Bold.ttf'),
           'en': ('NotoSans[wdth,wght].ttf', {'wdth': 75, 'wght': 600}, 'NotoSans-CondensedSemiBold.ttf'),
           'num': ('NotoSans[wdth,wght].ttf', {'wdth': 75, 'wght': 700}, 'NotoSans-CondensedBold.ttf')}
_paths = {}
_cap = {}
_fcache = {}

def static_fonts(fonts=None):
    """make (once) and return the static font instances: {'sc', 'tc', 'en', 'num'} -> path"""
    fonts = fonts or FONTS
    if _paths: return _paths
    from fontTools.ttLib import TTFont
    from fontTools.varLib import instancer
    out = os.path.join(fonts, 'static'); os.makedirs(out, exist_ok=True)
    for k, (src, axes, name) in _STATIC.items():
        p = os.path.join(out, name)
        if not os.path.exists(p):
            f = TTFont(os.path.join(fonts, src))
            instancer.instantiateVariableFont(f, axes, inplace=True)
            f.save(p)
            print(f'sign_faces: made {name} from {src} {axes}')
        _paths[k] = p
        f = TTFont(p, lazy=True)
        _cap[k] = f['OS/2'].sCapHeight / f['head'].unitsPerEm if k in ('en', 'num') else 1.0
    return _paths

def font(k, px):
    px = max(1, int(round(px)))
    key = (k, px)
    f = _fcache.get(key)
    if f is None:
        f = _fcache[key] = ImageFont.truetype(static_fonts()[k], px, layout_engine=ImageFont.Layout.BASIC)
    return f

REF = 1000
def _len(k, s):
    return font(k, REF).getlength(s) / REF          # advance per 1 em

# A text line: (font key, string, size) where size is the em (Chinese) or the cap height (Latin);
# metrics in metres
def em_of(k, size): return size / _cap[k] if k in ('en', 'num') else size
def line_w(k, s, size, track=0.0):
    static_fonts()
    em = em_of(k, size)
    return _len(k, s) * em + track * size * max(0, len(s) - 1)
def line_h(k, size):
    """box height of a line: Chinese = the em; Latin = cap height + room for descenders"""
    return size if k in ('sc', 'tc') else size * 1.32

# ---------------------------------------------------------------- canvas in metres
class Canvas:
    def __init__(self, w_m, h_m, ppm, bg):
        self.W = max(4, int(round(w_m * ppm))); self.H = max(4, int(round(h_m * ppm)))
        self.kx = self.W * SS / w_m; self.ky = self.H * SS / h_m
        self.img = Image.new('RGB', (self.W * SS, self.H * SS), bg)
        self.d = ImageDraw.Draw(self.img)
    def X(self, x): return x * self.kx
    def Y(self, y): return y * self.ky
    def rect(self, x0, y0, x1, y1, fill, r=0.0):
        box = [self.X(x0), self.Y(y0), self.X(x1) - 1, self.Y(y1) - 1]
        if r > 0: self.d.rounded_rectangle(box, radius=self.X(r), fill=fill)
        else: self.d.rectangle(box, fill=fill)
    def ellipse(self, x0, y0, x1, y1, fill):
        self.d.ellipse([self.X(x0), self.Y(y0), self.X(x1) - 1, self.Y(y1) - 1], fill=fill)
    def poly(self, pts, fill):
        self.d.polygon([(self.X(x), self.Y(y)) for x, y in pts], fill=fill)
    def text(self, x, y_top, k, s, size, fill, track=0.0):
        """a line with its box top at y_top (metres); Chinese: em box; Latin: cap height box"""
        em = em_of(k, size)
        f = font(k, self.Y(em))
        if k in ('sc', 'tc'):
            base = y_top + 0.88 * size                # Noto CJK: ideographic em box 880 / -120
        else:
            base = y_top + size                       # cap line at y_top
        if not track:
            self.d.text((self.X(x), self.Y(base)), s, font=f, fill=fill, anchor='ls')
            return
        cx = x
        for ch in s:
            self.d.text((self.X(cx), self.Y(base)), ch, font=f, fill=fill, anchor='ls')
            cx += _len(k, ch) * em + track * size
    def done(self):
        return self.img.reduce(SS).convert('RGBA')

# ---------------------------------------------------------------- elements (size(), draw())
def zh_key(region): return 'tc' if region == 'hk' else 'sc'

def arrow_poly(kind, cx, cy, s, heavy):
    """arrow of size s (box) centred at cx, cy; kinds up, up_left, up_right, left, right"""
    hw = 0.17 if heavy else 0.10            # shaft half width (GB arrows are heavier than Worboys)
    hh = 0.46 if heavy else 0.40            # head half width
    hl = 0.42 if heavy else 0.40            # head length
    pts = [(-hw, 0.5), (-hw, -0.5 + hl), (-hh, -0.5 + hl), (0, -0.5), (hh, -0.5 + hl), (hw, -0.5 + hl), (hw, 0.5)]
    ang = {'up': 0, 'up_left': -45, 'up_right': 45, 'left': -90, 'right': 90}[kind]
    a = math.radians(ang); sc = s * (0.82 if ang % 90 else 1.0)
    ca, sa = math.cos(a), math.sin(a)
    return [(cx + (x * ca - y * sa) * sc, cy + (x * sa + y * ca) * sc) for x, y in pts]

def shield_size(region, ref, C):
    """route marker size (w, h) in metres"""
    if region == 'hk':
        h = 1.05 * C
        return max(h * 0.999, line_w('num', ref, 0.5 * h) + 0.3 * h), h
    kind = gb_route_kind(ref)
    h = 1.15 * C
    w = max(h * 1.04, line_w('num', ref, 0.42 * h) + 0.36 * h)
    return w, h

def gb_route_kind(ref):
    """GB 5768 route marker: national / provincial expressway, national / provincial road"""
    r = ref.strip().upper()
    if len(r) >= 2 and r[0] in 'GS' and r[1:].isdigit():
        n = len(r) - 1
        if r[0] == 'G': return 'g_expressway' if n in (1, 2, 4) else 'g_road'
        return 's_expressway' if n in (1, 2) else 's_road'
    return 'other'

def draw_shield(cv, x, y, region, ref, C):
    w, h = shield_size(region, ref, C)
    if region == 'hk':
        # HK_Route9.svg: flat top, straight sides to 0.40 h, then curves meeting at the bottom point
        pts = [(x, y), (x + w, y), (x + w, y + 0.40 * h)]
        for i in range(1, 25):
            t = i / 24
            px = x + w - 0.5 * w * (t ** 1.6)
            py = y + 0.40 * h + 0.60 * h * math.sin(t * math.pi / 2)
            pts.append((px, py))
        for i in range(23, 0, -1):
            t = i / 24
            px = x + 0.5 * w * (t ** 1.6)
            py = y + 0.40 * h + 0.60 * h * math.sin(t * math.pi / 2)
            pts.append((px, py))
        pts.append((x, y + 0.40 * h))
        cv.poly(pts, HK_AMBER)
        cap = 0.48 * h
        tw = line_w('num', ref, cap)
        cv.text(x + (w - tw) / 2, y + 0.16 * h, 'num', ref, cap, BLACK)
        return w, h
    kind = gb_route_kind(ref)
    r = 0.12 * h
    if kind in ('g_expressway', 's_expressway'):
        # G18 sign: green outline, white ring, red (national) / yellow (provincial) header, green body
        cv.rect(x, y, x + w, y + h, GB_GREEN, r)
        b = 0.035 * h
        cv.rect(x + b, y + b, x + w - b, y + h - b, WHITE, r * 0.8)
        b2 = 0.075 * h
        cv.rect(x + b2, y + b2, x + w - b2, y + h - b2, GB_GREEN, r * 0.6)
        hdr = GB_RED if kind == 'g_expressway' else GB_YELLOW
        cv.rect(x + b2, y + b2, x + w - b2, y + 0.30 * h, hdr, r * 0.6)
        cv.rect(x + b2, y + 0.20 * h, x + w - b2, y + 0.30 * h, hdr)
        label = '国家高速' if kind == 'g_expressway' else '广东高速'
        lc = 0.12 * h
        lw = line_w('sc', label, lc, 0.3)
        cv.text(x + (w - lw) / 2, y + 0.135 * h, 'sc', label, lc, WHITE if kind == 'g_expressway' else BLACK, 0.3)
        cap = 0.42 * h
        tw = line_w('num', ref, cap)
        cv.text(x + (w - tw) / 2, y + 0.42 * h, 'num', ref, cap, WHITE)
        return w, h
    bg, fg = {'g_road': (GB_RED, WHITE), 's_road': (GB_YELLOW, BLACK)}.get(kind, (WHITE, BLACK))
    cv.rect(x, y, x + w, y + h, fg if kind != 'other' else BLACK, r)
    b = 0.05 * h
    cv.rect(x + b, y + b, x + w - b, y + h - b, bg, r * 0.7)
    cap = 0.46 * h
    tw = line_w('num', ref, cap)
    cv.text(x + (w - tw) / 2, y + 0.27 * h, 'num', ref, cap, fg)
    return w, h

def exit_size(region, ex, C, E):
    if region == 'hk':
        # TD exit number plate (photos hk_route3_tsing_kwai_gantry, hk_route9_exit21_tuen_mun):
        # black, a white inner border, "EXIT" over 出 at the left, the number
        h = 1.0 * C
        lw = max(line_w('en', 'EXIT', 0.20 * h), line_w('tc', '出', 0.40 * h))
        return 0.14 * h + lw + 0.10 * h + line_w('num', ex, 0.62 * h) + 0.16 * h, h
    h = 1.15 * C                                  # GB 5768.2-2022 exit number panel (路 49a)
    return line_w('sc', '出口', 0.40 * h, 0.25) + 0.30 * h + max(1.25 * h, line_w('num', ex, 0.5 * h) + 0.55 * h), h

def draw_exit(cv, x, y, region, ex, C, E, bg):
    w, h = exit_size(region, ex, C, E)
    if region == 'hk':
        cv.rect(x, y, x + w, y + h, BLACK, 0.08 * h)
        cv.rect(x + 0.05 * h, y + 0.05 * h, x + w - 0.05 * h, y + h - 0.05 * h, WHITE, 0.06 * h)
        cv.rect(x + 0.09 * h, y + 0.09 * h, x + w - 0.09 * h, y + h - 0.09 * h, BLACK, 0.04 * h)
        lw = max(line_w('en', 'EXIT', 0.20 * h), line_w('tc', '出', 0.40 * h))
        lx = x + 0.14 * h
        cv.text(lx + (lw - line_w('en', 'EXIT', 0.20 * h)) / 2, y + 0.15 * h, 'en', 'EXIT', 0.20 * h, WHITE)
        cv.text(lx + (lw - line_w('tc', '出', 0.40 * h)) / 2, y + 0.44 * h, 'tc', '出', 0.40 * h, WHITE)
        cap = 0.62 * h
        cv.text(lx + lw + 0.10 * h, y + 0.19 * h, 'num', ex, cap, WHITE)
        return w, h
    # green panel, white border, 出口, the number in a white ellipse in green numerals
    cv.rect(x, y, x + w, y + h, WHITE, 0.12 * h)
    b = 0.04 * h
    cv.rect(x + b, y + b, x + w - b, y + h - b, GB_GREEN, 0.10 * h)
    zc = 0.40 * h
    cv.text(x + 0.15 * h, y + 0.30 * h, 'sc', '出口', zc, WHITE, 0.25)
    ex0 = x + 0.15 * h + line_w('sc', '出口', zc, 0.25) + 0.15 * h
    cv.ellipse(ex0, y + 0.13 * h, x + w - 0.1 * h, y + h - 0.13 * h, WHITE)
    cap = 0.5 * h
    cv.text(ex0 + (x + w - 0.1 * h - ex0 - line_w('num', ex, cap)) / 2, y + 0.25 * h, 'num', ex, cap, GB_GREEN)
    return w, h

# ---------------------------------------------------------------- direction sign
def _dir_geometry(region, style, content, C, E):
    """column geometry of a direction face at character heights C / E; returns (W, H, cols)"""
    zk = zh_key(region)
    m = 0.5 * C
    gap_ez, gap_d = 0.22 * C, 0.42 * C
    cols = []
    for br in content['branches']:
        lines = []                                   # (key, text, size)
        for zh, en in br['lines']:
            pair = []
            if region == 'hk':
                if en: pair.append(('en', en, E))
                if zh: pair.append((zk, zh, C))
            else:
                if zh: pair.append((zk, zh, C))
                if en: pair.append(('en', en, E))
            lines.append(pair)
        head = []
        if br.get('exit'): head.append(('exit', br['exit']) + exit_size(region, br['exit'], C, E))
        for r in br.get('refs', [])[:2]: head.append(('shield', r) + shield_size(region, r, C))
        head_w = sum(h[2] for h in head) + 0.25 * C * max(0, len(head) - 1)
        head_h = max([h[3] for h in head], default=0.0)
        tw, th = head_w, head_h + (0.3 * C if head and lines else 0.0)
        for i, pair in enumerate(lines):
            for j, (k, s, sz) in enumerate(pair):
                tw = max(tw, line_w(k, s, sz, 0.05 if k != 'en' else 0.0))
                th += line_h(k, sz) + (gap_ez if j + 1 < len(pair) else 0.0)
            if i + 1 < len(lines): th += gap_d
        ah = min(max(1.6 * C, 0.75 * th), 2.6 * C)
        aw = ah * 0.8
        left = br.get('arrow', 'up') in ('up', 'up_left', 'left')
        cols.append(dict(lines=lines, head=head, tw=tw, th=th, aw=aw, ah=ah, left=left,
                         w=aw + 0.35 * C + tw, h=max(th, ah)))
    div = 0.06 * C
    W = 2 * m + sum(c['w'] for c in cols) + (len(cols) - 1) * (1.0 * C + div)
    H = 2 * m + max(c['h'] for c in cols)
    dist = content.get('distance')
    if dist: H += 1.25 * E + 0.15 * C
    return W, H, cols

def dir_style_colour(region, style):
    if region == 'hk': return HK_GREEN if style == 'expressway' else HK_BLUE
    return GB_GREEN if style == 'expressway' else GB_BLUE

def fit_direction(region, style, content, clamp):
    """scale and line drops so the face fits clamp (w, h): (C, E, content, W, H, scale, dropped)"""
    C0, E0 = SIZES[(region, style)]
    content = json.loads(json.dumps(content))
    dropped = 0
    while True:
        W, H, _ = _dir_geometry(region, style, content, C0, E0)
        s = min(1.0, clamp[0] / W, clamp[1] / H)
        # text scaled down to >= 60 % to fit, else the last line dropped (a face with one line per
        # branch that still does not fit keeps its smaller scale; road_signs.py counts it)
        if s >= 0.6 or all(len(b['lines']) <= 1 for b in content['branches']):
            C, E = C0 * s, E0 * s
            W, H, _ = _dir_geometry(region, style, content, C, E)
            return C, E, content, W, H, s, dropped
        # drop the last line of the column with the most lines
        b = max(content['branches'], key=lambda b: len(b['lines']))
        b['lines'].pop(); dropped += 1

def layout_direction(region, style, content, ppm, clamp=(6.0, 3.5)):
    C, E, content, W, H, s, dropped = fit_direction(region, style, content, clamp)
    _, _, cols = _dir_geometry(region, style, content, C, E)
    bg = dir_style_colour(region, style)
    cv = Canvas(W, H, ppm, bg)
    # white border (TD / GB: a white border line inside a narrow band of the background colour)
    r = 0.35 * C; inset = 0.05 * C; bw = 0.07 * C
    cv.rect(0, 0, W, H, bg)
    cv.rect(inset, inset, W - inset, H - inset, WHITE, r)
    cv.rect(inset + bw, inset + bw, W - inset - bw, H - inset - bw, bg, max(0.0, r - bw))
    m = 0.5 * C
    x = m
    heavy = region == 'sz'
    body_h = max(c['h'] for c in cols)
    for ci, c in enumerate(cols):
        y0 = m
        ax = x if c['left'] else x + c['tw'] + 0.35 * C
        tx = x + c['aw'] + 0.35 * C if c['left'] else x
        cv.poly(arrow_poly(content['branches'][ci].get('arrow', 'up'), ax + c['aw'] / 2, y0 + body_h / 2, c['ah'], heavy), WHITE)
        y = y0 + (body_h - c['th']) / 2
        if c['head']:
            hx = tx
            hh = max(h[3] for h in c['head'])
            for h in c['head']:
                if h[0] == 'exit': draw_exit(cv, hx, y + (hh - h[3]) / 2, region, h[1], C, E, bg)
                else: draw_shield(cv, hx, y + (hh - h[3]) / 2, region, h[1], C)
                hx += h[2] + 0.25 * C
            y += hh + (0.3 * C if c['lines'] else 0.0)
        for i, pair in enumerate(c['lines']):
            for j, (k, sx, sz) in enumerate(pair):
                cv.text(tx, y, k, sx, sz, WHITE, 0.05 if k != 'en' else 0.0)
                y += line_h(k, sz) + (0.22 * C if j + 1 < len(pair) else 0.0)
            y += 0.42 * C
        x += c['w']
        if ci + 1 < len(cols):
            x += 0.5 * C
            cv.rect(x, m * 0.6, x + 0.06 * C, H - m * 0.6, WHITE)
            x += 0.06 * C + 0.5 * C
    if content.get('distance'):
        d = content['distance']
        s_ = f'{d / 1000:g} km' if d >= 1000 else f'{int(d)} m'
        cv.text(W - m - line_w('en', s_, E), H - m - 1.1 * E, 'en', s_, E, WHITE)
    return W, H, cv.done(), dict(scale=round(s, 3), dropped=dropped)

# ---------------------------------------------------------------- street name plate
def plate_size(region, zh, en):
    C, E = SIZES[(region, 'street')]
    zk = zh_key(region)
    m = 0.5 * C
    tw = max(line_w(zk, zh, C, 0.08) if zh else 0, line_w('en', en, E) if en else 0)
    th = (line_h(zk, C) if zh else 0) + (line_h('en', E) if en else 0) + (0.25 * C if zh and en else 0)
    H = th + 2 * m
    cap = 0.385 * H if region == 'hk' else 0.0       # HK-Street-name-plate-left.svg: end cap 5.29 / 13.76
    return tw + 2 * m + 2 * cap, H

def layout_plate(region, zh, en, ppm):
    C, E = SIZES[(region, 'street')]
    zk = zh_key(region)
    W, H = plate_size(region, zh, en)
    m = 0.5 * C
    if region == 'hk':
        cv = Canvas(W, H, ppm, WHITE)
        cap = 0.385 * H
        b = 0.045 * H                                 # black top / bottom border (the end cap's 0.46 / 13.76)
        cv.rect(0, 0, W, b, BLACK); cv.rect(0, H - b, W, H, BLACK)
        for side in (0, 1):                           # black end caps with the white point of the plate
            x0 = 0 if side == 0 else W - cap
            cv.rect(x0, 0, x0 + cap, H, BLACK)
            if side == 0: tri = [(cap, 0.045 * H), (cap, 0.955 * H), (0.115 * cap, 0.5 * H)]
            else: tri = [(W - cap, 0.045 * H), (W - cap, 0.955 * H), (W - 0.115 * cap, 0.5 * H)]
            cv.poly(tri, WHITE)
        y = m
        if en:
            cv.text((W - line_w('en', en, E)) / 2, y, 'en', en, E, BLACK); y += line_h('en', E) + 0.25 * C
        if zh:
            cv.text((W - line_w(zk, zh, C, 0.08)) / 2, y, zk, zh, C, BLACK, 0.08)
        return W, H, cv.done()
    cv = Canvas(W, H, ppm, GB_BLUE)
    r = 0.25 * C; inset = 0.06 * C; bw = 0.08 * C
    cv.rect(inset, inset, W - inset, H - inset, WHITE, r)
    cv.rect(inset + bw, inset + bw, W - inset - bw, H - inset - bw, GB_BLUE, max(0.0, r - bw))
    y = m
    if zh:
        cv.text((W - line_w(zk, zh, C, 0.08)) / 2, y, zk, zh, C, WHITE, 0.08); y += line_h(zk, C) + 0.25 * C
    if en:
        cv.text((W - line_w('en', en, E)) / 2, y, 'en', en, E, WHITE)
    return W, H, cv.done()

# ---------------------------------------------------------------- speed limit disc
def disc_size(value): return 1.2 if value >= 80 else 0.9

def layout_speed(region, value, px):
    """square image of px; the disc fills it (outside: the ring red, for mip bleeding)"""
    D = disc_size(value)
    # GB 5768.2-2022 figure 64 (PDF page 47): a thin white rim outside the red ring; the HK TD
    # diagrams (Commons 'SVG prohibitory road signs of Hong Kong') have the red ring to the edge
    rim = 0.02 * D if region == 'sz' else 0.0
    cv = Canvas(D, D, px / D, WHITE if rim else SPEED_RED)
    ring = 0.10 * D if region == 'sz' else 0.085 * D     # GB 5768.2 ring 0.1 D; TSRGD about D / 12
    cv.ellipse(0, 0, D, D, WHITE if rim else SPEED_RED)
    cv.ellipse(rim, rim, D - rim, D - rim, SPEED_RED)
    cv.ellipse(rim + ring, rim + ring, D - rim - ring, D - rim - ring, WHITE)
    s = str(value)
    cap = (0.40 if len(s) <= 2 else 0.33) * D
    w = line_w('num', s, cap)
    if w > 0.68 * D: cap *= 0.68 * D / w; w = line_w('num', s, cap)
    cv.text((D - w) / 2, (D - cap) / 2, 'num', s, cap, BLACK)
    return D, D, cv.done()

# ---------------------------------------------------------------- packing
def pack(faces, page_px=PAGE):
    """faces: list of (key, w_px, h_px). Shelf packing (tallest first) with GUTTER around each.
    Returns {key: (x, y)} of the face's top-left inside the page, or None when it overflows."""
    order = sorted(faces, key=lambda f: (-f[2], -f[1], str(f[0])))
    pos = {}
    x = y = 0; shelf = 0
    for key, w, h in order:
        W, H = w + 2 * GUTTER, h + 2 * GUTTER
        if W > page_px: return None
        if x + W > page_px:
            y += shelf; x = 0; shelf = 0
        if y + H > page_px: return None
        pos[key] = (x + GUTTER, y + GUTTER)
        x += W; shelf = max(shelf, H)
    return pos

def compose(images, pos, page_px=PAGE):
    """the page RGBA with every face and its edge-colour gutter; uv rects (u0, v0, u1, v1), v up"""
    page = np.zeros((page_px, page_px, 4), np.uint8)
    page[..., 3] = 255
    uv = {}
    for key, img in images.items():
        x, y = pos[key]
        a = np.asarray(img.convert('RGBA'))
        h, w = a.shape[:2]
        pad = np.pad(a, ((GUTTER, GUTTER), (GUTTER, GUTTER), (0, 0)), mode='edge')
        page[y - GUTTER:y + h + GUTTER, x - GUTTER:x + w + GUTTER] = pad
        uv[key] = (x / page_px, 1 - (y + h) / page_px, (x + w) / page_px, 1 - y / page_px)
    return Image.fromarray(page[..., :3], 'RGB'), uv

# ---------------------------------------------------------------- sample sheet
def samples(out):
    os.makedirs(out, exist_ok=True)
    tiles = []
    def add(label, img):
        tiles.append((label, img))
    w, h, im, _ = layout_direction('hk', 'expressway', {'branches': [
        {'lines': [('廈村', 'Ha Tsuen')], 'arrow': 'up_left', 'exit': '2'},
        {'lines': [('深圳灣', 'Shenzhen Bay'), ('天水圍', 'Tin Shui Wai')], 'refs': ['10'], 'arrow': 'up'}], 'distance': 250}, 64, (8, 4))
    add('HK expressway: Ha Tsuen (gantry)', im)
    w, h, im, _ = layout_direction('hk', 'urban', {'branches': [
        {'lines': [('中區', 'Central')], 'refs': ['4'], 'arrow': 'up_left'},
        {'lines': [('西營盤', 'Sai Ying Pun'), ('上環', 'Sheung Wan')], 'arrow': 'up_right'}], 'distance': 150}, 64, (6, 3.5))
    add('HK urban: Central exit, route 4', im)
    w, h, im, _ = layout_direction('sz', 'expressway', {'branches': [
        {'lines': [('沙河西路', 'Shahe West Road')], 'exit': '93', 'arrow': 'up_right'},
        {'lines': [('广深沿江高速', 'Guangshen Yanjiang Expressway')], 'refs': ['S3'], 'arrow': 'up'}], 'distance': 250}, 64, (8, 4))
    add('SZ expressway: 沙河西路 exit 93, S3', im)
    w, h, im, _ = layout_direction('sz', 'urban', {'branches': [
        {'lines': [('科苑南路', 'Keyuan South Road')], 'refs': ['G107'], 'arrow': 'left'},
        {'lines': [('滨海大道', 'Binhai Avenue')], 'refs': ['G4'], 'arrow': 'up'}], 'distance': 150}, 64, (6, 3.5))
    add('SZ urban: blue, G107 / G4 shields', im)
    add('HK street: Garden Road', layout_plate('hk', '花園道', 'Garden Road', 128)[2])
    add('HK street: Eastern Street', layout_plate('hk', '東邊街', 'Eastern Street', 128)[2])
    add('SZ street: 登良路', layout_plate('sz', '登良路', 'Dengliang Road', 128)[2])
    for reg in ('hk', 'sz'):
        for v in (70, 100):
            add(f'{reg} speed {v}', layout_speed(reg, v, 256)[2])
    # sheet: tiles scaled to 2x for viewing, with labels
    pad = 24
    rows = []
    for label, im in tiles:
        k = 2 if im.width < 900 else 1
        rows.append((label, im.resize((im.width * k, im.height * k), Image.NEAREST)))
    W = max(r[1].width for r in rows) + 2 * pad
    H = sum(r[1].height + 40 for r in rows) + pad
    sheet = Image.new('RGB', (W, H), (128, 128, 128))
    d = ImageDraw.Draw(sheet)
    y = pad
    lf = font('sc', 22)
    for label, im in rows:
        d.text((pad, y), label, font=lf, fill=(0, 0, 0))
        sheet.paste(im.convert('RGB'), (pad, y + 30))
        y += im.height + 40
    p = os.path.join(out, 'faces_samples.jpg')
    sheet.save(p, quality=92)
    print('sign_faces: wrote', p, sheet.size)

if __name__ == '__main__':
    if len(sys.argv) > 2: FONTS = sys.argv[2]
    static_fonts(FONTS)
    samples(sys.argv[1] if len(sys.argv) > 1 else 'faces')

"""Design mock of the Apple-style HUD at iPhone 13 resolution (2532 x 1170, 3 px per pt), composited
in linear light like the game (URP, linear colour space), over a screenshot (e.g. from autoshot).
The minimap is drawn from the real corridor data (roads.bytes, route_track.json, heightgrid.bytes).
Used to settle sizes, opacity and the minimap look before writing the C# (PeakRoadHud.cs); it
repeats the layout by hand, so it shows the design, not the game.
usage: HUD_FONTS=<dir with InterDisplay-SemiBold.ttf and NotoSansSC-500.ttf> \
       python hud_mock.py <background.jpg> <out.png> [route s in m]
(NotoSansSC-500.ttf: the variable Noto Sans SC instanced at weight 500 with fontTools.varLib.instancer)
"""
import gzip, json, math, struct, sys
import numpy as np
from PIL import Image, ImageDraw, ImageFont

import os
REPO = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), '../..'))
F = os.environ.get('HUD_FONTS', '.') + '/'
INTER = F + 'InterDisplay-SemiBold.ttf'
NOTO = F + 'NotoSansSC-500.ttf'
W, H, S = 2532, 1170, 3.0
SAFE_L, SAFE_R, SAFE_B, SAFE_T = 47, 47, 21, 0
CW, CH = W / S, H / S

def lin(c): c = np.asarray(c, np.float32) / 255.0; return np.where(c <= 0.04045, c / 12.92, ((c + 0.055) / 1.055) ** 2.4)
def srgb(c): c = np.clip(c, 0, 1); return np.where(c <= 0.0031308, c * 12.92, 1.055 * c ** (1 / 2.4) - 0.055)

bg = Image.open(sys.argv[1]).convert('RGB')
sc = max(W / bg.width, H / bg.height)
bg = bg.resize((round(bg.width * sc), round(bg.height * sc)), Image.LANCZOS)
ox, oy = (bg.width - W) // 2, (bg.height - H) // 2
canvas = lin(np.array(bg.crop((ox, oy, ox + W, oy + H)), np.float32))

def over(x0, y0, rgb, a):
    """straight-alpha layer (linear rgb HxWx3, alpha HxW) over the canvas at pixel x0, y0"""
    h, w = a.shape
    sx, sy = max(0, -x0), max(0, -y0)
    x1, y1 = min(W, x0 + w), min(H, y0 + h)
    X0, Y0 = max(0, x0), max(0, y0)
    if x1 <= X0 or y1 <= Y0: return
    a = a[sy:sy + y1 - Y0, sx:sx + x1 - X0, None]; rgb = rgb[sy:sy + y1 - Y0, sx:sx + x1 - X0]
    canvas[Y0:y1, X0:x1] = canvas[Y0:y1, X0:x1] * (1 - a) + rgb * a

def sdf_rrect(px, py, hw, hh, r):
    qx = np.abs(px) - hw + r; qy = np.abs(py) - hh + r
    return np.hypot(np.maximum(qx, 0), np.maximum(qy, 0)) + np.minimum(np.maximum(qx, qy), 0) - r

def panel(x, y, w, h, r, fill=(16, 18, 24), alpha=0.74, rim=1.0, shadow=0.28, tint=None, tint_a=0.0):
    """glass panel at pt coordinates: soft shadow, dark translucent fill (+ optional colour tint),
    a light sheen at the top and a specular rim brighter towards the top"""
    pad = 14
    X0, Y0 = int((x - pad) * S), int((y - pad) * S)
    w_px, h_px = int((w + 2 * pad) * S), int((h + 2 * pad) * S)
    yy, xx = np.mgrid[0:h_px, 0:w_px].astype(np.float32) + 0.5
    cx, cy = (x + w / 2) * S - X0, (y + h / 2) * S - Y0
    d = sdf_rrect(xx - cx, yy - cy, w * S / 2, h * S / 2, r * S)
    # shadow: offset 2 pt down, ~10 pt soft
    ds = sdf_rrect(xx - cx, yy - cy - 2 * S, w * S / 2, h * S / 2, r * S)
    sa = shadow * np.clip(1 - (ds + 2 * S) / (10 * S), 0, 1) ** 2
    over(X0, Y0, np.zeros((h_px, w_px, 3), np.float32), sa * (d > -1))
    cov = np.clip(0.5 - d, 0, 1)
    col = np.broadcast_to(lin(fill), (h_px, w_px, 3)).copy()
    a = np.full((h_px, w_px), alpha, np.float32)
    if tint is not None:
        col = col * (1 - tint_a) + lin(tint) * tint_a
        a = a * (1 - tint_a) + tint_a * 0.95
    # top sheen: white 7 % fading over the top 40 % of the panel
    t = np.clip(1 - (yy - (y * S - Y0)) / (h * S * 0.45), 0, 1)
    col = col * (1 - 0.07 * t[..., None]) + 0.07 * t[..., None]
    over(X0, Y0, col, a * cov)
    # rim: 0.5 pt inside the edge, brighter where the edge faces up
    if rim > 0:
        gy, gx = np.gradient(d)
        n = np.hypot(gx, gy) + 1e-6
        up = np.clip(-(gy / n) * 0.8 - (gx / n) * 0.25, 0, 1)
        rw = 0.5 * S
        band = np.clip(0.5 - d, 0, 1) * np.clip((d + rw) + 0.5, 0, 1)
        ra = rim * (0.10 + 0.36 * up) * band
        over(X0, Y0, np.ones((h_px, w_px, 3), np.float32), ra)

fonts = {}
def font(path, pt):
    k = (path, pt)
    if k not in fonts: fonts[k] = ImageFont.truetype(path, round(pt * S))
    return fonts[k]

def text(x, y, s, path, pt, color=(255, 255, 255), alpha=1.0, anchor='ls'):
    f = font(path, pt)
    l, t, r, b = f.getbbox(s, anchor=anchor)
    pad = 4
    im = Image.new('L', (r - l + 2 * pad, b - t + 2 * pad), 0)
    ImageDraw.Draw(im).text((pad - l, pad - t), s, font=f, fill=255, anchor=anchor)
    a = np.array(im, np.float32) / 255 * alpha
    X0, Y0 = int(x * S) + l - pad, int(y * S) + t - pad
    over(X0, Y0, np.broadcast_to(lin(color), a.shape + (3,)).copy(), a)
    return (r - l) / S

def width(s, path, pt):
    f = font(path, pt); l, t, r, b = f.getbbox(s, anchor='ls'); return (r - l) / S

def capsule(x, y, w, h, color, alpha=1.0):
    X0, Y0 = int((x - 1) * S), int((y - 1) * S)
    w_px, h_px = int((w + 2) * S) + 1, int((h + 2) * S) + 1
    yy, xx = np.mgrid[0:h_px, 0:w_px].astype(np.float32) + 0.5
    d = sdf_rrect(xx - ((x + w / 2) * S - X0), yy - ((y + h / 2) * S - Y0), w * S / 2, h * S / 2, min(w, h) * S / 2)
    over(X0, Y0, np.broadcast_to(lin(color), (h_px, w_px, 3)).copy(), alpha * np.clip(0.5 - d, 0, 1))

WHITE = (255, 255, 255); SEC = (235, 235, 245); CYAN = (100, 210, 255); BLUE = (10, 132, 255)
YELLOW = (255, 214, 10); ORANGE = (255, 159, 10); RED = (255, 69, 58); GREEN = (48, 209, 88)

L = SAFE_L + 14; R = CW - SAFE_R - 14; T = SAFE_T + 10; B = CH - SAFE_B - 12

# ---- race card (top left)
cw_, ch_ = 190, 112
panel(L, T, cw_, ch_, 20)
x = L + 16
lw = text(x, T + 30, '检查点', NOTO, 12, SEC, 0.62)
text(x + lw + 6, T + 31, '2/6', INTER, 20, CYAN)
text(L + cw_ - 16, T + 30, '12.4/54.2 km', INTER, 12, SEC, 0.62, anchor='rs')
capsule(x, T + 40, cw_ - 32, 4, WHITE, 0.18)
capsule(x, T + 40, (cw_ - 32) * 12.4 / 54.2, 4, CYAN)
text(x, T + 78, '4:34.62', INTER, 31, WHITE)
lw = text(x, T + 99, '最佳', NOTO, 12, SEC, 0.62)
text(x + lw + 6, T + 99, '23:12.40', INTER, 13, YELLOW)

# ---- speed card (top right)
sx = R - cw_
panel(sx, T, cw_, ch_, 20)
uw = width('km/h', INTER, 14)
text(R - 16, T + 58, 'km/h', INTER, 14, SEC, 0.62, anchor='rs')
text(R - 16 - uw - 5, T + 58, '189', INTER, 54, WHITE, anchor='rs')
n, gap = 24, 2.5
bw = (cw_ - 32 - gap * (n - 1)) / n
power = 0.85
for i in range(n):
    f = (i + 0.5) / n
    on = f <= power
    c = CYAN if f < 0.6 else (ORANGE if f < 0.9 else RED)
    capsule(sx + 16 + i * (bw + gap), T + 70, bw, 7, c if on else WHITE, 1.0 if on else 0.16)
pw = width('85%', INTER, 13)
text(R - 16, T + 98, '85%', INTER, 13, WHITE, anchor='rs')
text(R - 16 - pw - 5, T + 98, '功率', NOTO, 12, SEC, 0.62, anchor='rs')

# ---- island (top centre)
name, sub = '深圳灣公路大橋', 'Shenzhen Bay Bridge'
w1, w2 = width(name, NOTO, 15), width(sub, INTER, 12)
iw = 5 + 26 + 9 + w1 + 7 + w2 + 16
ix = CW / 2 - iw / 2
panel(ix, T, iw, 36, 18)
capsule(ix + 5, T + 5, 26, 26, CYAN, 0.22)
text(ix + 5 + 13, T + 23.5, '▲', INTER, 13, CYAN, anchor='ms')
text(ix + 5 + 26 + 9, T + 23.5, name, NOTO, 15, WHITE)
text(ix + 5 + 26 + 9 + w1 + 7, T + 23, sub, INTER, 12, SEC, 0.62)
# diagnostics under it
d1 = '60 fps · HDR · 80% · 4x · 档 0 · 正常'
d2 = 'CPU 9.1 GPU 12.4* · 812 绘制 · 1.42M 三角 · 1234 MB'
dw = max(width(d1, NOTO, 10), width(d2, NOTO, 10)) + 20
panel(CW / 2 - dw / 2, T + 42, dw, 32, 10, alpha=0.45, rim=0.6, shadow=0.15)
text(CW / 2, T + 55, d1, NOTO, 10, SEC, 0.75, anchor='ms')
text(CW / 2, T + 68, d2, NOTO, 10, SEC, 0.75, anchor='ms')

# ---- toolbar (right)
ty = T + ch_ + 10
items = [('↻', '重来'), (None, '视角 近'), ('⇥', '下一段'), ('||', None)]
ws = []
for ic, lab in items:
    w = 0
    if ic and ic != '||': w += width(ic, INTER, 15) + 5
    if ic == '||': w += 14
    if lab: w += width(lab, NOTO, 14)
    ws.append(w + 22)
tw = sum(ws)
tx = R - tw
panel(tx, ty, tw, 40, 20)
cx = tx
for (ic, lab), w in zip(items, ws):
    xx = cx + 11
    if ic == '||':
        capsule(xx + 2, ty + 13, 4, 14, WHITE); capsule(xx + 9, ty + 13, 4, 14, WHITE)
    else:
        if ic: xx += text(xx, ty + 25.5, ic, INTER, 15, WHITE) + 5
        text(xx, ty + 25, lab, NOTO, 14, WHITE)
    cx += w
    if cx < tx + tw - 1: capsule(cx - 0.5, ty + 11, 1, 18, WHITE, 0.15)

# ---- minimap (left, under the race card), from the real corridor roads
my = T + ch_ + 10; mw, mh = 190, 124
panel(L, my, mw, mh, 20, alpha=0.0, rim=0.0)
def load_roads():
    b = gzip.open(REPO + '/Assets/PeakRoad/Resources/Corridor/roads.bytes').read()
    n = struct.unpack_from('<I', b, 4)[0]; o = 8; out = []
    for _ in range(n):
        cls, lanes, side, flags = b[o:o + 4]; wd, npt = struct.unpack_from('<fI', b, o + 4); o += 12
        pts = np.frombuffer(b, np.float32, npt * 3, o).reshape(-1, 3); o += npt * 12
        out.append((cls, flags, wd, pts[:, [0, 2]].astype(np.float64)))
    return out
roads = load_roads()
route = json.load(open(REPO + '/Assets/PeakRoad/Resources/Corridor/route_track.json'))
rp = np.array(route['points'], np.float64)[:, :2]
rs = np.concatenate([[0], np.cumsum(np.hypot(*np.diff(rp, axis=0).T))])
at = float(sys.argv[3]) if len(sys.argv) > 3 else 6500.0
k = int(np.searchsorted(rs, at))
car = rp[k]; tan = rp[min(k + 5, len(rp) - 1)] - rp[max(k - 5, 0)]; yaw = math.atan2(tan[0], tan[1])
viewW = 900.0                                  # metres across the map
mpx = viewW / (mw * S)                         # metres per output pixel
w_px, h_px = int(mw * S), int(mh * S)
yy, xx = np.mgrid[0:h_px, 0:w_px].astype(np.float64) + 0.5
lx = (xx / w_px - 0.5) * viewW; ly = ((1 - yy / h_px) - 0.38) * viewW * mh / mw
c, s_ = math.cos(yaw), math.sin(yaw)
wx = car[0] + lx * c + ly * s_; wz = car[1] - lx * s_ + ly * c
def seg_dist(px, pz, a, b):
    ab = b - a; L2 = max(ab @ ab, 1e-9)
    t = np.clip(((px - a[0]) * ab[0] + (pz - a[1]) * ab[1]) / L2, 0, 1)
    return np.hypot(px - (a[0] + t * ab[0]), pz - (a[1] + t * ab[1]))
minor = np.full(xx.shape, 1e9); major = np.full(xx.shape, 1e9)
rad = viewW * 0.9
for cls, flags, wd, pts in roads:
    if np.min(np.hypot(pts[:, 0] - car[0], pts[:, 1] - car[1])) > rad: continue
    for i in range(len(pts) - 1):
        a, b = pts[i], pts[i + 1]
        if min(np.hypot(*(a - car)), np.hypot(*(b - car))) > rad: continue
        d = seg_dist(wx, wz, a, b)
        if cls <= 2 or flags & 32: np.minimum(major, d, out=major)
        else: np.minimum(minor, d, out=minor)
rd = np.full(xx.shape, 1e9)
near = np.where(np.hypot(rp[:, 0] - car[0], rp[:, 1] - car[1]) < rad)[0]
for i in near[:-1]:
    np.minimum(rd, seg_dist(wx, wz, rp[i], rp[i + 1]), out=rd)
def cov(d, half_m): return np.clip((half_m - d) / mpx + 0.5, 0, 1)
land = lin((44, 46, 52)); water = lin((28, 44, 66))
# water: the height grid mask
hb = gzip.open(REPO + '/Assets/PeakRoad/Resources/Corridor/heightgrid.bytes').read()
rows, cols = struct.unpack_from('<II', hb, 4); x0, z0, step = struct.unpack_from('<fff', hb, 12)
mask = np.frombuffer(hb, np.uint8, rows * cols, 24 + rows * cols * 4).reshape(rows, cols)
ci = np.clip(((wx - x0) / step), 0, cols - 1.001); ri = np.clip(((wz - z0) / step), 0, rows - 1.001)
c0, r0 = ci.astype(int), ri.astype(int); fx, fz = ci - c0, ri - r0
m = (mask == 1).astype(np.float32)
wv = (m[r0, c0] * (1 - fx) + m[r0, c0 + 1] * fx) * (1 - fz) + (m[r0 + 1, c0] * (1 - fx) + m[r0 + 1, c0 + 1] * fx) * fz
wv = np.clip((wv - 0.5) * 3 + 0.5, 0, 1)[..., None]
col = land * (1 - wv) + water * wv
for d, hm, cc in ((minor, 3.5 * mpx, (120, 122, 130)), (major, 5.0 * mpx, (190, 192, 200))):
    a = cov(d, hm)[..., None]; col = col * (1 - a) + lin(cc) * a
a = cov(rd, 9.0 * mpx)[..., None]; col = col * (1 - a) + lin((50, 140, 255)) * a
a = cov(rd, 6.0 * mpx)[..., None]; col = col * (1 - a) + lin((10, 132, 255)) * a
dm = sdf_rrect(xx - w_px / 2, yy - h_px / 2, w_px / 2, h_px / 2, 20 * S)
over(int(L * S), int(my * S), col.astype(np.float32), (1.0 * np.clip(0.5 - dm, 0, 1)).astype(np.float32))
panel(L, my, mw, mh, 20, alpha=0.0, shadow=0.0)          # rim over the map
# car puck
pcx, pcy = L + mw / 2, my + mh * 0.62
capsule(pcx - 10, pcy - 10, 20, 20, WHITE)
capsule(pcx - 8, pcy - 8, 16, 16, BLUE)
text(pcx, pcy + 4.5, '▲', INTER, 11, WHITE, anchor='ms')
# header chip
panel(L + 8, my + 8, width('深圳', NOTO, 11) + 28, 22, 11, alpha=0.55, rim=0.5, shadow=0.0)
capsule(L + 15, my + 16, 6, 6, RED)
text(L + 26, my + 23, '深圳', NOTO, 11, WHITE)
# compass
panel(L + mw - 30, my + 8, 22, 22, 11, alpha=0.55, rim=0.5, shadow=0.0)
text(L + mw - 19, my + 23, 'N', INTER, 11, RED, anchor='ms')

# ---- driving controls
def round_button(x, y, d, label, path, pt, tint=None, ta=0.0, pressed=False):
    if pressed: x -= d * 0.03; y -= d * 0.03; d *= 1.06
    panel(x, y, d, d, d / 2, tint=tint, tint_a=ta, alpha=0.66)
    text(x + d / 2, y + d / 2 + pt * 0.36, label, path, pt, WHITE, anchor='ms')
round_button(L, B - 76, 76, '◀', INTER, 24)
round_button(L + 90, B - 76, 76, '▶', INTER, 24, pressed=False)
round_button(R - 88, B - 88, 88, '油门', NOTO, 18, tint=GREEN, ta=0.42, pressed=True)
round_button(R - 88 - 14 - 76, B - 76, 76, '刹车', NOTO, 17, tint=RED, ta=0.32)

# ---- bottom centre: gear + car
gw, chip = 36, '仰望 U9X · 赛道红'
cw2 = width(chip, NOTO, 12) + 34
tot = gw + 8 + cw2
gx = CW / 2 - tot / 2; gy = B - 28
panel(gx, gy, gw, 28, 14)
text(gx + gw / 2, gy + 19.5, 'D', INTER, 15, CYAN, anchor='ms')
panel(gx + gw + 8, gy, cw2, 28, 14)
capsule(gx + gw + 8 + 12, gy + 10, 8, 8, (172, 10, 13))
text(gx + gw + 8 + 26, gy + 18.5, chip, NOTO, 12, WHITE)
# credits
cr = '地形 Copernicus DEM © DLR/Airbus · 香港地形/实景三维 © 地政總署 (CSDI) · 道路/路线 © OpenStreetMap contributors, OSRM · 车模 Ddiaz Design (CC BY-NC-SA)'
text(CW / 2, B + 9, cr, NOTO, 7.5, WHITE, 0.55, anchor='ms')

out = Image.fromarray((srgb(canvas) * 255 + 0.5).astype(np.uint8))
out.save(sys.argv[2])
out.resize((W // 2, H // 2), Image.LANCZOS).save(sys.argv[2].replace('.png', '_half.jpg'), quality=90)
print('ok', sys.argv[2])

"""Glass settings for the compact HUD side by side: the layout of PeakRoadHud.cs (iPhone 13, 2532 x 1170,
3 px per pt) composited in linear light like the game, over clean autoshot frames (mode route, no GUI).
Written for round 4 (clear glass): 'A' is the dense glass of rounds 1-3, 'D' the clear glass now in
Hud.SpecOf. The minimap is only a dark stand-in. Repeats the layout by hand: a design aid, not the game.
usage: HUD_FONTS=<dir with InterDisplay-SemiBold.ttf and NotoSansSC-500.ttf> \
       python hud_glass_mock.py out.jpg bg1.jpg [bg2.jpg ...]
writes out.jpg (one row per background, one column per entry of VARIANTS) and the full-size images"""
import sys
import numpy as np
from PIL import Image, ImageDraw, ImageFont

import os
FONTS = os.environ.get('HUD_FONTS', '.') + '/'
INTER, NOTO = FONTS + 'InterDisplay-SemiBold.ttf', FONTS + 'NotoSansSC-500.ttf'
W, H, S = 2532, 1170, 3.0
SAFE_L, SAFE_R, SAFE_B = 47, 47, 21
CW, CH = W / S, H / S

def lin(c): c = np.asarray(c, np.float32) / 255.0; return np.where(c <= 0.04045, c / 12.92, ((c + 0.055) / 1.055) ** 2.4)
def srgb(c): c = np.clip(c, 0, 1); return np.where(c <= 0.0031308, c * 12.92, 1.055 * c ** (1 / 2.4) - 0.055)

def sdf_rrect(px, py, hw, hh, r):
    qx = np.abs(px) - hw + r; qy = np.abs(py) - hh + r
    return np.hypot(np.maximum(qx, 0), np.maximum(qy, 0)) + np.minimum(np.maximum(qx, qy), 0) - r

class Canvas:
    def __init__(self, path):
        bg = Image.open(path).convert('RGB')
        sc = max(W / bg.width, H / bg.height)
        bg = bg.resize((round(bg.width * sc), round(bg.height * sc)), Image.LANCZOS)
        ox, oy = (bg.width - W) // 2, (bg.height - H) // 2
        self.c = lin(np.array(bg.crop((ox, oy, ox + W, oy + H)), np.float32))
        self.fonts = {}

    def over(self, x0, y0, rgb, a):
        h, w = a.shape
        sx, sy = max(0, -x0), max(0, -y0)
        x1, y1 = min(W, x0 + w), min(H, y0 + h)
        X0, Y0 = max(0, x0), max(0, y0)
        if x1 <= X0 or y1 <= Y0: return
        a = a[sy:sy + y1 - Y0, sx:sx + x1 - X0, None]; rgb = rgb[sy:sy + y1 - Y0, sx:sx + x1 - X0]
        self.c[Y0:y1, X0:x1] = self.c[Y0:y1, X0:x1] * (1 - a) + rgb * a

    # Hud.MakeGlass: shadow (outside only), fill (+ tint), sheen over the top r px, rim brighter facing up
    def glass(self, x, y, w, h, r, g):
        pad = 14 if g['shadow'] > 0 else 1
        X0, Y0 = int(round((x - pad) * S)), int(round((y - pad) * S))
        w_px, h_px = int(round((w + 2 * pad) * S)), int(round((h + 2 * pad) * S))
        yy, xx = np.mgrid[0:h_px, 0:w_px].astype(np.float32) + 0.5
        cx, cy = (x + w / 2) * S - X0, (y + h / 2) * S - Y0
        rp = min(r * S, min(w, h) * S / 2 - 0.5)
        d = sdf_rrect(xx - cx, yy - cy, w * S / 2, h * S / 2, rp)
        if g['shadow'] > 0:
            ds = sdf_rrect(xx - cx, yy - cy - 2 * S, w * S / 2, h * S / 2, rp)
            t = np.clip(1 - (ds + 2 * S) / (10 * S), 0, 1)
            self.over(X0, Y0, np.zeros((h_px, w_px, 3), np.float32), g['shadow'] * t * t * np.clip(d + 1, 0, 1))
        cov = np.clip(0.5 - d, 0, 1)
        fill = np.array(lin(g.get('fill', (16, 18, 24))))
        ta = g.get('tintA', 0.0)
        if ta > 0: fill = fill * (1 - ta) + lin(g['tint']) * ta
        alpha = g['alpha'] + (g.get('tintMax', 0.95) - g['alpha']) * ta
        from_top = yy - (y * S - Y0)
        sheen = g['sheen'] * np.clip(1 - from_top / max(2.0, rp), 0, 1)
        col = fill[None, None, :] * (1 - sheen[..., None]) + sheen[..., None]
        self.over(X0, Y0, col, alpha * cov)
        if g['rim'] > 0:
            gy, gx = np.gradient(d)
            n = np.hypot(gx, gy) + 1e-6
            up = np.clip(-(gy / n) * 0.8 - (gx / n) * 0.25, 0, 1)
            band = cov * np.clip(d + max(1.0, 0.5 * S) + 0.5, 0, 1)
            ra = np.clip(g['rim'] * (0.10 + 0.36 * up) * band, 0, 1)
            self.over(X0, Y0, np.ones((h_px, w_px, 3), np.float32), ra)

    def rrect(self, x, y, w, h, r, color, alpha=1.0):
        X0, Y0 = int((x - 1) * S), int((y - 1) * S)
        w_px, h_px = int((w + 2) * S) + 1, int((h + 2) * S) + 1
        yy, xx = np.mgrid[0:h_px, 0:w_px].astype(np.float32) + 0.5
        d = sdf_rrect(xx - ((x + w / 2) * S - X0), yy - ((y + h / 2) * S - Y0), w * S / 2, h * S / 2, min(r, min(w, h) / 2) * S)
        self.over(X0, Y0, np.broadcast_to(lin(color), (h_px, w_px, 3)).copy(), alpha * np.clip(0.5 - d, 0, 1))

    def font(self, path, pt):
        k = (path, pt)
        if k not in self.fonts: self.fonts[k] = ImageFont.truetype(path, round(pt * S))
        return self.fonts[k]

    def width(self, s, path, pt):
        l, t, r, b = self.font(path, pt).getbbox(s, anchor='ls'); return (r - l) / S

    # one line with its baseline at y; align -1 left, 0 centre, 1 right; shadow: black copy 0.6 pt down
    def text(self, x, y, s, path, pt, color=(255, 255, 255), alpha=1.0, align=-1, shadow=0.0):
        f = self.font(path, pt)
        anchor = {-1: 'ls', 0: 'ms', 1: 'rs'}[align]
        l, t, r, b = f.getbbox(s, anchor=anchor)
        pad = 4
        im = Image.new('L', (r - l + 2 * pad, b - t + 2 * pad), 0)
        ImageDraw.Draw(im).text((pad - l, pad - t), s, font=f, fill=255, anchor=anchor)
        a = np.array(im, np.float32) / 255 * alpha
        X0, Y0 = int(x * S) + l - pad, int(y * S) + t - pad
        if shadow > 0:
            off = max(1, round(0.6 * S))
            self.over(X0, Y0 + off, np.zeros(a.shape + (3,), np.float32), a * shadow)
        self.over(X0, Y0, np.broadcast_to(lin(color), a.shape + (3,)).copy(), a)

    def image(self):
        return Image.fromarray((srgb(self.c) * 255 + 0.5).astype(np.uint8))

WHITE = (255, 255, 255); SEC = (235, 235, 245); CYAN = (100, 210, 255); BLUE = (10, 132, 255)
YELLOW = (255, 214, 10); RED = (255, 69, 58); GREEN = (48, 209, 88)

def hud(cv, v):
    P, Ch, B = v['panel'], v['chip'], v['button']
    ts = v['textShadow']
    eL, eR, top, bottom = SAFE_L + 12, CW - SAFE_R - 12, 8, CH - SAFE_B - 10
    # run panel
    cv.glass(eL, top, 168, 66, 16, P)
    l, r = eL + 12, eL + 168 - 12
    cv.text(l, top + 31, '3:21.70', INTER, 26, WHITE, shadow=ts)
    cv.text(r, top + 14, '检查点', NOTO, 8.5, SEC, v['sec'], 1, shadow=ts)
    cv.text(r, top + 31, '0/6', INTER, 15, CYAN, 1, 1, shadow=ts)
    cv.rrect(l, top + 38, 144, 3, 1.5, WHITE, 0.18)
    cv.rrect(l, top + 38, 20, 3, 1.5, CYAN)
    cv.text(l, top + 56, '最佳 —', NOTO, 10.5, SEC, v['ter'], shadow=ts)
    cv.text(r, top + 56, '6.5/54.2 km', INTER, 10.5, SEC, v['sec'], 1, shadow=ts)
    # speed panel
    sx = eR - 148
    cv.glass(sx, top, 148, 66, 16, P)
    rr = sx + 148 - 12
    uw = cv.width('km/h', INTER, 11)
    cv.text(rr, top + 40, 'km/h', INTER, 11, SEC, v['sec'], 1, shadow=ts)
    cv.text(rr - uw - 4, top + 40, '193', INTER, 38, WHITE, 1, 1, shadow=ts)
    segw = (124 - 2.5 * 19) / 20
    for k in range(20):
        x = sx + 12 + k * (segw + 2.5)
        lit = k < 11
        col = CYAN if (k + 0.5) / 20 < 0.6 else ((255, 159, 10) if (k + 0.5) / 20 < 0.88 else RED)
        cv.rrect(x, top + 50, segw, 5, 2.5, col if lit else WHITE, 1.0 if lit else 0.16)
    # island + diagnostics
    name, latin = '深圳灣公路大橋', 'Shenzhen Bay Bridge'
    mw = cv.width(name, NOTO, 13); lw = cv.width(latin, INTER, 10.5)
    iw = 34 + mw + 13 + lw + 6
    ix = CW / 2 - iw / 2
    cv.glass(ix, top, iw, 30, 15, P)
    cv.rrect(ix + 15 - 11, top + 15 - 11, 22, 22, 11, CYAN, 0.24)
    cv.text(ix + 15, top + 19, '▲', INTER, 11, CYAN, 1, 0, shadow=ts)
    cv.text(ix + 34, top + 19.5, name, NOTO, 13, WHITE, shadow=ts)
    cv.text(ix + 34 + mw + 6, top + 19, latin, INTER, 10.5, SEC, v['sec'], shadow=ts)
    d1, d2 = '60 fps · HDR · 80% · 4x · 档 0 · 正常', 'CPU 9.1 GPU 12.4* · 812 绘制 · 1.42M 三角 · 1234 MB'
    dw = max(cv.width(d1, NOTO, 9), cv.width(d2, NOTO, 9)) + 16
    dy = top + 30 + 5
    cv.glass(CW / 2 - dw / 2, dy, dw, 28, 9, Ch)
    cv.text(CW / 2, dy + 13.5, d1, NOTO, 9, SEC, v['diag'], 0, shadow=ts)
    cv.text(CW / 2, dy + 24.5, d2, NOTO, 9, SEC, v['diag'], 0, shadow=ts)
    # toolbar
    ty = top + 66 + 8
    wv = cv.width('视角', NOTO, 12) + 20
    tot = 34 + wv + 34 + 34
    tx = eR - tot
    cv.glass(tx, ty, tot, 32, 16, P)
    cx = tx
    cv.text(cx + 17, ty + 21, '↻', INTER, 14, WHITE, 1, 0, shadow=ts); cx += 34
    cv.rrect(cx - 0.5, ty + 9, 1, 14, 0.5, WHITE, 0.14)
    cv.text(cx + wv / 2, ty + 20.5, '视角', NOTO, 12, WHITE, 1, 0, shadow=ts); cx += wv
    cv.rrect(cx - 0.5, ty + 9, 1, 14, 0.5, WHITE, 0.14)
    cv.text(cx + 17, ty + 21, '⇥', INTER, 14, WHITE, 1, 0, shadow=ts); cx += 34
    cv.rrect(cx - 0.5, ty + 9, 1, 14, 0.5, WHITE, 0.14)
    p0 = cx + 17 - 5.5
    cv.rrect(p0, ty + 10, 4, 12, 2, WHITE); cv.rrect(p0 + 7, ty + 10, 4, 12, 2, WHITE)
    # minimap (opaque map stand-in)
    my = top + 66 + 8
    cv.glass(eL, my, 168, 104, 16, P)
    cv.rrect(eL, my, 168, 104, 16, (28, 31, 38), v['map'])
    cv.rrect(eL + 80, my, 6, 104, 3, BLUE, v['map'])
    cv.glass(eL, my, 168, 104, 16, dict(alpha=0.0, sheen=0.0, rim=P['rim'], shadow=0.0))
    cv.rrect(eL + 84 - 8.5, my + 104 * 0.62 - 8.5, 17, 17, 8.5, WHITE)
    cv.rrect(eL + 84 - 6.75, my + 104 * 0.62 - 6.75, 13.5, 13.5, 6.75, BLUE)
    # controls
    d, dg, gap = 70, 80, 12
    def btn(x, y, dd, g, label, path, pt):
        cv.glass(x, y, dd, dd, dd / 2, g)
        cv.text(x + dd / 2, y + dd / 2 + (0.36 if path == INTER else 0.385) * pt, label, path, pt, WHITE, 1, 0, shadow=ts)
    btn(eL, bottom - d, d, B, '◀', INTER, 22)
    btn(eL + d + gap, bottom - d, d, B, '▶', INTER, 22)
    btn(eR - dg, bottom - dg, dg, v['green'], '油门', NOTO, 16)
    btn(eR - dg - gap - d, bottom - d, d, v['red'], '刹车', NOTO, 15)
    cv.text(CW / 2, bottom + 8, '地形 Copernicus DEM © DLR/Airbus · 香港地形/实景三维 © 地政總署 (CSDI) · 道路/路线 © OpenStreetMap contributors, OSRM · 车模 Ddiaz Design (CC BY-NC-SA)', NOTO, 7, WHITE, 0.5, 0, shadow=ts)

def variant(alpha, chip, button, sheen, rim, shadow, green, red, ts, tint_max=0.95, map_a=0.97, sec=0.62, ter=0.34, diag=0.775):
    P = dict(alpha=alpha, sheen=sheen, rim=rim, shadow=shadow)
    return dict(panel=P, chip=dict(alpha=chip, sheen=sheen * 0.5, rim=rim * 0.55, shadow=0.0),
                button=dict(alpha=button, sheen=sheen, rim=rim, shadow=shadow),
                green=dict(alpha=button, sheen=sheen, rim=rim, shadow=shadow, tint=GREEN, tintA=green, tintMax=tint_max),
                red=dict(alpha=button, sheen=sheen, rim=rim, shadow=shadow, tint=RED, tintA=red, tintMax=tint_max),
                textShadow=ts, map=map_a, sec=sec, ter=ter, diag=diag)

VARIANTS = {
    'A now': variant(0.74, 0.55, 0.64, 0.07, 1.0, 0.28, 0.40, 0.32, 0.0),
    'D final': variant(0.38, 0.32, 0.28, 0.03, 1.25, 0.12, 0.36, 0.30, 0.55, tint_max=0.62, sec=0.806, ter=0.544, diag=0.806),
}

if __name__ == '__main__':
    out, bgs = sys.argv[1], sys.argv[2:]
    tiles = []
    for b in bgs:
        row = []
        for name, v in VARIANTS.items():
            cv = Canvas(b); hud(cv, v)
            im = cv.image(); im.save(out.replace('.jpg', f'_{len(tiles)}_{name.split()[0]}.jpg'), quality=90)
            row.append(im.resize((W // 2, H // 2), Image.LANCZOS))
        tiles.append(row)
    sheet = Image.new('RGB', (W, H // 2 * len(tiles)))
    for i, row in enumerate(tiles):
        for j, im in enumerate(row): sheet.paste(im, (j * W // 2, i * H // 2))
    sheet.save(out, quality=88)
    print(out, sheet.size)

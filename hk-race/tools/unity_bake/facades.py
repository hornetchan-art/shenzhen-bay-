"""Building facade textures for the corridor map (PeakRoad/Facade), one texture array.

Every slice is a seamless 1024 x 1024 tile with a mask (smoothness: glass and glazed tiles shine,
grout and concrete do not):
  residential / low-rise, made here after photos of Shenzhen and Hong Kong streets: 1990s blocks in
  white or pink mosaic tiles with aluminium sliding windows, stainless-steel security grilles and
  air-conditioner units; urban-village blocks; tinted-glass ribbon windows (1990s offices and
  factories); 2010s towers with large windows; lan's residential photo texture (Resources/residential)
  office towers: CC0 photo facades from ambientCG (Facade001/005/006/019A/021A/023A/025A) and two
  glass curtain walls made here, with panels of slightly different tint and reflection
  shop fronts (lan's Resources/shopfront) and roofs
Rain streaks under every sill and unit, grime at the floor bands and a fine grain make them read
as photographs at driving distance. All randomness is seeded, so the output is reproducible.

Writes into the game (Assets/PeakRoad/Resources/PeakRoad/facades/):
  facade_color_{C}x{R}.jpg  the slices, 1024 x 1024 each, in a grid of C columns and R rows, left to
                            right and top to bottom (imported as a Texture2DArray, FacadeArrayImport.cs)
  facade_mask_{C}x{R}.jpg   the same at 512 x 512, grey = smoothness
  facades.json              per slice: name, kind, metres per tile (w, h), floor height, mean colour
Usage: python facades.py [ambientCG folder with the Facade*_1K-JPG folders]
"""
import json, os, sys
import numpy as np
from PIL import Image

here = os.path.dirname(os.path.abspath(__file__))
repo = os.path.normpath(os.path.join(here, '../../..'))
OUT = os.path.join(repo, 'Assets/PeakRoad/Resources/PeakRoad/facades')
ACG = sys.argv[1] if len(sys.argv) > 1 else os.path.join(here, 'ambientcg')
N = 1024


# ------------------------------------------------------------ helpers (all periodic in x and y)
def srgb(c): return np.array(c, np.float32) / 255.0


def noise(shape, beta, seed, lo=0.0):
    """periodic fractal noise in [-1, 1]: white noise with a 1 / f^beta spectrum (FFT)"""
    rng = np.random.default_rng(seed)
    h, w = shape
    fy = np.fft.fftfreq(h)[:, None]; fx = np.fft.fftfreq(w)[None, :]
    f = np.sqrt(fx * fx + fy * fy); f[0, 0] = 1
    amp = 1.0 / f ** beta; amp[0, 0] = 0
    if lo > 0: amp *= f > lo
    n = np.real(np.fft.ifft2(np.fft.fft2(rng.normal(size=shape)) * amp))
    return n / (np.abs(n).max() + 1e-9)


def streaks_down(src, length_px, seed, wobble=0.35):
    """dirt running down from sources: each column convolved downwards with an exponential
    decay (periodic in y), broken up by noise; image row 0 is the top"""
    h, w = src.shape
    k = np.exp(-np.arange(h) / max(1.0, length_px)); k /= k.sum()
    out = np.real(np.fft.ifft(np.fft.fft(src, axis=0) * np.fft.fft(k)[:, None], axis=0))
    mod = 0.5 + 0.5 * noise((h, w), 1.2, seed, lo=0.004) * 0.9
    streak = (noise((1, w), 0.6, seed + 1)[0] * 0.5 + 0.5) ** 2      # thin streaks across x
    return np.clip(out * (1 - wobble + wobble * mod) * (0.4 + 1.2 * streak[None, :]), 0, None)


class Facade:
    """an image being drawn: colour (linear-ish 0..1 floats, sRGB values) and smoothness"""
    def __init__(self, w_m, h_m, base, smooth=0.2):
        self.wm, self.hm = w_m, h_m
        self.px, self.py = N / w_m, N / h_m                             # pixels per metre
        self.c = np.ones((N, N, 3), np.float32) * srgb(base)
        self.s = np.full((N, N), smooth, np.float32)
        self.dirt = np.zeros((N, N), np.float32)                        # sources of rain streaks

    def box(self, x0, y0, x1, y1):
        """metres (x right, y up from the tile bottom) -> pixel slice (rows from the top)"""
        X0, X1 = int(round(x0 * self.px)), int(round(x1 * self.px))
        Y0, Y1 = int(round(N - y1 * self.py)), int(round(N - y0 * self.py))
        return slice(max(0, Y0), min(N, Y1)), slice(max(0, X0), min(N, X1))

    def fill(self, x0, y0, x1, y1, col, smooth=None, mul=False):
        ys, xs = self.box(x0, y0, x1, y1)
        if mul: self.c[ys, xs] *= col
        else: self.c[ys, xs] = col
        if smooth is not None: self.s[ys, xs] = smooth

    def shade(self, x0, y0, x1, y1, f):
        ys, xs = self.box(x0, y0, x1, y1); self.c[ys, xs] *= f

    def tiles(self, tw, th, col, jitter, grout, gpx=1, smooth=0.45, seed=0, region=None):
        """glazed tiles of tw x th metres with grout lines gpx pixels wide, over the whole tile or a
        region (y0, y1)"""
        rng = np.random.default_rng(seed)
        nx, ny = max(1, int(round(self.wm / tw))), max(1, int(round(self.hm / th)))
        jit = 1 + rng.normal(0, jitter, (ny, nx, 1)).astype(np.float32)
        yy = (np.arange(N) * ny // N); xx = (np.arange(N) * nx // N)
        col_map = srgb(col)[None, None, :] * jit[yy][:, xx]
        gx = ((np.arange(N) * nx) % N) < gpx * nx; gy = ((np.arange(N) * ny) % N) < gpx * ny
        g = gx[None, :] | gy[:, None]
        col_map[g] = srgb(grout)
        sm = np.where(g, 0.15, smooth).astype(np.float32)
        if region is None: self.c[:] = col_map; self.s[:] = sm
        else:
            ys, _ = self.box(0, region[0], 1, region[1])
            self.c[ys] = col_map[ys]; self.s[ys] = sm[ys]

    def window(self, x0, y0, x1, y1, rng, frame=(196, 199, 202), panes=2, glass_tint=(0.55, 0.62, 0.7),
               fw=0.06, recess=True, curtains=0.35, dark=0.25, sill=True):
        """an aluminium window: recess shadow, frame, mullions, glass reflecting a sky gradient with
        dark interiors and curtains behind some panes"""
        if recess:
            self.shade(x0 - 0.03, y1 - 0.04, x1 + 0.03, y1 + 0.02, 0.55)          # lintel shadow
            self.shade(x0 - 0.03, y0, x0 + 0.02, y1, 0.7)
        self.fill(x0, y0, x1, y1, srgb(frame), 0.55)
        ys, xs = self.box(x0 + fw, y0 + fw, x1 - fw, y1 - fw)
        hh, ww = ys.stop - ys.start, xs.stop - xs.start
        if hh <= 2 or ww <= 2: return
        t = np.linspace(0, 1, hh)[:, None]                                       # 0 top .. 1 bottom
        sky = np.array(glass_tint, np.float32)
        refl = np.broadcast_to(sky[None, None, :] * (1.1 - 0.5 * t[..., None]), (hh, ww, 3)).copy()
        pane_w = ww / panes
        for p in range(panes):
            a, b = int(p * pane_w), int((p + 1) * pane_w)
            r = rng.random()
            inside = np.array([0.05, 0.055, 0.06], np.float32) * (0.6 + 0.8 * rng.random())
            mix = 0.5 + 0.4 * rng.random()                                       # reflection vs interior
            pane = refl[:, a:b] * mix + inside * (1 - mix)
            # the buildings across the street in the reflection: darker below a ragged skyline
            pw = max(1, b - a)
            sky_line = (rng.uniform(0.3, 0.75) + 0.12 * noise((1, pw), 1.0, int(rng.integers(1 << 30)))[0]) * hh
            below = np.arange(hh)[:, None] > sky_line[None, :]
            pane[below] *= rng.uniform(0.55, 0.8)
            if r < curtains:                                                     # curtains or blinds
                cc = np.array([[0.86, 0.82, 0.74], [0.92, 0.92, 0.9], [0.78, 0.66, 0.6], [0.6, 0.68, 0.78], [0.82, 0.78, 0.62]][rng.integers(5)], np.float32)
                cover = rng.uniform(0.3, 1.0)
                top = int(hh * (0 if rng.random() < 0.6 else rng.uniform(0, 0.4)))
                cut = min(hh, top + int(hh * cover))
                pane[top:cut] = pane[top:cut] * 0.35 + cc * 0.55 * (0.75 + 0.25 * rng.random())
            elif r < curtains + dark:
                pane *= 0.45
            pane *= 1 + noise((hh, max(1, b - a)), 1.6, int(rng.integers(1 << 30))).astype(np.float32)[..., None] * 0.06
            self.c[ys, xs][:, a:b] = pane
            self.s[ys, xs][:, a:b] = 0.92
            if p > 0: self.c[ys, xs][:, max(0, a - 2):a + 2] = srgb(frame) * 0.9; self.s[ys, xs][:, max(0, a - 2):a + 2] = 0.55
        if sill:
            self.fill(x0 - 0.06, y0 - 0.07, x1 + 0.06, y0, srgb((210, 208, 202)), 0.3)
            self.source(x0, y0 - 0.07, x1, 0.6)

    def grille(self, x0, y0, x1, y1, bar=0.025, step=0.12, rng=None):
        """a stainless-steel security grille in front of a window (bars and their shadows)"""
        col = srgb((214, 216, 218)); sh = 0.55
        x = x0
        while x <= x1 + 1e-6:
            self.shade(x + 0.03, y0 - 0.03, x + bar + 0.03, y1 - 0.03, sh)
            self.fill(x, y0, x + bar, y1, col, 0.7); x += step
        for y in np.arange(y0, y1 + 1e-6, (y1 - y0) / 3):
            self.shade(x0 + 0.03, y - 0.03, x1 + 0.03, y + bar - 0.03, sh)
            self.fill(x0, y, x1, y + bar, col, 0.7)
        self.fill(x0 - 0.05, y0 - 0.05, x1 + 0.05, y0 + 0.02, col * 0.9, 0.6)      # plant shelf
        self.source(x0, y0 - 0.05, x1, 0.9)

    def ac(self, x0, y0, rng, w=0.8, h=0.55):
        """an outdoor air-conditioner unit on brackets, its shadow and the drip stain below"""
        self.shade(x0 + 0.06, y0 - 0.12, x0 + w + 0.06, y0 + h - 0.06, 0.5)
        body = srgb((222, 222, 216)) * (0.9 + 0.1 * rng.random())
        self.fill(x0, y0, x0 + w, y0 + h, body, 0.35)
        cx, cy, r = x0 + w * 0.66, y0 + h * 0.5, h * 0.36
        ys, xs = self.box(cx - r, cy - r, cx + r, cy + r)
        yy, xx = np.mgrid[ys, xs]
        d = np.hypot((xx + 0.5) / self.px - cx, (N - yy - 0.5) / self.py - cy)
        m = d < r
        self.c[ys, xs][m] = srgb((60, 62, 64)) + (np.sin(d[m] * self.px * 0.9)[:, None] > 0.4) * 0.15
        for gx in np.arange(x0 + 0.06, x0 + w * 0.42, 0.045):
            self.fill(gx, y0 + 0.08, gx + 0.012, y0 + h - 0.08, body * 0.75)
        self.fill(x0 + 0.08, y0 - 0.08, x0 + 0.11, y0, srgb((120, 120, 118)))
        self.fill(x0 + w - 0.11, y0 - 0.08, x0 + w - 0.08, y0, srgb((120, 120, 118)))
        self.source(x0 + w * 0.6, y0 - 0.08, x0 + w * 0.7, 1.4)

    def source(self, x0, y, x1, strength):
        ys, xs = self.box(x0, y - 0.03, x1, y)
        self.dirt[ys, xs] += strength

    def finish(self, streak_m=1.6, streak=0.28, grime=0.1, grain=0.025, seed=0, grade=(1, 1, 1)):
        """rain streaks, large-scale grime, fine grain, colour grade"""
        st = streaks_down(self.dirt, streak_m * self.py, seed)
        st = st / (np.percentile(st, 99.5) + 1e-6)
        dark = np.clip(st, 0, 1.5) * streak
        big = noise((N, N), 1.9, seed + 7) * grime
        self.c *= (1 - dark[..., None]) * (1 + big[..., None])
        self.c *= 1 + noise((N, N), 0.3, seed + 9)[..., None] * grain
        self.c *= np.array(grade, np.float32)
        self.s *= 1 - np.clip(dark, 0, 1) * 0.5
        return self


# ------------------------------------------------------------ residential and low-rise styles
def old_tiled(name, seed, tile_col, frame, glass, w_m=13.2, floors=4, fh=3.0, bays=4, grille_floors=2,
              band=None, ac_rate=0.7, pink=False):
    """1990s Shenzhen block: mosaic tiles, a slab band per floor, sliding windows, grilles, AC units"""
    rng = np.random.default_rng(seed)
    f = Facade(w_m, floors * fh, tile_col)
    f.tiles(0.1, 0.1, tile_col, 0.035, tuple(int(c * 0.82) for c in tile_col), gpx=1, seed=seed)
    bw = w_m / bays
    for fl in range(floors):
        y = fl * fh
        if band is not None:                                                     # slab band
            f.fill(0, y, w_m, y + 0.22, srgb(band), 0.3)
            f.source(0, y, w_m, 0.25)
        for b in range(bays):
            x = b * bw
            wide = rng.random() < 0.3
            ww = bw * (0.62 if wide else 0.46)
            wx = x + (bw - ww) / 2 + rng.uniform(-0.1, 0.1)
            wy0, wy1 = y + 0.95, y + 0.95 + (1.5 if not wide else 1.45)
            f.window(wx, wy0, wx + ww, wy1, rng, frame=frame, panes=3 if wide else 2, glass_tint=glass)
            if fl < grille_floors or rng.random() < 0.35:
                f.grille(wx - 0.08, wy0 - 0.05, wx + ww + 0.08, wy1 + 0.05, rng=rng)
            if rng.random() < ac_rate:
                side = rng.random() < 0.5
                ax = (wx - 0.9) if side else (wx + ww + 0.1)
                if 0.05 < ax < w_m - 0.85: f.ac(ax, y + 0.35, rng)
    return f.finish(seed=seed)


def urban_village(name, seed, tile_col, w_m=12.0, floors=4, fh=2.9):
    """城中村 handshake block: narrow bays, windows of every size, grilles on most, laundry, AC units"""
    rng = np.random.default_rng(seed)
    f = Facade(w_m, floors * fh, tile_col)
    f.tiles(0.06, 0.24, tile_col, 0.05, tuple(int(c * 0.8) for c in tile_col), gpx=1, seed=seed)
    bays = 5; bw = w_m / bays
    for fl in range(floors):
        y = fl * fh
        f.fill(0, y, w_m, y + 0.15, srgb([int(c * 0.86) for c in tile_col]), 0.3); f.source(0, y, w_m, 0.4)
        for b in range(bays):
            if rng.random() < 0.12: continue                                     # blank wall
            x = b * bw
            ww = bw * rng.uniform(0.42, 0.7); wx = x + (bw - ww) / 2
            wy0 = y + rng.uniform(0.8, 1.0); wy1 = wy0 + rng.uniform(1.2, 1.55)
            fr = [(190, 192, 194), (70, 72, 74), (230, 230, 226), (150, 120, 90)][rng.integers(4)]
            f.window(wx, wy0, wx + ww, wy1, rng, frame=fr, panes=2, glass_tint=(0.5, 0.56, 0.6), curtains=0.5, dark=0.3)
            if rng.random() < 0.75:
                f.grille(wx - 0.1, wy0 - 0.08, wx + ww + 0.1, wy1 + 0.08, step=rng.choice([0.1, 0.12, 0.15]), rng=rng)
                if rng.random() < 0.35:                                          # laundry on the grille
                    for k in range(rng.integers(2, 5)):
                        lx = wx + rng.uniform(0, ww - 0.3)
                        lc = srgb([(196, 200, 206), (150, 160, 176), (182, 170, 150), (160, 110, 100), (120, 128, 120), (210, 206, 196)][rng.integers(6)]) * rng.uniform(0.8, 1.0)
                        f.fill(lx, wy0 + 0.1, lx + rng.uniform(0.2, 0.45), wy0 + rng.uniform(0.5, 0.9), lc, 0.2)
            if rng.random() < 0.55:
                ax = wx + ww + 0.12 if rng.random() < 0.5 else wx - 0.92
                if 0.05 < ax < w_m - 0.85: f.ac(ax, y + rng.uniform(0.2, 0.5), rng, w=0.75, h=0.5)
    return f.finish(streak=0.36, grime=0.14, seed=seed)


def ribbon(name, seed, wall, glass, w_m=12.0, floors=4, fh=3.6, sill=1.0, win=1.7, mull=1.2, frame=(150, 156, 160)):
    """tinted-glass ribbon windows between tiled bands (1990s offices, factories)"""
    rng = np.random.default_rng(seed)
    f = Facade(w_m, floors * fh, wall)
    f.tiles(0.2, 0.1, wall, 0.03, tuple(int(c * 0.85) for c in wall), gpx=1, seed=seed)
    for fl in range(floors):
        y = fl * fh
        f.window(0, y + sill, w_m, y + sill + win, rng, frame=frame, panes=int(round(w_m / mull)), glass_tint=glass,
                 fw=0.05, curtains=0.15, dark=0.15)
        f.source(0, y + sill - 0.07, w_m, 0.25)
    return f.finish(streak=0.22, seed=seed)


def modern_res(name, seed, panel, frame, w_m=12.0, floors=4, fh=3.0):
    """2010s residential tower: light panels, tall windows with dark frames, glass balcony rails"""
    rng = np.random.default_rng(seed)
    f = Facade(w_m, floors * fh, panel, 0.3)
    f.c *= 1 + noise((N, N), 1.4, seed)[..., None] * 0.03
    bays = 4; bw = w_m / bays
    for fl in range(floors):
        y = fl * fh
        f.fill(0, y, w_m, y + 0.3, srgb([int(c * 0.93) for c in panel]), 0.3)
        for b in range(bays):
            x = b * bw
            if b % 2 == 0:                                                       # living room: balcony
                f.window(x + 0.25, y + 0.3, x + bw - 0.25, y + 2.65, rng, frame=frame, panes=4, glass_tint=(0.55, 0.6, 0.66), fw=0.05)
                ys, xs = f.box(x + 0.2, y + 0.3, x + bw - 0.2, y + 1.35)             # glass balcony rail
                f.c[ys, xs] = f.c[ys, xs] * 0.7 + srgb((150, 172, 178)) * 0.25
                f.fill(x + 0.2, y + 1.3, x + bw - 0.2, y + 1.36, srgb((90, 92, 94)), 0.6)
            else:
                f.window(x + 0.6, y + 0.9, x + bw - 0.6, y + 2.5, rng, frame=frame, panes=2, glass_tint=(0.55, 0.6, 0.66))
                if rng.random() < 0.6: f.ac(x + bw - 0.5, y + 0.35, rng, w=0.7, h=0.48)
    return f.finish(streak=0.16, grime=0.06, seed=seed)


def curtain_wall(name, seed, tint, spandrel, w_m=12.0, floors=4, fh=3.9, panel=1.5, mull=0.07):
    """glass curtain wall: panels of slightly different tint and reflection, spandrels, mullions"""
    rng = np.random.default_rng(seed)
    f = Facade(w_m, floors * fh, spandrel, 0.6)
    t = np.array(tint, np.float32)
    nx = int(round(w_m / panel))
    for fl in range(floors):
        y = fl * fh
        f.fill(0, y, w_m, y + 0.9, srgb(spandrel), 0.85)                         # spandrel band
        for i in range(nx):
            x = i * panel
            v = 0.82 + 0.3 * rng.random(); hue = t * v + rng.normal(0, 0.015, 3)
            ys, xs = f.box(x, y + 0.9, x + panel, y + fh)
            hh = ys.stop - ys.start
            grad = (1.12 - 0.35 * np.linspace(0, 1, hh))[:, None, None]
            f.c[ys, xs] = hue * grad * (1 + noise((hh, xs.stop - xs.start), 1.8, int(rng.integers(1 << 30)))[..., None] * 0.04)
            f.s[ys, xs] = 0.95
            if rng.random() < 0.18:                                              # a lit interior / blinds
                f.c[ys, xs] = f.c[ys, xs] * 0.7 + srgb((200, 198, 190)) * 0.25
        for i in range(nx + 1):
            f.fill(i * panel - mull / 2, y, i * panel + mull / 2, y + fh, srgb((176, 182, 188)), 0.6)
        f.fill(0, y + 0.86, w_m, y + 0.94, srgb((176, 182, 188)), 0.6)
        f.fill(0, y, w_m, y + 0.05, srgb((150, 156, 162)), 0.6)
    return f.finish(streak=0.06, grime=0.03, grain=0.015, seed=seed)


def roof(name, seed):
    """flat roof: concrete screed in patches, a parapet edge, water tanks and vents seen from above"""
    rng = np.random.default_rng(seed)
    f = Facade(16, 16, (150, 148, 142), 0.15)
    f.c *= 1 + noise((N, N), 1.7, seed)[..., None] * 0.12
    for k in range(int(16 * 16 / 9)):                                            # screed panels
        x, y = rng.uniform(0, 16), rng.uniform(0, 16)
        f.shade(x, y, x + 3, y + 3, 0.92 + 0.12 * rng.random())
    for k in range(4):
        x, y = rng.uniform(1, 13), rng.uniform(1, 13)
        f.shade(x + 0.3, y - 0.3, x + 1.9, y + 1.3, 0.6)
        f.fill(x, y, x + 1.6, y + 1.6, srgb((205, 205, 200)) * (0.85 + 0.15 * rng.random()), 0.35)
    return f.finish(streak=0.0, grime=0.15, seed=seed)


def tunnel_tiles(path):
    """tunnel wall lining: 20 cm glazed tiles in cream, a little grime near the joints, 2 m x 2 m"""
    global N
    keep = N; N = 512
    f = Facade(2.0, 2.0, (226, 220, 200), 0.6)
    f.tiles(0.2, 0.2, (226, 220, 200), 0.03, (150, 146, 136), gpx=2, smooth=0.75, seed=71)
    f.c *= 1 + noise((N, N), 1.5, 72)[..., None] * 0.05
    Image.fromarray(np.round(np.clip(f.c, 0, 1) * 255).astype(np.uint8)).save(path, quality=90)
    N = keep


# ------------------------------------------------------------ photo facades
def from_image(path, mask=None, size=None):
    im = Image.open(path).convert('RGB').resize((N, N), Image.LANCZOS)
    c = np.asarray(im, np.float32) / 255
    if mask is None:
        s = np.full((N, N), 0.3, np.float32)
    else:
        s = np.asarray(Image.open(mask).convert('L').resize((N, N), Image.LANCZOS), np.float32) / 255
    return c, s


def acg(asset):
    d = os.path.join(ACG, asset)
    c, rough = from_image(os.path.join(d, f'{asset}_1K-JPG_Color.jpg'), os.path.join(d, f'{asset}_1K-JPG_Roughness.jpg'))
    return c, np.clip(1 - rough, 0, 1)


def floors_in(c, lo=3, hi=24):
    """floors per tile from the image's row profile (strongest period between lo and hi)"""
    prof = c.mean(axis=(1, 2)); prof = prof - prof.mean()
    spec = np.abs(np.fft.rfft(prof))
    k = lo + int(np.argmax(spec[lo:hi + 1]))
    return k


def main():
    os.makedirs(OUT, exist_ok=True)
    slices = []

    def add(name, kind, c, s, w_m, h_m, fh):
        slices.append(dict(name=name, kind=kind, c=np.clip(c, 0, 1), s=np.clip(s, 0, 1), w=w_m, h=h_m, floor=fh))

    def proc(name, kind, f, fh):
        add(name, kind, f.c, f.s, f.wm, f.hm, fh)

    # residential / low-rise
    c, s = from_image(os.path.join(repo, 'Assets/Resources/residential.jpg'))
    glassy = (c[..., 2] > c[..., 0] * 1.02) & (c.mean(axis=2) < 0.6)               # windows, glass rails
    s = np.where(glassy, 0.85, 0.25).astype(np.float32)
    k = floors_in(c, 3, 9)
    add('lan_balconies', 'res', c, s, 16.0, k * 3.0, 3.0)
    proc('white_tiles', 'res', old_tiled('white_tiles', 11, (232, 232, 226), (196, 199, 202), (0.5, 0.6, 0.68), band=(208, 206, 198)), 3.0)
    proc('pink_tiles', 'res', old_tiled('pink_tiles', 12, (222, 190, 178), (225, 225, 220), (0.52, 0.6, 0.64), band=(236, 230, 222), bays=5, w_m=13.0), 3.0)
    proc('cream_tiles_blue_glass', 'res', old_tiled('cream_tiles', 13, (226, 218, 196), (205, 208, 210), (0.3, 0.5, 0.7), band=None, ac_rate=0.5), 3.0)
    proc('grey_tiles', 'res', old_tiled('grey_tiles', 14, (196, 198, 196), (90, 92, 94), (0.52, 0.58, 0.64), band=(170, 172, 170), grille_floors=1), 3.0)
    proc('village_white', 'village', urban_village('village_white', 21, (226, 224, 214)), 2.9)
    proc('village_pink', 'village', urban_village('village_pink', 22, (214, 186, 172)), 2.9)
    proc('village_beige', 'village', urban_village('village_beige', 23, (214, 200, 170)), 2.9)
    proc('ribbon_blue', 'low_office', ribbon('ribbon_blue', 31, (230, 230, 226), (0.25, 0.45, 0.62)), 3.6)
    proc('ribbon_green', 'low_office', ribbon('ribbon_green', 32, (214, 216, 210), (0.28, 0.52, 0.45), frame=(120, 128, 130)), 3.6)
    proc('modern_white', 'tower_res', modern_res('modern_white', 41, (226, 226, 222), (70, 74, 78)), 3.0)
    proc('modern_beige', 'tower_res', modern_res('modern_beige', 42, (214, 200, 178), (110, 100, 90)), 3.0)
    # office towers
    for asset, fh_guess in (('Facade006', None), ('Facade001', None), ('Facade005', None), ('Facade019A', None),
                            ('Facade021A', None), ('Facade023A', None), ('Facade025A', None)):
        if not os.path.isdir(os.path.join(ACG, asset)): print('missing', asset); continue
        c, s = acg(asset)
        k = floors_in(c, 4, 20)
        add(asset, 'office', c, s, k * 3.9, k * 3.9, 3.9)
    proc('glass_blue', 'office', curtain_wall('glass_blue', 51, (0.3, 0.46, 0.66), (60, 74, 92)), 3.9)
    proc('glass_teal', 'office', curtain_wall('glass_teal', 52, (0.28, 0.5, 0.52), (70, 84, 86)), 3.9)
    proc('glass_silver', 'office', curtain_wall('glass_silver', 53, (0.5, 0.56, 0.62), (196, 200, 204), panel=1.2), 3.9)
    # shop fronts and roofs
    c, s = from_image(os.path.join(repo, 'Assets/Resources/shopfront.jpg'))
    s = np.where(c.mean(axis=2) > 0.5, 0.2, 0.6).astype(np.float32)
    add('shopfront', 'shop', c, s, 8.0, 4.5, 4.5)
    proc('roof', 'roof', roof('roof', 61), 16.0)

    tunnel_tiles(os.path.join(repo, 'Assets/PeakRoad/Resources/PeakRoad/textures/tunnel_tiles.jpg'))
    n = len(slices); C = 6; R = (n + C - 1) // C
    col = np.zeros((R * N, C * N, 3), np.uint8); msk = np.zeros((R * N // 2, C * N // 2), np.uint8)
    for i, sl in enumerate(slices):
        r, c = divmod(i, C)
        col[r * N:(r + 1) * N, c * N:(c + 1) * N] = np.round(sl['c'] * 255).astype(np.uint8)
        m = np.asarray(Image.fromarray(np.round(sl['s'] * 255).astype(np.uint8)).resize((N // 2, N // 2), Image.LANCZOS))
        msk[r * N // 2:(r + 1) * N // 2, c * N // 2:(c + 1) * N // 2] = m
    for f in os.listdir(OUT):
        if f.startswith('facade_') and (f.endswith('.jpg') or f.endswith('.png')): os.remove(os.path.join(OUT, f))
    Image.fromarray(col).save(os.path.join(OUT, f'facade_color_{C}x{R}.jpg'), quality=90, optimize=True)
    Image.fromarray(msk).save(os.path.join(OUT, f'facade_mask_{C}x{R}.jpg'), quality=92, optimize=True)
    meta = [dict(name=sl['name'], kind=sl['kind'], w=round(sl['w'], 3), h=round(sl['h'], 3), floor=sl['floor'],
                 mean=[round(float(v), 4) for v in sl['c'].reshape(-1, 3).mean(axis=0)]) for sl in slices]
    json.dump({'columns': C, 'rows': R, 'slices': meta}, open(os.path.join(OUT, 'facades.json'), 'w'), indent=1)
    sheet = np.vstack([np.hstack([np.asarray(Image.fromarray(np.round(slices[i]['c'] * 255).astype(np.uint8)).resize((256, 256)))
                                  if i < n else np.zeros((256, 256, 3), np.uint8) for i in range(r, r + 6)]) for r in range(0, n, 6)])
    Image.fromarray(sheet).save(os.path.join(here, 'facades_preview.jpg'), quality=85)
    for sl in meta: print(f"{sl['name']:24s} {sl['kind']:10s} {sl['w']:6.1f} x {sl['h']:5.1f} m  floor {sl['floor']}")
    print(f'{n} slices -> {OUT}')


if __name__ == '__main__':
    main()

"""Turn photomesh triangles near Peak Road into a clean road height profile.

Trees overhang much of Peak Road, so raw mesh heights spike upward. We sample
across the carriageway, keep a low percentile, then iteratively fit a smooth
profile that rejects upward outliers (canopy, buses, signs).
"""
import json
import numpy as np
from scipy.spatial import cKDTree
from scipy.ndimage import gaussian_filter1d
from road import load_centerline, resample, smooth

STEP = 2.0
center, ll = load_centerline()
center = smooth(center, 2)
st, s = resample(center, STEP)
tang = np.gradient(st, axis=0); tang /= np.linalg.norm(tang, axis=1, keepdims=True)
norm = np.c_[-tang[:, 1], tang[:, 0]]

tris = np.load('road_tris.npy').astype(np.float64)
cent = tris[:, :, :2].mean(1)
d, _ = cKDTree(st).query(cent, distance_upper_bound=10.0)
tris = tris[np.isfinite(d)]
print('triangles near road', len(tris))

# bin triangles on a 2 m grid by their 2D bbox
CELL = 2.0
mn = tris[:, :, :2].min(1); mx = tris[:, :, :2].max(1)
grid = {}
for i, (a, b) in enumerate(zip(np.floor(mn / CELL).astype(int), np.floor(mx / CELL).astype(int))):
    for gx in range(a[0], b[0] + 1):
        for gy in range(a[1], b[1] + 1):
            grid.setdefault((gx, gy), []).append(i)


def heights_at(p):
    ids = grid.get(tuple(np.floor(p / CELL).astype(int)))
    if not ids:
        return []
    T = tris[ids]
    a, b, c = T[:, 0], T[:, 1], T[:, 2]
    v0, v1, v2 = (b - a)[:, :2], (c - a)[:, :2], p - a[:, :2]
    den = v0[:, 0] * v1[:, 1] - v1[:, 0] * v0[:, 1]
    ok = np.abs(den) > 1e-9
    u = np.where(ok, (v2[:, 0] * v1[:, 1] - v1[:, 0] * v2[:, 1]) / np.where(ok, den, 1), -1)
    v = np.where(ok, (v0[:, 0] * v2[:, 1] - v2[:, 0] * v0[:, 1]) / np.where(ok, den, 1), -1)
    hit = (u >= -1e-6) & (v >= -1e-6) & (u + v <= 1 + 1e-6)
    z = a[:, 2] + u * (b - a)[:, 2] + v * (c - a)[:, 2]
    return z[hit].tolist()


LAT = np.linspace(-3.0, 3.0, 7)
raw = np.full(len(st), np.nan)
for i, (p, n) in enumerate(zip(st, norm)):
    zs = []
    for o in LAT:
        h = heights_at(p + n * o)
        if h:
            zs.append(min(h))
    if len(zs) >= 2:
        raw[i] = np.percentile(zs, 25)

valid = np.isfinite(raw)
print('coverage', valid.mean())
z = np.interp(s, s[valid], raw[valid])

# robust low-envelope smoothing: reject points well above the trend
keep = valid.copy()
for it in range(6):
    zi = np.interp(s, s[keep], raw[keep])
    trend = gaussian_filter1d(zi, sigma=6 / STEP * (3 - it * 0.3))
    resid = raw - trend
    keep = valid & (resid < 0.6)
prof = gaussian_filter1d(np.interp(s, s[keep], raw[keep]), sigma=4 / STEP)
grade = np.diff(prof) / STEP
print('kept', keep.mean(), 'z range', prof.min().round(1), prof.max().round(1),
      'max grade %', round(100 * np.abs(grade).max(), 1),
      'median |raw-prof| on kept', round(float(np.median(np.abs(raw[keep] - prof[keep]))), 2))
json.dump({'step': STEP, 'x': st[:, 0].round(3).tolist(), 'y': st[:, 1].round(3).tolist(),
           'z': prof.round(3).tolist(), 'raw': np.where(valid, raw, -9999).round(2).tolist()},
          open('profile.json', 'w'))

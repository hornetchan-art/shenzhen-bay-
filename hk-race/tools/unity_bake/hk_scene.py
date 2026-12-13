"""Rebuild the near-road scenery of Peak Road from the LandsD photomesh.

Inputs: selection.json (plan2.py) + tile cache, track.json, OSM building footprints.
Steps (1 m raster over a corridor around the road):
  DSM   = highest photomesh vertex per cell (surface incl. trees, buildings)
  DTM   = morphological opening of the DSM (removes tree crowns), buildings masked
          out and filled from their surroundings, kept below the new road
  trees = local maxima of the canopy height (DSM - DTM) -> position, height, crown
  buildings = OSM footprints with heights measured from DSM - DTM
Outputs (Unity frame x = east, y = up, z = north), into OUT:
  terrain_<k>.bytes  ground mesh chunks (positions, vertex colour: rgb tint, a = rock)
  trees.bytes        tree instances
  buildings.json     footprints + base + height
  corridor.json      radius used to carve the photomesh (for bake.mjs)
"""
import json, math, struct, sys, os
import numpy as np
from scipy import ndimage
from scipy.spatial import cKDTree
from PIL import Image, ImageDraw
from geo import fetch, latlon_to_enu, ecef_to_enu
from road import load_centerline, resample

OUT = sys.argv[1] if len(sys.argv) > 1 else 'scene_out'
os.makedirs(OUT, exist_ok=True)
CORRIDOR = 64.0     # rebuilt terrain reaches this far from the centreline
CARVE = 62.0        # photomesh removed inside this distance (2 m overlap ring)
RES = 1.0
ROAD_HALF, KERB = 3.8, 0.45
RAIL = ROAD_HALF + KERB + 0.15

track = json.load(open('track.json'))
P = np.array(track['points'])            # [e, n, u]
road_tree = cKDTree(P[:, :2])

# ---------------------------------------------------------------- raster frame
pad = CORRIDOR + 10
x0, y0 = P[:, 0].min() - pad, P[:, 1].min() - pad
x1, y1 = P[:, 0].max() + pad, P[:, 1].max() + pad
W, H = int((x1 - x0) / RES) + 1, int((y1 - y0) / RES) + 1
print('raster', W, H)
gx = x0 + np.arange(W) * RES; gy = y0 + np.arange(H) * RES
XX, YY = np.meshgrid(gx, gy)            # [row = y, col = x]
dist, nearest = road_tree.query(np.c_[XX.ravel(), YY.ravel()], distance_upper_bound=pad + 5)
nearest = np.where(np.isfinite(dist), nearest, 0).reshape(H, W); dist = dist.reshape(H, W)
inside = dist <= CORRIDOR + 6
road_z = P[nearest, 2]

# ---------------------------------------------------------------- DSM from photomesh vertices
Y_UP = np.array([[1, 0, 0, 0], [0, 0, -1, 0], [0, 1, 0, 0], [0, 0, 0, 1]], float)
sel = json.load(open('selection.json'))
DSM = np.full((H, W), -1e9)
for t in sel:
    if t['band'] > 1 or t['dist'] > CORRIDOR + 10:
        continue
    d, _ = fetch(t['url'])
    _, _, _, ftj, ftb, btj, btb = struct.unpack('<4sIIIIII', d[:28])
    glb = d[28 + ftj + ftb + btj + btb:]
    jl = struct.unpack('<I', glb[12:16])[0]
    g = json.loads(glb[20:20 + jl]); off = 20 + jl + 8
    M = np.array(t['M']).reshape(4, 4).T @ Y_UP
    for node in g['nodes']:
        if 'mesh' not in node: continue
        for prim in g['meshes'][node['mesh']]['primitives']:
            a = g['accessors'][prim['attributes']['POSITION']]; bv = g['bufferViews'][a['bufferView']]
            o = off + bv.get('byteOffset', 0) + a.get('byteOffset', 0)
            pos = np.frombuffer(glb, np.float32, a['count'] * 3, o).reshape(-1, 3).astype(np.float64)
            e = ecef_to_enu((np.c_[pos, np.ones(len(pos))] @ M.T)[:, :3])
            c = ((e[:, 0] - x0) / RES).astype(int); r = ((e[:, 1] - y0) / RES).astype(int)
            ok = (c >= 0) & (c < W) & (r >= 0) & (r < H)
            np.maximum.at(DSM, (r[ok], c[ok]), e[ok, 2])
have = DSM > -1e8
print('DSM coverage in corridor', (have & inside).sum() / inside.sum())
# fill holes from nearest measured cell
idx = ndimage.distance_transform_edt(~have, return_distances=False, return_indices=True)
DSM = DSM[idx[0], idx[1]]

# ---------------------------------------------------------------- buildings (OSM footprints)
osm = json.load(open('peak_buildings.json'))['elements']
bmask_img = Image.new('L', (W, H), 0); dr = ImageDraw.Draw(bmask_img)
footprints = []
for el in osm:
    if el['type'] != 'way' or len(el.get('geometry', [])) < 4: continue
    pts = np.array([latlon_to_enu(p['lat'], p['lon'])[:2] for p in el['geometry']])
    dmin = road_tree.query(pts)[0].min()
    if dmin > CORRIDOR: continue
    footprints.append((el, pts))
    dr.polygon([((x - x0) / RES, (y - y0) / RES) for x, y in pts], fill=255)
bmask = np.array(bmask_img) > 0
bmask_dil = ndimage.binary_dilation(bmask, iterations=2)

# ---------------------------------------------------------------- DTM
dsm_b = np.where(bmask_dil, 1e6, DSM)
ero = ndimage.grey_erosion(dsm_b, size=(15, 15))
DTM = ndimage.grey_dilation(np.where(ero > 1e5, -1e9, ero), size=(15, 15))
bad = (DTM < -1e8) | (DTM > 1e5)
idx = ndimage.distance_transform_edt(bad, return_distances=False, return_indices=True)
DTM = DTM[idx[0], idx[1]]
DTM = np.minimum(DTM, DSM)
DTM = ndimage.gaussian_filter(DTM, 1.5)
# keep the ground under the new carriageway and blend into it at the kerb
near = dist < RAIL + 3.0
w = np.clip((dist - (RAIL + 0.3)) / 2.7, 0, 1)
DTM = np.where(near, np.minimum(DTM, road_z - 0.15) * w + (road_z - 0.25) * (1 - w), DTM)
CH = np.where(bmask_dil, 0, DSM - DTM)
print('DTM done; canopy cells > 3 m:', ((CH > 3) & inside).sum())

# ---------------------------------------------------------------- trees: canopy-height local maxima
chs = ndimage.gaussian_filter(CH, 1.0)
peak = (chs == ndimage.maximum_filter(chs, size=5)) & (chs > 3.0) & (dist > RAIL + 1.2) & (dist < CORRIDOR - 1) & ~bmask_dil
rr, cc = np.nonzero(peak)
trees = []
rng = np.random.default_rng(7)
for r, c in zip(rr, cc):
    h = float(chs[r, c]) + 0.6
    crown = float(np.clip(1.5 + 0.22 * h, 2.0, 6.5))
    trees.append((gx[c] + rng.uniform(-0.4, 0.4), float(DTM[r, c]), gy[r] + rng.uniform(-0.4, 0.4), min(h, 28.0), crown, int(rng.integers(0, 3)), float(rng.uniform(0, 360))))
# understorey: fill canopy gaps between detected tops (keeps the hillside dense)
tops = cKDTree(np.array([(t[0], t[2]) for t in trees]))
cand = np.argwhere((CH > 2.0) & (dist > RAIL + 1.5) & (dist < CORRIDOR - 1) & ~bmask_dil)
rng.shuffle(cand)
for r, c in cand[:200000]:
    p = (gx[c], gy[r])
    if tops.query(p)[0] > 5.0:
        h = float(CH[r, c]); crown = float(np.clip(1.2 + 0.2 * h, 1.8, 5.0))
        trees.append((p[0], float(DTM[r, c]), p[1], min(h, 20.0), crown, int(rng.integers(0, 3)), float(rng.uniform(0, 360))))
        tops = cKDTree(np.array([(t[0], t[2]) for t in trees])) if len(trees) % 500 == 0 else tops
print('trees', len(trees))
with open(f'{OUT}/trees.bytes', 'wb') as f:
    f.write(struct.pack('<4sI', b'TRE1', len(trees)))
    for x, y, z, h, cr, var, rot in trees:  # Unity: x east, y up, z north
        f.write(struct.pack('<6fI', x, y, z, h, cr, rot, var))

# ---------------------------------------------------------------- buildings with measured heights
blds = []
for el, pts in footprints:
    m_img = Image.new('L', (W, H), 0); ImageDraw.Draw(m_img).polygon([((x - x0) / RES, (y - y0) / RES) for x, y in pts], fill=255)
    m = np.array(m_img) > 0
    if m.sum() < 6: continue
    ring = ndimage.binary_dilation(m, iterations=3) & ~m
    base = float(np.percentile(DTM[ring], 20)) if ring.any() else float(DTM[m].min())
    top = float(np.percentile(DSM[m], 85))
    hgt = top - base
    if hgt < 2.5: continue
    levels = el['tags'].get('building:levels')
    blds.append({'p': [[round(float(x), 2), round(float(y), 2)] for x, y in pts], 'base': round(base, 2), 'h': round(min(hgt, 160), 2),
                 'kind': el['tags'].get('building', 'yes'), 'levels': levels})
json.dump({'buildings': blds}, open(f'{OUT}/buildings.json', 'w'), separators=(',', ':'))
print('buildings', len(blds))

# ---------------------------------------------------------------- terrain mesh chunks (2 m grid)
step = 2
sub = DTM[::step, ::step]; dsub = dist[::step, ::step]; chsub = CH[::step, ::step]
hh, ww = sub.shape
gy2, gx2 = np.gradient(sub, step * RES)
slope = np.degrees(np.arctan(np.hypot(gx2, gy2)))
rock = np.clip((slope - 32) / 14, 0, 1)
shade = np.clip(1 - 0.35 * np.clip(chsub / 8, 0, 1), 0.6, 1)   # darker under canopy
noise = ndimage.gaussian_filter(np.random.default_rng(3).normal(0, 1, sub.shape), 3)
tint = np.clip(0.92 + 0.12 * noise, 0.75, 1.1) * shade
use = dsub <= CORRIDOR
CH_SIZE = 128  # cells per chunk side (256 m)
k = 0
for cy in range(0, hh - 1, CH_SIZE):
    for cx in range(0, ww - 1, CH_SIZE):
        ys, xs = slice(cy, min(hh, cy + CH_SIZE + 1)), slice(cx, min(ww, cx + CH_SIZE + 1))
        U = use[ys, xs]; ny, nx = U.shape
        if ny < 2 or nx < 2: continue
        cell = U[:-1, :-1] | U[1:, :-1] | U[:-1, 1:] | U[1:, 1:]
        if not cell.any(): continue
        vid = -np.ones((ny, nx), int); need = np.zeros((ny, nx), bool)
        rows, cols = np.nonzero(cell)
        for dy in (0, 1):
            for dx in (0, 1): need[rows + dy, cols + dx] = True
        vy, vx = np.nonzero(need); vid[vy, vx] = np.arange(len(vy))
        X = gx[::step][xs][vx]; Z = gy[::step][ys][vy]; Yh = sub[ys, xs][vy, vx]
        col = np.c_[np.clip(tint[ys, xs][vy, vx] * 255, 0, 255), np.clip(tint[ys, xs][vy, vx] * 255, 0, 255),
                    np.clip(tint[ys, xs][vy, vx] * 255, 0, 255), rock[ys, xs][vy, vx] * 255].astype(np.uint8)
        a = vid[rows, cols]; b = vid[rows, cols + 1]; c = vid[rows + 1, cols]; d = vid[rows + 1, cols + 1]
        # Unity: triangle (a,b,c) faces Cross(b-a, c-a). a=(x,z) b=(x+1,z) c=(x,z+1): Cross(+x,+z) = down,
        # so use (a, c, b) and (b, c, d) for an upward-facing ground.
        tri = np.c_[a, c, b, b, c, d].reshape(-1, 3).astype(np.uint32)
        with open(f'{OUT}/terrain_{k:02d}.bytes', 'wb') as f:
            f.write(struct.pack('<4sII', b'TER1', len(X), len(tri) * 3))
            f.write(np.c_[X, Yh, Z].astype(np.float32).tobytes())
            f.write(col.tobytes())
            f.write(tri.tobytes())
        k += 1
print('terrain chunks', k)
json.dump({'carve': CARVE, 'corridor': CORRIDOR, 'chunks': k}, open(f'{OUT}/corridor.json', 'w'))
np.save(f'{OUT}/dtm_preview.npy', DTM[::4, ::4])

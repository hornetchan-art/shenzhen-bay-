"""Select LandsD photomesh tiles along a stretch of the corridor route (Hong Kong frame) and report
their size, for bake_buildings.mjs.
usage: ROUTE=route.json TILE_CACHE=<dir> python plan_corridor.py S0 S1 BANDS_JSON OUT.json
  S0, S1      metres along the OSRM route (corridor: 9500 51300 = Shenzhen Bay Bridge mid-span -> Peak Road)
  BANDS_JSON  [[max distance from the route (m), coarsest geometricError, band], ...]
              corridor buildings: '[[90, 3.0, 0], [200, 6.0, 1]]'"""
import json, struct, sys, math, urllib.parse
from concurrent.futures import ThreadPoolExecutor
import numpy as np
from scipy.spatial import cKDTree
import os
sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..'))
import geo
geo.CACHE = os.environ.get('TILE_CACHE', geo.CACHE)
os.makedirs(geo.CACHE, exist_ok=True)
from geo import fetch, box_corners, tile_matrix, ecef_to_enu, BASE

s0, s1 = float(sys.argv[1]), float(sys.argv[2])
BANDS = json.loads(sys.argv[3])
rc = np.array(json.load(open(os.environ.get('ROUTE', 'route.json')))['routes'][0]['geometry']['coordinates'])
seg = np.r_[0, np.cumsum(np.hypot(np.diff(rc[:, 0]) * 102900, np.diff(rc[:, 1]) * 110700))]
pts = np.array([geo.latlon_to_enu(la, lo)[:2] for lo, la in rc[(seg >= s0) & (seg <= s1)]])
d = np.linalg.norm(np.diff(pts, axis=0), axis=1); s = np.r_[0, np.cumsum(d)]
t = np.arange(0, s[-1], 10.0)
samples = np.c_[np.interp(t, s, pts[:, 0]), np.interp(t, s, pts[:, 1])]
tree = cKDTree(samples)

def box_dist(box, M):
    c = ecef_to_enu(box_corners(box, M))
    lo, hi = c[:, :2].min(0), c[:, :2].max(0)
    mid = (lo + hi) / 2
    _, i = tree.query(mid)
    best = np.linalg.norm(samples[i] - np.clip(samples[i], lo, hi))
    for j in tree.query_ball_point(mid, np.linalg.norm(hi - lo) / 2 + best):
        p = samples[j]; best = min(best, np.linalg.norm(p - np.clip(p, lo, hi)))
    return best

def band_for(dd):
    for dist, ge, b in BANDS:
        if dd <= dist: return ge, b
    return None, None

picked = []
def walk(tl, M, base):
    M = tile_matrix(tl, M)
    bv = tl['boundingVolume']
    dd = box_dist(bv['box'], M) if 'box' in bv else 0.0
    lim, band = band_for(dd)
    if lim is None: return
    c = tl.get('content')
    if c:
        uri = c.get('uri') or c.get('url')
        full = urllib.parse.urljoin(base, uri)
        if uri.split('?')[0].endswith('.json'):
            data, url = fetch(full); walk(json.loads(data)['root'], M, url); return
        if tl['geometricError'] <= lim or not tl.get('children'):
            picked.append({'url': full[len(BASE):], 'M': M.T.reshape(-1).tolist(), 'band': band, 'ge': tl['geometricError'], 'dist': round(float(dd), 1)})
            return
    for ch in tl.get('children', []): walk(ch, M, base)

def stats(p):
    dd, _ = fetch(p['url'])
    _, _, _, ftj, ftb, btj, btb = struct.unpack('<4sIIIIII', dd[:28])
    glb = dd[28 + ftj + ftb + btj + btb:]
    jl = struct.unpack('<I', glb[12:16])[0]
    g = json.loads(glb[20:20 + jl]); off = 20 + jl + 8
    tris = sum(g['accessors'][q['indices']]['count'] // 3 for m in g['meshes'] for q in m['primitives'])
    px = 0
    for im in g.get('images', []):
        bv = g['bufferViews'][im['bufferView']]; o = off + bv.get('byteOffset', 0)
        w, h = struct.unpack('<2I', glb[o + 20:o + 28]); px += w * h
    p.update(tris=tris, px=px, bytes=len(dd)); return p

root, url = fetch('tileset.json')
walk(json.loads(root)['root'], np.eye(4), url)
with ThreadPoolExecutor(16) as ex: res = list(ex.map(stats, picked))
L = s[-1]
for b in range(len(BANDS)):
    r = [p for p in res if p['band'] == b]
    print(f'band {b} (<= {BANDS[b][0]} m, ge<={BANDS[b][1]}): tiles {len(r)} tris {sum(p["tris"] for p in r)/1e6:.2f} M texMpx {sum(p["px"] for p in r)/1e6:.1f} download {sum(p["bytes"] for p in r)/1e6:.0f} MB  (route stretch {L/1000:.1f} km)')
json.dump(res, open(sys.argv[4], 'w'))

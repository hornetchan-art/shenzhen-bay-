"""Pick LandsD photomesh tiles for an offline Unity bake of Peak Road.

Each tile is chosen at the first level whose geometricError is within the band
limit for its distance from the road. Writes selection.json with each tile's
URL, full ECEF matrix, band and stats.
"""
import json, struct, sys, urllib.parse
from concurrent.futures import ThreadPoolExecutor
import numpy as np
from scipy.spatial import cKDTree
from geo import fetch, box_corners, tile_matrix, ecef_to_enu, BASE
from road import load_centerline, resample

# (max distance from road in m, coarsest geometricError allowed, band id)
BANDS = [(70, 1.6, 0), (300, 6.0, 1), (1200, 25.0, 2), (4500, 110.0, 3)]
if len(sys.argv) > 2:
    BANDS = json.loads(sys.argv[2])

center, _ = load_centerline()
samples, _ = resample(center, 10.0)
tree = cKDTree(samples)


def box_dist(box, M):
    c = ecef_to_enu(box_corners(box, M))
    lo, hi = c[:, :2].min(0), c[:, :2].max(0)
    mid = (lo + hi) / 2
    _, i = tree.query(mid)
    best = np.linalg.norm(samples[i] - np.clip(samples[i], lo, hi))
    for j in tree.query_ball_point(mid, np.linalg.norm(hi - lo) / 2 + best):
        p = samples[j]
        best = min(best, np.linalg.norm(p - np.clip(p, lo, hi)))
    return best


def band_for(d):
    for dist, ge, b in BANDS:
        if d <= dist:
            return ge, b
    return None, None


picked = []


def walk(t, M, base):
    M = tile_matrix(t, M)
    bv = t['boundingVolume']
    d = box_dist(bv['box'], M) if 'box' in bv else 0.0
    lim, band = band_for(d)
    if lim is None:
        return
    c = t.get('content')
    if c:
        uri = c.get('uri') or c.get('url')
        full = urllib.parse.urljoin(base, uri)
        if uri.split('?')[0].endswith('.json'):
            data, url = fetch(full)
            walk(json.loads(data)['root'], M, url)
            return
        if t['geometricError'] <= lim or not t.get('children'):
            picked.append({'url': full[len(BASE):], 'M': M.T.reshape(-1).tolist(), 'band': band,
                           'ge': t['geometricError'], 'dist': round(float(d), 1)})
            return
    for ch in t.get('children', []):
        walk(ch, M, base)


def stats(p):
    d, _ = fetch(p['url'])
    _, _, _, ftj, ftb, btj, btb = struct.unpack('<4sIIIIII', d[:28])
    glb = d[28 + ftj + ftb + btj + btb:]
    jl = struct.unpack('<I', glb[12:16])[0]
    g = json.loads(glb[20:20 + jl]); off = 20 + jl + 8
    tris = sum(g['accessors'][q['indices']]['count'] // 3 for m in g['meshes'] for q in m['primitives'])
    px = 0
    for im in g.get('images', []):
        bv = g['bufferViews'][im['bufferView']]; o = off + bv.get('byteOffset', 0)
        w, h = struct.unpack('<2I', glb[o + 20:o + 28]); px += w * h
    p.update(tris=tris, px=px, bytes=len(d))
    return p


def main():
    root, url = fetch('tileset.json')
    walk(json.loads(root)['root'], np.eye(4), url)
    with ThreadPoolExecutor(16) as ex:
        res = list(ex.map(stats, picked))
    for b in range(len(BANDS)):
        r = [p for p in res if p['band'] == b]
        print(f'band {b} (<= {BANDS[b][0]} m, ge<={BANDS[b][1]}): tiles {len(r)}  tris {sum(p["tris"] for p in r)/1e6:.2f} M  '
              f'texMpx {sum(p["px"] for p in r)/1e6:.1f}  download {sum(p["bytes"] for p in r)/1e6:.0f} MB')
    json.dump(res, open(sys.argv[1] if len(sys.argv) > 1 else 'selection.json', 'w'))


if __name__ == '__main__':
    main()

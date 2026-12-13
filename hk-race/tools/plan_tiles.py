"""Plan the set of LandsD tiles the Peak Road game needs, by distance from the road.

The client prunes the tile tree the same way (see LEAF set), so the renderer never
asks for anything finer than what is in the offline pack.

Bands (2D distance from the tile's box to the road centreline -> coarsest allowed
geometricError at which a tile becomes a leaf):
"""
import json, sys, urllib.parse
from concurrent.futures import ThreadPoolExecutor
import numpy as np
from scipy.spatial import cKDTree
from geo import fetch, box_corners, tile_matrix, ecef_to_enu, BASE
from road import load_centerline, resample

BANDS = [(40, 0.6), (150, 2.5), (500, 10.0), (1500, 40.0), (4000, 160.0)]
MAX_DIST = BANDS[-1][0]

center, _ = load_centerline()
samples, _ = resample(center, 10.0)
tree = cKDTree(samples)


def box_dist(box, M):
    c = ecef_to_enu(box_corners(box, M))
    lo, hi = c[:, :2].min(0), c[:, :2].max(0)
    # distance from a road sample to the box = 0 inside; approximate via nearest sample to the clamp
    mid = (lo + hi) / 2
    d, i = tree.query(mid)
    p = samples[i]
    q = np.clip(p, lo, hi)
    best = np.linalg.norm(p - q)
    # refine: check samples near the box
    r = np.linalg.norm(hi - lo) / 2 + best
    for j in tree.query_ball_point(mid, r):
        p = samples[j]
        best = min(best, np.linalg.norm(p - np.clip(p, lo, hi)))
    return best


def limit_for(d):
    for dist, ge in BANDS:
        if d <= dist:
            return ge
    return None


files = []     # (relative url) of every file in the pack
leaves = []    # content urls whose children are pruned


def rel(url):
    return url[len(BASE):] if url.startswith(BASE) else url


def walk(t, M, base):
    M = tile_matrix(t, M)
    bv = t['boundingVolume']
    d = box_dist(bv['box'], M) if 'box' in bv else 0.0
    lim = limit_for(d)
    if lim is None:
        return
    c = t.get('content')
    if c:
        uri = c.get('uri') or c.get('url')
        full = urllib.parse.urljoin(base, uri)
        files.append(rel(full))
        if uri.split('?')[0].endswith('.json'):
            data, url = fetch(full)
            walk(json.loads(data)['root'], M, url)
            return
        if t['geometricError'] <= lim:
            if t.get('children'):
                leaves.append(rel(full))
            return
    for ch in t.get('children', []):
        walk(ch, M, base)


def main():
    root, url = fetch('tileset.json')
    files.append('tileset.json')
    walk(json.loads(root)['root'], np.eye(4), url)
    with ThreadPoolExecutor(16) as ex:
        sizes = list(ex.map(lambda f: len(fetch(f)[0]), files))
    total = sum(sizes)
    js = sum(s for f, s in zip(files, sizes) if f.split('?')[0].endswith('.json'))
    print(f'files {len(files)}  leaves {len(leaves)}  total {total/1e6:.1f} MB  (json {js/1e6:.1f} MB)')
    json.dump({'base': BASE, 'bands': BANDS, 'bytes': total, 'files': files, 'leaves': leaves},
              open(sys.argv[1] if len(sys.argv) > 1 else 'tilepack.json', 'w'), separators=(',', ':'))


if __name__ == '__main__':
    main()

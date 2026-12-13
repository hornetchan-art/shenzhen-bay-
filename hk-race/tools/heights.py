"""Sample the LandsD photomesh along Peak Road to get road surface heights.

Walks the tileset, keeps b3dm tiles near the road at a target LOD, decodes their
triangles into local ENU, and ray-casts straight down at road sample points.
Output: heights.json with per-sample surface height (m, local ENU up).
"""
import json, struct, sys, urllib.parse
from concurrent.futures import ThreadPoolExecutor
import numpy as np
from scipy.spatial import cKDTree
from geo import fetch, box_corners, tile_matrix, ecef_to_enu
from road import load_centerline, resample

TARGET_GE = float(sys.argv[1]) if len(sys.argv) > 1 else 0.6
BUFFER = 28.0          # metres either side of the centreline to fetch mesh for

center, _ = load_centerline()
samples, _ = resample(center, 4.0)
tree2d = cKDTree(samples)

Y_UP_TO_Z_UP = np.array([[1, 0, 0, 0], [0, 0, -1, 0], [0, 1, 0, 0], [0, 0, 0, 1]], float)


def near_road(box, M):
    c = ecef_to_enu(box_corners(box, M))
    lo, hi = c[:, :2].min(0) - BUFFER, c[:, :2].max(0) + BUFFER
    mid = (lo + hi) / 2
    r = np.linalg.norm(hi - lo) / 2
    for i in tree2d.query_ball_point(mid, r):
        p = samples[i]
        if (lo <= p).all() and (p <= hi).all():
            return True
    return False


picked = []


def walk(t, M, base):
    M = tile_matrix(t, M)
    bv = t['boundingVolume']
    if 'box' in bv and not near_road(bv['box'], M):
        return
    c = t.get('content')
    if c:
        uri = c.get('uri') or c.get('url')
        full = urllib.parse.urljoin(base, uri)
        if uri.split('?')[0].endswith('.json'):
            data, url = fetch(full)
            walk(json.loads(data)['root'], M, url)
            return
        if t['geometricError'] <= TARGET_GE or not t.get('children'):
            picked.append((full, M))
            return
    for ch in t.get('children', []):
        walk(ch, M, base)


def decode(item):
    url, M = item
    d, _ = fetch(url)
    _, _, _, ftj, ftb, btj, btb = struct.unpack('<4sIIIIII', d[:28])
    glb = d[28 + ftj + ftb + btj + btb:]
    jl = struct.unpack('<I', glb[12:16])[0]
    g = json.loads(glb[20:20 + jl])
    bin_off = 20 + jl + 8
    def acc(i):
        a = g['accessors'][i]; bv = g['bufferViews'][a['bufferView']]
        off = bin_off + bv.get('byteOffset', 0) + a.get('byteOffset', 0)
        dt = {5126: np.float32, 5125: np.uint32, 5123: np.uint16}[a['componentType']]
        n = {'VEC3': 3, 'VEC2': 2, 'SCALAR': 1}[a['type']]
        return np.frombuffer(glb, dt, a['count'] * n, off).reshape(-1, n) if n > 1 else \
            np.frombuffer(glb, dt, a['count'], off)
    tris = []
    for node in g['nodes']:
        if 'mesh' not in node:
            continue
        for p in g['meshes'][node['mesh']]['primitives']:
            pos = acc(p['attributes']['POSITION']).astype(np.float64)
            idx = acc(p['indices']).astype(np.int64)
            W = M @ Y_UP_TO_Z_UP
            ecef = (np.c_[pos, np.ones(len(pos))] @ W.T)[:, :3]
            tris.append(ecef_to_enu(ecef)[idx.reshape(-1, 3)])
    return np.concatenate(tris) if tris else np.zeros((0, 3, 3))


def main():
    root, url = fetch('tileset.json')
    walk(json.loads(root)['root'], np.eye(4), url)
    print('tiles picked', len(picked), file=sys.stderr)
    with ThreadPoolExecutor(12) as ex:
        tris = np.concatenate(list(ex.map(decode, picked)))
    print('triangles', len(tris), file=sys.stderr)
    np.save('road_tris.npy', tris.astype(np.float32))


if __name__ == '__main__':
    main()

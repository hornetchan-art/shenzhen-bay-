"""Chain the OSM Peak Road ways into one polyline (Stubbs Rd end -> The Peak) in local ENU metres."""
import json, math
import numpy as np
from geo import latlon_to_enu

MAIN_IDS = [23752743, 492830379, 156335569, 492830378, 1486795870, 1486795871, 245435901,
            951194438, 156335568, 156335567, 492657362, 492658229, 245435906, 492658230,
            156335566, 492658231, 4338992]


def load_centerline(path='peak_osm.json'):
    ways = {w['id']: [(p['lat'], p['lon']) for p in w['geometry']]
            for w in json.load(open(path))['elements']}
    segs = [ways[i] for i in MAIN_IDS]
    # start from the east end of the first way (lon 114.16996 -> Wong Nai Chung Gap side)
    pts = list(segs[0])
    if pts[0][1] < pts[-1][1]:
        pts.reverse()
    for s in segs[1:]:
        tail = pts[-1]
        d0 = math.dist(tail, s[0]); d1 = math.dist(tail, s[-1])
        s = s if d0 <= d1 else s[::-1]
        if min(d0, d1) > 2e-4:
            raise ValueError(f'gap {min(d0, d1)} while chaining')
        pts.extend(s[1:])
    enu = np.array([latlon_to_enu(la, lo)[:2] for la, lo in pts])
    # drop duplicate / near-duplicate vertices
    keep = [0]
    for i in range(1, len(enu)):
        if np.linalg.norm(enu[i] - enu[keep[-1]]) > 0.5:
            keep.append(i)
    return enu[keep], [pts[i] for i in keep]


def resample(poly, step):
    seg = np.linalg.norm(np.diff(poly, axis=0), axis=1)
    s = np.r_[0, np.cumsum(seg)]
    n = int(s[-1] // step) + 1
    t = np.linspace(0, s[-1], n)
    return np.c_[np.interp(t, s, poly[:, 0]), np.interp(t, s, poly[:, 1])], t


def smooth(poly, iters=3):
    p = poly.copy()
    for _ in range(iters):
        p[1:-1] = 0.25 * p[:-2] + 0.5 * p[1:-1] + 0.25 * p[2:]
    return p


if __name__ == '__main__':
    enu, ll = load_centerline()
    L = np.linalg.norm(np.diff(enu, axis=0), axis=1).sum()
    print('vertices', len(enu), 'length m', round(L), 'start', ll[0], 'end', ll[-1])

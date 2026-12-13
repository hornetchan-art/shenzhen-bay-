"""Shared geodesy + tileset helpers for the Peak Road track builder."""
import json, math, os, urllib.request, urllib.parse, hashlib
import numpy as np

BASE = 'https://data.map.gov.hk/api/3d-data/3dtiles/f2/'
KEY = '3967f8f365694e0798af3e7678509421'
CACHE = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'cache')
os.makedirs(CACHE, exist_ok=True)

A = 6378137.0
F = 1 / 298.257223563
E2 = F * (2 - F)

# Local frame origin: middle of Peak Road (near Magazine Gap).
ORIGIN_LAT, ORIGIN_LON = 22.2675, 114.1600


def geodetic_to_ecef(lat, lon, h):
    la, lo = math.radians(lat), math.radians(lon)
    n = A / math.sqrt(1 - E2 * math.sin(la) ** 2)
    return np.array([(n + h) * math.cos(la) * math.cos(lo),
                     (n + h) * math.cos(la) * math.sin(lo),
                     (n * (1 - E2) + h) * math.sin(la)])


def ecef_to_geodetic(x, y, z):
    lon = math.atan2(y, x)
    p = math.hypot(x, y)
    lat = math.atan2(z, p * (1 - E2))
    for _ in range(6):
        n = A / math.sqrt(1 - E2 * math.sin(lat) ** 2)
        h = p / math.cos(lat) - n
        lat = math.atan2(z, p * (1 - E2 * n / (n + h)))
    return math.degrees(lat), math.degrees(lon), h


def enu_frame(lat=ORIGIN_LAT, lon=ORIGIN_LON):
    la, lo = math.radians(lat), math.radians(lon)
    e = np.array([-math.sin(lo), math.cos(lo), 0])
    n = np.array([-math.sin(la) * math.cos(lo), -math.sin(la) * math.sin(lo), math.cos(la)])
    u = np.array([math.cos(la) * math.cos(lo), math.cos(la) * math.sin(lo), math.sin(la)])
    R = np.vstack([e, n, u])  # rows: ECEF -> ENU
    return geodetic_to_ecef(lat, lon, 0.0), R


ORIGIN_ECEF, R_ENU = enu_frame()


def ecef_to_enu(p):
    return (np.asarray(p) - ORIGIN_ECEF) @ R_ENU.T


def latlon_to_enu(lat, lon, h=0.0):
    return ecef_to_enu(geodetic_to_ecef(lat, lon, h))


def fetch(rel_url):
    """GET a URL relative to the tileset base (with key), cached on disk."""
    url = urllib.parse.urljoin(BASE, rel_url)
    sep = '&' if '?' in url else '?'
    full = url + sep + 'key=' + KEY
    fn = os.path.join(CACHE, hashlib.sha1(url.encode()).hexdigest())
    if os.path.exists(fn):
        return open(fn, 'rb').read(), url
    req = urllib.request.Request(full, headers={'User-Agent': 'peak-road-track-builder'})
    data = urllib.request.urlopen(req, timeout=60).read()
    open(fn, 'wb').write(data)
    return data, url


def box_corners(box, M=np.eye(4)):
    c = np.array(box[0:3]); x = np.array(box[3:6]); y = np.array(box[6:9]); z = np.array(box[9:12])
    pts = [c + sx * x + sy * y + sz * z for sx in (-1, 1) for sy in (-1, 1) for sz in (-1, 1)]
    pts = np.array(pts)
    return (np.c_[pts, np.ones(8)] @ M.T)[:, :3]


def tile_matrix(t, parent):
    if 'transform' in t:
        return parent @ np.array(t['transform']).reshape(4, 4).T
    return parent

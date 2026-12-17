"""Independent program check of a road-sign bake, from SGN1 + SGM1 + the corridor data only.

It re-implements the placement validity rules of the plan with shapely polygons (not the bake's
32 m grid), so a bug shared with road_signs.py cannot hide a violation:
  - a carriageway quad per road segment (the road's half width at each end: HWD1 per point, else
    width / 2), non-tunnel;
  - bridge quads (for the deck rule) with a 0.8 m parapet margin;
  - building footprints (buildings.bytes BLD2 for Hong Kong + the corridor; lan's Shenzhen footprints
    from game_data.json mapped with the world.json shenzhen frame, as CorridorWorld.MakeFrame does);
  - a disc for every structure leg (SGM1 legs, transformed by the sign's placement).
  - tunnel quads (the tube: half + 1.5 m, surface - 0.5 .. + 6.1 m) and ground carriageways (the
    drawn ground within 5 m of their edge is their surface) for the support rule: every leg's foot
    within 0.3 m of its ground, or of its own bridge deck when SGN1 marks it deck-mounted.
It reconstructs each sign's structures and panels from SGN1 + SGM1 and reports the counts by kind and
region and 'violations: road N, building N, deck N, support N, tunnel N, water N, photo N' (counted
per sign). Exit 1 if a road, building, deck, support or tunnel violation is found. --selftest moves one sign onto a carriageway in memory and
must report exactly 1 road violation.

    python signscan.py <corridor dir> <bake OUT> [--json PATH] [--selftest]
<corridor dir> = Assets/PeakRoad/Resources/Corridor (roads/heightgrid/ground20/buildings/world +
sign_models.bytes). <bake OUT> holds signs.bytes (raw SGN1).
"""
import argparse, gzip, json, math, os, struct, sys
from collections import defaultdict
import numpy as np
from shapely.geometry import Polygon, Point, LineString
from shapely.strtree import STRtree
from shapely import distance as shp_distance

# ---------------------------------------------------------------- geodesy (corridor_build.py)
A, F = 6378137.0, 1 / 298.257223563
E2 = F * (2 - F)
ORIGIN = (22.40, 114.04)

def ecef(lat, lon, h=0.0):
    la, lo = np.radians(lat), np.radians(lon)
    n = A / np.sqrt(1 - E2 * np.sin(la) ** 2)
    return np.stack([(n + h) * np.cos(la) * np.cos(lo), (n + h) * np.cos(la) * np.sin(lo), (n * (1 - E2) + h) * np.sin(la)], -1)

def in_shenzhen(x, z):
    return z > 12500.0 or (x < -6000.0 and z > 7800.0)

def gunzip(path):
    with gzip.open(path, 'rb') as f:
        return f.read()

def read_maybe_gz(path):
    b = open(path, 'rb').read()
    if b[:2] == b'\x1f\x8b':
        return gzip.decompress(b)
    return b

# ---------------------------------------------------------------- SGM1 models
def read_models(path):
    b = read_maybe_gz(path)
    assert b[:4] == b'SGM1', b[:4]
    n = struct.unpack_from('<I', b, 4)[0]; o = 8
    models = []
    for _ in range(n):
        nl = b[o]; name = b[o + 1:o + 1 + nl].decode(); o += 1 + nl
        mount = b[o]; nlegs = b[o + 1]; o += 4
        span, height, my0, my1, mx = struct.unpack_from('<5f', b, o); o += 20
        legs = []
        for _ in range(nlegs):
            lx, lz, r = struct.unpack_from('<3f', b, o); o += 12
            legs.append((lx, lz, r))
        nv, ni = struct.unpack_from('<II', b, o); o += 8
        o += nv * 12 + nv * 12 + ni * 4
        models.append(dict(name=name, mount=mount, height=height, legs=legs, span=span))
    return models

# ---------------------------------------------------------------- SGN1 signs
def read_signs(path):
    b = read_maybe_gz(path)
    assert b[:4] == b'SGN1', b[:4]
    n, npages, flags = struct.unpack_from('<IHH', b, 4); o = 12
    pages = []
    for _ in range(npages):
        L = b[o]; pages.append(b[o + 1:o + 1 + L].decode()); o += 1 + L
        if flags & 1:
            o += 8                            # the page's steel block uv (f32 u, v)
    signs = []
    for _ in range(n):
        kind, region, ns, npn = struct.unpack_from('<BBBB', b, o); sid = struct.unpack_from('<I', b, o + 4)[0]; o += 8
        ax, ay, az, yaw = struct.unpack_from('<4f', b, o); o += 16
        structs = []
        for _ in range(ns):
            mi, sup = b[o], b[o + 1]; o += 4
            x, y, z, syaw = struct.unpack_from('<4f', b, o); o += 16
            structs.append(dict(model=mi, x=x, y=y, z=z, yaw=syaw, deck=sup == 1))
        panels = []
        for _ in range(npn):
            page, shape, two, over = struct.unpack_from('<BBBB', b, o); o += 4
            cx, cy, cz, pyaw = struct.unpack_from('<4f', b, o); o += 16
            w, h = struct.unpack_from('<2f', b, o); o += 8
            u0, v0, u1, v1 = struct.unpack_from('<4f', b, o); o += 16
            panels.append(dict(page=page, shape=shape, two=two, over=over, cx=cx, cy=cy, cz=cz,
                               yaw=pyaw, w=w, h=h))
        signs.append(dict(kind=kind, region=region, id=sid, ax=ax, ay=ay, az=az, yaw=yaw,
                          structs=structs, panels=panels))
    return signs

# ---------------------------------------------------------------- corridor data
def read_roads(path):
    b = gunzip(path)
    rds2 = b[:4] == b'RDS2'
    n = struct.unpack_from('<I', b, 4)[0]; o = 8
    roads = []
    for _ in range(n):
        cls, lanes, byte2, flags, width, npt = struct.unpack_from('<BBBBfI', b, o); o += 12
        pts = np.frombuffer(b, np.float32, npt * 3, o).reshape(-1, 3).astype(np.float64); o += npt * 12
        roads.append(dict(cls=cls, flags=flags, width=width, half=width / 2.0, pts=pts))
    if o < len(b) and b[o:o + 4] == b'HWD1':     # road-fix: half width per point (tapers where ways join)
        tot = struct.unpack_from('<I', b, o + 4)[0]
        hw = np.frombuffer(b, np.float32, tot, o + 8).astype(np.float64); k = 0
        for r in roads:
            r['halfpt'] = hw[k:k + len(r['pts'])]; k += len(r['pts'])
    return rds2, roads

def read_grid(path, kind):
    b = gunzip(path)
    rows, cols = struct.unpack_from('<II', b, 4)
    x0, z0, step = struct.unpack_from('<3f', b, 12)
    if kind == 'hgt':
        nn = rows * cols
        hgt = np.frombuffer(b, np.float32, nn, 24).astype(np.float64).reshape(rows, cols)
        mask = np.frombuffer(b, np.uint8, nn, 24 + nn * 4).copy().reshape(rows, cols)
        return dict(rows=rows, cols=cols, x0=x0, z0=z0, step=step, hgt=hgt, mask=mask)
    g = np.frombuffer(b, np.int16, rows * cols, 24).astype(np.float64).reshape(rows, cols) * 0.04 - 120.0
    return dict(rows=rows, cols=cols, x0=x0, z0=z0, step=step, g=g)

def read_buildings(path):
    polys = []
    if not os.path.exists(path):
        return polys
    b = gunzip(path); n = struct.unpack_from('<I', b, 4)[0]; o = 8
    v2 = b[3:4] == b'2'
    for _ in range(n):
        npt = struct.unpack_from('<H', b, o)[0]; o += 8
        if v2:
            o += 8
        pts = np.frombuffer(b, np.float32, npt * 2, o).reshape(-1, 2).astype(np.float64); o += npt * 8
        if len(pts) >= 3:
            polys.append(pts)
    return polys

def look_rotation(fwd, up):
    z = np.asarray(fwd, float); z /= np.linalg.norm(z)
    x = np.cross(np.asarray(up, float), z); x /= np.linalg.norm(x)
    y = np.cross(z, x)
    return np.column_stack([x, y, z])

def read_lan_buildings(path, frame):
    polys = []
    if not path or not os.path.exists(path) or not frame:
        return polys
    d = json.load(open(path)); pos = np.array(frame['pos'], float)
    Rm = look_rotation(frame['fwd'], frame['up']); sc = np.array(frame.get('scale', [1, 1, 1]), float)
    for bl in d.get('buildings', []):
        p = bl.get('p')
        if not p or len(p) < 6:
            continue
        xz = np.array(p, float).reshape(-1, 2)
        loc = np.column_stack([xz[:, 0] * sc[0], np.zeros(len(xz)), xz[:, 1] * sc[2]])
        wld = (Rm @ loc.T).T + pos
        polys.append(wld[:, [0, 2]])
    return polys

# supports and tunnel tubes (the same constants as road_signs.py and RoadSigns.cs): a leg stands on
# the ground (foot within SUPPORT_TOL; gantry legs reach 3 m below the reference: ground in
# [foot - TOL, reference + GANTRY_UP]) or, when SGN1 marks it deck-mounted, on a bridge deck within
# DECK_REACH (in the barrier: the road rule counts its axis, radius 0). No leg or panel inside a
# tunnel tube (within half + TUBE_SIDE + r, overlapping [surface - 0.5, surface + TUBE_TOP]).
SUPPORT_TOL, SUPPORT_NEAR, GANTRY_UP = 0.3, 5.0, 1.0
DECK_REACH = 0.5
TUBE_SIDE, TUBE_TOP = 1.5, 6.1

# ---------------------------------------------------------------- geometry model
class Geom:
    def __init__(self, corridor, lan_path):
        rds2, roads = read_roads(os.path.join(corridor, 'roads.bytes'))
        self.hg = read_grid(os.path.join(corridor, 'heightgrid.bytes'), 'hgt')
        self.g20 = read_grid(os.path.join(corridor, 'ground20.bytes'), 'grd')
        wj = json.load(open(os.path.join(corridor, 'world.json')))
        self.geoid = wj.get('geoid', -3.0)
        self.roads = roads
        self.peak = next((i for i, r in enumerate(roads) if r['flags'] & 16), -1)
        quads = []; self.qmeta = []
        bridges = []; self.bmeta = []
        tubes = []; self.tmeta = []
        grounds = []; self.gmeta = []; self.ghalf = []
        for ri, r in enumerate(roads):
            pts = r['pts']; flags = r['flags']; cls = r['cls']
            lift = self._lift(rds2, flags, cls, pts)
            surfy = pts[:, 1] + lift
            hp = r.get('halfpt')
            tun = bool(flags & 2); br = bool(flags & 1)
            for i in range(len(pts) - 1):
                ax, az = pts[i, 0], pts[i, 2]; bx, bz = pts[i + 1, 0], pts[i + 1, 2]
                d = np.array([bx - ax, bz - az]); L = np.hypot(*d)
                if L < 1e-6:
                    continue
                rt = np.array([d[1], -d[0]]) / L
                c0 = np.array([ax, az]); c1 = np.array([bx, bz])
                h0 = r['half'] if hp is None else hp[i]; h1 = r['half'] if hp is None else hp[i + 1]
                poly = Polygon([c0 + rt * h0, c1 + rt * h1, c1 - rt * h1, c0 - rt * h0])
                if not tun:
                    quads.append(poly)
                    self.qmeta.append((ri, surfy[i], surfy[i + 1], c0, c1))
                else:
                    tubes.append(poly)
                    self.tmeta.append((ri, surfy[i], surfy[i + 1], c0, c1))
                if not tun and not br and not (flags & 16):
                    grounds.append(poly)
                    self.gmeta.append((ri, surfy[i], surfy[i + 1], c0, c1))
                    self.ghalf.append((h0, h1))
                if br:
                    bridges.append(poly)
                    self.bmeta.append((ri, surfy[i], surfy[i + 1], c0, c1))
        self.road_flags = [r['flags'] for r in roads]
        self.quads = quads
        self.qtree = STRtree(quads) if quads else None
        self.bridges = bridges
        self.btree = STRtree(bridges) if bridges else None
        self.tubes = tubes
        self.ttree = STRtree(tubes) if tubes else None
        self.grounds = grounds
        self.gtree = STRtree(grounds) if grounds else None
        # the support rule is radial (distance to the clamped segment point - half), which reaches past
        # a quad's end face; query with the widest half added so no such segment is missed
        self.gmaxhalf = max((max(h) for h in self.ghalf), default=0.0)
        blds = read_buildings(os.path.join(corridor, 'buildings.bytes')) + read_lan_buildings(lan_path, wj.get('shenzhen'))
        self.blds = [Polygon(p) for p in blds if len(p) >= 3]
        self.bldtree = STRtree(self.blds) if self.blds else None

    def _lift(self, rds2, flags, cls, pts):
        if rds2:
            return np.zeros(len(pts))
        if flags & 16:
            return np.full(len(pts), 0.15)
        st = flags & 3
        base = 0.04 if not st else 0.05 + (5 - min(5, cls)) * 0.012 + (0.006 if flags & 8 else 0)
        lift = np.full(len(pts), base)
        for i, p in enumerate(pts):
            if self.mask_at(p[0], p[2]) == 2:
                lift[i] += 0.3
        return lift

    # ---- grids
    def ground(self, x, z):
        g = self.g20
        ru = (x - g['x0']) / g['step']; rv = (z - g['z0']) / g['step']
        if 0 <= ru <= g['cols'] - 1 and 0 <= rv <= g['rows'] - 1:
            c = min(int(ru), g['cols'] - 2); r = min(int(rv), g['rows'] - 2)
            fu, fv = ru - c, rv - r; G = g['g']
            return (G[r, c] * (1 - fu) + G[r, c + 1] * fu) * (1 - fv) + (G[r + 1, c] * (1 - fu) + G[r + 1, c + 1] * fu) * fv
        h = self.hg
        u = (x - h['x0']) / h['step']; v = (z - h['z0']) / h['step']
        if u < 0 or v < 0 or u > h['cols'] - 1 or v > h['rows'] - 1:
            return self.sea(x, z) - 6
        c = min(int(u), h['cols'] - 2); r = min(int(v), h['rows'] - 2)
        return h['hgt'][r, c]

    def sea(self, x, z):
        return self.geoid - (x * x + z * z) / (2 * 6371000.0)

    def mask_at(self, x, z):
        h = self.hg
        c = int(round((x - h['x0']) / h['step'])); r = int(round((z - h['z0']) / h['step']))
        if c < 0 or r < 0 or c >= h['cols'] or r >= h['rows']:
            return 1
        return h['mask'][r, c]

    def is_photo(self, x, z):
        return self.mask_at(x, z) == 2

    def in_bounds(self, x, z):
        h = self.hg
        return (x > h['x0'] + 200 and z > h['z0'] + 200 and
                x < h['x0'] + (h['cols'] - 1) * h['step'] - 200 and
                z < h['z0'] + (h['rows'] - 1) * h['step'] - 200)

    def is_water(self, x, z):
        h = self.hg
        c = int(math.floor((x - h['x0']) / h['step'])); r = int(math.floor((z - h['z0']) / h['step']))
        if c < 0 or r < 0 or c >= h['cols'] - 1 or r >= h['rows'] - 1:
            return True

        def corner(rr, cc):
            if h['mask'][rr, cc] == 1:
                return True
            x0 = h['x0'] + cc * h['step']; z0 = h['z0'] + rr * h['step']
            return h['hgt'][rr, cc] >= self.sea(x0, z0) + 0.3
        cw = corner(r, c) and corner(r, c + 1) and corner(r + 1, c) and corner(r + 1, c + 1)
        anysea = 1 in (h['mask'][r, c], h['mask'][r, c + 1], h['mask'][r + 1, c], h['mask'][r + 1, c + 1])
        return cw and anysea and self.ground(x, z) < self.sea(x, z) + 0.25

    # ---- queries
    def _surf_at(self, meta, x, z):
        ri, y0, y1, c0, c1 = meta
        ab = c1 - c0; ll = ab @ ab
        t = max(0.0, min(1.0, ((np.array([x, z]) - c0) @ ab) / (ll + 1e-9)))
        return y0 + (y1 - y0) * t

    def road_hit(self, x, z, r, ylo, yhi):
        if self.qtree is None:
            return False
        pt = Point(x, z)
        for i in self.qtree.query(pt.buffer(0.3 + r + 0.01)):
            poly = self.quads[i]
            if poly.distance(pt) <= 0.3 + r:
                if ylo <= self._surf_at(self.qmeta[i], x, z) <= yhi:
                    return True
        return False

    def deck_hit(self, x, z, r, foot, top):
        if self.btree is None:
            return False
        pt = Point(x, z)
        for i in self.btree.query(pt.buffer(0.8 + r + 0.01)):
            poly = self.bridges[i]
            if poly.distance(pt) <= 0.8 + r:
                if foot - 1.0 <= self._surf_at(self.bmeta[i], x, z) <= top + 0.5:
                    return True
        return False

    def ground_support(self, x, z, yhint):
        """the drawn ground: the nearest ground carriageway's surface within SUPPORT_NEAR of its edge
        (distance to the clamped segment point - half, as road_signs.py and CorridorWorld) and 4 m of
        yhint (the surface blends to the road over 30 m), else the physics raster"""
        if self.gtree is not None:
            pt = Point(x, z); best = None
            q = np.array([x, z])
            for i in self.gtree.query(pt.buffer(SUPPORT_NEAR + self.gmaxhalf + 0.01)):
                ri, _, _, c0, c1 = self.gmeta[i]
                ab = c1 - c0; t = max(0.0, min(1.0, ((q - c0) @ ab) / (ab @ ab + 1e-9)))
                h0, h1 = self.ghalf[i]
                e = float(np.linalg.norm(c0 + ab * t - q)) - (h0 + (h1 - h0) * t)   # beyond the edge, radial
                if e <= SUPPORT_NEAR:
                    y = self._surf_at(self.gmeta[i], x, z)
                    if abs(y - yhint) <= 4.0 and (best is None or e < best[0]):
                        best = (e, y)
            if best is not None:
                return best[1]
        return self.ground(x, z)

    def deck_support(self, x, z, foot):
        """a bridge deck within DECK_REACH of (x, z) whose surface is within SUPPORT_TOL of foot"""
        if self.btree is None:
            return False
        pt = Point(x, z)
        for i in self.btree.query(pt.buffer(DECK_REACH + 0.01)):
            if self.bridges[i].distance(pt) <= DECK_REACH and abs(self._surf_at(self.bmeta[i], x, z) - foot) <= SUPPORT_TOL:
                return True
        return False

    def tube_hit(self, x, z, r, ylo, yhi):
        """inside a tunnel tube: within TUBE_SIDE + r of a tunnel carriageway, [ylo, yhi] overlapping
        [surface - 0.5, surface + TUBE_TOP]"""
        if self.ttree is None:
            return False
        pt = Point(x, z)
        for i in self.ttree.query(pt.buffer(TUBE_SIDE + r + 0.01)):
            if self.tubes[i].distance(pt) <= TUBE_SIDE + r:
                y = self._surf_at(self.tmeta[i], x, z)
                if yhi >= y - 0.5 and ylo <= y + TUBE_TOP:
                    return True
        return False

    def bld_hit(self, x, z, r=0.3):
        if self.bldtree is None:
            return False
        pt = Point(x, z)
        for i in self.bldtree.query(pt.buffer(r + 0.01)):
            if self.blds[i].distance(pt) <= r:
                return True
        return False

    def own_is_ground(self, x, z):
        """the sign's own road = the nearest non-tunnel carriageway to the anchor; the deck rule
        applies only when it is a ground road (flags & 3 == 0)"""
        if self.qtree is None:
            return True
        i = self.qtree.nearest(Point(x, z))
        ri = self.qmeta[i][0]
        return (self.road_flags[ri] & 3) == 0

    def overhead_block(self, x, z, bottom, top):
        """a carriageway surface under (x,z) within [bottom-5, top+0.5] (non-tunnel)"""
        if self.qtree is None:
            return False
        pt = Point(x, z)
        for i in self.qtree.query(pt):
            if self.quads[i].contains(pt) or self.quads[i].distance(pt) < 1e-6:
                y = self._surf_at(self.qmeta[i], x, z)
                if bottom - 5.0 <= y <= top + 0.5:
                    return True
        return False

# ---------------------------------------------------------------- scan
def rotxz(lx, lz, yaw):
    c, s = math.cos(yaw), math.sin(yaw)
    return lx * c + lz * s, -lx * s + lz * c

GANTRY = 2

def panel_samples(p):
    lat = (math.cos(p['yaw'] + math.pi / 2), math.sin(p['yaw'] + math.pi / 2))
    # the panel face normal yaw is atan2(nx, nz); its horizontal (width) axis is perpendicular
    nx = math.sin(p['yaw']); nz = math.cos(p['yaw'])
    wx, wz = nz, -nx                       # perpendicular to the normal in the ground plane
    half = p['w'] / 2
    return [(p['cx'] + wx * half * f, p['cz'] + wz * half * f) for f in (-1.0, -0.5, 0.0, 0.5, 1.0)]

RULES = ('road', 'building', 'deck', 'support', 'tunnel', 'water', 'photo')

def scan(geom, models, signs):
    counts = defaultdict(int)
    viol = defaultdict(int)
    per = []
    for s in signs:
        kind = ['direction', 'street', 'speed'][s['kind']]
        reg = ['Shenzhen', 'Hong Kong'][s['region']]
        counts[f'{kind}|{reg}'] += 1
        v = set()
        for st in s['structs']:
            m = models[st['model']]
            gantry = m['mount'] == GANTRY
            foot = st['y'] - (3.0 if gantry else 0.0)
            top = st['y'] + m['height']
            if geom.is_photo(st['x'], st['z']):
                v.add('photo')
            if not st['deck'] and geom.is_water(st['x'], st['z']):
                v.add('water')
            for (lx, lz, r) in m['legs']:
                dx, dz = rotxz(lx, lz, st['yaw'])
                wx, wz = st['x'] + dx, st['z'] + dz
                if st['deck']:
                    if not geom.deck_support(wx, wz, foot):
                        v.add('support')
                else:
                    g = geom.ground_support(wx, wz, st['y'])
                    if not (foot - SUPPORT_TOL <= g <= st['y'] + GANTRY_UP if gantry else abs(g - foot) <= SUPPORT_TOL):
                        v.add('support')
                    if geom.deck_hit(wx, wz, r, foot, top):
                        v.add('deck')
                if geom.road_hit(wx, wz, 0.0 if st['deck'] else r, foot - 0.5, top + 0.5):
                    v.add('road')
                if geom.bld_hit(wx, wz, 0.3):
                    v.add('building')
                if geom.tube_hit(wx, wz, r, foot, top):
                    v.add('tunnel')
        for p in s['panels']:
            top = p['cy'] + p['h'] / 2; bottom = p['cy'] - p['h'] / 2
            for (qx, qz) in panel_samples(p):
                if p['over']:
                    if geom.overhead_block(qx, qz, bottom, top):
                        v.add('road')
                else:
                    if geom.road_hit(qx, qz, 0.0, bottom - 0.5, top + 0.5):
                        v.add('road')
                    if geom.bld_hit(qx, qz, 0.3):
                        v.add('building')
                if geom.tube_hit(qx, qz, 0.0, bottom, top):
                    v.add('tunnel')
        for k in v:
            viol[k] += 1
        per.append((s, v))
    return counts, viol, per

def selftest(geom, models, signs):
    """move one sign onto a carriageway (the centre of the first non-tunnel segment, at its surface
    height) so exactly one road violation is reported"""
    s = signs[0]
    ri, y0, y1, c0, c1 = geom.qmeta[0]
    cx, cz = (c0 + c1) / 2; cy = (y0 + y1) / 2
    for st in s['structs']:
        st['x'], st['z'], st['y'] = float(cx), float(cz), float(cy)
    for p in s['panels']:
        p['cx'], p['cz'], p['cy'], p['over'] = float(cx), float(cz), float(cy + 2.5), 0
    return signs

def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('corridor')
    ap.add_argument('out')
    ap.add_argument('--json')
    ap.add_argument('--selftest', action='store_true')
    ap.add_argument('--lan', default=None, help='game_data.json for lan\'s Shenzhen footprints '
                    '(default: <corridor>/../../../Resources/game_data.json)')
    args = ap.parse_args()
    lan = args.lan or os.path.normpath(os.path.join(args.corridor, '..', '..', '..', 'Resources', 'game_data.json'))
    models = read_models(os.path.join(args.corridor, 'sign_models.bytes'))
    signs = read_signs(os.path.join(args.out, 'signs.bytes'))
    geom = Geom(args.corridor, lan)
    if args.selftest:
        signs = selftest(geom, models, signs)
    counts, viol, per = scan(geom, models, signs)
    print('signs', len(signs))
    for k in sorted(counts):
        print('  ', k, counts[k])
    line = 'violations: ' + ', '.join(f'{k} {viol[k]}' for k in RULES)
    print(line)
    if args.json:
        json.dump(dict(counts=dict(counts), violations={k: viol[k] for k in RULES}, signs=len(signs),
                       offenders={k: [s['id'] for s, v in per if k in v][:50] for k in RULES}),
                  open(args.json, 'w'), ensure_ascii=False, indent=1)
    bad = sum(viol[k] for k in ('road', 'building', 'deck', 'support', 'tunnel'))
    if args.selftest:
        ok = viol['road'] == 1
        print('selftest:', 'ok (1 road violation)' if ok else f'FAIL (road {viol["road"]})')
        sys.exit(0 if ok else 1)
    sys.exit(1 if bad else 0)

if __name__ == '__main__':
    main()

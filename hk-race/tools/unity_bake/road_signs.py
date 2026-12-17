"""Place the road signs on the installed 深港 corridor data and bake SGN1 + the face atlases.

Offline placement, in Python, on the installed game data (Decision 1): it reads the gzip'd corridor
.bytes and the OSM snapshot, maps every roads.bytes road to its OSM way by geometry (Decision 2),
builds the road graph, finds the forks, junctions and speed-limit changes, fills the missing texts
(OSM first, then pinyin for Shenzhen English and a documented term list for Hong Kong Chinese),
places each sign with the mount ladder and the validity rules (never on a road surface, in a building
or on a bridge deck), lays out and packs the faces with sign_faces.py and writes:
  OUT/signs.bytes        SGN1 (gzip -9 -n before install)
  OUT/sign_atlas_0.png   direction faces (64 px/m)
  OUT/sign_atlas_1.png   street-name plates (128 px/m) and speed discs (256 px)
  OUT/signs.json         every sign (id, kind, region, mount, OSM ways, texts + sources, anchor,
                         station shift) and a 'dropped' list with reasons
  OUT/signs_report.json  counts by kind x region x mount, drops by reason, text shares, atlas
                         densities, mapping share

    python road_signs.py --corridor <Resources/Corridor> --osm <corridor-inputs> --nodes <sign_nodes.json>
        --lan <game_data.json> --models <sign_models.json> --fonts <fonts dir> OUT
Set OMP_NUM_THREADS=4 (shared machine). The game re-checks every sign at load and drops failures,
so a stale bake fails smoke.
"""
import argparse, gzip, json, math, os, struct, sys, time
from collections import defaultdict
import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import sign_faces as sf

T0 = time.time()

# ---------------------------------------------------------------- geodesy (corridor_build.py l.46-60)
ORIGIN = (22.40, 114.04)
A, F = 6378137.0, 1 / 298.257223563
E2 = F * (2 - F)

def ecef(lat, lon, h=0.0):
    la, lo = np.radians(lat), np.radians(lon)
    n = A / np.sqrt(1 - E2 * np.sin(la) ** 2)
    return np.stack([(n + h) * np.cos(la) * np.cos(lo), (n + h) * np.cos(la) * np.sin(lo), (n * (1 - E2) + h) * np.sin(la)], -1)

def enu_rot(lat, lon):
    la, lo = math.radians(lat), math.radians(lon)
    return np.array([[-math.sin(lo), math.cos(lo), 0],
                     [-math.sin(la) * math.cos(lo), -math.sin(la) * math.sin(lo), math.cos(la)],
                     [math.cos(la) * math.cos(lo), math.cos(la) * math.sin(lo), math.sin(la)]])

_O = ecef(*ORIGIN, 0.0); _R = enu_rot(*ORIGIN)

def to_world(lat, lon, h=0.0):            # -> (e=x, n=z) ; u dropped (h=0)
    p = (ecef(np.asarray(lat, float), np.asarray(lon, float), np.asarray(h, float)) - _O) @ _R.T
    return p[..., 0], p[..., 1]

def in_shenzhen(x, z):                     # CorridorWorld.InShenzhen
    return z > 12500.0 or (x < -6000.0 and z > 7800.0)

# ---------------------------------------------------------------- readers
def gunzip(path):
    with gzip.open(path, 'rb') as f:
        return f.read()

def read_roads(path):
    b = gunzip(path)
    magic = b[:4]; rds2 = magic == b'RDS2'
    n = struct.unpack_from('<I', b, 4)[0]; o = 8
    roads = []
    for w in range(n):
        cls, lanes, byte2, flags, width, npt = struct.unpack_from('<BBBBfI', b, o); o += 12
        pts = np.frombuffer(b, np.float32, npt * 3, o).reshape(-1, 3).astype(np.float64); o += npt * 12
        roads.append(dict(cls=cls, lanes=lanes, sidewalk=byte2 / 10.0, flags=flags, width=width,
                          half=width / 2.0, pts=pts))
    half = None
    if o < len(b) and b[o:o + 4] == b'HWD1':                 # road-fix 9011cac: per-point half width
        tot = struct.unpack_from('<I', b, o + 4)[0]
        half = np.frombuffer(b, np.float32, tot, o + 8).astype(np.float64)
        k = 0
        for r in roads:
            m = len(r['pts'])
            r['halfpt'] = half[k:k + m]; k += m
    return magic.decode(), rds2, roads

def read_heightgrid(path):
    b = gunzip(path)
    rows, cols = struct.unpack_from('<II', b, 4)
    x0, z0, step = struct.unpack_from('<3f', b, 12)
    nn = rows * cols
    hgt = np.frombuffer(b, np.float32, nn, 24).astype(np.float64)
    mask = np.frombuffer(b, np.uint8, nn, 24 + nn * 4).copy()
    return dict(rows=rows, cols=cols, x0=x0, z0=z0, step=step, hgt=hgt.reshape(rows, cols), mask=mask.reshape(rows, cols))

def read_ground20(path):
    b = gunzip(path)
    if b[:4] != b'GRD1':
        return None
    rows, cols = struct.unpack_from('<II', b, 4)
    x0, z0, step = struct.unpack_from('<3f', b, 12)
    g = np.frombuffer(b, np.int16, rows * cols, 24).astype(np.float64) * 0.04 - 120.0
    return dict(rows=rows, cols=cols, x0=x0, z0=z0, step=step, g=g.reshape(rows, cols))

def read_buildings(path):
    if not os.path.exists(path):
        return []
    b = gunzip(path)
    n = struct.unpack_from('<I', b, 4)[0]; o = 8
    v2 = b[3:4] == b'2'
    polys = []
    for k in range(n):
        npt = struct.unpack_from('<H', b, o)[0]; o += 8
        if v2: o += 8
        pts = np.frombuffer(b, np.float32, npt * 2, o).reshape(-1, 2).astype(np.float64); o += npt * 8
        polys.append(pts)
    return polys

def look_rotation(fwd, up):
    """Unity Quaternion.LookRotation -> 3x3 rotation matrix (columns x, y, z)"""
    z = np.asarray(fwd, float); z /= np.linalg.norm(z)
    x = np.cross(np.asarray(up, float), z); x /= np.linalg.norm(x)
    y = np.cross(z, x)
    return np.column_stack([x, y, z])

def read_lan_buildings(path, frame):
    """lan's Shenzhen footprints (game_data.json buildings[i].p flat x,z) -> world x,z via the
    shenzhen frame, exactly as CorridorWorld.MakeFrame (LookRotation(fwd, up) then localScale)"""
    if not os.path.exists(path) or not frame:
        return []
    d = json.load(open(path))
    pos = np.array(frame['pos'], float)
    Rm = look_rotation(frame['fwd'], frame['up'])
    sc = np.array(frame.get('scale', [1, 1, 1]), float)
    polys = []
    for bl in d.get('buildings', []):
        p = bl.get('p')
        if not p or len(p) < 6:
            continue
        xz = np.array(p, float).reshape(-1, 2)
        loc = np.column_stack([xz[:, 0] * sc[0], np.zeros(len(xz)), xz[:, 1] * sc[2]])
        wld = (Rm @ loc.T).T + pos
        polys.append(wld[:, [0, 2]])
    return polys

# ---------------------------------------------------------------- terrain / masks (CorridorWorld)
class World:
    def __init__(self, hg, g20, geoid):
        self.hg = hg; self.g20 = g20; self.geoid = geoid

    def ground(self, x, z):
        g20 = self.g20
        if g20 is not None:
            ru = (x - g20['x0']) / g20['step']; rv = (z - g20['z0']) / g20['step']
            if 0 <= ru <= g20['cols'] - 1 and 0 <= rv <= g20['rows'] - 1:
                c = min(int(ru), g20['cols'] - 2); r = min(int(rv), g20['rows'] - 2)
                fu, fv = ru - c, rv - r; G = g20['g']
                return (G[r, c] * (1 - fu) + G[r, c + 1] * fu) * (1 - fv) + (G[r + 1, c] * (1 - fu) + G[r + 1, c + 1] * fu) * fv
        hg = self.hg
        u = (x - hg['x0']) / hg['step']; v = (z - hg['z0']) / hg['step']
        if u < 0 or v < 0 or u > hg['cols'] - 1 or v > hg['rows'] - 1:
            return self.sea(x, z) - 6.0
        c = min(int(u), hg['cols'] - 2); r = min(int(v), hg['rows'] - 2)
        fu, fv = u - c, v - r; H = hg['hgt']
        if fu + fv <= 1:
            return H[r, c] * (1 - fu - fv) + H[r, c + 1] * fu + H[r + 1, c] * fv
        return H[r + 1, c + 1] * (fu + fv - 1) + H[r + 1, c] * (1 - fu) + H[r, c + 1] * (1 - fv)

    def sea(self, x, z):
        return self.geoid - (x * x + z * z) / (2 * 6371000.0)

    def mask_at(self, x, z):
        hg = self.hg
        c = int(round((x - hg['x0']) / hg['step'])); r = int(round((z - hg['z0']) / hg['step']))
        if c < 0 or r < 0 or c >= hg['cols'] or r >= hg['rows']:
            return 1
        return hg['mask'][r, c]

    def is_photo(self, x, z):
        return self.mask_at(x, z) == 2

    def in_bounds(self, x, z):
        hg = self.hg
        return (x > hg['x0'] + 200 and z > hg['z0'] + 200 and
                x < hg['x0'] + (hg['cols'] - 1) * hg['step'] - 200 and
                z < hg['z0'] + (hg['rows'] - 1) * hg['step'] - 200)

    def corner_water(self, r, c):
        hg = self.hg; k = r, c
        if hg['mask'][k] == 1:
            return True
        x = hg['x0'] + c * hg['step']; z = hg['z0'] + r * hg['step']
        return hg['hgt'][k] >= self.sea(x, z) + 0.3

    def water_cell(self, r, c):
        hg = self.hg
        cw = (self.corner_water(r, c) and self.corner_water(r, c + 1) and
              self.corner_water(r + 1, c) and self.corner_water(r + 1, c + 1))
        anysea = 1 in (hg['mask'][r, c], hg['mask'][r, c + 1], hg['mask'][r + 1, c], hg['mask'][r + 1, c + 1])
        return cw and anysea

    def is_water(self, x, z):
        hg = self.hg
        c = int(math.floor((x - hg['x0']) / hg['step'])); r = int(math.floor((z - hg['z0']) / hg['step']))
        if c < 0 or r < 0 or c >= hg['cols'] - 1 or r >= hg['rows'] - 1:
            return True
        return self.water_cell(r, c) and self.ground(x, z) < self.sea(x, z) + 0.25

# ---------------------------------------------------------------- surface lift (corridor_check.py l.25)
def road_lift(rds2, r, world):
    """per-point surface lift above the stored polyline y (RDS1); 0 for RDS2"""
    pts = r['pts']; flags = r['flags']; cls = r['cls']
    if rds2:
        return np.zeros(len(pts))
    if flags & 16:                                   # Peak Road
        return np.full(len(pts), 0.15)
    struct_ = flags & 3
    base = 0.04 if not struct_ else 0.05 + (5 - min(5, cls)) * 0.012 + (0.006 if flags & 8 else 0)
    lift = np.full(len(pts), base)
    for i, p in enumerate(pts):
        if world.is_photo(p[0], p[2]):
            lift[i] += 0.3
    return lift

# ---------------------------------------------------------------- segment grid (32 m, game pattern)
CELL = 32.0

class SegGrid:
    def __init__(self):
        self.ax = []; self.az = []; self.bx = []; self.bz = []
        self.ay = []; self.by = []; self.half = []; self.road = []
        self.bridge = []; self.tunnel = []
        self.grid = defaultdict(list)

    def add_road(self, ri, pts, surfy, half, flags):
        br = 1 if flags & 1 else 0; tu = 1 if flags & 2 else 0
        for i in range(len(pts) - 1):
            k = len(self.ax)
            ax, az = pts[i, 0], pts[i, 2]; bx, bz = pts[i + 1, 0], pts[i + 1, 2]
            self.ax.append(ax); self.az.append(az); self.bx.append(bx); self.bz.append(bz)
            self.ay.append(surfy[i]); self.by.append(surfy[i + 1])
            self.half.append(half if np.isscalar(half) else half[i])
            self.road.append(ri); self.bridge.append(br); self.tunnel.append(tu)
            mnx = min(ax, bx) - CELL; mnz = min(az, bz) - CELL
            mxx = max(ax, bx) + CELL; mxz = max(az, bz) + CELL
            for gx in range(int(mnx // CELL), int(mxx // CELL) + 1):
                for gz in range(int(mnz // CELL), int(mxz // CELL) + 1):
                    self.grid[(gx, gz)].append(k)

    def finish(self):
        for a in ('ax', 'az', 'bx', 'bz', 'ay', 'by', 'half', 'road', 'bridge', 'tunnel'):
            setattr(self, a, np.array(getattr(self, a), float))
        self.road = self.road.astype(int)

    def near(self, x, z, reach):
        out = []
        for gx in range(int((x - reach) // CELL), int((x + reach) // CELL) + 1):
            for gz in range(int((z - reach) // CELL), int((z + reach) // CELL) + 1):
                out.extend(self.grid.get((gx, gz), ()))
        return np.array(sorted(set(out)), int) if out else np.empty(0, int)

    def proj(self, idx, x, z):
        """t (clamped 0..1), distance, surface y at t for the given segment indices"""
        ax = self.ax[idx]; az = self.az[idx]; abx = self.bx[idx] - ax; abz = self.bz[idx] - az
        ll = abx * abx + abz * abz
        t = np.clip(((x - ax) * abx + (z - az) * abz) / np.maximum(ll, 1e-6), 0, 1)
        dx = ax + abx * t - x; dz = az + abz * t - z
        d = np.hypot(dx, dz)
        y = self.ay[idx] + (self.by[idx] - self.ay[idx]) * t
        return t, d, y

# ---------------------------------------------------------------- building grid
class BldGrid:
    def __init__(self, polys):
        self.polys = polys
        self.grid = defaultdict(list)
        for i, p in enumerate(polys):
            mn = p.min(0) - 1; mx = p.max(0) + 1
            for gx in range(int(mn[0] // CELL), int(mx[0] // CELL) + 1):
                for gz in range(int(mn[1] // CELL), int(mx[1] // CELL) + 1):
                    self.grid[(gx, gz)].append(i)

    def near(self, x, z, r):
        """a footprint within r of (x,z): inside, or edge within r"""
        for i in set(self.grid.get((int(x // CELL), int(z // CELL)), ())):
            poly = self.polys[i]
            if _point_in_or_near(poly, x, z, r):
                return True
        return False

def _point_in_or_near(poly, x, z, r):
    inside = False; n = len(poly)
    j = n - 1
    for i in range(n):
        xi, zi = poly[i]; xj, zj = poly[j]
        if (zi > z) != (zj > z) and x < (xj - xi) * (z - zi) / (zj - zi + 1e-12) + xi:
            inside = not inside
        # distance to edge
        ex, ez = xj - xi, zj - zi
        t = max(0.0, min(1.0, ((x - xi) * ex + (z - zi) * ez) / (ex * ex + ez * ez + 1e-12)))
        if (xi + ex * t - x) ** 2 + (zi + ez * t - z) ** 2 < r * r:
            return True
        j = i
    return inside

# ---------------------------------------------------------------- OSM
WAY_FILES = ['corridor_osm.json', 'sz_osm.json', 'sz_east_osm.json', 'hki_roads_osm.json']

def load_ways(osm_dir):
    ways = []
    for f in WAY_FILES:
        p = os.path.join(osm_dir, f)
        if not os.path.exists(p):
            continue
        for w in json.load(open(p))['elements']:
            g = w.get('geometry')
            if not g or len(g) < 2:
                continue
            lat = np.array([q['lat'] for q in g]); lon = np.array([q['lon'] for q in g])
            x, z = to_world(lat, lon)
            w['xz'] = np.column_stack([x, z])
            ways.append(w)
    return ways

# ---------------------------------------------------------------- road <-> way mapping (Decision 2)
def map_roads_to_ways(roads, ways, peak_idx):
    """a road's middle point within 0.1 m of exactly one way, both ends within 3.5 m"""
    wgrid = defaultdict(list)
    for wi, w in enumerate(ways):
        xz = w['xz']
        for i in range(len(xz) - 1):
            ax, az = xz[i]; bx, bz = xz[i + 1]
            mnx, mxx = min(ax, bx), max(ax, bx); mnz, mxz = min(az, bz), max(az, bz)
            for gx in range(int((mnx) // CELL), int((mxx) // CELL) + 1):
                for gz in range(int((mnz) // CELL), int((mxz) // CELL) + 1):
                    wgrid[(gx, gz)].append((wi, i))

    def dist_to_way(wi, x, z):
        xz = ways[wi]['xz']; best = 1e18
        for i in range(len(xz) - 1):
            ax, az = xz[i]; abx = xz[i + 1, 0] - ax; abz = xz[i + 1, 1] - az
            ll = abx * abx + abz * abz
            t = max(0.0, min(1.0, ((x - ax) * abx + (z - az) * abz) / (ll + 1e-9)))
            d = (ax + abx * t - x) ** 2 + (az + abz * t - z) ** 2
            if d < best:
                best = d
        return math.sqrt(best)

    mp = [None] * len(roads)
    for ri, r in enumerate(roads):
        if ri == peak_idx:
            continue
        pts = r['pts']; mid = pts[len(pts) // 2]
        mx, mz = mid[0], mid[2]
        cands = set()
        for (wi, i) in wgrid.get((int(mx // CELL), int(mz // CELL)), ()):
            cands.add(wi)
        best = None
        a = pts[0]; b = pts[-1]
        for wi in cands:
            dm = dist_to_way(wi, mx, mz)
            if dm > 0.1:
                continue
            wxz = ways[wi]['xz']
            ea = min(np.hypot(wxz[0, 0] - a[0], wxz[0, 1] - a[2]), np.hypot(wxz[-1, 0] - a[0], wxz[-1, 1] - a[2]))
            eb = min(np.hypot(wxz[0, 0] - b[0], wxz[0, 1] - b[2]), np.hypot(wxz[-1, 0] - b[0], wxz[-1, 1] - b[2]))
            if max(ea, eb) > 3.5:
                continue
            score = dm + 0.01 * max(ea, eb)
            if best is None or score < best[0]:
                best = (score, wi)
        if best:
            mp[ri] = best[1]
    return mp

# ---------------------------------------------------------------- text / provenance
try:
    from pypinyin import lazy_pinyin
except Exception:
    lazy_pinyin = None
try:
    from opencc import OpenCC
    _s2hk = OpenCC('s2hk')
except Exception:
    _s2hk = None

import re
_CJK = re.compile(r'[\u3000-\u9fff\uf900-\ufaff\uff00-\uffef]')

def has_cjk(s): return bool(_CJK.search(s or ''))

def split_cjk_latin(s):
    """'中區 Central' -> ('中區', 'Central'); keeps bracketed qualifiers with their script run"""
    s = (s or '').strip()
    if not s:
        return '', ''
    zh = ''.join(ch for ch in s if has_cjk(ch) or ch in '（）()／/ ·、').strip()
    en = s
    for ch in list(zh):
        pass
    # English = the run with no CJK letters
    en = re.sub(r'[\u3000-\u9fff\uf900-\ufaff]', '', s)
    # strip stray CJK brackets left in en
    en = en.replace('（', '(').replace('）', ')').strip(' /·、')
    zh = zh.replace('(', '（').replace(')', '）') if False else zh
    return zh.strip(), en.strip()

def to_pinyin(zh):
    if not lazy_pinyin or not zh:
        return ''
    syl = lazy_pinyin(zh)
    return ' '.join(w[:1].upper() + w[1:] for w in syl if w).strip()

def s2hk(zh):
    return _s2hk.convert(zh) if (_s2hk and zh) else zh

class Terms:
    def __init__(self, path):
        d = json.load(open(path)) if os.path.exists(path) else {}
        self.qual = {e['en']: e['zh'] for e in d.get('qualifiers', [])}
        self.conn = {e['en']: e['zh'] for e in d.get('connectors', [])}
        self.terms = {e['en'].lower(): e['zh'] for e in d.get('terms', [])}
        self.fix_en = {e['en']: e['fixed'] for e in d.get('fix_en', [])}

    def fix(self, en):
        return self.fix_en.get(en, en)

    def lookup(self, en):
        """Hong Kong Chinese for an English destination via the term list (exact, then with the
        trailing qualifier stripped, then word by word with connectors)"""
        if not en:
            return ''
        s = en.strip()
        if s.lower() in self.terms:
            return self.terms[s.lower()]
        m = re.match(r'^(.*?)(\s*\([NSEW]\)|\s*\((?:North|South|East|West)\))$', s)
        if m:
            base = self.terms.get(m.group(1).strip().lower())
            q = self.qual.get(m.group(2).strip())
            if base and q:
                return base + q
        # "Container Terminal(s) N" -> "N號貨櫃碼頭"
        m = re.match(r'^Container Terminals?\s+(\d+)$', s)
        if m:
            return m.group(1) + '號貨櫃碼頭'
        return ''

class Lexicon:
    """osm_other: English<->Chinese pairs from ways with both, place nodes and junction refs"""
    def __init__(self):
        self.en2zh = {}
        self.zh2en = {}

    def add(self, en, zh):
        en = (en or '').strip(); zh = (zh or '').strip()
        if en and zh:
            self.en2zh.setdefault(en, zh)
            self.en2zh.setdefault(en.lower(), zh)
            self.zh2en.setdefault(zh, en)

    def zh_for(self, en):
        if not en:
            return ''
        return self.en2zh.get(en) or self.en2zh.get(en.strip().lower(), '')

    def en_for(self, zh):
        return self.zh2en.get((zh or '').strip(), '')

def build_lexicon(ways, nodes):
    lex = Lexicon()
    for w in ways:
        t = w['tags']
        zh = t.get('name:zh') or t.get('name:zh-Hant') or ''
        en = t.get('name:en') or ''
        if t.get('name') and not (zh and en):
            z2, e2 = split_cjk_latin(t['name'])
            zh = zh or z2; en = en or e2
        lex.add(en, zh)
    for nd in nodes:
        t = nd['tags']
        zh = t.get('name:zh') or t.get('name:zh-Hant') or ''
        en = t.get('name:en') or ''
        if t.get('name') and not (zh and en):
            z2, e2 = split_cjk_latin(t['name'])
            zh = zh or z2; en = en or e2
        lex.add(en, zh)
        if t.get('junction:name:en') and t.get('junction:name:zh'):
            lex.add(t['junction:name:en'], t['junction:name:zh'])
    return lex

# ---------------------------------------------------------------- shared text fill
def _fill_connected(en, lex, terms):
    """'Lok Ma Chau & Sheung Shui' -> '落馬洲及上水': split on the connector, translate each part
    (osm_other then the term list), join with 及 only when every part resolves"""
    m = re.split(r'\s+(?:&|and)\s+', en)
    if len(m) < 2:
        return ''
    parts = []
    for p in m:
        z = lex.zh_for(p.strip()) or terms.lookup(p.strip())
        if not z:
            return ''
        parts.append(z)
    return '及'.join(parts)

def fill_line(zh, en, region, lex, terms, counts):
    """return (zh, en, source) with the missing side filled; counts updated by source"""
    src = 'osm'
    if region == 'hk':
        en = terms.fix(en)
        if not zh and en:
            z = lex.zh_for(en)
            if z:
                zh = z; src = 'osm_other'
            else:
                z = terms.lookup(en)
                if z:
                    zh = z; src = 'manual'
                else:
                    z = _fill_connected(en, lex, terms)      # "A & B" -> "甲及乙"
                    if z:
                        zh = z; src = 'manual'
        if zh and has_cjk(zh):
            conv = s2hk(zh)
            if conv != zh:
                zh = conv
                counts['converted'] += 1
        if not zh:
            counts['untranslated'] += 1
            src = 'untranslated'
    else:
        if not en and zh:
            e = lex.en_for(zh)
            if e:
                en = e; src = 'osm_other'
            else:
                e = to_pinyin(zh)
                if e:
                    en = e; src = 'pinyin'
    counts[src] += 1
    return zh, en, src

# ---------------------------------------------------------------- destinations from a way's tags
def destinations(tags):
    """list of (zh, en) destination lines from a way's own tags (osm)"""
    def splitlist(v): return [x.strip() for x in v.split(';')] if v else []
    zh_l = tags.get('destination:lang:zh') or tags.get('destination:zh')
    en_l = tags.get('destination:lang:en') or tags.get('destination:en')
    if zh_l or en_l:
        zs = splitlist(zh_l); es = splitlist(en_l)
        m = max(len(zs), len(es))
        out = []
        for i in range(m):
            out.append((zs[i] if i < len(zs) else '', es[i] if i < len(es) else ''))
        return out
    dv = tags.get('destination')
    if not dv:
        return []
    out = []
    for item in splitlist(dv):
        z, e = split_cjk_latin(item)
        out.append((z, e))
    return out

# ---------------------------------------------------------------- the bake
def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--corridor', required=True)
    ap.add_argument('--osm', required=True)
    ap.add_argument('--nodes', required=True)
    ap.add_argument('--lan', required=True)
    ap.add_argument('--models', required=True)
    ap.add_argument('--fonts', required=True)
    ap.add_argument('out')
    args = ap.parse_args()
    os.makedirs(args.out, exist_ok=True)
    sf.FONTS = args.fonts
    sf.static_fonts(args.fonts)

    C = args.corridor
    magic, rds2, roads = read_roads(os.path.join(C, 'roads.bytes'))
    hg = read_heightgrid(os.path.join(C, 'heightgrid.bytes'))
    g20 = read_ground20(os.path.join(C, 'ground20.bytes'))
    wj = json.load(open(os.path.join(C, 'world.json')))
    world = World(hg, g20, wj.get('geoid', -3.0))
    peak_idx = next((i for i, r in enumerate(roads) if r['flags'] & 16), -1)

    bld_hk = read_buildings(os.path.join(C, 'buildings.bytes'))
    bld_sz = read_lan_buildings(args.lan, wj.get('shenzhen'))
    bldgrid = BldGrid(bld_hk + bld_sz)
    print(f'roads {len(roads)} ({magic}), buildings HK {len(bld_hk)} + Shenzhen {len(bld_sz)}, '
          f'grid {hg["rows"]}x{hg["cols"]} ground20 {"yes" if g20 else "no"}')

    models = {m['name']: dict(m, idx=i) for i, m in enumerate(json.load(open(args.models))['models'])}

    # per-road surface geometry
    seg = SegGrid()
    for ri, r in enumerate(roads):
        lift = road_lift(rds2, r, world)
        surfy = r['pts'][:, 1] + lift
        r['surfy'] = surfy
        d = np.r_[0.0, np.cumsum(np.hypot(np.diff(r['pts'][:, 0]), np.diff(r['pts'][:, 2])))]
        r['arc'] = d; r['len'] = d[-1]
        seg.add_road(ri, r['pts'], surfy, r.get('halfpt', r['half']), r['flags'])
    seg.finish()

    ways = load_ways(args.osm)
    nodes = json.load(open(args.nodes))['elements']
    print(f'OSM ways {len(ways)}, nodes {len(nodes)}')
    mp = map_roads_to_ways(roads, ways, peak_idx)
    way_of = mp
    tagged_roads = [ri for ri, r in enumerate(roads)
                    if way_of[ri] is not None and _has_sign_tags(ways[way_of[ri]]['tags'])]
    n_sign_roads = sum(1 for ri, r in enumerate(roads)
                       if ri != peak_idx and way_of[ri] is not None and _has_sign_tags(ways[way_of[ri]]['tags']))
    # mapping share of the roads that carry sign tags (via their way)
    want = [ri for ri in range(len(roads)) if ri != peak_idx]
    mapped = sum(1 for ri in want if way_of[ri] is not None)
    share = mapped / max(1, len(want))
    print(f'mapping: {mapped}/{len(want)} roads matched an OSM way ({share * 100:.1f} %)')

    lex = build_lexicon(ways, nodes)
    terms = Terms(os.path.join(HERE, 'sign_terms.json'))

    # junction nodes (exit numbers): project nodes to world
    jnodes = []
    for nd in nodes:
        if nd['tags'].get('highway') == 'motorway_junction':
            x, z = to_world(nd['lat'], nd['lon'])
            jnodes.append((float(x), float(z), nd['tags'].get('ref', '')))
    jnodes = np.array([(x, z) for x, z, _ in jnodes]) if jnodes else np.empty((0, 2))
    jrefs = [r for _, _, r in [(x, z, r) for (x, z, r) in [(j[0], j[1], rr) for j, rr in zip(jnodes, [n['tags'].get('ref', '') for n in nodes if n['tags'].get('highway') == 'motorway_junction'])]]] if len(jnodes) else []

    builder = SignBuilder(roads, way_of, ways, world, seg, bldgrid, models, lex, terms, jnodes, jrefs, peak_idx)
    builder.run()

    write_outputs(args.out, builder, share, mapped, len(want))

def _has_sign_tags(t):
    return ('destination' in t or any(k.startswith('destination') for k in t)
            or 'maxspeed' in t or 'name' in t)

# ---------------------------------------------------------------- vertex graph + sign generation
def round_key(x, z):
    return (round(x, 1), round(z, 1))

class SignBuilder:
    REGION_SZ, REGION_HK = 0, 1
    KIND_DIR, KIND_STREET, KIND_SPEED = 0, 1, 2
    DIR_STATIONS = [0, -10, -20, -30, -40, -50, -60, -70, -80, -90, -100, -110, -120]
    LATS = [0.0, 0.5, 1.0, 1.5]

    def __init__(self, roads, way_of, ways, world, seg, bldgrid, models, lex, terms, jnodes, jrefs, peak_idx):
        self.roads = roads; self.way_of = way_of; self.ways = ways
        self.world = world; self.seg = seg; self.bld = bldgrid; self.models = models
        self.lex = lex; self.terms = terms; self.jnodes = jnodes; self.jrefs = jrefs
        self.peak_idx = peak_idx
        self.signs = []            # dicts for signs.json + SGN1
        self.dropped = []
        self.text_counts = defaultdict(lambda: defaultdict(int))   # region -> source -> n
        self.drop_counts = defaultdict(int)
        self.build_graph()

    def tags(self, ri):
        wi = self.way_of[ri]
        return self.ways[wi]['tags'] if wi is not None else {}

    def build_graph(self):
        self.vmap = defaultdict(list)                 # key -> list of (road, vtx)
        for ri, r in enumerate(self.roads):
            if ri == self.peak_idx:
                continue
            pts = r['pts']
            for i in range(len(pts)):
                self.vmap[round_key(pts[i, 0], pts[i, 2])].append((ri, i))

    def oneway(self, ri):
        return bool(self.roads[ri]['flags'] & 4)

    def region_at(self, x, z):
        return self.REGION_SZ if in_shenzhen(x, z) else self.REGION_HK

    def seg_dir(self, ri, i, j):
        p = self.roads[ri]['pts']
        d = np.array([p[j, 0] - p[i, 0], p[j, 2] - p[i, 2]])
        n = np.linalg.norm(d)
        return d / n if n > 1e-6 else np.array([0.0, 1.0])

    # -------------------------------------------------- run all three kinds
    def run(self):
        self.gen_direction()
        self.gen_street()
        self.gen_speed()
        self.dedupe()
        print(f'candidates: {len(self.signs)} placed, {len(self.dropped)} dropped')

    # -------------------------------------------------- direction signs
    def gen_direction(self):
        seen = set()
        for key, members in self.vmap.items():
            roads_here = set(ri for ri, i in members)
            if len(roads_here) < 2:
                continue
            node = np.array([members[0][0] and 0, 0])  # placeholder
            nx, nz = key
            for ri, i in members:
                r = self.roads[ri]
                pts = r['pts']
                # approach must be able to travel into the node (forward reaches i from i-1)
                if i == 0:
                    continue                           # the node is the road's start: not an approach end here
                if not self.oneway(ri) or self.oneway(ri):
                    pass
                approach_dir = self.seg_dir(ri, i - 1, i)
                branches = self.outgoing(ri, i, key, approach_dir)
                if len(branches) < 2:
                    continue
                if not any(self._branch_has_destination(b) for b in branches):
                    continue
                skey = (ri, i)
                if skey in seen:
                    continue
                seen.add(skey)
                self.place_direction(ri, i, key, approach_dir, branches)

    def outgoing(self, ri, i, key, approach_dir):
        """branches leaving the node in travel direction, plus the approach's own continuation"""
        nx, nz = key
        branches = []
        # through continuation of the approach
        r = self.roads[ri]; pts = r['pts']
        if i < len(pts) - 1:
            branches.append(dict(road=ri, out=self.seg_dir(ri, i, i + 1), through=True, start_i=i))
        for (rj, j) in self.vmap[key]:
            if rj == ri:
                continue
            rr = self.roads[rj]; p = rr['pts']
            if self.oneway(rj):
                if j < len(p) - 1:
                    branches.append(dict(road=rj, out=self.seg_dir(rj, j, j + 1), through=False, start_i=j))
            else:
                if j < len(p) - 1:
                    branches.append(dict(road=rj, out=self.seg_dir(rj, j, j + 1), through=False, start_i=j))
                if j > 0:
                    branches.append(dict(road=rj, out=self.seg_dir(rj, j, j - 1), through=False, start_i=j))
        # keep forward-going branches only (dot with approach > -0.3: no U-turns)
        branches = [b for b in branches if float(np.dot(b['out'], approach_dir)) > -0.3]
        # unique by road, keep the most-forward
        best = {}
        for b in branches:
            d = float(np.dot(b['out'], approach_dir))
            if b['road'] not in best or d > best[b['road']][0]:
                best[b['road']] = (d, b)
        return [b for _, b in best.values()]

    def _branch_has_destination(self, b):
        t = self.tags(b['road'])
        if any(k.startswith('destination') and k != 'destination:country' and k != 'destination:motorway' for k in t):
            return True
        # single successor's destination
        succ = self.single_successor(b['road'])
        if succ is not None:
            t2 = self.tags(succ)
            return any(k.startswith('destination') and k not in ('destination:country', 'destination:motorway') for k in t2)
        return False

    def single_successor(self, ri):
        r = self.roads[ri]; pts = r['pts']
        key = round_key(pts[-1, 0], pts[-1, 2])
        outs = [rj for (rj, j) in self.vmap.get(key, ()) if rj != ri]
        return outs[0] if len(outs) == 1 else None

    def place_direction(self, ri, i, key, approach_dir, branches):
        r = self.roads[ri]; pts = r['pts']
        node_arc = r['arc'][i]
        cls = r['cls']
        is_motortrunk = cls <= 1
        setback = 250.0 if is_motortrunk else 80.0
        anchor_arc = max(0.0, node_arc - setback)
        # order branches by turn angle
        def ang(b):
            a = math.atan2(approach_dir[0], approach_dir[1])
            o = math.atan2(b['out'][0], b['out'][1])
            da = (o - a + math.pi) % (2 * math.pi) - math.pi
            return da
        branches = sorted(branches, key=ang)
        content = {'branches': []}
        used_names = []
        anchor_x, anchor_z = self.at_arc(ri, anchor_arc)[:2]
        region = self.region_at(anchor_x, anchor_z)
        reg = 'sz' if region == self.REGION_SZ else 'hk'
        tcounts = self.text_counts[reg]
        exitnum = self.exit_near(key)
        for b in branches:
            t = self.tags(b['road'])
            dests = destinations(t)
            if not dests:
                succ = self.single_successor(b['road'])
                if succ is not None:
                    dests = destinations(self.tags(succ))
            lines = []
            dropped_lines = 0
            if dests:
                for k, (zh, en) in enumerate(dests):
                    if k >= 3:
                        dropped_lines += 1
                        continue
                    zh2, en2, src = fill_line(zh, en, reg, self.lex, self.terms, tcounts)
                    lines.append((zh2, en2))
            elif b['through']:
                # through branch: ref + name
                nm = t.get('name:en') or t.get('name') or ''
                zh = t.get('name:zh') or ''
                if t.get('name') and not (zh and nm):
                    z2, e2 = split_cjk_latin(t['name']); zh = zh or z2; nm = nm or e2
                if zh or nm:
                    zh2, en2, src = fill_line(zh, nm, reg, self.lex, self.terms, tcounts)
                    lines.append((zh2, en2))
            if not lines and not b['through']:
                continue
            refs = []
            for rk in ('destination:ref',):
                if t.get(rk):
                    refs += [x.strip() for x in t[rk].split(';') if x.strip()]
            arrow = self.arrow_for(ang(b), b['through'])
            br = dict(lines=lines, refs=refs, arrow=arrow)
            if exitnum and not b['through']:
                br['exit'] = exitnum
                exitnum = None
            content['branches'].append(br)
        if not content['branches']:
            return
        content['distance'] = round(node_arc - anchor_arc)
        style = 'expressway' if (cls <= 1 or (r['flags'] & 32)) else 'urban'
        self.try_place_direction(ri, anchor_arc, node_arc, region, reg, style, content, branches)

    def arrow_for(self, da, through):
        deg = math.degrees(da)
        if abs(deg) <= 25 or through:
            return 'up'
        if deg < -60:
            return 'left'
        if deg > 60:
            return 'right'
        return 'up_left' if deg < 0 else 'up_right'

    def exit_near(self, key, r=30.0):
        if len(self.jnodes) == 0:
            return None
        nx, nz = key
        d = np.hypot(self.jnodes[:, 0] - nx, self.jnodes[:, 1] - nz)
        k = int(np.argmin(d))
        if d[k] <= r and self.jrefs[k]:
            return self.jrefs[k]
        return None

    def try_place_direction(self, ri, anchor_arc, node_arc, region, reg, style, content, branches):
        r = self.roads[ri]
        oneway = self.oneway(ri)
        clamp_over = (8.0, 4.0); clamp_side = (6.0, 3.5)
        last_reason = 'nofit'
        for ds in self.DIR_STATIONS:
            arc = anchor_arc + ds
            if arc < 0:
                continue
            ax, az, surfy, tdir = self.at_arc(ri, arc)
            if tdir is None:
                continue
            half = self.half_at(ri, arc)
            mounts = self.dir_mounts(oneway, r['cls'], half, style, content, clamp_over, clamp_side, reg)
            for mount in mounts:
                for lat in self.LATS:
                    cand = self.build_direction_candidate(ri, arc, ax, az, surfy, tdir, half, region, reg, style, content, mount, lat)
                    if cand is None:
                        continue
                    ok, reason = self.validate(cand, ri, arc)
                    if ok:
                        self.commit(cand, ri, arc, anchor_arc, node_arc, region, reg, self.KIND_DIR, style, content, mount['name'])
                        return
                    last_reason = reason
        self.drop(ri, self.KIND_DIR, reg, last_reason, content)

    def dir_mounts(self, oneway, cls, half, style, content, clamp_over, clamp_side, reg):
        """ordered mount options for a direction sign"""
        out = []
        # face size for overhead vs roadside (metres)
        w_o, h_o, _, _ = sf.layout_direction(reg, style, content, 64, clamp_over)
        w_s, h_s, _, _ = sf.layout_direction(reg, style, content, 64, clamp_side)
        if oneway and cls <= 1 and half >= 5.1:
            span = self.pick_gantry(2 * half + 3.6)
            if span:
                out.append(dict(kind='gantry', name=span, w=w_o, h=h_o))
        if oneway and cls <= 2 and half >= 3.4:
            reach = 6 if (1.8 + w_s) <= 6 else 9
            nm = f'cantilever_{reach}_' + ('L' if reg == 'sz' else 'R')
            if nm in self.models:
                out.append(dict(kind='cantilever', name=nm, reach=reach, w=w_s, h=h_s))
        out.append(dict(kind='roadside', name='post_114', w=w_s, h=h_s))
        return out

    def pick_gantry(self, need):
        best = None
        for nm, m in self.models.items():
            if m['mount'] == 'gantry' and m['span'] >= need:
                if best is None or m['span'] < best[0]:
                    best = (m['span'], nm)
        return best[1] if best else None

    def build_direction_candidate(self, ri, arc, ax, az, surfy, tdir, half, region, reg, style, content, mount, lat):
        right = np.array([tdir[1], -tdir[0]])         # right of travel (CorridorWorld)
        near = right if region == self.REGION_SZ else -right
        off = self.post_offset(ri, half, lat)
        structs = []; panels = []
        twoSided = 0
        normal_yaw = math.atan2(-tdir[0], -tdir[1])    # face oncoming traffic
        struct_yaw = math.atan2(tdir[0], tdir[1])      # model +z along travel
        if mount['kind'] == 'gantry':
            m = self.models[mount['name']]
            base = np.array([ax, az])                  # one structure at the centreline (model origin
            foot_y = surfy                             # at the reference surface; the two legs extend
            structs.append(dict(model=mount['name'], x=base[0], y=foot_y, z=base[1], yaw=struct_yaw,
                                legs=m['legs'], top=foot_y + m['height'], footy=foot_y - 3.0, ref=foot_y))
            pb = surfy + 5.5
            w, h = mount['w'], mount['h']
            cx = ax; cz = az; cy = pb + h / 2
            panels.append(dict(page=0, shape=0, twoSided=0, overhead=1, cx=cx, cy=cy, cz=cz,
                               yaw=normal_yaw, w=w, h=h, bottom=pb, along=tdir, lateral=right, span=m['span']))
        elif mount['kind'] == 'cantilever':
            m = self.models[mount['name']]
            pole = np.array([ax, az]) + near * off
            foot_y = surfy
            structs.append(dict(model=mount['name'], x=pole[0], y=foot_y, z=pole[1], yaw=struct_yaw,
                                legs=m['legs'], top=foot_y + m['height'], footy=foot_y, ref=foot_y))
            pb = surfy + 5.5
            w, h = mount['w'], mount['h']
            # panel hangs near the arm tip, over the carriageway
            tip = np.array([ax, az]) + near * off + (-near) * (abs(m['mountX']) * 0.5)
            cx, cz = tip
            panels.append(dict(page=0, shape=0, twoSided=0, overhead=1, cx=cx, cy=pb + h / 2, cz=cz,
                               yaw=normal_yaw, w=w, h=h, bottom=pb, along=tdir, lateral=right, span=0))
        else:  # roadside
            w, h = mount['w'], mount['h']
            nposts = 3 if w > 4.5 else 2
            pb = surfy + 2.0
            inner = np.array([ax, az]) + near * off
            # posts spread laterally under the board (inner edge on the post line)
            for pi in range(nposts):
                f = pi / (nposts - 1)
                ppos = inner + near * (f * min(w, 4.5))
                fy = self.world.ground(ppos[0], ppos[1])
                m = self.models['post_114']
                structs.append(dict(model='post_114', x=ppos[0], y=surfy, z=ppos[1], yaw=struct_yaw,
                                    legs=m['legs'], top=surfy + m['height'], footy=surfy, ref=surfy))
            cpt = inner + near * (w / 2)
            panels.append(dict(page=0, shape=0, twoSided=0, overhead=0, cx=cpt[0], cy=pb + h / 2, cz=cpt[1],
                               yaw=normal_yaw, w=w, h=h, bottom=pb, along=tdir, lateral=near, span=0))
        return dict(structs=structs, panels=panels, kind=self.KIND_DIR)

    def rotxz(self, v, yaw):
        c, s = math.cos(yaw), math.sin(yaw)
        # model +z along travel (yaw rotates local +z to world); local x = right
        return np.array([v[0] * c + v[1] * s, -v[0] * s + v[1] * c])

    def post_offset(self, ri, half, lat):
        r = self.roads[ri]
        if r['cls'] <= 1 or (r['flags'] & 32):
            base = 1.8
        elif r['sidewalk'] > 0:
            base = max(1.5, r['sidewalk'] - 0.4)
        else:
            base = 1.5
        return half + base + lat

    # -------------------------------------------------- street-name signs
    def gen_street(self):
        # group junction nodes by name count
        placed = set()
        for key, members in self.vmap.items():
            names = {}
            for ri, i in members:
                t = self.tags(ri)
                nm = t.get('name')
                if nm:
                    names.setdefault(nm, ri)
            if len(names) < 2:
                continue
            nx, nz = key
            region = self.region_at(nx, nz)
            reg = 'sz' if region == self.REGION_SZ else 'hk'
            # one plate per approach (non-link, class >= 2, not motorway/trunk)
            for ri, i in members:
                r = self.roads[ri]
                if (r['flags'] & 8) or r['cls'] < 2 or r['cls'] <= 1:
                    continue
                t = self.tags(ri)
                myname = t.get('name')
                if not myname:
                    continue
                if i == 0:
                    continue
                # the most important crossing road (lowest class, different name)
                cross = None
                for rj, nm in [(v, n) for n, v in names.items()]:
                    if nm == myname:
                        continue
                    if cross is None or self.roads[rj]['cls'] < self.roads[cross]['cls']:
                        cross = rj
                if cross is None:
                    continue
                skey = (ri, round(r['arc'][i]))
                if skey in placed:
                    continue
                placed.add(skey)
                self.place_street(ri, i, key, cross, region, reg)

    def place_street(self, ri, i, key, cross, region, reg):
        r = self.roads[ri]
        node_arc = r['arc'][i]
        tc = self.tags(cross)
        zh = tc.get('name:zh') or ''
        en = tc.get('name:en') or ''
        if tc.get('name') and not (zh and en):
            z2, e2 = split_cjk_latin(tc['name']); zh = zh or z2; en = en or e2
        tcounts = self.text_counts[reg]
        zh, en, src = fill_line(zh, en, reg, self.lex, self.terms, tcounts)
        if not zh and not en:
            return
        w, h, img = sf.layout_plate(reg, zh, en, 128)
        twoSided = 1 if reg == 'hk' else 0
        last_reason = 'nofit'
        for ds in (-20.0, -15.0, -25.0, -10.0, -30.0, -5.0, -35.0):
            arc = node_arc + ds
            if arc < 0 or node_arc - arc < 5 or node_arc - arc > 35:
                continue
            ax, az, surfy, tdir = self.at_arc(ri, arc)
            if tdir is None:
                continue
            half = self.half_at(ri, arc)
            for lat in self.LATS:
                cand = self.build_post_candidate(ri, arc, ax, az, surfy, tdir, half, region, w, h, 2.2, twoSided, 'post_76', page=1)
                ok, reason = self.validate(cand, ri, arc)
                if ok:
                    content = {'zh': zh, 'en': en, 'cross_way': self.way_of[cross]}
                    self.commit(cand, ri, arc, arc, node_arc, region, reg, self.KIND_STREET, 'street', content,
                                'post_76', img=img, src=src)
                    return
                last_reason = reason
        self.drop(ri, self.KIND_STREET, reg, last_reason, {'zh': zh, 'en': en})

    def build_post_candidate(self, ri, arc, ax, az, surfy, tdir, half, region, w, h, bottom_h, twoSided, model, page):
        right = np.array([tdir[1], -tdir[0]])
        near = right if region == self.REGION_SZ else -right
        off = self.post_offset(ri, half, 0.0)
        nposts = 2 if (w > 1.4 and model == 'post_76') else 1
        structs = []
        inner = np.array([ax, az]) + near * off
        m = self.models[model]
        for pi in range(nposts):
            f = 0 if nposts == 1 else pi / (nposts - 1)
            ppos = inner + near * (f * min(w, 1.4))
            structs.append(dict(model=model, x=ppos[0], y=surfy, z=ppos[1], yaw=math.atan2(tdir[0], tdir[1]),
                                legs=m['legs'], top=surfy + m['height'], footy=surfy, ref=surfy))
        pb = surfy + bottom_h
        normal_yaw = math.atan2(-tdir[0], -tdir[1])
        cpt = inner + near * (w / 2 if nposts == 1 else 0.0)
        shape = 0
        panels = [dict(page=page, shape=shape, twoSided=twoSided, overhead=0, cx=cpt[0], cy=pb + h / 2, cz=cpt[1],
                       yaw=normal_yaw, w=w, h=h, bottom=pb, along=tdir, lateral=near, span=0)]
        return dict(structs=structs, panels=panels, kind=self.KIND_STREET)

    # -------------------------------------------------- speed-limit signs
    def gen_speed(self):
        for ri, r in enumerate(self.roads):
            if ri == self.peak_idx:
                continue
            t = self.tags(ri)
            v = self.parse_speed(t.get('maxspeed'))
            if not v:
                continue
            nx, nz = r['pts'][0, 0], r['pts'][0, 2]
            region = self.region_at(nx, nz)
            reg = 'sz' if region == self.REGION_SZ else 'hk'
            if not self.valid_speed(v, region):
                self.drop_counts['speed_series'] += 1
                continue
            # upstream value: predecessor road's maxspeed
            up = self.upstream_speed(ri)
            if up == v:
                # repeater only on long runs
                if r['len'] < 1500:
                    continue
                stations = list(np.arange(1000, r['len'] - 100, 1000))
            else:
                stations = [30.0]
                if r['len'] > 1500:
                    stations += list(np.arange(1000, r['len'] - 100, 1000))
            for s0 in stations:
                if s0 >= r['len']:
                    continue
                self.place_speed(ri, s0, v, region, reg)

    def parse_speed(self, v):
        if not v:
            return None
        try:
            return int(str(v).split(';')[0].split()[0])
        except Exception:
            return None

    def valid_speed(self, v, region):
        if region == self.REGION_SZ:
            return 5 <= v <= 120 and v % 5 == 0
        return 10 <= v <= 110 and v % 10 == 0

    def upstream_speed(self, ri):
        r = self.roads[ri]
        key = round_key(r['pts'][0, 0], r['pts'][0, 2])
        for (rj, j) in self.vmap.get(key, ()):
            if rj == ri:
                continue
            p = self.roads[rj]['pts']
            if round_key(p[-1, 0], p[-1, 2]) == key:        # rj ends here (predecessor)
                return self.parse_speed(self.tags(rj).get('maxspeed'))
        return None

    def place_speed(self, ri, s0, v, region, reg):
        D = sf.disc_size(v)
        w, h, img = sf.layout_speed(reg, v, 256)
        last_reason = 'nofit'
        for ds in (0.0, 10.0, 20.0, 30.0, 40.0, 50.0, 60.0):
            arc = s0 + ds
            if arc >= self.roads[ri]['len']:
                break
            ax, az, surfy, tdir = self.at_arc(ri, arc)
            if tdir is None:
                continue
            half = self.half_at(ri, arc)
            for lat in self.LATS:
                cand = self.build_disc_candidate(ri, arc, ax, az, surfy, tdir, half, region, D)
                ok, reason = self.validate(cand, ri, arc)
                if ok:
                    self.commit(cand, ri, arc, s0, s0, region, reg, self.KIND_SPEED, 'speed', {'value': v},
                                'post_76', img=img, src='osm')
                    return
                last_reason = reason
        self.drop(ri, self.KIND_SPEED, reg, last_reason, {'value': v})

    def build_disc_candidate(self, ri, arc, ax, az, surfy, tdir, half, region, D):
        right = np.array([tdir[1], -tdir[0]])
        near = right if region == self.REGION_SZ else -right
        off = self.post_offset(ri, half, 0.0)
        m = self.models['post_76']
        ppos = np.array([ax, az]) + near * off
        structs = [dict(model='post_76', x=ppos[0], y=surfy, z=ppos[1], yaw=math.atan2(tdir[0], tdir[1]),
                        legs=m['legs'], top=surfy + m['height'], footy=surfy, ref=surfy)]
        pb = surfy + 2.0
        normal_yaw = math.atan2(-tdir[0], -tdir[1])
        cpt = ppos
        panels = [dict(page=1, shape=1, twoSided=0, overhead=0, cx=cpt[0], cy=pb + D / 2, cz=cpt[1],
                       yaw=normal_yaw, w=D, h=D, bottom=pb, along=tdir, lateral=near, span=0)]
        return dict(structs=structs, panels=panels, kind=self.KIND_SPEED)

    # -------------------------------------------------- geometry helpers
    def at_arc(self, ri, arc):
        r = self.roads[ri]; d = r['arc']; pts = r['pts']; surfy = r['surfy']
        if arc <= 0:
            arc = 0.0
        if arc >= r['len']:
            arc = r['len']
        k = int(np.searchsorted(d, arc) - 1)
        k = max(0, min(k, len(pts) - 2))
        seg_len = d[k + 1] - d[k]
        t = 0.0 if seg_len < 1e-6 else (arc - d[k]) / seg_len
        x = pts[k, 0] + (pts[k + 1, 0] - pts[k, 0]) * t
        z = pts[k, 2] + (pts[k + 1, 2] - pts[k, 2]) * t
        y = surfy[k] + (surfy[k + 1] - surfy[k]) * t
        tdir = self.seg_dir(ri, k, k + 1)
        return float(x), float(z), float(y), tdir

    def half_at(self, ri, arc):
        r = self.roads[ri]
        if 'halfpt' in r:
            k = int(np.searchsorted(r['arc'], arc) - 1)
            k = max(0, min(k, len(r['halfpt']) - 1))
            return float(r['halfpt'][k])
        return r['half']

    # -------------------------------------------------- validity rules
    def validate(self, cand, own_road, own_arc):
        own_ground = (self.roads[own_road]['flags'] & 3) == 0
        # bounds / water / photo on every structure foot
        for s in cand['structs']:
            x, z = s['x'], s['z']
            if not self.world.in_bounds(x, z):
                return False, 'bounds'
            if self.world.is_photo(x, z):
                return False, 'photo'
            if self.world.is_water(x, z):
                return False, 'water'
            # gantry leg ground clearance: each leg's ground no more than 3 m below the reference
            if self.models[s['model']]['mount'] == 'gantry':
                for (lx, lz, rr) in s['legs']:
                    wx, wz = self.leg_world(s, lx, lz)
                    if self.world.ground(wx, wz) < s['ref'] - 3.0:
                        return False, 'ground'
        # building: every leg/post and roadside panel sample
        for samp, ylo, yhi in self.samples(cand):
            if self.bld.near(samp[0], samp[1], 0.3):
                return False, 'building'
        # road / deck on legs
        for s in cand['structs']:
            legs = s['legs']
            for (lx, lz, rr) in legs:
                wx, wz = self.leg_world(s, lx, lz)
                foot = s['footy']; top = s['top']
                if self.hit_road(wx, wz, rr, foot - 0.5, top + 0.5, own_road):
                    return False, 'road'
                if own_ground and self.hit_deck(wx, wz, rr, foot, top):
                    return False, 'deck'
        # road on roadside panel samples; clearance on overhead panels
        for p in cand['panels']:
            if p['overhead']:
                if not self.clearance_ok(p, own_road):
                    return False, 'road'
            else:
                for q in self.panel_samples(p):
                    if self.hit_road(q[0], q[1], 0.0, p['bottom'] - 0.5, p['bottom'] + p['h'] + 0.5, own_road):
                        return False, 'road'
        return True, 'ok'

    def leg_world(self, s, lx, lz):
        v = self.rotxz(np.array([lx, lz]), s['yaw'])
        return s['x'] + v[0], s['z'] + v[1]

    def samples(self, cand):
        """(x,z), ylo, yhi for building checks: leg discs + roadside panel samples"""
        out = []
        for s in cand['structs']:
            for (lx, lz, rr) in s['legs']:
                wx, wz = self.leg_world(s, lx, lz)
                out.append(((wx, wz), s['footy'] - 0.5, s['top'] + 0.5))
        for p in cand['panels']:
            if not p['overhead']:
                for q in self.panel_samples(p):
                    out.append((q, p['bottom'] - 0.5, p['bottom'] + p['h'] + 0.5))
        return out

    def panel_samples(self, p):
        c = np.array([p['cx'], p['cz']]); lat = np.array(p['lateral'][:2] if len(p['lateral']) else [1, 0])
        lat = np.array([p['lateral'][0], p['lateral'][1]])
        half = p['w'] / 2
        return [c + lat * (half * f) for f in (-1.0, -0.5, 0.0, 0.5, 1.0)]

    def hit_road(self, x, z, rr, ylo, yhi, own_road):
        idx = self.seg.near(x, z, 6.0 + rr)
        if len(idx) == 0:
            return False
        t, d, y = self.seg.proj(idx, x, z)
        tun = self.seg.tunnel[idx] > 0
        reach = self.seg.half[idx] + 0.3 + rr
        hit = (~tun) & (d <= reach) & (y >= ylo) & (y <= yhi)
        return bool(hit.any())

    def hit_deck(self, x, z, rr, foot, top):
        idx = self.seg.near(x, z, 6.0 + rr)
        if len(idx) == 0:
            return False
        t, d, y = self.seg.proj(idx, x, z)
        br = self.seg.bridge[idx] > 0
        reach = self.seg.half[idx] + 0.8 + rr
        hit = br & (d <= reach) & (y >= foot - 1.0) & (y <= top + 0.5)
        return bool(hit.any())

    def clearance_ok(self, p, own_road):
        bottom = p['bottom']; top = p['bottom'] + p['h']
        span = p.get('span', 0.0)
        for q in self.panel_samples(p):
            idx = self.seg.near(q[0], q[1], 6.0)
            if len(idx) == 0:
                continue
            t, d, y = self.seg.proj(idx, q[0], q[1])
            under = (self.seg.tunnel[idx] == 0) & (d <= self.seg.half[idx])
            for k in np.nonzero(under)[0]:
                yy = y[k]
                spanned = span > 0 and (d[k] <= span / 2)
                if spanned:
                    if yy > bottom - 5.0:
                        return False
                else:
                    if (bottom - 5.0) <= yy <= (top + 0.5):
                        return False
        return True

    # -------------------------------------------------- commit / drop / dedupe
    def commit(self, cand, ri, arc, anchor_arc, node_arc, region, reg, kind, style, content, mount, img=None, src=None):
        ax, az, surfy, tdir = self.at_arc(ri, arc)
        travel_yaw = math.atan2(tdir[0], tdir[1])
        sign = dict(id=len(self.signs), kind=kind, region=region, mount=mount, style=style,
                    road=ri, way=self.way_of[ri], arc=round(arc, 2), anchor=[round(ax, 3), round(surfy, 3), round(az, 3)],
                    travelYaw=round(travel_yaw, 5), station_shift=round(arc - anchor_arc, 2),
                    structs=cand['structs'], panels=cand['panels'], content=content, src=src)
        if kind == self.KIND_DIR and content.get('distance'):
            self.text_counts[reg]['computed'] += 1      # the advance distance figure
        self.signs.append(sign)

    def drop(self, ri, kind, reg, reason, content):
        self.drop_counts[reason] += 1
        self.dropped.append(dict(road=ri, kind=kind, region=reg, reason=reason, content=content))

    def dedupe(self):
        """the same kind and the same face within 40 m keeps the first. Position (not arc) based,
        so the overlapping corridor_osm / sz_osm ways do not stack two identical signs."""
        kept = []
        seen = defaultdict(list)                       # (kind, face) -> list of (x, z) kept
        for s in self.signs:
            face = self.face_key(s)
            key = (s['kind'], face)
            x, z = s['anchor'][0], s['anchor'][2]
            dup = any((x - kx) ** 2 + (z - kz) ** 2 < 40 * 40 for (kx, kz) in seen[key])
            if dup:
                continue
            seen[key].append((x, z))
            kept.append(s)
        for i, s in enumerate(kept):
            s['id'] = i
        self.signs = kept

    def face_key(self, s):
        c = s['content']
        if s['kind'] == self.KIND_SPEED:
            return ('speed', c.get('value'))
        if s['kind'] == self.KIND_STREET:
            return ('street', c.get('zh'), c.get('en'))
        return ('dir', json.dumps([b.get('lines') for b in c.get('branches', [])], ensure_ascii=False, sort_keys=True))

# ---------------------------------------------------------------- face rendering + atlases
def render_faces(builder):
    """render each sign's panel face; identical faces are packed once and shared. Page 0 holds
    direction faces (64 px/m), page 1 the street plates (128) and speed discs (256). A page that
    overflows lowers its density in 10 % steps."""
    import hashlib
    uniq = {0: {}, 1: {}}                    # page -> hash -> image
    sign_face = {}                           # sign id -> (page, hash)
    for s in builder.signs:
        reg = 'sz' if s['region'] == 0 else 'hk'
        if s['kind'] == SignBuilder.KIND_DIR:
            _, _, img, _ = sf.layout_direction(reg, s['style'], s['content'], 64,
                                               (8.0, 4.0) if s['mount'].startswith('gantry') else (6.0, 3.5))
            page = 0
        elif s['kind'] == SignBuilder.KIND_STREET:
            c = s['content']
            _, _, img = sf.layout_plate(reg, c.get('zh', ''), c.get('en', ''), 128)
            page = 1
        else:
            c = s['content']
            _, _, img = sf.layout_speed(reg, c['value'], 256)
            page = 1
        h = hashlib.md5(img.tobytes() + bytes(str(img.size), 'ascii')).hexdigest()
        uniq[page].setdefault(h, img)
        sign_face[s['id']] = (page, h)
    pages = {}; uvs = {}
    for page in (0, 1):
        imgs = uniq[page]
        density = 1.0
        while True:
            scaled = {k: (im if density == 1.0 else im.resize((max(1, int(im.width * density)), max(1, int(im.height * density))), Image.LANCZOS)) for k, im in imgs.items()}
            pos = sf.pack([(k, scaled[k].width, scaled[k].height) for k in scaled])
            if pos is not None:
                page_img, uv = sf.compose(scaled, pos)
                pages[page] = (page_img, density)
                uvs[page] = uv
                break
            density *= 0.9
            print(f'atlas page {page}: {len(imgs)} unique faces overflow, density -> {density:.2f}')
    for s in builder.signs:
        page, h = sign_face[s['id']]
        uv = uvs[page][h]
        for p in s['panels']:
            p['page'] = page
            p['u0'], p['v0'], p['u1'], p['v1'] = [round(float(x), 6) for x in uv]
    print(f'atlas: page 0 {len(uniq[0])} unique faces, page 1 {len(uniq[1])} unique faces')
    return pages, {p: d for p, (im, d) in pages.items()}

def _dir_content(s):
    return s['content']

# ---------------------------------------------------------------- outputs
def write_outputs(out, builder, share, mapped, want):
    pages, dens = render_faces(builder)
    for page, (im, d) in pages.items():
        im.save(os.path.join(out, f'sign_atlas_{page}.png'))
    write_sgn1(os.path.join(out, 'signs.bytes'), builder, pages)
    write_signs_json(os.path.join(out, 'signs.json'), builder)
    report = build_report(builder, share, mapped, want, dens)
    json.dump(report, open(os.path.join(out, 'signs_report.json'), 'w'), ensure_ascii=False, indent=1)
    print_summary(builder, report)

MODEL_INDEX = None

def write_sgn1(path, builder, pages):
    models = builder.models
    npages = len(pages)
    page_paths = [f'PeakRoad/signs/sign_atlas_{p}' for p in sorted(pages)]
    buf = bytearray()
    buf += struct.pack('<4sIHH', b'SGN1', len(builder.signs), npages, 0)
    for pp in page_paths:
        enc = pp.encode()
        buf += struct.pack('<B', len(enc)) + enc
    for s in builder.signs:
        buf += struct.pack('<BBBB', s['kind'], s['region'], len(s['structs']), len(s['panels']))
        buf += struct.pack('<I', s['id'])
        ax, ay, az = s['anchor']
        buf += struct.pack('<4f', ax, ay, az, s['travelYaw'])
        for st in s['structs']:
            buf += struct.pack('<BBH', models[st['model']]['idx'], 0, 0)
            buf += struct.pack('<4f', float(st['x']), float(st['y']), float(st['z']), float(st['yaw']))
        for p in s['panels']:
            page_i = sorted(pages).index(p['page'])
            buf += struct.pack('<BBBB', page_i, p['shape'], p['twoSided'], p['overhead'])
            buf += struct.pack('<4f', float(p['cx']), float(p['cy']), float(p['cz']), float(p['yaw']))
            buf += struct.pack('<2f', float(p['w']), float(p['h']))
            buf += struct.pack('<4f', p['u0'], p['v0'], p['u1'], p['v1'])
    open(path, 'wb').write(buf)

def write_signs_json(path, builder):
    out = []
    for s in builder.signs:
        c = s['content']
        texts = []
        if s['kind'] == SignBuilder.KIND_DIR:
            for b in c.get('branches', []):
                for (zh, en) in b.get('lines', []):
                    texts.append(dict(zh=zh, en=en))
        elif s['kind'] == SignBuilder.KIND_STREET:
            texts.append(dict(zh=c.get('zh'), en=c.get('en')))
        rec = dict(id=s['id'], kind=['direction', 'street', 'speed'][s['kind']],
                   region=['Shenzhen', 'Hong Kong'][s['region']], mount=s['mount'], style=s['style'],
                   road=s['road'], way_id=(builder.ways[s['way']]['id'] if s['way'] is not None else None),
                   anchor=s['anchor'], travelYaw=s['travelYaw'], station_shift=s['station_shift'],
                   src=s.get('src'), texts=texts,
                   value=c.get('value'), refs=sum([b.get('refs', []) for b in c.get('branches', [])], []),
                   exit=next((b.get('exit') for b in c.get('branches', []) if b.get('exit')), None),
                   panels=[{k: (round(float(v), 4) if isinstance(v, (int, float)) and k in
                               ('cx', 'cy', 'cz', 'yaw', 'w', 'h', 'u0', 'v0', 'u1', 'v1') else v)
                            for k, v in p.items() if k in ('page', 'shape', 'twoSided', 'overhead', 'cx', 'cy', 'cz', 'yaw', 'w', 'h', 'u0', 'v0', 'u1', 'v1')}
                           for p in s['panels']])
        out.append(rec)
    dropped = [dict(road=d['road'], kind=['direction', 'street', 'speed'][d['kind']], region=d['region'], reason=d['reason'])
               for d in builder.dropped]
    json.dump(dict(signs=out, dropped=dropped), open(path, 'w'), ensure_ascii=False, indent=1)

def build_report(builder, share, mapped, want, dens):
    by = defaultdict(int)
    for s in builder.signs:
        reg = ['Shenzhen', 'Hong Kong'][s['region']]
        kind = ['direction', 'street', 'speed'][s['kind']]
        by[f'{kind}|{reg}|{s["mount"]}'] += 1
    kindreg = defaultdict(int)
    for s in builder.signs:
        kindreg[f'{["direction","street","speed"][s["kind"]]}|{["Shenzhen","Hong Kong"][s["region"]]}'] += 1
    shares = {}
    for reg in ('sz', 'hk'):
        c = builder.text_counts[reg]
        osm = c['osm'] + c['osm_other']
        filled = c['pinyin'] + c['manual']
        total = osm + filled + c['untranslated']
        shares[reg] = dict(osm=osm, filled=filled, untranslated=c['untranslated'],
                           converted=c['converted'], total=total,
                           osm_pct=round(100 * osm / max(1, total), 1),
                           filled_pct=round(100 * filled / max(1, total), 1))
    return dict(signs=len(builder.signs), dropped=len(builder.dropped),
                counts=dict(sorted(by.items())), kind_region=dict(sorted(kindreg.items())),
                drops=dict(sorted(builder.drop_counts.items())),
                text_shares=shares, atlas_density=dens,
                mapping=dict(mapped=mapped, roads=want, share=round(100 * share, 2)),
                runtime_s=round(time.time() - T0, 1))

def print_summary(builder, rep):
    print('=' * 60)
    print(f'signs {rep["signs"]}  dropped {rep["dropped"]}  runtime {rep["runtime_s"]}s')
    print('counts by kind x region:', dict(rep['kind_region']))
    print('by kind x region x mount:')
    for k, v in rep['counts'].items():
        print('  ', k, v)
    print('drops by reason:', dict(rep['drops']))
    print('text shares:', json.dumps(rep['text_shares'], ensure_ascii=False))
    print('atlas density:', rep['atlas_density'])
    print(f'mapping share: {rep["mapping"]["share"]} % ({rep["mapping"]["mapped"]}/{rep["mapping"]["roads"]})')

if __name__ == '__main__':
    main()

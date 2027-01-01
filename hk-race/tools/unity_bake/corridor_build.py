"""Build the merged Shenzhen -> Hong Kong (The Peak) driving world, roads first.

Run in the folder holding the downloaded inputs (see README.md, "Corridor world"):
  route.json                    OSRM driving route Shenzhen Bay -> The Peak (with steps)
  corridor_osm.json             OSM highways within 150 m of the route (Overpass, out geom)
  sz_osm.json                   OSM highways over lan's Shenzhen Bay city area
  sz_east_osm.json              OSM highways over Futian (22.495-22.575 N, 113.96-114.035 E)
  sz_shekou_osm.json            OSM highways over Shekou / Sea World (south of lan's old bbox)
  kl_roads_osm.json             OSM highways over Kowloon Peninsula (22.285-22.365N, 114.135-114.265E);
                                new files read LAST so existing road indices (signs.bytes) do not move
  kl_buildings_osm.json         OSM buildings over the same Kowloon bbox; appended after the
                                existing building files so photo_buildings indices do not move
  tm_roads_osm.json             OSM highways over Tuen Mun / Tsuen Wan coast (22.32-22.45N,
                                113.92-114.145E); read after Kowloon (road indices)
  tm_buildings_osm.json         OSM buildings over the same Tuen Mun bbox; appended after
                                Kowloon so existing building indices do not move
  dem_N22_00_E113_00.tif, dem_N22_00_E114_00.tif   Copernicus GLO-30 DEM tiles
  hk_dtm/Digital Terrain Model.tif                 LandsD 5 m DTM (CSDI), metres above HKPD
  hk_track.json                 our Peak Road track (hk-race/track.json, Hong Kong frame)
  PHOTO_TILES (env)             Assets/PeakRoad/Resources/PeakRoad (baked LandsD photomesh)
    python corridor_build.py OUT

World frame: ENU metres from ORIGIN on the WGS84 ellipsoid; Unity x = east, y = up, z = north
(y includes the drop of the earth's curvature, ~29 m at The Peak).
Outputs (OUT):
  roads.bytes        every road as a 3D polyline every <= 10 m (bridges lifted, sub-sea tunnels
                     lowered), with width, lanes, flags; our Peak Road last (RDS2: the heights
                     include the surface lift); then an HWD1 trailer with the half width per
                     point (tapered where ways join end to end)
  route_track.json   the route every 2 m with road heights (PeakTrack format) + road names
  terrain_XX.bytes   60 m terrain chunks (TER1), lowered under roads so no road is buried
  heightgrid.bytes   the same 60 m grid for the game (off-road driving, camera, water)
  world.json         frames of the existing maps inside this world (Peak Road, lan's city)
Heights: Hong Kong from the LandsD DTM (ellipsoidal = DTM - 4.1 m, calibrated on the Peak Road
photomesh); elsewhere Copernicus with buildings opened away (ellipsoidal = H + GEOID_N).
"""
import json, math, struct, sys, os, gzip
from collections import defaultdict
import numpy as np
import tifffile
from pyproj import Transformer
from scipy import ndimage, sparse
from scipy.sparse.linalg import spsolve
from scipy.sparse.csgraph import dijkstra
from scipy.spatial import cKDTree

OUT = sys.argv[1] if len(sys.argv) > 1 else 'out'
PHOTO = os.environ.get('PHOTO_TILES', '')
os.makedirs(OUT, exist_ok=True)
ORIGIN = (22.40, 114.04)
GEOID_N = -3.0          # EGM2008 undulation here is -2.3 .. -3.6 m: ellipsoidal h = H + N
DENSIFY = 10.0          # max road point spacing (m), so roads follow the ground between OSM nodes
A, F = 6378137.0, 1 / 298.257223563
E2 = F * (2 - F)

def ecef(lat, lon, h):
    la, lo = np.radians(lat), np.radians(lon)
    n = A / np.sqrt(1 - E2 * np.sin(la) ** 2)
    return np.stack([(n + h) * np.cos(la) * np.cos(lo), (n + h) * np.cos(la) * np.sin(lo), (n * (1 - E2) + h) * np.sin(la)], -1)

def enu_rot(lat, lon):
    la, lo = math.radians(lat), math.radians(lon)
    return np.array([[-math.sin(lo), math.cos(lo), 0],
                     [-math.sin(la) * math.cos(lo), -math.sin(la) * math.sin(lo), math.cos(la)],
                     [math.cos(la) * math.cos(lo), math.cos(la) * math.sin(lo), math.sin(la)]])

O = ecef(ORIGIN[0], ORIGIN[1], 0.0); R = enu_rot(*ORIGIN)
def to_world(lat, lon, h):          # -> (e, n, u)
    return (ecef(np.asarray(lat, float), np.asarray(lon, float), np.asarray(h, float)) - O) @ R.T
to_geo = Transformer.from_crs('EPSG:4978', 'EPSG:4979', always_xy=True)
def world_to_ll(e, n):
    """lat/lon of the ellipsoid point under world (e, n)"""
    e = np.asarray(e, float); n = np.asarray(n, float)
    u = -(e * e + n * n) / (2 * 6371000.0)
    X = np.stack([e, n, u], -1) @ R + O
    lon, lat, _ = to_geo.transform(X[..., 0], X[..., 1], X[..., 2])
    return lat, lon

# ---------------------------------------------------------------- DEM
def opening_land(T, k):
    """Grey opening over k x k pixels (removes buildings and tree stands narrower than that from
    the surface model) restricted to land: coastlines, piers and narrow reclaimed strips are not
    eroded into the sea (a plain opening turned Shenzhen Bay Park into water)."""
    sea = T <= 0.3
    BIG = 1e4
    Er = ndimage.grey_erosion(np.where(sea, BIG, T), size=(k, k))
    D = ndimage.grey_dilation(np.where(sea, -BIG, Er), size=(k, k))
    return np.where(sea, 0, D).astype(np.float32)
tiles = {lon0: opening_land(tifffile.imread(f'dem_N22_00_E{lon0}_00.tif').astype(np.float32), 5) for lon0 in (113, 114)}
def dem(lat, lon):
    """Copernicus GLO-30 (rows from the north), metres above EGM2008"""
    lat = np.asarray(lat, float); lon = np.asarray(lon, float)
    out = np.zeros(lat.shape, np.float32)
    for lon0, T in tiles.items():
        m = (lon >= lon0) & (lon < lon0 + 1)
        if not m.any(): continue
        r = (23 - lat[m]) * 3600 - 0.5; c = (lon[m] - lon0) * 3600 - 0.5
        r0 = np.clip(np.floor(r).astype(int), 0, 3598); c0 = np.clip(np.floor(c).astype(int), 0, 3598)
        fr = np.clip(r - r0, 0, 1); fc = np.clip(c - c0, 0, 1)
        out[m] = (T[r0, c0] * (1 - fr) * (1 - fc) + T[r0, c0 + 1] * (1 - fr) * fc + T[r0 + 1, c0] * fr * (1 - fc) + T[r0 + 1, c0 + 1] * fr * fc)
    return out
# Hong Kong: LandsD 5 m bare-earth DTM (HK1980 grid, metres above HKPD). It holds 0 over the sea
# AND over Shenzhen (outside Hong Kong), so it is only used where all four samples are > 0.5 m.
# Calibrated against the Peak Road photomesh profile: ellipsoidal height = DTM - 4.1 m.
HKDTM = tifffile.imread('hk_dtm/Digital Terrain Model.tif')
HK_OFF = -4.1
to_hk80 = Transformer.from_crs('EPSG:4326', 'EPSG:2326', always_xy=True)
def hk_dtm(lat, lon):
    E, Nn = to_hk80.transform(np.asarray(lon, float), np.asarray(lat, float))
    c = (np.asarray(E) - 800000) / 5 - 0.5; r = (848000 - np.asarray(Nn)) / 5 - 0.5
    ok = (c >= 0) & (c < HKDTM.shape[1] - 1) & (r >= 0) & (r < HKDTM.shape[0] - 1)
    out = np.full(np.shape(lat), np.nan)
    c0 = np.floor(c[ok]).astype(int); r0 = np.floor(r[ok]).astype(int); fc = c[ok] - c0; fr = r[ok] - r0
    q = [HKDTM[r0, c0], HKDTM[r0, c0 + 1], HKDTM[r0 + 1, c0], HKDTM[r0 + 1, c0 + 1]]
    v = q[0] * (1 - fr) * (1 - fc) + q[1] * (1 - fr) * fc + q[2] * fr * (1 - fc) + q[3] * fr * fc
    out[ok] = np.where(np.min(q, axis=0) <= 0.5, np.nan, v)
    return out
def ground_h(lat, lon):
    """ellipsoidal ground height: HK DTM on Hong Kong land, else filtered Copernicus + geoid"""
    lat = np.asarray(lat, float); lon = np.asarray(lon, float)
    g = dem(lat, lon) + GEOID_N
    hkv = hk_dtm(lat, lon)
    return np.where(np.isfinite(hkv), hkv + HK_OFF, g)

# ---------------------------------------------------------------- Peak Road (our rebuilt track, HK frame -> world)
hk = json.load(open('hk_track.json'))
HKO = (hk['origin']['lat'], hk['origin']['lon'])
Rh = enu_rot(*HKO); Oh = ecef(HKO[0], HKO[1], 0.0)
def hk_to_world(p_enu):
    return ((np.asarray(p_enu) @ Rh) + Oh - O) @ R.T
peak = hk_to_world(np.array(hk['points']))            # (n, 3) e, n, u
peak_tree = cKDTree(peak[:, :2])

# ---------------------------------------------------------------- roads (densified)
ways = {}; KL_ONLY = set(); TM_ONLY = set()
for f in ('corridor_osm.json', 'sz_osm.json', 'sz_east_osm.json', 'hki_roads_osm.json', 'sz_shekou_osm.json', 'kl_roads_osm.json', 'tm_roads_osm.json'):   # route corridor, lan's city, Futian, Hong Kong Island, Shekou, Kowloon, Tuen Mun last (road indices)
    if not os.path.exists(f): continue
    for w in json.load(open(f))['elements']:
        if f == 'kl_roads_osm.json' and w['id'] not in ways: KL_ONLY.add(w['id'])
        if f == 'tm_roads_osm.json' and w['id'] not in ways: TM_ONLY.add(w['id'])
        ways[w['id']] = w
CLASS = {'motorway': 0, 'trunk': 1, 'primary': 2, 'secondary': 3, 'tertiary': 4, 'unclassified': 5, 'residential': 5}
def klass(hw): return CLASS.get(hw.replace('_link', ''), 5)
def width_of(t):
    hw = t.get('highway', ''); oneway = t.get('oneway') == 'yes' or hw.startswith('motorway')
    try: lanes = int(str(t.get('lanes', '')).split(';')[0])
    except ValueError: lanes = 0
    if not lanes:
        lanes = {0: 3, 1: 3, 2: 2, 3: 2, 4: 2, 5: 2}[klass(hw)] if oneway else {0: 4, 1: 4, 2: 4, 3: 2, 4: 2, 5: 2}[klass(hw)]
        if '_link' in hw: lanes = 1 if oneway else 2
    lanes = max(1, min(lanes, 8))
    return lanes * 3.4 + (1.0 if klass(hw) <= 1 else 0.6), lanes, oneway

node_key = {}; node_ll = []
def nid(lat, lon):
    k = (round(lat, 7), round(lon, 7))
    i = node_key.get(k)
    if i is None: i = node_key[k] = len(node_ll); node_ll.append(k)
    return i
COSLAT = math.cos(math.radians(22.4))
road_list = []
skipped_peak = 0
for w in ways.values():
    t = w['tags']; g = w['geometry']
    if len(g) < 2: continue
    if t.get('name:en') in ('Peak Road', 'Old Peak Road') or t.get('name') in ('山頂道', '舊山頂道'):
        skipped_peak += 1; continue                    # replaced by our rebuilt Peak Road
    ids = []
    for p in g:
        i = nid(p['lat'], p['lon'])
        if ids:
            if i == ids[-1]: continue
            la0, lo0 = node_ll[ids[-1]]; la1, lo1 = node_ll[i]
            k = int(math.hypot((la1 - la0) * 110700, (lo1 - lo0) * 111320 * COSLAT) // DENSIFY)
            for q in range(1, k + 1):                  # intermediate points belong to this way only
                f = q / (k + 1)
                node_ll.append((la0 + (la1 - la0) * f, lo0 + (lo1 - lo0) * f)); ids.append(len(node_ll) - 1)
        ids.append(i)
    if len(ids) < 2: continue
    br = t.get('bridge') not in (None, 'no'); tu = t.get('tunnel') not in (None, 'no', 'building_passage')
    try: layer = int(t.get('layer', 1 if br else (-1 if tu else 0)))
    except ValueError: layer = 0
    # elevated sections are often mapped as layer >= 1 without a bridge tag (flyover approaches):
    # give them structure heights too, or they drop to the ground next to their bridge
    if layer >= 1 and not tu: br = True
    wdt, lanes, oneway = width_of(t)
    road_list.append({'nodes': ids, 'bridge': br, 'tunnel': tu, 'layer': max(-8, min(8, layer)), 'w': wdt, 'lanes': lanes, 'tier': 2 if w['id'] in TM_ONLY else 1 if w['id'] in KL_ONLY else 0,   # bake generation: 0 pre-Kowloon, 1 Kowloon, 2 Tuen Mun
                      'oneway': oneway, 'class': klass(t.get('highway', '')), 'link': '_link' in t.get('highway', ''),
                      'name': t.get('name') or t.get('name:en') or ''})
ll = np.array(node_ll); N = len(ll)
xyz0 = to_world(ll[:, 0], ll[:, 1], 0.0)
XY = xyz0[:, :2]
up0 = xyz0[:, 2]                                     # world up of the ellipsoid surface (curvature drop)
ground = ground_h(ll[:, 0], ll[:, 1])               # ellipsoidal ground height
water = ground - GEOID_N <= 0.6                     # node over the sea
print('ways', len(road_list), 'nodes', N, 'skipped Peak Road ways', skipped_peak)
# OSM ways that end a metre or two short of the road they join (common at bridge ends) would
# leave a step in the road heights: join such loose ends to the nearest node of another way
cnt = np.zeros(N, int)
for r in road_list:
    for i in set(r['nodes']): cnt[i] += 1
owner = {}
for wi, r in enumerate(road_list):
    for i in r['nodes']: owner.setdefault(i, set()).add(wi)
all_tree = cKDTree(XY)
snapped = 0
for wi, r in enumerate(road_list):
    for end in (0, -1):
        i = r['nodes'][end]
        if cnt[i] > 1: continue
        dd, jj = all_tree.query(XY[i], k=12, distance_upper_bound=3.0)
        for d_, j in zip(np.atleast_1d(dd), np.atleast_1d(jj)):
            if not np.isfinite(d_) or j == i or wi in owner.get(j, ()): continue
            r['nodes'][end] = int(j); cnt[j] += 1; snapped += 1
            break
    r['nodes'] = [n for k_, n in enumerate(r['nodes']) if k_ == 0 or n != r['nodes'][k_ - 1]]
road_list = [r for r in road_list if len(r['nodes']) >= 2]
print('joined', snapped, 'loose way ends to the road next to them')

# ---------------------------------------------------------------- half widths per node (V12)
# Each OSM way has one width (width_of), and OSM splits a road where its lane count changes, so
# where two ways meet end to end the asphalt bulged, the deck ribbons and parapets stepped sideways
# and the game's carriageway stepped, by a lane or more. Chains of ways joined end to end (exactly
# two way ends at the node and no other way through it, bend <= 120 degrees; the Peak Road is not in
# road_list) get a half width per node: their ways' w/2 as a step function along the chain (each
# segment its way's), box-filtered over the chain's arc length (HALF_WIN, HALF_WIN_EXPR with a
# motorway/trunk way in the chain), the window clamped to the chain (rings wrap around). A shared
# node has one value. Ways in no chain or in a chain of one width keep exactly w/2. HW[ri] goes to
# roads.bytes (HWD1 trailer) and to road_surface.py; r['w'] and the height solve are unchanged.
HALF_WIN, HALF_WIN_EXPR = 40.0, 80.0
def chain_halfs():
    nW = len(road_list)
    HW = [np.full(len(r['nodes']), r['w'] / 2) for r in road_list]
    occ = np.zeros(N, int)
    for r in road_list: np.add.at(occ, r['nodes'], 1)
    w_end = defaultdict(list)
    for wi, r in enumerate(road_list):
        w_end[r['nodes'][0]].append((wi, 0)); w_end[r['nodes'][-1]].append((wi, -1))
    def away(wi, e):
        nd = road_list[wi]['nodes']; d = XY[nd[1 if e == 0 else -2]] - XY[nd[e]]
        return d / (np.linalg.norm(d) + 1e-9)
    link = {}                                         # (way, end) -> (way, end) of the continuation
    for k, l in w_end.items():
        if len(l) != 2 or occ[k] != 2 or l[0][0] == l[1][0]: continue
        (a, ea_), (b_, eb_) = l
        if np.degrees(np.arccos(np.clip(-np.dot(away(a, ea_), away(b_, eb_)), -1, 1))) > 120: continue
        link[(a, ea_)] = (b_, eb_); link[(b_, eb_)] = (a, ea_)
    seen = np.zeros(nW, bool); nch = nchg = npt_chg = nring = 0
    for w0 in range(nW):
        if seen[w0]: continue
        # back from w0's first node to the chain's first way and its free end (once around a ring)
        cur, ent, ring = w0, 0, False
        while (cur, ent) in link:
            pw, pe = link[(cur, ent)]
            if pw == w0: ring = True; break
            cur, ent = pw, (-1 if pe == 0 else 0)
        if ring: cur, ent = w0, 0
        seq = []; c_, ce = cur, ent                   # (way, the end the chain enters it by)
        while True:
            seq.append((c_, ce)); seen[c_] = True
            oe = -1 if ce == 0 else 0
            if (c_, oe) not in link: break
            nw_, ne_ = link[(c_, oe)]
            if seen[nw_]: break
            c_, ce = nw_, ne_
        if len(seq) < 2: continue
        nch += 1
        hw_ = np.array([road_list[c_]['w'] / 2 for c_, _ in seq])
        if (hw_ == hw_[0]).all(): continue
        nchg += 1; nring += ring
        # the chain's nodes on one polyline (each way after the first without its shared first node)
        pos, hseg, own = [], [], []
        for k, (c_, ce) in enumerate(seq):
            ix = np.arange(len(road_list[c_]['nodes']))
            if ce == -1: ix = ix[::-1]
            own.append((c_, ix, sum(len(q) for q in pos) - (1 if k else 0)))
            q = XY[np.asarray(road_list[c_]['nodes'])[ix]]
            pos.append(q if k == 0 else q[1:]); hseg.append(np.full(len(ix) - 1, hw_[k]))
        pos = np.vstack(pos); hseg = np.concatenate(hseg)
        S_ = np.r_[0, np.cumsum(np.linalg.norm(np.diff(pos, axis=0), axis=1))]; Lc = S_[-1]
        if Lc < 1e-6: continue
        F_ = np.r_[0, np.cumsum(hseg * np.diff(S_))]       # integral of the step function: linear between nodes
        win = HALF_WIN_EXPR if min(road_list[c_]['class'] for c_, _ in seq) <= 1 else HALF_WIN
        if ring:
            def Fx(s): return np.floor(s / Lc) * F_[-1] + np.interp(np.mod(s, Lc), S_, F_)
            lo, hi = S_ - win / 2, S_ + win / 2
        else:
            def Fx(s): return np.interp(s, S_, F_)
            lo, hi = np.maximum(0, S_ - win / 2), np.minimum(Lc, S_ + win / 2)
        sm = (Fx(hi) - Fx(lo)) / np.maximum(hi - lo, 1e-9)
        # rounding: a node whose window holds one width keeps exactly that w/2
        for hs_ in (np.r_[hseg[:1], hseg], np.r_[hseg, hseg[-1:]]):
            sm = np.where(np.abs(sm - hs_) < 1e-6, hs_, sm)
        if ring: sm[-1] = sm[0]
        for c_, ix, off in own:
            HW[c_][ix] = sm[off:off + len(ix)]
        npt_chg += sum(int((HW[c_] != road_list[c_]['w'] / 2).sum()) for c_, _, _ in own)
    print(f'half widths: {nch} chains of ways joined end to end, {nchg} with a width change ({nring} rings), '
          f'{npt_chg} way points tapered (window {HALF_WIN:.0f} m, {HALF_WIN_EXPR:.0f} m with a motorway/trunk way)')
    return HW
HW = chain_halfs()

# edges
ea, eb, est, ebr, etu, ehalf = [], [], [], [], [], []
for r in road_list:
    n = r['nodes']; s = r['bridge'] or r['tunnel']
    ea += n[:-1]; eb += n[1:]
    est += [s] * (len(n) - 1); ebr += [r['bridge']] * (len(n) - 1); etu += [r['tunnel']] * (len(n) - 1); ehalf += [r['w'] / 2] * (len(n) - 1)
E = np.c_[ea, eb]; is_struct = np.array(est); is_bridge = np.array(ebr); is_tunnel = np.array(etu); e_half = np.array(ehalf)
Lm = np.linalg.norm(XY[E[:, 0]] - XY[E[:, 1]], axis=1) + 0.05
print('road length km', round(Lm.sum() / 1000), 'structures km', round(Lm[is_struct].sum() / 1000))
in_struct = np.zeros(N, bool); in_ground = np.zeros(N, bool); bridge_n = np.zeros(N, bool); tunnel_n = np.zeros(N, bool)
in_struct[E[is_struct].ravel()] = True; in_ground[E[~is_struct].ravel()] = True
bridge_n[E[is_bridge].ravel()] = True; tunnel_n[E[is_tunnel].ravel()] = True

def neighbour_mean(h, emask):
    e = E[emask]; w = 1 / Lm[emask]
    s = np.zeros(N); c = np.zeros(N)
    np.add.at(s, e[:, 0], h[e[:, 1]] * w); np.add.at(c, e[:, 0], w)
    np.add.at(s, e[:, 1], h[e[:, 0]] * w); np.add.at(c, e[:, 1], w)
    return np.where(c > 0, s / np.maximum(c, 1e-12), h)

# ---------------------------------------------------------------- node heights
h = ground.astype(np.float64).copy()
# Peak Road junctions: OSM nodes within 7 m of our Peak track take its height; side roads fade
# from the track's (photomesh) level to their own DTM level over 60 m
d_peak, i_peak = peak_tree.query(XY, distance_upper_bound=7.0)
near_peak = np.isfinite(d_peak)
h_peak = np.where(near_peak, peak[np.minimum(i_peak, len(peak) - 1), 2] - up0, 0)
pk_lat, pk_lon = world_to_ll(peak[:, 0], peak[:, 1])
pk_off = ndimage.gaussian_filter1d((peak[:, 2] - to_world(pk_lat, pk_lon, 0.0)[:, 2]) - ground_h(pk_lat, pk_lon), 10)
print('Peak track photomesh - DTM: median %.2f, p5 %.2f, p95 %.2f m' % (np.median(pk_off), *np.percentile(pk_off, [5, 95])))
d60, i60 = peak_tree.query(XY, distance_upper_bound=60.0)
f60 = np.clip(np.where(np.isfinite(d60), d60, 60.0) / 60.0, 0, 1)
h = h + pk_off[np.minimum(i60, len(peak) - 1)] * (1 - f60 * f60 * (3 - 2 * f60)) * np.isfinite(d60)
h = np.where(near_peak, h_peak, h)
# 1. ordinary roads: smooth the DEM noise along the roads (sigma ~65 m; hillside roads pick up
#    several metres of slope from the DTM where the OSM line is off the road bench)
fixed_g = near_peak | (in_struct & ~in_ground)
for _ in range(80):
    h = np.where(fixed_g, h, 0.5 * h + 0.5 * neighbour_mean(h, ~is_struct))
# 2. bridges and tunnels: harmonic interpolation between their ground anchors along the
#    structure graph, with clearances as obstacles: bridges at least 5 m over the ground or
#    12 m over the sea, sub-sea tunnels at least 12 m below it (roof under the water), each
#    reached at <= 6 % from the anchors (graph distance d)
#    Clearances: bridges 5.5 m over the roads they cross (lower OSM layer, not merging) and
#    12 m over the sea; tunnels 7.5 m under the ground and the roads above them, sub-sea
#    tunnels 12 m below the water (roof under the sea). No ground clearance on land: the DTM under viaducts that
#    run along hillsides is the slope above the road, and the terrain is cut under every road.
free = in_struct & ~in_ground & ~near_peak
# open approaches: OSM tags only the covered part of a tunnel, so the last <= 80 m of a road
# leading into a land tunnel (up to the first junction) descend with it in a cutting; otherwise
# shallow city tunnels stayed at street level and their tube stood above the ground
approach = np.zeros(N, bool)
for r in road_list:
    if r['bridge'] or r['tunnel']: continue
    nd = r['nodes']
    for seq in (nd, nd[::-1]):
        if not (tunnel_n[seq[0]] and cnt[seq[0]] == 2 and not water[seq[0]]): continue
        run = 0.0
        for a_, b_ in zip(seq[:-1], seq[1:]):
            approach[a_] = True
            run += float(np.linalg.norm(XY[b_] - XY[a_]))
            if run > 80.0 or cnt[b_] > 1: break
approach &= ~near_peak
free |= approach
print('tunnel approach nodes', int(approach.sum()))
solve_e = is_struct | approach[E[:, 0]] | approach[E[:, 1]]          # edges of the structure graph
sw = 1.0 / Lm[solve_e]; si, sj = E[solve_e, 0], E[solve_e, 1]
W = sparse.coo_matrix((np.r_[sw, sw], (np.r_[si, sj], np.r_[sj, si])), shape=(N, N)).tocsr()
deg = np.asarray(W.sum(axis=1)).ravel()
G_len = sparse.coo_matrix((np.r_[Lm[solve_e], Lm[solve_e]], (np.r_[si, sj], np.r_[sj, si])), shape=(N, N)).tocsr()
touched = np.zeros(N, bool); touched[E[solve_e].ravel()] = True
anchors = np.nonzero(touched & ~free)[0]        # fixed nodes where the structure graph meets the ground
if len(anchors):
    dist, _, src = dijkstra(G_len, directed=False, indices=anchors, min_only=True, return_predecessors=True)
else:
    dist = np.full(N, np.inf); src = np.full(N, -9999)
# node occurrences per way (layer, half width, direction) for the crossing tests
oc_node, oc_layer, oc_half, oc_dir, oc_way = [], [], [], [], []
for wi, r in enumerate(road_list):
    n = np.array(r['nodes']); p = XY[n]
    d = np.gradient(p, axis=0); d /= np.linalg.norm(d, axis=1, keepdims=True) + 1e-9
    oc_node.append(n); oc_layer.append(np.full(len(n), r['layer'])); oc_half.append(np.full(len(n), r['w'] / 2))
    oc_dir.append(d); oc_way.append(np.full(len(n), wi))
oc_node = np.concatenate(oc_node); oc_layer = np.concatenate(oc_layer); oc_half = np.concatenate(oc_half)
oc_dir = np.vstack(oc_dir); oc_way = np.concatenate(oc_way)
oc_tun = np.array([road_list[w]['tunnel'] for w in oc_way], bool)
oc_tree = cKDTree(XY[oc_node])
cb_along = [0]                  # bridge nodes whose lb the roads running along under them raised (last call)
def crossing_bounds(hcur):
    """lb from roads crossing under each bridge node, ub from roads crossing over each tunnel node.
    A lower-layer road (not a tunnel) running along under a bridge (overlapping the deck in plan,
    any direction; with >= 1 m of overlap 126 such points stayed above the deck underside, most of
    them roads overlapping by less than that) also counts at bridge nodes >= 60 m (graph distance) from the nearest
    anchor: with only the crossings, the solve could put a viaduct below the road it runs over
    (V14). Tunnels left out: a twin tube under a viaduct's portal node gave it a bound above the
    tunnel's roof limit"""
    lbc = np.full(N, -np.inf); ubc = np.full(N, np.inf); lbx = np.full(N, -np.inf)    # lbx: crossings only
    sel = np.nonzero(free[oc_node])[0]
    pairs = oc_tree.query_ball_point(XY[oc_node[sel]], r=16.0)
    for k, js in zip(sel, pairs):
        i = oc_node[k]
        if not js: continue
        js = np.array(js)
        js = js[(oc_way[js] != oc_way[k]) & (oc_node[js] != i)]
        if not len(js): continue
        dd = np.linalg.norm(XY[oc_node[js]] - XY[i], axis=1)
        cross = (dd < oc_half[js] + oc_half[k] + 0.5) & (np.abs((oc_dir[js] * oc_dir[k]).sum(1)) < 0.9)
        along = (dd < oc_half[js] + oc_half[k]) & (dist[i] >= 60.0) & bridge_n[i] & ~oc_tun[js]
        m_ = cross | along
        if not m_.any(): continue
        js, cross = js[m_], cross[m_]
        zj = hcur[oc_node[js]] + up0[oc_node[js]] - up0[i]
        below = oc_layer[js] < oc_layer[k]; above = cross & (oc_layer[js] > oc_layer[k])
        if bridge_n[i] and below.any():
            lbc[i] = max(lbc[i], zj[below].max() + 5.5)
            if (below & cross).any(): lbx[i] = max(lbx[i], zj[below & cross].max() + 5.5)
        if tunnel_n[i] and above.any(): ubc[i] = min(ubc[i], zj[above].min() - 7.5)
    cb_along[0] = int((lbc > lbx).sum())
    return lbc, ubc
se, sl = E[solve_e], Lm[solve_e]
def smoothstep(x):
    x = np.clip(x, 0, 1)
    return x * x * (3 - 2 * x)
# the 7.5 m ground cover over a land tunnel tapers to 0 over the first 60 m from a portal (graph
# distance along tunnel edges from the nearest tunnel end shared with a non-tunnel way): the full
# cover right up to the portal forced a V-shaped dip just inside it (Tai Lam -5.8 % -> +9.7 %)
in_nontunnel = np.zeros(N, bool); in_nontunnel[E[~is_tunnel].ravel()] = True
portal = np.array(sorted({i for r in road_list if r['tunnel'] for i in (r['nodes'][0], r['nodes'][-1]) if in_nontunnel[i]}), int)
_ta, _tb = np.minimum(E[is_tunnel, 0], E[is_tunnel, 1]), np.maximum(E[is_tunnel, 0], E[is_tunnel, 1])
_, _tu = np.unique(_ta.astype(np.int64) * N + _tb, return_index=True)          # one edge per node pair
_ta, _tb, _tl = _ta[_tu], _tb[_tu], Lm[is_tunnel][_tu]
G_tun = sparse.coo_matrix((np.r_[_tl, _tl], (np.r_[_ta, _tb], np.r_[_tb, _ta])), shape=(N, N)).tocsr()
d_portal = dijkstra(G_tun, directed=False, indices=portal, min_only=True) if len(portal) else np.full(N, np.inf)
cover = 7.5 * smoothstep(np.where(np.isfinite(d_portal), d_portal, 60.0) / 60.0)
print('tunnel portals', len(portal), 'tunnel nodes with a tapered cover (< 60 m from a portal)', int((tunnel_n & (d_portal < 60.0)).sum()))
def bounds(hcur):
    lbc, ubc = crossing_bounds(hcur)
    lb = np.where(free & bridge_n & water, GEOID_N + 12.0, -np.inf)
    lb = np.where(free & bridge_n, np.maximum(lb, lbc), -np.inf)
    ub = np.where(free & tunnel_n & water, GEOID_N - 12.0, ground - cover)   # roof under the sea / the ground
    ub = np.where(free & tunnel_n, np.minimum(ub, ubc), np.inf)
    # grade-limited envelopes (cliffs and shorelines under a structure would otherwise make its
    # profile jump), then never more than a 12 % ramp from the nearest anchor (tight urban
    # interchanges: OSM can ask for a clearance right next to the junction a ramp starts at)
    for arr, sgn in ((lb, 1.0), (ub, -1.0)):
        env = sgn * arr
        for it in range(600):
            cand = np.full(N, -np.inf)
            np.maximum.at(cand, se[:, 0], env[se[:, 1]] - 0.06 * sl)
            np.maximum.at(cand, se[:, 1], env[se[:, 0]] - 0.06 * sl)
            new = np.where(free, np.maximum(env, cand), env)
            if np.array_equal(new, env): break
            env = new
        arr[:] = sgn * env
    ha = np.where(src >= 0, hcur[np.maximum(src, 0)], 0.0)
    lb = np.where(np.isfinite(dist), np.minimum(lb, ha + 0.12 * dist + 0.3), lb)
    ub = np.where(np.isfinite(dist), np.maximum(ub, ha - 0.12 * dist - 0.3), ub)
    return lb, ub
eps = np.full(N, 1e-9)          # straight between anchors; only keeps unanchored pieces solvable
def solve(hcur, fix, h0):
    Fi = np.nonzero(free & ~fix)[0]
    if not len(Fi): return hcur
    hb = np.where(free & ~fix, 0.0, hcur)
    rhs = (W @ hb)[Fi] + eps[Fi] * h0[Fi]
    Amat = sparse.diags(deg[Fi] + eps[Fi]) - W[Fi][:, Fi]
    out = hcur.copy(); out[Fi] = spsolve(Amat.tocsc(), rhs)
    return out
hs = h.copy()
for rnd in range(3):            # crossing clearances depend on the solved heights below/above
    lb, ub = bounds(hs)
    h0 = np.where(np.isfinite(lb), lb, np.where(np.isfinite(ub), ub, h))
    fix = np.zeros(N, bool)
    hs = np.where(free, h0, h)
    for it in range(15):
        hs = solve(hs, fix, h0)
        vl = free & ~fix & (hs < lb - 0.01); vu = free & ~fix & (hs > ub + 0.01)
        if not (vl.any() or vu.any()): break
        hs[vl] = lb[vl]; hs[vu] = ub[vu]; fix |= vl | vu
    print(f'structure solve round {rnd}: {int(np.isfinite(lb).sum())} bridge and {int(np.isfinite(ub).sum())} tunnel nodes with a clearance '
          f'({cb_along[0]} bridge nodes raised by a lower road running along under them), {it + 1} passes')
h = np.where(free, hs, h)
for _ in range(10):   # soften the kinks where the profile meets a clearance
    h = np.where(free, 0.5 * h + 0.5 * neighbour_mean(h, solve_e), h)
    h = np.clip(h, lb, ub)
# 3. the whole network together (ground roads, ramps, bridges, tunnels): no kinks where a bridge
#    meets its road or where ways join; clearances kept. Then limit the change of grade per
#    10 m (vertical curves), which takes out the remaining short bumps the car felt.
alle = np.ones(len(E), bool)
for _ in range(40):
    h = np.where(near_peak, h, 0.5 * h + 0.5 * neighbour_mean(h, alle))
    h = np.clip(h, lb, ub)
def limit_grades(h, move, lim=0.06, passes=600):
    """Vertical curves: along each road a point may not stick out of the line through its
    neighbours by more than lim (grade change <= ~1.2 % at 10 m spacing), nor by more than a 3 %
    grade change where the points are closer (0.06 m allowed 6 % at 2 m). Each pass pulls such a
    point back half its excess and moves its neighbours the other way by 0.45 of it (shared as in
    the neighbour mean), so where a clearance bound blocks the pull the neighbours take the bend,
    and a bend that the anchors and bounds force is spread over the nodes around it. (Clipping to
    the bounds after a plain pull left a corner wherever a bound was active: WHC 0 -> 4.6 -> 10 %,
    Tai Lam -5.8 -> +9.7 %; giving the neighbours only the blocked part still kept most of the bend
    at the bound node.) Only `move` nodes change; stops when none deviates by more than lim + 2 mm."""
    w_ = 1 / Lm; Wi = np.zeros(N); np.add.at(Wi, E[:, 0], w_); np.add.at(Wi, E[:, 1], w_)
    sa = w_ / np.maximum(Wi[E[:, 0]], 1e-12); sb = w_ / np.maximum(Wi[E[:, 1]], 1e-12)   # share of the other end in each end's mean
    lim = np.minimum(lim, 0.03 / np.maximum(Wi, 1e-12))   # grade change = deviation x sum(1 / L)
    for it in range(passes):
        dev = h - neighbour_mean(h, alle)
        ex = np.sign(dev) * np.maximum(0.0, np.abs(dev) - lim)          # excess over the limit
        if not (move & (np.abs(ex) > 0.002)).any(): break
        nb_ = np.zeros(N)
        np.add.at(nb_, E[:, 1], ex[E[:, 0]] * sa); np.add.at(nb_, E[:, 0], ex[E[:, 1]] * sb)
        h = np.where(move, np.clip(h - 0.5 * ex + 0.45 * nb_, lb, ub), h)
    return h, it + 1
h, _np = limit_grades(h, ~near_peak)
print(f'grade limiter: {_np} passes')
# 4. forks and merges: where a branch (a ramp, or a smaller road) leaves or joins the road it
#    shares a node with, the two carriageways overlap for tens of metres, but OSM gives each line
#    its own profile: ramps rose up to 1.3 m beside the main road there, and the car stepped up
#    when it moved from one road to the other. While a branch overlaps its trunk, hold it at the
#    trunk's height (at the closest point), then ease into its own profile over 40 m.
def _hold_branches(h):
    def _rank(r): return (r['class'], 1 if r['link'] else 0, -r['w'])      # smaller = trunk
    _own = defaultdict(list)
    for wi, r in enumerate(road_list):
        for i in r['nodes']: _own[i].append(wi)
    def _trunk_at(A, p):
        """way A at p: distance to its line (projection inside a segment only) and its height there"""
        n = np.array(road_list[A]['nodes']); a = XY[n[:-1]]; b = XY[n[1:]]; ab = b - a
        t = ((p - a) * ab).sum(1) / np.maximum((ab * ab).sum(1), 1e-9)
        inside = (t >= 0) & (t <= 1)
        if not inside.any(): return np.inf, 0.0
        d = np.linalg.norm(a + ab * np.clip(t, 0, 1)[:, None] - p, axis=1)
        d = np.where(inside, d, np.inf); k = int(np.argmin(d))
        return float(d[k]), float(h[n[k]] + (h[n[k + 1]] - h[n[k]]) * t[k])
    _delta = np.zeros(N); _held = np.zeros(N, bool); _trunk = np.zeros(N, bool); _branches = 0
    for _node, _ws in _own.items():
        if len(_ws) < 2: continue
        for B in set(_ws):
            rb = road_list[B]; nb = rb['nodes']
            for A in set(_ws):
                ra = road_list[A]
                if A == B or _rank(ra) >= _rank(rb): continue      # A is the trunk of B
                reach = ra['w'] / 2 + rb['w'] / 2
                used = False
                for k0 in [k for k, n_ in enumerate(nb) if n_ == _node]:
                    for step in (1, -1):                          # along B, away from the shared node
                        walk = []; s_ = 0.0; k = k0; miss = 0; seq = nb; cur = B; hops = 0
                        while s_ < 250.0 and miss < 3:
                            if not (0 <= k + step < len(seq)):
                                # B continues into another way end to end (OSM splits roads at name,
                                # lane or bridge changes: Eastern Street 4 m south of Queen's Road
                                # West): walk on along it, up to 3 ways, if it is a ground road not
                                # ranked above the trunk
                                e = seq[k]; ws_ = set(_own[e])
                                if len(ws_) != 2 or hops >= 3: break
                                C = next(iter(ws_ - {cur}))
                                rc = road_list[C]; nc = rc['nodes']
                                if C == A or rc['bridge'] or rc['tunnel'] or _rank(rc) < _rank(ra) or e not in (nc[0], nc[-1]): break
                                seq = nc; cur = C; hops += 1
                                k = 0 if nc[0] == e else len(nc) - 1; step = 1 if k == 0 else -1
                                if not (0 <= k + step < len(seq)): break
                            j = seq[k + step]; s_ += float(np.linalg.norm(XY[j] - XY[seq[k]])); k += step
                            d_, hA = _trunk_at(A, XY[j])
                            w_ = 0.0 if not np.isfinite(d_) or abs(h[j] - hA) > 3.0 else \
                                float(np.clip((reach + 4.0 - d_) / 5.0, 0, 1))
                            w_ = w_ * w_ * (3 - 2 * w_)
                            miss = miss + 1 if w_ <= 0 else 0
                            walk.append((j, s_, w_, hA))
                        last = max([q for q, x in enumerate(walk) if x[2] > 0], default=-1)
                        if last < 0: continue
                        used = True
                        _trunk[ra['nodes']] = True
                        for q, (j, sj, wj, hA) in enumerate(walk):
                            if q <= last:
                                dl = wj * (hA - h[j])
                                if wj > 0.99: _held[j] = True
                            else:
                                f_ = 1 - (sj - walk[last][1]) / 40.0
                                if f_ <= 0: break
                                dl = (walk[last][2] * (walk[last][3] - h[walk[last][0]])) * f_ * f_ * (3 - 2 * f_)
                            if abs(dl) > abs(_delta[j]): _delta[j] = dl
                _branches += used
    _delta[near_peak] = 0.0                               # our Peak Road track keeps its own heights
    # steep side streets that leave a road at a junction: holding their first metres level made
    # their next metres steeper; shrink the hold where an edge gets over 25 % and 10 points steeper
    g_old = np.abs(h[E[:, 1]] - h[E[:, 0]]) / Lm
    for _ in range(12):
        hn = h + _delta
        g_new = np.abs(hn[E[:, 1]] - hn[E[:, 0]]) / Lm
        bad = (g_new > 0.25) & (g_new > g_old + 0.1)
        if not bad.any(): break
        shrink = np.zeros(N, bool); shrink[E[bad].ravel()] = True
        _delta = np.where(shrink, _delta * 0.7, _delta); _held &= ~shrink
    _moved = np.abs(_delta) > 0.02
    h = np.clip(h + _delta, lb, ub)
    # no kinks where a held stretch meets the rest: the vertical-curve limit again, around the moved
    # nodes only (2 nodes either side)
    zone = _moved.copy()
    for _ in range(2):
        z2 = zone.copy(); z2[E[zone[E[:, 0]], 1]] = True; z2[E[zone[E[:, 1]], 0]] = True; zone = z2
    zone &= ~near_peak & ~_held & ~(_trunk & ~_moved)      # trunks and fully held stretches stay
    h, _ = limit_grades(h, zone)                          # bound-aware: no corners where a clearance holds
    print(f'forks and merges: {_branches} branches held at their trunk while overlapping, {int(_moved.sum())} nodes moved '
          f'(p95 {np.percentile(np.abs(_delta[_moved]), 95) if _moved.any() else 0:.2f} m, max {np.abs(_delta).max():.2f} m)')
    return h, _held
h, held = _hold_branches(h)
# the holds bend bridge and tunnel profiles again: the bound-aware limiter once more on structure
# and approach nodes (held stretches and our Peak Road stay), then the holds again, since the
# limiter moves trunks under the branches held at them (Robinson Road 49.11 km: a held link ended
# 0.27 m under its bridge)
h, _np = limit_grades(h, (in_struct | approach) & ~held & ~near_peak)
h, held = _hold_branches(h)
_gc = []
for r in road_list:
    if not (r['bridge'] or r['tunnel']) or len(r['nodes']) < 3: continue
    nd = r['nodes']; ds = np.linalg.norm(np.diff(XY[nd], axis=0), axis=1)
    g_ = np.diff(h[nd] + up0[nd]) / np.maximum(ds, 1e-6)
    _gc.append(np.abs(np.diff(g_))[(ds[:-1] > 1.0) & (ds[1:] > 1.0)])
_gc = np.concatenate(_gc) if _gc else np.zeros(1)
print(f'structure limiter: {_np} passes; nodes outside the clearance bounds by > 0.01 m: '
      f'{int(((h < lb - 0.01) | (h > ub + 0.01)).sum())}; structure nodes with a grade change > 4 %: {int((_gc > 0.04).sum())}, '
      f'largest {_gc.max() * 100:.1f} %')
Z = h + up0                                           # world up coordinate of the road surface
gr = np.abs(Z[E[:, 1]] - Z[E[:, 0]]) / Lm
print('grade p50/p99/max: roads', np.percentile(gr[~is_struct], [50, 99]).round(3), gr[~is_struct].max().round(2),
      'structures', np.percentile(gr[is_struct], [50, 99]).round(3), gr[is_struct].max().round(2))

# ---------------------------------------------------------------- terrain grid (regular 60 m in world metres)
STEPM = 60.0
X0, X1, Z0, Z1 = -20400.0, 23400.0, -24000.0, 20400.0      # Shenzhen Bay .. Hong Kong Island (Chai Wan, Stanley)
cols = int(round((X1 - X0) / STEPM)) + 1; rows = int(round((Z1 - Z0) / STEPM)) + 1
GX, GZ = np.meshgrid(X0 + STEPM * np.arange(cols), Z0 + STEPM * np.arange(rows))   # rows south -> north
glat, glon = world_to_ll(GX, GZ)
Hm = ground_h(glat, glon) - GEOID_N                   # metres above the sea
# viaducts out of the terrain: GLO-30 (used over the sea) is a surface model and the HK DTM
# follows some viaducts too, so the raw grid holds bridge decks (a 6-21 m green ridge along the
# Shenzhen Bay Bridge, ground above the West Kowloon Highway deck). Under every bridge (half
# width + 40 m) the grid is refilled from the terrain beside it (harmonic fill) and only ever
# lowered, before the blur, so the sea test below restores the water. Not within 60 m of a
# bridge end that meets a ground road: embankments legitimately rise to the deck there.
_be = E[is_bridge]; _ba = XY[_be[:, 0]]; _bd = XY[_be[:, 1]] - _ba; _bh = e_half[is_bridge]
_bn = np.maximum(1, np.ceil(np.linalg.norm(_bd, axis=1) / 10.0).astype(int))      # samples every <= 10 m
_bs = np.repeat(np.arange(len(_be)), _bn + 1)
_bt = np.concatenate([np.linspace(0, 1, k + 1) for k in _bn])
_btree = cKDTree(_ba[_bs] + _bd[_bs] * _bt[:, None])
_G = np.c_[GX.ravel(), GZ.ravel()]
_R = float(_bh.max()) + 40.0 + 5.0                    # any segment closer than half + 40 m has a sample within this
_cand = np.nonzero(np.isfinite(_btree.query(_G, distance_upper_bound=_R)[0]))[0]
_hits = _btree.query_ball_point(_G[_cand], r=_R)
_pi = np.repeat(_cand, [len(x) for x in _hits]); _si = _bs[np.concatenate(_hits).astype(int)]
_t = np.clip(((_G[_pi] - _ba[_si]) * _bd[_si]).sum(1) / np.maximum((_bd[_si] ** 2).sum(1), 1e-9), 0, 1)
_dd = np.linalg.norm(_G[_pi] - _ba[_si] - _bd[_si] * _t[:, None], axis=1)
vmask = np.zeros(rows * cols, bool); vmask[_pi[_dd < _bh[_si] + 40.0]] = True
_ends = np.nonzero(bridge_n & in_ground)[0]           # bridge nodes shared with a ground way
if len(_ends):
    _near_end = cKDTree(XY[_ends]).query(_G, distance_upper_bound=60.0)[0] < 60.0
    vmask &= ~_near_end
vmask = vmask.reshape(rows, cols)
_F = Hm.copy()
for _it in range(400):                                # Jacobi passes, unmasked points fixed
    _P = np.pad(_F, 1, mode='edge')
    _nf = 0.25 * (_P[:-2, 1:-1] + _P[2:, 1:-1] + _P[1:-1, :-2] + _P[1:-1, 2:])
    _ch = np.abs(_nf[vmask] - _F[vmask]).max() if vmask.any() else 0.0
    _F[vmask] = _nf[vmask]
    if _ch < 0.01: break
_Hm0 = Hm
Hm = np.where(vmask, np.minimum(Hm, _F), Hm)
_low = _Hm0 - Hm
print(f'viaducts out of the terrain: {int(vmask.sum())} grid points under bridges, {int((_low > 0.01).sum())} lowered '
      f'(max {_low.max():.1f} m, {_it + 1} passes), '
      f'{int(((ndimage.gaussian_filter(_Hm0, 0.6) > 0.6) & (ndimage.gaussian_filter(Hm, 0.6) <= 0.6)).sum())} turn from land to sea')
Hm = ndimage.gaussian_filter(Hm, 0.6)
sea = Hm <= 0.6
Hm = np.where(sea, -6.0, Hm)                          # seabed below the water plane
U_ell = to_world(glat, glon, 0.0)[..., 2]             # world up of the ellipsoid at each vertex
U = (U_ell + Hm + GEOID_N).ravel()                    # world up of the ground
print('terrain grid', rows, cols)

def tri_of(px, pz):
    """containing triangle of the terrain mesh (cells split along the north-west -> south-east
    diagonal, as written below) and barycentric weights"""
    u = (px - X0) / STEPM; v = (pz - Z0) / STEPM
    c = np.floor(u).astype(int); r = np.floor(v).astype(int)
    ok = (c >= 0) & (r >= 0) & (c < cols - 1) & (r < rows - 1)
    c = np.clip(c, 0, cols - 2); r = np.clip(r, 0, rows - 2)
    fu = u - c; fv = v - r
    upper = fu + fv > 1
    a = r * cols + c; nn = a + cols; ee = a + 1; ne = nn + 1
    V = np.stack([np.where(upper, ne, a), nn, ee], -1)
    Wt = np.stack([np.where(upper, fu + fv - 1, 1 - fu - fv), np.where(upper, 1 - fu, fv), np.where(upper, 1 - fv, fu)], -1)
    return ok, V, Wt

# photomesh zone around The Peak: the baked LandsD tiles (bands 0-1) and the rebuilt verge
# (NearScenery, 62 m) show the ground there; the terrain is sunk 8 m under them (it only shows
# from afar while the tiles are not loaded), and the game allows no off-road driving there
photo_cov = np.zeros(rows * cols)
if PHOTO:
    idx = json.load(open(f'{PHOTO}/tileindex.json'))
    pts = []
    for t in idx['tiles']:
        if t['band'] > 1: continue
        b = gzip.decompress(open(f'{PHOTO}/tiles/{t["id"]}.bytes', 'rb').read())
        nv = struct.unpack_from('<I', b, 4)[0]
        c = np.frombuffer(b, np.float32, 3, 12); s = np.frombuffer(b, np.float32, 3, 24)
        pts.append(c + np.frombuffer(b, np.int16, nv * 3, 40).reshape(-1, 3).astype(np.float32) * s)
    V3 = np.vstack(pts)
    pw = hk_to_world(np.c_[V3[:, 0], V3[:, 2], V3[:, 1]])[:, :2]
    pk = peak[:, :2]                                                   # every 2 m
    FINE = 15.0
    fx0, fz0 = X0, Z0; fcols = int((X1 - X0) / FINE) + 2; frows = int((Z1 - Z0) / FINE) + 2
    cov = np.zeros((frows, fcols), bool)
    ci = ((pw[:, 0] - fx0) / FINE).astype(int); ri = ((pw[:, 1] - fz0) / FINE).astype(int)
    okp = (ci >= 0) & (ri >= 0) & (ci < fcols) & (ri < frows); cov[ri[okp], ci[okp]] = True
    trk = np.zeros_like(cov)
    ci = ((pk[:, 0] - fx0) / FINE).astype(int); ri = ((pk[:, 1] - fz0) / FINE).astype(int); trk[ri, ci] = True
    cov |= ndimage.binary_dilation(trk, structure=np.ones((3, 3), bool), iterations=5)   # ~75 m: the carved verge
    cov = ndimage.binary_closing(cov, iterations=2)
    frac = ndimage.uniform_filter(cov.astype(np.float32), size=4)      # share covered within +-30 m
    vi = np.clip(np.round((GZ.ravel() - fz0) / FINE).astype(int), 0, frows - 1)
    vj = np.clip(np.round((GX.ravel() - fx0) / FINE).astype(int), 0, fcols - 1)
    photo_cov = frac[vi, vj]
    print('photomesh vertices', len(V3), 'terrain vertices in the photomesh zone', int((photo_cov >= 0.3).sum()))
sea_f = sea.ravel()
U = U - np.where(sea_f, 0, 8.0 * np.clip((photo_cov - 0.2) / 0.7, 0, 1))
photo_zone = (photo_cov >= 0.3) & ~sea_f

# ---------------------------------------------------------------- surface lifts (per way and node)
# The drawn road and the car's road lie a little above the node heights: ground roads 4 cm over the
# baked ground (road_surface.LIFT), bridges/tunnels 5-11 cm by class (overlapping ribbons do not
# flicker), 30 cm more in the Peak photomesh zone (the new road shows above the photomesh road),
# our Peak Road 15 cm. One lift per way and node, written into the heights of roads.bytes (RDS2)
# and handed to road_surface.py, so the game, the scanners and the asphalt use the same values,
# continuous along each road: the photo weight is bilinear on the 60 m grid (switched on per point
# it was a 0.30 m step at the zone edge, Magazine Gap Road 50.77 km); other roads fade to the Peak
# Road's lift within 30 m of it (0.19 m step at 51.26 km); a bridge/tunnel end on a ground road
# starts at that road's lift + 2 cm, and two structure ways joined end to end (CorridorWorld.
# JoinContinuations' case) at the larger of their two lifts, each easing to its own over 20 m
# (the 1-7.6 cm steps at every structure end).
GROUND_LIFT, PHOTO_LIFT, PEAK_LIFT = 0.04, 0.30, 0.15
_pz = photo_zone.reshape(rows, cols).astype(np.float64)
_u = (XY[:, 0] - X0) / STEPM; _v = (XY[:, 1] - Z0) / STEPM
_c = np.clip(np.floor(_u).astype(int), 0, cols - 2); _r = np.clip(np.floor(_v).astype(int), 0, rows - 2)
_fu = np.clip(_u - _c, 0, 1); _fv = np.clip(_v - _r, 0, 1)
wph = (_pz[_r, _c] * (1 - _fu) * (1 - _fv) + _pz[_r, _c + 1] * _fu * (1 - _fv)
       + _pz[_r + 1, _c] * (1 - _fu) * _fv + _pz[_r + 1, _c + 1] * _fu * _fv)
_dpk = peak_tree.query(XY, distance_upper_bound=30.0)[0]
f_pk = smoothstep(np.where(np.isfinite(_dpk), _dpk, 30.0) / 30.0)
WL = []
for r in road_list:
    nd = np.array(r['nodes'])
    base = (0.05 + (5 - min(5, r['class'])) * 0.012 + (0.006 if r['link'] else 0.0)) if (r['bridge'] or r['tunnel']) else GROUND_LIFT
    WL.append(PEAK_LIFT + (base + PHOTO_LIFT * wph[nd] - PEAK_LIFT) * f_pk[nd])
_is_st = [r['bridge'] or r['tunnel'] for r in road_list]
g_lift = np.full(N, -np.inf)                          # largest ground-way lift at each node
occ = np.zeros(N, int); ends_at = defaultdict(list)
for wi, r in enumerate(road_list):
    if not _is_st[wi]: np.maximum.at(g_lift, r['nodes'], WL[wi])
    np.add.at(occ, r['nodes'], 1)
    ends_at[r['nodes'][0]].append((wi, 0)); ends_at[r['nodes'][-1]].append((wi, -1))
end_to = {}                                           # (way, end) -> lift that end starts at
n_gend = n_join = n_wide = 0
for i, l in ends_at.items():
    sts = [(wi, e) for wi, e in l if _is_st[wi]]
    if not sts: continue
    if np.isfinite(g_lift[i]):                        # on a ground road
        for wi, e in sts: end_to[(wi, e)] = g_lift[i] + 0.02; n_gend += 1
        continue
    if len(l) != 2 or occ[i] != 2 or len(sts) != 2 or l[0][0] == l[1][0]: continue
    (wa, ea), (wb, eb) = l                            # two structure ways end to end: bend <= 120 deg
    oa = XY[road_list[wa]['nodes'][1 if ea == 0 else -2]] - XY[i]; ob = XY[road_list[wb]['nodes'][1 if eb == 0 else -2]] - XY[i]
    if min(np.linalg.norm(oa), np.linalg.norm(ob)) < 1e-3: continue
    oa = oa / np.linalg.norm(oa); ob = ob / np.linalg.norm(ob); th = ob - oa
    if np.linalg.norm(th) < 1e-2 or np.dot(-oa, th / np.linalg.norm(th)) < 0.5: n_wide += 1; continue
    lj = max(WL[wa][ea], WL[wb][eb]); end_to[(wa, ea)] = end_to[(wb, eb)] = lj; n_join += 1
for wi in {wi for wi, _ in end_to}:
    nd = road_list[wi]['nodes']
    s_ = np.r_[0, np.cumsum(np.linalg.norm(np.diff(XY[nd], axis=0), axis=1))]
    m_ = min(20.0, s_[-1] / 2)
    if m_ <= 0: continue
    own = WL[wi].copy()                               # ends ease in over 20 m (half the way if shorter)
    if (wi, 0) in end_to: WL[wi] = WL[wi] + (end_to[(wi, 0)] - own) * (1 - smoothstep(s_ / m_))
    if (wi, -1) in end_to: WL[wi] = WL[wi] + (end_to[(wi, -1)] - own) * (1 - smoothstep((s_[-1] - s_) / m_))
_lw = np.concatenate(WL)
print(f'surface lifts: {int(((wph > 0) & (wph < 1)).sum())} nodes on a photo-zone ramp, {int((wph >= 1).sum())} inside, '
      f'{int((_dpk < 30).sum())} faded to the Peak Road; {n_gend} structure ends start at the ground road + 0.02 m, '
      f'{n_join} structure joins at the larger lift ({n_wide} bent > 120 deg left); lift {_lw.min():.3f}..{_lw.max():.3f} m')

# no road may be buried: sample every road along its centre and edges and lower the terrain
# triangle under each sample to 0.35 m below the road (vertices above the target take the
# drop in proportion to how far above it they are). Tunnels: where the terrain would cut
# through the tube (between road and roof + 1.5 m) the tube is uncovered instead (portals).
def road_samples(emask):
    a = XY[E[emask, 0]]; b = XY[E[emask, 1]]; za = Z[E[emask, 0]]; zb = Z[E[emask, 1]]
    d = b - a; L = np.linalg.norm(d, axis=1, keepdims=True) + 1e-6; nrm = np.c_[-d[:, 1], d[:, 0]] / L
    half = e_half[emask][:, None]
    P, Zs = [], []
    for tt in (0.0, 0.5):
        base = a + d * tt; zz = za + (zb - za) * tt
        for off in (-1.0, -0.5, 0.0, 0.5, 1.0):
            P.append(base + nrm * (half * off + np.sign(off) * 0.8)); Zs.append(zz)
    return np.vstack(P), np.concatenate(Zs)
def lower_to(px, pz, target, band_top=None, cap=None):
    global U
    ok, Vt, Wt = tri_of(px, pz)
    Uv = U[Vt]
    interp = (Uv * Wt).sum(-1)
    need = ok & (interp > target + 0.01)
    if band_top is not None: need &= interp < band_top
    if not need.any(): return
    Vt, Wt, Uv = Vt[need], Wt[need], Uv[need]
    exc = (interp[need] - target[need])
    above = np.maximum(0, Uv - target[need][:, None])
    dlt = above * (exc / np.maximum((Wt * above).sum(-1), 1e-6))[:, None]
    if cap is not None: dlt = np.minimum(dlt, cap)
    drop = np.zeros_like(U)
    np.maximum.at(drop, Vt.ravel(), dlt.ravel())
    U = U - drop
    print(f'  lowered {int((drop > 0).sum())} terrain vertices: >5 m {int((drop > 5).sum())}, >15 m {int((drop > 15).sum())}, max {drop.max():.1f} m')
# (the ground is no longer dug out under roads and tunnels: road_surface.py blends it to the
# roads and opens the tunnel mouths; digging on the 60 m grid left pits beside roads)
LOWER = os.environ.get('LOWER_TERRAIN') == '1'
P, Zs = road_samples(~is_tunnel)
if LOWER: lower_to(P[:, 0], P[:, 1], Zs - 0.35)
# Tunnels are drawn from the inside only (the game), so terrain above camera height inside the
# tube is invisible from there; only where the ground would show inside the tube (below 3.5 m
# over the road: portal mouths) is it cut down, twice at most (repeating digs deeper into the hill)
P, Zs = road_samples(is_tunnel)
if LOWER:
    for cap in (12.0, 8.0): lower_to(P[:, 0], P[:, 1], Zs - 0.35, band_top=Zs + 3.5, cap=cap)

# ---------------------------------------------------------------- route track (2 m samples, road heights)
rc = np.array(json.load(open('route.json'))['routes'][0]['geometry']['coordinates'])   # lon, lat
rw = to_world(rc[:, 1], rc[:, 0], 0.0)[:, :2]
# replace the last stretch (on Peak Road) by our Peak track so the finish matches it
dpk, ipk = peak_tree.query(rw)
join = int(np.argmax(dpk < 8.0))
start_on_peak = int(ipk[join])
route_xy = np.vstack([rw[:join], peak[start_on_peak:, :2]])
seg = np.linalg.norm(np.diff(route_xy, axis=0), axis=1)
keep = np.r_[True, seg > 0.3]; route_xy = route_xy[keep]
s = np.r_[0, np.cumsum(np.linalg.norm(np.diff(route_xy, axis=0), axis=1))]
t = np.linspace(0, s[-1], int(s[-1] // 2) + 1)
P2 = np.c_[np.interp(t, s, route_xy[:, 0]), np.interp(t, s, route_xy[:, 1])]
s_join = s[join] if join < len(s) else s[-1]
on_pk = t >= s_join
zpk = peak[np.minimum(peak_tree.query(P2)[1], len(peak) - 1), 2]
# heights: follow the road level continuously (at interchanges several levels lie within reach;
# take the road node closest to the previous height)
node_tree = cKDTree(XY)
cand = node_tree.query_ball_point(P2, r=6.0)
zr = np.zeros(len(P2)); prev = None
for k, cl in enumerate(cand):
    if on_pk[k]: z = zpk[k]
    elif cl:
        cl = np.array(cl); zs = Z[cl]
        if prev is None: z = zs[np.argmin(np.linalg.norm(XY[cl] - P2[k], axis=1))]
        else: z = zs[np.argmin(np.abs(zs - prev) + 0.05 * np.linalg.norm(XY[cl] - P2[k], axis=1))]
    else: z = prev if prev is not None else float(Z[node_tree.query(P2[k])[1]])
    zr[k] = z; prev = z
zr = np.where(on_pk, zpk, ndimage.gaussian_filter1d(zr, 2))
steps = []
acc = 0.0
for st in json.load(open('route.json'))['routes'][0]['legs'][0]['steps']:
    nm = st.get('name') or st.get('ref') or ''
    if nm and (not steps or steps[-1][1] != nm): steps.append([round(acc, 1), nm])
    acc += st['distance']
json.dump({'name': 'Shenzhen Bay -> The Peak', 'steps': steps, 'source': 'Route: OSRM / OpenStreetMap contributors (ODbL)',
           'origin': {'lat': ORIGIN[0], 'lon': ORIGIN[1]}, 'frame': 'world ENU metres [east, north, up]', 'step': 2.0,
           'points': [[round(a, 2), round(b, 2), round(c, 2)] for (a, b), c in zip(P2, zr)]},
          open(f'{OUT}/route_track.json', 'w', encoding='utf-8'), separators=(',', ':'), ensure_ascii=False)
print('route length km', round(t[-1] / 1000, 1), 'points', len(P2), 'joins Peak track at index', start_on_peak)

# ---------------------------------------------------------------- Binhai Ave time trial (eastbound)
# binhai_route.json: OSRM route through 9 points of the old Binhai track (lan's frame) with their
# bearings, so it stays on the eastbound carriageway. The old track was a separate OSM snapshot
# and ran up to 10 m off these roads; this one follows the corridor roads (same OSM ways).
if os.path.exists('binhai_route.json'):
    bj = json.load(open('binhai_route.json'))['routes'][0]
    bc = np.array(bj['geometry']['coordinates'])
    bw = to_world(bc[:, 1], bc[:, 0], 0.0)[:, :2]
    keep = np.r_[True, np.linalg.norm(np.diff(bw, axis=0), axis=1) > 0.3]; bw = bw[keep]
    sb = np.r_[0, np.cumsum(np.linalg.norm(np.diff(bw, axis=0), axis=1))]
    tb = np.linspace(0, sb[-1], int(sb[-1] // 2) + 1)
    PB = np.c_[np.interp(tb, sb, bw[:, 0]), np.interp(tb, sb, bw[:, 1])]
    candb = node_tree.query_ball_point(PB, r=6.0)
    zb = np.zeros(len(PB)); prev = None; nb_miss = 0
    for k, cl in enumerate(candb):
        if cl:
            cl = np.array(cl); zs = Z[cl]
            z = zs[np.argmin(np.linalg.norm(XY[cl] - PB[k], axis=1))] if prev is None else \
                zs[np.argmin(np.abs(zs - prev) + 0.05 * np.linalg.norm(XY[cl] - PB[k], axis=1))]
        else:
            nb_miss += 1; z = prev if prev is not None else float(Z[node_tree.query(PB[k])[1]])
        zb[k] = z; prev = z
    zb = ndimage.gaussian_filter1d(zb, 2)
    bsteps, accb = [], 0.0
    for leg in bj['legs']:
        for st in leg['steps']:
            nm = st.get('name') or st.get('ref') or ''
            if nm and (not bsteps or bsteps[-1][1] != nm): bsteps.append([round(accb, 1), nm])
            accb += st['distance']
    json.dump({'name': 'Binhai Avenue eastbound', 'steps': bsteps, 'source': 'Route: OSRM / OpenStreetMap contributors (ODbL)',
               'origin': {'lat': ORIGIN[0], 'lon': ORIGIN[1]}, 'frame': 'world ENU metres [east, north, up]', 'step': 2.0,
               'points': [[round(a, 2), round(b, 2), round(c, 2)] for (a, b), c in zip(PB, zb)]},
              open(f'{OUT}/binhai_track.json', 'w', encoding='utf-8'), separators=(',', ':'), ensure_ascii=False)
    print('Binhai track km', round(tb[-1] / 1000, 2), 'points', len(PB), 'without a road node within 6 m', nb_miss)

# ---------------------------------------------------------------- frames of the existing maps
def frame_of(lat, lon, h0):
    """Unity transform (position, forward, up) placing a local ENU frame (x=E, y=U, z=N) in the world."""
    Rl = enu_rot(lat, lon); Ol = ecef(lat, lon, h0)
    M = R @ Rl.T                     # local ENU vector -> world ENU vector
    Pm = np.array([[1, 0, 0], [0, 0, 1], [0, 1, 0]])   # (e, n, u) <-> (x, y, z) Unity swap
    Mu = Pm @ M @ Pm.T
    pos = ((Ol - O) @ R.T)[[0, 2, 1]]
    return {'pos': pos.round(3).tolist(), 'fwd': Mu[:, 2].round(9).tolist(), 'up': Mu[:, 1].round(9).tolist()}
world = {'origin': ORIGIN, 'geoid': GEOID_N,
         'peak': frame_of(HKO[0], HKO[1], 0.0),                    # PhotoTiles / NearScenery / Peak track (HK frame)
         'shenzhen': frame_of(22.525, 113.935, GEOID_N)}           # lan's city (sea level = 0 there)
# lan's game_data.json is not in ENU metres but in a cylindrical projection about its origin: x is
# 0.05 % and y 0.2 % shorter (9 m at the edge of the city). Fit lan's road lines to the same OSM
# roads in ENU (ICP, affine) and give the frame that scale, so lan's buildings line up with our roads.
LAN = os.environ.get('LAN_GAME_DATA', '')
if LAN:
    gd = json.load(open(LAN))
    pts_l = []
    for r in gd['roads']:
        if not r.get('p'): continue
        q = np.array(r['p'], float).reshape(-1, 2)
        for a, b in zip(q[:-1], q[1:]):
            k = max(1, int(np.linalg.norm(b - a) / 2)); pts_l.append(a + (b - a) * np.linspace(0, 1, k + 1)[:, None])
    lan_tree = cKDTree(np.vstack(pts_l)); lan_pts = np.vstack(pts_l)
    sz_ll = np.array([[p['lat'], p['lon']] for w in json.load(open('sz_osm.json'))['elements'] for p in w['geometry']])
    Rl = enu_rot(22.525, 113.935); Ol = ecef(22.525, 113.935, 0.0)
    Q = ((ecef(sz_ll[:, 0], sz_ll[:, 1], 0.0) - Ol) @ Rl.T)[:, :2]
    Q = Q[(np.abs(Q[:, 0]) < 9000) & (np.abs(Q[:, 1]) < 6000)]
    M = np.eye(2); t0 = np.zeros(2)
    for it in range(12):
        dd, ii = lan_tree.query(Q @ M.T + t0)
        ok = dd < (6 if it < 4 else 3)
        sol, *_ = np.linalg.lstsq(np.c_[Q[ok], np.ones(ok.sum())], lan_pts[ii[ok]], rcond=None)
        M = sol[:2].T; t0 = sol[2]
    Minv = np.linalg.inv(M)
    # lan -> ENU: enu = Minv (lan - t0); keep the scale (the rotation is ~0.004 deg) and the offset
    sc = [float(np.hypot(*Minv[:, 0])), 1.0, float(np.hypot(*Minv[:, 1]))]
    off = -(Minv @ t0)
    fr = world['shenzhen']
    fwd = np.array(fr['fwd']); up = np.array(fr['up']); right = np.cross(up, fwd)   # Unity right = Cross(up, forward)
    right = np.array([up[1] * fwd[2] - up[2] * fwd[1], up[2] * fwd[0] - up[0] * fwd[2], up[0] * fwd[1] - up[1] * fwd[0]])
    fr['pos'] = (np.array(fr['pos']) + right * off[0] + fwd * off[1]).round(3).tolist()
    fr['scale'] = [round(v, 6) for v in sc]
    print('lan frame fit: scale', fr['scale'], 'offset', off.round(2).tolist(), 'median residual %.2f m' % np.median(lan_tree.query(Q @ M.T + t0)[0]))
json.dump(world, open(f'{OUT}/world.json', 'w'), indent=1)

# ---------------------------------------------------------------- land cover (ESA WorldCover 2021, 10 m)
# Tints the terrain by what grows there (forest darker, grass lighter, built-up grey via the rock
# texture) and places trees on tree-covered land within 140 m of the roads (country parks,
# hillsides, parks). Tiles WC_N21E111.tif and WC_N21E114.tif from the AWS open-data bucket
# esa-worldcover (v200/2021/map), CC BY 4.0, (c) ESA WorldCover project 2021.
WCDIR = os.environ.get('WORLDCOVER', 'worldcover')
LC = None
LC_T, LC_L, LC_PX = 22.59, 113.835, 12000            # window top latitude, left longitude, pixels per degree
def wc_window(path, r0, r1, c0, c1):
    with tifffile.TiffFile(path) as tif:
        page = tif.pages[0]; tw, th = page.tilewidth, page.tilelength
        ntx = (page.imagewidth + tw - 1) // tw
        out = np.zeros((r1 - r0, c1 - c0), np.uint8); fh = tif.filehandle
        for ty in range(r0 // th, (r1 - 1) // th + 1):
            for tx in range(c0 // tw, (c1 - 1) // tw + 1):
                idx = ty * ntx + tx
                fh.seek(page.dataoffsets[idx]); tile, _, _ = page.decode(fh.read(page.databytecounts[idx]), idx)
                tile = np.asarray(tile).reshape(th, tw)
                y0, x0 = ty * th, tx * tw
                ya, yb = max(r0, y0), min(r1, y0 + th); xa, xb = max(c0, x0), min(c1, x0 + tw)
                out[ya - r0:yb - r0, xa - c0:xb - c0] = tile[ya - y0:yb - y0, xa - x0:xb - x0]
        return out
if os.path.exists(f'{WCDIR}/WC_N21E111.tif') and os.path.exists(f'{WCDIR}/WC_N21E114.tif'):
    r0_, r1_ = int((24 - LC_T) * LC_PX), int((24 - 22.18) * LC_PX)
    LC = np.hstack([wc_window(f'{WCDIR}/WC_N21E111.tif', r0_, r1_, int((LC_L - 111) * LC_PX), 3 * LC_PX),
                    wc_window(f'{WCDIR}/WC_N21E114.tif', r0_, r1_, 0, int((114.28 - 114) * LC_PX))])
    print('land cover window', LC.shape)
def lc_at(lat, lon):
    r = np.clip(((LC_T - np.asarray(lat)) * LC_PX).astype(int), 0, LC.shape[0] - 1)
    c = np.clip(((np.asarray(lon) - LC_L) * LC_PX).astype(int), 0, LC.shape[1] - 1)
    return LC[r, c]

# ---------------------------------------------------------------- terrain chunks + height grid
Ug = U.reshape(rows, cols)
gz_, gx_ = np.gradient(Ug, STEPM)
rock = np.clip((np.degrees(np.arctan(np.hypot(gx_, gz_))) - 26) / 14, 0, 1)
tint = np.clip(0.95 + 0.08 * ndimage.gaussian_filter(np.random.default_rng(1).normal(0, 1, Ug.shape), 2), 0.8, 1.1)
tint3 = np.repeat(tint[..., None], 3, axis=2)
if LC is not None:
    # class shares in a 7 x 7 pixel (~65 m) window around each terrain vertex, water left out
    TINTS = {10: (0.72, 0.88, 0.68), 95: (0.70, 0.85, 0.66), 20: (0.85, 0.95, 0.75), 30: (1.0, 1.05, 0.88),
             90: (0.92, 1.0, 0.86), 100: (0.95, 1.0, 0.9), 40: (1.05, 1.02, 0.80), 50: (0.92, 0.90, 0.88), 60: (1.05, 0.98, 0.85)}
    ROCKS = {50: 0.45, 60: 0.5}
    acc_t = np.zeros(Ug.shape + (3,)); acc_r = np.zeros(Ug.shape); acc_n = np.zeros(Ug.shape); acc_b = np.zeros(Ug.shape)
    for dy in range(-3, 4):
        for dx in range(-3, 4):
            cl = lc_at(glat + dy / LC_PX, glon + dx / LC_PX)
            acc_b += cl == 50
            for k_, col in TINTS.items():
                m_ = cl == k_
                acc_t[m_] += col; acc_r[m_] += ROCKS.get(k_, 0.0); acc_n[m_] += 1
    has = acc_n > 0
    # vertex colours stop at 1: scale the table so the lightest class (crop, grass) still fits
    tint3 = np.where(has[..., None], acc_t / np.maximum(acc_n, 1)[..., None] / 1.08 * tint[..., None], tint3)
    rock = np.clip(rock + np.where(has, acc_r / np.maximum(acc_n, 1), 0), 0, 1)

    # trees on tree-covered land near the roads (not on them, not in the sea or the Peak photomesh zone)
    # road samples every <= 2 m along each non-tunnel edge with the edge's half (nodes and edge
    # midpoints alone were up to 5 m apart on 10 m segments: 4 trees stood on carriageways, V15)
    ge = np.nonzero(~is_tunnel)[0]
    _ea = XY[E[ge, 0]]; _ed = XY[E[ge, 1]] - _ea
    _en = np.maximum(1, np.ceil(np.linalg.norm(_ed, axis=1) / 2.0).astype(int))
    _es = np.repeat(np.arange(len(ge)), _en + 1)
    _et = np.concatenate([np.linspace(0, 1, k + 1) for k in _en])
    samp = _ea[_es] + _ed[_es] * _et[:, None]; samp_h = e_half[ge][_es]; samp_hmax = float(samp_h.max())
    samp_tree = cKDTree(samp)
    rng = np.random.default_rng(42)
    PROB = {10: (0.22, 0.09), 95: (0.15, 0.06), 20: (0.05, 0.02), 30: (0.012, 0.005)}   # per 10 m pixel: within / beyond 70 m
    p_near = np.zeros(256); p_far = np.zeros(256)
    for k_, (a_, b_) in PROB.items(): p_near[k_] = a_; p_far[k_] = b_
    rows_lc, cols_lc = LC.shape
    TX, TZ, TH, TK = [], [], [], []
    for band in range(0, rows_lc, 512):                  # in bands, to keep memory small
        sub = LC[band:band + 512]
        rr, cc = np.nonzero(np.isin(sub, list(PROB)))
        if not len(rr): continue
        cls_ = sub[rr, cc]
        lat_ = LC_T - (band + rr + rng.random(len(rr))) / LC_PX; lon_ = LC_L + (cc + rng.random(len(cc))) / LC_PX
        w_ = to_world(lat_, lon_, 0.0)[:, :2]
        dd, ii = samp_tree.query(w_, distance_upper_bound=140.0)
        ok = np.isfinite(dd)
        # clear of every road, not only the nearest sample's (a narrow road's sample can be nearer
        # than a wide road's carriageway edge): the 16 nearest samples within the widest half + 3 m
        dk, ik = samp_tree.query(w_[ok], k=16, distance_upper_bound=samp_hmax + 3.0)
        ok[ok] &= ((dk > samp_h[np.minimum(ik, len(samp_h) - 1)] + 3.0) | ~np.isfinite(dk)).all(1)
        near = dd < 70
        p_ = np.where(near, p_near[cls_], p_far[cls_])
        ok &= rng.random(len(rr)) < p_
        if not ok.any(): continue
        TX.append(w_[ok, 0]); TZ.append(w_[ok, 1]); TK.append(cls_[ok])
    TX = np.concatenate(TX); TZ = np.concatenate(TZ); TK = np.concatenate(TK)
    # drop the sea, the Peak photomesh zone (it has its own trees) and anything off the grid
    ci = np.round((TX - X0) / STEPM).astype(int); ri = np.round((TZ - Z0) / STEPM).astype(int)
    inside = (ci >= 0) & (ri >= 0) & (ci < cols) & (ri < rows)
    keep = inside.copy()
    vk = ri[inside] * cols + ci[inside]
    keep[inside] = (~sea_f[vk]) & (~photo_zone[vk])
    TX, TZ, TK = TX[keep], TZ[keep], TK[keep]
    if len(TX) > 190000:
        sel = rng.choice(len(TX), 190000, replace=False); TX, TZ, TK = TX[sel], TZ[sel], TK[sel]
    TH = np.where(TK == 10, rng.uniform(7, 14, len(TK)), np.where(TK == 95, rng.uniform(4, 7, len(TK)),
                  np.where(TK == 20, rng.uniform(3, 6, len(TK)), rng.uniform(6, 10, len(TK)))))
    with open(f'{OUT}/trees.bytes', 'wb') as f:
        f.write(struct.pack('<4sI', b'TRE1', len(TX)))
        rec = np.zeros(len(TX), dtype=[('x', '<f4'), ('z', '<f4'), ('h', '<u2'), ('seed', 'u1'), ('rot', 'u1')])
        rec['x'] = TX; rec['z'] = TZ; rec['h'] = np.round(TH * 100).astype(np.uint16)
        rec['seed'] = rng.integers(0, 256, len(TX)); rec['rot'] = rng.integers(0, 256, len(TX))
        f.write(rec.tobytes())
    print('forest trees', len(TX), {int(k): int((TK == k).sum()) for k in np.unique(TK)})
deep = (sea & (Ug <= (U_ell + GEOID_N - 5.99))).reshape(rows, cols)   # untouched seabed: hidden by the sea
# ---------------------------------------------------------------- ground + road surface (road_surface.py)
SURF = None
if os.environ.get('SURFACE', '1') == '1':
    import road_surface
    built_share = (acc_b / 49.0) if LC is not None else np.zeros((rows, cols))
    fr_ = world['shenzhen']; pos_ = np.array(fr_['pos']); fw_ = np.array(fr_['fwd']); up_ = np.array(fr_['up'])
    rt_ = np.array([up_[1] * fw_[2] - up_[2] * fw_[1], up_[2] * fw_[0] - up_[0] * fw_[2], up_[0] * fw_[1] - up_[1] * fw_[0]])
    sc_ = fr_.get('scale', [1, 1, 1])
    lan_bb = json.load(open(LAN))['bbox'] if LAN else None
    def in_city(x, z):
        if lan_bb is None: return np.zeros(np.shape(x), bool)
        dx = np.asarray(x) - pos_[0]; dz = np.asarray(z) - pos_[2]
        lx = (dx * rt_[0] + dz * rt_[2]) / sc_[0]; lz = (dx * fw_[0] + dz * fw_[2]) / sc_[2]
        return (lx > lan_bb[0]) & (lx < lan_bb[2]) & (lz > lan_bb[1]) & (lz < lan_bb[3])
    def urban_share(x, z):
        c = np.clip(np.round((np.asarray(x) - X0) / STEPM).astype(int), 0, cols - 1); r = np.clip(np.round((np.asarray(z) - Z0) / STEPM).astype(int), 0, rows - 1)
        return built_share[r, c]
    bb_env = os.environ.get('SURFACE_BBOX')
    SURF = road_surface.build(dict(OUT=OUT, roads=road_list, XY=XY, Z=Z, lifts=WL, halfs=HW, X0=X0, Z0=Z0, STEPM=STEPM, rows=rows, cols=cols,
                                   U=U, sea=sea_f, photo_zone=photo_zone, tint3=tint3, rock=rock, geoid=GEOID_N,
                                   in_city=in_city, urban_share=urban_share,
                                   in_shenzhen=lambda x, z: z > 12500 or (x < -6000 and z > 5200),   # incl. Shekou/Sea World
                                   bbox=[float(v) for v in bb_env.split(',')] if bb_env else None))

# ---------------------------------------------------------------- Hong Kong buildings (OSM footprints)
# hk_buildings_osm.json: Overpass way["building"](around:320, <route points south of the Shenzhen
# Bay Bridge mid-span>); out geom. Heights from height / building:levels (x 3.2 m + 1.5); untagged
# ones by type and footprint, from the medians of the tagged buildings here (houses 3 levels,
# apartments 20, 250-1000 m2 footprints ~20). (The Copernicus surface model gave ~11 m for
# 60-200 m towers, so it is not used.) The Peak photomesh zone and Shenzhen (lan's city) are skipped.
def bld_levels(t, area, rnd):
    bt = t.get('building', 'yes')
    if bt == 'house' or bt == 'detached': return 3
    if bt in ('apartments',): return 20 if area >= 250 else 8
    if bt == 'residential': return 15 if area >= 250 else 5
    if bt in ('industrial', 'warehouse'): return 8
    if bt in ('commercial', 'retail', 'office'): return 13
    if bt in ('school', 'college', 'university', 'hospital'): return 6
    if area < 120: return 3
    if area < 250: return 8
    if area < 1000: return 15
    if area < 2000: return 8
    return 4
nbld = 0
bfiles = [f for f in ('hk_buildings_osm.json', 'hki_buildings_osm.json') if os.path.exists(f)]   # route band, Hong Kong Island
if bfiles:
    rngb = np.random.default_rng(7)
    out_b = []
    bways = {}
    for f_ in bfiles:
        for w in json.load(open(f_))['elements']: bways[w['id']] = w
    border = sorted(bways.values(), key=lambda w: w['id']); n_existing_b = len(border)
    n_kl_b = n_existing_b
    if os.path.exists('kl_buildings_osm.json'):   # Kowloon appended: existing order = photo indices, must not move
        knew = {}
        for w in json.load(open('kl_buildings_osm.json'))['elements']:
            if w['id'] not in bways: knew[w['id']] = w
        border += sorted(knew.values(), key=lambda w: w['id'])
        n_kl_b = len(border)
        print('Kowloon buildings appended:', len(knew))
    if os.path.exists('tm_buildings_osm.json'):   # Tuen Mun appended after Kowloon, same rule
        tnew = {}; seen_b = {q['id'] for q in border}
        for w in json.load(open('tm_buildings_osm.json'))['elements']:
            if w['id'] not in seen_b: tnew[w['id']] = w
        border += sorted(tnew.values(), key=lambda w: w['id'])
        print('Tuen Mun buildings appended:', len(tnew))
    for bi_, w in enumerate(border):
        t = w.get('tags', {}); g = w.get('geometry')
        if not g or len(g) < 4 or t.get('building') in ('roof', 'no', 'construction'): continue
        llb = np.array([[p['lat'], p['lon']] for p in g])
        if np.allclose(llb[0], llb[-1]): llb = llb[:-1]
        if len(llb) < 3: continue
        xy = to_world(llb[:, 0], llb[:, 1], 0.0)[:, :2]
        c = xy.mean(0)
        if c[1] > 12500 or (c[0] < -6000 and c[1] > 5200): continue          # Shenzhen side: lan's city (incl. Shekou)
        ci_, ri_ = int(round((c[0] - X0) / STEPM)), int(round((c[1] - Z0) / STEPM))
        if not (0 <= ci_ < cols and 0 <= ri_ < rows): continue
        if photo_zone[ri_ * cols + ci_] or sea_f[ri_ * cols + ci_]: continue
        area = abs(np.dot(xy[:, 0], np.roll(xy[:, 1], -1)) - np.dot(xy[:, 1], np.roll(xy[:, 0], -1))) / 2
        if area < 15 or len(xy) > 400: continue
        hgt_ = None
        try: hgt_ = float(str(t.get('height', '')).replace('m', '').split(';')[0])
        except ValueError: pass
        if not hgt_:
            try: lv = float(str(t.get('building:levels', '')).split(';')[0])
            except ValueError: lv = 0
            if not lv: lv = bld_levels(t, area, rngb) * rngb.uniform(0.8, 1.25)
            hgt_ = max(1.0, lv) * 3.2 + 1.5
        hgt_ = float(np.clip(hgt_, 3.0, 320.0))
        bt = t.get('building', 'yes')
        kind = 1 if hgt_ < 14 else (2 if bt in ('industrial', 'warehouse', 'commercial', 'retail', 'office') else (3 if hgt_ > 90 and rngb.random() < 0.25 else 0))
        out_b.append((xy.astype(np.float32), hgt_, kind, 2 if bi_ >= n_kl_b else 1 if bi_ >= n_existing_b else 0))   # 4th: bake generation tier
    # buildings a road runs through (podiums over roads, elevated walkways, OSM errors) are dropped:
    # the car would hit them while on the road
    def pip(poly, P):
        x_, y_ = P[:, 0], P[:, 1]; ins = np.zeros(len(P), bool); j = len(poly) - 1
        for i in range(len(poly)):
            xi, yi = poly[i]; xj, yj = poly[j]
            ins ^= ((yi > y_) != (yj > y_)) & (x_ < (xj - xi) * (y_ - yi) / (yj - yi + 1e-12) + xi)
            j = i
        return ins
    # Existing buildings are only checked against roads of their own bake
    # generation or earlier: a newer road crossing one must not drop it, or
    # every photo_buildings index after it shifts by one (seen in the first
    # Kowloon bake; same for Kowloon buildings vs Tuen Mun roads).
    def road_samples(max_tier):
        rs = []
        for r in road_list:
            if r['tunnel'] or r.get('tier', 0) > max_tier: continue
            q = XY[r['nodes']]
            if q[:, 1].max() > 12500: continue
            for a_, b_ in zip(q[:-1], q[1:]):
                k = max(1, int(np.linalg.norm(b_ - a_) / 2.0))
                rs.append(a_ + (b_ - a_) * np.linspace(0, 1, k + 1)[:-1, None])
        return np.vstack(rs)
    rs_tier = [road_samples(t_) for t_ in (0, 1, 2)]; rtree_tier = [cKDTree(rs) for rs in rs_tier]
    kept = []
    for xy, hgt_, kind, tier_ in out_b:
        rs, rtree = rs_tier[tier_], rtree_tier[tier_]
        c = xy.mean(0); rad = float(np.max(np.linalg.norm(xy - c, axis=1)))
        idx = rtree.query_ball_point(c, rad + 0.5)
        if idx and pip(xy, rs[idx]).any(): continue
        kept.append((xy, hgt_, kind))
    print('Hong Kong buildings crossed by a road (dropped):', len(out_b) - len(kept))
    out_b = kept
    # footprints for the photomesh building bake (bake_buildings.mjs), with the game's ground
    # height under each building (lowest terrain point of the footprint, as CorridorWorld)
    # The footprints go to the bake in the Hong Kong frame (the photomesh's frame: ENU at the Peak
    # Road origin, x east, y up, z north), with 'base' = the photomesh's ground under the building
    # (LandsD DTM - 4.1 m, as calibrated) and 'shift' = how far to move the photomesh building
    # vertically so it stands on the game's terrain (lowest terrain point of the footprint).
    Rh_w = enu_rot(*HKO); Oh_w = ecef(HKO[0], HKO[1], 0.0)
    def world_to_hk(e, n, u):
        X = np.stack([e, n, u], -1) @ R + O                    # world ENU -> ECEF
        return (X - Oh_w) @ Rh_w.T                              # -> HK ENU (e, n, u)
    bb_list = []
    for bi, (xy, hgt_, kind) in enumerate(out_b):
        if SURF: g_ = float(SURF['ground'](xy[:, 0], xy[:, 1]).min())         # game ground (physics raster), world up
        else:
            ok_, Vt_, Wt_ = tri_of(xy[:, 0].astype(float), xy[:, 1].astype(float))
            g_ = float(((U[Vt_] * Wt_).sum(-1)).min())
        la_, lo_ = world_to_ll(xy[:, 0].astype(float), xy[:, 1].astype(float))
        hb = float(np.nanmin(ground_h(la_, lo_)))                            # photomesh ground, ellipsoidal
        c_ = xy.mean(0); lac, loc_ = world_to_ll(np.array([c_[0]]), np.array([c_[1]]))
        up_pm = float(to_world(lac, loc_, np.array([hb]))[0, 2])            # ... as world up
        hk = world_to_hk(xy[:, 0].astype(float), xy[:, 1].astype(float), np.full(len(xy), g_))
        base_hk = float(world_to_hk(np.array([c_[0]]), np.array([c_[1]]), np.array([up_pm]))[0, 2])
        bb_list.append({'id': bi, 'h': round(hgt_, 1), 'base': round(base_hk, 2), 'shift': round(g_ - up_pm, 2),
                        'p': np.round(hk[:, [0, 1]], 2).tolist()})
    json.dump({'frame': 'HK ENU (x east, z north)', 'buildings': bb_list}, open(f'{OUT}/buildings_bake.json', 'w'), separators=(',', ':'))
    sh = np.array([b_['shift'] for b_ in bb_list])
    print('photomesh -> game ground shift: median %.2f m, p5 %.2f, p95 %.2f' % (np.median(sh), *np.percentile(sh, [5, 95])))
    # buildings the photomesh bake covered (photo_buildings.json from bake_buildings.mjs): flag 1,
    # the game draws only a low plinth for them (the photomesh shows the building)
    # photo_buildings.json (bake_buildings.mjs): buildings with a photomesh model, and per building
    # the height measured on it and the median wall and roof colours of its photo texture
    covered, binfo = set(), {}
    if os.path.exists('photo_buildings.json'):
        pj = json.load(open('photo_buildings.json')); covered = set(pj['covered']); binfo = {int(k): v for k, v in pj.get('info', {}).items()}
    nmeas = 0
    with open(f'{OUT}/buildings.bytes', 'wb') as f:
        # "BLD2" | n | per building: u16 points, u8 kind, u8 photo, f32 height, u8 wall rgb, u8 roof rgb
        # (0, 0, 0 = unknown), 2 pad bytes, points x f32 z f32
        f.write(struct.pack('<4sI', b'BLD2', len(out_b)))
        for bi, (xy, hgt_, kind) in enumerate(out_b):
            wall = roof = (0, 0, 0)
            if bi in binfo:
                v_ = binfo[bi]
                if 3.0 <= v_[0] <= 330.0: hgt_ = v_[0]; nmeas += 1
                if v_[1] >= 0: wall = tuple(int(max(1, min(255, c))) for c in v_[1:4])
                if v_[4] >= 0: roof = tuple(int(max(1, min(255, c))) for c in v_[4:7])
            f.write(struct.pack('<HBBf6B2x', len(xy), kind, 1 if bi in covered else 0, hgt_, *wall, *roof)); f.write(xy.tobytes())
    print('buildings with a photomesh model:', len(covered), '- measured heights:', nmeas)
    nbld = len(out_b)
    print('Hong Kong buildings', nbld, 'kinds', np.bincount([k for _, _, k in out_b]).tolist())

# ---------------------------------------------------------------- write roads.bytes
# "RDS2" | u32 roads | per road: u8 class, u8 lanes, u8 sidewalk dm, u8 flags, f32 width, u32 points,
# f32 xyz[points] (x east, y up, z north). y is the road surface the car drives on and the asphalt
# shows: node height + the surface lift above (WL; the Peak Road + 0.15 m). The game adds no lift to
# RDS2 data (RDS1 held the node heights, and the game added a lift per segment by its own rules).
# After the last road: "HWD1" | u32 points | f32 half width per point of every road in file order
# (HW: the drawn half width, tapered along ways joined end to end; else width / 2). Readers that stop
# after n roads ignore it; without it the half is width / 2 everywhere.
with open(f'{OUT}/roads.bytes', 'wb') as f:
    f.write(struct.pack('<4sI', b'RDS2', len(road_list) + 1))
    for ri, r in enumerate(road_list):
        # byte 2 = sidewalk width in decimetres (road_surface.py), flag 32 = expressway (guardrails)
        flags = (1 if r['bridge'] else 0) | (2 if r['tunnel'] else 0) | (4 if r['oneway'] else 0) | (8 if r['link'] else 0) \
                | (32 if SURF and SURF['expressway'][ri] else 0)
        swd = int(round(SURF['sidewalk'][ri] * 10)) if SURF else 0
        pts = r['nodes']
        f.write(struct.pack('<BBBBfI', r['class'], r['lanes'], swd, flags, r['w'], len(pts)))
        f.write(np.c_[XY[pts, 0], Z[pts] + WL[ri], XY[pts, 1]].astype(np.float32).tobytes())
    # our Peak Road: 7.6 m two-way + kerbs, heights from the photomesh profile + its lift; flag 16:
    # the game draws it with the Peak Road map's own road, guardrails and lamps
    pp = peak[::2]
    f.write(struct.pack('<BBbBfI', 3, 2, 0, 16, 2 * (3.8 + 0.45), len(pp)))
    f.write(np.c_[pp[:, 0], pp[:, 2] + PEAK_LIFT, pp[:, 1]].astype(np.float32).tobytes())
    # HWD1 trailer: the half width per point of every road in file order (HW, tapered where ways
    # join end to end; the Peak Road its width / 2)
    hwd = np.concatenate(HW + [np.full(len(pp), 3.8 + 0.45)]).astype(np.float32)
    f.write(struct.pack('<4sI', b'HWD1', len(hwd))); f.write(hwd.tobytes())
print('roads written')


CH = 96
k = 0
for cy in range(0, rows - 1, CH) if not SURF else []:
    for cx in range(0, cols - 1, CH):
        ys, xs = slice(cy, min(rows, cy + CH + 1)), slice(cx, min(cols, cx + CH + 1))
        dp = deep[ys, xs]; ny, nx = dp.shape
        cell = ~(dp[:-1, :-1] & dp[1:, :-1] & dp[:-1, 1:] & dp[1:, 1:])
        if not cell.any(): continue
        rr, cc = np.nonzero(cell)
        vid = -np.ones((ny, nx), int); need = np.zeros((ny, nx), bool)
        for dy in (0, 1):
            for dx in (0, 1): need[rr + dy, cc + dx] = True
        vy, vx = np.nonzero(need); vid[vy, vx] = np.arange(len(vy))
        Vw = np.c_[GX[ys, xs][vy, vx], Ug[ys, xs][vy, vx], GZ[ys, xs][vy, vx]]
        tt = tint3[ys, xs][vy, vx]
        col = np.c_[tt * 255, rock[ys, xs][vy, vx] * 255].clip(0, 255).astype(np.uint8)
        # rows run south -> north: a = (r, c), n = (r+1, c) north, e = (r, c+1) east; up-facing in
        # Unity is Cross(n - a, e - a) = Cross(+z, +x) = +y; diagonal n -> e (as tri_of)
        a = vid[rr, cc]; nn = vid[rr + 1, cc]; ee = vid[rr, cc + 1]; ne = vid[rr + 1, cc + 1]
        tri = np.c_[a, nn, ee, nn, ne, ee].reshape(-1, 3).astype(np.uint32)
        with open(f'{OUT}/terrain_{k:02d}.bytes', 'wb') as f:
            f.write(struct.pack('<4sII', b'TER1', len(Vw), len(tri) * 3))
            f.write(Vw.astype(np.float32).tobytes())
            f.write(col.tobytes()); f.write(tri.tobytes())
        k += 1
print('terrain chunks', k)
mask = np.where(sea_f, 1, np.where(photo_zone, 2, 0)).astype(np.uint8)
with open(f'{OUT}/heightgrid.bytes', 'wb') as f:
    # regular grid in world metres, rows south -> north; heights = world up of the terrain mesh;
    # mask 0 land, 1 sea, 2 photomesh zone (no off-road driving)
    f.write(struct.pack('<4sII3f', b'HGT2', rows, cols, X0, Z0, STEPM))
    f.write(U.astype(np.float32).tobytes()); f.write(mask.tobytes())
np.savez_compressed(f'{OUT}/debug.npz', U=U, mask=mask, rows=rows, cols=cols, XY=XY, Z=Z, E=E, is_struct=is_struct,
                    is_bridge=is_bridge, is_tunnel=is_tunnel, route=np.c_[P2, zr])
print('done')

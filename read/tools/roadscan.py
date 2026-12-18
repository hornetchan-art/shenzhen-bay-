"""Road scanner: every road-bug kind of .agents/tasks/road-fix/bugs.md section 1, offline, on a
corridor_build.py output folder (before gzip). Heights are what the game's road query returns
(CorridorWorld.Query, mirrored by corridor_check.query: segment polyline + lift), so the physics is
always the current mirror.
    python roadscan.py OUT [--track route_track.json] [--json PATH] [--base PATH] [--route-only] [--names roadinfo.json]
Route (OUT/<track>):
  2 m drive with ProbeRoute's rules: misses, steps > 1 m, largest |dy| with s, roads and local grade
  130 km/h frames: steps > 0.10 m with the slope removed (stepscan), height jerk RMS and the worst
  200 m windows (jerkscan), frames with |2nd difference| > 40 mm (jerkpeaks); for route_track.json
  the smoke-probe replica; drawn asphalt vs the car; bridge points with ground above the deck underside
Network (skipped with --route-only):
  A junctions   ground roads overlapping at grade (|dh| < 3 m): worst height mismatch per pair
  B drawn       drawn asphalt under 2 m ground samples vs the road height (cause profile/junction/stacked)
  level         edge samples inside another ground carriageway 1.5-12 m above/below (one surface
                cannot show both levels), and the drawn mismatch there
  D lift steps  bridge/tunnel way ends meeting ground ways: height step (query heights)
  E wedge gaps  bridge/tunnel ways joined end to end at an angle (square ribbon ends); for RDS2 data
                also the joins the game leaves square (CorridorWorld.JoinContinuations conditions)
  F markings    lane-marking vertices (details_*.bytes) vs the asphalt under them
  G holes       ground samples with no drawn surface
  decks/tubes   drawn surface above a bridge deck's underside / inside a tunnel tube, away from the ends
  kinks         grade change at single polyline nodes; mesh budget (SmokeTest.MemoryReport's count)
  P piers       pier footprints in other roads' carriageways, old and new placement rule (FEAT-007)
  W joins       drawn width step where two ways join end to end (HWD1 halves vs way widths), lateral slope
                of the tapers along chains of such ways (FEAT-008)
  K edges       ground-road edge that stops the car at 10/30/60/130 km/h, old and new edge rule (FEAT-008)
  L lamps       street lamps clipping through other geometry, old and new skip rules (FEAT-009)
  X data        data anomalies (NaN, duplicates, widths, grades, buildings/trees/rails on roads, flooded
                roads, grass on roads) and decks over a lower road running along under them (FEAT-010;
                the parallel check needs --names for the OSM layers)
  J interchanges (interchange.py, road-fix-2): J1 bridge parapets / tunnel sides inside another road's
                carriageway (same level < 0.5 m, near 0.5-2.5 m; J1c passable for the car), J2 drivable
                caps with nothing drawn, J3 deck ribbons overlapping at the same level, J4 width notches
                at merge/diverge ends, J5 steps between overlapping decks, J6 deck slabs just above
                another road; route lists within 15 m of the --track line, _binhai keys for binhai_track.
                Each with the game's new rules next to it (interchange.Rules, FEAT-002; keys *_new_*):
                barriers drawn / not drawn, drawn ones inside another carriageway (0) or passable (0),
                route road changes across a drawn barrier (0), cap aprons, J2/J4 left, J3 drawn heights,
                and the CorridorWorld log line values (barrier km, aprons, vertices drawn lower)
Half widths: roads.bytes may end in an HWD1 trailer (half width per point, tapered where ways join end to
end). The route drive uses corridor_check.query (the half at t, as the game). The network checks A, level,
B/G and P test carriageways at cc.SH (the larger of a segment's two end halves) as before; K uses the half at t.
--json writes every headline number; --base PATH prints 'name: before -> after' for every number in both.
"""
import sys, os, json, struct, time, argparse, importlib.util, numpy as np
from collections import defaultdict

ap = argparse.ArgumentParser()
ap.add_argument('out'); ap.add_argument('--track', default='route_track.json'); ap.add_argument('--json')
ap.add_argument('--base'); ap.add_argument('--route-only', action='store_true'); ap.add_argument('--names')
A_ = ap.parse_args()
OUT = A_.out
CC = os.path.join(os.path.dirname(os.path.abspath(__file__)), '../../hk-race/tools/unity_bake/corridor_check.py')
spec = importlib.util.spec_from_file_location('cc', CC)
cc = importlib.util.module_from_spec(spec); sys.argv = [sys.argv[0], OUT]; spec.loader.exec_module(cc)
t0 = time.time()
RES = {}                                   # headline numbers (--json, --base)
def put(k, v): RES[k] = round(float(v), 4) if isinstance(v, (float, np.floating)) else int(v)

RI = json.load(open(A_.names, encoding='utf-8')) if A_.names else None
def rname(w):
    w = int(w)
    if w < 0: return '-'
    if RI is None: return str(w)
    if w >= len(RI): return f'{w} Peak Road'
    r = RI[w]; return f'{w} {(r["name"] or r["en"] or r["hw"])[:24]}'

# ---------------------------------------------------------------- roads.bytes (D, E, kinks, ends)
b = open(f'{OUT}/roads.bytes', 'rb').read()
MAGIC = b[:4]
assert MAGIC in (b'RDS1', b'RDS2'), f'unknown roads.bytes magic {MAGIC!r}'   # RDS2: y includes the lift
n = struct.unpack_from('<I', b, 4)[0]; o = 8
ROADS = []; SWR = []; LANES = []           # SWR: sidewalk width per road (byte 2, decimetres); LANES: byte 1
for w in range(n):
    cls, lanes, sw, flags, width, npt = struct.unpack_from('<BBBBfI', b, o); o += 12
    p = np.frombuffer(b, np.float32, npt * 3, o).reshape(-1, 3).astype(np.float64); o += npt * 12
    ROADS.append((cls, flags, width, p)); SWR.append(sw / 10.0); LANES.append(lanes)
SWR = np.array(SWR)
# HWD1 trailer: the half width per point (corridor_build.py, tapered where ways join end to end);
# without it width / 2 (cc.SHA / cc.SHB hold the same per segment)
HWD1 = len(b) >= o + 8 and b[o:o + 4] == b'HWD1' and struct.unpack_from('<I', b, o + 4)[0] == sum(len(r[3]) for r in ROADS)
HWP = []
if HWD1:
    o += 8
    for r_ in ROADS: HWP.append(np.frombuffer(b, np.float32, len(r_[3]), o).astype(np.float64)); o += 4 * len(r_[3])
else: HWP = [np.full(len(r_[3]), r_[2] / 2) for r_ in ROADS]
PEAK = n - 1                               # the last road is our Peak Road (the game draws it itself)
FL = np.array([r[1] for r in ROADS])
seg_of_road = defaultdict(list)
for k, w in enumerate(cc.SR): seg_of_road[int(w)].append(k)
print(f'{OUT}: {MAGIC.decode()} {n} roads, {len(cc.SA)} segments, half widths per point (HWD1) {"yes" if HWD1 else "no"}')

# srf: height of the baked surface (surface_XX_YY.bytes, SRF1) under points; submeshes 0 ground,
# 1 ground (lan's city), 2 asphalt, 3 sidewalk, 4 kerbs/headwalls (vertical: skipped)
BIN = 8.0
class Chunk:
    def __init__(self, path):
        b = open(path, 'rb').read()
        nsub = struct.unpack_from('<I', b, 4)[0]; self.ox, self.oz = struct.unpack_from('<2f', b, 8)
        o = 16; V, T, K = [], [], []; base = 0
        for q in range(nsub):
            nv, ni, hc, hu, _ = struct.unpack_from('<IIBBH', b, o); o += 12
            v = np.frombuffer(b, np.float32, nv * 3, o).reshape(-1, 3).astype(np.float64); o += nv * 12
            if hc: o += nv * 4
            if hu: o += nv * 8
            t = np.frombuffer(b, np.uint32, ni, o).reshape(-1, 3).astype(np.int64); o += ni * 4
            if q == 4 or ni == 0: continue
            V.append(v); T.append(t + base); K.append(np.full(len(t), q)); base += nv
        self.n = 0
        if not V: return
        self.V = np.vstack(V); self.T = np.vstack(T); self.K = np.concatenate(K); self.n = len(self.T)
        A = self.V[self.T[:, 0]][:, [0, 2]]; B = self.V[self.T[:, 1]][:, [0, 2]]; C = self.V[self.T[:, 2]][:, [0, 2]]
        self.A, self.B, self.C = A, B, C
        self.hA = self.V[self.T[:, 0], 1]; self.hB = self.V[self.T[:, 1], 1]; self.hC = self.V[self.T[:, 2], 1]
        mn = np.minimum(np.minimum(A, B), C); mx = np.maximum(np.maximum(A, B), C)
        i0 = np.floor((mn[:, 0] - self.ox) / BIN).astype(int); i1 = np.floor((mx[:, 0] - self.ox) / BIN).astype(int)
        j0 = np.floor((mn[:, 1] - self.oz) / BIN).astype(int); j1 = np.floor((mx[:, 1] - self.oz) / BIN).astype(int)
        nb = int(np.ceil(960 / BIN)) + 2; self.nb = nb
        ids, keys = [], []
        small = (i1 - i0 < 8) & (j1 - j0 < 8)                # binned 8 x 8 at most; the rest one by one
        for t in np.nonzero(~small)[0]:
            for i in range(i0[t], i1[t] + 1):
                for j in range(j0[t], j1[t] + 1): ids.append(t); keys.append((i + 1) * nb + (j + 1))
        ts = np.nonzero(small)[0]
        for di in range(8):
            for dj in range(8):
                m = (i0[ts] + di <= i1[ts]) & (j0[ts] + dj <= j1[ts]); tt = ts[m]
                ids.extend(tt.tolist()); keys.extend(((i0[tt] + di + 1) * nb + (j0[tt] + dj + 1)).tolist())
        ids = np.array(ids); keys = np.array(keys)
        o_ = np.argsort(keys, kind='stable'); self.bid = ids[o_]; self.bkey = keys[o_]

    def heights(self, P):
        out = [[] for _ in range(len(P))]
        if self.n == 0: return out
        i = np.floor((P[:, 0] - self.ox) / BIN).astype(int) + 1; j = np.floor((P[:, 1] - self.oz) / BIN).astype(int) + 1
        key = i * self.nb + j
        lo = np.searchsorted(self.bkey, key, 'left'); hi = np.searchsorted(self.bkey, key, 'right')
        for k in range(len(P)):
            if lo[k] == hi[k]: continue
            t = self.bid[lo[k]:hi[k]]; p = P[k]
            a = self.A[t]; v0 = self.B[t] - a; v1 = self.C[t] - a; v2 = p - a
            den = v0[:, 0] * v1[:, 1] - v1[:, 0] * v0[:, 1]
            ok = np.abs(den) > 1e-12; den = np.where(ok, den, 1)
            u = (v2[:, 0] * v1[:, 1] - v1[:, 0] * v2[:, 1]) / den
            w = (v0[:, 0] * v2[:, 1] - v2[:, 0] * v0[:, 1]) / den
            inside = ok & (u >= -1e-7) & (w >= -1e-7) & (u + w <= 1 + 1e-7)
            for q in np.nonzero(inside)[0]:
                tq = t[q]
                out[k].append((int(self.K[tq]), float(self.hA[tq] * (1 - u[q] - w[q]) + self.hB[tq] * u[q] + self.hC[tq] * w[q])))
        return out

class Surface:
    def __init__(self, OUT):
        self.OUT = OUT
        idx = json.load(open(f'{OUT}/surface_index.json'))
        self.ch = idx['chunk']; self.x0 = idx['x0']; self.z0 = idx['z0']
        self.have = {tuple(k) for k in idx['surface']}; self.cache = {}
    def chunk(self, ck):
        if ck not in self.cache:
            path = f'{self.OUT}/surface_{ck[0]:02d}_{ck[1]:02d}.bytes'
            self.cache[ck] = Chunk(path) if ck in self.have and os.path.exists(path) else None
        return self.cache[ck]
    def heights(self, P):
        P = np.asarray(P, float)
        cx = np.floor((P[:, 0] - self.x0) / self.ch).astype(int); cz = np.floor((P[:, 1] - self.z0) / self.ch).astype(int)
        out = [[] for _ in range(len(P))]; keys = cx * 1000 + cz
        for key in np.unique(keys):
            sel = np.nonzero(keys == key)[0]
            c = self.chunk((int(key // 1000), int(key % 1000)))
            if c is None: continue
            for k, r in zip(sel, c.heights(P[sel])): out[k] = r
        return out

HAVE_SURF = os.path.exists(f'{OUT}/surface_index.json')
SURF = Surface(OUT) if HAVE_SURF else None
def nearest_drawn(hs, h):
    """the drawn layer closest to height h (asphalt first: stacked ground under a bridge etc.)"""
    asph = [x for k, x in hs if k == 2] or [x for k, x in hs]
    return min(asph, key=lambda x: abs(x - h))

# ================================================================ route
r = json.load(open(f'{OUT}/{A_.track}', encoding='utf-8')); P = np.array(r['points']); steps = r['steps']
def name_at(x):
    nm = ''
    for s0, n0 in steps:
        if s0 <= x: nm = n0
    return nm
print(f'\n== route {A_.track}: {len(P)} points (2 m)')
# 2 m drive, ProbeRoute / corridor_check rules
yy = P[0, 2]; st = False; lost = 0; road = -1; rec = []; miss = 0; big = 0
H2 = np.full(len(P), np.nan); ST2 = np.zeros(len(P), bool); RD2 = np.full(len(P), -1)
for i in range(len(P)):
    q = cc.query(P[i, :2], yy, st, 2.5, road)
    if q is None and st: q = cc.query(P[i, :2], yy, True, 6.5, road)
    if q is None:
        miss += 1; lost += 1
        if lost > 25: yy = P[i, 2]; lost = 0
        continue
    lost = 0
    if abs(q[0] - yy) > 1.0: big += 1
    rec.append((abs(q[0] - yy), q[0] - yy, i, road, q[2], st, q[1]))
    yy, st, road = q; H2[i] = yy; ST2[i] = st; RD2[i] = road
rec.sort(reverse=True)
print(f'2 m drive: misses {miss}, steps > 1 m {big}; largest steps:')
put('route_misses', miss); put('route_steps_gt1m', big)
seen = []
for a, dy, i, r0, r1, s0, s1 in rec:
    if any(abs(i - j) < 10 for j in seen): continue
    if not seen: put('route_largest_step_m', a); put('route_largest_step_s', i * 2)
    seen.append(i)
    g = (P[min(i + 5, len(P) - 1), 2] - P[max(i - 5, 0), 2]) / 20.0      # local grade: a real step or a steep slope
    print(f'  s={i*2:6d} m dy={dy:+.2f} (grade {g*100:+.1f} %, {g*2:+.2f} m per 2 m) road {rname(r0)} -> {rname(r1)} '
          f'struct {int(s0)}->{int(s1)} x={P[i,0]:.1f} z={P[i,1]:.1f}  {name_at(i*2)}')
    if len(seen) >= 10: break

# 130 km/h frames (stepscan, jerkscan, jerkpeaks: one drive; misses hold the last height for the steps)
seg = np.r_[0, np.cumsum(np.linalg.norm(np.diff(P[:, :2], axis=0), axis=1))]; L = seg[-1]
ds = 130 / 3.6 / 60.0
S = np.arange(0, L, ds)
X = np.interp(S, seg, P[:, 0]); Z = np.interp(S, seg, P[:, 1]); Y0 = np.interp(S, seg, P[:, 2])
yy = Y0[0]; st = False; road = -1
q = cc.query(np.array([X[0], Z[0]]), yy, False, 8.0)
if q: yy, st, road = q
H = np.empty(len(S)); HN = np.full(len(S), np.nan); R = np.empty(len(S), int); STF = np.zeros(len(S), bool)
for i in range(len(S)):
    p = np.array([X[i], Z[i]])
    q = cc.query(p, yy, st, 2.5, road)
    if q is None: q = cc.query(p, yy, True, 8.0, road)
    if q is not None: yy, st, road = q; HN[i] = yy
    H[i] = yy; R[i] = road; STF[i] = st
d = np.diff(H); lines = []
for i in range(2, len(d) - 2):
    slope = (d[i - 2] + d[i + 2]) / 2
    if abs(d[i] - slope) > 0.10:
        lines.append(f'  s={S[i]/1000:7.3f} km  x={X[i]:9.1f} z={Z[i]:9.1f}  h {H[i]:7.2f} -> {H[i+1]:7.2f} (step {d[i]-slope:+.2f} m)  '
                     f'road {rname(R[i])} -> {rname(R[i+1])} struct {int(STF[i])}->{int(STF[i+1])}  {name_at(S[i])}')
print(f'130 km/h frames ({len(S)}, {int((~np.isnan(HN)).sum())} on a road): steps > 0.10 m (slope removed): {len(lines)}')
for l in lines: print(l)
put('route_stepscan_gt010', len(lines))
j = np.full(len(S), np.nan); j[1:-1] = HN[2:] - 2 * HN[1:-1] + HN[:-2]
W = int(200 / ds); win = []
for k in range(0, len(S) - W, W):
    w = j[k:k + W]; w = w[~np.isnan(w)]
    if len(w) < W // 2: continue
    win.append((np.sqrt((w ** 2).mean()) * 1000, np.abs(w).max() * 1000, S[k]))
win.sort(reverse=True)
rms = np.sqrt(np.nanmean(j ** 2)) * 1000
print(f'height jerk RMS {rms:.2f} mm over {L/1000:.1f} km; worst 200 m windows:')
put('route_jerk_rms_mm', rms)
if win: put('route_jerk_worst_window_mm', win[0][0]); put('route_jerk_worst_window_km', round(win[0][2] / 1000, 2))
for v, m, s0 in win[:10]: print(f'  {s0/1000:6.2f} km  RMS {v:6.2f} mm  max {m:6.1f} mm  {name_at(s0)}')
# frames with |2nd difference| > 40 mm, grouped within 3 m; a structure end: the road changes there and
# one side is a bridge/tunnel way
pk = np.nonzero(np.abs(np.nan_to_num(j)) > 0.040)[0]; groups = []
for i in pk:
    if groups and S[i] - S[groups[-1][-1]] <= 3.0: groups[-1].append(i)
    else: groups.append([i])
nstruct = 0; glines = []
for g in groups:
    rs = []
    for i in range(g[0] - 1, g[-1] + 2):
        if not rs or rs[-1] != R[i]: rs.append(int(R[i]))
    send = len(rs) > 1 and any(0 <= w < n and FL[w] & 3 for w in rs)
    nstruct += send
    k = g[int(np.argmax(np.abs(j[g])))]
    glines.append(f'  s={S[k]:9.1f} 2nd diff {j[k]*1000:+7.1f} mm ({len(g)} frames)  roads {" -> ".join(rname(w) for w in rs)}'
                  f'{"  structure end" if send else ""}  {name_at(S[k])}')
print(f'jerk peaks (|2nd difference| > 40 mm, grouped within 3 m): {len(groups)}, at a structure end {nstruct}')
for l in glines: print(l)
put('route_jerk_peaks_gt40mm', len(groups)); put('route_jerk_peaks_struct_end', nstruct)

if A_.track == 'route_track.json':
    # SmokeTest.Smoothness replica: last 120 frames of each smoke probe (windows from smoke run 49567395853)
    print('smoke probe replica (height jerk RMS of the last 120 frames):')
    for f, s_end, kmh in ((0.12, 6699.6, 130), (0.40, 21874.8, 130), (0.74, 40301.4, 130), (0.85, 46373.2, 130), (0.90, 48865.7, 51)):
        dq = kmh / 3.6 / 60.0
        Sq = np.arange(s_end - 200 * dq, s_end + 1e-6, dq)          # 80 frames lead-in, 120 measured
        Xq = np.interp(Sq, seg, P[:, 0]); Zq = np.interp(Sq, seg, P[:, 1]); yy = np.interp(Sq[0], seg, P[:, 2])
        st = False; road = -1
        q = cc.query(np.array([Xq[0], Zq[0]]), yy, False, 8.0)
        if q: yy, st, road = q
        Hq = []
        for i in range(len(Sq)):
            q = cc.query(np.array([Xq[i], Zq[i]]), yy, st, 2.5, road)
            if q is None: q = cc.query(np.array([Xq[i], Zq[i]]), yy, True, 8.0, road)
            if q is not None: yy, st, road = q
            Hq.append(yy)
        Hq = np.array(Hq[-120:]); jq = Hq[2:] - 2 * Hq[1:-1] + Hq[:-2]
        v = np.sqrt((jq ** 2).mean()) * 1000
        print(f'  probe {f:.2f} ({kmh} km/h, {s_end - 120 * dq:.0f}-{s_end:.0f} m): RMS {v:.2f} mm, max {np.abs(jq).max() * 1000:.1f} mm')
        put(f'probe_{f:.2f}_mm', v)

if SURF is not None:
    # drawn asphalt vs the car on ground roads (bridges and tunnels are ribbons at the physics height)
    hits = SURF.heights(P[:, :2])
    D = np.full(len(P), np.nan)
    for i, hs in enumerate(hits):
        if np.isnan(H2[i]) or ST2[i] or not hs: continue
        D[i] = nearest_drawn(hs, H2[i]) - H2[i]
    peak = RD2 == PEAK
    m = ~np.isnan(D) & ~peak
    none = ~ST2 & ~np.isnan(H2) & np.isnan(D) & ~peak
    ad = np.abs(D[m])
    print(f'drawn - car on ground roads: points {int(m.sum())}, none under the car {int(none.sum())}; '
          f'|d| > 0.05 m {(ad > 0.05).sum()}, > 0.10 m {(ad > 0.10).sum()}, > 0.25 m {(ad > 0.25).sum()}, > 0.5 m {(ad > 0.5).sum()}')
    put('route_drawn_points', m.sum()); put('route_drawn_none', none.sum())
    put('route_drawn_gt005', (ad > 0.05).sum()); put('route_drawn_gt010', (ad > 0.10).sum()); put('route_drawn_gt025', (ad > 0.25).sum()); put('route_drawn_gt050', (ad > 0.5).sum())
    bad = m & (np.abs(np.nan_to_num(D)) > 0.10); runs = []; i = 0
    while i < len(P):
        if bad[i]:
            k = i
            while k + 1 < len(P) and (bad[k + 1] or (k + 2 < len(P) and bad[k + 2])): k += 1
            dd = D[i:k + 1]; w = np.nanargmax(np.abs(dd)); runs.append((abs(dd[w]), i, k, dd[w])); i = k + 1
        else: i += 1
    runs.sort(reverse=True)
    print(f'  stretches > 0.10 m: {len(runs)}; worst:')
    for a, i, k, dv in runs[:10]:
        print(f'  s {i*2:6d}-{k*2:6d} m ({(k-i+1)*2:4d} m) worst {dv:+.2f} m  road {rname(RD2[i])}  x={P[i,0]:.1f} z={P[i,1]:.1f}  {name_at(i*2)}')
    # bridge points with a drawn surface above the deck underside (1.1 m under the road)
    br = ST2 & (RD2 >= 0) & ((FL[np.maximum(RD2, 0)] & 1) > 0)
    top = np.array([max(h for _, h in hits[i]) - H2[i] if br[i] and hits[i] else -99 for i in range(len(P))])
    print(f'route bridge points {int(br.sum())}: drawn surface above the deck underside {int((top > -1.1).sum())}, above the road {int((top > 0).sum())}')
    put('route_bridge_points', br.sum()); put('route_bridge_above_underside', (top > -1.1).sum())
    put('route_bridge_above_road', (top > 0).sum()); put('route_bridge_above_road_gt010', (top > 0.10).sum())
    # stretches of bridge points with a drawn surface > 0.10 m above the deck road (gaps of one point
    # joined), as scans/bridge_leftovers_f-ground.txt
    bad = top > 0.10; runs = []; i = 0
    while i < len(P):
        if bad[i]:
            k = i
            while k + 1 < len(P) and (bad[k + 1] or (k + 2 < len(P) and bad[k + 2])): k += 1
            runs.append((i, k, float(top[i:k + 1].max()))); i = k + 1
        else: i += 1
    print(f'  stretches with a drawn surface > 0.10 m above the deck road: {len(runs)}')
    put('route_bridge_stretches_gt010', len(runs))
    for i, k, mx in runs:
        print(f'  s {i*2:6d}-{k*2:6d} m max {mx:+.2f} m  road {rname(RD2[i])}  x={P[i,0]:.1f} z={P[i,1]:.1f}  {name_at(i*2)}')
print(f'route done ({time.time() - t0:.0f} s)')

# ================================================================ network
if not A_.route_only:
    print('\n== network')
    SX, SZ, SHL, SRD, SSEG, SST = [], [], [], [], [], []
    for w in range(n):
        if w == PEAK: continue
        ks = np.array(seg_of_road[w])
        if not len(ks): continue
        Aa = cc.SA[ks]; Bb = cc.SB[ks]
        Ls = np.linalg.norm(Bb[:, [0, 2]] - Aa[:, [0, 2]], axis=1)
        for k, a, bb, l in zip(ks, Aa, Bb, Ls):
            m = max(1, int(l / 2.0)); t = (np.arange(m) + 0.5) / m
            SX.append(a[0] + (bb[0] - a[0]) * t); SZ.append(a[2] + (bb[2] - a[2]) * t)
            SHL.append(a[1] + (bb[1] - a[1]) * t + cc.SL[k]); SRD.append(np.full(m, w)); SSEG.append(np.full(m, k)); SST.append(np.full(m, cc.SF[k]))
    SX = np.concatenate(SX); SZ = np.concatenate(SZ); SHH = np.concatenate(SHL); SRD = np.concatenate(SRD); SST = np.concatenate(SST)
    SSEG = np.concatenate(SSEG)
    g = SST == 0
    print(f'{len(SX)} samples (2 m), ground {int(g.sum())}')
    # ---------------------------------------------------------- A, stacked: overlaps per grid cell
    cellkey = (np.floor(SX / cc.CELL).astype(np.int64) << 32) ^ (np.floor(SZ / cc.CELL).astype(np.int64) & 0xffffffff)
    order = np.argsort(cellkey, kind='stable'); cks = cellkey[order]
    bounds = np.r_[0, np.nonzero(np.diff(cks))[0] + 1, len(order)]
    pair_max = {}; stacked = np.zeros(len(SX), bool); mism = np.zeros(len(SX))
    for bi in range(len(bounds) - 1):
        idx = order[bounds[bi]:bounds[bi + 1]]
        segs = cc.grid.get((int(np.floor(SX[idx[0]] / cc.CELL)), int(np.floor(SZ[idx[0]] / cc.CELL))))
        if not segs: continue
        segs = np.array(segs); segs = segs[(cc.SF[segs] == 0) & (cc.SR[segs] != PEAK)]
        idx = idx[SST[idx] == 0]
        if not len(segs) or not len(idx): continue
        p = np.c_[SX[idx], SZ[idx]]
        a = cc.SA[segs][:, [0, 2]]; ab = cc.SB[segs][:, [0, 2]] - a
        den = np.maximum((ab * ab).sum(1), 1e-4)
        tc = np.clip(((p[:, None, :] - a[None]) * ab[None]).sum(2) / den[None], 0, 1)
        dd = ((a[None] + ab[None] * tc[..., None] - p[:, None, :]) ** 2).sum(2)
        hy = cc.SA[segs, 1][None] + (cc.SB[segs, 1] - cc.SA[segs, 1])[None] * tc + cc.SL[segs][None]
        ok = (dd <= cc.SH[segs][None] ** 2) & (cc.SR[segs][None] != SRD[idx][:, None])
        dh = np.abs(hy - SHH[idx][:, None])
        for si, ki in zip(*np.nonzero(ok)):
            s = idx[si]; dv = dh[si, ki]
            if dv < 3.0:
                Ar = int(SRD[s]); Br = int(cc.SR[segs[ki]]); key = (min(Ar, Br), max(Ar, Br))
                if dv > mism[s]: mism[s] = dv
                if key not in pair_max or dv > pair_max[key][0]: pair_max[key] = (dv, s)
            if 1.0 <= dv < 3.0: stacked[s] = True
    vals = np.array([v[0] for v in pair_max.values()])
    print(f'A junctions: {len(pair_max)} ground pairs at grade; worst mismatch per pair > 0.10 m {int((vals > 0.10).sum())}, '
          f'> 0.25 m {int((vals > 0.25).sum())}, > 0.50 m {int((vals > 0.50).sum())}, > 1.0 m {int((vals > 1.0).sum())}; '
          f'samples > 0.10 m {(mism > 0.10).sum() * 2 / 1000:.1f} km')
    put('A_pairs', len(pair_max))
    for t_, k_ in ((0.10, 'A_gt010'), (0.25, 'A_gt025'), (0.50, 'A_gt050'), (1.0, 'A_gt100')): put(k_, (vals > t_).sum())
    put('A_km_gt010', round((mism > 0.10).sum() * 2 / 1000, 1))
    for (Ar, Br), (dv, s) in sorted(pair_max.items(), key=lambda kv: -kv[1][0])[:10]:
        print(f'   {dv:5.2f} m  {rname(Ar)} / {rname(Br)}  x={SX[s]:.1f} z={SZ[s]:.1f}')
    print(f'stacked: ground samples with another ground road 1-3 m above/below: {stacked.sum() * 2 / 1000:.1f} km')
    put('stacked_km', round(stacked.sum() * 2 / 1000, 1))
    print(f'({time.time() - t0:.0f} s)')
    # ---------------------------------------------------------- level conflicts (edge samples)
    lsegs = np.nonzero((cc.SF == 0) & (cc.SR != PEAK))[0]
    la = cc.SA[lsegs]; lb = cc.SB[lsegs]; ll = np.linalg.norm(lb[:, [0, 2]] - la[:, [0, 2]], axis=1)
    lsegs, la, lb, ll = lsegs[ll >= 0.1], la[ll >= 0.1], lb[ll >= 0.1], ll[ll >= 0.1]
    lm = np.maximum(1, (ll / 2).astype(int))
    rep = np.repeat(np.arange(len(lsegs)), lm); tt = (np.arange(len(rep)) - np.repeat(np.cumsum(lm) - lm, lm) + 0.5) / lm[rep]
    dxz = (lb[:, [0, 2]] - la[:, [0, 2]]) / ll[:, None]; nrm = np.c_[dxz[:, 1], -dxz[:, 0]]
    off = np.maximum(cc.SH[lsegs] - 0.25, 0.1)
    base_p = la[rep][:, [0, 2]] + (lb[rep][:, [0, 2]] - la[rep][:, [0, 2]]) * tt[:, None]
    EP = np.vstack([base_p + nrm[rep] * (side * off[rep])[:, None] for side in (-1, 1)])
    EH = np.tile(la[rep, 1] + (lb[rep, 1] - la[rep, 1]) * tt + cc.SL[lsegs][rep], 2)
    ER = np.tile(cc.SR[lsegs][rep], 2)
    ck = (np.floor(EP[:, 0] / cc.CELL).astype(np.int64) << 32) ^ (np.floor(EP[:, 1] / cc.CELL).astype(np.int64) & 0xffffffff)
    order = np.argsort(ck, kind='stable'); cks = ck[order]; bounds = np.r_[0, np.nonzero(np.diff(cks))[0] + 1, len(order)]
    conf = np.zeros(len(EP), bool); lpairs = set()
    for bi in range(len(bounds) - 1):
        idx = order[bounds[bi]:bounds[bi + 1]]
        segs = cc.grid.get((int(np.floor(EP[idx[0], 0] / cc.CELL)), int(np.floor(EP[idx[0], 1] / cc.CELL))))
        if not segs: continue
        segs = np.array(segs); segs = segs[(cc.SF[segs] == 0) & (cc.SR[segs] != PEAK)]
        if not len(segs): continue
        p = EP[idx]; a = cc.SA[segs][:, [0, 2]]; ab = cc.SB[segs][:, [0, 2]] - a
        tc = np.clip(((p[:, None, :] - a[None]) * ab[None]).sum(2) / np.maximum((ab * ab).sum(1), 1e-4)[None], 0, 1)
        dd = np.sqrt(((a[None] + ab[None] * tc[..., None] - p[:, None, :]) ** 2).sum(2))
        cov = (dd <= cc.SH[segs][None]) & (cc.SR[segs][None] != ER[idx][:, None])
        dh = np.abs(cc.SA[segs, 1][None] + (cc.SB[segs, 1] - cc.SA[segs, 1])[None] * tc + cc.SL[segs][None] - EH[idx][:, None])
        c = cov & (dh > 1.5) & (dh < 12)
        cf = c.any(1) & ~(cov & (dh <= 1.5)).any(1)
        conf[idx[cf]] = True
        for si, ki in zip(*np.nonzero(c & cf[:, None])):
            w0 = int(ER[idx[si]]); w1 = int(cc.SR[segs[ki]]); lpairs.add((min(w0, w1), max(w0, w1)))
    ci = np.nonzero(conf)[0]; ldr = 0
    if SURF is not None and len(ci):
        for k, hs in zip(ci, SURF.heights(EP[ci])):
            if hs and abs(nearest_drawn(hs, EH[k]) - EH[k]) > 0.5: ldr += 1
    print(f'level conflicts: edge samples {len(EP)}, inside another ground road 1.5-12 m above/below {len(ci)} '
          f'({len(ci) * 2 / 1000:.1f} km), pairs {len(lpairs)}; drawn surface > 0.5 m off the sample\'s road there: {ldr}')
    put('level_pairs', len(lpairs)); put('level_samples', len(ci)); put('level_km', round(len(ci) * 2 / 1000, 1)); put('level_drawn_gt050', ldr)
    print(f'({time.time() - t0:.0f} s)')
    if SURF is not None:
        # ------------------------------------------------------ B, G: drawn asphalt vs road height
        gi = np.nonzero(g)[0]
        D = np.full(len(SX), np.nan); hole = np.zeros(len(SX), bool)
        GHS = SURF.heights(np.c_[SX[gi], SZ[gi]])          # kept for X grass
        for jj, hs in enumerate(GHS):
            s = gi[jj]
            if not hs: hole[s] = True; continue
            D[s] = nearest_drawn(hs, SHH[s]) - SHH[s]
        m = ~np.isnan(D); ad = np.abs(D[m])
        pc = np.percentile(D[m], [1, 50, 99])
        print(f'B drawn - road height, ground samples {int(m.sum())}: p1 {pc[0]:+.3f} p50 {pc[1]:+.3f} p99 {pc[2]:+.3f} m; '
              f'> 0.05 m {(ad > 0.05).sum() * 2 / 1000:.1f} km, > 0.10 m {(ad > 0.10).sum() * 2 / 1000:.1f} km, '
              f'> 0.25 m {(ad > 0.25).sum() * 2 / 1000:.1f} km, > 0.50 m {(ad > 0.5).sum() * 2 / 1000:.1f} km')
        put('B_p1', pc[0]); put('B_p50', pc[1]); put('B_p99', pc[2])
        for t_, k_ in ((0.05, 'B_km_gt005'), (0.10, 'B_km_gt010'), (0.25, 'B_km_gt025'), (0.5, 'B_km_gt050')): put(k_, round((ad > t_).sum() * 2 / 1000, 1))
        bad = m & (np.abs(np.nan_to_num(D)) > 0.10)
        cause = np.where(stacked, 'stacked', np.where(mism > 0.05, 'junction', 'profile'))
        for c in ('profile', 'junction', 'stacked'):
            k = bad & (cause == c)
            print(f'   > 0.10 m where {c:8s}: {k.sum() * 2 / 1000:.1f} km, worst {np.nanmax(np.abs(D[k])) if k.any() else 0:.2f} m')
            put(f'B_km_gt010_{c}', round(k.sum() * 2 / 1000, 1))
        print(f'G holes: ground samples with no drawn surface: {int(hole.sum())}')
        put('G_holes', hole.sum())
        for s in np.nonzero(hole)[0][:10]: print(f'   hole x={SX[s]:.1f} z={SZ[s]:.1f} road {rname(SRD[s])}')
        print(f'({time.time() - t0:.0f} s)')
    # ---------------------------------------------------------- D, E: structure ends
    def pkey(p): return (int(round(p[0] * 20)), int(round(p[2] * 20)))
    ends = defaultdict(list); cnt = defaultdict(int)
    for w, (cls, flags, width, p) in enumerate(ROADS):
        if w == PEAK or len(p) < 2: continue
        for q in p: cnt[pkey(q)] += 1
        ends[pkey(p[0])].append((w, 0)); ends[pkey(p[-1])].append((w, -1))
    def end_h(w, e):                        # query height at the road's end: segment height + lift
        ks = seg_of_road[w]; k = ks[0] if e == 0 else ks[-1]
        return (cc.SA[k, 1] if e == 0 else cc.SB[k, 1]) + cc.SL[k]
    def gap_of(wa, ea, wb, eb):
        pa = ROADS[wa][3]; pb = ROADS[wb][3]
        da = pa[1 if ea == 0 else -2] - pa[ea]; db = pb[1 if eb == 0 else -2] - pb[eb]
        da = da[[0, 2]] / (np.linalg.norm(da[[0, 2]]) + 1e-9); db = db[[0, 2]] / (np.linalg.norm(db[[0, 2]]) + 1e-9)
        bend = np.degrees(np.arccos(np.clip(-np.dot(da, db), -1, 1)))
        return min(ROADS[wa][2], ROADS[wb][2]) * np.sin(np.radians(bend) / 2), bend, pa[ea]
    lsteps = []; gaps = []; square = []
    for kk, l in ends.items():
        stl = [(w, e) for w, e in l if ROADS[w][1] & 3]; grl = [(w, e) for w, e in l if not ROADS[w][1] & 3]
        if stl and grl:
            hg = max(end_h(w, e) for w, e in grl)
            for w, e in stl: lsteps.append(abs(end_h(w, e) - hg))
        ws = {w for w, _ in l}
        if len(l) == 2 and cnt[kk] == 2 and len(ws) == 2 and all(ROADS[w][1] & 3 for w in ws):
            (wa, ea), (wb, eb) = l; gp, bend, pt = gap_of(wa, ea, wb, eb); gaps.append((gp, bend, wa, wb, pt))
            if bend > 120: square.append((gp, bend, wa, wb, pt))
        elif len(stl) >= 2 and len({w for w, _ in stl}) >= 2:
            # structure ends meeting where the game does not mitre (not exactly two ends, a road passing through)
            for x in range(len(stl)):
                for y in range(x + 1, len(stl)):
                    if stl[x][0] != stl[y][0]:
                        gp, bend, pt = gap_of(*stl[x], *stl[y]); square.append((gp, bend, stl[x][0], stl[y][0], pt))
    ls = np.array(lsteps)
    print(f'D bridge/tunnel ends meeting ground ways: {len(ls)}; step > 0.02 m {int((ls > 0.02).sum())}, > 0.05 m {int((ls > 0.05).sum())}, max {ls.max() if len(ls) else 0:.3f} m')
    put('D_ends', len(ls)); put('D_gt002', (ls > 0.02).sum()); put('D_gt005', (ls > 0.05).sum()); put('D_max', ls.max() if len(ls) else 0.0)
    ga = np.array([x[0] for x in gaps])
    print(f'E bridge/tunnel ways joined end to end: {len(ga)}; wedge gap > 0.05 m {int((ga > 0.05).sum())}, > 0.20 m {int((ga > 0.20).sum())}, max {ga.max() if len(ga) else 0:.2f} m')
    put('E_joins', len(ga)); put('E_gt005', (ga > 0.05).sum()); put('E_gt020', (ga > 0.20).sum()); put('E_max', ga.max() if len(ga) else 0.0)
    for gp, bend, wa, wb, pt in sorted(gaps, key=lambda t: -t[0])[:6]:
        print(f'   gap {gp:.2f} m bend {bend:.1f} deg  {rname(wa)} / {rname(wb)}  x={pt[0]:.1f} z={pt[2]:.1f}')
    if MAGIC == b'RDS2':
        sq = np.array([x[0] for x in square])
        print(f'E joins the game leaves square: {len(sq)}; gap > 0.05 m {int((sq > 0.05).sum())}')
        put('E_square', len(sq)); put('E_square_gt005', (sq > 0.05).sum())
        for gp, bend, wa, wb, pt in sorted(square, key=lambda t: -t[0])[:6]:
            print(f'   gap {gp:.2f} m bend {bend:.0f} deg  {rname(wa)} / {rname(wb)}  x={pt[0]:.1f} z={pt[2]:.1f}')
    if SURF is not None:
        # ------------------------------------------------------ F: lane markings vs asphalt
        idx = json.load(open(f'{OUT}/surface_index.json'))
        MV = []
        for cx, cz in idx['details']:
            bb = open(f'{OUT}/details_{cx:02d}_{cz:02d}.bytes', 'rb').read()
            nv = struct.unpack_from('<I', bb, 16)[0]
            MV.append(np.frombuffer(bb, np.float32, nv * 3, 28).reshape(-1, 3)[::2].astype(np.float64))   # one of each left/right pair
        MV = np.vstack(MV); DM = np.full(len(MV), np.nan)
        for jj, hs in enumerate(SURF.heights(MV[:, [0, 2]])):
            asph = [h for k, h in hs if k == 2]
            if asph: DM[jj] = MV[jj, 1] - min(asph, key=lambda h: abs(h - MV[jj, 1]))
        dm = DM[~np.isnan(DM)]
        print(f'F lane-marking vertices over asphalt {len(dm)}: p1 {np.percentile(dm, 1):+.3f} p99 {np.percentile(dm, 99):+.3f} m; '
              f'floating > 0.05 m {int((dm > 0.05).sum())}, below 0 {int((dm < 0).sum())}, below -0.05 m {int((dm < -0.05).sum())}')
        put('F_vertices', len(dm)); put('F_float_gt005', (dm > 0.05).sum()); put('F_below0', (dm < 0).sum()); put('F_below005', (dm < -0.05).sum())
        print(f'({time.time() - t0:.0f} s)')
        # ------------------------------------------------------ bridge decks, tunnel tubes (away from the ends)
        e0 = np.array([ROADS[w][3][0, [0, 2]] for w in range(n)]); e1 = np.array([ROADS[w][3][-1, [0, 2]] for w in range(n)])
        for kind, flag in (('bridge', 1), ('tunnel', 2)):
            ii = np.nonzero(SST == flag)[0]; Pq = np.c_[SX[ii], SZ[ii]]
            far = (np.linalg.norm(Pq - e0[SRD[ii]], axis=1) > 30) & (np.linalg.norm(Pq - e1[SRD[ii]], axis=1) > 30)
            hs_ = SURF.heights(Pq[far]); hh = SHH[ii][far]
            if flag == 1:        # the deck underside is 1.1 m under the road
                top = np.array([max(h for _, h in hs) - y if hs else -99 for hs, y in zip(hs_, hh)])
                print(f'bridge decks: samples away from the ends {int(far.sum())}; drawn surface above the underside {int((top > -1.1).sum())}, above the road {int((top > 0).sum())}')
                put('bridge_samples_far', far.sum()); put('bridge_above_underside', (top > -1.1).sum()); put('bridge_above_road', (top > 0).sum())
            else:                # inside the tube: between the road and 5.6 m above it
                inside = sum(any(-0.05 < h - y < 5.6 for _, h in hs) for hs, y in zip(hs_, hh))
                print(f'tunnel tubes: samples away from the ends {int(far.sum())}; drawn surface inside the tube {inside}')
                put('tunnel_samples_far', far.sum()); put('tunnel_inside', inside)
        print(f'({time.time() - t0:.0f} s)')
    # ---------------------------------------------------------- kinks (stored heights; RDS2 includes the lift)
    kres = {}
    for w, (cls, flags, width, p) in enumerate(ROADS):
        if w == PEAK or len(p) < 3: continue
        dl = np.linalg.norm(np.diff(p[:, [0, 2]], axis=0), axis=1)
        gr = np.diff(p[:, 1]) / np.maximum(dl, 1e-6); dg = np.abs(np.diff(gr)); ok = (dl[:-1] > 1.0) & (dl[1:] > 1.0)
        kres.setdefault(('structure' if flags & 3 else 'ground', 'expressway' if cls <= 1 else 'other'), []).append(dg[ok])
    for (k0, k1), v in sorted(kres.items()):
        v = np.concatenate(v); tag = f'kink_{k0}_{k1}'
        print(f'kinks {k0:9s} {k1:10s} nodes {len(v):6d}  > 2 %: {(v > 0.02).sum():5d}  > 4 %: {(v > 0.04).sum():5d}  > 8 %: {(v > 0.08).sum():4d}  max {v.max() * 100:.1f} %')
        put(f'{tag}_gt2', (v > 0.02).sum()); put(f'{tag}_gt4', (v > 0.04).sum()); put(f'{tag}_gt8', (v > 0.08).sum()); put(f'{tag}_max_pct', round(v.max() * 100, 1))
    if HAVE_SURF:
        # ------------------------------------------------------ mesh budget: CorridorWorld.LoadChunk/CullDetails at the
        # corridor start (submeshes 0-2 always, 3-4 within 2 km + 0.71 chunk, markings within 700 m + 0.71 chunk),
        # SmokeTest.MemoryReport's cost (vertices x 40 + indices x 4 bytes)
        CH = 960.0
        idx = json.load(open(f'{OUT}/surface_index.json'))
        car = np.array(json.load(open(f'{OUT}/route_track.json', encoding='utf-8'))['points'][4][:2])
        act = np.zeros(2, np.int64); allv = np.zeros(2, np.int64)
        for name, keys, lst in (('surface', range(5), idx['surface']), ('details', (5, 6), idx['details'])):
            for cx, cz in lst:
                dist = np.linalg.norm(np.array([idx['x0'] + cx * CH + CH / 2, idx['z0'] + cz * CH + CH / 2]) - car)
                bb = open(f'{OUT}/{name}_{cx:02d}_{cz:02d}.bytes', 'rb').read(); o = 16
                for q in keys:
                    nv, ni, hc, hu, _ = struct.unpack_from('<IIBBH', bb, o); o += 12 + nv * 12 + (nv * 4 if hc else 0) + (nv * 8 if hu else 0) + ni * 4
                    if nv == 0 or ni == 0: continue
                    allv += (nv, ni)
                    if q <= 2 or (q in (3, 4) and dist < 2000 + CH * 0.71) or (q == 5 and dist < 700 + CH * 0.71): act += (nv, ni)
        est = lambda v: (v[0] * 40 + v[1] * 4) / 2 ** 20
        print(f'mesh: active at the start {act[0]} vertices ~{est(act):.1f} MB; all chunks {allv[0]} vertices ~{est(allv):.1f} MB')
        put('mesh_start_mb', round(est(act), 1)); put('mesh_all_mb', round(est(allv), 1))
    # ---------------------------------------------------------- P piers (CorridorWorld.LoadRoads, prototypes/piers.py,
    # piers_fix.py): stations every 40 m from 20 m along the 3D polyline where deck underside - Ground + 1 >= 3 m;
    # two 1.6 m piers at +-half/2 when half > 6 m, else one 1.8 m pier (half: the HWD1 half at the station). Old
    # rule: the pier stands there. New rule (FEAT-007): shifts 0, +-4 ... +-16 m along the deck, at each the original
    # then 0.5 m lateral steps (within the deck's half there), the first position whose footprint is clear of other
    # non-tunnel carriageways + 0.3 m (surface between foot and top; carriageways at cc.SH, the larger end half)
    from scipy.spatial import cKDTree
    gb = open(f'{OUT}/ground20.bytes', 'rb').read()
    gR, gC = struct.unpack_from('<II', gb, 4); gX0, gZ0, gS = struct.unpack_from('<3f', gb, 12)
    G20 = np.frombuffer(gb, np.int16, gR * gC, 24).astype(np.float64).reshape(gR, gC) * 0.04 - 120.0
    def ground(x, z):                       # CorridorWorld.Ground on the 20 m raster (bilinear)
        u = min(max((x - gX0) / gS, 0.0), gC - 1.0); v = min(max((z - gZ0) / gS, 0.0), gR - 1.0)
        c = min(int(u), gC - 2); r = min(int(v), gR - 2); fu = u - c; fv = v - r
        return (G20[r, c] * (1 - fu) + G20[r, c + 1] * fu) * (1 - fv) + (G20[r + 1, c] * (1 - fu) + G20[r + 1, c + 1] * fu) * fv
    POFF = np.array([(0, 0), (1, 1), (1, -1), (-1, 1), (-1, -1), (1, 0), (-1, 0), (0, 1), (0, -1)], float)
    def pier_hit(w, c, u, s, foot, top, margin, tunnels):
        """the road whose carriageway (+ margin) holds the footprint deepest at a level between foot and top, else -1"""
        pts = c + (POFF[:, :1] * u + POFF[:, 1:] * np.array([u[1], -u[0]])) * s / 2
        sg = set()
        for q in pts: sg.update(cc.grid.get((int(np.floor(q[0] / cc.CELL)), int(np.floor(q[1] / cc.CELL))), []))
        if not sg: return -1
        sg = np.array(sorted(sg)); sg = sg[(cc.SR[sg] != w) & (tunnels | ((cc.SF[sg] & 2) == 0))]
        if not len(sg): return -1
        a = cc.SA[sg][:, [0, 2]]; ab = cc.SB[sg][:, [0, 2]] - a
        tt = np.clip(((pts[:, None, :] - a[None]) * ab[None]).sum(2) / np.maximum((ab * ab).sum(1), 1e-4)[None], 0, 1)
        dd = np.sqrt(((a[None] + ab[None] * tt[..., None] - pts[:, None, :]) ** 2).sum(2))
        hy = cc.SA[sg, 1][None] + (cc.SB[sg, 1] - cc.SA[sg, 1])[None] * tt + cc.SL[sg][None]
        inside = (dd < cc.SH[sg][None] + margin) & (hy > foot) & (hy < top)
        if not inside.any(): return -1
        j = np.nonzero(inside.any(0))[0]
        return int(cc.SR[sg[j[np.argmax((cc.SH[sg][j][None] - dd[:, j]).max(0))]]])
    cands = []                              # (way, station, segment, size, lateral, x, z, ux, uz, foot, top)
    for w, (cls, flags, width, p) in enumerate(ROADS):
        if not flags & 1 or flags & 2 or flags & 16 or len(p) < 2: continue
        hp_ = HWP[w]; acc = 20.0; run0 = 0.0
        for i in range(len(p) - 1):
            L = np.linalg.norm(p[i + 1] - p[i])
            while acc < L:
                q = p[i] + (p[i + 1] - p[i]) * (acc / L); top = q[1] - 1.1; h = top - ground(q[0], q[2]) + 1
                if h >= 3:
                    half = hp_[i] + (hp_[i + 1] - hp_[i]) * (acc / L)          # the half at the station (FEAT-008)
                    t = p[min(len(p) - 1, i + 1)] - p[max(0, i - 1)]; t = t[[0, 2]]; t = t / max(np.linalg.norm(t), 1e-6)
                    for lat in ((-half * 0.5, half * 0.5) if half > 6 else (0.0,)):
                        c = q[[0, 2]] + np.array([t[1], -t[0]]) * lat
                        cands.append((w, run0 + acc, i, 1.6 if half > 6 else 1.8, lat, c[0], c[1], t[0], t[1], top - h, top, half))
                acc += 40.0
            acc -= L; run0 += L
    old_hit = [pier_hit(w, np.array([x, z]), np.array([ux, uz]), s, ft, tp, 0.0, True) for w, sv, i, s, lat, x, z, ux, uz, ft, tp, _ in cands]
    SHIFTS = (0, 4, -4, 8, -8, 12, -12, 16, -16)
    placed = []; outcome = []; nmoved = nside = 0; cum_w = -1
    for w, sv, i0, s, lat, x, z, ux, uz, ft, tp, half in cands:
        p = ROADS[w][3]; hp_ = HWP[w]
        if cum_w != w: cum_w = w; cum = np.r_[0, np.cumsum(np.linalg.norm(np.diff(p, axis=0), axis=1))]
        lo, hi = (s / 2 + 0.5, half - s / 2) if lat > 0 else (-(half - s / 2), -s / 2 - 0.5) if lat < 0 else (-(half - s / 2), half - s / 2)
        lats = sorted(np.arange(np.ceil(lo * 2) / 2, hi + 1e-9, 0.5), key=lambda v: abs(v - lat)) if hi > lo else []
        lats = [lat] + [v for v in lats if abs(v - lat) > 1e-6]
        res = None
        for dv in SHIFTS:
            sv2 = sv + dv
            if sv2 < 0 or sv2 > cum[-1]: continue
            i = int(np.clip(np.searchsorted(cum, sv2, 'right') - 1, 0, len(p) - 2))
            f_ = (sv2 - cum[i]) / max(cum[i + 1] - cum[i], 1e-9)
            q = p[i] + (p[i + 1] - p[i]) * f_
            top = q[1] - 1.1; h = top - ground(q[0], q[2]) + 1
            if h < 3: continue
            h_st = hp_[i] + (hp_[i + 1] - hp_[i]) * min(max(f_, 0.0), 1.0)   # a tapering deck: stay under it here
            t = p[min(len(p) - 1, i + 1)] - p[max(0, i - 1)]; t = t[[0, 2]]; t = t / max(np.linalg.norm(t), 1e-6)
            for lt in lats:
                if abs(lt) > h_st - s / 2 + 1e-4: continue
                c = q[[0, 2]] + np.array([t[1], -t[0]]) * lt
                if pier_hit(w, c, t, s, top - h, top, 0.3, False) < 0: res = (dv, lt, c, t, top - h, top); break
            if res: break
        outcome.append(res)
        if res:
            placed.append((w, s, *res)); nmoved += res[0] != 0 or res[1] != lat; nside += res[1] != lat
    new_hit = [pier_hit(w, c, t, s, ft, tp, 0.0, True) for w, s, dv, lt, c, t, ft, tp in placed]
    rtree = cKDTree(P[:, :2])
    def spot(x, z): d, k = rtree.query([x, z]); return d, k * 2
    oh = sorted((*spot(cands[k][5], cands[k][6]), k) for k in range(len(cands)) if old_hit[k] >= 0)
    dr = sorted((*spot(cands[k][5], cands[k][6]), k) for k in range(len(cands)) if outcome[k] is None)
    print(f'P piers: {len(cands)} on {len({c[0] for c in cands})} bridge ways; old rule: footprint in another road\'s carriageway '
          f'{len(oh)} (within 8 m of the route {sum(1 for r in oh if r[0] < 8)}, 30 m {sum(1 for r in oh if r[0] < 30)}); '
          f'new rule: placed {len(placed)} (moved {nmoved}, sideways {nside}), dropped {len(dr)} (within 30 m of the route '
          f'{sum(1 for r in dr if r[0] < 30)}), in a carriageway {sum(1 for h in new_hit if h >= 0)}')
    put('P_piers_oldrule', len(cands)); put('P_in_road_oldrule', len(oh))
    put('P_placed', len(placed)); put('P_moved', nmoved); put('P_moved_sideways', nside); put('P_dropped', len(dr))
    put('P_dropped_route30', sum(1 for r in dr if r[0] < 30)); put('P_in_road', sum(1 for h in new_hit if h >= 0))
    for d, s_, k in oh[:8]:
        res = outcome[k]; c = cands[k]
        how = 'dropped' if res is None else f'now {res[0]:+d} m along, lateral {res[1]:+.1f} m at x {res[2][0]:.1f} z {res[2][1]:.1f}'
        print(f'   old: s {s_:6d} ({d:4.1f} m off) pier of {rname(c[0])} at x {c[5]:.1f} z {c[6]:.1f} in {rname(old_hit[k])}; {how}')
    for d, s_, k in dr[:8]:
        print(f'   dropped: s {s_:6d} ({d:4.1f} m off) pier of {rname(cands[k][0])} at x {cands[k][5]:.1f} z {cands[k][6]:.1f}')
    print(f'({time.time() - t0:.0f} s)')
    # ---------------------------------------------------------- W joins (prototypes/joins.py, taper_proto.py): nodes
    # where exactly two ways meet end to end (no other way through it, bend <= 120 degrees: corridor_build.py's
    # chains). The drawn width on each side of the node: 2 x its HWD1 half there (W_jump_*), the way widths before
    # FEAT-008 (*_oldwidth). Chains of such ways with a width change: the lateral slope per side d half / d s per
    # segment, over every segment of those chains (W_slope_p99, the prototype's population) and over the tapered ones
    btree = cKDTree(np.array(json.load(open(f'{OUT}/binhai_track.json', encoding='utf-8'))['points'])[:, :2]) \
        if os.path.exists(f'{OUT}/binhai_track.json') else None
    def away_(w, e):
        p = ROADS[w][3]; d = p[1 if e == 0 else -2] - p[e]; d = d[[0, 2]]; return d / (np.linalg.norm(d) + 1e-9)
    def kind_(w): return 'tunnel' if ROADS[w][1] & 2 else 'bridge' if ROADS[w][1] & 1 else 'ground'
    link = {}; jrows = []
    for kk, l in ends.items():                      # ends / cnt: section D, E (5 cm keys, Peak Road left out)
        if len(l) != 2 or cnt[kk] != 2 or l[0][0] == l[1][0]: continue
        (wa, ea), (wb, eb) = l
        if np.degrees(np.arccos(np.clip(-np.dot(away_(wa, ea), away_(wb, eb)), -1, 1))) > 120: continue
        link[(wa, ea)] = (wb, eb); link[(wb, eb)] = (wa, ea)
        jrows.append(('-'.join(sorted((kind_(wa), kind_(wb)))), abs(ROADS[wa][2] - ROADS[wb][2]),
                      abs(2 * HWP[wa][ea] - 2 * HWP[wb][eb]), wa, wb, ROADS[wa][3][ea]))
    jo = np.array([r_[1] for r_ in jrows]); jn = np.array([r_[2] for r_ in jrows])
    print(f'W joins end to end: {len(jrows)}; drawn width step at the node > 0.5 m {int((jn > 0.5).sum())} (way widths: '
          f'{int((jo > 0.5).sum())}), > 0.02 m {int((jn > 0.02).sum())} ({int((jo > 0.02).sum())}), max {jn.max() if len(jn) else 0:.2f} m '
          f'({jo.max() if len(jo) else 0:.1f})')
    for kk in sorted({r_[0] for r_ in jrows}):
        m_ = np.array([r_[0] == kk for r_ in jrows])
        print(f'   {kk:16s} {int(m_.sum()):5d} joins: > 0.5 m {int((jn[m_] > 0.5).sum()):4d} (way widths {int((jo[m_] > 0.5).sum()):4d})')
    put('W_joins', len(jrows)); put('W_jump_gt050', (jn > 0.5).sum()); put('W_jump_gt002', (jn > 0.02).sum())
    put('W_jump_gt050_oldwidth', (jo > 0.5).sum()); put('W_jump_gt002_oldwidth', (jo > 0.02).sum())
    rj = sorted((*spot(r_[5][0], r_[5][2]), k) for k, r_ in enumerate(jrows) if r_[1] > 1.0)
    rj = [x for x in rj if x[0] < 8]
    print(f'   on the route (within 8 m, way widths differ by > 1 m): {len(rj)}')
    put('W_route_joins_gt100_oldwidth', len(rj))
    for d, s_, k in rj[:8]:
        _, _, _, wa, wb, q = jrows[k]
        print(f'     s {s_:6d} {rname(wa)} / {rname(wb)}: way widths {ROADS[wa][2]:.1f} / {ROADS[wb][2]:.1f} m, drawn at the node '
              f'{2 * HWP[wa][0 if pkey(ROADS[wa][3][0]) == pkey(q) else -1]:.2f} / {2 * HWP[wb][0 if pkey(ROADS[wb][3][0]) == pkey(q) else -1]:.2f} m')
    seen_ = set(); slopes = []; sloc = []; nch = 0
    for w0 in range(n):
        if w0 == PEAK or w0 in seen_ or len(ROADS[w0][3]) < 2: continue
        cur, e = w0, 0; guard = 0
        while (cur, e) in link and guard < 10000:
            nw, ne = link[(cur, e)]
            if nw == w0: break
            cur, e = nw, (-1 if ne == 0 else 0); guard += 1
        seq = []; c_, ce = cur, e
        while True:
            seq.append((c_, ce)); seen_.add(c_)
            oe = -1 if ce == 0 else 0
            if (c_, oe) not in link: break
            nw, ne = link[(c_, oe)]
            if nw in seen_: break
            c_, ce = nw, ne
        if len(seq) < 2: continue
        Pc, Ho, Hn, Wc = [], [], [], []
        for k, (c_, ce) in enumerate(seq):
            p = ROADS[c_][3][:, [0, 2]]; hn = HWP[c_]
            if ce == -1: p = p[::-1]; hn = hn[::-1]
            if k: p = p[1:]; hn = hn[1:]
            Pc.append(p); Hn.append(hn); Ho.append(np.full(len(p), ROADS[c_][2] / 2)); Wc.append(np.full(len(p), c_))
        Pc = np.vstack(Pc); Ho = np.concatenate(Ho); Hn = np.concatenate(Hn); Wc = np.concatenate(Wc)
        if np.ptp(Ho) < 0.05: continue
        nch += 1
        ds_ = np.linalg.norm(np.diff(Pc, axis=0), axis=1)
        slopes.append(np.abs(np.diff(Hn)) / np.maximum(ds_, 0.1)); sloc.append(np.c_[(Pc[:-1] + Pc[1:]) / 2, Wc[1:]])
    sl = np.concatenate(slopes) if slopes else np.zeros(1); sloc = np.vstack(sloc) if sloc else np.zeros((1, 3))
    tap = sl > 1e-6
    print(f'W chains with a width change {nch}, segments {len(sl)} (tapered {int(tap.sum())}): lateral slope per side p99 {np.percentile(sl, 99):.3f} '
          f'(tapered segments {np.percentile(sl[tap], 99) if tap.any() else 0:.3f}), max {sl.max():.3f}; steeper than 1:10 {int((sl > 0.10).sum())}')
    put('W_chains', nch); put('W_slope_p99', np.percentile(sl, 99)); put('W_slope_p99_tapered', np.percentile(sl[tap], 99) if tap.any() else 0.0)
    put('W_slope_max', sl.max()); put('W_slope_gt010', (sl > 0.10).sum())
    for k in np.argsort(-sl)[:5]:
        d, s_ = spot(sloc[k, 0], sloc[k, 1])
        print(f'   slope {sl[k]:.3f} (1:{1 / max(sl[k], 1e-9):.1f}) {rname(sloc[k, 2])} at x {sloc[k, 0]:.1f} z {sloc[k, 1]:.1f} (route s {s_}, {d:.0f} m off)')
    print(f'({time.time() - t0:.0f} s)')
    # ---------------------------------------------------------- K edges (prototypes/kerbs.py, PeakRoadGame.StepCorridor):
    # both edges of every ground road every 2 m (0.05 m outside the carriageway at the half at t), not inside another
    # road's carriageway at about this level (-2.5 .. +6 m) or in the photo zone; rise = Ground() (20 m raster) -
    # road height. Water beside the road (Ground < sea + 0.25) is a wall by design and left out. Old rule: a wall when
    # rise / step > 0.75 (step = one frame's travel, speed / 60 s); new rule (FEAT-008): rise / max(step, 1.0 m) > 0.75
    geoid_ = json.load(open(f'{OUT}/world.json'))['geoid']
    kg = np.nonzero((cc.SF == 0) & (cc.SR != PEAK))[0]
    KA = cc.SA[kg]; KB = cc.SB[kg]; KL = np.linalg.norm(KB[:, [0, 2]] - KA[:, [0, 2]], axis=1)
    kg, KA, KB, KL = kg[KL > 0.1], KA[KL > 0.1], KB[KL > 0.1], KL[KL > 0.1]
    km_ = np.maximum(1, (KL / 2).astype(int)); rep = np.repeat(np.arange(len(kg)), km_)
    tk = (np.arange(len(rep)) - np.repeat(np.cumsum(km_) - km_, km_) + 0.5) / km_[rep]
    kd = (KB[:, [0, 2]] - KA[:, [0, 2]]) / KL[:, None]; knr = np.c_[kd[:, 1], -kd[:, 0]]
    KC = KA[rep][:, [0, 2]] + (KB[rep][:, [0, 2]] - KA[rep][:, [0, 2]]) * tk[:, None]
    KH = KA[rep, 1] + (KB[rep, 1] - KA[rep, 1]) * tk + cc.SL[kg][rep]
    khalf = cc.SHA[kg][rep] + (cc.SHB[kg][rep] - cc.SHA[kg][rep]) * tk
    KP = np.vstack([KC + knr[rep] * (sd * (khalf + 0.05))[:, None] for sd in (-1, 1)])
    KH = np.tile(KH, 2); KR = np.tile(cc.SR[kg][rep], 2)
    keep = np.ones(len(KP), bool)
    ck = (np.floor(KP[:, 0] / cc.CELL).astype(np.int64) << 32) ^ (np.floor(KP[:, 1] / cc.CELL).astype(np.int64) & 0xffffffff)
    order = np.argsort(ck, kind='stable'); cks = ck[order]; bounds = np.r_[0, np.nonzero(np.diff(cks))[0] + 1, len(order)]
    for bi in range(len(bounds) - 1):
        idx = order[bounds[bi]:bounds[bi + 1]]
        segs = cc.grid.get((int(np.floor(KP[idx[0], 0] / cc.CELL)), int(np.floor(KP[idx[0], 1] / cc.CELL))))
        if not segs: continue
        segs = np.array(segs); a = cc.SA[segs][:, [0, 2]]; ab = cc.SB[segs][:, [0, 2]] - a; q = KP[idx]
        tc = np.clip(((q[:, None, :] - a[None]) * ab[None]).sum(2) / np.maximum((ab * ab).sum(1), 1e-4)[None], 0, 1)
        dd = ((a[None] + ab[None] * tc[..., None] - q[:, None, :]) ** 2).sum(2)
        hc = cc.SHA[segs][None] + (cc.SHB[segs] - cc.SHA[segs])[None] * tc
        hy = cc.SA[segs, 1][None] + (cc.SB[segs, 1] - cc.SA[segs, 1])[None] * tc + cc.SL[segs][None]
        cov = (dd <= hc ** 2) & (cc.SR[segs][None] != KR[idx][:, None]) & (hy - KH[idx][:, None] > -2.5) & (hy - KH[idx][:, None] < 6.0)
        keep[idx[cov.any(1)]] = False
    pc_ = np.round((KP[:, 0] - cc.gx0) / cc.gst).astype(int); pr_ = np.round((KP[:, 1] - cc.gz0) / cc.gst).astype(int)
    inb = (pc_ >= 0) & (pc_ < cc.cols) & (pr_ >= 0) & (pr_ < cc.rows)
    photo = np.zeros(len(KP), bool); photo[inb] = cc.MASK[pr_[inb] * cc.cols + pc_[inb]] == 2
    keep &= ~photo
    KP, KH, KR = KP[keep], KH[keep], KR[keep]
    u_ = np.clip((KP[:, 0] - gX0) / gS, 0, gC - 1.0); v_ = np.clip((KP[:, 1] - gZ0) / gS, 0, gR - 1.0)
    c_ = np.minimum(u_.astype(int), gC - 2); r_ = np.minimum(v_.astype(int), gR - 2); fu = u_ - c_; fv = v_ - r_
    KG = (G20[r_, c_] * (1 - fu) + G20[r_, c_ + 1] * fu) * (1 - fv) + (G20[r_ + 1, c_] * (1 - fu) + G20[r_ + 1, c_ + 1] * fu) * fv
    rise = KG - KH; water = KG < geoid_ - (KP[:, 0] ** 2 + KP[:, 1] ** 2) / (2 * 6371000.0) + 0.25; lw = ~water
    ekm = len(KP) * 2 / 1000
    print(f'K edges: {len(KP)} samples ({ekm:.0f} km of ground road edge outside junctions and the photo zone), water beside '
          f'{water.sum() * 2 / 1000:.1f} km; rise to Ground() p50 {np.median(rise[lw]):+.2f} p90 {np.percentile(rise[lw], 90):+.2f} '
          f'p99 {np.percentile(rise[lw], 99):+.2f} m')
    put('K_edge_km', round(ekm, 1)); put('K_water_km', round(water.sum() * 2 / 1000, 1))
    dr_ = rtree.query(KP)[0]; db_ = btree.query(KP)[0] if btree is not None else np.full(len(KP), np.inf)
    for kmh in (10, 30, 60, 130):
        step = kmh / 3.6 / 60
        for tag, run in (('_old', step), ('', max(step, 1.0))):
            wall = lw & (rise / run > 0.75); kerb = wall & (rise < 0.5)
            put(f'K_wall_kmh{kmh}{tag}', round(wall.sum() * 2 / 1000, 1)); put(f'K_wall_pct_kmh{kmh}{tag}', round(wall.mean() * 100, 2))
            put(f'K_kerbwall_kmh{kmh}{tag}', round(kerb.sum() * 2 / 1000, 1))
            if kmh == 30:
                put(f'K_route_kerbwall_kmh30{tag}', (kerb & (dr_ < 12)).sum()); put(f'K_binhai_kerbwall_kmh30{tag}', (kerb & (db_ < 12)).sum())
                put(f'K_route_wall_kmh30{tag}', (wall & (dr_ < 12)).sum()); put(f'K_binhai_wall_kmh30{tag}', (wall & (db_ < 12)).sum())
            print(f'   {kmh:3d} km/h {"old rule" if tag else "new rule"}: walls {wall.sum() * 2 / 1000:7.1f} km = {wall.mean() * 100:4.1f} % '
                  f'of the edge, with a rise < 0.5 m (kerbs) {kerb.sum() * 2 / 1000:7.1f} km')
    put('K_route_edge_samples', (dr_ < 12).sum()); put('K_binhai_edge_samples', (db_ < 12).sum())
    print(f'   edge samples within 12 m of the route {int((dr_ < 12).sum())}: kerb walls at 30 km/h {RES["K_route_kerbwall_kmh30_old"]} -> '
          f'{RES["K_route_kerbwall_kmh30"]}; Binhai {int((db_ < 12).sum())}: {RES["K_binhai_kerbwall_kmh30_old"]} -> {RES["K_binhai_kerbwall_kmh30"]}')
    print(f'({time.time() - t0:.0f} s)')
    # ---------------------------------------------------------- L lamps (CorridorWorld.BuildLamps, prototypes/lamps.py,
    # lamps_fix.py): motorway, trunk and primary ways (bridges too, no tunnels) every 45 m from 15 m on alternating
    # sides at the HWD1 half + 0.9 m (ground) or + 0.25 m and 0.55 m up (bridges); never in the photo zone. Old rule:
    # ground lamps skipped on another road (OnOtherRoad margin 0.5, |dh| < 3 without lift). New rule (FEAT-009), the
    # first that holds counts: R1 another non-tunnel carriageway + 0.5 m (+ its sidewalk where its surface is more
    # than 1 m above the lamp foot) with its surface between the lamp's road - 3 m and the lamp foot + 9.3 m; R2 another bridge deck (carriageway + 0.5 m) over the pole or the
    # head (1.9 m over the road) with underside < part top + 0.1 m and parapet top > part foot + 0.5 m; R3 an HK
    # building within 0.3 m (CorridorWorld.NearBuilding: the footprints in the pole's 32 m cell) or one of lan's
    # (OpenRoads.InBuilding); R4 a pier of section P within 1.2 m (NearPier: axis-aligned box). Categories of
    # lamps.py on the lamps each rule keeps (carriageways at the half at t): hk / lan pole (r 0.09) touching a
    # footprint; deck another deck cutting the pole (y .. y + 9.2) or the head (y + 8.75 .. 8.95); road pole in
    # another carriageway within 1.5 m of its level; barrier pole in another bridge's parapet strip (half .. + 0.47);
    # pier pole touching a pier box between its foot and top; buried a drawn surface 1 .. 9.2 m above the foot
    # (ground / bridge lamps); floating ground lamps whose nearest drawn surface below foot + 1 m is > 0.10 m lower
    # (gt1m: > 1.0 m, the pole now reaches 1 m down)
    import shapely
    LG = defaultdict(list)                  # the game's road grid reaches half + VergeW (4.5) + 0.5 m
    gmn = np.floor((np.minimum(cc.SA[:, [0, 2]], cc.SB[:, [0, 2]]) - (cc.SH + 5.0)[:, None]) / cc.CELL).astype(int)
    gmx = np.floor((np.maximum(cc.SA[:, [0, 2]], cc.SB[:, [0, 2]]) + (cc.SH + 5.0)[:, None]) / cc.CELL).astype(int)
    for i in range(len(cc.SA)):
        for gx in range(gmn[i, 0], gmx[i, 0] + 1):
            for gy in range(gmn[i, 1], gmx[i, 1] + 1): LG[(gx, gy)].append(i)
    LG = {k: np.array(v) for k, v in LG.items()}
    def near_(q, w):                        # other roads' segments in q's cell: ids, distance, half at t, height, + lift
        l = LG.get((int(np.floor(q[0] / cc.CELL)), int(np.floor(q[1] / cc.CELL))))
        if l is None: return None
        l = l[cc.SR[l] != w]
        if not len(l): return None
        a = cc.SA[l][:, [0, 2]]; ab = cc.SB[l][:, [0, 2]] - a
        t = np.clip(((q - a) * ab).sum(1) / np.maximum((ab * ab).sum(1), 1e-4), 0, 1)
        d = np.sqrt(((a + ab * t[:, None] - q) ** 2).sum(1)); ht = cc.SHA[l] + (cc.SHB[l] - cc.SHA[l]) * t
        y0 = cc.SA[l, 1] + (cc.SB[l, 1] - cc.SA[l, 1]) * t
        return l, d, ht, y0, y0 + cc.SL[l]
    def deck_(nr, foot, top, m):            # another bridge deck over the point cutting foot .. top
        l, d, ht, y0, yl = nr
        return ((cc.SF[l] & 1) > 0) & (d <= ht + m) & (yl - 1.1 < top) & (yl + 0.85 > foot + 0.5)
    LMP = []                                # way, x, y, z, over x, over z, bridge, road y
    for w, (cls, flags, width, p) in enumerate(ROADS):
        if cls > 2 or flags & (2 | 16) or len(p) < 2: continue
        hp_ = HWP[w]; acc = 15.0; k = 0; br = bool(flags & 1)
        for i in range(len(p) - 1):
            L_ = np.linalg.norm(p[i + 1] - p[i])
            t = p[min(len(p) - 1, i + 1)] - p[max(0, i - 1)]; t = t[[0, 2]]; tl = np.linalg.norm(t)
            t = t / tl if tl > 1e-6 else np.array([0.0, 1.0]); right = np.array([t[1], -t[0]])
            while acc < L_:
                side = 1.0 if (k & 1) == 0 else -1.0; k += 1
                f_ = acc / L_; c = p[i] + (p[i + 1] - p[i]) * f_; half = hp_[i] + (hp_[i + 1] - hp_[i]) * f_
                bxz = c[[0, 2]] + right * side * (half + (0.25 if br else 0.9)); acc += 45.0
                if cc.is_photo(bxz[0], bxz[1]): continue
                LMP.append((w, bxz[0], c[1] + (0.55 if br else 0.0), bxz[1], -right[0] * side, -right[1] * side, br, c[1]))
            acc -= L_
    LA = np.array(LMP, float); NL = len(LA); LX = LA[:, [1, 3]]
    hk_polys = []
    bb = open(f'{OUT}/buildings.bytes', 'rb').read(); nbd = struct.unpack_from('<I', bb, 4)[0]; o = 8; v2 = bb[3:4] == b'2'
    for _ in range(nbd):
        npt = struct.unpack_from('<H', bb, o)[0]; o += 8 + (8 if v2 else 0)
        if npt >= 3: hk_polys.append(np.frombuffer(bb, np.float32, npt * 2, o).reshape(-1, 2).astype(np.float64))
        o += npt * 8
    wj = json.load(open(f'{OUT}/world.json'))['shenzhen']   # lan's frame -> world (scanlib.py, ShenzhenToWorld)
    fz = np.array(wj['fwd']); fz /= np.linalg.norm(fz); uy = np.array(wj['up']); rx = np.cross(uy, fz); rx /= np.linalg.norm(rx); uy = np.cross(fz, rx)
    lan_polys = []
    for bl in json.load(open(os.path.join(os.path.dirname(os.path.abspath(__file__)), '../../Assets/Resources/game_data.json')))['buildings']:
        if not bl.get('p') or len(bl['p']) < 6: continue
        q = np.array(bl['p'], float).reshape(-1, 2)
        wq = (np.c_[q[:, 0], np.zeros(len(q)), q[:, 1]] * np.array(wj['scale'])) @ np.c_[rx, uy, fz].T + np.array(wj['pos'])
        lan_polys.append(wq[:, [0, 2]])
    def ptree(polys):
        g = [shapely.Polygon(q) for q in polys]; g = [x if x.is_valid else x.buffer(0) for x in g]; return shapely.STRtree(g)
    hk_t = ptree(hk_polys); lan_t = ptree(lan_polys); pts_ = shapely.points(LX[:, 0], LX[:, 1])
    def touch(tree, r):
        li, pi = tree.query(pts_, predicate='dwithin', distance=r); return li, pi
    li, pi = touch(hk_t, 0.3)               # NearBuilding: only the footprints filed in the pole's cell
    hk_mn = np.array([np.floor(q.min(0) / cc.CELL) for q in hk_polys]); hk_mx = np.array([np.floor(q.max(0) / cc.CELL) for q in hk_polys])
    pc = np.floor(LX[li] / cc.CELL)
    ok_ = ((pc >= hk_mn[pi]) & (pc <= hk_mx[pi])).all(1)
    r3 = np.zeros(NL, bool); r3[li[ok_]] = True
    r3[touch(lan_t, 0.3)[0]] = True
    c_hk = np.zeros(NL, bool); c_hk[touch(hk_t, 0.09)[0]] = True
    c_lan = np.zeros(NL, bool); c_lan[touch(lan_t, 0.09)[0]] = True
    PRL = np.array([(c[0], c[1], t_[0], t_[1], s / 2, ft, tp) for w, s, dv, lt, c, t_, ft, tp in placed])   # section P
    p_tree = cKDTree(PRL[:, :2])
    r4 = np.zeros(NL, bool); c_pier = np.zeros(NL, bool)
    for k, js in enumerate(p_tree.query_ball_point(LX, (1.2 + PRL[:, 4].max()) * 1.5)):
        for j in js:
            dx, dz = LX[k] - PRL[j, :2]; hs = PRL[j, 4]
            if abs(dx) < 1.2 + hs and abs(dz) < 1.2 + hs: r4[k] = True
            ua = abs(dx * PRL[j, 2] + dz * PRL[j, 3]); ur = abs(dx * PRL[j, 3] - dz * PRL[j, 2])
            if ua < hs + 0.09 and ur < hs + 0.09 and PRL[j, 5] < LA[k, 2] + 9.2 and PRL[j, 6] > LA[k, 2]: c_pier[k] = True
    old_skip = np.zeros(NL, bool); r1 = np.zeros(NL, bool); r2 = np.zeros(NL, bool)
    c_deck = np.zeros(NL, bool); c_road = np.zeros(NL, bool); c_bar = np.zeros(NL, bool)
    for k in range(NL):
        w, x, y, z, dx, dz, br, cy = LA[k]; w = int(w)
        nr = near_(LX[k], w)
        if nr is not None:
            l, d, ht, y0, yl = nr; nt = (cc.SF[l] & 2) == 0; isb = (cc.SF[l] & 1) > 0
            old_skip[k] = not br and (nt & (d <= ht + 0.5) & (np.abs(y0 - cy) < 3)).any()
            r1[k] = (nt & (d <= ht + 0.5 + np.where(yl > y + 1.0, SWR[cc.SR[l]], 0.0)) & (yl > cy - 3) & (yl < y + 9.3)).any()
            r2[k] = deck_(nr, y, y + 9.4, 0.5).any()
            c_deck[k] = deck_(nr, y, y + 9.2, 0.47).any()
            c_road[k] = (nt & (d < ht) & (np.abs(yl - y) < 1.5)).any()
            c_bar[k] = (isb & (d >= ht) & (d < ht + 0.47) & (np.abs(yl - y) < 1.5)).any()
        nh = near_(LX[k] + np.array([dx, dz]) * 1.9, w)
        if nh is not None:
            r2[k] |= deck_(nh, y + 8.75, y + 9.05, 0.5).any()
            c_deck[k] |= deck_(nh, y + 8.75, y + 8.95, 0.47).any()
    hs_ = SURF.heights(LX) if SURF is not None else [[] for _ in range(NL)]
    c_bur = np.zeros(NL, bool); flo = np.zeros(NL)
    for k, hk in enumerate(hs_):
        if not hk: continue
        y = LA[k, 2]; H = np.array([h for _, h in hk])
        c_bur[k] = ((H > y + 1.0) & (H < y + 9.2)).any()
        bl_ = H[H <= y + 1.0]
        if not LA[k, 6] and len(bl_): flo[k] = y - bl_.max()
    gnd = LA[:, 6] == 0
    new_r = [r1, r2 & ~r1, r3 & ~r1 & ~r2, r4 & ~r1 & ~r2 & ~r3]
    new_skip = r1 | r2 | r3 | r4
    cats = (('hk', c_hk), ('lan', c_lan), ('road', c_road), ('barrier', c_bar), ('deck', c_deck), ('pier', c_pier),
            ('buried_ground', c_bur & gnd), ('buried_bridge', c_bur & ~gnd), ('floating_gt010', flo > 0.10), ('floating_gt1m', flo > 1.0))
    dl_, sl_ = rtree.query(LX); sl_ = sl_ * 2
    print(f'L lamps: {NL} stations outside the photo zone ({int((~gnd).sum())} on bridges); old rule keeps {int((~old_skip).sum())}, '
          f'new rule {int((~new_skip).sum())} (skipped: other road R1 {int(new_r[0].sum())}, under a deck R2 {int(new_r[1].sum())}, '
          f'building R3 {int(new_r[2].sum())}, pier R4 {int(new_r[3].sum())})')
    put('L_lamps_oldrule', (~old_skip).sum()); put('L_lamps', (~new_skip).sum()); put('L_lamps_bridge', (~new_skip & ~gnd).sum())
    for nm_, v in zip(('R1', 'R2', 'R3', 'R4'), new_r): put(f'L_skip_{nm_}', v.sum())
    for cat, m_ in cats:
        mo = m_ & ~old_skip; mn_ = m_ & ~new_skip
        put(f'L_{cat}_oldrule', mo.sum()); put(f'L_{cat}', mn_.sum())
        print(f'   {cat:15s} old rule {int(mo.sum()):5d} (within 30 m of the route {int((mo & (dl_ < 30)).sum()):4d}), '
              f'new rule {int(mn_.sum()):5d} ({int((mn_ & (dl_ < 30)).sum()):4d})')
        for kk in np.nonzero(mn_ if mn_.any() else mo)[0][np.argsort(dl_[np.nonzero(mn_ if mn_.any() else mo)[0]])][:8]:
            print(f'      {"new" if mn_.any() else "old"}: s {sl_[kk]:6d} ({dl_[kk]:4.0f} m off) lamp of {rname(LA[kk, 0])} bridge {int(LA[kk, 6])} '
                  f'at x {LA[kk, 1]:.1f} z {LA[kk, 3]:.1f} y {LA[kk, 2]:.1f}' + (f' floating {flo[kk]:.2f} m' if cat.startswith('floating') else ''))
    print(f'({time.time() - t0:.0f} s)')
    # ---------------------------------------------------------- X data (prototypes/datacheck.py, parallel_under.py,
    # FEAT-010): roads (NaN points, duplicate ways, segments < 5 cm, ways wider than 25 m, ground segments steeper
    # than 30 % and structure segments steeper than 15 %); HK buildings (solid) and lan's buildings over a ground
    # carriageway shrunk by 0.5 m (> 1 m2; HK at the road's level); trees on a ground carriageway at its level or
    # reaching into a bridge deck above them; guardrail points inside a ground carriageway (0.5 m from its edge) at
    # its level; ground-road samples under the drawn sea (CorridorWorld.IsWater rule); ground-road samples with a
    # drawn ground triangle 0.05-3 m above the road; bridge points (roads.bytes, 10 m apart) over a lower-layer road
    # running along under them (|dot| >= 0.9, overlapping in plan within half + half + 0.5 m, way widths as
    # corridor_build.crossing_bounds): its height + 5.5 m above the deck (deficit), above the deck underside
    # (deck - 1.1 m; far: >= 60 m from the deck way's ends), above the deck road. Route counts: within 8 m of
    # the corridor / Binhai route line. Carriageways at cc.SH
    import collections
    def gnd_v(x, z):                        # ground() for arrays
        u = np.clip((x - gX0) / gS, 0, gC - 1.0); v = np.clip((z - gZ0) / gS, 0, gR - 1.0)
        c = np.minimum(u.astype(int), gC - 2); r = np.minimum(v.astype(int), gR - 2); fu = u - c; fv = v - r
        return (G20[r, c] * (1 - fu) + G20[r, c + 1] * fu) * (1 - fv) + (G20[r + 1, c] * (1 - fu) + G20[r + 1, c + 1] * fu) * fv
    def xreport(key, tag, items, fmt):
        """items: (x, z, ...); prints and puts the count and its corridor / Binhai route counts"""
        dr = [rtree.query([it[0], it[1]]) for it in items]
        nr = [(k_ * 2, it) for (d, k_), it in zip(dr, items) if d < 8]
        nb = sum(1 for it in items if btree is not None and btree.query([it[0], it[1]])[0] < 8)
        print(f'{tag}: {len(items)}; on the corridor route {len(nr)}, Binhai {nb}')
        put(key, len(items)); put(f'{key}_route', len(nr)); put(f'{key}_binhai', nb)
        for s_, it in (sorted(nr, key=lambda x: x[0])[:8] or [(-1, it) for it in items[:4]]):
            print(f'     s {s_:6d}  ' + fmt(it))
    def xhits(Q):                           # per point: (segment, distance, height incl. lift, half) of the carriageways holding it
        out = []
        for q in Q:
            l = cc.grid.get((int(np.floor(q[0] / cc.CELL)), int(np.floor(q[1] / cc.CELL))))
            if not l: out.append([]); continue
            l = np.array(l); a = cc.SA[l][:, [0, 2]]; ab = cc.SB[l][:, [0, 2]] - a
            t = np.clip(((q - a) * ab).sum(1) / np.maximum((ab * ab).sum(1), 1e-4), 0, 1)
            d = np.sqrt(((a + ab * t[:, None] - q) ** 2).sum(1)); hy = cc.SA[l, 1] + (cc.SB[l, 1] - cc.SA[l, 1]) * t + cc.SL[l]
            m = d < cc.SH[l]
            out.append(list(zip(l[m].tolist(), d[m].tolist(), hy[m].tolist(), cc.SH[l][m].tolist())))
        return out
    XL = np.linalg.norm(cc.SB[:, [0, 2]] - cc.SA[:, [0, 2]], axis=1)
    put('X_nan_ways', sum(int(~np.isfinite(r_[3]).all()) for r_ in ROADS)); put('X_short_segs', (XL < 0.05).sum())
    keys_ = collections.Counter()
    for r_ in ROADS:
        q = np.round(r_[3][:, [0, 2]], 1); keys_[min(q.tobytes(), q[::-1].tobytes())] += 1
    put('X_dup_ways', sum(v - 1 for v in keys_.values() if v > 1))
    print(f'X data: ways with NaN/inf points {RES["X_nan_ways"]}; segments < 0.05 m {RES["X_short_segs"]}; duplicate ways {RES["X_dup_ways"]}')
    xreport('X_wide_ways', 'ways wider than 25 m', [(ROADS[w][3][len(ROADS[w][3]) // 2, 0], ROADS[w][3][len(ROADS[w][3]) // 2, 2], w)
                                                    for w in range(n - 1) if ROADS[w][2] > 25], lambda it: f'{rname(it[2])} {ROADS[it[2]][2]:.1f} m')
    xgr = np.abs(cc.SB[:, 1] - cc.SA[:, 1]) / np.maximum(XL, 1e-3)
    for key, tag, sel in (('X_steep_ground', 'ground segments steeper than 30 %', (cc.SF == 0) & (cc.SR != PEAK) & (XL > 2) & (xgr > 0.30)),
                          ('X_steep_struct', 'bridge/tunnel segments steeper than 15 %', (cc.SF != 0) & (XL > 2) & (xgr > 0.15))):
        xreport(key, tag, [((cc.SA[k, 0] + cc.SB[k, 0]) / 2, (cc.SA[k, 2] + cc.SB[k, 2]) / 2, k) for k in np.nonzero(sel)[0]],
                lambda it: f'{rname(cc.SR[it[2]])} {xgr[it[2]] * 100:.0f} % ({XL[it[2]]:.1f} m)')
    # buildings over ground-road carriageways (shrunk by 0.5 m)
    xg = np.nonzero((cc.SF == 0) & (cc.SR != PEAK) & (XL > 0.05))[0]
    caps_ = shapely.buffer(shapely.linestrings(np.stack([cc.SA[xg][:, [0, 2]], cc.SB[xg][:, [0, 2]]], 1)), np.maximum(cc.SH[xg] - 0.5, 0.2), quad_segs=2)
    ctree_ = shapely.STRtree(caps_)
    def road_h_(k, x, z):
        s = xg[k]; a = cc.SA[s][[0, 2]]; ab = cc.SB[s][[0, 2]] - a
        t = np.clip(np.dot([x - a[0], z - a[1]], ab) / max(np.dot(ab, ab), 1e-4), 0, 1)
        return cc.SA[s, 1] + (cc.SB[s, 1] - cc.SA[s, 1]) * t + cc.SL[s]
    bp_ = []; bh_ = []; o = 8
    for _ in range(nbd):
        npt, kind, photo = struct.unpack_from('<HBB', bb, o); hb_ = struct.unpack_from('<f', bb, o + 4)[0]; o += 8 + (8 if v2 else 0)
        q = np.frombuffer(bb, np.float32, npt * 2, o).reshape(-1, 2).astype(np.float64); o += npt * 8
        if npt < 3: continue
        pg = shapely.Polygon(q); bp_.append(pg if pg.is_valid else pg.buffer(0))
        g_ = float(np.min(gnd_v(q[:, 0], q[:, 1]))); bh_.append((g_ - 1.5, g_ + hb_, photo))
    hits_ = {}
    for b_, c_ in zip(*ctree_.query(np.array(bp_, dtype=object), predicate='intersects')):
        ip = shapely.intersection(bp_[b_], caps_[c_])
        if ip.is_empty or ip.area < 1.0: continue
        rp = ip.representative_point(); hy = road_h_(c_, rp.x, rp.y)
        if bh_[b_][0] < hy + 0.3 < bh_[b_][1] and (b_ not in hits_ or ip.area > hits_[b_][3]):
            hits_[b_] = (rp.x, rp.y, int(cc.SR[xg[c_]]), ip.area, bh_[b_][2])
    xreport('X_bld_hk_on_road', 'HK buildings (solid) over a ground road carriageway (> 1 m2)', list(hits_.values()),
            lambda it: f'{rname(it[2])} at x {it[0]:.1f} z {it[1]:.1f}, {it[3]:.0f} m2 on the road, photomesh {it[4]}')
    lp_ = [shapely.Polygon(q) for q in lan_polys]; lp_ = [x if x.is_valid else x.buffer(0) for x in lp_]; lh_ = {}
    for b_, c_ in zip(*ctree_.query(np.array(lp_, dtype=object), predicate='intersects')):
        ip = shapely.intersection(lp_[b_], caps_[c_])
        if ip.is_empty or ip.area < 1.0: continue
        rp = ip.representative_point()
        if b_ not in lh_ or ip.area > lh_[b_][3]: lh_[b_] = (rp.x, rp.y, int(cc.SR[xg[c_]]), ip.area)
    xreport('X_bld_lan_on_road', "lan's Shenzhen buildings over a corridor ground road carriageway (> 1 m2)", list(lh_.values()),
            lambda it: f'{rname(it[2])} at x {it[0]:.1f} z {it[1]:.1f}, {it[3]:.0f} m2')
    # trees
    tb = open(f'{OUT}/trees.bytes', 'rb').read(); nt = struct.unpack_from('<I', tb, 4)[0]
    TR_ = np.frombuffer(tb, np.uint8, nt * 12, 8).reshape(nt, 12)
    TX = TR_[:, 0:4].copy().view(np.float32).ravel().astype(float); TZ = TR_[:, 4:8].copy().view(np.float32).ravel().astype(float)
    TH = TR_[:, 8:10].copy().view(np.uint16).ravel() / 100.0; TG = gnd_v(TX, TZ) - 0.3
    tr_road = []; tr_deck = []
    for k, cov in enumerate(xhits(np.c_[TX, TZ])):
        for s, d, hy, hf in cov:
            if cc.SF[s] & 2: continue
            if not cc.SF[s] and abs(hy - TG[k]) < 1.5: tr_road.append((TX[k], TZ[k], int(cc.SR[s]))); break
            if cc.SF[s] & 1 and hy - 1.1 < TG[k] + TH[k] and hy > TG[k] + 1.5: tr_deck.append((TX[k], TZ[k], int(cc.SR[s]), TH[k], hy - TG[k])); break
    print(f'trees: {nt}'); put('X_trees', nt)
    xreport('X_trees_on_road', '  trees on a ground road carriageway', tr_road, lambda it: f'{rname(it[2])} at x {it[0]:.1f} z {it[1]:.1f}')
    xreport('X_trees_in_deck', '  trees reaching into a bridge deck above them', tr_deck,
            lambda it: f'{rname(it[2])} at x {it[0]:.1f} z {it[1]:.1f}, tree {it[3]:.0f} m, deck {it[4]:.1f} m up')
    # guardrails
    rb = open(f'{OUT}/rails.bytes', 'rb').read(); nl = struct.unpack_from('<I', rb, 4)[0]; o = 8; RPX = []
    for _ in range(nl):
        npt = struct.unpack_from('<H', rb, o)[0]; o += 4
        RPX.append(np.frombuffer(rb, np.float32, npt * 3, o).reshape(-1, 3).astype(float)); o += npt * 12
    RPX = np.vstack(RPX); rh_ = []
    for k, cov in enumerate(xhits(RPX[:, [0, 2]])):
        for s, d, hy, hf in cov:
            if not cc.SF[s] and d < hf - 0.5 and abs(hy - RPX[k, 1]) < 1.0: rh_.append((RPX[k, 0], RPX[k, 2], int(cc.SR[s]))); break
    xreport('X_rails_in_road', f'guardrail points (of {len(RPX)}, 4 m apart) inside a ground road carriageway (0.5 m from its edge) at its level',
            rh_, lambda it: f'{rname(it[2])} at x {it[0]:.1f} z {it[1]:.1f}')
    # ground-road samples (2 m, section B's): under the drawn sea, drawn ground above the road
    hg = open(f'{OUT}/heightgrid.bytes', 'rb').read()
    hrows, hcols = struct.unpack_from('<II', hg, 4); hx0, hz0, hst = struct.unpack_from('<3f', hg, 12)
    HG = np.frombuffer(hg, np.float32, hrows * hcols, 24).astype(float); MK = np.frombuffer(hg, np.uint8, hrows * hcols, 24 + hrows * hcols * 4)
    put('X_grid_nan', (~np.isfinite(HG)).sum())
    print(f'heightgrid {hrows} x {hcols}: NaN {RES["X_grid_nan"]}, min {np.nanmin(HG):.1f} max {np.nanmax(HG):.1f}')
    def sea_(x, z): return geoid_ - (x * x + z * z) / (2 * 6371000.0)
    gq = np.nonzero(g & (SRD != PEAK))[0]; okq = XL[SSEG[gq]] > 0.05; gq = gq[okq]
    QX, QZ, QH = SX[gq], SZ[gq], SHH[gq]
    c = np.floor((QX - hx0) / hst).astype(int); r = np.floor((QZ - hz0) / hst).astype(int)
    inb = (c >= 0) & (r >= 0) & (c < hcols - 1) & (r < hrows - 1); c = np.clip(c, 0, hcols - 2); r = np.clip(r, 0, hrows - 2)
    def cw(k):
        return (MK[k] == 1) | (HG[k] >= sea_(hx0 + (k % hcols) * hst, hz0 + (k // hcols) * hst) + 0.3)
    a = r * hcols + c
    wc = cw(a) & cw(a + 1) & cw(a + hcols) & cw(a + hcols + 1) & ((MK[a] == 1) | (MK[a + 1] == 1) | (MK[a + hcols] == 1) | (MK[a + hcols + 1] == 1))
    fl_ = inb & wc & (gnd_v(QX, QZ) < sea_(QX, QZ) + 0.25) & (QH < sea_(QX, QZ) + 0.05)
    xreport('X_flooded', f'ground-road samples (of {len(QX)}, 2 m) under the drawn sea',
            [(QX[k], QZ[k], int(SRD[gq[k]]), QH[k] - sea_(QX[k], QZ[k])) for k in np.nonzero(fl_)[0]],
            lambda it: f'{rname(it[2])} at x {it[0]:.1f} z {it[1]:.1f}, road {it[3]:+.2f} m vs the sea')
    if SURF is not None:
        pos_ = np.full(len(SX), -1); pos_[gi] = np.arange(len(gi)); gl_ = []
        for k, s in enumerate(gq):
            hk = GHS[pos_[s]]; up_ = [h - QH[k] for kk, h in hk if kk in (0, 1) and h - QH[k] < 3.0]
            if up_ and max(up_) > 0.05: gl_.append((QX[k], QZ[k], int(SRD[s]), max(up_)))
        xreport('X_grass_on_road', 'ground-road centre samples with drawn ground 0.05-3 m above the road', gl_,
                lambda it: f'{rname(it[2])} at x {it[0]:.1f} z {it[1]:.1f}, ground +{it[3]:.2f} m')
    # bridge decks over a lower-layer road running along under them
    if RI is None: print('X parallel: needs --names (OSM layers); skipped')
    else:
        PX_, PY_, PZ_, PW_, PH_, PL_, PD_, PS_ = [], [], [], [], [], [], [], []
        for w in range(n - 1):
            p = ROADS[w][3]; d = np.gradient(p[:, [0, 2]], axis=0); d /= np.linalg.norm(d, axis=1, keepdims=True) + 1e-9
            s = np.r_[0, np.cumsum(np.linalg.norm(np.diff(p[:, [0, 2]], axis=0), axis=1))]
            PX_.append(p[:, 0]); PZ_.append(p[:, 2]); PY_.append(p[:, 1]); PW_.append(np.full(len(p), w)); PH_.append(np.full(len(p), ROADS[w][2] / 2))
            PL_.append(np.full(len(p), RI[w]['layer'])); PD_.append(d); PS_.append(np.minimum(s, s[-1] - s))
        PX_, PY_, PZ_, PW_, PH_, PL_ = map(np.concatenate, (PX_, PY_, PZ_, PW_, PH_, PL_)); PD_ = np.vstack(PD_); PS_ = np.concatenate(PS_)
        PF_ = FL[PW_]; ptree_ = cKDTree(np.c_[PX_, PZ_]); pbr = np.nonzero((PF_ & 1) > 0)[0]; prow = []
        for k, js in zip(pbr, ptree_.query_ball_point(np.c_[PX_[pbr], PZ_[pbr]], 16.0)):
            js = np.array(js, int); js = js[(PW_[js] != PW_[k]) & (PL_[js] < PL_[k]) & ((PF_[js] & 2) == 0)]
            if not len(js): continue
            dd = np.hypot(PX_[js] - PX_[k], PZ_[js] - PZ_[k])
            js = js[(dd < PH_[js] + PH_[k] + 0.5) & (np.abs((PD_[js] * PD_[k]).sum(1)) >= 0.9)]
            if not len(js): continue
            j = js[np.argmax(PY_[js])]; prow.append((PY_[j] + 5.5 - PY_[k], PY_[j] - PY_[k], k, j))
        Dp = np.array([x[0] for x in prow]); Vp = np.array([x[1] for x in prow]); Kp = np.array([x[2] for x in prow], int)
        farp = PS_[Kp] >= 60 if len(Kp) else np.zeros(0, bool)
        put('X_parallel_bridge_points', len(pbr)); put('X_parallel_overlap', len(prow))
        put('X_parallel_deficit', (Dp > 0).sum()); put('X_parallel_deficit_far', (farp & (Dp > 0)).sum())
        put('X_parallel_above_underside', (Vp > -1.1).sum()); put('X_parallel_far_above_underside', (farp & (Vp > -1.1)).sum())
        put('X_parallel_above_road', (Vp > 0).sum()); put('X_parallel_ways', len({int(PW_[k]) for k, v in zip(Kp, Vp) if v > -1.1}))
        onr = sorted([(rtree.query([PX_[k], PZ_[k]]), k, j, v) for d_, v, k, j in prow if v > -1.1], key=lambda x: x[0][1])
        onr = [x for x in onr if x[0][0] < 8]
        put('X_parallel_above_underside_route', len(onr))
        print(f'X parallel: bridge points {len(pbr)} (10 m); over a parallel lower-layer road overlapping in plan {len(prow)}; clearance deficit '
              f'(that road + 5.5 m above the deck) {RES["X_parallel_deficit"]} ({RES["X_parallel_deficit_far"]} >= 60 m from the way ends); '
              f'that road above the deck underside {RES["X_parallel_above_underside"]} ({RES["X_parallel_far_above_underside"]} >= 60 m from '
              f'the way ends), above the deck road {RES["X_parallel_above_road"]}; bridge ways {RES["X_parallel_ways"]}; on the corridor route {len(onr)}')
        for (d_, kk), k, j, v in onr[:15]:
            print(f'     s {kk * 2:6d} deck {rname(PW_[k])} (layer {PL_[k]}) y {PY_[k]:.1f}; under it {rname(PW_[j])} (layer {PL_[j]}) at {v:+.1f} m; '
                  f'{PS_[k]:.0f} m from the deck way end')
    print(f'({time.time() - t0:.0f} s)')
    # ---------------------------------------------------------- J interchanges (interchange.py, road-fix-2): where
    # roads meet at merges, diverges and overlapping decks, on the current game rules (every barrier drawn).
    # Route lists: within 15 m of the --track line (2 m points); _binhai: of binhai_track.json
    IXP = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'interchange.py')
    spec_ = importlib.util.spec_from_file_location('interchange', IXP)
    ix = importlib.util.module_from_spec(spec_); spec_.loader.exec_module(ix)
    IXS = ix.State(cc, ROADS, HWP, PEAK)
    IXR = ix.Rules(IXS, LANES)             # the game's new rules (CorridorWorld.LoadRoads / BarrierBlocks, FEAT-002)
    def jnear(tree, xz):
        """(distance, route s) of points xz (N x 2) to a track's 2 m points; inf without the track"""
        xz = np.asarray(xz, float).reshape(-1, 2)
        if tree is None or not len(xz): return np.full(len(xz), np.inf), np.zeros(len(xz), int)
        d, k = tree.query(xz); return d, k * 2
    def jkm(k, m): put(k, round(float(m) / 1000, 2))
    def jm2(k, a): put(k, int(round(float(a))))
    def jside(s): return 'L' if s < 0 else 'R'
    print(f'J interchanges: {len(IXS.STRUCT)} structure ways, partners {len(IXS.pairs)} pairs')
    for kind in ('bridge', 'tunnel'):
        j1r = ix.j1(IXS, kind); pre = f'J1_{kind}'
        acc = j1r['acc']; wm = j1r['within_m']; pm = j1r['passable_m']
        print(f'J1 {kind} barriers ({j1r["ways"]} ways): {j1r["total_m"] / 1000:.1f} km of barrier line (both sides); inside another '
              f'carriageway (not the way, not its partners) within {ix.NEAR} m of the deck:')
        jkm(f'{pre}_barrier_km', j1r['total_m'])
        for bd in ('same', 'near'):
            sub = {k: v for k, v in acc.items() if k[0] == bd}
            print(f'  {bd} (|dh| {"< 0.5" if bd == "same" else "0.5-2.5"} m): {wm.get(bd, 0) / 1000:.2f} km, passable for the car (J1c: '
                  f'Query from the deck at edge + 0.6 m finds a road) {pm.get(bd, 0) / 1000:.2f} km')
            jkm(f'{pre}_{bd}_km', wm.get(bd, 0)); jkm(f'{pre}_{bd}_passable_km', pm.get(bd, 0))
            for rel in ('junction', 'parallel-same', 'parallel-opposite', 'crossing'):
                jkm(f'{pre}_{bd}_{rel.replace("-", "_")}_km', sum(v for k, v in sub.items() if k[1] == rel))
            jkm(f'{pre}_{bd}_cap_km', sum(v for k, v in sub.items() if k[3] == 'cap'))
            for k, v in sorted(sub.items(), key=lambda kv: -kv[1]): print(f'      {k[1]:17s} other {k[2]:6s} {k[3]:3s} {v / 1000:7.2f} km')
        jkm(f'{pre}_passable_km', sum(pm.values())); jkm(f'{pre}_within_km', sum(wm.values()))
        st = j1r['stretches']
        for bd in ('same', 'near'):
            s2 = [x for x in st if x['band'] == bd]
            print(f'  stretches >= {ix.STRETCH:.0f} m, {bd}: {len(s2)} ({sum(x["L"] for x in s2) / 1000:.2f} km, {len({x["w"] for x in s2})} ways); '
                  + ', '.join(f'{rel} {sum(x["rel"] == rel for x in s2)}' for rel in ('junction', 'parallel-same', 'parallel-opposite', 'crossing')))
            put(f'{pre}_{bd}_stretches', len(s2)); jkm(f'{pre}_{bd}_stretch_km', sum(x['L'] for x in s2))
            put(f'{pre}_{bd}_ways', len({x['w'] for x in s2}))
        q0 = [x['q0'] for x in st]; q1 = [x['q1'] for x in st]
        for tag, tree in (('route', rtree), ('binhai', btree)):
            d0, s0 = jnear(tree, q0); d1, s1 = jnear(tree, q1)
            on = sorted([(min(s0[k], s1[k]), min(d0[k], d1[k]), st[k]) for k in range(len(st)) if min(d0[k], d1[k]) < 15], key=lambda x: (x[0], x[2]['w']))
            put(f'{pre}_stretches_{tag}', len(on)); put(f'{pre}_stretch_m_{tag}', int(round(sum(x[2]['L'] for x in on))))
            put(f'{pre}_spots_{tag}', len({x[0] // 100 for x in on}))
            if tag == 'binhai' and A_.track == 'binhai_track.json': continue
            print(f'  stretches within 15 m of {"the " + A_.track + " line" if tag == "route" else "binhai_track.json"}: {len(on)} '
                  f'({sum(x[2]["L"] for x in on):.0f} m) at {len({x[0] // 100 for x in on})} 100 m spots')
            if tag == 'binhai' and A_.track != 'route_track.json': continue
            for s_, d_, x in on:
                print(f'    s {s_:6d} ({d_:4.1f} m off) {x["L"]:5.1f} m {x["band"]:4s} {x["rel"]:17s} {rname(x["w"])} {jside(x["side"])} in '
                      f'{rname(x["v"])} ({x["kind"]}{", cap" if x["cap"] else ""}) max|dh| {x["mdh"]:.2f} x {x["q0"][0]:.1f} z {x["q0"][1]:.1f}')
        print('  longest:')
        for x in sorted(st, key=lambda x: -x['L'])[:15]:
            print(f'    {x["L"]:6.1f} m {x["band"]:4s} {x["rel"]:17s} {rname(x["w"])} {jside(x["side"])} in {rname(x["v"])} ({x["kind"]}) '
                  f'x {x["q0"][0]:.1f} z {x["q0"][1]:.1f}')
        # the new rules: a sample is not drawn where another carriageway (any segment of another road, not a
        # partner) holds it within BARRIER_LEVEL of the deck; drawn ones are solid (BarrierBlocks)
        jn = ix.j1_new(IXS, IXR, kind); pn = f'{pre}_new'
        drop = {k_[1:]: v for k_, v in IXR.dropped.items() if k_[0] == kind}
        print(f'  new rule (FEAT-002): drawn {jn["drawn_m"] / 1000:.2f} km, not drawn {jn["dropped_m"] / 1000:.2f} km (another carriageway '
              f'holds the sample within {ix.BARRIER_LEVEL} m of the deck); drawn and inside another carriageway: same level '
              f'{jn["same_m"] / 1000:.2f} km (must be 0), 0.5-2.5 m {jn["near_m"] / 1000:.2f} km (solid now); drawn and passable for the '
              f'car (J1c with BarrierBlocks) {jn["passable_m"] / 1000:.2f} km (must be 0)')
        jkm(f'{pn}_drawn_km', jn['drawn_m']); jkm(f'{pn}_dropped_km', jn['dropped_m'])
        jkm(f'{pn}_drawn_same_km', jn['same_m']); jkm(f'{pn}_drawn_near_km', jn['near_m']); jkm(f'{pn}_passable_km', jn['passable_m'])
        for rel in ('junction', 'parallel-same', 'parallel-opposite', 'crossing'):
            jkm(f'{pn}_dropped_{rel.replace("-", "_")}_km', sum(v for k_, v in drop.items() if k_[0] == rel))
        for ok_ in ('bridge', 'tunnel', 'ground'):
            jkm(f'{pn}_dropped_{ok_}_km', sum(v for k_, v in drop.items() if k_[1] == ok_))
        for k_, v in sorted(drop.items(), key=lambda kv: -kv[1]): print(f'      not drawn: {k_[0]:17s} other {k_[1]:6s} {v / 1000:7.2f} km')
        for row in jn['rows'][:15]:
            print(f'    passable: {rname(row[0])} {jside(row[1])} segment {row[2]} sample {row[3]} into {rname(row[5])} x {row[4][0]:.1f} z {row[4][1]:.1f}')
        print(f'({time.time() - t0:.0f} s)')
    # route road changes across a drawn barrier (the 2 m drive with the picked segments, BarrierBlocks as
    # PeakRoadGame.StepCorridor): the --track, and binhai_track.json in the corridor run
    for tag, trk in (('route', A_.track), ('binhai', 'binhai_track.json')):
        if tag == 'binhai' and (A_.track != 'route_track.json' or not os.path.exists(f'{OUT}/{trk}')): continue
        TP = P if tag == 'route' else np.array(json.load(open(f'{OUT}/{trk}', encoding='utf-8'))['points'])
        recj = ix.route_drive(cc, TP); nch = 0; xs = []
        for kk in range(1, len(TP)):
            ra_, rb_ = recj[kk - 1], recj[kk]
            if ra_ is None or rb_ is None or ra_[2] == rb_[2]: continue
            nch += 1
            if IXR.blocks(ra_, rb_, TP[kk - 1, :2], TP[kk, :2]): xs.append((kk * 2, ra_[2], rb_[2]))
        sfx = '' if tag == 'route' else '_binhai'
        put(f'J1_new_route_changes{sfx}', nch); put(f'J1_new_route_crossings{sfx}', len(xs))
        print(f'J1 new rule: road changes of the {trk} 2 m drive across a drawn barrier (BarrierBlocks): {len(xs)} of {nch} (must be 0)'
              + ''.join(f'\n    s {s_:6d} {rname(a_)} -> {rname(b_)}' for s_, a_, b_ in xs[:15]))
    j24 = ix.j2_j4(IXS); notches = sorted(j24['notches'], key=lambda x: -x[0]); caps = sorted(j24['caps'], key=lambda x: -x[0])
    def jend_xz(w, i): return ROADS[w][3][i, [0, 2]]
    nd_r = jnear(rtree, [jend_xz(w, i) for _, w, i, _ in notches]); nd_b = jnear(btree, [jend_xz(w, i) for _, w, i, _ in notches])
    cd_r = jnear(rtree, [jend_xz(w, i) for _, w, i, _ in caps]); cd_b = jnear(btree, [jend_xz(w, i) for _, w, i, _ in caps])
    print(f'J2 drivable caps with nothing drawn (structure way ends at points of 3+ way points, {j24["nodes"]} such points; 36 polar samples): '
          f'{len(caps)} ends, {sum(c[0] for c in caps):.0f} m2; > 5 m2 {sum(c[0] > 5 for c in caps)}; bridges '
          f'{sum(IXS.kind(c[1]) == "bridge" for c in caps)} ({sum(c[0] for c in caps if IXS.kind(c[1]) == "bridge"):.0f} m2), tunnels '
          f'{sum(IXS.kind(c[1]) == "tunnel" for c in caps)} ({sum(c[0] for c in caps if IXS.kind(c[1]) == "tunnel"):.0f} m2); within 15 m of the '
          f'track line {int((cd_r[0] < 15).sum())} ({sum(c[0] for c, d in zip(caps, cd_r[0]) if d < 15):.0f} m2), 30 m {int((cd_r[0] < 30).sum())}')
    put('J2_ends', len(caps)); jm2('J2_m2', sum(c[0] for c in caps)); put('J2_gt5m2', sum(c[0] > 5 for c in caps))
    for kind in ('bridge', 'tunnel'):
        put(f'J2_{kind}_ends', sum(IXS.kind(c[1]) == kind for c in caps)); jm2(f'J2_{kind}_m2', sum(c[0] for c in caps if IXS.kind(c[1]) == kind))
    for tag, (dd, _) in (('route', cd_r), ('binhai', cd_b)):
        put(f'J2_ends_{tag}', int((dd < 15).sum())); jm2(f'J2_m2_{tag}', sum(c[0] for c, d in zip(caps, dd) if d < 15))
    for k in sorted(np.nonzero(cd_r[0] < 15)[0], key=lambda k: cd_r[1][k]):
        a, w, i, na = caps[k]; xz = jend_xz(w, i)
        print(f'    s {cd_r[1][k]:6d} ({cd_r[0][k]:4.1f} m off) {rname(w)} ({IXS.kind(w)}) end {i}: {a:5.1f} m2 ({na} of 36 samples) x {xz[0]:.1f} z {xz[1]:.1f}')
    print(f'J4 width notches (such a structure end whose half exceeds every other way\'s half there by > 0.5 m): {len(notches)} '
          f'(bridges {sum(IXS.kind(x[1]) == "bridge" for x in notches)}, tunnels {sum(IXS.kind(x[1]) == "tunnel" for x in notches)}; '
          f'> 1 m {sum(x[0] > 1 for x in notches)}, > 2 m {sum(x[0] > 2 for x in notches)}, max {notches[0][0] if notches else 0:.2f} m); '
          f'within 15 m of the track line {int((nd_r[0] < 15).sum())}, 30 m {int((nd_r[0] < 30).sum())}')
    put('J4_ends', len(notches)); put('J4_bridge', sum(IXS.kind(x[1]) == 'bridge' for x in notches))
    put('J4_tunnel', sum(IXS.kind(x[1]) == 'tunnel' for x in notches)); put('J4_gt1m', sum(x[0] > 1 for x in notches))
    put('J4_gt2m', sum(x[0] > 2 for x in notches)); put('J4_max_m', round(float(notches[0][0]) if notches else 0.0, 2))
    put('J4_ends_route', int((nd_r[0] < 15).sum())); put('J4_ends_binhai', int((nd_b[0] < 15).sum()))
    for k in sorted(np.nonzero(nd_r[0] < 15)[0], key=lambda k: nd_r[1][k]):
        dw, w, i, others = notches[k]; xz = jend_xz(w, i)
        print(f'    s {nd_r[1][k]:6d} ({nd_r[0][k]:4.1f} m off) {rname(w)} ({IXS.kind(w)}) end {i} half {HWP[w][i]:.2f} sticks out {dw:.2f} m past '
              f'{", ".join(rname(v) for v, j in others)} x {xz[0]:.1f} z {xz[1]:.1f}')
    for dw, w, i, others in notches[:10]:
        xz = jend_xz(w, i); print(f'    worst {dw:.2f} m {rname(w)} ({IXS.kind(w)}) x {xz[0]:.1f} z {xz[1]:.1f}')
    # the new rules: a bridge end whose cap has a sample nothing covers gets an apron (drawn, its parapet
    # along the arc); J2 caps / J4 notches at ends without one are left
    capl = [c for c in caps if (c[1], c[2]) not in IXR.aprons]; notl = [x for x in notches if (x[1], x[2]) not in IXR.aprons]
    cl_r = jnear(rtree, [jend_xz(w, i) for _, w, i, _ in capl]); cl_b = jnear(btree, [jend_xz(w, i) for _, w, i, _ in capl])
    nl_r = jnear(rtree, [jend_xz(w, i) for _, w, i, _ in notl]); nl_b = jnear(btree, [jend_xz(w, i) for _, w, i, _ in notl])
    print(f'J2/J4 new rule (FEAT-002): cap aprons {len(IXR.aprons)} (bridge way ends; arc pieces with a parapet {IXR.arcs} of '
          f'{ix.ARC * len(IXR.aprons)}); caps left with nothing drawn {len(capl)} ({sum(c[0] for c in capl):.0f} m2: bridges '
          f'{sum(IXS.kind(c[1]) == "bridge" for c in capl)}, tunnels {sum(IXS.kind(c[1]) == "tunnel" for c in capl)}), within 15 m of the '
          f'track line {int((cl_r[0] < 15).sum())}; notches without an apron {len(notl)} (bridges {sum(IXS.kind(x[1]) == "bridge" for x in notl)}, '
          f'tunnels {sum(IXS.kind(x[1]) == "tunnel" for x in notl)}), within 15 m of the track line {int((nl_r[0] < 15).sum())}')
    put('J2_new_aprons', len(IXR.aprons)); put('J2_new_apron_arcs', IXR.arcs)
    put('J2_new_ends', len(capl)); jm2('J2_new_m2', sum(c[0] for c in capl))
    for kind in ('bridge', 'tunnel'):
        put(f'J2_new_{kind}_ends', sum(IXS.kind(c[1]) == kind for c in capl)); jm2(f'J2_new_{kind}_m2', sum(c[0] for c in capl if IXS.kind(c[1]) == kind))
        put(f'J4_new_{kind}', sum(IXS.kind(x[1]) == kind for x in notl))
    put('J2_new_ends_route', int((cl_r[0] < 15).sum())); put('J2_new_ends_binhai', int((cl_b[0] < 15).sum()))
    put('J4_new_ends', len(notl)); put('J4_new_ends_route', int((nl_r[0] < 15).sum())); put('J4_new_ends_binhai', int((nl_b[0] < 15).sum()))
    for a, w, i, na in capl:
        xz = jend_xz(w, i); print(f'    left: {rname(w)} ({IXS.kind(w)}) end {i}: {a:5.1f} m2 x {xz[0]:.1f} z {xz[1]:.1f}')
    # the drawn apron shapes (the half disc minus other carriageways at its level) against the other roads' drawn
    # surfaces: an apron over a ribbon showed as a flat patch hiding the decks' markings (road-fix-2 CI, road_11)
    apc = ix.apron_check(IXS, IXR)
    print(f'J2 aprons drawn (half disc minus the other carriageways within {ix.BARRIER_LEVEL} m): {apc["drawn_m2"]:.0f} of {apc["disc_m2"]:.0f} m2 '
          f'in {sum(len(p) for p in IXR.pieces.values())} pieces; 0.25 m samples in them where another road\'s drawn surface is within '
          f'{ix.BARRIER_LEVEL} m and the apron is not 1 cm under it: {apc["above"]} of {apc["samples"]} (max {apc["above_max"]:.2f} m); '
          f'uncovered cap samples the pieces miss {apc["bare_missed"]} of {apc["bare"]}')
    for w, i, v, x, z, ex in apc['above_rows'][:10]:
        print(f'    above: {rname(w)} end {i} over {rname(v)} ({IXS.kind(v)}) by {ex:.2f} m x {x:.1f} z {z:.1f}')
    jm2('J2_new_apron_drawn_m2', apc['drawn_m2']); put('J2_new_apron_above', apc['above']); put('J2_new_apron_missed', apc['bare_missed'])
    print(f'({time.time() - t0:.0f} s)')
    j35 = ix.j3_j5(IXS); ar = j35['area']; dp = j35['deck_pts']
    print(f'J3 deck ribbons ({j35["tot_m2"] / 1e6:.3f} km2 of structure ribbon, 5 samples per 2 m) inside another structure ribbon\'s interior '
          f'(|dh| < 0.5 m) or a ground carriageway (|dh| < 0.3 m), counted from both ribbons:')
    for k, v in sorted(ar.items()): print(f'      {k[0]:6s} |dh| {k[1]:9s} {k[2]:8s} {v:9.0f} m2')
    for sur, bands in (('deck', ('<0.03', '0.03-0.10', '0.10-0.5')), ('ground', ('<0.03', '0.03-0.10', '0.10-0.3'))):
        for bd in bands:
            jm2(f'J3_{sur}_{bd.replace("<", "lt").replace("-", "_").replace(".", "")}_m2', sum(v for k, v in ar.items() if k[0] == sur and k[1] == bd))
    for tag, tree in (('route', rtree), ('binhai', btree)):
        d_, s_ = jnear(tree, dp[:, :2].astype(float) if len(dp) else np.zeros((0, 2)))
        m_ = d_ < 15; spots_ = defaultdict(float)
        for k in np.nonzero(m_)[0]: spots_[int(s_[k]) // 100 * 100] += float(dp[k, 2])
        jm2(f'J3_deck_m2_{tag}', sum(spots_.values())); put(f'J3_spots_{tag}', len(spots_))
        if tag == 'binhai' and A_.track == 'binhai_track.json': continue
        print(f'  deck/deck within 15 m of {"the track line" if tag == "route" else "binhai_track.json"}: {sum(spots_.values()):.0f} m2 at '
              f'{len(spots_)} 100 m spots: ' + ', '.join(f'{s} ({v:.0f})' for s, v in sorted(spots_.items())))
    # the new rule: draw order (a structure ribbon vertex inside a higher-priority deck drawn DECK_DROP lower)
    j3n = ix.j3_new(IXS, IXR)
    print(f'J3 new rule (FEAT-002 draw order): {IXR.lowered} ribbon vertices drawn {ix.DECK_DROP} m lower (inside a higher-priority '
          f'deck); the deck/deck samples above ({j3n.get("m2", 0):.0f} m2): drawn heights within 0.03 m {j3n.get("tie_before_m2", 0):.0f} -> '
          f'{j3n.get("tie_after_m2", 0):.0f} m2, the lower-priority deck drawn above the higher one {j3n.get("low_above_before_m2", 0):.0f} -> '
          f'{j3n.get("low_above_after_m2", 0):.0f} m2')
    put('J3_new_lowered', IXR.lowered)
    for k_ in ('tie_before', 'tie', 'low_above_before', 'low_above'):
        jm2(f'J3_new_{k_}_m2', j3n.get(f'{k_}_m2' if k_.endswith('before') else f'{k_}_after_m2', 0))
    j5 = j35['j5']; j5p = j35['j5_pts']
    print('J5 deck edge samples (+-0.98 half, 2 m) inside another deck within 1.5 m (the car changes deck there): '
          + ', '.join(f'|dh| {k} {v / 1000:.2f} km' for k, v in sorted(j5.items())))
    jkm('J5_gt005_km', j5.get('>0.05', 0)); jkm('J5_gt010_km', j5.get('>0.10', 0)); jkm('J5_gt025_km', j5.get('>0.25', 0))
    for tag, tree in (('route', rtree), ('binhai', btree)):
        d_, s_ = jnear(tree, j5p[:, :2]); m_ = (d_ < 15) & (j5p[:, 3] > 0.10)
        put(f'J5_gt010_m_{tag}', int(round(float(j5p[m_, 2].sum()))))
        if tag == 'route':
            print(f'  > 0.10 m within 15 m of the track line: {j5p[m_, 2].sum():.0f} m' + (' at s ' + ', '.join(str(s) for s in sorted({int(s) // 100 * 100 for s in s_[m_]})) if m_.any() else ''))
    print(f'({time.time() - t0:.0f} s)')
    j6r = ix.j6(IXS); j6p = j6r['pts']
    print(f'J6 bridge deck metres (samples at 0, +-0.8 half, 2 m) over another road 0.5-3.1 m below: {sum(j6r["acc"].values()) / 1000:.2f} km; '
          + ', '.join(f'{k[0]}/{k[1]} {v / 1000:.2f} km' for k, v in sorted(j6r['acc'].items(), key=lambda kv: -kv[1])))
    jkm('J6_km', sum(j6r['acc'].values()))
    for tag, tree in (('route', rtree), ('binhai', btree)):
        d_, s_ = jnear(tree, j6p[:, :2]); spots_ = defaultdict(float)
        for k in np.nonzero(d_ < 15)[0]: spots_[int(s_[k]) // 100 * 100] += float(j6p[k, 2])
        put(f'J6_m_{tag}', int(round(sum(spots_.values())))); put(f'J6_spots_{tag}', len(spots_))
        if tag == 'binhai' and A_.track == 'binhai_track.json': continue
        print(f'  within 15 m of {"the track line" if tag == "route" else "binhai_track.json"}: {sum(spots_.values()):.0f} m at {len(spots_)} 100 m spots: '
              + ', '.join(f'{s} ({v:.0f} m)' for s, v in sorted(spots_.items())))
    print(f'CorridorWorld log line expected (new rules): barriers (both sides) bridges {IXR.km["bridge"][0] / 1000:.2f} km drawn, '
          f'{IXR.km["bridge"][1] / 1000:.2f} km not (another carriageway at their level), tunnels {IXR.km["tunnel"][0] / 1000:.2f} / '
          f'{IXR.km["tunnel"][1] / 1000:.2f} km; {len(IXR.aprons)} cap aprons ({apc["drawn_m2"]:.0f} of {apc["disc_m2"]:.0f} m2 drawn, the rest under other carriageways); '
          f'{IXR.lowered} deck ribbon vertices drawn lower')
    print(f'({time.time() - t0:.0f} s)')
print(f'done ({time.time() - t0:.0f} s)')

if A_.json:
    json.dump(RES, open(A_.json, 'w'), indent=1)
if A_.base and os.path.exists(A_.base):
    B0 = json.load(open(A_.base))
    print(f'\n== before ({A_.base}) -> after')
    for k, v in RES.items():
        if k in B0: print(f'  {k}: {B0[k]} -> {v}')

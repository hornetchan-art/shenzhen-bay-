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
ROADS = []
for w in range(n):
    cls, lanes, sw, flags, width, npt = struct.unpack_from('<BBBBfI', b, o); o += 12
    p = np.frombuffer(b, np.float32, npt * 3, o).reshape(-1, 3).astype(np.float64); o += npt * 12
    ROADS.append((cls, flags, width, p))
PEAK = n - 1                               # the last road is our Peak Road (the game draws it itself)
FL = np.array([r[1] for r in ROADS])
seg_of_road = defaultdict(list)
for k, w in enumerate(cc.SR): seg_of_road[int(w)].append(k)
print(f'{OUT}: {MAGIC.decode()} {n} roads, {len(cc.SA)} segments')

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
        for jj, hs in enumerate(SURF.heights(np.c_[SX[gi], SZ[gi]])):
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
    # two 1.6 m piers at +-half/2 when half > 6 m, else one 1.8 m pier. Old rule: the pier stands there. New rule
    # (FEAT-007): shifts 0, +-4 ... +-16 m along the deck, at each the original then 0.5 m lateral steps, the first
    # position whose footprint is clear of other non-tunnel carriageways + 0.3 m (surface between foot and top)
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
        half = width / 2; acc = 20.0; run0 = 0.0
        for i in range(len(p) - 1):
            L = np.linalg.norm(p[i + 1] - p[i])
            while acc < L:
                q = p[i] + (p[i + 1] - p[i]) * (acc / L); top = q[1] - 1.1; h = top - ground(q[0], q[2]) + 1
                if h >= 3:
                    t = p[min(len(p) - 1, i + 1)] - p[max(0, i - 1)]; t = t[[0, 2]]; t = t / max(np.linalg.norm(t), 1e-6)
                    for lat in ((-half * 0.5, half * 0.5) if half > 6 else (0.0,)):
                        c = q[[0, 2]] + np.array([t[1], -t[0]]) * lat
                        cands.append((w, run0 + acc, i, 1.6 if half > 6 else 1.8, lat, c[0], c[1], t[0], t[1], top - h, top))
                acc += 40.0
            acc -= L; run0 += L
    old_hit = [pier_hit(w, np.array([x, z]), np.array([ux, uz]), s, ft, tp, 0.0, True) for w, sv, i, s, lat, x, z, ux, uz, ft, tp in cands]
    SHIFTS = (0, 4, -4, 8, -8, 12, -12, 16, -16)
    placed = []; outcome = []; nmoved = nside = 0; cum_w = -1
    for w, sv, i0, s, lat, x, z, ux, uz, ft, tp in cands:
        p = ROADS[w][3]; half = ROADS[w][2] / 2
        if cum_w != w: cum_w = w; cum = np.r_[0, np.cumsum(np.linalg.norm(np.diff(p, axis=0), axis=1))]
        lo, hi = (s / 2 + 0.5, half - s / 2) if lat > 0 else (-(half - s / 2), -s / 2 - 0.5) if lat < 0 else (-(half - s / 2), half - s / 2)
        lats = sorted(np.arange(np.ceil(lo * 2) / 2, hi + 1e-9, 0.5), key=lambda v: abs(v - lat)) if hi > lo else []
        lats = [lat] + [v for v in lats if abs(v - lat) > 1e-6]
        res = None
        for dv in SHIFTS:
            sv2 = sv + dv
            if sv2 < 0 or sv2 > cum[-1]: continue
            i = int(np.clip(np.searchsorted(cum, sv2, 'right') - 1, 0, len(p) - 2))
            q = p[i] + (p[i + 1] - p[i]) * ((sv2 - cum[i]) / max(cum[i + 1] - cum[i], 1e-9))
            top = q[1] - 1.1; h = top - ground(q[0], q[2]) + 1
            if h < 3: continue
            t = p[min(len(p) - 1, i + 1)] - p[max(0, i - 1)]; t = t[[0, 2]]; t = t / max(np.linalg.norm(t), 1e-6)
            for lt in lats:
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
print(f'done ({time.time() - t0:.0f} s)')

if A_.json:
    json.dump(RES, open(A_.json, 'w'), indent=1)
if A_.base and os.path.exists(A_.base):
    B0 = json.load(open(A_.base))
    print(f'\n== before ({A_.base}) -> after')
    for k, v in RES.items():
        if k in B0: print(f'  {k}: {B0[k]} -> {v}')

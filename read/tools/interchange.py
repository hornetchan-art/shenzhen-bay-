"""Interchange checks (road-fix-2, J kinds of .agents/tasks/road-fix-2/bugs.md): where roads meet at
merges, diverges and overlapping decks. Functions on roadscan.py's loaded state (or load(OUT) for the
scripts that run without roadscan, as roadspot.py); they return result dicts, the callers print them.
Heights and carriageways are the game's (CorridorWorld.Query, mirrored by corridor_check: the segment at
t clamped to [0, 1], the half width at t, round end caps included, height = lerp + lift).
  J1 barriers (a bridge's parapet with its railing, half + 0.345 m; a tunnel's side, half + 0.45 m),
     sampled exactly where CorridorWorld.LoadRoads builds the quads, inside another road's carriageway
     (not the way, not its end-to-end partners): band same (|dh| < 0.5 m) / near (0.5-2.5 m), relation
     (junction / parallel-same / parallel-opposite / crossing), the other road's kind, cap-only hits,
     passable (J1c: Query from the deck at edge + 0.6 m finds a road), stretches >= 3 m
  J2 round caps of structure way ends at points of 3+ way points that no ribbon interior or ground
     carriageway covers within 0.5 m (36 polar samples per cap)
  J3 deck ribbons inside another structure ribbon's interior (|dh| < 0.5 m) or a ground carriageway
     (|dh| < 0.3 m): 5 lateral samples per 2 m
  J4 width notches: such a structure way end whose half exceeds every other way's half there by > 0.5 m
  J5 ribbon edge samples (+-0.98 half) inside another deck within 1.5 m: the step when the car changes deck
  J6 bridge deck samples (0, +-0.8 half) over another road's interior 0.5-3.1 m below
Rules: the old (current) game rules; every barrier is drawn.
"""
import os, sys, struct, importlib.util, numpy as np
from collections import defaultdict

BRIDGE_OFF, TUNNEL_OFF = 0.345, 0.45        # barrier centre line beyond the half width (LoadRoads)
SAME, NEAR = 0.5, 2.5                      # J1 level bands (|dh| of the other road vs the deck)
PASS_OFF = 0.6                             # J1c: Query from the deck at the edge + 0.6 m
STRETCH = 3.0                              # J1 stretches reported from 3 m
CELL = 32.0


def key(p):
    """CorridorWorld.PointKey: x, z rounded to 5 cm"""
    return (int(round(float(p[0]) * 20)), int(round(float(p[2]) * 20)))


def kind_of(flags):
    return 'tunnel' if flags & 2 else 'bridge' if flags & 1 else 'ground'


def load(out):
    """corridor_check (as cc), ROADS (cls, flags, width, pts), HWP (half per point), PEAK, LANES as roadscan.py"""
    path = os.path.join(os.path.dirname(os.path.abspath(__file__)), '../../hk-race/tools/unity_bake/corridor_check.py')
    spec = importlib.util.spec_from_file_location('cc', path)
    cc = importlib.util.module_from_spec(spec)
    argv0 = sys.argv; sys.argv = [argv0[0], out]
    try: spec.loader.exec_module(cc)
    finally: sys.argv = argv0
    b = open(f'{out}/roads.bytes', 'rb').read()
    n = struct.unpack_from('<I', b, 4)[0]; o = 8; roads = []; lanes = []
    for w in range(n):
        cls, ln, sw, flags, width, npt = struct.unpack_from('<BBBBfI', b, o); o += 12
        p = np.frombuffer(b, np.float32, npt * 3, o).reshape(-1, 3).astype(np.float64); o += npt * 12
        roads.append((cls, flags, width, p)); lanes.append(ln)
    hwd1 = len(b) >= o + 8 and b[o:o + 4] == b'HWD1' and struct.unpack_from('<I', b, o + 4)[0] == sum(len(r[3]) for r in roads)
    hwp = []
    if hwd1:
        o += 8
        for r in roads: hwp.append(np.frombuffer(b, np.float32, len(r[3]), o).astype(np.float64)); o += 4 * len(r[3])
    else: hwp = [np.full(len(r[3]), r[2] / 2) for r in roads]
    return cc, roads, hwp, n - 1, lanes


class State:
    """Point keys, use counts, partners, neighbours, the game's right vectors and edge scales."""

    def __init__(self, cc, roads, hwp, peak, structures_only=True):
        self.cc, self.ROADS, self.HWP, self.PEAK = cc, roads, hwp, peak
        n = self.n = len(roads)
        self.FL = np.array([r[1] for r in roads])
        # segments of road w: seg0[w] .. seg0[w] + len(pts) - 2 (corridor_check's order)
        npts = np.array([len(r[3]) for r in roads]); self.seg0 = np.r_[0, np.cumsum(np.maximum(npts - 1, 0))][:-1]
        self.SA2 = cc.SA[:, [0, 2]]; self.AB2 = cc.SB[:, [0, 2]] - self.SA2
        self.L2 = np.maximum((self.AB2 * self.AB2).sum(1), 1e-4)
        self.DIR2 = self.AB2 / np.sqrt(self.L2)[:, None]
        self.grid = {k: np.asarray(v, int) for k, v in cc.grid.items()}
        # point use counts and way ends (JoinContinuations: the Peak Road and ways under 2 points left out)
        self.use = defaultdict(int); self.ends = defaultdict(list); self.at_key = defaultdict(list)
        for w, r in enumerate(roads):
            p = r[3]
            if w == peak or len(p) < 2: continue
            for i in range(len(p)):
                k = key(p[i]); self.use[k] += 1; self.at_key[k].append((w, i))
            self.ends[key(p[0])].append((w, 0)); self.ends[key(p[-1])].append((w, len(p) - 1))
        # the game's right vectors: the chord of i-1..i+1, mitred where JoinContinuations joins two ways
        self.rights = []; self.esc = []
        for w, r in enumerate(roads):
            p = r[3]; m = len(p); rt = np.zeros((m, 2))
            for i in range(m):
                d = p[min(m - 1, i + 1), [0, 2]] - p[max(0, i - 1), [0, 2]]; nn = np.linalg.norm(d)
                d = d / nn if nn * nn > 1e-6 else np.array([0.0, 1.0]); rt[i] = (d[1], -d[0])
            self.rights.append(rt); self.esc.append(np.ones(m))
        # partners: exactly two way ends at the key, use count 2, different ways, bend <= 120 deg (any kind)
        self.partner = [set() for _ in range(n)]; self.pairs = []
        for k, l in self.ends.items():
            if len(l) != 2 or self.use[k] != 2 or l[0][0] == l[1][0]: continue
            (a, ia), (bb, ib) = l; A = roads[a][3]; B = roads[bb][3]
            oa = A[1 if ia == 0 else -2, [0, 2]] - A[ia, [0, 2]]; ob = B[1 if ib == 0 else -2, [0, 2]] - B[ib, [0, 2]]
            if (oa @ oa) < 1e-6 or (ob @ ob) < 1e-6: continue
            oa = oa / np.linalg.norm(oa); ob = ob / np.linalg.norm(ob); th = ob - oa
            if (th @ th) < 1e-4: continue
            th = th / np.linalg.norm(th); cos_half = float(-oa @ th)
            if cos_half < 0.5: continue
            self.partner[a].add(bb); self.partner[bb].add(a); self.pairs.append((a, ia, bb, ib))
            if structures_only and (not roads[a][1] & 3 or not roads[bb][1] & 3): continue
            rt = np.array([th[1], -th[0]])
            dir_a = oa if ia == 0 else -oa; dir_b = ob if ib == 0 else -ob
            self.rights[a][ia] = rt if dir_a @ th >= 0 else -rt
            self.rights[bb][ib] = rt if dir_b @ th >= 0 else -rt
            self.esc[a][ia] = self.esc[bb][ib] = min(1.6, 1.0 / cos_half)
        # ways sharing a key (junction relation: directly or through one other way)
        self.nbr = [set() for _ in range(n)]
        for k, l in self.at_key.items():
            ws = {w for w, _ in l}
            if len(ws) > 1:
                for w in ws: self.nbr[w] |= ws - {w}
        self.STRUCT = [w for w in range(n) if w != peak and roads[w][1] & 3 and len(roads[w][3]) >= 2]
        self._junc = {}

    def kind(self, w): return kind_of(self.ROADS[w][1])

    def junction(self, w, v):
        k = (w, v) if w < v else (v, w)
        r = self._junc.get(k)
        if r is None: r = self._junc[k] = v in self.nbr[w] or bool(self.nbr[w] & self.nbr[v])
        return r

    def relation(self, w, v, s, d):
        """junction (shares a point directly or through one other way), else by the cosine of the two
        segments' directions (d: w's unit direction, s: the other road's segment)"""
        if self.junction(w, v): return 'junction'
        c = float(self.DIR2[s] @ d)
        return 'parallel-same' if c >= 0.9 else 'parallel-opposite' if c <= -0.9 else 'crossing'

    def holds(self, q, excl=()):
        """Query's carriageway test per other road (not in excl, not the Peak Road): {road: (height,
        interior, segment, d2)}, per road its interior segment if any, else the closest"""
        l = self.grid.get((int(np.floor(q[0] / CELL)), int(np.floor(q[1] / CELL))))
        if l is None: return {}
        cc = self.cc
        tr = ((q - self.SA2[l]) * self.AB2[l]).sum(1) / self.L2[l]; t = np.clip(tr, 0, 1)
        d2 = ((self.SA2[l] + self.AB2[l] * t[:, None] - q) ** 2).sum(1)
        ht = cc.SHA[l] + (cc.SHB[l] - cc.SHA[l]) * t
        m = np.nonzero(d2 <= ht * ht)[0]
        res = {}
        for k in m:
            s = l[k]; v = int(cc.SR[s])
            if v in excl or v == self.PEAK: continue
            hy = cc.SA[s, 1] + (cc.SB[s, 1] - cc.SA[s, 1]) * t[k] + cc.SL[s]
            inter = -0.001 <= tr[k] <= 1.001
            cur = res.get(v)
            if cur is None or (inter and not cur[1]) or (inter == cur[1] and d2[k] < cur[3]): res[v] = (hy, inter, int(s), d2[k])
        return res

    def near_roads(self, c, r):
        """roads whose centre line passes within r of c: {road: (distance, segment, t)}"""
        cc = self.cc; out = {}
        g = int(np.ceil(r / CELL)); gx, gy = int(np.floor(c[0] / CELL)), int(np.floor(c[1] / CELL)); segs = set()
        for i in range(gx - g, gx + g + 1):
            for j in range(gy - g, gy + g + 1):
                l = self.grid.get((i, j))
                if l is not None: segs.update(l.tolist())
        if not segs: return out
        l = np.array(sorted(segs))
        t = np.clip(((c - self.SA2[l]) * self.AB2[l]).sum(1) / self.L2[l], 0, 1)
        d = np.sqrt(((self.SA2[l] + self.AB2[l] * t[:, None] - c) ** 2).sum(1))
        for k in np.nonzero(d <= r)[0]:
            v = int(cc.SR[l[k]])
            if v not in out or d[k] < out[v][0]: out[v] = (float(d[k]), int(l[k]), float(t[k]))
        return out


def band(dh):
    a = abs(dh); return 'same' if a < SAME else 'near' if a < NEAR else 'far'


def barrier_samples(S, w, off):
    """The barrier centre line of road w per side, as LoadRoads builds the quads: segment i (skipped under
    1 cm), E0 = pts[i] + right[i] * side * (half[i] + off), E1 likewise at i + 1, n = clamp(ceil(len_xz),
    1, 16) samples at lerp(E0, E1, (k + 0.5) / n), deck height lerp + lift. Yields (side, i, q, deck y,
    sample length along the centre line, passable point at edge + 0.6 m, segment direction)."""
    cc = S.cc; p = S.ROADS[w][3]; h = S.HWP[w]; rt = S.rights[w]; s0 = S.seg0[w]
    for side in (-1, 1):
        for i in range(len(p) - 1):
            d3 = p[i + 1] - p[i]
            if d3 @ d3 < 1e-4: continue
            c0 = p[i, [0, 2]]; c1 = p[i + 1, [0, 2]]; lxz = float(np.linalg.norm(c1 - c0))
            nn = min(16, max(1, int(np.ceil(lxz))))
            e0 = c0 + rt[i] * side * (h[i] + off); e1 = c1 + rt[i + 1] * side * (h[i + 1] + off)
            f0 = c0 + rt[i] * side * (h[i] + PASS_OFF); f1 = c1 + rt[i + 1] * side * (h[i + 1] + PASS_OFF)
            sid = s0 + i; ya = cc.SA[sid, 1] + cc.SL[sid]; yb = cc.SB[sid, 1] + cc.SL[sid]
            d = (c1 - c0) / max(lxz, 1e-9)
            for k in range(nn):
                t = (k + 0.5) / nn
                yield side, i, e0 + (e1 - e0) * t, ya + (yb - ya) * t, lxz / nn, f0 + (f1 - f0) * t, d


def j1(S, kind='bridge', ways=None, samples=False):
    """J1 on bridge (or tunnel) barriers. Returns ways, total_m, acc {(band, relation, other kind, 'in'
    or 'cap'): m}, within_m / passable_m {band: m} (J1c), runs (every same-band run of one other road;
    stretches = runs >= 3 m), and with samples=True the per-sample list (w, side, q, band or None)."""
    flag, off = (1, BRIDGE_OFF) if kind == 'bridge' else (2, TUNNEL_OFF)
    cc = S.cc; acc = defaultdict(float); within = defaultdict(float); passable = defaultdict(float)
    runs = []; smp = []; tot = 0.0; nw = 0
    for w in (S.STRUCT if ways is None else ways):
        if not S.ROADS[w][1] & flag or w == S.PEAK or len(S.ROADS[w][3]) < 2: continue
        if kind == 'bridge' and S.ROADS[w][1] & 2: continue        # LoadRoads: tunnel flag wins
        nw += 1; excl = {w} | S.partner[w]; cur = None; last_side = None
        for side, i, q, yb, sl, qo, d in barrier_samples(S, w, off):
            if side != last_side:
                if cur is not None: runs.append(cur)
                cur = None; last_side = side
            tot += sl
            best = None
            for v, (hy, inter, s, d2) in S.holds(q, excl).items():
                dh = hy - yb
                if best is None or abs(dh) < abs(best[1]): best = (v, dh, inter, s)
            bd = None
            if best is not None and abs(best[1]) < NEAR:
                v, dh, inter, s = best; bd = band(dh)
                rel = S.relation(w, v, s, d); ok = S.kind(v)
                acc[(bd, rel, ok, 'in' if inter else 'cap')] += sl; within[bd] += sl
                if cc.query(qo, yb, True, 2.5, w) is not None: passable[bd] += sl
                if cur is None or cur['v'] != v or cur['band'] != bd:
                    if cur is not None: runs.append(cur)
                    cur = dict(w=w, side=side, v=v, band=bd, rel=rel, kind=ok, q0=q.copy(), q1=q.copy(), L=0.0,
                               mdh=abs(dh), cap=not inter, i0=i, y=yb)
                cur['q1'] = q.copy(); cur['L'] += sl; cur['mdh'] = max(cur['mdh'], abs(dh)); cur['cap'] = cur['cap'] and not inter
            elif cur is not None: runs.append(cur); cur = None
            if samples: smp.append((w, side, q, bd))
        if cur is not None: runs.append(cur)
    st = [r for r in runs if r['L'] >= STRETCH]
    return dict(kind=kind, ways=nw, total_m=tot, acc=dict(acc), within_m=dict(within), passable_m=dict(passable),
                runs=runs, stretches=st, samples=smp)


def node_ends(S, keys=None):
    """structure way ends at keys with use count >= 3 that have another way point within 0.5 m in height:
    (key, w, i, others [(v, j)])"""
    out = []
    for k, l in S.ends.items():
        if S.use[k] < 3 or (keys is not None and k not in keys): continue
        here = S.at_key[k]
        for (w, i) in l:
            if not S.ROADS[w][1] & 3: continue
            y = S.ROADS[w][3][i, 1]
            others = [(v, j) for (v, j) in here if v != w and abs(S.ROADS[v][3][j, 1] - y) < 0.5]
            if others: out.append((k, w, i, others))
    return out


def j2_j4(S, keys=None):
    """J4 notches (half - max other half > 0.5 m) and J2 uncovered caps (36 polar samples at 0.2 / 0.45
    / 0.7 / 0.95 of the half, -80..80 deg from the outward direction; covered = another road's segment
    interior or a ground carriageway, caps included, within 0.5 m). Returns nodes (count of keys with a
    structure end), notches [(excess, w, i, others)], caps [(m2, w, i, uncovered samples)]."""
    notches = []; caps = []; nodes = set()
    for k, w, i, others in node_ends(S, keys):
        nodes.add(k)
        pw = S.ROADS[w][3]; hw = S.HWP[w][i]; y = pw[i, 1]
        ho = max(S.HWP[v][j] for v, j in others)
        if hw - ho > 0.5: notches.append((hw - ho, w, i, others))
        j_ = 1 if i == 0 else len(pw) - 2
        out = pw[i, [0, 2]] - pw[j_, [0, 2]]; out = out / max(np.linalg.norm(out), 1e-9); lat = np.array([out[1], -out[0]])
        na = 0; nt = 0
        for rf in (0.2, 0.45, 0.7, 0.95):
            for ang in np.radians(np.linspace(-80, 80, 9)):
                q = pw[i, [0, 2]] + (out * np.cos(ang) + lat * np.sin(ang)) * rf * hw; nt += 1
                covered = False
                for v, (hy, inter, s, d2) in S.holds(q, {w}).items():
                    if abs(hy - y) >= 0.5: continue
                    if inter or not S.ROADS[v][1] & 3: covered = True; break
                na += not covered
        if na: caps.append((na / nt * np.pi * hw * hw / 2, w, i, na))
    return dict(nodes=len(nodes), notches=notches, caps=caps)


def ribbon_samples(S, w, fracs, step=2.0):
    """points of road w's drawn ribbon (vertices pts +- right * half * edge scale, quads between them):
    per segment n = ceil(len_xz / step) rows at (k + 0.5) / n, per row the lateral fractions. Yields
    (frac, q, deck y, row length, half at the row)."""
    cc = S.cc; p = S.ROADS[w][3]; h = S.HWP[w] * S.esc[w]; rt = S.rights[w]; s0 = S.seg0[w]
    for i in range(len(p) - 1):
        c0 = p[i, [0, 2]]; c1 = p[i + 1, [0, 2]]; lxz = float(np.linalg.norm(c1 - c0))
        if lxz < 0.01: continue
        nn = max(1, int(np.ceil(lxz / step)))
        sid = s0 + i; ya = cc.SA[sid, 1] + cc.SL[sid]; yb = cc.SB[sid, 1] + cc.SL[sid]
        r0 = rt[i] * h[i]; r1 = rt[i + 1] * h[i + 1]
        for k in range(nn):
            t = (k + 0.5) / nn; c = c0 + (c1 - c0) * t; rr = r0 + (r1 - r0) * t; hh = float(np.linalg.norm(rr))
            y = ya + (yb - ya) * t
            for f in fracs: yield f, c + rr * f, y, lxz / nn, hh


def j3_j5(S, ways=None):
    """J3 overlap area and J5 deck-change steps. Returns tot_m2, area {(deck|ground, band, junction|other):
    m2}, deck_pts [(x, z, m2, band)] of the deck/deck hits (for route spots), j5 {'<=0.05' | '>0.05' |
    '>0.10' | '>0.25': m}, j5_pts [(x, z, m, |dh|)]."""
    FR = (-0.8, -0.4, 0.0, 0.4, 0.8)
    area = defaultdict(float); j5 = defaultdict(float); tot = 0.0; dpts = []; j5p = []
    for w in (S.STRUCT if ways is None else ways):
        excl = {w} | S.partner[w]
        for f, q, yb, sl, hh in ribbon_samples(S, w, FR + (-0.98, 0.98)):
            bs = bg = None
            for v, (hy, inter, s, d2) in S.holds(q, excl).items():
                dh = hy - yb
                if S.ROADS[v][1] & 3:
                    if inter and (bs is None or abs(dh) < abs(bs[1])): bs = (v, dh)
                elif bg is None or abs(dh) < abs(bg[1]): bg = (v, dh)
            if abs(f) > 0.9:
                if bs is not None and abs(bs[1]) < 1.5:
                    a = abs(bs[1]); j5['>0.05' if a > 0.05 else '<=0.05'] += sl / 2
                    if a > 0.10: j5['>0.10'] += sl / 2
                    if a > 0.25: j5['>0.25'] += sl / 2
                    j5p.append((q[0], q[1], sl / 2, a))
                continue
            da = sl * 2 * hh / len(FR); tot += da
            if bs is not None and abs(bs[1]) < 0.5:
                a = abs(bs[1]); b_ = '<0.03' if a < 0.03 else '0.03-0.10' if a < 0.10 else '0.10-0.5'
                area[('deck', b_, 'junction' if S.junction(w, bs[0]) else 'other')] += da
                dpts.append((q[0], q[1], da, b_))
            elif bg is not None and abs(bg[1]) < 0.3:
                a = abs(bg[1]); b_ = '<0.03' if a < 0.03 else '0.03-0.10' if a < 0.10 else '0.10-0.3'
                area[('ground', b_, 'junction' if S.junction(w, bg[0]) else 'other')] += da
    return dict(tot_m2=tot, area=dict(area), deck_pts=np.array(dpts, dtype=object).reshape(-1, 4),
                j5=dict(j5), j5_pts=np.array(j5p).reshape(-1, 4))


def j6(S, ways=None):
    """J6: bridge deck samples (0, +-0.8 half, every 2 m) over another road's interior 0.5-3.1 m below
    (the slab underside, deck - 1.1 m, less than 2 m above it). Returns acc {(junction|other, other kind):
    m} and pts [(x, z, m)]."""
    acc = defaultdict(float); pts = []
    for w in (S.STRUCT if ways is None else ways):
        if not S.ROADS[w][1] & 1 or S.ROADS[w][1] & 2: continue
        excl = {w} | S.partner[w]
        for f, q, yb, sl, hh in ribbon_samples(S, w, (-0.8, 0.0, 0.8)):
            hit = [(v, yb - hy) for v, (hy, inter, s, d2) in S.holds(q, excl).items() if inter and 0.5 <= yb - hy < 3.1]
            if not hit: continue
            v, dd = min(hit, key=lambda x: x[1])
            acc[('junction' if S.junction(w, v) else 'other', S.kind(v))] += sl / 3
            pts.append((q[0], q[1], sl / 3))
    return dict(acc=dict(acc), pts=np.array(pts).reshape(-1, 3))

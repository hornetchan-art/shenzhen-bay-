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
Rules: J1-J6 above are on the old game rules (every barrier drawn, no aprons, no draw order). Rules (class
below) replicates the new rules of CorridorWorld.LoadRoads / BarrierAt (road-fix-2 FEAT-002) with the same
samples and tests, for the new-rule numbers and the CorridorWorld log line (barrier km, aprons, vertices):
  barriers  a barrier sample is not drawn where another road's carriageway (not the way, not its partners,
            not the Peak Road; Query's test, caps included) holds it with its surface within 0.5 m of the
            deck (OtherCarriageway); drawn barriers are solid (BarrierBlocks)
  J3        a structure ribbon vertex inside a higher-priority structure segment's interior (0 <= t <= 1,
            within its half, |dh| < 0.5 m, not a partner) is drawn 0.05 m lower; priority: lower class,
            non-link, more lanes, lower road index
  aprons    a bridge way end at such a node (J2's filter) whose cap has an uncovered sample (any other road's
            segment interior, or a ground carriageway with caps, within 0.5 m) gets a half-disc apron with
            the parapet along its 8 arc pieces (each drawn unless OtherCarriageway at its centre point)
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


# ======================================================================== new rules (road-fix-2 FEAT-002)
BARRIER_LEVEL = 0.5      # CorridorWorld.BarrierLevel: another carriageway this close in height holds a barrier
DECK_DROP = 0.05         # J3: a lower-priority deck ribbon vertex inside a higher-priority deck is drawn this much lower
CAP_R = (0.2, 0.45, 0.7, 0.95)                # J2 / apron cap samples: radii (of the end's half) ...
CAP_A = np.radians(np.linspace(-80, 80, 9))   # ... and angles from the outward direction
ARC = 8                                       # apron arc pieces (a half disc)
INSIDE = 0.3                                  # J1c new rule: the car on the deck this far inside its edge


def nsamples(lxz):
    """barrier samples of a segment: clamp(ceil(len_xz), 1, 16) (CorridorWorld.BarrierSamples)"""
    return min(16, max(1, int(np.ceil(lxz))))


def query_seg(cc, p, y, from_struct, tol=2.5, prefer=-1):
    """cc.query with the picked segment (the game's RoadHit.seg): (h, structure, road, segment) or None"""
    r = cc.query(p, y, from_struct, tol, prefer)
    if r is None: return None
    l = np.array(cc.grid.get((int(np.floor(p[0] / CELL)), int(np.floor(p[1] / CELL)))))
    a = cc.SA[l][:, [0, 2]]; ab = cc.SB[l][:, [0, 2]] - a
    traw = ((p - a) * ab).sum(1) / np.maximum((ab * ab).sum(1), 1e-4); t = np.clip(traw, 0, 1)
    dd = ((a + ab * t[:, None] - p) ** 2).sum(1)
    ht = cc.SHA[l] + (cc.SHB[l] - cc.SHA[l]) * t
    dy = cc.SA[l, 1] + (cc.SB[l, 1] - cc.SA[l, 1]) * t + cc.SL[l] - y; st = cc.SF[l] != 0
    ok = (dd <= ht ** 2) & np.where(from_struct | st, np.abs(dy) < tol, (dy > -tol) & (dy < tol + 3.5))
    cap = (traw < -0.001) | (traw > 1.001)
    score = np.abs(dy) - np.where(cc.SR[l] == prefer, 0.3, 0.0) + np.where(cap, 1.0, 0.0)
    k = int(np.argmin(np.where(ok, score, np.inf)))
    return r[0], r[1], r[2], int(l[k])


def route_drive(cc, P):
    """the 2 m drive of roadscan.py / routecross.py (corridor_check rules) on a track's points P, with the
    picked segments: per point (h, structure, road, segment) or None"""
    yy = P[0, 2]; st = False; road = -1; lost = 0; rec = []
    for i in range(len(P)):
        q = query_seg(cc, P[i, :2], yy, st, 2.5, road)
        if q is None and st: q = query_seg(cc, P[i, :2], yy, True, 6.5, road)
        rec.append(q)
        if q is None:
            lost += 1
            if lost > 25: yy = P[i, 2]; lost = 0
            continue
        lost = 0; yy, st, road = q[0], q[1], q[2]
    return rec


def area2(p):
    """twice the signed area of polygon p (xz points; > 0 counter-clockwise)"""
    return sum(float(p[i][0] * p[(i + 1) % len(p)][1] - p[(i + 1) % len(p)][0] * p[i][1]) for i in range(len(p)))


def clip_half(p, a, b, inside):
    """CorridorWorld.ClipHalf: the part of convex polygon p left of a -> b (inside) or right of it"""
    d = b - a; out = []
    def sd(q):
        cr = float(d[0] * (q[1] - a[1]) - d[1] * (q[0] - a[0])); return cr if inside else -cr
    for i in range(len(p)):
        u = p[i]; v = p[(i + 1) % len(p)]; su = sd(u); sv = sd(v)
        if su >= 0: out.append(u)
        if (su >= 0) != (sv >= 0): out.append(u + (v - u) * (su / (su - sv)))
    return out


def subtract(pieces, q):
    """CorridorWorld.Subtract: convex pieces minus convex counter-clockwise quad q"""
    qa = np.array(q); qmn = qa.min(0); qmx = qa.max(0); out = []
    for p in pieces:
        pa = np.array(p); mn = pa.min(0); mx = pa.max(0)
        if mx[0] <= qmn[0] or mn[0] >= qmx[0] or mx[1] <= qmn[1] or mn[1] >= qmx[1]: out.append(p); continue
        rest = p
        for e in range(4):
            if len(rest) < 3: break
            o = clip_half(rest, q[e], q[(e + 1) % 4], False)
            if len(o) >= 3 and area2(o) > 1e-4: out.append(o)
            rest = clip_half(rest, q[e], q[(e + 1) % 4], True)
    return out


def apron_check(S, R, step=0.25):
    """the drawn aprons (Rules.pieces, flat at the end's surface - DECK_DROP) against the other roads' drawn
    surfaces: samples every `step` m in the pieces where another road's ribbon (a structure segment's interior,
    drawn height with its J3 drop) or a ground carriageway (the baked surface, caps included) is within
    BARRIER_LEVEL and the apron is not at least 1 cm under it (must be 0: no apron over a ribbon); and the J2 cap
    samples (CAP_R x CAP_A) no other road covers that the pieces do not hold (holes: must be 0)"""
    res = dict(aprons=len(R.pieces), disc_m2=0.0, drawn_m2=0.0, samples=0, above=0, above_max=0.0, above_rows=[],
               bare=0, bare_missed=0)
    for (w, i), pcs in R.pieces.items():
        c, a0, o, mask, hh, y = R.aprons[(w, i)]
        res['disc_m2'] += np.pi * hh * hh / 2; ya = y - DECK_DROP
        for pc in pcs:
            res['drawn_m2'] += area2(pc) / 2
            P = np.array(pc); mn = P.min(0); mx = P.max(0)
            for x in np.arange(mn[0] + step / 2, mx[0], step):
                for z in np.arange(mn[1] + step / 2, mx[1], step):
                    q = np.array([x, z])
                    if any(area2([pc[j], pc[(j + 1) % len(pc)], q]) < 0 for j in range(len(pc))): continue
                    res['samples'] += 1
                    for v, (hy, inter, s, d2) in S.holds(q, {w}).items():
                        if v == S.PEAK or abs(hy - y) >= BARRIER_LEVEL: continue
                        if S.ROADS[v][1] & 3:
                            if not inter: continue
                            j = s - S.seg0[v]; a = S.SA2[s]; ab = S.AB2[s]; tv = min(max(float((q - a) @ ab / S.L2[s]), 0.0), 1.0)
                            sd = -(ab[0] * (q[1] - a[1]) - ab[1] * (q[0] - a[0])) / np.sqrt(S.L2[s])
                            hv = (1 - tv) * S.HWP[v][j] * S.esc[v][j] + tv * S.HWP[v][j + 1] * S.esc[v][j + 1]
                            dr = hy - R.drop_at(v, j, tv, min(max((sd / max(hv, 1e-6) + 1) / 2, 0.0), 1.0))
                        else: dr = hy
                        ex = ya - (dr - 0.01)
                        if ex > 0:
                            res['above'] += 1; res['above_max'] = max(res['above_max'], ex)
                            if len(res['above_rows']) < 20: res['above_rows'].append((w, i, v, float(x), float(z), ex))
        lat = np.array([o[1], -o[0]])
        for r in CAP_R:
            for an in CAP_A:
                q = c + (o * np.cos(an) + lat * np.sin(an)) * (r * hh)
                if R.cap_covered(q, y, w): continue
                res['bare'] += 1
                if not any(all(area2([pc[j], pc[(j + 1) % len(pc)], q]) >= -1e-6 for j in range(len(pc))) for pc in pcs):
                    res['bare_missed'] += 1
    return res


class Rules:
    """The new rules on State S (lanes: per road, roads.bytes byte 1), as CorridorWorld.LoadRoads builds them:
    bits = drawn barrier samples per segment (left side bits 0-15, right 16-31: segBarrier), km = {kind: [drawn,
    dropped] m}, dropped = {(kind, relation, other kind): m} (by the closest-level road that holds the sample),
    aprons = {(road, end point): (centre, a0, outward, arc mask, half, y)} (a0 = the radial direction at arc
    angle 0, where the parapet of side +1 (last point) or -1 (first point) ends), drops = {road: (left, right)
    bool per point} (J3), lowered = vertices drawn lower. ways: build only these roads' bits, aprons and drops
    (roadspot.py; the tests still see every road), default every structure way"""

    def __init__(self, S, lanes, ways=None):
        self.S = S; cc = S.cc; st = set(S.STRUCT)
        self.ways = S.STRUCT if ways is None else [w for w in ways if w in st]
        self.CLS = np.array([r[0] for r in S.ROADS]); self.LINK = (S.FL & 8) != 0; self.LN = np.asarray(lanes)
        self._cells = {}
        self.bits = np.zeros(len(cc.SA), np.int64)
        self.km = {'bridge': [0.0, 0.0], 'tunnel': [0.0, 0.0]}; self.dropped = defaultdict(float)
        self._barriers()
        self.aprons = {}; self.pieces = {}; self._aprons()
        self.arcs = sum(bin(a[3]).count('1') for a in self.aprons.values())
        self.drops = {}; self.lowered = 0; self._drops()

    # ------------------------------------------------------------ the game's tests
    def _cell(self, q):
        k = (int(np.floor(q[0] / CELL)), int(np.floor(q[1] / CELL)))
        c = self._cells.get(k, False)
        if c is False:
            if len(self._cells) > 4096: self._cells.clear()
            l = self.S.grid.get(k); cc = self.S.cc
            c = None if l is None else (l, self.S.SA2[l], self.S.AB2[l], self.S.L2[l], cc.SHA[l], cc.SHB[l] - cc.SHA[l],
                                       cc.SA[l, 1] + cc.SL[l], cc.SB[l, 1] - cc.SA[l, 1], cc.SR[l], cc.SF[l])
            self._cells[k] = c
        return c

    def _geom(self, q):
        """per segment of q's grid cell: segment, raw t, held (Query's carriageway test, caps included), surface
        height at t clamped (lift included), road, flags"""
        c = self._cell(q)
        if c is None: return None
        l, a, ab, L2, ha, dha, ya, dya, sr, sf = c
        tr = ((q - a) * ab).sum(1) / L2; t = np.clip(tr, 0, 1)
        d2 = ((a + ab * t[:, None] - q) ** 2).sum(1); ht = ha + dha * t
        return l, tr, d2 <= ht * ht, ya + dya * t, sr, sf

    def other(self, q, y, excl):
        """OtherCarriageway: the closest-level segment (road, segment, |dh|) of another road (not in excl, not the
        Peak Road) holding q with its surface within BARRIER_LEVEL of y, or None"""
        g = self._geom(q)
        if g is None: return None
        l, tr, held, hy, sr, sf = g
        dh = np.abs(hy - y); m = held & (dh < BARRIER_LEVEL) & (sr != self.S.PEAK)
        for v in excl: m &= sr != v
        if not m.any(): return None
        k = np.nonzero(m)[0]; k = k[np.argmin(dh[k])]
        return int(sr[k]), int(l[k]), float(dh[k])

    def cap_covered(self, q, y, w):
        """apron test: another road's segment interior (raw t in [-0.001, 1.001]) or a ground carriageway (caps
        included) holds q within 0.5 m of y"""
        g = self._geom(q)
        if g is None: return False
        l, tr, held, hy, sr, sf = g
        m = held & (np.abs(hy - y) < 0.5) & (sr != w) & (sr != self.S.PEAK) & (((tr >= -0.001) & (tr <= 1.001)) | (sf == 0))
        return bool(m.any())

    def higher(self, a, b):
        """priority of roads a (array) over road b: lower class, then non-link, then more lanes, then lower index"""
        ca, cb = self.CLS[a], self.CLS[b]; la, lb = self.LINK[a], self.LINK[b]; na, nb = self.LN[a], self.LN[b]
        return (ca < cb) | ((ca == cb) & ((~la & lb) | ((la == lb) & ((na > nb) | ((na == nb) & (a < b))))))

    def under_higher(self, v, y, w, excl):
        """J3: a higher-priority structure segment (not in excl) holds v in its interior (0 <= t <= 1) with its
        surface within BARRIER_LEVEL of y"""
        g = self._geom(v)
        if g is None: return False
        l, tr, held, hy, sr, sf = g
        m = (sf != 0) & (tr >= 0) & (tr <= 1) & held & (np.abs(hy - y) < BARRIER_LEVEL)
        for x in excl: m &= sr != x
        return bool(m.any() and self.higher(sr[m], w).any())

    def road_holds(self, v, q):
        g = self._geom(q)
        return g is not None and bool((g[2] & (g[4] == v)).any())

    def barrier_at(self, s, q):
        """BarrierAt: segment s's drawn barrier stands between its road and q (q outside the road)"""
        S = self.S; v = int(S.cc.SR[s])
        if self.road_holds(v, q): return False
        a = S.SA2[s]; ab = S.AB2[s]; t = float((q - a) @ ab / S.L2[s])
        npt = len(S.ROADS[v][3]); idx = s - S.seg0[v]
        if 0 <= t <= 1: return self.bit(s, q, t)
        if t < 0 and idx > 0: return self.joint(s - 1, s, q)            # past an inner point (a bend)
        if t > 1 and idx < npt - 2: return self.joint(s, s + 1, q)
        ap = self.aprons.get((v, 0 if t < 0 else npt - 1))
        if ap is None: return False
        c, a0, o, mask = ap[:4]; d = q - c
        ph = min(max(float(np.arctan2(d @ o, d @ a0)), 0.0), np.pi)
        return bool(mask >> min(ARC - 1, int(ph / (np.pi / ARC))) & 1)

    def bit(self, s, q, t):
        """BarrierBit: the drawn bit of segment s's barrier sample floor(t * n) (t clamped to [0, 1]) on q's side"""
        S = self.S; a = S.SA2[s]; ab = S.AB2[s]
        right = ab[0] * (q[1] - a[1]) - ab[1] * (q[0] - a[0]) < 0
        n = nsamples(float(np.sqrt(ab @ ab))); k = min(n - 1, int(min(max(t, 0.0), 1.0) * n))
        return bool(self.bits[s] >> ((16 if right else 0) + k) & 1)

    def joint(self, sa, sb, q):
        """JointBit: q past the joint of segments sa (before) and sb (after): the bit at q's station beside sb or
        sa, else (q in the wedge outside the bend) either sample at the joint"""
        S = self.S
        for s in (sb, sa):
            t = float((q - S.SA2[s]) @ S.AB2[s] / S.L2[s])
            if 0 <= t <= 1: return self.bit(s, q, t)
        return self.bit(sa, q, 1.0) or self.bit(sb, q, 0.0)

    def blocks(self, here, hit, p, np_):
        """BarrierBlocks(here, hit, p, np): here / hit = (h, structure, road, segment) or None"""
        if here is None or hit is None or hit[2] == here[2]: return False
        return (here[1] and self.barrier_at(here[3], np_)) or (hit[1] and self.barrier_at(hit[3], p))

    # ------------------------------------------------------------ what LoadRoads builds
    def samples(self, w, off):
        """barrier samples of road w as LoadRoads (barrier_samples' positions) with their index: (side, segment
        index, k, q, deck y, sample length, segment direction, the deck point INSIDE m inside the edge, the
        point PASS_OFF beyond it)"""
        S = self.S; cc = S.cc; p = S.ROADS[w][3]; h = S.HWP[w]; rt = S.rights[w]; s0 = S.seg0[w]
        for side in (-1, 1):
            for i in range(len(p) - 1):
                d3 = p[i + 1] - p[i]
                if d3 @ d3 < 1e-4: continue
                c0 = p[i, [0, 2]]; c1 = p[i + 1, [0, 2]]; lxz = float(np.linalg.norm(c1 - c0)); nn = nsamples(lxz)
                r0 = rt[i] * side; r1 = rt[i + 1] * side
                sid = s0 + i; ya = cc.SA[sid, 1] + cc.SL[sid]; yb = cc.SB[sid, 1] + cc.SL[sid]
                d = (c1 - c0) / max(lxz, 1e-9)
                for k in range(nn):
                    t = (k + 0.5) / nn
                    def at(off_): e0 = c0 + r0 * (h[i] + off_); e1 = c1 + r1 * (h[i + 1] + off_); return e0 + (e1 - e0) * t
                    yield side, i, k, at(off), ya + (yb - ya) * t, lxz / nn, d, at(-INSIDE), at(PASS_OFF)

    def _barriers(self):
        S = self.S
        for w in self.ways:
            fl = S.ROADS[w][1]; kind = 'tunnel' if fl & 2 else 'bridge'; excl = {w} | S.partner[w]
            for side, i, k, q, y, sl, d, qi, qo in self.samples(w, TUNNEL_OFF if fl & 2 else BRIDGE_OFF):
                sup = self.other(q, y, excl)
                if sup is None:
                    self.bits[S.seg0[w] + i] |= 1 << ((16 if side > 0 else 0) + k); self.km[kind][0] += sl
                else:
                    v, s, dh = sup; self.km[kind][1] += sl
                    self.dropped[(kind, S.relation(w, v, s, d), S.kind(v))] += sl

    def _aprons(self):
        S = self.S
        ws = set(self.ways)
        for k, w, i, others in node_ends(S):
            if S.kind(w) != 'bridge' or w not in ws: continue
            p = S.ROADS[w][3]; j = 1 if i == 0 else len(p) - 2
            o = p[i, [0, 2]] - p[j, [0, 2]]; no = float(np.linalg.norm(o))
            if no < 1e-3: continue
            o = o / no; lat = np.array([o[1], -o[0]]); c = p[i, [0, 2]]; hh = float(S.HWP[w][i]); y = float(p[i, 1])
            if all(self.cap_covered(c + (o * np.cos(a) + lat * np.sin(a)) * (r * hh), y, w) for r in CAP_R for a in CAP_A): continue
            a0 = S.rights[w][i] * (1 if i == len(p) - 1 else -1); excl = {w} | S.partner[w]; mask = 0
            for kk in range(ARC):
                ph = (kk + 0.5) * np.pi / ARC
                if self.other(c + (a0 * np.cos(ph) + o * np.sin(ph)) * (hh + BRIDGE_OFF), y, excl) is None: mask |= 1 << kk
            self.aprons[(w, i)] = (c, a0, o, mask, hh, y)
            self.pieces[(w, i)] = self.apron_shape(c, a0, o, hh, y, w)

    def apron_shape(self, c, a0, o, hh, y, w):
        """CorridorWorld.CutOthers: the apron's half disc (ARC pieces) minus the carriageway quad (per-point half
        x mitre scale, as the ribbon) of every segment of another road (not the Peak Road) within hh of c whose
        surface range comes within BARRIER_LEVEL of y; convex polygons (lists of xz points, counter-clockwise)"""
        S = self.S; cc = S.cc
        disc = [c + (a0 * np.cos(j * np.pi / ARC) + o * np.sin(j * np.pi / ARC)) * hh for j in range(ARC + 1)]
        if area2(disc) < 0: disc.reverse()
        pieces = [disc]; r = hh + 0.01; seen = set()
        for gx in range(int(np.floor((c[0] - r) / CELL)), int(np.floor((c[0] + r) / CELL)) + 1):
            for gy in range(int(np.floor((c[1] - r) / CELL)), int(np.floor((c[1] + r) / CELL)) + 1):
                for s in S.grid.get((gx, gy), ()):
                    s = int(s)
                    if s in seen: continue
                    seen.add(s); v = int(cc.SR[s])
                    if v == w or v == S.PEAK: continue
                    ya = cc.SA[s, 1] + cc.SL[s]; yb = cc.SB[s, 1] + cc.SL[s]
                    if min(ya, yb) - BARRIER_LEVEL > y or max(ya, yb) + BARRIER_LEVEL < y: continue
                    k = s - S.seg0[v]; rr = S.rights[v]; h = S.HWP[v] * S.esc[v]
                    a = S.SA2[s]; b = a + S.AB2[s]; r0 = rr[k] * h[k]; r1 = rr[k + 1] * h[k + 1]
                    q = [a - r0, b - r1, b + r1, a + r0]
                    ar = area2(q)
                    if abs(ar) < 1e-4: continue
                    if ar < 0: q = [q[0], q[3], q[2], q[1]]
                    pieces = subtract(pieces, q)
                    if not pieces: return pieces
        return pieces

    def _drops(self):
        S = self.S
        for w in self.ways:
            p = S.ROADS[w][3]; h = S.HWP[w] * S.esc[w]; rt = S.rights[w]; excl = {w} | S.partner[w]
            dl = np.zeros(len(p), bool); dr = np.zeros(len(p), bool)
            for i in range(len(p)):
                dl[i] = self.under_higher(p[i, [0, 2]] - rt[i] * h[i], p[i, 1], w, excl)
                dr[i] = self.under_higher(p[i, [0, 2]] + rt[i] * h[i], p[i, 1], w, excl)
            self.drops[w] = (dl, dr); self.lowered += int(dl.sum() + dr.sum())

    def drop_at(self, w, i, t, sp):
        """the drawn drop of road w's ribbon in segment i at t along, sp across (0 left edge, 1 right edge), on
        LoadRoads' two triangles (prevL, l, prevR) and (l, r, prevR) of the quad"""
        dl, dr = self.drops.get(w, (None, None))
        if dl is None: return 0.0
        a, b, c, e = (float(x) * DECK_DROP for x in (dl[i], dl[i + 1], dr[i], dr[i + 1]))
        if t + sp <= 1: return a * (1 - t - sp) + b * t + c * sp
        return e * (t + sp - 1) + b * (1 - sp) + c * (1 - t)


def j1_new(S, R, kind='bridge'):
    """J1 on the new rules: drawn / dropped m, drawn samples inside another carriageway (j1's bands: the
    closest-level road of holds) same (must be 0) / near (now solid), and drawn ones the car still passes
    (J1c: from the deck INSIDE m inside the edge to PASS_OFF beyond it, Query finds another road and
    BarrierBlocks does not wall it; must be 0). Returns dict (passable_rows: (w, side, i, k, q, other road))."""
    cc = S.cc; flag = 2 if kind == 'tunnel' else 1
    res = dict(drawn_m=R.km[kind][0], dropped_m=R.km[kind][1], same_m=0.0, near_m=0.0, passable_m=0.0, own_m=0.0, rows=[])
    for w in S.STRUCT:
        fl = S.ROADS[w][1]
        if not fl & flag or (kind == 'bridge' and fl & 2): continue
        excl = {w} | S.partner[w]
        for side, i, k, q, y, sl, d, qi, qo in R.samples(w, TUNNEL_OFF if kind == 'tunnel' else BRIDGE_OFF):
            sid = S.seg0[w] + i
            if not R.bits[sid] >> ((16 if side > 0 else 0) + k) & 1: continue
            best = None
            for v, (hy, inter, s, d2) in S.holds(q, excl).items():
                if best is None or abs(hy - y) < abs(best): best = hy - y
            if best is None or abs(best) >= NEAR: continue
            res['same_m' if abs(best) < SAME else 'near_m'] += sl
            hit = query_seg(cc, qo, y, True, 2.5, w)
            if hit is None: continue
            if hit[2] == w: res['own_m'] += sl; continue          # beyond the barrier: the way itself (a bend)
            here = query_seg(cc, qi, y, True, 2.5, w)
            if not R.blocks(here, hit, qi, qo): res['passable_m'] += sl; res['rows'].append((w, side, i, k, q, hit[2]))
    return res


def j3_new(S, R):
    """J3 on the new rules: the deck/deck samples of j3_j5 (5 lateral samples per 2 m inside another structure
    ribbon's interior within 0.5 m) with the drawn heights (Rules.drops): m2 with drawn heights within 0.03 m
    (ties) before / after, and m2 where the lower-priority deck is drawn above the higher one before / after"""
    FR = (-0.8, -0.4, 0.0, 0.4, 0.8); out = defaultdict(float); cc = S.cc
    for w in S.STRUCT:
        excl = {w} | S.partner[w]; p = S.ROADS[w][3]; h = S.HWP[w] * S.esc[w]; rt = S.rights[w]; s0 = S.seg0[w]
        for i in range(len(p) - 1):
            c0 = p[i, [0, 2]]; c1 = p[i + 1, [0, 2]]; lxz = float(np.linalg.norm(c1 - c0))
            if lxz < 0.01: continue
            nn = max(1, int(np.ceil(lxz / 2.0)))
            sid = s0 + i; ya = cc.SA[sid, 1] + cc.SL[sid]; yb_ = cc.SB[sid, 1] + cc.SL[sid]
            r0 = rt[i] * h[i]; r1 = rt[i + 1] * h[i + 1]
            for kk in range(nn):
                t = (kk + 0.5) / nn; c = c0 + (c1 - c0) * t; rr = r0 + (r1 - r0) * t; hh = float(np.linalg.norm(rr))
                y = ya + (yb_ - ya) * t
                for f in FR:
                    q = c + rr * f; bs = None
                    for v, (hy, inter, s, d2) in S.holds(q, excl).items():
                        if S.ROADS[v][1] & 3 and inter and (bs is None or abs(hy - y) < abs(bs[1] - y)): bs = (v, hy, s)
                    if bs is None or abs(bs[1] - y) >= 0.5: continue
                    v, hy, s = bs; da = lxz / nn * 2 * hh / len(FR)
                    j = s - S.seg0[v]; a = S.SA2[s]; ab = S.AB2[s]; tv = min(max(float((q - a) @ ab / S.L2[s]), 0.0), 1.0)
                    sd = -(ab[0] * (q[1] - a[1]) - ab[1] * (q[0] - a[0])) / np.sqrt(S.L2[s])
                    hv = (1 - tv) * S.HWP[v][j] * S.esc[v][j] + tv * S.HWP[v][j + 1] * S.esc[v][j + 1]
                    sv = min(max((sd / max(hv, 1e-6) + 1) / 2, 0.0), 1.0)
                    before = y - hy; after = (y - R.drop_at(w, i, t, (f + 1) / 2)) - (hy - R.drop_at(v, j, tv, sv))
                    w_high = bool(R.higher(np.array([w]), v)[0])
                    out['m2'] += da
                    if abs(before) < 0.03: out['tie_before_m2'] += da
                    if abs(after) < 0.03: out['tie_after_m2'] += da
                    if (before < 0) if w_high else (before > 0): out['low_above_before_m2'] += da
                    if (after < 0) if w_high else (after > 0): out['low_above_after_m2'] += da
    return dict(out)

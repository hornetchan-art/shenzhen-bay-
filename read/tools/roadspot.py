"""From a screenshot's place to the data (road-fix-2): the route point, the roads the route drive uses
around it, every road nearby, the points they share and the interchange findings there (J1 barriers in
another carriageway, J2 drivable caps with nothing drawn, J4 width notches; interchange.py), and with
--png a plan of the spot. Works on a corridor_build.py output folder (before gzip); needs no roadscan run.
    python roadspot.py OUT (--s METRES | --xz X Z) [--r 60] [--track route_track.json] [--names roadinfo.json] [--png spot.png]
e.g. python roadspot.py /projects/sandbox/work/corr/out19 --s 20880 --names /projects/sandbox/work/rf/roadinfo.json --png spot_20880.png
--s: metres along the track (the HUD's km x 1000); --xz: a world point (the nearest track point is reported).
"""
import os, sys, json, struct, argparse, importlib.util, numpy as np
from collections import defaultdict

ap = argparse.ArgumentParser()
ap.add_argument('out'); ap.add_argument('--s', type=float); ap.add_argument('--xz', type=float, nargs=2)
ap.add_argument('--r', type=float, default=60.0); ap.add_argument('--track', default='route_track.json')
ap.add_argument('--names'); ap.add_argument('--png')
A = ap.parse_args()
if (A.s is None) == (A.xz is None): ap.error('give --s or --xz')
OUT = A.out
spec = importlib.util.spec_from_file_location('interchange', os.path.join(os.path.dirname(os.path.abspath(__file__)), 'interchange.py'))
ix = importlib.util.module_from_spec(spec); spec.loader.exec_module(ix)
cc, ROADS, HWP, PEAK, LANES = ix.load(OUT)
S = ix.State(cc, ROADS, HWP, PEAK)
RI = json.load(open(A.names, encoding='utf-8')) if A.names else None
CLS = ['motorway', 'trunk', 'primary', 'secondary', 'tertiary', 'other']
def rname(w):
    w = int(w)
    if w < 0: return '-'
    if w == PEAK: return f'{w} Peak Road'
    if RI is None or w >= len(RI): return str(w)
    r = RI[w]; return f'{w} {(r["name"] or r["en"] or r["hw"])[:24]}'
def flags_s(f): return '+'.join(t for b_, t in ((1, 'bridge'), (2, 'tunnel'), (4, 'oneway'), (8, 'link')) if f & b_) or 'ground'

tr = json.load(open(f'{OUT}/{A.track}', encoding='utf-8')); P = np.array(tr['points']); steps = tr['steps']
def name_at(x):
    nm = ''
    for s0, n0 in steps:
        if s0 <= x: nm = n0
    return nm
if A.s is not None:
    i0 = int(np.clip(round(A.s / 2), 0, len(P) - 1)); C = P[i0, :2].copy(); off = 0.0
else:
    C = np.array(A.xz); d = np.hypot(P[:, 0] - C[0], P[:, 1] - C[1]); i0 = int(d.argmin()); off = float(d[i0])
print(f'{OUT}: {A.track} point s {i0 * 2} m x {P[i0, 0]:.1f} z {P[i0, 1]:.1f} y {P[i0, 2]:.2f} ({name_at(i0 * 2)})'
      + (f'; the spot x {C[0]:.1f} z {C[1]:.1f} is {off:.1f} m off the track' if A.xz is not None else ''))

# the route drive within +-150 m (roadscan's 2 m drive: corridor_check.query, ProbeRoute's rules)
a_, b_ = max(0, i0 - 75), min(len(P) - 1, i0 + 75)
yy = P[a_, 2]; st = False; road = -1
q = cc.query(P[a_, :2], yy, False, 8.0)
if q: yy, st, road = q
print(f'route drive s {a_ * 2}-{b_ * 2} m (2 m, the game\'s road query): road changes')
prev = None
for i in range(a_, b_ + 1):
    q = cc.query(P[i, :2], yy, st, 2.5, road)
    if q is None and st: q = cc.query(P[i, :2], yy, True, 6.5, road)
    if q is None:
        if prev != -1: print(f'  s {i * 2:6d}  no road'); prev = -1
        continue
    yy, st, road = q
    if road != prev:
        print(f'  s {i * 2:6d}  {rname(road)} ({flags_s(ROADS[road][1])}) y {yy:.2f}  x {P[i, 0]:.1f} z {P[i, 1]:.1f}'); prev = road

# roads within r
near = S.near_roads(C, A.r)
print(f'roads within {A.r:.0f} m of x {C[0]:.1f} z {C[1]:.1f} (centre line distance; half and height at the nearest point):')
for v, (d, s, t) in sorted(near.items(), key=lambda kv: kv[1][0]):
    if v == PEAK: continue
    cls, fl, width, p = ROADS[v]; i = s - S.seg0[v]
    half = cc.SHA[s] + (cc.SHB[s] - cc.SHA[s]) * t; y = cc.SA[s, 1] + (cc.SB[s, 1] - cc.SA[s, 1]) * t + cc.SL[s]
    print(f'  {rname(v):32s} class {cls} ({CLS[min(cls, 5)]}) {flags_s(fl):18s} lanes {LANES[v]} width {width:4.1f} half {half:5.2f} '
          f'y {y:7.2f} dist {d:5.1f} m (segment {i} of {len(p) - 1})')

# shared points (5 cm keys) within r
keys = set()
for v in near:
    if v == PEAK: continue
    p = ROADS[v][3]
    for i in np.nonzero(np.hypot(p[:, 0] - C[0], p[:, 2] - C[1]) <= A.r)[0]: keys.add(ix.key(p[i]))
print('points shared by 2+ ways (end / through, use count; partners = joined end to end):')
for k in sorted(keys, key=lambda k: np.hypot(k[0] / 20 - C[0], k[1] / 20 - C[1])):
    l = S.at_key[k]
    if len({w for w, _ in l}) < 2: continue
    y = ROADS[l[0][0]][3][l[0][1], 1]
    parts = []
    for w, i in l:
        end = i == 0 or i == len(ROADS[w][3]) - 1
        pp = [v for v, _ in l if v in S.partner[w]]
        parts.append(f'{rname(w)} {"end" if end else "through"} {i} half {HWP[w][i]:.2f} y {ROADS[w][3][i, 1]:.2f}'
                     + (f' (partner {", ".join(str(v) for v in pp)})' if pp else ''))
    print(f'  x {k[0] / 20:.2f} z {k[1] / 20:.2f} ({np.hypot(k[0] / 20 - C[0], k[1] / 20 - C[1]):.1f} m) use {S.use[k]}:')
    for t_ in parts: print(f'      {t_}')

# J1 / J2 / J4 within r
ways = [v for v in near if v in set(S.STRUCT)]
j1 = {kind: ix.j1(S, kind, ways, samples=True) for kind in ('bridge', 'tunnel')}
def dist(q): return float(np.hypot(q[0] - C[0], q[1] - C[1]))
print(f'J1 barrier stretches >= {ix.STRETCH:.0f} m inside another carriageway (same |dh| < 0.5 m, near 0.5-2.5 m) within {A.r:.0f} m:')
for kind, r in j1.items():
    for x in sorted(r['stretches'], key=lambda x: (x['w'], x['side'])):
        if min(dist(x['q0']), dist(x['q1'])) > A.r: continue
        print(f'  {kind} {rname(x["w"])} {"L" if x["side"] < 0 else "R"} in {rname(x["v"])} ({x["kind"]}{", cap" if x["cap"] else ""}): '
              f'{x["L"]:5.1f} m {x["band"]} {x["rel"]} max|dh| {x["mdh"]:.2f} from x {x["q0"][0]:.1f} z {x["q0"][1]:.1f} to x {x["q1"][0]:.1f} z {x["q1"][1]:.1f}')
j24 = ix.j2_j4(S, keys)
print('J2 caps with nothing drawn / J4 width notches at those points:')
for a, w, i, na in j24['caps']:
    xz = ROADS[w][3][i, [0, 2]]; print(f'  J2 {rname(w)} ({S.kind(w)}) end {i}: {a:.1f} m2 ({na} of 36 samples) x {xz[0]:.1f} z {xz[1]:.1f}')
for dw, w, i, others in j24['notches']:
    print(f'  J4 {rname(w)} ({S.kind(w)}) end {i} half {HWP[w][i]:.2f} sticks out {dw:.2f} m past {", ".join(rname(v) for v, _ in others)}')

if A.png:
    os.environ.setdefault('MPLCONFIGDIR', os.path.dirname(os.path.abspath(A.png)))
    import matplotlib; matplotlib.use('Agg'); import matplotlib.pyplot as plt
    from matplotlib.patches import Polygon
    R = A.r * 1.5
    fig, ax = plt.subplots(figsize=(11, 11))
    for v in S.near_roads(C, R * 1.5):
        if v == PEAK: continue
        cls, fl, width, p = ROADS[v]; rt = S.rights[v]; h = HWP[v][:, None]
        L = p[:, [0, 2]] - rt * h; Rr = p[:, [0, 2]] + rt * h
        col = 'tab:purple' if fl & 2 else 'tab:orange' if fl & 1 else 'lightgray'
        ax.add_patch(Polygon(np.vstack([L, Rr[::-1]]), closed=True, fc=col, ec='k', lw=0.3, alpha=0.35))
        ax.plot(p[:, 0], p[:, 2], '-', color='k', lw=0.4)
        k = int(np.hypot(p[:, 0] - C[0], p[:, 2] - C[1]).argmin())
        ax.text(p[k, 0], p[k, 2], f'{v}\n{p[k, 1]:.1f}', fontsize=7, clip_on=True)
    # barriers as the game draws them; red where another carriageway at the same level holds them (J1a)
    allw = [v for v in S.near_roads(C, R * 1.5) if v in set(S.STRUCT)]
    for kind in ('bridge', 'tunnel'):
        r = ix.j1(S, kind, allw, samples=True)
        line = defaultdict(list)
        for w, side, q, bd in r['samples']: line[(w, side)].append((q[0], q[1], bd == 'same'))
        for (w, side), pts in line.items():
            pts = np.array(pts)
            ax.plot(pts[:, 0], pts[:, 1], '-', color='saddlebrown' if kind == 'bridge' else 'indigo', lw=0.9)
            red = pts[:, 2] > 0
            if red.any():
                xr = np.where(red, pts[:, 0], np.nan); zr = np.where(red, pts[:, 1], np.nan)
                ax.plot(xr, zr, '-', color='red', lw=2.2)
    if os.path.exists(f'{OUT}/rails.bytes'):
        rb = open(f'{OUT}/rails.bytes', 'rb').read(); nr = struct.unpack_from('<I', rb, 4)[0]; o = 8
        for k in range(nr):
            npt, typ, _ = struct.unpack_from('<HBB', rb, o); o += 4
            q = np.frombuffer(rb, np.float32, npt * 3, o).reshape(-1, 3); o += npt * 12
            if np.hypot(q[:, 0] - C[0], q[:, 2] - C[1]).min() < R * 1.5: ax.plot(q[:, 0], q[:, 2], '-', color='blue', lw=1.2)
    ax.plot(P[:, 0], P[:, 1], '--', color='green', lw=1)
    ax.plot([P[i0, 0]], [P[i0, 1]], 'g*', ms=15)
    ax.set_xlim(C[0] - R, C[0] + R); ax.set_ylim(C[1] - R, C[1] + R); ax.set_aspect('equal')
    ax.set_title(f'{A.track} s {i0 * 2}: orange bridge, purple tunnel, gray ground; brown/indigo barriers, red = in another\n'
                 f'carriageway at the same level (J1a); blue W-beams; green route, star = car (road id, height)', fontsize=9)
    fig.savefig(A.png, dpi=80); plt.close(fig)
    print('wrote', A.png)

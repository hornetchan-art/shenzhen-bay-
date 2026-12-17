"""The structure kinks > 4 % (grade change at one node) on OUT/roads.bytes (stored RDS2 heights),
classified by cause with corridor_build.py's solve state (exec up to the terrain grid), and whether they
lie on the corridor or Binhai route (round 1, FEAT-004 / B12). Run in the corridor work folder
(corridor_build.py's inputs, e.g. /projects/sandbox/work/corr):
    python kinkleft.py OUT [--scratch DIR] [--build corridor_build.py]
e.g. python kinkleft.py /projects/sandbox/work/corr/out19 --scratch /projects/sandbox/work/tmp/kk
--scratch: corridor_build.py's output folder argument (only created; default a temp folder).
"""
import sys, os, json, struct, argparse, tempfile, numpy as np
from collections import Counter
from scipy.spatial import cKDTree
ap_ = argparse.ArgumentParser(); ap_.add_argument('out'); ap_.add_argument('--scratch')
ap_.add_argument('--build', default=os.path.join(os.path.dirname(os.path.abspath(__file__)), '../../hk-race/tools/unity_bake/corridor_build.py'))
A = ap_.parse_args()
OUT = A.out
src = open(A.build, encoding='utf-8').read()
cut = src.index("# ---------------------------------------------------------------- terrain grid (regular 60 m in world metres)")
sys.argv = ['cb', A.scratch or tempfile.mkdtemp(prefix='kk')]; g = {'__name__': 'cb'}
sys.path.insert(0, os.path.dirname(os.path.abspath(A.build)))
exec(compile(src[:cut], 'cbp', 'exec'), g)
rl = g['road_list']; h = g['h']; lb = g['lb']; ub = g['ub']; E = g['E']; N = g['N']
held = g['held']; free = g['free']; approach = g['approach']; near_peak = g['near_peak']
deg = np.zeros(N, int); np.add.at(deg, E[:, 0], 1); np.add.at(deg, E[:, 1], 1)
atb = (np.abs(h - ub) < 0.02) | (np.abs(h - lb) < 0.02)
fixed = near_peak | (~free & ~approach)
routes = {}
for nm, f in (('corridor', 'route_track.json'), ('Binhai', 'binhai_track.json')):
    P = np.array(json.load(open(f'{OUT}/{f}', encoding='utf-8'))['points'])
    routes[nm] = (cKDTree(P[:, :2]), np.arange(len(P)) * 2.0)
b = open(f'{OUT}/roads.bytes', 'rb').read(); n = struct.unpack_from('<I', b, 4)[0]; o = 8
rows = []
for w in range(n):
    cls, lanes, sw, flags, width, npt = struct.unpack_from('<BBBBfI', b, o); o += 12
    p = np.frombuffer(b, np.float32, npt * 3, o).reshape(-1, 3).astype(float); o += npt * 12
    if w == n - 1 or npt < 3 or not flags & 3: continue
    ds = np.linalg.norm(np.diff(p[:, [0, 2]], axis=0), axis=1)
    gg = np.diff(p[:, 1]) / np.maximum(ds, 1e-6); dg = np.abs(np.diff(gg)); ok = (ds[:-1] > 1.0) & (ds[1:] > 1.0)
    nd = rl[w]['nodes']
    for k in np.nonzero(ok & (dg > 0.04))[0]:
        j = nd[k + 1]; nb = [nd[k], nd[k + 2]]; three = [j] + nb
        if atb[j] or atb[nb].any(): cause = 'clearance bound'
        elif held[three].any() or fixed[three].any(): cause = 'held branch / anchor'
        elif deg[three].max() > 2: cause = 'junction node'
        elif min(ds[k], ds[k + 1]) < 3.0: cause = 'short segments'
        else: cause = 'other'
        on = ''
        for rn, (tr, sv) in routes.items():
            dd, ii = tr.query(p[k + 1, [0, 2]])
            if dd < width / 2: on = f'{rn} s {sv[ii]:.0f}'
        rows.append(dict(w=w, k=k + 1, dg=dg[k], cls=cls, cause=cause, x=p[k + 1, 0], z=p[k + 1, 2], on=on,
                         name=rl[w]['name'], kind='tunnel' if flags & 2 else 'bridge'))
for grp, sel in (('expressway (class <= 1)', lambda r: r['cls'] <= 1), ('other structures', lambda r: r['cls'] > 1)):
    rr = [r for r in rows if sel(r)]
    print(f'{grp}: {len(rr)} nodes > 4 %; by cause', dict(Counter(r['cause'] for r in rr).most_common()),
          '; on a route', sum(bool(r['on']) for r in rr))
    for r in sorted(rr, key=lambda r: -r['dg'])[:12]:
        print(f"   {r['dg'] * 100:5.1f} %  way {r['w']} {r['name'] or '-'} ({r['kind']}, class {r['cls']}) node {r['k']}  x {r['x']:.0f} z {r['z']:.0f}  [{r['cause']}] {r['on']}")
print('on a route:')
for r in sorted([r for r in rows if r['on']], key=lambda r: r['on']):
    print(f"   {r['on']}: {r['dg'] * 100:.1f} %  way {r['w']} {r['name'] or '-'} node {r['k']}  x {r['x']:.0f} z {r['z']:.0f}  [{r['cause']}]")

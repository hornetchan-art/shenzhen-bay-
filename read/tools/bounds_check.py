"""Clearance bounds at the worst bridge/tunnel kinks of round 1 (runs corridor_build.py up to the terrain
grid and prints the solved heights, the bounds and the flags per node). Run in the corridor work folder
(corridor_build.py's inputs, e.g. /projects/sandbox/work/corr):
    python bounds_check.py [--scratch DIR] [--build corridor_build.py]
e.g. python bounds_check.py --scratch /projects/sandbox/work/tmp/kk
--scratch: corridor_build.py's output folder argument (only created; default a temp folder).
"""
import sys, os, argparse, tempfile, numpy as np
ap = argparse.ArgumentParser(); ap.add_argument('--scratch')
ap.add_argument('--build', default=os.path.join(os.path.dirname(os.path.abspath(__file__)), '../../hk-race/tools/unity_bake/corridor_build.py'))
A = ap.parse_args()
src = open(A.build, encoding='utf-8').read()
cut = src.index("# ---------------------------------------------------------------- terrain grid (regular 60 m in world metres)")
pre = src[:cut].replace("h = _hold_branches(h)\n", "h_before_hold = h.copy()\nh = _hold_branches(h)\n")
if 'h_before_hold' not in pre:          # FEAT-004: _hold_branches returns (h, held)
    pre = pre.replace("h, held = _hold_branches(h)\n", "h_before_hold = h.copy()\nh, held = _hold_branches(h)\n", 1)
sys.argv = ['cb', A.scratch or tempfile.mkdtemp(prefix='kk')]; g = {'__name__': 'cb'}
sys.path.insert(0, os.path.dirname(os.path.abspath(A.build)))
exec(compile(pre, 'cbp', 'exec'), g)
rl = g['road_list']; h = g['h']; lb = g['lb']; ub = g['ub']; hb = g['h_before_hold']; free = g['free']; ap = g['approach']; XY = g['XY']
for wi, ks in ((2326, range(3, 13)), (993, range(384, 395)), (2925, range(0, 6)), (978, range(0, 7))):
    nd = rl[wi]['nodes']; print('way', wi, rl[wi]['name'], 'tunnel' if rl[wi]['tunnel'] else 'bridge', 'nodes', len(nd))
    s = np.r_[0, np.cumsum(np.linalg.norm(np.diff(XY[nd], axis=0), axis=1))]
    for k in ks:
        if k >= len(nd): break
        j = nd[k]
        gr = (h[nd[k + 1]] - h[j]) / max(s[k + 1] - s[k], 1e-6) if k + 1 < len(nd) else float('nan')
        tag = ('AT UB ' if abs(h[j] - ub[j]) < 0.02 else '') + ('AT LB' if abs(h[j] - lb[j]) < 0.02 else '')
        print(f'   node {k} s={s[k]:6.1f} h={h[j]:8.2f} (before hold {hb[j]:8.2f}) lb={lb[j]:8.2f} ub={ub[j]:8.2f} free={bool(free[j])} approach={bool(ap[j])} grade to next {gr * 100:+.1f}%  {tag}')

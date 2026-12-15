"""Height jerk along the corridor route at 130 km/h on the baked data (game road-level rules,
end-cap penalty included): RMS of frame-to-frame 2nd differences of the road height in
windows of 200 m, worst windows listed.  python jerkscan.py OUT [s0_km s1_km]"""
import sys, json, numpy as np
ARGS = sys.argv[1:]            # (loading corridor_check below replaces sys.argv)
OUT = ARGS[0]
import importlib.util
import os
CC = os.path.join(os.path.dirname(os.path.abspath(__file__)), '../../hk-race/tools/unity_bake/corridor_check.py')
spec = importlib.util.spec_from_file_location('cc', CC)
cc = importlib.util.module_from_spec(spec); sys.argv = [sys.argv[0], OUT]; spec.loader.exec_module(cc)
r = json.load(open(f'{OUT}/route_track.json', encoding='utf-8')); P = np.array(r['points']); steps = r['steps']
seg = np.r_[0, np.cumsum(np.linalg.norm(np.diff(P[:, :2], axis=0), axis=1))]
L = seg[-1]
a0 = float(ARGS[1]) * 1000 if len(ARGS) > 1 else 0.0
a1 = float(ARGS[2]) * 1000 if len(ARGS) > 2 else L
def name_at(x):
    nm = ''
    for s0, n0 in steps:
        if s0 <= x: nm = n0
    return nm
ds = 130 / 3.6 / 60.0
S = np.arange(a0, min(a1, L), ds)
X = np.interp(S, seg, P[:, 0]); Z = np.interp(S, seg, P[:, 1]); Y0 = np.interp(S, seg, P[:, 2])
H = np.full(len(S), np.nan); yy = Y0[0]; st = False; road = -1
q = cc.query(np.array([X[0], Z[0]]), yy, False, 8.0)
if q: yy, st, road = q
for i in range(len(S)):
    p = np.array([X[i], Z[i]])
    q = cc.query(p, yy, st, 2.5, road)
    if q is None: q = cc.query(p, yy, True, 8.0, road)
    if q is None: continue
    yy, st, road = q; H[i] = yy
ok = ~np.isnan(H)
j = np.full(len(S), np.nan); j[1:-1] = H[2:] - 2 * H[1:-1] + H[:-2]
W = int(200 / ds); res = []
for k in range(0, len(S) - W, W):
    w = j[k:k + W]; w = w[~np.isnan(w)]
    if len(w) < W // 2: continue
    res.append((np.sqrt((w ** 2).mean()) * 1000, np.abs(w).max() * 1000, S[k], name_at(S[k])))
res.sort(reverse=True)
print(f'route {L/1000:.1f} km, {a0/1000:.1f}-{min(a1,L)/1000:.1f} km, {ok.sum()}/{len(S)} frames on a road, windows {len(res)}')
print('overall RMS jerk %.2f mm' % (np.sqrt(np.nanmean(j ** 2)) * 1000))
for v, m, s0, nm in res[:25]: print(f'  {s0/1000:6.2f} km  RMS {v:7.2f} mm  max {m:7.1f} mm  {nm}')

"""List height steps along the route at 130 km/h frames (first difference minus the local slope)
python stepscan.py OUT s0_km s1_km [thresh_m]"""
import sys, json, numpy as np
OUT = sys.argv[1]; a0 = float(sys.argv[2]) * 1000; a1 = float(sys.argv[3]) * 1000
th = float(sys.argv[4]) if len(sys.argv) > 4 else 0.1
import importlib.util
import os
CC = os.path.join(os.path.dirname(os.path.abspath(__file__)), '../../hk-race/tools/unity_bake/corridor_check.py')
spec = importlib.util.spec_from_file_location('cc', CC)
cc = importlib.util.module_from_spec(spec); sys.argv = [sys.argv[0], OUT]; spec.loader.exec_module(cc)
r = json.load(open(f'{OUT}/route_track.json', encoding='utf-8')); P = np.array(r['points']); steps = r['steps']
seg = np.r_[0, np.cumsum(np.linalg.norm(np.diff(P[:, :2], axis=0), axis=1))]
def name_at(x):
    nm = ''
    for s0, n0 in steps:
        if s0 <= x: nm = n0
    return nm
ds = 130 / 3.6 / 60.0
S = np.arange(max(0, a0 - 300), a1, ds)
X = np.interp(S, seg, P[:, 0]); Z = np.interp(S, seg, P[:, 1]); Y0 = np.interp(S, seg, P[:, 2])
yy = Y0[0]; st = False; road = -1
q = cc.query(np.array([X[0], Z[0]]), yy, False, 8.0)
if q: yy, st, road = q
H = []; R = []; ST = []
for i in range(len(S)):
    p = np.array([X[i], Z[i]])
    q = cc.query(p, yy, st, 2.5, road)
    if q is None: q = cc.query(p, yy, True, 8.0, road)
    if q is not None: yy, st, road = q
    H.append(yy); R.append(road); ST.append(st)
H = np.array(H); d = np.diff(H)
for i in range(2, len(d) - 2):
    if S[i] < a0: continue
    slope = (d[i - 2] + d[i + 2]) / 2
    if abs(d[i] - slope) > th:
        print(f'  s={S[i]/1000:7.3f} km  x={X[i]:9.1f} z={Z[i]:9.1f}  h {H[i]:7.2f} -> {H[i+1]:7.2f} (step {d[i]-slope:+.2f} m)  road {R[i]} -> {R[i+1]} struct {ST[i]}->{ST[i+1]}  route y {Y0[i]:.2f}  {name_at(S[i])}')

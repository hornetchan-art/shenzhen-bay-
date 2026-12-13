"""Drive the corridor route on the baked road data with the game's road-level rules
(CorridorWorld.Query): reports route points with no road at the car's level and big steps.
    python corridor_check.py OUT   (OUT = corridor_build.py output folder, before gzip)
"""
import json, struct, sys, numpy as np
from collections import defaultdict
OUT = sys.argv[1] if len(sys.argv) > 1 else 'out2'
b = open(f'{OUT}/roads.bytes', 'rb').read()
n = struct.unpack_from('<I', b, 4)[0]; o = 8
SA, SB, SH, SF = [], [], [], []
for w in range(n):
    cls, lanes, layer, flags, width, npt = struct.unpack_from('<BBbBfI', b, o); o += 12
    p = np.frombuffer(b, np.float32, npt * 3, o).reshape(-1, 3).astype(np.float64); o += npt * 12
    for i in range(npt - 1): SA.append(p[i]); SB.append(p[i + 1]); SH.append(width / 2); SF.append(flags & 3)
SA = np.array(SA); SB = np.array(SB); SH = np.array(SH); SF = np.array(SF)
CELL = 32.0
grid = defaultdict(list)
for i in range(len(SA)):
    mn = np.minimum(SA[i, [0, 2]], SB[i, [0, 2]]) - SH[i]; mx = np.maximum(SA[i, [0, 2]], SB[i, [0, 2]]) + SH[i]
    for gx in range(int(np.floor(mn[0] / CELL)), int(np.floor(mx[0] / CELL)) + 1):
        for gy in range(int(np.floor(mn[1] / CELL)), int(np.floor(mx[1] / CELL)) + 1): grid[(gx, gy)].append(i)
def query(p, y, from_struct):
    l = grid.get((int(np.floor(p[0] / CELL)), int(np.floor(p[1] / CELL))))
    if not l: return None
    l = np.array(l); a = SA[l][:, [0, 2]]; ab = SB[l][:, [0, 2]] - a
    t = np.clip(((p - a) * ab).sum(1) / np.maximum((ab * ab).sum(1), 1e-4), 0, 1)
    dd = ((a + ab * t[:, None] - p) ** 2).sum(1)
    hy = SA[l, 1] + (SB[l, 1] - SA[l, 1]) * t
    dy = hy - y; st = SF[l] != 0
    ok = (dd <= SH[l] ** 2) & np.where(from_struct | st, np.abs(dy) < 2.5, (dy > -2.5) & (dy < 6))
    if not ok.any(): return None
    k = np.argmin(np.where(ok, np.abs(dy), np.inf))
    return hy[k], st[k]
r = json.load(open(f'{OUT}/route_track.json', encoding='utf-8'))
P = np.array(r['points']); steps = r['steps']
def name_at(x):
    nm = ''
    for s0, n0 in steps:
        if s0 <= x: nm = n0
    return nm
y = P[0, 2]; on_struct = False; miss = []; jumps = []
q = query(P[0, [0, 1]], y, False); y = q[0] if q else y
for k in range(1, len(P)):
    q = query(P[k, [0, 1]], y, on_struct)
    if q is None: miss.append(k); continue
    if abs(q[0] - y) > 0.6: jumps.append((k, q[0] - y))
    y, on_struct = q
print('route points', len(P), 'no road at the car level:', len(miss), 'height jumps > 0.6 m per 2 m:', len(jumps))
groups = []
for k in miss:
    if groups and k - groups[-1][-1] <= 3: groups[-1].append(k)
    else: groups.append([k])
for g in groups[:30]: print(f'  miss s={g[0]*2:6d} m x{len(g)}  {name_at(g[0]*2)}')
for k, dy in jumps[:30]: print(f'  jump s={k*2:6d} m dy={dy:+.2f}  {name_at(k*2)}')

"""Drive the corridor route on the baked data with the game's road-level rules (mirror of
CorridorWorld.Query and PeakRoadGame.ProbeRoute, ribbon lifts and the current-road preference
included): lists route points with no road at the car's level and height steps over 1 m.
    python corridor_check.py OUT   (OUT = corridor_build.py output folder, before gzip)
"""
import json, struct, sys, numpy as np
from collections import defaultdict
OUT = sys.argv[1] if len(sys.argv) > 1 else 'out2'
hg = open(f'{OUT}/heightgrid.bytes', 'rb').read()
rows, cols = struct.unpack_from('<II', hg, 4); gx0, gz0, gst = struct.unpack_from('<3f', hg, 12)
MASK = np.frombuffer(hg, np.uint8, rows * cols, 24 + rows * cols * 4)
def is_photo(x, z):
    c = int(round((x - gx0) / gst)); r = int(round((z - gz0) / gst))
    return 0 <= c < cols and 0 <= r < rows and MASK[r * cols + c] == 2
b = open(f'{OUT}/roads.bytes', 'rb').read(); n = struct.unpack_from('<I', b, 4)[0]; o = 8
RDS2 = b[:4] == b'RDS2'          # heights include the surface lift (corridor_build.py); RDS1: the game's lift rules
SA, SB, SH, SF, SL, SR = [], [], [], [], [], []
for w in range(n):
    cls, lanes, layer, flags, width, npt = struct.unpack_from('<BBbBfI', b, o); o += 12
    p = np.frombuffer(b, np.float32, npt * 3, o).reshape(-1, 3).astype(np.float64); o += npt * 12
    peak = flags & 16
    for i in range(npt - 1):
        lift = 0.0 if RDS2 else 0.15 if peak else ((0.04 if not flags & 3 else 0.05 + (5 - min(5, cls)) * 0.012 + (0.006 if flags & 8 else 0)) + (0.3 if is_photo(p[i, 0], p[i, 2]) else 0))
        SA.append(p[i]); SB.append(p[i + 1]); SH.append(width / 2); SF.append(flags & 3); SL.append(lift); SR.append(w)
SA = np.array(SA); SB = np.array(SB); SH = np.array(SH); SF = np.array(SF); SL = np.array(SL); SR = np.array(SR)
CELL = 32.0
grid = defaultdict(list)
mn = np.minimum(SA[:, [0, 2]], SB[:, [0, 2]]) - SH[:, None]; mx = np.maximum(SA[:, [0, 2]], SB[:, [0, 2]]) + SH[:, None]
for i in range(len(SA)):
    for gx in range(int(np.floor(mn[i, 0] / CELL)), int(np.floor(mx[i, 0] / CELL)) + 1):
        for gy in range(int(np.floor(mn[i, 1] / CELL)), int(np.floor(mx[i, 1] / CELL)) + 1): grid[(gx, gy)].append(i)
def query(p, y, from_struct, tol=2.5, prefer=-1):
    l = grid.get((int(np.floor(p[0] / CELL)), int(np.floor(p[1] / CELL))))
    if not l: return None
    l = np.array(l); a = SA[l][:, [0, 2]]; ab = SB[l][:, [0, 2]] - a
    traw = ((p - a) * ab).sum(1) / np.maximum((ab * ab).sum(1), 1e-4); t = np.clip(traw, 0, 1)
    dd = ((a + ab * t[:, None] - p) ** 2).sum(1)
    hy = SA[l, 1] + (SB[l, 1] - SA[l, 1]) * t + SL[l]
    dy = hy - y; st = SF[l] != 0
    ok = (dd <= SH[l] ** 2) & np.where(from_struct | st, np.abs(dy) < tol, (dy > -tol) & (dy < tol + 3.5))
    if not ok.any(): return None
    cap = (traw < -0.001) | (traw > 1.001)                     # past a segment end: last resort (as the game)
    score = np.abs(dy) - np.where(SR[l] == prefer, 0.3, 0.0) + np.where(cap, 1.0, 0.0)
    k = np.argmin(np.where(ok, score, np.inf))
    return hy[k], bool(st[k]), int(SR[l[k]])
if __name__ == '__main__':
    r = json.load(open(f'{OUT}/route_track.json', encoding='utf-8')); P = np.array(r['points']); steps = r['steps']
    def name_at(x):
        nm = ''
        for s0, n0 in steps:
            if s0 <= x: nm = n0
        return nm
    yy = P[0, 2]; st = False; lost = 0; miss = []; big = []; road = -1
    for i in range(len(P)):
        pp = P[i, :2]
        q = query(pp, yy, st, 2.5, road)
        if q is None and st: q = query(pp, yy, True, 6.5, road)
        if q is None:
            miss.append(i); lost += 1
            if lost > 25: yy = P[i, 2]; lost = 0
            continue
        lost = 0
        if abs(q[0] - yy) > 1.0: big.append((i, q[0] - yy))
        yy, st, road = q[0], q[1], q[2]
    print('misses', len(miss), 'steps > 1 m', len(big))
    groups = []
    for k in miss:
        if groups and k - groups[-1][-1] <= 3: groups[-1].append(k)
        else: groups.append([k])
    for g in groups: print(f'  miss s={g[0]*2} m x{len(g)} {name_at(g[0]*2)} at {P[g[0], :2].round(1)}')
    for k, dy in big: print(f'  step s={k*2} m dy={dy:+.2f} {name_at(k*2)} at {P[k, :2].round(1)}')

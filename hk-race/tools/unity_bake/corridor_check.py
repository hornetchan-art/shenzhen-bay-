"""Drive the corridor route on the baked data with the game's road-level rules (mirror of
CorridorWorld.Query and PeakRoadGame.ProbeRoute, ribbon lifts, the current-road preference, the
at-grade blend and the per-point half widths of the HWD1 trailer included): lists route points with
no road at the car's level and height steps over 1 m.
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
SA, SB, SHA, SF, SL, SR = [], [], [], [], [], []
PEAK = -1                        # our Peak Road (flag 16, the last road): never in the at-grade blend
NPT = []
for w in range(n):
    cls, lanes, layer, flags, width, npt = struct.unpack_from('<BBbBfI', b, o); o += 12
    p = np.frombuffer(b, np.float32, npt * 3, o).reshape(-1, 3).astype(np.float64); o += npt * 12
    peak = flags & 16
    if peak: PEAK = w
    NPT.append(npt)
    for i in range(npt - 1):
        lift = 0.0 if RDS2 else 0.15 if peak else ((0.04 if not flags & 3 else 0.05 + (5 - min(5, cls)) * 0.012 + (0.006 if flags & 8 else 0)) + (0.3 if is_photo(p[i, 0], p[i, 2]) else 0))
        SA.append(p[i]); SB.append(p[i + 1]); SHA.append(width / 2); SF.append(flags & 3); SL.append(lift); SR.append(w)
SA = np.array(SA); SB = np.array(SB); SHA = np.array(SHA); SF = np.array(SF); SL = np.array(SL); SR = np.array(SR)
SHB = SHA.copy()
# HWD1 trailer (corridor_build.py): the half width per point, tapered where ways join end to end. As
# the game (Seg.half / halfB): the half at a segment's start (SHA) and end (SHB), the carriageway at t
# is SHA + (SHB - SHA) * t. SH = the larger of the two: the grid bounds and the scanners that test a
# whole segment against one half width
HWD1 = len(b) >= o + 8 and b[o:o + 4] == b'HWD1' and struct.unpack_from('<I', b, o + 4)[0] == sum(NPT)
if HWD1:
    hw = np.frombuffer(b, np.float32, sum(NPT), o + 8).astype(np.float64)
    st_ = np.cumsum(NPT) - NPT; ia = np.concatenate([st_[w] + np.arange(NPT[w] - 1) for w in range(n)]).astype(int)
    SHA = hw[ia]; SHB = hw[ia + 1]
SH = np.maximum(SHA, SHB)
CELL = 32.0
grid = defaultdict(list)
mn = np.minimum(SA[:, [0, 2]], SB[:, [0, 2]]) - SH[:, None]; mx = np.maximum(SA[:, [0, 2]], SB[:, [0, 2]]) + SH[:, None]
for i in range(len(SA)):
    for gx in range(int(np.floor(mn[i, 0] / CELL)), int(np.floor(mx[i, 0] / CELL)) + 1):
        for gy in range(int(np.floor(mn[i, 1] / CELL)), int(np.floor(mx[i, 1] / CELL)) + 1): grid[(gx, gy)].append(i)
BLEND_BAND, BLEND_SOFT = 1.5, 0.5   # at-grade blend: roads within 1.5 m of the car's level, the last 0.5 m fading
def smooth01(x):
    x = np.clip(x, 0, 1)
    return x * x * (3 - 2 * x)
def query(p, y, from_struct, tol=2.5, prefer=-1):
    l = grid.get((int(np.floor(p[0] / CELL)), int(np.floor(p[1] / CELL))))
    if not l: return None
    l = np.array(l); a = SA[l][:, [0, 2]]; ab = SB[l][:, [0, 2]] - a
    traw = ((p - a) * ab).sum(1) / np.maximum((ab * ab).sum(1), 1e-4); t = np.clip(traw, 0, 1)
    dd = ((a + ab * t[:, None] - p) ** 2).sum(1)
    ht = SHA[l] + (SHB[l] - SHA[l]) * t                         # the half width at t (tapers)
    hy = SA[l, 1] + (SB[l, 1] - SA[l, 1]) * t + SL[l]
    dy = hy - y; st = SF[l] != 0
    ok = (dd <= ht ** 2) & np.where(from_struct | st, np.abs(dy) < tol, (dy > -tol) & (dy < tol + 3.5))
    if not ok.any(): return None
    cap = (traw < -0.001) | (traw > 1.001)                     # past a segment end: last resort (as the game)
    score = np.abs(dy) - np.where(SR[l] == prefer, 0.3, 0.0) + np.where(cap, 1.0, 0.0)
    k = np.argmin(np.where(ok, score, np.inf))
    if st[k] or SR[l[k]] == PEAK: return hy[k], bool(st[k]), int(SR[l[k]])
    # at-grade overlaps (as the game): the height is the blend of every ground carriageway under p
    # within 1.5 m of the car's level (inside a segment, not the Peak Road; per road its closest
    # segment), each weighted by how deep inside its carriageway p lies (0 at its edge), so leaving
    # one carriageway for another is continuous; road and structure flag stay the picked segment's
    cand = (dd <= ht ** 2) & ~st & ~cap & (SR[l] != PEAK) & (np.abs(dy) < BLEND_BAND)
    ci = np.nonzero(cand)[0]; roads = SR[l[ci]]
    o_ = np.lexsort((dd[ci], roads)); ci = ci[o_]; roads = roads[o_]
    ci = ci[np.r_[True, roads[1:] != roads[:-1]]] if len(ci) else ci
    if len(ci) < 2: return hy[k], False, int(SR[l[k]])
    w = smooth01(1 - np.sqrt(dd[ci]) / ht[ci]) * smooth01((BLEND_BAND - np.abs(dy[ci])) / BLEND_SOFT)
    if w.sum() <= 1e-6: return hy[k], False, int(SR[l[k]])
    return float((w * hy[ci]).sum() / w.sum()), False, int(SR[l[k]])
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

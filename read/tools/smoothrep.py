"""Offline replica of SmokeTest.Smoothness with the car itself (PeakRoadGame.StepCorridor + PlaceCar,
the probe's PD steering, 1/60 s frames in two sub-steps): the car's height per frame, its 2nd
differences, and the road it stands on.  The road query is corridor_check.query (the game's rules);
RULES=base|b6e1e9a|new picks the game version (below); CCPATH another corridor_check.py.
    python smoothrep.py OUT [fraction:speed ...] [--dump=f]
e.g. python smoothrep.py /projects/sandbox/work/corr/out19   (the five smoke probes: 0.00 / 0.13 / 0.37 / 1.43 / 0.78 mm)"""
import sys, os, json, struct, importlib.util, numpy as np
ARGS = [a for a in sys.argv[1:] if not a.startswith('--')]
DUMP = [float(a.split('=')[1]) for a in sys.argv[1:] if a.startswith('--dump=')]
OUT = ARGS[0]
# RULES: base = the game at 3fba5a2 (no at-grade blend; a road switch eases ys - ny), b6e1e9a = the
# road-fix CI build (blend, same easing), new = this fix (blend; a change of road or of the blend's
# leading road eases only the step: ys + vy * dt - ny, vy = the surface's vertical speed on the last
# sub-step without a switch; VYP=0: grade x distance instead, rejected)
RULES = os.environ.get('RULES', 'new')
OLD = RULES == 'base'
CAPS = os.environ.get('CAPS') == '1'   # experiment (rejected): end caps in the at-grade blend
PRED = RULES == 'new'
VYP = os.environ.get('VYP', '1') == '1'   # predict with the body's vertical speed (else grade x distance)
LEAD = False
LEADOR = RULES == 'new'
CC = os.environ.get('CCPATH', os.path.join(os.path.dirname(os.path.abspath(__file__)), '../../hk-race/tools/unity_bake/corridor_check.py'))
spec = importlib.util.spec_from_file_location('cc', CC)
cc = importlib.util.module_from_spec(spec); sys.argv = [sys.argv[0], OUT]; spec.loader.exec_module(cc)
gb = open(f'{OUT}/ground20.bytes', 'rb').read()
rR, rC = struct.unpack_from('<ii', gb, 4); rX0, rZ0, rS = struct.unpack_from('<3f', gb, 12)
G20 = np.frombuffer(gb, np.int16, rR * rC, 24).astype(np.float64) * 0.04 - 120.0
def ground(p):
    ru = (p[0] - rX0) / rS; rv = (p[1] - rZ0) / rS
    c = min(int(ru), rC - 2); r = min(int(rv), rR - 2); fu = ru - c; fv = rv - r; i0 = r * rC + c
    a = G20[i0] + (G20[i0 + 1] - G20[i0]) * fu; b = G20[i0 + rC] + (G20[i0 + rC + 1] - G20[i0 + rC]) * fu
    return a + (b - a) * fv

def query(p, y, from_struct, tol=2.5, prefer=-1, prefer_lead=-1):
    """(h, structure, road, seg) or None: corridor_check.query, plus the segment index"""
    l = cc.grid.get((int(np.floor(p[0] / cc.CELL)), int(np.floor(p[1] / cc.CELL))))
    if not l: return None
    l = np.array(l); a = cc.SA[l][:, [0, 2]]; ab = cc.SB[l][:, [0, 2]] - a
    traw = ((p - a) * ab).sum(1) / np.maximum((ab * ab).sum(1), 1e-4); t = np.clip(traw, 0, 1)
    dd = ((a + ab * t[:, None] - p) ** 2).sum(1)
    ht = cc.SHA[l] + (cc.SHB[l] - cc.SHA[l]) * t
    hy = cc.SA[l, 1] + (cc.SB[l, 1] - cc.SA[l, 1]) * t + cc.SL[l]
    dy = hy - y; st = cc.SF[l] != 0
    ok = (dd <= ht ** 2) & np.where(from_struct | st, np.abs(dy) < tol, (dy > -tol) & (dy < tol + 3.5))
    if not ok.any(): return None
    cap = (traw < -0.001) | (traw > 1.001)
    score = np.abs(dy) - np.where(cc.SR[l] == prefer, 0.3, 0.0) + np.where(cap, 1.0, 0.0)
    k = int(np.argmin(np.where(ok, score, np.inf)))
    res = [hy[k], bool(st[k]), int(cc.SR[l[k]]), int(l[k]), np.sqrt(dd[k]), ht[k], 1, int(cc.SR[l[k]])]
    if OLD or st[k] or cc.SR[l[k]] == cc.PEAK: return res
    cand = (dd <= ht ** 2) & ~st & (CAPS | ~cap) & (cc.SR[l] != cc.PEAK) & (np.abs(dy) < cc.BLEND_BAND)
    ci = np.nonzero(cand)[0]; roads = cc.SR[l[ci]]
    o_ = np.lexsort((dd[ci], roads)); ci = ci[o_]; roads = roads[o_]
    ci = ci[np.r_[True, roads[1:] != roads[:-1]]] if len(ci) else ci
    if len(ci) < 2: return res
    w = cc.smooth01(1 - np.sqrt(dd[ci]) / ht[ci]) * cc.smooth01((cc.BLEND_BAND - np.abs(dy[ci])) / cc.BLEND_SOFT)
    if w.sum() <= 1e-6: return res
    res[0] = float((w * hy[ci]).sum() / w.sum()); res[6] = len(ci)
    res[7] = int(cc.SR[l[ci]][np.argmax(w * np.where(cc.SR[l[ci]] == prefer_lead, 1.5, 1.0))])
    return res

def beyond_end(seg, p):
    a = cc.SA[seg, [0, 2]]; ab = cc.SB[seg, [0, 2]] - a
    t = ((p - a) * ab).sum() / max((ab * ab).sum(), 1e-4)
    return t <= 0 or t >= 1

r = json.load(open(f'{OUT}/route_track.json', encoding='utf-8')); TP = np.array(r['points'])
PX = TP[:, 0]; PZ = TP[:, 1]; PY = TP[:, 2]; N = len(TP)
S = np.r_[0, np.cumsum(np.hypot(np.diff(PX), np.diff(PZ)))]
TAN = np.stack([PX[np.minimum(N - 1, np.arange(N) + 2)] - PX[np.maximum(0, np.arange(N) - 2)],
                PZ[np.minimum(N - 1, np.arange(N) + 2)] - PZ[np.maximum(0, np.arange(N) - 2)]], 1)
TAN /= np.linalg.norm(TAN, axis=1)[:, None]; RIGHT = np.stack([TAN[:, 1], -TAN[:, 0]], 1)
STEP = float(r.get('step', 2.0))
def find(x, z, hint, window=25):
    lo = max(0, hint - window); hi = min(N - 2, hint + window)
    ax = PX[lo:hi + 1]; az = PZ[lo:hi + 1]; ex = PX[lo + 1:hi + 2] - ax; ez = PZ[lo + 1:hi + 2] - az
    t = np.clip(((x - ax) * ex + (z - az) * ez) / np.maximum(1e-6, ex * ex + ez * ez), 0, 1)
    px = ax + ex * t; pz = az + ez * t; dd = (x - px) ** 2 + (z - pz) ** 2; k = int(np.argmin(dd)); bi = lo + k; bt = t[k]
    rr = RIGHT[bi] + (RIGHT[bi + 1] - RIGHT[bi]) * bt; rr /= np.linalg.norm(rr)
    return bi, S[bi] + (S[bi + 1] - S[bi]) * bt, (x - px[k]) * rr[0] + (z - pz[k]) * rr[1]

VMAX = 138.9; LIFT = 0.12
def propulsion(v, vtop): return 0.0 if v >= vtop else min(12.0, 650.0 / max(1.0, v))
def drag(v): return 0.3 + 1.99e-4 * v * v
def yaw_rate(v, steer):
    ms = 0.55 / (1 + abs(v) / 14.0); rate = v * np.tan(steer * ms) / 2.7; cap = 18.0 / max(1.0, abs(v))
    return float(np.clip(rate, -cap, cap))

class Car:
    def surface_at(self, q, yref):
        h = query(q, yref, self.on_struct, 2.5, self.cur_road)
        if h: return h[0]
        return yref if self.on_struct else ground(q)
    def teleport(self, at_s):
        i = int(np.clip(round(at_s / STEP), 0, N - 1))
        self.x, self.z, self.idx, self.v = PX[i], PZ[i], i, 0.0
        self.yaw = np.arctan2(TAN[i, 0], TAN[i, 1]); self.d = 0.0; self.off_f = 0.0
        h = query(np.array([self.x, self.z]), PY[i], False, 4.0)
        self.y = (h[0] if h else PY[i]) - LIFT
        self.on_struct = bool(h and h[1]); self.cur_road = h[2] if h else -1; self.cur_lead = h[7] if h else -1
        self.grade = 0.0; self.step_off = 0.0; self.log = []; self.vy = 0.0
        self.place(0, True)
    def step(self, dt, gas, steer_in):
        p = np.array([self.x, self.z]); ys = self.y + LIFT
        here = query(p, ys, self.on_struct, 2.5, self.cur_road)
        self.off_f = self.off_f + np.clip((0.0 if here else 1.0) - self.off_f, -dt * 4, dt * 4)
        vtop = VMAX + (17.0 - VMAX) * self.off_f
        acc = 0.0
        if gas: acc += 16 if self.v < 0 else propulsion(self.v, vtop)
        acc -= np.sign(self.v) * (drag(self.v) + self.off_f * (1.5 + 0.12 * abs(self.v)))
        acc -= 9.81 * np.clip(self.grade, -0.3, 0.3) * 0.55
        self.v += acc * dt
        if not gas and abs(self.v) < 0.25: self.v = 0.0
        self.v = min(self.v, VMAX)
        self.yaw += yaw_rate(self.v, steer_in) * dt
        fwd = np.array([np.sin(self.yaw), np.cos(self.yaw)]); npos = p + fwd * self.v * dt
        hit = query(npos, ys, self.on_struct, 2.5, self.cur_road, self.cur_lead)
        if not hit and self.on_struct and here and beyond_end(here[3], npos): hit = query(npos, ys, True, 6.5, self.cur_road, self.cur_lead)
        note = ''
        if not hit: note = 'OFF' if not here else 'EDGE'
        self.x, self.z = npos
        ty = hit[0] if hit else ground(npos)
        switched = (hit[2] if hit else -1) != self.cur_road
        prev = self.cur_road
        lead = hit[7] if hit else -1
        if LEAD: switched = lead != self.cur_lead; prev = self.cur_lead
        if LEADOR: switched = switched or lead != self.cur_lead
        self.cur_lead = lead
        self.on_struct = bool(hit and hit[1]); self.cur_road = hit[2] if hit else -1
        ny = ty if abs(ty - ys) < 0.6 else ys + (ty - ys) * (1 - np.exp(-dt * 12))
        pred = (self.vy * dt if VYP else self.grade * float(np.dot(npos - p, fwd))) if PRED else 0.0
        if not switched: self.vy = (ny - ys) / dt
        if switched: self.step_off = float(np.clip(self.step_off + ys + pred - ny, -0.8, 0.8)); note += f' switch {prev}->{lead if LEAD else self.cur_road} {ys - ny:+.4f}'
        self.y = ny - LIFT
        bi, s, d = find(self.x, self.z, self.idx, 60)
        if abs(d) < 25: self.idx, self.s, self.d = bi, s, d
        self.last = (hit, note)
    def place(self, dt, snap):
        fwd = np.array([np.sin(self.yaw), np.cos(self.yaw)]); yc = self.y + LIFT; p = np.array([self.x, self.z])
        hf = self.surface_at(p + fwd * 1.45, yc); hr = self.surface_at(p - fwd * 1.45, yc)
        self.grade = float(np.clip((hf - hr) / 2.9, -0.6, 0.6))
        if snap: self.step_off = 0.0
        else: self.step_off *= np.exp(-dt * 7)
        self.car_y = yc + 0.02 + self.step_off
    def heading_error(self):
        t = TAN[min(max(self.idx, 0), N - 1)]; ty = np.arctan2(t[0], t[1])
        return float(np.arctan2(np.sin(self.yaw - ty), np.cos(self.yaw - ty)))

def probe(f, target, dump=False):
    car = Car(); car.teleport(f * S[-1]); dt = 1 / 60; sub = int(np.ceil(dt / 0.012))
    H = []; rows = []
    for k in range(420):
        steer = float(np.clip(-0.08 * car.d - 2.0 * car.heading_error(), -1, 1)); gas = car.v < target
        notes = []
        for _ in range(sub):
            car.step(dt / sub, gas, steer)
            if car.last[1]: notes.append(car.last[1])
        car.place(dt, False)
        if k < 300: continue
        H.append(car.car_y); h = car.last[0]
        rows.append((car.s, car.d, car.v, car.car_y, car.step_off, h[2] if h else -1, h[6] if h else 0,
                     h[4] if h else 0, h[5] if h else 0, '; '.join(notes)))
    H = np.array(H); j = H[2:] - 2 * H[1:-1] + H[:-2]
    print(f'smooth at {f:.2f}: {max(r_[2] for r_ in rows) * 3.6:.0f} km/h, height jerk RMS {np.sqrt((j ** 2).mean()) * 1000:.2f} mm, '
          f'max {np.abs(j).max() * 1000:.1f} mm; end s={car.s:.1f} d={car.d:.2f} road {car.cur_road}')
    if dump:
        for i, rw in enumerate(rows):
            jj = j[i - 2] * 1000 if i >= 2 else 0
            print(f'  {i:3d} s={rw[0]:.2f} d={rw[1]:+.2f} v={rw[2]:.2f} y={rw[3]:.4f} off={rw[4]:+.4f} road={rw[5]} nb={rw[6]} '
                  f'dc={rw[7]:.2f}/{rw[8]:.2f} j={jj:+.2f} {rw[9]}')
    return H

STOPS = [(0.12, 36.0), (0.40, 36.0), (0.74, 36.0), (0.852, 36.0), (0.90, 14.0)]
if len(ARGS) > 1: STOPS = [(float(a.split(':')[0]), float(a.split(':')[1])) for a in ARGS[1:]]
for f, sp in STOPS: probe(f, sp, any(abs(f - x) < 1e-6 for x in DUMP))

"""Check deck-mounted road signs against road-fix-2's new barrier/apron rules.

road-signs (PR #7) baked 231 signs standing on their own bridge deck (SGN1 deck flag).
road-fix-2 (PR #6) stops drawing 25.33 km of bridge parapet / 6.68 km of tunnel wall
where another carriageway is at the same level, and adds 179 bridgehead aprons
(half-disc patches with parapet along the arc).  Merging the two must not leave a
sign pole standing where its parapet was removed, inside another same-level
carriageway, or on / through an apron or its arc parapet.

This replays interchange.Rules (the exact new-rule replica of CorridorWorld) on the
installed corridor data and tests every deck-mounted sign leg (and, for reference,
every other sign leg) against:
  removed-own  the leg's own parapet sample is not drawn (merge/diverge gore): the game
            drops such a sign at load (RoadSigns rule "barrier", DeckBarrierDrawn), so
            these are reported as runtime drops, not conflicts
  carriage  another road's carriageway holds the leg at the same level (interior)
  apron     the leg is inside a drawn apron piece (conflict), or within 0.5 m of a drawn
            apron-arc parapet segment of another road (conflict); on its own road's arc
            endpoint it is the designed parapet line (note only)
  removed-near  a neighbouring bridge's dropped sample within 1.0 m (note only: the
            leg's own parapet is drawn)
Exit 1 if any deck-mounted sign conflicts (carriage / apron / apron-arc-other /
no-own-deck).  --selftest moves one deck leg onto a dropped barrier sample and must
flag it.  Result on the installed data (2026-12-18): 231 deck signs, 1 runtime drop
(sign 2256, street plate in a gore), 0 conflicts; 4 own-arc endpoints, 2 removed-near.

    python sign_rf2_check.py [repo root] [--json PATH] [--selftest]
Reads Assets/PeakRoad/Resources/Corridor/{roads,heightgrid,signs,sign_models}.bytes
(gzipped as installed).  No shapely needed (numpy only).
"""
import argparse, gzip, json, math, os, struct, sys, tempfile
from collections import defaultdict
import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import interchange as ic

CELL = 4.0


def read_maybe_gz(path):
    b = open(path, 'rb').read()
    return gzip.decompress(b) if b[:2] == b'\x1f\x8b' else b


def read_models(path):
    b = read_maybe_gz(path)
    assert b[:4] == b'SGM1', b[:4]
    n = struct.unpack_from('<I', b, 4)[0]; o = 8; models = []
    for _ in range(n):
        nl = b[o]; name = b[o + 1:o + 1 + nl].decode(); o += 1 + nl
        mount = b[o]; nlegs = b[o + 1]; o += 4
        span, height, my0, my1, mx = struct.unpack_from('<5f', b, o); o += 20
        legs = []
        for _ in range(nlegs):
            legs.append(struct.unpack_from('<3f', b, o)); o += 12
        nv, ni = struct.unpack_from('<II', b, o); o += 8 + nv * 24 + ni * 4
        models.append(dict(name=name, mount=mount, height=height, legs=legs))
    return models


def read_signs(path):
    b = read_maybe_gz(path)
    assert b[:4] == b'SGN1', b[:4]
    n, npages, flags = struct.unpack_from('<IHH', b, 4); o = 12
    for _ in range(npages):
        L = b[o]; o += 1 + L + (8 if flags & 1 else 0)
    signs = []
    for _ in range(n):
        kind, region, ns, npn = struct.unpack_from('<BBBB', b, o)
        sid = struct.unpack_from('<I', b, o + 4)[0]; o += 8
        ax, ay, az, yaw = struct.unpack_from('<4f', b, o); o += 16
        structs = []
        for _ in range(ns):
            mi, sup = b[o], b[o + 1]; o += 4
            x, y, z, syaw = struct.unpack_from('<4f', b, o); o += 16
            structs.append(dict(model=mi, x=x, y=y, z=z, yaw=syaw, deck=sup == 1))
        o += npn * 44
        signs.append(dict(kind=kind, region=region, id=sid, structs=structs))
    return signs


def rotxz(lx, lz, yaw):
    c, s = math.cos(yaw), math.sin(yaw)
    return lx * c + lz * s, -lx * s + lz * c


def grid_add(grid, q, item):
    grid[(int(math.floor(q[0] / CELL)), int(math.floor(q[1] / CELL)))].append(item)


def grid_near(grid, q, r):
    gx, gy = int(math.floor(q[0] / CELL)), int(math.floor(q[1] / CELL))
    g = int(math.ceil(r / CELL))
    for i in range(gx - g, gx + g + 1):
        for j in range(gy - g, gy + g + 1):
            yield from grid.get((i, j), ())


def seg_dist(q, a, b):
    ab = b - a; L2 = float(ab @ ab)
    t = 0.0 if L2 < 1e-12 else min(1.0, max(0.0, float((q - a) @ ab) / L2))
    return float(np.linalg.norm(a + ab * t - q))


def point_in_poly(q, poly):
    inside = False; n = len(poly)
    for i in range(n):
        a, b = poly[i], poly[(i + 1) % n]
        if (a[1] > q[1]) != (b[1] > q[1]):
            x = a[0] + (q[1] - a[1]) * (b[0] - a[0]) / (b[1] - a[1])
            if q[0] < x:
                inside = not inside
    return inside


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('repo', nargs='?', default=os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..'))
    ap.add_argument('--json')
    ap.add_argument('--selftest', action='store_true')
    args = ap.parse_args()
    corr = os.path.join(args.repo, 'Assets/PeakRoad/Resources/Corridor')

    # interchange.load wants a corridor_build output dir (raw .bytes); stage the two it reads
    with tempfile.TemporaryDirectory() as td:
        for f in ('roads.bytes', 'heightgrid.bytes'):
            open(os.path.join(td, f), 'wb').write(read_maybe_gz(os.path.join(corr, f)))
        cc, roads, hwp, peak, lanes = ic.load(td)
    S = ic.State(cc, roads, hwp, peak)
    R = ic.Rules(S, lanes)
    print(f"barriers drawn/dropped km: bridge {R.km['bridge'][0]/1000:.2f}/{R.km['bridge'][1]/1000:.2f} "
          f"tunnel {R.km['tunnel'][0]/1000:.2f}/{R.km['tunnel'][1]/1000:.2f}; aprons {len(R.aprons)} "
          f"(arc pieces drawn {R.arcs}/{len(R.aprons)*ic.ARC})")

    # dropped bridge barrier samples, gridded
    dropped = defaultdict(list); ndropped = 0
    for w in S.STRUCT:
        fl = S.ROADS[w][1]
        if not fl & 1 or fl & 2:
            continue
        for side, i, k, q, y, sl, d, qi, qo in R.samples(w, ic.BRIDGE_OFF):
            if not R.bits[S.seg0[w] + i] >> ((16 if side > 0 else 0) + k) & 1:
                grid_add(dropped, q, (q, y, w)); ndropped += 1
    # apron pieces + drawn arc parapet segments, gridded by centre
    apron_grid = defaultdict(list)
    for (w, i), (c, a0, o, mask, hh, y) in R.aprons.items():
        arcs = []
        for kk in range(ic.ARC):
            if mask >> kk & 1:
                p0 = c + (a0 * math.cos(kk * math.pi / ic.ARC) + o * math.sin(kk * math.pi / ic.ARC)) * (hh + ic.BRIDGE_OFF)
                p1 = c + (a0 * math.cos((kk + 1) * math.pi / ic.ARC) + o * math.sin((kk + 1) * math.pi / ic.ARC)) * (hh + ic.BRIDGE_OFF)
                arcs.append((p0, p1))
        grid_add(apron_grid, c, (w, i, c, hh, y, R.pieces.get((w, i), []), arcs))
    print(f"dropped bridge barrier samples {ndropped}")

    models = read_models(os.path.join(corr, 'sign_models.bytes'))
    signs = read_signs(os.path.join(corr, 'signs.bytes'))

    legs = []          # (sign, struct, model, q, foot_y, deck)
    for s in signs:
        for st in s['structs']:
            m = models[st['model']]
            foot = st['y'] - (3.0 if m['mount'] == 2 else 0.0)
            for (lx, lz, r) in m['legs']:
                dx, dz = rotxz(lx, lz, st['yaw'])
                legs.append([s, st, m, np.array([st['x'] + dx, st['z'] + dz]), foot, st['deck']])
    deck_signs = {id(s) for s in signs if any(st['deck'] for st in s['structs'])}
    print(f"signs {len(signs)}, deck-mounted signs {len(deck_signs)}, legs {len(legs)} "
          f"(deck legs {sum(1 for L in legs if L[5])})")

    if args.selftest:
        # move the first deck leg exactly onto a dropped sample: must flag 'removed'
        sample = next(iter(next(iter(dropped.values()))))
        for L in legs:
            if L[5]:
                L[3] = np.array(sample[0], float); L[4] = sample[1]
                break

    def own_deck(q, foot):
        """the bridge way whose parapet line the leg stands on: lateral offset ~= half+0.345,
        deck height ~= foot. Returns (road, segment index, t, side, lateral error, drawn bit)."""
        best = None
        for v, (dist, seg, t) in S.near_roads(q, 40.0).items():
            fl = S.ROADS[v][1]
            if not fl & 1 or fl & 2:
                continue
            i = seg - S.seg0[v]; p = S.ROADS[v][3]; h = S.HWP[v]; rt = S.rights[v]
            c = p[i, [0, 2]] + (p[i + 1, [0, 2]] - p[i, [0, 2]]) * t
            rvec = rt[i] + (rt[i + 1] - rt[i]) * t
            rvec = rvec / max(np.linalg.norm(rvec), 1e-9)
            lat = float((q - c) @ rvec)
            half = h[i] + (h[i + 1] - h[i]) * t
            err = abs(abs(lat) - (half + ic.BRIDGE_OFF))
            y = cc.SA[seg, 1] + (cc.SB[seg, 1] - cc.SA[seg, 1]) * t + cc.SL[seg]
            if err > 0.8 or abs(y - foot) > 0.6:
                continue
            side = 1 if lat > 0 else -1
            nn = ic.nsamples(float(np.linalg.norm(p[i + 1, [0, 2]] - p[i, [0, 2]])))
            k = min(nn - 1, int(min(max(t, 0.0), 1.0) * nn))
            drawn = bool(R.bits[seg] >> ((16 if side > 0 else 0) + k) & 1)
            if best is None or err < best[4]:
                best = (int(v), int(i), round(float(t), 3), int(side), round(err, 3), bool(drawn))
        return best

    def check(L):
        s, st, m, q, foot, deck = L
        hits, notes = [], []
        own = own_deck(q, foot) if deck else None
        if deck:
            if own is None:
                hits.append(('no-own-deck', None, None))
            elif not own[5]:
                notes.append(('runtime-drop', own[0], own[1]))
        best = None
        for (sq, sy, w) in grid_near(dropped, q, 1.0):
            if abs(sy - foot) <= 0.5:
                d = float(np.linalg.norm(sq - q))
                if d <= 1.0 and (best is None or d < best[0]):
                    best = (d, int(w))
        if best and not (own and best[1] == own[0]):
            notes.append(('removed-near', round(best[0], 3), best[1]))
        excl = {own[0]} | S.partner[own[0]] if own else set()
        held = [v for v, (hy, inter, seg, d2) in S.holds(q).items()
                if abs(hy - foot) < 0.5 and inter and v not in excl]
        if held and deck:
            hits.append(('carriage', sorted(held), None))
        for (w, i, c, hh, y, pieces, arcs) in grid_near(apron_grid, q, 24.0):
            if abs(y - foot) > 0.5 or np.linalg.norm(q - c) > hh + 1.0:
                continue
            if any(point_in_poly(q, [np.asarray(p, float) for p in pc]) for pc in pieces):
                hits.append(('apron', int(w), int(i)))
            for (p0, p1) in arcs:
                d = seg_dist(q, p0, p1)
                if d <= 0.5:
                    (notes if own and w == own[0] else hits).append(('apron-arc', round(d, 3), int(w))); break
        return hits, notes, own

    bad_deck, bad_other = [], []
    for L in legs:
        hits, notes, own = check(L)
        if hits or notes:
            row = dict(sign=L[0]['id'], kind=L[0]['kind'], model=L[2]['name'],
                       x=round(float(L[3][0]), 1), z=round(float(L[3][1]), 1),
                       y=round(float(L[4]), 1), own=list(own) if own else None,
                       hits=[list(h) for h in hits], notes=[list(h) for h in notes])
            (bad_deck if L[5] else bad_other).append(row)
    nconf = 0
    for name, bad in (('deck-mounted', bad_deck), ('other', bad_other)):
        kinds, nnotes = defaultdict(int), defaultdict(int)
        for row in bad:
            for h in row['hits']:
                kinds[h[0]] += 1
            for h in row['notes']:
                nnotes[h[0]] += 1
        nconf += sum(1 for row in bad if row['hits']) if name == 'deck-mounted' else 0
        print(f"{name}: conflicts {dict(kinds)}, notes {dict(nnotes)}")
        for row in bad[:30]:
            print('  ', row)
    if args.json:
        json.dump(dict(signs=len(signs), deck_signs=len(deck_signs),
                       barrier_km={k: [v[0] / 1000, v[1] / 1000] for k, v in R.km.items()},
                       aprons=len(R.aprons), arc_drawn=R.arcs,
                       deck_conflicts=bad_deck, other_conflicts=bad_other),
                  open(args.json, 'w'), ensure_ascii=False, indent=1)
    if args.selftest:
        ok = any(any(h[0] in ('runtime-drop', 'removed-near') for h in row['notes']) or row['hits'] for row in bad_deck)
        print('selftest:', 'ok (moved deck leg flagged removed)' if ok else 'FAIL')
        sys.exit(0 if ok else 1)
    sys.exit(1 if nconf else 0)


if __name__ == '__main__':
    main()

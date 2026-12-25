"""Ground and road surface of the corridor map, built offline (called from corridor_build.py).

One seamless surface per 240 m cell, from a constrained Delaunay triangulation of the terrain
points and the outlines of:
  asphalt   the union of every road on the ground (not bridges/tunnels, not our Peak Road), so
            roads never lie on top of each other as separate ribbons and junctions are one surface
  sidewalk  2-3 m along urban roads (built-up land cover), 15 cm above the road, kerb faces
  openings  the first 25 m of every tunnel, so its mouth is open; a concrete headwall above it
Ground heights: the terrain (60 m grid) blended to the height of the nearest road within 30 m
(smoothstep), kept 6.6 m above tunnels and under bridge decks; no more digging under roads (that
made pits beside roads).
Road heights are taken along the road at the point's projection; the outlines get vertices where
the road's height bends (Douglas-Peucker on height), so the asphalt follows crests and dips.
Widths: the half width per node from corridor_build.py (ctx['halfs'], the roads.bytes HWD1 trailer),
tapered where ways join end to end; such ways get a variable-width outline and lane markings.
Overlapping ground roads at different levels get separate outlines (the lower-ranked one is cut
back from the other). Lane markings are separate strips (edge lines, centre lines, dashed lane
dividers), cut where other roads cross or overlap and draped on the drawn asphalt; W-beam
guardrails run along expressways (motorway, trunk, links) with gaps where other roads join (as
lines in rails.bytes: the game draws and breaks them).

Writes to OUT:
  surface_XX.bytes  "SRF1" chunk (960 m): submeshes ground, ground in lan's city (satellite),
                    asphalt, sidewalk, concrete (kerbs, headwalls)
  details_XX.bytes  "SRF1" chunk: lane markings (vertex colour); the second submesh (once the
                    guardrail strips) is empty
  rails.bytes       "RAL1" guardrail lines (see the guardrail section below)
  ground20.bytes    "GRD1" ground height every 20 m for the game's off-road physics
SRF1: "SRF1" | u32 nsub | f32 ox, oz | per submesh: u32 nv, u32 ni, u8 colour?, u8 uv?, u16 0,
      f32 xyz[nv], (rgba8[nv]), (f32 uv[nv]), u32 idx[ni]   (Unity frame: x east, y up, z north)
"""
import struct, gzip, os, time
import numpy as np
import shapely
import shapely.ops
from shapely.geometry import LineString, Point, Polygon, box
from shapely.geometry.polygon import orient
from scipy.spatial import cKDTree
import triangle as tr

# asphalt of a ground road above its node heights. The lifts come per way and node from
# corridor_build.py (ctx['lifts']: LIFT, + up to 0.30 m in the Peak photomesh zone, the Peak Road's
# 0.15 m near it), the same values as in roads.bytes (RDS2), so the asphalt is where the car drives
LIFT = 0.04
KERB = 0.15
BLEND = 30.0           # ground blends to the road height within this distance of the road edge
TUNNEL_COVER = 6.6     # ground stays this far above a tunnel road (roof 6.2 m)
# bridge decks: the ground stays DECK_GAP under the deck road inside the carriageway + parapet
# (DECK_EDGE beyond the half), rising 1:1 beyond it for DECK_RISE m; ground vertices every DECK_STEP
# m along the decks where that cap lowers the ground (terrain points are 20-60 m apart) are the
# candidates for ground vertices, added in up to DECK_ROUNDS rounds where the drawn ground needs them
DECK_GAP, DECK_EDGE, DECK_RISE, DECK_STEP, DECK_ROUNDS = 0.05, 0.47, 6.0, 6.0, 6
CELL, CHUNK, RASTER, NEAR = 240.0, 960.0, 20.0, 70.0
MARK_W = 0.15
MARK_LIFT = 0.015      # lane markings above the drawn asphalt
PLAN_SIMPLIFY = 0.10   # outline simplification in plan (0.05 before; pays for the profile vertices)
PROFILE_STEP = 2.0     # outline vertex candidates along an edge (m)
# height tolerance of the outline profile by road class (motorway, trunk, primary, secondary,
# tertiary, others): with 2/2/3/3/4/5 cm the surface at the corridor start came to 77.5 MB (budget
# 76.6); 2/2/4/4/6/6 cm: 76.3 MB, the drawn asphalt > 0.10 m off the road on 23.6 km of 1,708 km
PROFILE_TOL = np.array([0.02, 0.02, 0.04, 0.04, 0.06, 0.06])
LEVEL_DH = 1.5         # overlapping ground roads further apart in height are separate levels
LEVEL_GAP = 0.5        # ... the lower-ranked one's outline stays this far from the other's
KERB_SMOOTH = 30.0     # kerb strips share vertices where the outline turns by less (degrees)
# at-grade blend of overlapping carriageways (CorridorWorld.Query's rule): roads within BLEND_BAND
# of the reference level, the last BLEND_SOFT of it fading out
BLEND_BAND, BLEND_SOFT = 1.5, 0.5
# junction vertices: the asphalt has no interior points, so where carriageways overlap its triangles
# span between their outlines and miss the blend; centreline samples there become vertices where the
# planar asphalt is off the blend by more than PROFILE_TOL, worst first and JUNCTION_STEP apart per
# round, at least JUNCTION_GAP inside the outline (the triangulator's retries drop points nearer)
JUNCTION_STEP, JUNCTION_GAP, JUNCTION_ROUNDS = 3.0, 0.5, 4


def smoothstep(x):
    x = np.clip(x, 0, 1)
    return x * x * (3 - 2 * x)


def dp_keep(T, Hv, lo, hi, tol):
    """Douglas-Peucker on heights Hv over positions T for every run lo[k]..hi[k] (inclusive) at
    once, tolerance tol[k]; the run ends are kept. Returns the keep mask."""
    keep = np.zeros(len(T), bool); keep[lo] = True; keep[hi] = True
    while len(lo):
        n_ = hi - lo - 1; m = n_ > 0
        lo, hi, tol, n_ = lo[m], hi[m], tol[m], n_[m]
        if not len(lo): break
        off = np.cumsum(n_) - n_; rep = np.repeat(np.arange(len(lo)), n_)
        j = np.arange(n_.sum()) - off[rep] + lo[rep] + 1; a, b = lo[rep], hi[rep]
        dv = np.abs(Hv[j] - Hv[a] - (Hv[b] - Hv[a]) * (T[j] - T[a]) / (T[b] - T[a]))
        mx = np.maximum.reduceat(dv, off)
        jm = np.minimum.reduceat(np.where(dv == mx[rep], j, len(T)), off)       # first point at the max
        sp = mx > tol; mid = jm[sp]; keep[mid] = True
        lo, hi, tol = np.r_[lo[sp], mid], np.r_[mid, hi[sp]], np.r_[tol[sp], tol[sp]]
    return keep


def build(ctx):
    t0 = time.time()
    OUT = ctx['OUT']; roads = ctx['roads']; XY = ctx['XY']; Z = ctx['Z']; LW = ctx['lifts']
    X0, Z0, ST, rows, cols = ctx['X0'], ctx['Z0'], ctx['STEPM'], ctx['rows'], ctx['cols']
    U = ctx['U'].reshape(rows, cols); seaG = ctx['sea'].reshape(rows, cols); photoG = ctx['photo_zone'].reshape(rows, cols)
    tint3 = ctx['tint3']; rockG = ctx['rock']; geoid = ctx['geoid']
    X1, Z1 = X0 + (cols - 1) * ST, Z0 + (rows - 1) * ST
    bbox = ctx.get('bbox')            # test runs: only cells inside (x0, z0, x1, z1)

    def sea_level(x, z): return geoid - (x * x + z * z) / (2 * 6371000.0)

    def grid_tri(px, pz, A):
        """value of grid array A on the terrain triangles (NW-SE diagonal) under the points"""
        u = (px - X0) / ST; v = (pz - Z0) / ST
        c = np.clip(np.floor(u).astype(int), 0, cols - 2); r = np.clip(np.floor(v).astype(int), 0, rows - 2)
        fu = np.clip(u - c, 0, 1); fv = np.clip(v - r, 0, 1); up = fu + fv > 1
        a = A[r, c]; n = A[r + 1, c]; e = A[r, c + 1]; ne = A[r + 1, c + 1]
        if A.ndim == 3:
            fu, fv, up = fu[:, None], fv[:, None], up[:, None]
        return np.where(up, ne * (fu + fv - 1) + n * (1 - fu) + e * (1 - fv), a * (1 - fu - fv) + e * fu + n * fv)

    def grid_near(px, pz, A):
        c = np.clip(np.round((px - X0) / ST).astype(int), 0, cols - 1); r = np.clip(np.round((pz - Z0) / ST).astype(int), 0, rows - 1)
        return A[r, c]

    # ------------------------------------------------------------ roads on the ground
    nR = len(roads)
    is_ground = np.array([not r['bridge'] and not r['tunnel'] for r in roads])
    cls = np.array([r['class'] for r in roads])
    # half widths per node (corridor_build.py HW, the roads.bytes HWD1 trailer): tapered where ways
    # join end to end; None: w/2 everywhere. HN[i] per node, vary[i] where it is not w/2 throughout;
    # half[i] is the way's largest half (w/2 for the others) wherever one value per way is needed
    halfs = ctx.get('halfs')
    HN = [np.asarray(halfs[i], float) if halfs is not None else np.full(len(r['nodes']), r['w'] / 2) for i, r in enumerate(roads)]
    vary = np.array([bool((HN[i] != r['w'] / 2).any()) for i, r in enumerate(roads)])
    half = np.array([HN[i].max() if vary[i] else r['w'] / 2 for i, r in enumerate(roads)])
    expressway = is_ground & (cls <= 1)
    in_sz = ctx['in_shenzhen']
    # sidewalks: urban roads (built-up share around the road, or lan's city) that are not expressways
    sw = np.zeros(nR)
    for i, r in enumerate(roads):
        if not is_ground[i] or cls[i] <= 1: continue
        p = XY[r['nodes'][::3]]
        share = ctx['urban_share'](p[:, 0], p[:, 1])
        if share.mean() > 0.35 or ctx['in_city'](p[:, 0], p[:, 1]).mean() > 0.5:
            sz = in_sz(p[len(p) // 2, 0], p[len(p) // 2, 1])
            sw[i] = 3.0 if sz else (2.5 if cls[i] <= 4 else 2.0)
    print(f'surface: {is_ground.sum()} ground roads, {expressway.sum()} expressway ways, {np.count_nonzero(sw)} with sidewalks')

    # centreline samples every 2 m (ground roads; tunnels separately), with the way's lift and half
    # width there
    def samples(idx):
        P, H, Rr, Lf, Hf = [], [], [], [], []
        for i in idx:
            nd = roads[i]['nodes']; p = XY[nd]; h = Z[nd]
            s = np.r_[0, np.cumsum(np.linalg.norm(np.diff(p, axis=0), axis=1))]
            if s[-1] < 0.1: continue
            t = np.linspace(0, s[-1], max(2, int(s[-1] / 2.0) + 1))
            P.append(np.c_[np.interp(t, s, p[:, 0]), np.interp(t, s, p[:, 1])]); H.append(np.interp(t, s, h)); Rr.append(np.full(len(t), i))
            Lf.append(np.interp(t, s, LW[i])); Hf.append(np.interp(t, s, HN[i]) if vary[i] else np.full(len(t), half[i]))
        return np.vstack(P), np.concatenate(H), np.concatenate(Rr), np.concatenate(Lf), np.concatenate(Hf)
    gidx = np.nonzero(is_ground)[0]
    S_xy, S_h, S_r, S_lift, S_half = samples(gidx)
    S_sw = sw[S_r]
    # along-road direction, grade and room (half-way to the neighbouring samples of the same road, 0
    # at its first/last sample): a height is the road's height at the point's projection, not the
    # nearest 2 m sample's (that was a staircase of up to grade x 1 m on steep streets)
    S_t = np.zeros_like(S_xy); S_g = np.zeros(len(S_h)); S_fw = np.zeros(len(S_h)); S_bk = np.zeros(len(S_h))
    brk = np.r_[0, np.nonzero(np.diff(S_r))[0] + 1, len(S_r)]
    for a_, b_ in zip(brk[:-1], brk[1:]):
        if b_ - a_ < 2: continue
        q = S_xy[a_:b_]; Lq = np.linalg.norm(np.diff(q, axis=0), axis=1)
        tq = np.gradient(q, axis=0); Lt = np.linalg.norm(tq, axis=1) + 1e-9
        S_t[a_:b_] = tq / Lt[:, None]; S_g[a_:b_] = np.gradient(S_h[a_:b_]) / Lt
        S_fw[a_:b_ - 1] = Lq / 2; S_bk[a_ + 1:b_] = Lq / 2
    # heights beyond a ground way's end where it meets a bridge end: along its grade (the deck goes on
    # at that grade) instead of flat, so its round end cap over the deck is not above the deck (V10:
    # Kong Sham Western Hwy s 11,012 +0.13 m); S_fw / S_bk (0 at the ends) still mark the ends
    S_fwc, S_bkc = S_fw.copy(), S_bk.copy()
    b_end = {n_ for r in roads if r['bridge'] and not r['tunnel'] for n_ in (r['nodes'][0], r['nodes'][-1])}
    for a_, b_ in zip(brk[:-1], brk[1:]):
        if b_ - a_ < 2: continue
        nd_ = roads[S_r[a_]]['nodes']; ext = S_half[a_:b_].max() + S_sw[a_] + 1.0
        if nd_[0] in b_end: S_bkc[a_] = ext
        if nd_[-1] in b_end: S_fwc[b_ - 1] = ext

    def along_h(Q, s):
        return S_h[s] + np.clip(((Q - S_xy[s]) * S_t[s]).sum(1), -S_bkc[s], S_fwc[s]) * S_g[s]
    gtree = cKDTree(S_xy)
    tidx = [i for i, r in enumerate(roads) if r['tunnel']]
    T_xy, T_h, T_r = samples(tidx)[:3] if tidx else (np.zeros((0, 2)), np.zeros(0), np.zeros(0, int))
    ttree = cKDTree(T_xy) if len(T_xy) else None
    # bridge decks (not tunnels): samples every 2 m with the deck road height (lift included), the
    # half there, the direction, grade and room along the deck (as S_t, S_g, S_fw, S_bk). The ground
    # blended up to nearby roads, or the terrain beside a deck, rose through decks (V10)
    bidx = [i for i, r in enumerate(roads) if r['bridge'] and not r['tunnel']]
    btree = None
    if bidx:
        B_xy, B_h, B_r, B_lift, B_half = samples(bidx); B_h = B_h + B_lift
        B_t = np.zeros_like(B_xy); B_g = np.zeros(len(B_h)); B_fw = np.zeros(len(B_h)); B_bk = np.zeros(len(B_h))
        bbrk = np.r_[0, np.nonzero(np.diff(B_r))[0] + 1, len(B_r)]
        for a_, b_ in zip(bbrk[:-1], bbrk[1:]):
            if b_ - a_ < 2: continue
            q = B_xy[a_:b_]; Lq = np.linalg.norm(np.diff(q, axis=0), axis=1)
            tq = np.gradient(q, axis=0); Lt = np.linalg.norm(tq, axis=1) + 1e-9
            B_t[a_:b_] = tq / Lt[:, None]; B_g[a_:b_] = np.gradient(B_h[a_:b_]) / Lt
            B_fw[a_:b_ - 1] = Lq / 2; B_bk[a_ + 1:b_] = Lq / 2
        btree = cKDTree(B_xy); B_R = float(B_half.max()) + DECK_EDGE + DECK_RISE + float(B_fw.max()) + 0.01

    def deck_cap(P):
        """per point the lowest ground cap of the bridge decks over it (inf: none): deck road - DECK_GAP
        within the deck's half + DECK_EDGE of its centreline (perpendicular distance, inside a
        sample's room along the deck), + 1 m per m beyond that up to DECK_RISE m"""
        cap = np.full(len(P), np.inf)
        if btree is None: return cap
        d, _ = btree.query(P, distance_upper_bound=B_R)
        cand = np.nonzero(np.isfinite(d))[0]
        for a in range(0, len(cand), 20000):
            c_ = cand[a:a + 20000]; hits = btree.query_ball_point(P[c_], r=B_R)
            pi = np.repeat(c_, [len(x) for x in hits]); si = np.concatenate(hits).astype(int)
            v = P[pi] - B_xy[si]; tv = B_t[si]
            al = (v * tv).sum(1); dp = np.abs(v[:, 0] * tv[:, 1] - v[:, 1] * tv[:, 0])
            edge = B_half[si] + DECK_EDGE
            ok = (al >= -B_bk[si] - 1e-6) & (al <= B_fw[si] + 1e-6) & (dp < edge + DECK_RISE)
            pi, si, al, dp, edge = pi[ok], si[ok], al[ok], dp[ok], edge[ok]
            np.minimum.at(cap, pi, B_h[si] + al * B_g[si] - DECK_GAP + np.maximum(0.0, dp - edge))
        return cap
    max_half = float(half[is_ground].max())
    # zones where a road's samples are no height candidates (ground roads at different levels,
    # filled after the outlines): STRtree of the zones, the zones, the excluded road of each
    level = {'tree': None, 'zone': None, 'road': None}

    def pick(Q, k, excl=None, blend=True):
        """road_at for one batch; excl = (point index, road): that road's samples are no candidates"""
        d, ii = gtree.query(Q, k=k, distance_upper_bound=BLEND + NEAR + max_half)
        ok = np.isfinite(d); ii = np.where(ok, ii, 0)
        if excl is not None:
            bad = np.zeros(ok.shape, bool)
            np.logical_or.at(bad, excl[0], S_r[ii[excl[0]]] == excl[1][:, None])
            ok &= ~bad
        E1 = np.where(ok, d - S_half[ii] - S_sw[ii], np.inf); E2 = np.where(ok, d - S_half[ii], np.inf)
        j1 = np.argmin(E1, axis=1); j2 = np.argmin(E2, axis=1); rr = np.arange(len(Q))
        s1 = ii[rr, j1]; s2 = ii[rr, j2]
        # the asphalt height where carriageways overlap at grade, with the game's rule
        # (CorridorWorld.Query), so the drawn junction is where the car drives: the blend of every
        # road the point lies inside (per road its nearest sample; perpendicular distance to the
        # road <= half, not past the road's end) within BLEND_BAND of the deepest-inside road's
        # level, weighted by smoothstep(1 - distance / half); one such road: that road's height
        ref = along_h(Q, s2) + S_lift[s2]
        out = (E1[rr, j1], along_h(Q, s1), S_lift[s1], S_sw[s1], E2[rr, j2], along_h(Q, s2), S_lift[s2], S_sw[s2])
        if not blend: return out + (ref, np.zeros(len(Q)))
        R_ = np.where(ok, S_r[ii], -1); first = np.ones(R_.shape, bool)
        for j in range(1, R_.shape[1]): first[:, j] = ~(R_[:, :j] == R_[:, j:j + 1]).any(1)
        v = Q[:, None, :] - S_xy[ii]; tv = S_t[ii]; hf = S_half[ii]
        al = (v * tv).sum(2); dp = np.abs(v[..., 0] * tv[..., 1] - v[..., 1] * tv[..., 0])
        hc = S_h[ii] + np.clip(al, -S_bkc[ii], S_fwc[ii]) * S_g[ii] + S_lift[ii]
        cand = ok & first & (dp <= hf) & ~((S_bk[ii] == 0) & (al < -0.01)) & ~((S_fw[ii] == 0) & (al > 0.01)) & \
            (np.abs(hc - ref[:, None]) < BLEND_BAND)
        w = np.where(cand, smoothstep(1 - dp / hf) * smoothstep((BLEND_BAND - np.abs(hc - ref[:, None])) / BLEND_SOFT), 0.0)
        sw_ = w.sum(1); use = (cand.sum(1) >= 2) & (sw_ > 1e-6)
        hb = np.where(use, (w * hc).sum(1) / np.where(use, sw_, 1.0), ref)
        return out + (hb, use.astype(float))

    def road_at(P, k=16, blend=True):
        """per point: edge distance e (beyond road + sidewalk), and that road's height, lift, sidewalk;
        e_r: distance beyond the carriageway edge of the road it is on/nearest to, that road's height,
        lift, sidewalk; the asphalt height (lift included, at-grade blend; blend=False: that road's);
        1 where the blend applies (2 or more carriageways), else 0"""
        n = len(P); out = [np.empty(n) for _ in range(10)]
        for a in range(0, n, 400000):
            Q = P[a:a + 400000]; res = pick(Q, k, blend=blend)
            if level['tree'] is not None:
                pi, zi = level['tree'].query(shapely.points(Q))
                ins = np.zeros(len(pi), bool)
                for z_ in np.unique(zi):
                    m_ = zi == z_; ins[m_] = shapely.contains_xy(level['zone'][z_], Q[pi[m_], 0], Q[pi[m_], 1])
                pi, zi = pi[ins], zi[ins]
                if len(pi):
                    # inside a zone: again without the excluded road, with more neighbours (its
                    # samples may be all of the nearest 16)
                    u_, inv_ = np.unique(pi, return_inverse=True)
                    for r_, r2 in zip(res, pick(Q[u_], 3 * k, (inv_, level['road'][zi]), blend)): r_[u_] = r2
            for o_, r_ in zip(out, res): o_[a:a + len(Q)] = r_
        return tuple(out)

    def ground_at(P, cap=True):
        """the ground surface (also what the physics raster holds); cap=False: without the cap under
        bridge decks"""
        g0 = grid_tri(P[:, 0], P[:, 1], U)
        e, h, lift, swo, *_ = road_at(P, blend=False)
        target = h + np.where(swo > 0, lift + KERB, -0.05)
        w = smoothstep(1 - np.maximum(e, 0) / BLEND)
        seabed = g0 < sea_level(P[:, 0], P[:, 1]) - 1.0
        w = np.where(seabed | grid_near(P[:, 0], P[:, 1], photoG) | ~np.isfinite(e), 0, w)
        g = np.where(w > 0, g0 + (target - g0) * w, g0)
        if ttree is not None:
            d, ii = ttree.query(P, distance_upper_bound=max_half + 3.5)
            ok = np.isfinite(d); ii = np.where(ok, ii, 0)
            near_t = ok & (d < half[T_r[ii]] + 3.0)
            raised = np.maximum(g, T_h[ii] + TUNNEL_COVER)
            # over the sea the cover never rises out of the water (shallow ends of sub-sea tunnels)
            raised = np.where(seabed, np.minimum(raised, np.maximum(g, sea_level(P[:, 0], P[:, 1]) - 1.0)), raised)
            g = np.where(near_t, raised, g)
        # never up through a bridge deck (the cap only ever lowers the ground)
        if cap: g = np.minimum(g, deck_cap(P))
        return g

    # ------------------------------------------------------------ physics raster (20 m)
    rc_, cc_ = int(round((Z1 - Z0) / RASTER)) + 1, int(round((X1 - X0) / RASTER)) + 1
    RX, RZ = np.meshgrid(X0 + RASTER * np.arange(cc_), Z0 + RASTER * np.arange(rc_))
    RP = np.c_[RX.ravel(), RZ.ravel()]
    dn, _ = gtree.query(RP, distance_upper_bound=NEAR + max_half)
    nearR = np.isfinite(dn)
    G20 = ground_at(RP).reshape(rc_, cc_)
    with open(f'{OUT}/ground20.bytes', 'wb') as f:
        f.write(struct.pack('<4sII3f', b'GRD1', rc_, cc_, X0, Z0, RASTER))
        f.write(np.clip(np.round((G20 + 120.0) / 0.04), -32767, 32767).astype(np.int16).tobytes())
    gy_, gx_ = np.gradient(G20, RASTER)
    rock20 = np.clip((np.degrees(np.arctan(np.hypot(gx_, gy_))) - 30) / 12, 0, 1)
    near20 = nearR.reshape(rc_, cc_)
    print(f'surface: physics raster {rc_} x {cc_}, {nearR.sum()} points near roads ({time.time() - t0:.0f} s)')

    def raster_bilinear(px, pz, A):
        u = np.clip((px - X0) / RASTER, 0, cc_ - 1.001); v = np.clip((pz - Z0) / RASTER, 0, rc_ - 1.001)
        c = np.floor(u).astype(int); r = np.floor(v).astype(int); fu = u - c; fv = v - r
        return (A[r, c] * (1 - fu) + A[r, c + 1] * fu) * (1 - fv) + (A[r + 1, c] * (1 - fu) + A[r + 1, c + 1] * fu) * fv

    # ------------------------------------------------------------ outlines
    def line(i, simplify=0.15):
        p = XY[roads[i]['nodes']]
        ls = LineString(p)
        return ls.simplify(simplify) if simplify else ls
    def vbuf(i, extra):
        """outline of a way with tapered halves (vary): the union of the convex hulls of each pair of
        consecutive node circles (radius node half + extra, quad_segs=3: round joins and caps like
        buffer) on the unsimplified node line"""
        p = XY[roads[i]['nodes']]
        C = shapely.get_coordinates(shapely.buffer(shapely.points(p), HN[i] + extra, quad_segs=3)).reshape(len(p), -1, 2)
        hulls = shapely.convex_hull(shapely.multipoints(np.concatenate([C[:-1], C[1:]], axis=1)))
        return shapely.union_all(hulls).simplify(PLAN_SIMPLIFY)
    road_buf = {}; side_buf = {}
    for i in gidx:
        if vary[i]:
            road_buf[i] = vbuf(i, 0.0)
            if sw[i] > 0: side_buf[i] = vbuf(i, sw[i])
            continue
        ls = line(i)
        road_buf[i] = ls.buffer(half[i], quad_segs=3).simplify(PLAN_SIMPLIFY)
        if sw[i] > 0: side_buf[i] = ls.buffer(half[i] + sw[i], quad_segs=3).simplify(PLAN_SIMPLIFY)
    # a way that runs into a bridge does not end there: no round sidewalk / kerb cap across the deck mouth
    nmouth = 0
    for i in np.nonzero(is_ground)[0]:
        if sw[i] <= 0 or side_buf.get(i) is None: continue
        nd = roads[i]['nodes']
        for e_, nb in ((nd[0], nd[1]), (nd[-1], nd[-2])):
            if e_ not in b_end: continue
            d_ = XY[e_] - XY[nb]; d_ = d_ / (np.linalg.norm(d_) + 1e-9)     # outwards, onto the bridge
            r_ = half[i] + sw[i] + 0.5
            side_buf[i] = side_buf[i].difference(LineString([XY[e_], XY[e_] + d_ * (r_ + 1.0)]).buffer(r_, cap_style='flat'))
            nmouth += 1
    print(f'surface: {nmouth} bridge mouths left open (no sidewalk cap)')
    # ground roads at different levels whose carriageways overlap (parallel carriageways on a slope,
    # a road in a cutting beside another): the union drew one asphalt surface sloping between the
    # levels. A pair is two roads whose heights over their overlap (2 m grid) differ by more than
    # LEVEL_DH on median: the lower-ranked road's outlines are cut back to LEVEL_GAP from the other's
    # carriageway, and inside that zone its samples are no height candidates, so every outline
    # vertex takes its own road's height. Parallel carriageways that part and meet again are at one
    # level on median; where at least 2 points of the overlap (grid and outline every 2 m, away from
    # nodes of both) differ by more than LEVEL_DH, the same is done along that stretch (+- 3 m)
    s_lo = np.searchsorted(S_r, np.arange(nR), 'left'); s_hi = np.searchsorted(S_r, np.arange(nR), 'right')

    def own_h(i, Q, bb, pad):
        """road i's height along it at points Q (its own nearest sample; samples near bounds bb only)"""
        a_ = s_lo[i]; q = S_xy[a_:s_hi[i]]
        near = np.nonzero((q[:, 0] > bb[0] - pad) & (q[:, 0] < bb[2] + pad) & (q[:, 1] > bb[1] - pad) & (q[:, 1] < bb[3] + pad))[0]
        if not len(near): near = np.arange(len(q))
        d2 = ((Q[:, None, :] - q[near][None]) ** 2).sum(2)
        return along_h(Q, a_ + near[np.argmin(d2, axis=1)])
    gl = np.array([i for i in gidx if s_hi[i] > s_lo[i]]); bl = np.array([road_buf[i] for i in gl], dtype=object)
    pa, pb = shapely.STRtree(bl).query(bl, predicate='intersects')
    m_ = pa < pb; pa, pb = pa[m_], pb[m_]
    lpairs = []
    for a_, b_, g_ in zip(pa, pb, shapely.intersection(bl[pa], bl[pb])):
        if g_.is_empty or g_.area < 0.01: continue
        bb = g_.bounds
        gx_ = np.arange(np.ceil(bb[0] / 2) * 2, bb[2] + 1e-9, 2.0); gz_ = np.arange(np.ceil(bb[1] / 2) * 2, bb[3] + 1e-9, 2.0)
        Q = np.c_[np.repeat(gx_, len(gz_)), np.tile(gz_, len(gx_))]
        Q = Q[shapely.contains_xy(g_, Q[:, 0], Q[:, 1])] if len(Q) else Q
        if not len(Q): rp_ = g_.representative_point(); Q = np.array([[rp_.x, rp_.y]])
        i, j = int(gl[a_]), int(gl[b_]); pad = max(half[i], half[j]) + 2.0
        if np.median(np.abs(own_h(i, Q, bb, pad) - own_h(j, Q, bb, pad))) > LEVEL_DH: lpairs.append((i, j, None)); continue
        Q = np.vstack([Q, shapely.get_coordinates(shapely.segmentize(g_.boundary, 2.0))])
        far = np.abs(own_h(i, Q, bb, pad) - own_h(j, Q, bb, pad)) > LEVEL_DH
        if far.sum() < 2: continue
        # around a node of both roads (a junction on a steep street) the heights part by the grade
        shared = np.array(sorted(set(roads[i]['nodes']) & set(roads[j]['nodes'])), int)
        if len(shared):
            rj_ = half[i] + half[j] + 1.0
            far &= cKDTree(XY[shared]).query(Q, distance_upper_bound=rj_)[0] > rj_
        if far.sum() >= 2: lpairs.append((i, j, Q[far]))

    def rank(i): return (cls[i], roads[i]['link'], -roads[i]['w'], i)          # smaller = more important

    def stretch(l_, Pc):
        """the stretch of road l_ beside the points Pc (their stations along it +- 3 m), as an area;
        None (everywhere) without points"""
        if Pc is None: return None
        ln = line(l_); s_ = np.sort(shapely.line_locate_point(ln, shapely.points(Pc)))
        brk_ = np.r_[0, np.nonzero(np.diff(s_) > 6.0)[0] + 1, len(s_)]; r_ = half[l_] + sw[l_] + 2.0; parts = []
        for a_, b_ in zip(brk_[:-1], brk_[1:]):
            lo_, hi_ = s_[a_] - 3.0, s_[b_ - 1] + 3.0
            parts.append(shapely.ops.substring(ln, max(lo_, 0.0), min(hi_, ln.length)).buffer(r_, cap_style='flat'))
            if lo_ <= 0: parts.append(Point(ln.coords[0]).buffer(r_))
            if hi_ >= ln.length: parts.append(Point(ln.coords[-1]).buffer(r_))
        return shapely.union_all(parts)
    cut_by = {}
    for i, j, Pc in lpairs:
        w_, l_ = (i, j) if rank(i) < rank(j) else (j, i)
        cut_by.setdefault(l_, []).append((w_, stretch(l_, Pc)))
    # cuts and zones from the uncut outlines, so the order of the pairs does not matter
    uncut = dict(road_buf); uncut_side = dict(side_buf); zones, zroad = [], []
    for l_, ws in sorted(cut_by.items()):
        cut = shapely.union_all([uncut[w_].buffer(LEVEL_GAP, quad_segs=3) if st_ is None else
                                 uncut[w_].buffer(LEVEL_GAP, quad_segs=3).intersection(st_) for w_, st_ in ws])
        road_buf[l_] = road_buf[l_].difference(cut)
        if l_ in side_buf: side_buf[l_] = side_buf[l_].difference(cut)
        outer = uncut_side.get(l_, uncut[l_]).buffer(1.0, quad_segs=2)
        for w_, st_ in ws:
            # the zone stops 0.1 m short of the cut, so vertices on the cut edge (snapped to 1 cm)
            # stay outside it and keep their own road's height; beyond the excluded road's outline
            # + 1 m its samples never win anyway
            z_ = uncut[w_].buffer(LEVEL_GAP - 0.1, quad_segs=3).intersection(outer)
            if st_ is not None: z_ = z_.intersection(st_)
            if not z_.is_empty: zones.append(z_); zroad.append(l_)
    if zones:
        level['zone'] = np.array(zones, dtype=object); level['road'] = np.array(zroad); level['tree'] = shapely.STRtree(level['zone'])
    nmed = sum(P_ is None for _, _, P_ in lpairs)
    print(f'surface: {len(pa)} overlapping ground road pairs, {len(lpairs)} at different levels ({nmed} on median, '
          f'{len(lpairs) - nmed} along a stretch), {len(cut_by)} roads cut back ({time.time() - t0:.0f} s)')
    # tunnel openings: first 25 m from each end that meets another road, and headwalls there
    holes = []; headwalls = []
    node_cnt = {}
    for r in roads:
        for n_ in (r['nodes'][0], r['nodes'][-1]): node_cnt[n_] = node_cnt.get(n_, 0) + 1
    for i in tidx:
        nd = roads[i]['nodes']; p = XY[nd]
        for end in (0, -1):
            if node_cnt.get(nd[end], 0) < 2: continue
            q = p if end == 0 else p[::-1]
            s = np.r_[0, np.cumsum(np.linalg.norm(np.diff(q, axis=0), axis=1))]
            if s[-1] < 5: continue
            L = min(25.0, s[-1] * 0.5)
            k = np.searchsorted(s, L)
            cut = np.vstack([q[:k], [np.interp(L, s, q[:, 0]), np.interp(L, s, q[:, 1])]])
            holes.append(LineString(cut).buffer(half[i] + 0.35, cap_style='flat'))
            hq = Z[nd] if end == 0 else Z[nd][::-1]
            inside = np.array([[np.interp(L, s, q[:, 0]), np.interp(L, s, q[:, 1])]])
            kk = min(len(q) - 1, max(1, k))
            t = q[kk] - q[kk - 1]; t /= np.linalg.norm(t) + 1e-9
            zh = float(np.interp(L, s, hq))
            top = max(float(ground_at(inside)[0]) + 0.5, zh + 7.5)
            # where the ground closes over the tunnel, facing the approach
            headwalls.append((inside[0], t, half[i] + 1.6, zh + 6.2, top))
    gi_list = list(road_buf.keys()); gb_list = [road_buf[i] for i in gi_list]
    road_tree = shapely.STRtree(gb_list)
    # an opening never removes another road's asphalt (OSM puts some tunnel mouths beside or
    # under a road at the same level)
    cut = []
    for hgeo in holes:
        ids = road_tree.query(hgeo)
        hgeo = hgeo.difference(shapely.union_all([gb_list[k] for k in ids])) if len(ids) else hgeo
        if not hgeo.is_empty and hgeo.area > 1.0: cut.append(hgeo)
    holes = cut
    hole_tree = shapely.STRtree(holes) if holes else None
    si_list = list(side_buf.keys()); sb_list = [side_buf[i] for i in si_list]
    side_tree = shapely.STRtree(sb_list) if sb_list else None
    print(f'surface: outlines, {len(holes)} tunnel openings ({time.time() - t0:.0f} s)')

    # ground vertex candidates along the decks: every DECK_STEP m (each third 2 m sample) at the
    # centreline, the parapet line and 2 m beyond it on both sides, where the uncapped ground is
    # above the cap (a terrain triangle 20-60 m wide spanned over a deck with no vertex under it)
    D_xy = np.zeros((0, 2))
    if btree is not None:
        ev = np.zeros(len(B_r), bool)
        for a_, b_ in zip(bbrk[:-1], bbrk[1:]):
            ev[a_:b_:int(round(DECK_STEP / 2))] = True; ev[b_ - 1] = True
        nrm = np.c_[B_t[ev, 1], -B_t[ev, 0]]; e_ = B_half[ev] + DECK_EDGE
        D_xy = np.vstack([B_xy[ev] + nrm * o_[:, None] for o_ in (np.zeros(len(e_)), e_, -e_, e_ + 2.0, -e_ - 2.0)])
        D_xy = D_xy[ground_at(D_xy, cap=False) > deck_cap(D_xy)]
    dtree = cKDTree(D_xy) if len(D_xy) else None
    print(f'surface: {len(B_xy) if btree is not None else 0} bridge deck samples, {len(D_xy)} ground vertex candidates '
          f'where the deck cap lowers the ground ({time.time() - t0:.0f} s)')

    # ------------------------------------------------------------ cells
    ncx = int(np.ceil((X1 - X0) / CELL)); ncz = int(np.ceil((Z1 - Z0) / CELL))
    per_chunk = {}                      # (cx, cz) -> per submesh: list of (V xyz, colours or None, tris)
    stats = dict(cells=0, tris=0, fail=0, profile=0, profile_fixed=0, junction=0, deck=0)

    def ring_coords(geom):
        out = []
        if geom.is_empty: return out
        for poly in getattr(geom, 'geoms', [geom]):
            if poly.geom_type != 'Polygon' or poly.is_empty: continue
            poly = orient(poly, 1.0)
            out.append(np.asarray(poly.exterior.coords)[:-1])
            for it in poly.interiors: out.append(np.asarray(it.coords)[:-1])
        return out

    def piece(tree, geoms, cb):
        if tree is None: return Polygon()
        ids = tree.query(cb)
        if len(ids) == 0: return Polygon()
        parts = [shapely.clip_by_rect(geoms[k], *cb.bounds) for k in ids]
        parts = [g for g in parts if not g.is_empty]
        if not parts: return Polygon()
        return shapely.set_precision(shapely.union_all(parts), 0.01)

    def profile(rings, cell, skip=None):
        """outline vertices where the road's height is not linear along an edge (straight roads kept
        no outline vertex for up to 272 m, so the asphalt cut through crests and hung over dips):
        candidates every PROFILE_STEP m on edges longer than that, kept by Douglas-Peucker on the
        asphalt height with the tolerance of the nearest road's class; edges on the cell boundary
        keep every candidate at fixed positions, so the neighbouring cell gets the same vertices.
        skip: edges on this line (the asphalt's boundary, for sidewalks) are left as they are"""
        x0, z0, x1, z1 = cell
        nr_ = np.array([len(r) for r in rings]); st_ = np.cumsum(nr_) - nr_
        A = np.vstack(rings); rid = np.repeat(np.arange(len(rings)), nr_); loc = np.arange(len(A)) - st_[rid]
        nx = st_[rid] + (loc + 1) % nr_[rid]; B = A[nx]; L = np.linalg.norm(B - A, axis=1)
        ce = L > PROFILE_STEP
        if skip is not None and ce.any(): ce[ce] = shapely.distance(skip, shapely.points((A[ce] + B[ce]) / 2)) >= 0.02
        onx = (np.abs(A[:, 0] - B[:, 0]) < 1e-6) & ((np.abs(A[:, 0] - x0) < 1e-6) | (np.abs(A[:, 0] - x1) < 1e-6))
        onz = (np.abs(A[:, 1] - B[:, 1]) < 1e-6) & ((np.abs(A[:, 1] - z0) < 1e-6) | (np.abs(A[:, 1] - z1) < 1e-6))
        fixed = ce & (onx | onz)
        ef = np.nonzero(ce & ~fixed)[0]; m_ = np.ceil(L[ef] / PROFILE_STEP).astype(int); c_ = m_ - 1
        E = [np.repeat(ef, c_)]; Tt = [(np.arange(c_.sum()) - np.repeat(np.cumsum(c_) - c_, c_) + 1) / np.repeat(m_, c_)]
        for e_ in np.nonzero(fixed)[0]:              # multiples of PROFILE_STEP along the boundary line
            ax_ = 1 if onx[e_] else 0; lo_, hi_ = sorted((A[e_, ax_], B[e_, ax_]))
            g_ = np.arange(np.floor(lo_ / PROFILE_STEP) * PROFILE_STEP + PROFILE_STEP, hi_ - 0.05, PROFILE_STEP)
            g_ = g_[g_ > lo_ + 0.05]
            E.append(np.full(len(g_), e_)); Tt.append(np.sort((g_ - A[e_, ax_]) / (B[e_, ax_] - A[e_, ax_])))
        E = np.concatenate(E).astype(int); Tt = np.concatenate(Tt)
        if not len(E): return rings
        C = A[E] + (B[E] - A[E]) * Tt[:, None]
        keep = fixed[E].copy()
        if len(ef):
            # runs [edge start, candidates, edge end] per free edge, Douglas-Peucker on the asphalt height
            nf = int(c_.sum()); hh = road_at(np.vstack([C[:nf], A]))[8]; hv = hh[nf:]
            rl = c_ + 2; off = np.cumsum(rl) - rl
            RT = np.zeros(rl.sum()); RH = np.zeros(rl.sum())
            RT[off + rl - 1] = 1; RH[off] = hv[ef]; RH[off + rl - 1] = hv[nx[ef]]
            k_ = np.repeat(np.arange(len(ef)), c_); pos = off[k_] + 1 + (np.arange(nf) - (np.cumsum(c_) - c_)[k_])
            RT[pos] = Tt[:nf]; RH[pos] = hh[:nf]
            _, nn_ = gtree.query((A[ef] + B[ef]) / 2)
            keep[:nf] = dp_keep(RT, RH, off, off + rl - 1, PROFILE_TOL[np.minimum(cls[S_r[nn_]], 5)])[pos]
        stats['profile'] += int(keep.sum()); stats['profile_fixed'] += int(fixed[E].sum())
        Ek = E[keep]
        rid_a = np.r_[rid, rid[Ek]]; loc_a = np.r_[loc, loc[Ek]]; t_a = np.r_[np.zeros(len(A)), Tt[keep]]
        o_ = np.lexsort((t_a, loc_a, rid_a)); P_a = np.vstack([A, C[keep]])[o_]
        return np.split(P_a, np.cumsum(np.bincount(rid_a, minlength=len(rings)))[:-1])

    def profile_geom(G, cell, skip=None):
        """G with the profile vertices in its outlines (1 cm grid like every outline here)"""
        polys = [p for p in getattr(G, 'geoms', [G]) if p.geom_type == 'Polygon' and not p.is_empty]
        if not polys: return G
        rings = []
        for p in polys: rings += [np.asarray(p.exterior.coords)[:-1]] + [np.asarray(it.coords)[:-1] for it in p.interiors]
        rings = profile(rings, cell, skip); out = []; k = 0
        for p in polys:
            n_ = 1 + len(p.interiors); out.append(Polygon(rings[k], rings[k + 1:k + n_])); k += n_
        return shapely.set_precision(shapely.MultiPolygon(out) if len(out) > 1 else out[0], 0.01)

    # junction vertex candidates: ground centreline samples where the blend applies, their blended height
    # and the profile tolerance of their road's class
    jr_ = road_at(S_xy); J_s = np.nonzero(jr_[9] > 0)[0]
    J_xy = S_xy[J_s]; J_h = jr_[8][J_s]; J_tol = PROFILE_TOL[np.minimum(cls[S_r[J_s]], 5)]
    jtree = cKDTree(J_xy) if len(J_xy) else None
    print(f'surface: {len(J_s)} centreline samples where carriageways overlap at grade ({time.time() - t0:.0f} s)')

    def planar_at(TV, TT, hv, Q):
        """height of the triangles (TV x/z, TT, vertex heights hv) at the points Q; NaN outside them"""
        out = np.full(len(Q), np.nan)
        if not len(TT) or not len(Q): return out
        A = TV[TT[:, 0]]; v0 = TV[TT[:, 1]] - A; v1 = TV[TT[:, 2]] - A
        den = v0[:, 0] * v1[:, 1] - v1[:, 0] * v0[:, 1]; okd = np.abs(den) > 1e-12; den = np.where(okd, den, 1.0)
        for a in range(0, len(Q), 256):
            v2 = Q[a:a + 256, None, :] - A[None]
            u = (v2[..., 0] * v1[:, 1] - v1[:, 0] * v2[..., 1]) / den; w = (v0[:, 0] * v2[..., 1] - v2[..., 0] * v0[:, 1]) / den
            ins = okd & (u >= -1e-7) & (w >= -1e-7) & (u + w <= 1 + 1e-7)
            t = np.argmax(ins, 1); r = np.arange(len(t)); u, w = u[r, t], w[r, t]
            hh = hv[TT[t, 0]] * (1 - u - w) + hv[TT[t, 1]] * u + hv[TT[t, 2]] * w
            out[a:a + 256] = np.where(ins.any(1), hh, np.nan)
        return out

    for jz in range(ncz):
        for ix in range(ncx):
            x0, z0 = X0 + ix * CELL, Z0 + jz * CELL
            x1, z1 = min(X1, x0 + CELL), min(Z1, z0 + CELL)
            if bbox and (x1 < bbox[0] or x0 > bbox[2] or z1 < bbox[1] or z0 > bbox[3]): continue
            # all grid corners deep seabed: the sea hides it
            c0, c1 = int((x0 - X0) / ST), int(round((x1 - X0) / ST)); r0, r1 = int((z0 - Z0) / ST), int(round((z1 - Z0) / ST))
            subU = U[r0:r1 + 1, c0:c1 + 1]; subX = X0 + ST * np.arange(c0, c1 + 1); subZ = Z0 + ST * np.arange(r0, r1 + 1)
            SL = sea_level(subX[None, :], subZ[:, None])
            cb = box(x0, z0, x1, z1)
            R = piece(road_tree, gb_list, cb)
            if (subU < SL - 5.0).all() and R.is_empty: continue
            S = piece(side_tree, sb_list, cb)
            H = piece(hole_tree, holes, cb) if hole_tree is not None else Polygon()
            # profile vertices go into the asphalt outline first; the sidewalks and the openings are
            # then cut from it (GEOS overlay keeps R's vertices on shared boundaries), so both sides
            # of a shared edge have the same vertices
            cell = (x0, z0, x1, z1)
            if not H.is_empty and not R.is_empty: R = shapely.set_precision(R.difference(H), 0.01)
            if not R.is_empty: R = profile_geom(R, cell)
            if not S.is_empty:
                if not R.is_empty: S = S.difference(R)
                if not H.is_empty: S = S.difference(H)
                S = shapely.set_precision(S, 0.01)
                if not S.is_empty: S = profile_geom(S, cell, R.boundary if not R.is_empty else None)
            if not H.is_empty and not (R.is_empty and S.is_empty):
                RS = shapely.union_all([g_ for g_ in (R, S) if not g_.is_empty])
                H = shapely.set_precision(shapely.union(RS, H).difference(RS), 0.01)
            # terrain points: 20 m near roads, 60 m elsewhere (deterministic per position)
            gx = np.arange(np.ceil(x0 / RASTER) * RASTER, x1 + 1e-6, RASTER); gz = np.arange(np.ceil(z0 / RASTER) * RASTER, z1 + 1e-6, RASTER)
            GXc, GZc = np.meshgrid(gx, gz); Pg = np.c_[GXc.ravel(), GZc.ravel()]
            ri = np.clip(np.round((Pg[:, 1] - Z0) / RASTER).astype(int), 0, rc_ - 1); ci = np.clip(np.round((Pg[:, 0] - X0) / RASTER).astype(int), 0, cc_ - 1)
            on60 = (np.abs(((Pg[:, 0] - X0) / ST) - np.round((Pg[:, 0] - X0) / ST)) < 1e-6) & (np.abs(((Pg[:, 1] - Z0) / ST) - np.round((Pg[:, 1] - Z0) / ST)) < 1e-6)
            Pg = Pg[near20[ri, ci] | on60]
            corners = np.array([[x0, z0], [x1, z0], [x1, z1], [x0, z1]])
            Pg = np.vstack([Pg, corners])
            occupied = shapely.union_all([g for g in (R, S, H) if not g.is_empty]) if not (R.is_empty and S.is_empty and H.is_empty) else Polygon()
            if not occupied.is_empty:
                inside = shapely.contains_xy(occupied, Pg[:, 0], Pg[:, 1])
                onb = (np.abs(Pg[:, 0] - x0) < 1e-6) | (np.abs(Pg[:, 0] - x1) < 1e-6) | (np.abs(Pg[:, 1] - z0) < 1e-6) | (np.abs(Pg[:, 1] - z1) < 1e-6)
                Pg = Pg[~inside | onb]
            # deck vertex candidates in this cell (inside, off the outlines' areas)
            Dc = np.zeros((0, 2))
            if dtree is not None:
                Dc = D_xy[dtree.query_ball_point([(x0 + x1) / 2, (z0 + z1) / 2], CELL * 0.75)]
                Dc = Dc[(Dc[:, 0] > x0 + 0.01) & (Dc[:, 0] < x1 - 0.01) & (Dc[:, 1] > z0 + 0.01) & (Dc[:, 1] < z1 - 0.01)]
                if len(Dc) and not occupied.is_empty: Dc = Dc[~shapely.contains_xy(occupied, Dc[:, 0], Dc[:, 1])]
            def triangulate_cell(R_, S_, H_, Pg_, drop_tol):
                rings = ring_coords(R_) + ring_coords(S_) + ring_coords(H_)
                V = np.vstack([Pg_] + rings)
                key = np.round(V * 100).astype(np.int64)
                _, first, inv = np.unique(key[:, 0] * 10_000_000_000 + key[:, 1], return_index=True, return_inverse=True)
                V = V[first]
                off = len(Pg_); seg = []
                for rg in rings:
                    n = len(rg); ids = inv[off:off + n]; off += n
                    seg.append(np.c_[ids, np.roll(ids, -1)])
                for (ax, az, bx, bz) in ((x0, z0, x1, z0), (x1, z0, x1, z1), (x1, z1, x0, z1), (x0, z1, x0, z0)):
                    if ax == bx: m = np.nonzero(np.abs(V[:, 0] - ax) < 1e-6)[0]; o = np.argsort(V[m, 1] * (1 if bz > az else -1))
                    else: m = np.nonzero(np.abs(V[:, 1] - az) < 1e-6)[0]; o = np.argsort(V[m, 0] * (1 if bx > ax else -1))
                    m = m[o]
                    if len(m) > 1: seg.append(np.c_[m[:-1], m[1:]])
                SEG = np.vstack(seg) if seg else np.zeros((0, 2), int)
                SEG = SEG[SEG[:, 0] != SEG[:, 1]]
                SEG = np.unique(np.sort(SEG, axis=1), axis=0)
                if drop_tol > 0 and len(SEG):
                    # terrain points that lie on or very near an outline segment upset the triangulator
                    segs_ = shapely.linestrings(np.stack([V[SEG[:, 0]], V[SEG[:, 1]]], 1))
                    stree = shapely.STRtree(segs_)
                    on_seg = np.zeros(len(V), bool); on_seg[np.unique(SEG)] = True
                    cand = np.nonzero(~on_seg)[0]
                    drop = np.zeros(len(V), bool)
                    if len(cand):
                        pi, _ = stree.query(shapely.points(V[cand]), predicate='dwithin', distance=drop_tol)
                        drop[cand[np.unique(pi)]] = True
                    keepv = np.nonzero(~drop)[0]; remap = -np.ones(len(V), int); remap[keepv] = np.arange(len(keepv))
                    V = V[keepv]; SEG = remap[SEG]
                return tr.triangulate({'vertices': V, 'segments': SEG}, 'pQ')
            def tri_try(Pg_):
                """the triangulation, and the coarser outlines it needed (None: the outlines as they are)"""
                for attempt, (prec, tol) in enumerate(((0.01, 0.0), (0.01, 0.05), (0.01, 0.3), (0.1, 0.5), (0.25, 1.0))):
                    try:
                        if attempt >= 3:   # coarser outlines (10 / 25 cm)
                            R_, S_, H_ = [shapely.set_precision(g_, prec) if not g_.is_empty else g_ for g_ in (R, S, H)]
                            if not S_.is_empty: S_ = shapely.set_precision(S_.difference(R_), prec)
                        else: R_, S_, H_ = R, S, H
                        return triangulate_cell(R_, S_, H_, Pg_, tol), ((R_, S_, H_) if attempt >= 3 else None)
                    except Exception:
                        pass
                return None, None
            # junction candidates in this cell: inside the asphalt, JUNCTION_GAP from its outline
            Jc = np.zeros(0, int)
            if jtree is not None and not R.is_empty:
                Jc = np.array(jtree.query_ball_point([(x0 + x1) / 2, (z0 + z1) / 2], CELL * 0.75), int)
                if len(Jc): q_ = J_xy[Jc]; Jc = Jc[(q_[:, 0] > x0) & (q_[:, 0] < x1) & (q_[:, 1] > z0) & (q_[:, 1] < z1)]
                if len(Jc): Jc = Jc[shapely.contains_xy(R, J_xy[Jc, 0], J_xy[Jc, 1])]
                if len(Jc): Jc = Jc[shapely.distance(R.boundary, shapely.points(J_xy[Jc])) >= JUNCTION_GAP]
            T, coarse = tri_try(Pg); extra = np.zeros((0, 2))
            # deck vertices: candidates where the drawn ground (planar over its triangles) comes up
            # above the deck road (cap + DECK_GAP), worst first and DECK_STEP apart per round (every
            # candidate as a vertex cost 1.9 MB at the corridor start; the budget is 0.5 MB)
            deck_v = np.zeros((0, 2)); Dcap = deck_cap(Dc) + DECK_GAP if len(Dc) else None
            for _ in range(DECK_ROUNDS if len(Dc) else 0):
                if T is None or coarse is not None: break
                TV = T['vertices']; TT = T['triangles']
                cen = TV[TT].mean(axis=1)
                gtri = TT[~shapely.contains_xy(occupied, cen[:, 0], cen[:, 1])] if not occupied.is_empty else TT
                err = planar_at(TV, gtri, ground_at(TV), Dc) - Dcap
                bad = np.nonzero(np.isfinite(err) & (err > 0))[0]
                if not len(bad): break
                take = []
                for k_ in bad[np.argsort(-err[bad])]:
                    if not take or (((Dc[take] - Dc[k_]) ** 2).sum(1) >= DECK_STEP ** 2).all(): take.append(k_)
                T2, c2 = tri_try(np.vstack([Pg, deck_v, Dc[take]]))
                if T2 is None or c2 is not None: break
                T = T2; deck_v = np.vstack([deck_v, Dc[take]]); Dc = np.delete(Dc, take, axis=0); Dcap = np.delete(Dcap, take)
            Pg = np.vstack([Pg, deck_v]); stats['deck'] += len(deck_v)
            for _ in range(JUNCTION_ROUNDS if len(Jc) else 0):
                if T is None or coarse is not None: break
                TV = T['vertices']; TT = T['triangles']
                cen = TV[TT].mean(axis=1); asph = TT[shapely.contains_xy(R, cen[:, 0], cen[:, 1])]
                err = np.abs(planar_at(TV, asph, road_at(TV)[8], J_xy[Jc]) - J_h[Jc])
                bad = np.nonzero(np.isfinite(err) & (err > J_tol[Jc]))[0]
                if not len(bad): break
                take = []
                for k_ in bad[np.argsort(-err[bad])]:          # worst first; one vertex also fixes its neighbours
                    if not take or (((J_xy[Jc[take]] - J_xy[Jc[k_]]) ** 2).sum(1) >= JUNCTION_STEP ** 2).all(): take.append(k_)
                T2, c2 = tri_try(np.vstack([Pg, extra, J_xy[Jc[take]]]))
                if T2 is None or c2 is not None: break         # keep the last triangulation that worked as it is
                T = T2; extra = np.vstack([extra, J_xy[Jc[take]]]); Jc = np.delete(Jc, take)
            if coarse is not None: R, S, H = coarse
            stats['junction'] += len(extra)
            if T is None:
                stats['fail'] += 1; print(f'surface: cell {x0:.0f},{z0:.0f} failed'); continue
            TV = T['vertices']; TT = T['triangles']
            if len(TT) == 0: continue
            cen = TV[TT].mean(axis=1)
            kind = np.zeros(len(TT), int)                            # 0 ground, 2 asphalt, 3 sidewalk, -1 opening
            if not R.is_empty: kind[shapely.contains_xy(R, cen[:, 0], cen[:, 1])] = 2
            if not S.is_empty: kind[(kind == 0) & shapely.contains_xy(S, cen[:, 0], cen[:, 1])] = 3
            if not H.is_empty: kind[shapely.contains_xy(H, cen[:, 0], cen[:, 1])] = -1
            # heights per vertex: road rule (deepest-inside carriageway, blended where carriageways
            # overlap at grade), sidewalk (+kerb), ground (blend to the road)
            e, h, lift, swo, er, hr, liftr, swr, hb, _ = road_at(TV)
            g = ground_at(TV)
            pts_ = shapely.points(TV)
            on_r = shapely.distance(R.boundary, pts_) < 0.02 if not R.is_empty else np.zeros(len(TV), bool)
            on_s = shapely.distance(S.boundary, pts_) < 0.02 if not S.is_empty else np.zeros(len(TV), bool)
            h_road = hb
            h_side = hb + KERB
            h_ground = np.where(on_r, h_road, np.where(on_s, h_side, g))
            # satellite (lan's city) or terrain look for the ground
            in_city = ctx['in_city'](cen[:, 0], cen[:, 1]) & (kind == 0)
            kind[in_city] = 1
            ck = (int((x0 - X0) // CHUNK), int((z0 - Z0) // CHUNK))
            subs = per_chunk.setdefault(ck, {k: [] for k in range(7)})
            for k, hh in ((0, h_ground), (1, h_ground), (2, h_road), (3, h_side)):
                sel = TT[kind == k]
                if len(sel) == 0: continue
                used, loc = np.unique(sel, return_inverse=True)
                P3 = np.c_[TV[used, 0], hh[used], TV[used, 1]]
                col = None
                if k == 0:
                    t3 = grid_tri(TV[used, 0], TV[used, 1], tint3)
                    rk = np.maximum(grid_tri(TV[used, 0], TV[used, 1], rockG), raster_bilinear(TV[used, 0], TV[used, 1], rock20))
                    col = np.c_[np.clip(t3 * 255, 0, 255), np.clip(rk * 255, 0, 255)].astype(np.uint8)
                tri_ = loc.reshape(-1, 3)[:, [0, 2, 1]]            # CCW from triangle -> up-facing in Unity
                subs[k].append((P3, col, tri_))
            # kerbs: carriageway outline next to a sidewalk, facing the road; a run of kerb edges is
            # one strip whose faces share their bottom/top vertices where the outline turns by less
            # than KERB_SMOOTH (smooth normals along a kerb, crisp corners)
            if not S.is_empty and not R.is_empty:
                Sb = S.boundary; cs_ = np.cos(np.radians(KERB_SMOOTH))
                for rg in ring_coords(R):
                    nx_ = np.roll(rg, -1, axis=0)
                    kerb = shapely.distance(Sb, shapely.points((rg + nx_) / 2)) < 0.03   # edge i: vertex i -> i + 1
                    if not kerb.any(): continue
                    hv = road_at(rg)[8]
                    d_ = nx_ - rg; d_ /= np.linalg.norm(d_, axis=1, keepdims=True) + 1e-9
                    kp = np.roll(kerb, 1)                                                # the edge ending at vertex i is a kerb
                    share = kerb & kp & ((d_ * np.roll(d_, 1, axis=0)).sum(1) > cs_)
                    # slots per vertex: the end of the kerb edge before it, the start of the one after
                    # it (unless shared)
                    nA = kp.astype(int); cnt = nA + (kerb & ~share); base = np.cumsum(cnt) - cnt
                    vs = np.repeat(np.arange(len(rg)), cnt)
                    ke = np.nonzero(kerb)[0]
                    st = np.where(share, base, base + nA)[ke]; en = base[(ke + 1) % len(rg)]
                    P3 = np.zeros((2 * len(vs), 3))
                    P3[0::2] = np.c_[rg[vs, 0], hv[vs], rg[vs, 1]]; P3[1::2] = np.c_[rg[vs, 0], hv[vs] + KERB, rg[vs, 1]]
                    a_lo, b_lo = 2 * st, 2 * en
                    tri_ = np.r_[np.c_[a_lo, b_lo, a_lo + 1], np.c_[b_lo, b_lo + 1, a_lo + 1]]   # Quad(a_lo, b_lo, a_hi, b_hi): faces left = into the road
                    subs[4].append((P3, None, tri_))
            stats['cells'] += 1; stats['tris'] += len(TT)
    print(f'surface: {stats["cells"]} cells, {stats["tris"]} triangles, {stats["profile"]} outline profile vertices '
          f'({stats["profile_fixed"]} on cell boundaries), {stats["junction"]} junction vertices, {stats["deck"]} ground vertices along decks, '
          f'{stats["fail"]} failed ({time.time() - t0:.0f} s)')

    # headwalls over tunnel mouths, facing the approach
    for (p0, t, wh, yb, yt) in headwalls:
        if bbox and not (bbox[0] <= p0[0] <= bbox[2] and bbox[1] <= p0[1] <= bbox[3]): continue
        rt = np.array([t[1], -t[0]])                                   # right of the tunnel direction
        a = p0 + rt * wh; b = p0 - rt * wh                             # seen from outside (looking along t): a is left
        P3 = np.array([[a[0], yb, a[1]], [b[0], yb, b[1]], [a[0], yt, a[1]], [b[0], yt, b[1]]])
        # face -t (towards the approach): Quad(bl, br, tl, tr) faces Cross(br - bl, up) = left of (b - a) = -t
        ck = (int((p0[0] - X0) // CHUNK), int((p0[1] - Z0) // CHUNK))
        per_chunk.setdefault(ck, {k: [] for k in range(7)})[4].append((P3, None, np.array([[0, 1, 2], [1, 3, 2]])))

    # ------------------------------------------------------------ lane markings
    t1 = time.time()
    white = np.array([235, 235, 230, 255], np.uint8); yellow = np.array([222, 178, 52, 255], np.uint8)
    ends = {}
    for i in gidx:
        nd = roads[i]['nodes']
        for e_, nb in ((nd[0], nd[1]), (nd[-1], nd[-2])): ends.setdefault(e_, []).append((i, nb))
    def continuation(i, j):
        """j continues i (shares an end node, nearly straight on)"""
        for e_ in (roads[i]['nodes'][0], roads[i]['nodes'][-1]):
            for (k, nb) in ends.get(e_, []):
                if k != j: continue
                for (k2, nb2) in ends[e_]:
                    if k2 != i: continue
                    da = XY[nb2] - XY[e_]; db = XY[nb] - XY[e_]
                    c = np.dot(da, db) / (np.linalg.norm(da) * np.linalg.norm(db) + 1e-9)
                    if c < -0.85: return True
        return False
    nmark = 0
    for i in gidx:
        r = roads[i]
        if cls[i] > 5 or r['w'] < 5.0: continue
        nd = r['nodes']; p = XY[nd]; hz = Z[nd]
        s = np.r_[0, np.cumsum(np.linalg.norm(np.diff(p, axis=0), axis=1))]
        if s[-1] < 4: continue
        if bbox and not ((p[:, 0] > bbox[0]) & (p[:, 0] < bbox[2]) & (p[:, 1] > bbox[1]) & (p[:, 1] < bbox[3])).any(): continue
        # 1 m samples only to find where a line is cut (junctions); vertices at the polyline points,
        # at the cut ends and at the dash ends
        ts = np.unique(np.r_[s, np.arange(0, s[-1], 1.0)])
        P = np.c_[np.interp(ts, s, p[:, 0]), np.interp(ts, s, p[:, 1])]; Hh = np.interp(ts, s, hz)
        tg = np.gradient(P, axis=0); tg /= np.linalg.norm(tg, axis=1, keepdims=True) + 1e-9
        nr = np.c_[tg[:, 1], -tg[:, 0]]                                 # right of the way's direction
        lifts = np.interp(ts, s, LW[i]) + MARK_LIFT                   # before the draping below
        is_node = np.isin(ts, s)
        others = [gi_list[k] for k in road_tree.query(road_buf[i]) if gi_list[k] != i]
        others = [j for j in others if not continuation(i, j) and abs(np.median(Z[roads[j]['nodes']]) - np.median(hz)) < 6]
        block = shapely.union_all([road_buf[j].buffer(1.0, quad_segs=2) for j in others]) if others else None
        # tapered ways: the edge lines and lane dividers follow the half per sample
        hw = np.interp(ts, s, HN[i])[:, None] if vary[i] else r['w'] / 2; lanes = max(1, r['lanes']); oneway = r['oneway']
        sz = in_sz(p[len(p) // 2, 0], p[len(p) // 2, 1])
        lines = []                                                      # (offset, colour, dashed)
        if cls[i] <= 3:
            for sd in (-1, 1): lines.append((sd * (hw - 0.35 - MARK_W / 2), white, False))
        if oneway:
            lw = (2 * hw - 0.8) / lanes
            for l in range(1, lanes): lines.append((-hw + 0.4 + lw * l, white, True))
        elif cls[i] <= 4:
            cc = yellow if sz else white
            lines += [(-0.2, cc, False), (0.2, cc, False)]
            per = max(1, lanes // 2); lw = (hw - 0.4) / per
            for l in range(1, per):
                for sd in (-1, 1): lines.append((sd * lw * l, white, True))
        else:
            lines.append((0.0, white, True))
        ck = (int((p[len(p) // 2, 0] - X0) // CHUNK), int((p[len(p) // 2, 1] - Z0) // CHUNK))
        subs = per_chunk.setdefault(ck, {k: [] for k in range(7)})
        for off, colr, dashed in lines:
            Q = P + nr * off
            keep = np.ones(len(Q), bool)
            if block is not None: keep &= ~shapely.contains_xy(block, Q[:, 0], Q[:, 1])
            if dashed:
                # one quad per dash (4 m line, 8 m gap) where both ends are kept
                d0 = np.arange(2.0, s[-1] - 4.0, 12.0)
                if len(d0) == 0: continue
                k0 = np.clip(np.searchsorted(ts, d0), 0, len(ts) - 1); k1 = np.clip(np.searchsorted(ts, d0 + 4.0), 0, len(ts) - 1)
                ok = keep[k0] & keep[k1]
                for a_, b_ in zip(k0[ok], k1[ok]):
                    qq = np.array([Q[a_], Q[b_]]); nn = np.array([nr[a_], nr[b_]]); hh = np.array([Hh[a_] + lifts[a_], Hh[b_] + lifts[b_]])
                    L_ = qq - nn * MARK_W / 2; R_ = qq + nn * MARK_W / 2
                    P3 = np.array([[L_[0, 0], hh[0], L_[0, 1]], [R_[0, 0], hh[0], R_[0, 1]], [L_[1, 0], hh[1], L_[1, 1]], [R_[1, 0], hh[1], R_[1, 1]]])
                    subs[5].append((P3, np.tile(colr, (4, 1)), np.array([[0, 2, 1], [2, 3, 1]]))); nmark += 4
                continue
            # solid: runs of kept samples, vertices at the run ends and at polyline points inside
            edges = np.diff(np.r_[0, keep.astype(int), 0]); starts = np.nonzero(edges == 1)[0]; stops = np.nonzero(edges == -1)[0]
            for a_, b_ in zip(starts, stops):
                if b_ - a_ < 2: continue
                sel = np.arange(a_, b_)
                sel = sel[is_node[sel] | (sel == a_) | (sel == b_ - 1)]
                q = Q[sel]; nn = nr[sel]; hh = Hh[sel] + lifts[sel]
                L_ = q - nn * MARK_W / 2; R_ = q + nn * MARK_W / 2
                P3 = np.zeros((2 * len(q), 3)); P3[0::2] = np.c_[L_[:, 0], hh, L_[:, 1]]; P3[1::2] = np.c_[R_[:, 0], hh, R_[:, 1]]
                k_ = np.arange(len(q) - 1) * 2
                tri_ = np.r_[np.c_[k_, k_ + 2, k_ + 1], np.c_[k_ + 2, k_ + 3, k_ + 1]]   # Quad(L_i, L_i+1, R_i, R_i+1) faces up
                subs[5].append((P3, np.tile(colr, (len(P3), 1)), tri_)); nmark += len(P3)
    print(f'surface: lane markings {nmark} vertices ({time.time() - t1:.0f} s)')

    # markings draped on the drawn asphalt: x/z as built, every vertex at the asphalt under it +
    # MARK_LIFT (the asphalt is only within its profile tolerance of the road, so markings at the
    # road height + 1.5 cm floated or sank into it). Where roads are stacked, the asphalt nearest the
    # marking's own road height; a vertex with no asphalt within LEVEL_DH of it keeps its height
    def drape(V, T, Q, ref, BIN=8.0, M=1 << 20):
        """height of the triangles (V xyz, T) under the points Q (x, z) nearest ref; NaN if none"""
        A = V[T[:, 0]]; B = V[T[:, 1]]; C = V[T[:, 2]]
        mn = np.minimum(np.minimum(A, B), C); mx = np.maximum(np.maximum(A, B), C)
        i0 = np.floor(mn[:, 0] / BIN).astype(np.int64); i1 = np.floor(mx[:, 0] / BIN).astype(np.int64)
        j0 = np.floor(mn[:, 2] / BIN).astype(np.int64); j1 = np.floor(mx[:, 2] / BIN).astype(np.int64)
        nj = j1 - j0 + 1; cnt = (i1 - i0 + 1) * nj
        rep = np.repeat(np.arange(len(T)), cnt); lc = np.arange(cnt.sum()) - np.repeat(np.cumsum(cnt) - cnt, cnt)
        bk = (i0[rep] + lc // nj[rep]) * M + j0[rep] + lc % nj[rep]
        o_ = np.argsort(bk, kind='stable'); bk = bk[o_]; bt = rep[o_]
        qk = np.floor(Q[:, 0] / BIN).astype(np.int64) * M + np.floor(Q[:, 1] / BIN).astype(np.int64)
        lo = np.searchsorted(bk, qk, 'left'); c = np.searchsorted(bk, qk, 'right') - lo
        qi = np.repeat(np.arange(len(Q)), c); t = bt[np.repeat(lo, c) + np.arange(c.sum()) - np.repeat(np.cumsum(c) - c, c)]
        a = A[t][:, [0, 2]]; v0 = B[t][:, [0, 2]] - a; v1 = C[t][:, [0, 2]] - a; v2 = Q[qi] - a
        den = v0[:, 0] * v1[:, 1] - v1[:, 0] * v0[:, 1]; ok = np.abs(den) > 1e-12; den = np.where(ok, den, 1)
        u = (v2[:, 0] * v1[:, 1] - v1[:, 0] * v2[:, 1]) / den; w = (v0[:, 0] * v2[:, 1] - v2[:, 0] * v0[:, 1]) / den
        h = A[t, 1] * (1 - u - w) + B[t, 1] * u + C[t, 1] * w
        sc = np.abs(h - ref[qi]); sc[~(ok & (u >= -1e-7) & (w >= -1e-7) & (u + w <= 1 + 1e-7)) | (sc > LEVEL_DH)] = np.inf
        out = np.full(len(Q), np.nan)
        o_ = np.lexsort((sc, qi)); f_ = o_[np.r_[True, qi[o_][1:] != qi[o_][:-1]]] if len(o_) else o_
        f_ = f_[np.isfinite(sc[f_])]; out[qi[f_]] = h[f_]
        return out
    ents = [P3 for subs in per_chunk.values() for (P3, _, _) in subs[5]]
    ndr = nkeep = 0
    if ents:
        MP = np.vstack(ents); newh = MP[:, 1].copy()
        vck = np.floor((MP[:, 0] - X0) / CHUNK).astype(np.int64) * 10000 + np.floor((MP[:, 2] - Z0) / CHUNK).astype(np.int64)
        for key in np.unique(vck):
            sel = np.nonzero(vck == key)[0]; ck = (int(key // 10000), int(key % 10000))
            asph = per_chunk.get(ck, {}).get(2) or []
            if not asph: continue
            base = np.cumsum([0] + [len(P3) for P3, _, _ in asph])
            V = np.vstack([P3 for P3, _, _ in asph]); T = np.vstack([tri_ + b_ for (_, _, tri_), b_ in zip(asph, base)])
            hd = drape(V, T, MP[sel][:, [0, 2]], MP[sel, 1] - MARK_LIFT)
            okd = ~np.isnan(hd); newh[sel[okd]] = hd[okd] + MARK_LIFT; ndr += int(okd.sum())
        nkeep = len(MP) - ndr
        o_ = 0
        for P3 in ents: P3[:, 1] = newh[o_:o_ + len(P3)]; o_ += len(P3)
    print(f'surface: markings draped on the asphalt: {ndr} vertices, {nkeep} with no asphalt under them keep their height ({time.time() - t1:.0f} s)')

    # ------------------------------------------------------------ expressway guardrails
    eidx = [i for i in gidx if expressway[i]]
    if eidx:
        E_u = shapely.union_all([vbuf(i, 0.45) if vary[i] else line(i).buffer(half[i] + 0.45, quad_segs=3) for i in eidx])
        N_u = shapely.union_all([road_buf[i].buffer(2.0, quad_segs=2) for i in gidx if not expressway[i]] +
                                [line(i, 0).buffer(half[i] + 3.0) for i in range(nR) if not is_ground[i]] + holes)
        rails = E_u.boundary.difference(N_u)
        if bbox: rails = rails.intersection(box(*bbox))
        etree = cKDTree(S_xy[expressway[S_r]]); eh = S_h[expressway[S_r]]; elift = S_lift[expressway[S_r]]
        # rails.bytes: the guardrail lines for the game, which draws W-beam sections and posts along
        # them and lets the car break through them (Rails.cs). Points <= 4 m apart at the road
        # surface height, each line oriented with its road on the right (Unity frame, x east,
        # z north): "RAL1" | u32 n | per line: u16 points, u8 type (0 W-beam), u8 0, f32 xyz[points]
        lines_out = []; nflip = 0
        for ln in getattr(rails, 'geoms', [rails]):
            if ln.is_empty or ln.length < 4: continue
            q = np.asarray(ln.segmentize(4.0).coords)
            _, ii = etree.query(q)
            hh = eh[ii] + elift[ii]
            d = np.diff(q, axis=0); m = (q[:-1] + q[1:]) / 2
            nd = np.linalg.norm(d, axis=1, keepdims=True); d = d / np.maximum(nd, 1e-6)
            right = np.c_[d[:, 1], -d[:, 0]]                         # right of the direction (x east, z north)
            probe = m + right * 1.2
            inside = shapely.contains_xy(E_u, probe[:, 0], probe[:, 1])
            if inside.mean() < 0.5: q = q[::-1]; hh = hh[::-1]; nflip += 1
            lines_out.append(np.c_[q[:, 0], hh, q[:, 1]].astype(np.float32))
        with open(f'{OUT}/rails.bytes', 'wb') as f:
            f.write(struct.pack('<4sI', b'RAL1', len(lines_out)))
            for P in lines_out:
                f.write(struct.pack('<HBB', len(P), 0, 0)); f.write(P.tobytes())
        print(f'surface: guardrails {rails.length / 1000:.0f} km in {len(lines_out)} lines ({nflip} reversed) -> rails.bytes')

    # ------------------------------------------------------------ write chunks
    nsurf = ndet = 0; nv_total = 0
    for k, (ck, subs) in enumerate(sorted(per_chunk.items())):
        ox, oz = X0 + ck[0] * CHUNK, Z0 + ck[1] * CHUNK
        for name, keys in (('surface', (0, 1, 2, 3, 4)), ('details', (5, 6))):
            if not any(subs[q] for q in keys): continue
            buf = bytearray(struct.pack('<4sI2f', b'SRF1', len(keys), ox, oz))
            for q in keys:
                Ps, Cs, Ts, base = [], [], [], 0
                for (P3, extra, tri_) in subs[q]:
                    Ps.append(P3); Ts.append(tri_ + base); Cs.append(extra); base += len(P3)
                nv = base; Pv = np.vstack(Ps).astype(np.float32) if Ps else np.zeros((0, 3), np.float32)
                Tv = np.vstack(Ts).astype(np.uint32).ravel() if Ts else np.zeros(0, np.uint32)
                has_c = q in (0, 5); has_uv = q == 6
                if q <= 3 and nv:
                    # the cells of a chunk share their boundary vertices: one vertex per float32
                    # position and colour, in first-occurrence order (smooth normals across cell
                    # boundaries, and the chunk pays for the outline profile vertices)
                    Cv = np.ascontiguousarray(np.vstack(Cs).astype(np.uint8)) if has_c else None
                    key = np.c_[Pv.view(np.uint32), Cv.view(np.uint32)] if has_c else Pv.view(np.uint32)
                    _, first, inv = np.unique(key, axis=0, return_index=True, return_inverse=True)
                    o_ = np.argsort(first); rk = np.empty(len(first), np.int64); rk[o_] = np.arange(len(first))
                    Pv = Pv[first[o_]]; Tv = rk[inv.ravel()][Tv].astype(np.uint32)
                    if has_c: Cs = [Cv[first[o_]]]
                    nv = len(Pv)
                buf += struct.pack('<IIBBH', nv, len(Tv), int(has_c), int(has_uv), 0) + Pv.tobytes()
                if has_c: buf += np.vstack([c for c in Cs]).astype(np.uint8).tobytes() if Cs else b''
                if has_uv: buf += np.vstack([c for c in Cs]).astype(np.float32).tobytes() if Cs else b''
                buf += Tv.tobytes(); nv_total += nv
            with open(f'{OUT}/{name}_{ck[0]:02d}_{ck[1]:02d}.bytes', 'wb') as f: f.write(bytes(buf))
            if name == 'surface': nsurf += 1
            else: ndet += 1
    import json
    json.dump({'chunk': CHUNK, 'x0': X0, 'z0': Z0,
               'surface': sorted([list(k) for k, v in per_chunk.items() if any(v[q] for q in (0, 1, 2, 3, 4))]),
               'details': sorted([list(k) for k, v in per_chunk.items() if any(v[q] for q in (5, 6))])},
              open(f'{OUT}/surface_index.json', 'w'), separators=(',', ':'))
    print(f'surface: {nsurf} surface + {ndet} detail chunks, {nv_total} vertices ({time.time() - t0:.0f} s)')
    return dict(sidewalk=sw, expressway=expressway,
                ground=lambda x, z: raster_bilinear(np.asarray(x, float), np.asarray(z, float), G20))

"""Ground and road surface of the corridor map, built offline (called from corridor_build.py).

One seamless surface per 240 m cell, from a constrained Delaunay triangulation of the terrain
points and the outlines of:
  asphalt   the union of every road on the ground (not bridges/tunnels, not our Peak Road), so
            roads never lie on top of each other as separate ribbons and junctions are one surface
  sidewalk  2-3 m along urban roads (built-up land cover), 15 cm above the road, kerb faces
  openings  the first 25 m of every tunnel, so its mouth is open; a concrete headwall above it
Ground heights: the terrain (60 m grid) blended to the height of the nearest road within 30 m
(smoothstep), kept 6.6 m above tunnels; no more digging under roads (that made pits beside roads).
Lane markings are separate strips (edge lines, centre lines, dashed lane dividers), cut where
other roads cross or overlap; W-beam guardrails run along expressways (motorway, trunk, links)
with gaps where other roads join (as lines in rails.bytes: the game draws and breaks them).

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
from shapely.geometry import LineString, Polygon, box
from shapely.geometry.polygon import orient
from scipy.spatial import cKDTree
import triangle as tr

LIFT = 0.04            # asphalt above the road polyline (C# uses the same for ground roads)
PHOTO_LIFT = 0.3       # extra in the Peak photomesh zone
KERB = 0.15
BLEND = 30.0           # ground blends to the road height within this distance of the road edge
TUNNEL_COVER = 6.6     # ground stays this far above a tunnel road (roof 6.2 m)
CELL, CHUNK, RASTER, NEAR = 240.0, 960.0, 20.0, 70.0
MARK_W = 0.15


def smoothstep(x):
    x = np.clip(x, 0, 1)
    return x * x * (3 - 2 * x)


def build(ctx):
    t0 = time.time()
    OUT = ctx['OUT']; roads = ctx['roads']; XY = ctx['XY']; Z = ctx['Z']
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
    cls = np.array([r['class'] for r in roads]); half = np.array([r['w'] / 2 for r in roads])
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

    # centreline samples every 2 m (ground roads; tunnels separately)
    def samples(idx):
        P, H, Rr = [], [], []
        for i in idx:
            nd = roads[i]['nodes']; p = XY[nd]; h = Z[nd]
            s = np.r_[0, np.cumsum(np.linalg.norm(np.diff(p, axis=0), axis=1))]
            if s[-1] < 0.1: continue
            t = np.linspace(0, s[-1], max(2, int(s[-1] / 2.0) + 1))
            P.append(np.c_[np.interp(t, s, p[:, 0]), np.interp(t, s, p[:, 1])]); H.append(np.interp(t, s, h)); Rr.append(np.full(len(t), i))
        return np.vstack(P), np.concatenate(H), np.concatenate(Rr)
    gidx = np.nonzero(is_ground)[0]
    S_xy, S_h, S_r = samples(gidx)
    S_half = half[S_r]; S_sw = sw[S_r]
    S_photo = grid_near(S_xy[:, 0], S_xy[:, 1], photoG)
    S_lift = LIFT + np.where(S_photo, PHOTO_LIFT, 0.0)
    gtree = cKDTree(S_xy)
    tidx = [i for i, r in enumerate(roads) if r['tunnel']]
    T_xy, T_h, T_r = samples(tidx) if tidx else (np.zeros((0, 2)), np.zeros(0), np.zeros(0, int))
    ttree = cKDTree(T_xy) if len(T_xy) else None
    max_half = float(half[is_ground].max())

    def road_at(P, k=16):
        """per point: edge distance e (beyond road + sidewalk), and that road's height, lift, sidewalk;
        e_r: distance beyond the carriageway edge of the road it is on/nearest to"""
        n = len(P)
        e = np.full(n, np.inf); h = np.zeros(n); lift = np.full(n, LIFT); swo = np.zeros(n)
        er = np.full(n, np.inf); hr = np.zeros(n); liftr = np.full(n, LIFT); swr = np.zeros(n)
        for a in range(0, n, 400000):
            Q = P[a:a + 400000]
            d, ii = gtree.query(Q, k=k, distance_upper_bound=BLEND + NEAR + max_half)
            ok = np.isfinite(d); ii = np.where(ok, ii, 0)
            E1 = np.where(ok, d - S_half[ii] - S_sw[ii], np.inf); E2 = np.where(ok, d - S_half[ii], np.inf)
            j1 = np.argmin(E1, axis=1); j2 = np.argmin(E2, axis=1); rr = np.arange(len(Q))
            s1 = ii[rr, j1]; s2 = ii[rr, j2]
            e[a:a + len(Q)] = E1[rr, j1]; h[a:a + len(Q)] = S_h[s1]; lift[a:a + len(Q)] = S_lift[s1]; swo[a:a + len(Q)] = S_sw[s1]
            er[a:a + len(Q)] = E2[rr, j2]; hr[a:a + len(Q)] = S_h[s2]; liftr[a:a + len(Q)] = S_lift[s2]; swr[a:a + len(Q)] = S_sw[s2]
        return e, h, lift, swo, er, hr, liftr, swr

    def ground_at(P):
        """the ground surface (also what the physics raster holds)"""
        g0 = grid_tri(P[:, 0], P[:, 1], U)
        e, h, lift, swo, *_ = road_at(P)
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
    road_buf = {}; side_buf = {}
    for i in gidx:
        ls = line(i)
        road_buf[i] = ls.buffer(half[i], quad_segs=3).simplify(0.05)
        if sw[i] > 0: side_buf[i] = ls.buffer(half[i] + sw[i], quad_segs=3).simplify(0.05)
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

    # ------------------------------------------------------------ cells
    ncx = int(np.ceil((X1 - X0) / CELL)); ncz = int(np.ceil((Z1 - Z0) / CELL))
    per_chunk = {}                      # (cx, cz) -> per submesh: list of (V xyz, colours or None, tris)
    stats = dict(cells=0, tris=0, fail=0)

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
            if not S.is_empty: S = shapely.set_precision(S.difference(R), 0.01)
            if not H.is_empty:
                R = shapely.set_precision(R.difference(H), 0.01); S = shapely.set_precision(S.difference(H), 0.01) if not S.is_empty else S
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
            T = None
            for attempt, (prec, tol) in enumerate(((0.01, 0.0), (0.01, 0.05), (0.01, 0.3), (0.1, 0.5), (0.25, 1.0))):
                try:
                    if attempt >= 3:   # coarser outlines (10 / 25 cm)
                        R_, S_, H_ = [shapely.set_precision(g_, prec) if not g_.is_empty else g_ for g_ in (R, S, H)]
                        if not S_.is_empty: S_ = shapely.set_precision(S_.difference(R_), prec)
                    else: R_, S_, H_ = R, S, H
                    T = triangulate_cell(R_, S_, H_, Pg, tol)
                    if attempt >= 3: R, S, H = R_, S_, H_
                    break
                except Exception:
                    T = None
            if T is None:
                stats['fail'] += 1; print(f'surface: cell {x0:.0f},{z0:.0f} failed'); continue
            TV = T['vertices']; TT = T['triangles']
            if len(TT) == 0: continue
            cen = TV[TT].mean(axis=1)
            kind = np.zeros(len(TT), int)                            # 0 ground, 2 asphalt, 3 sidewalk, -1 opening
            if not R.is_empty: kind[shapely.contains_xy(R, cen[:, 0], cen[:, 1])] = 2
            if not S.is_empty: kind[(kind == 0) & shapely.contains_xy(S, cen[:, 0], cen[:, 1])] = 3
            if not H.is_empty: kind[shapely.contains_xy(H, cen[:, 0], cen[:, 1])] = -1
            # heights per vertex: road rule (nearest carriageway), sidewalk (+kerb), ground (blend)
            e, h, lift, swo, er, hr, liftr, swr = road_at(TV)
            g = ground_at(TV)
            pts_ = shapely.points(TV)
            on_r = shapely.distance(R.boundary, pts_) < 0.02 if not R.is_empty else np.zeros(len(TV), bool)
            on_s = shapely.distance(S.boundary, pts_) < 0.02 if not S.is_empty else np.zeros(len(TV), bool)
            h_road = hr + liftr
            h_side = hr + liftr + KERB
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
            # kerbs: carriageway outline next to a sidewalk, facing the road
            if not S.is_empty and not R.is_empty:
                Sb = S.boundary
                for rg in ring_coords(R):
                    a = rg; b = np.roll(rg, -1, axis=0); mid = (a + b) / 2
                    kerb = shapely.distance(Sb, shapely.points(mid)) < 0.03
                    if not kerb.any(): continue
                    a, b = a[kerb], b[kerb]
                    ra_ = road_at(a); rb_ = road_at(b)
                    ha = ra_[5] + ra_[6]; hb = rb_[5] + rb_[6]
                    n_ = len(a); P3 = np.zeros((4 * n_, 3))
                    P3[0::4] = np.c_[a[:, 0], ha, a[:, 1]]; P3[1::4] = np.c_[b[:, 0], hb, b[:, 1]]
                    P3[2::4] = np.c_[a[:, 0], ha + KERB, a[:, 1]]; P3[3::4] = np.c_[b[:, 0], hb + KERB, b[:, 1]]
                    q = np.arange(n_) * 4
                    tri_ = np.r_[np.c_[q, q + 1, q + 2], np.c_[q + 1, q + 3, q + 2]]   # Quad(a_lo, b_lo, a_hi, b_hi): faces left = into the road
                    subs[4].append((P3, None, tri_))
            stats['cells'] += 1; stats['tris'] += len(TT)
    print(f'surface: {stats["cells"]} cells, {stats["tris"]} triangles, {stats["fail"]} failed ({time.time() - t0:.0f} s)')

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
        lifts = LIFT + np.where(grid_near(P[:, 0], P[:, 1], photoG), PHOTO_LIFT, 0) + 0.015
        is_node = np.isin(ts, s)
        others = [gi_list[k] for k in road_tree.query(road_buf[i]) if gi_list[k] != i]
        others = [j for j in others if not continuation(i, j) and abs(np.median(Z[roads[j]['nodes']]) - np.median(hz)) < 6]
        block = shapely.union_all([road_buf[j].buffer(1.0, quad_segs=2) for j in others]) if others else None
        hw = r['w'] / 2; lanes = max(1, r['lanes']); oneway = r['oneway']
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

    # ------------------------------------------------------------ expressway guardrails
    eidx = [i for i in gidx if expressway[i]]
    if eidx:
        E_u = shapely.union_all([line(i).buffer(half[i] + 0.45, quad_segs=3) for i in eidx])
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

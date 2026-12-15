"""Tiny z-buffer renderer for corridor data previews (terrain, road ribbons, bridge parapets/decks, tunnels, sea).
Renders the road network as the game drew it before the baked surface (road_surface.py): ribbons on the 60 m
terrain, the old bridge parapets and tunnel walls - useful to look at road geometry and heights without Unity.
usage: OUT=<corridor_build output folder> python preview.py <metres along the route>:<name> ...   (PNG into ./)"""
import json, os, struct, sys, numpy as np
OUT = os.environ.get('OUT', 'out')
hg = open(f'{OUT}/heightgrid.bytes', 'rb').read()
rows, cols = struct.unpack_from('<II', hg, 4); gx0, gz0, gst = struct.unpack_from('<3f', hg, 12)
U = np.frombuffer(hg, np.float32, rows * cols, 24).astype(np.float64).reshape(rows, cols)
MK = np.frombuffer(hg, np.uint8, rows * cols, 24 + rows * cols * 4).reshape(rows, cols)
b = open(f'{OUT}/roads.bytes', 'rb').read(); n = struct.unpack_from('<I', b, 4)[0]; o = 8
roads = []
for w in range(n):
    cls, lanes, layer, flags, width, npt = struct.unpack_from('<BBbBfI', b, o); o += 12
    p = np.frombuffer(b, np.float32, npt * 3, o).reshape(-1, 3).astype(np.float64); o += npt * 12
    roads.append((cls, flags, width, p))
R = np.array(json.load(open(f'{OUT}/route_track.json', encoding='utf-8'))['points'])
def sea_level(x, z): return -3.0 - (x * x + z * z) / (2 * 6371000.0)
Uf = U.ravel()
def ground(x, z):
    u = (x - gx0) / gst; v = (z - gz0) / gst
    c = int(np.clip(np.floor(u), 0, cols - 2)); r = int(np.clip(np.floor(v), 0, rows - 2)); fu = u - c; fv = v - r
    a = r * cols + c; n_ = a + cols; e = a + 1; ne = n_ + 1
    return Uf[ne] * (fu + fv - 1) + Uf[n_] * (1 - fu) + Uf[e] * (1 - fv) if fu + fv > 1 else Uf[a] * (1 - fu - fv) + Uf[e] * fu + Uf[n_] * fv
def render(s_at, fname, back=9.0, up=3.2, ahead=30.0, W=640, H=360, fov=60, far=1800):
    i = int(s_at / 2); P = R[i]; T = R[min(len(R) - 1, i + 5)] - R[max(0, i - 5)]; T = T[:2] / np.linalg.norm(T[:2])
    # car height from the nearest road point
    best = None
    for cls, flags, width, p in roads:
        d = np.hypot(p[:, 0] - P[0], p[:, 2] - P[1]); k = np.argmin(d)
        if d[k] < width / 2 + 2 and (best is None or abs(p[k, 1] - P[2]) < abs(best - P[2])): best = p[k, 1]
    cy = best if best is not None else P[2]
    eye = np.array([P[0] - T[0] * back, cy + up, P[1] - T[1] * back]); look = np.array([P[0] + T[0] * ahead, cy + 1.0, P[1] + T[1] * ahead])
    f = look - eye; f /= np.linalg.norm(f); r = np.cross(f, [0, 1, 0]); r /= np.linalg.norm(r); u = np.cross(r, f)
    fl = (H / 2) / np.tan(np.radians(fov / 2))
    img = np.zeros((H, W, 3)); img[:] = [0.74, 0.82, 0.89]; zb = np.full((H, W), np.inf)
    L = np.array([0.45, 0.8, 0.35]); L /= np.linalg.norm(L)
    tris, cols_ = [], []
    def add(a, b_, c, col): tris.append((a, b_, c)); cols_.append(col)
    # terrain around the eye
    c0 = int((eye[0] - far - gx0) / gst); c1 = int((eye[0] + far - gx0) / gst); r0 = int((eye[2] - far - gz0) / gst); r1 = int((eye[2] + far - gz0) / gst)
    for rr in range(max(0, r0), min(rows - 1, r1)):
        for cc in range(max(0, c0), min(cols - 1, c1)):
            A = np.array([gx0 + cc * gst, U[rr, cc], gz0 + rr * gst]); Nn = np.array([A[0], U[rr + 1, cc], A[2] + gst])
            Ee = np.array([A[0] + gst, U[rr, cc + 1], A[2]]); NE = np.array([A[0] + gst, U[rr + 1, cc + 1], A[2] + gst])
            colr = (0.42, 0.5, 0.33) if MK[rr, cc] != 2 else (0.55, 0.35, 0.55)
            add(A, Nn, Ee, colr); add(Nn, NE, Ee, colr)
    # water cells (CorridorWorld.WaterCell)
    def cw(rr, cc):
        if MK[rr, cc] == 1: return True
        x, z = gx0 + cc * gst, gz0 + rr * gst
        return U[rr, cc] >= sea_level(x, z) + 0.3
    for rr in range(max(0, r0), min(rows - 1, r1)):
        for cc in range(max(0, c0), min(cols - 1, c1)):
            cs = [(rr, cc), (rr, cc + 1), (rr + 1, cc), (rr + 1, cc + 1)]
            if all(cw(*k) for k in cs) and any(MK[k] == 1 for k in cs):
                x, z = gx0 + cc * gst, gz0 + rr * gst
                q = [np.array([xx, sea_level(xx, zz) + 0.3, zz]) for xx, zz in ((x, z), (x, z + gst), (x + gst, z), (x + gst, z + gst))]
                add(q[0], q[1], q[2], (0.17, 0.34, 0.4)); add(q[1], q[3], q[2], (0.17, 0.34, 0.4))
    for cls, flags, width, p in roads:
        if np.min(np.hypot(p[:, 0] - eye[0], p[:, 2] - eye[2])) > far: continue
        half = width / 2; lift = 0.15 if flags & 16 else 0.05 + (5 - min(5, cls)) * 0.012
        t = np.gradient(p[:, [0, 2]], axis=0); t /= np.linalg.norm(t, axis=1, keepdims=True) + 1e-9
        rt = np.c_[t[:, 1], np.zeros(len(t)), -t[:, 0]]
        top = p + [0, lift, 0]
        colr = (0.33, 0.33, 0.34) if not flags & 16 else (0.4, 0.4, 0.42)
        for k in range(len(p) - 1):
            l0, r0_, l1, r1_ = top[k] - rt[k] * half, top[k] + rt[k] * half, top[k + 1] - rt[k + 1] * half, top[k + 1] + rt[k + 1] * half
            add(l0, l1, r0_, colr); add(l1, r1_, r0_, colr)
            # edge lines (white) as thin strips, like the atlas
            for sd in (-1, 1):
                e0 = top[k] + rt[k] * sd * (half - 0.4) + [0, 0.01, 0]; e1 = top[k + 1] + rt[k + 1] * sd * (half - 0.4) + [0, 0.01, 0]
                w0 = rt[k] * 0.08; w1 = rt[k + 1] * 0.08
                add(e0 - w0, e1 - w1, e0 + w0, (0.9, 0.9, 0.88)); add(e1 - w1, e1 + w1, e0 + w0, (0.9, 0.9, 0.88))
            if not flags & 19:   # verges on ground roads
                for sd in (-1, 1):
                    i0 = top[k] + rt[k] * sd * half - [0, 0.03, 0]; i1 = top[k + 1] + rt[k + 1] * sd * half - [0, 0.03, 0]
                    o0 = top[k] + rt[k] * sd * (half + 4.5); o1 = top[k + 1] + rt[k + 1] * sd * (half + 4.5)
                    o0[1] = ground(o0[0], o0[2]) - 0.05; o1[1] = ground(o1[0], o1[2]) - 0.05
                    vc = (0.5, 0.56, 0.38)
                    if sd > 0: add(i0, i1, o0, vc); add(i1, o1, o0, vc)
                    else: add(o0, o1, i0, vc); add(o1, i1, i0, vc)
            if flags & 3:
                tun = flags & 2; hw = 6.2 if tun else 1.1
                for sd in (-1, 1):
                    a0 = top[k] + rt[k] * sd * (half + 0.25); a1 = top[k + 1] + rt[k + 1] * sd * (half + 0.25)
                    u0 = a0 + [0, hw, 0]; u1 = a1 + [0, hw, 0]
                    if not tun:   # parapet (0.55 m) + steel rail + deck edge
                        u0 = a0 + [0, 0.55, 0]; u1 = a1 + [0, 0.55, 0]
                        for (x_, y_, z_) in ((a0, a1, u0), (a1, u1, u0)): add(x_, y_, z_, (0.7, 0.69, 0.66)); add(x_, z_, y_, (0.7, 0.69, 0.66))
                        g0 = a0 - rt[k] * sd * 0.06 + [0, 0.62, 0]; g1 = a1 - rt[k + 1] * sd * 0.06 + [0, 0.62, 0]
                        h0 = g0 + [0, 0.36, 0]; h1 = g1 + [0, 0.36, 0]
                        for (x_, y_, z_) in ((g0, g1, h0), (g1, h1, h0)): add(x_, y_, z_, (0.85, 0.86, 0.9)); add(x_, z_, y_, (0.85, 0.86, 0.9))
                        d0 = a0 - [0, 1.1, 0]; d1 = a1 - [0, 1.1, 0]
                        for (x_, y_, z_) in ((d0, d1, a0), (d1, a1, a0)): add(x_, y_, z_, (0.6, 0.6, 0.57)); add(x_, z_, y_, (0.6, 0.6, 0.57))
                    elif sd > 0:  # inside of the right wall faces left
                        add(a0, a1, u0, (0.46, 0.46, 0.44)); add(a1, u1, u0, (0.46, 0.46, 0.44))
                    else:
                        add(a1, a0, u1, (0.46, 0.46, 0.44)); add(a0, u0, u1, (0.46, 0.46, 0.44))
                if flags & 2:   # roof facing down
                    c0_ = top[k] + [0, 6.2, 0]; c1_ = top[k + 1] + [0, 6.2, 0]
                    A_, B_, C_, D_ = c0_ + rt[k] * half, c1_ + rt[k + 1] * half, c0_ - rt[k] * half, c1_ - rt[k + 1] * half
                    add(A_, B_, C_, (0.4, 0.4, 0.38)); add(B_, D_, C_, (0.4, 0.4, 0.38))
    # car box
    cp = np.array([P[0], cy, P[1]]); cr = np.array([T[1], 0, -T[0]]); cf = np.array([T[0], 0, T[1]])
    for (a, b_, c) in [((-1,-1),(1,-1),(-1,1)), ((1,-1),(1,1),(-1,1))]:
        q = lambda s: cp + cr * s[0] * 1.0 + cf * s[1] * 2.4 + [0, 1.2, 0]
        add(q(a), q(b_), q(c), (0.9, 0.3, 0.1))
    tri = np.array(tris); colr = np.array(cols_)
    nrm0 = np.cross(tri[:, 1] - tri[:, 0], tri[:, 2] - tri[:, 0])
    front = (nrm0 * (eye - tri[:, 0])).sum(1) > 0          # backface culling as in Unity
    tri, colr = tri[front], colr[front]
    # clip against the near plane (z = 0.3): split triangles crossing it
    V = tri - eye; zc0 = V @ f
    out_t, out_c = [], []
    for k in range(len(tri)):
        z_ = zc0[k]
        if (z_ > 0.3).all(): out_t.append(tri[k]); out_c.append(colr[k]); continue
        if (z_ <= 0.3).all(): continue
        poly = []
        for j in range(3):
            A_, B_ = tri[k][j], tri[k][(j + 1) % 3]; zA, zB = z_[j], z_[(j + 1) % 3]
            if zA > 0.3: poly.append(A_)
            if (zA > 0.3) != (zB > 0.3):
                t_ = (0.3 - zA) / (zB - zA); poly.append(A_ + (B_ - A_) * t_)
        for j in range(1, len(poly) - 1): out_t.append(np.array([poly[0], poly[j], poly[j + 1]])); out_c.append(colr[k])
    tri = np.array(out_t); colr = np.array(out_c)
    V = tri - eye; xc = V @ r; yc = V @ u; zc = V @ f
    keep = (zc < far).any(1)
    tri, colr, xc, yc, zc = tri[keep], colr[keep], xc[keep], yc[keep], zc[keep]
    sx = W / 2 + fl * xc / zc; sy = H / 2 - fl * yc / zc
    nrm = np.cross(tri[:, 1] - tri[:, 0], tri[:, 2] - tri[:, 0]); nrm /= np.linalg.norm(nrm, axis=1, keepdims=True) + 1e-9
    shade = 0.45 + 0.55 * np.abs(nrm @ L)
    for k in range(len(tri)):
        x0_, x1_ = int(max(0, np.floor(sx[k].min()))), int(min(W - 1, np.ceil(sx[k].max())))
        y0_, y1_ = int(max(0, np.floor(sy[k].min()))), int(min(H - 1, np.ceil(sy[k].max())))
        if x1_ < x0_ or y1_ < y0_: continue
        X, Y = np.meshgrid(np.arange(x0_, x1_ + 1) + 0.5, np.arange(y0_, y1_ + 1) + 0.5)
        (ax, bx, cx), (ay, by, cy_) = sx[k], sy[k]
        den = (by - cy_) * (ax - cx) + (cx - bx) * (ay - cy_)
        if abs(den) < 1e-9: continue
        w0 = ((by - cy_) * (X - cx) + (cx - bx) * (Y - cy_)) / den; w1 = ((cy_ - ay) * (X - cx) + (ax - cx) * (Y - cy_)) / den; w2 = 1 - w0 - w1
        m = (w0 >= 0) & (w1 >= 0) & (w2 >= 0)
        if not m.any(): continue
        iz = w0 / zc[k, 0] + w1 / zc[k, 1] + w2 / zc[k, 2]; z = 1 / iz
        sub = zb[y0_:y1_ + 1, x0_:x1_ + 1]; upd = m & (z < sub)
        sub[upd] = z[upd]
        fog = np.clip((z[upd] - 400) / (far - 400), 0, 1)[:, None]
        img[y0_:y1_ + 1, x0_:x1_ + 1][upd] = (np.array(colr[k]) * shade[k]) * (1 - fog) + np.array([0.74, 0.82, 0.89]) * fog
    import matplotlib; matplotlib.use('Agg'); import matplotlib.pyplot as plt
    plt.imsave(fname, np.clip(img, 0, 1))
    return fname
if __name__ == '__main__':
    for s_at, nm in [(float(a), b) for a, b in (x.split(':') for x in sys.argv[1:])]:
        print(render(s_at, f'{nm}.png'))

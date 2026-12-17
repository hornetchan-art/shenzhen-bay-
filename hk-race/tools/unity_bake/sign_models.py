"""Model the road-sign structures (posts, cantilevers, gantries) in Blender and export SGM1.

Galvanised steel only (no UVs): round tubes, base plates with 4 nuts, caps, flanges, gusset
plates, truss chords and diagonals, built procedurally with bmesh. Run inside Blender 5.2:
  blender -b --factory-startup -t 4 --python sign_models.py -- OUT
Outputs (OUT):
  sign_models.bytes        SGM1 (install gzip -9 -n as Assets/PeakRoad/Resources/Corridor/)
  sign_models.json         per model: name, mount, legs, span, height, mountY0/1, mountX, tris
  sign_models_preview.png  every model in a row (Cycles CPU, 16 samples, sun + sky)
SGM1 (little-endian): "SGM1" u32 nModels; per model: u8 nameLen, name; u8 mount (0 post,
1 cantilever, 2 gantry); u8 nLegs; u16 0; f32 span, height, mountY0, mountY1, mountX;
nLegs x (f32 x, z, radius); u32 nv, u32 ni; f32 pos[3 nv]; f32 nrm[3 nv]; u32 idx[ni].
Local frame (Unity): origin at the foot (posts, cantilevers: on the pole axis; gantries: midway
between the legs at the reference height, legs reaching 3 m below it); +y up, +z = travel
direction (panels face -z), +x = right of travel; triangles clockwise seen from outside.
Modelled in Blender's Z-up frame: Unity x = Blender x, y = Blender z, z = Blender y.
mountY0/mountY1: the steel the panels are fixed to, above the foot (posts: lowest panel bottom
.. post top; cantilevers and gantries: lower .. upper chord centre). mountX: cantilever arm tip.
"""
import bpy, bmesh, json, math, os, struct, sys
from mathutils import Matrix, Vector

argv = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
OUT = argv[0] if argv else 'sign_models'
os.makedirs(OUT, exist_ok=True)

# ---------------------------------------------------------------- primitives (Blender frame)
def _new_faces(bm, verts):
    return {f for v in verts for f in v.link_faces}

def tube(bm, p0, p1, r0, r1=None, seg=12, cap0=False, cap1=False):
    """round tube p0 -> p1 (radius r0 at p0, r1 at p1), smooth sides, optional flat caps"""
    r1 = r0 if r1 is None else r1
    p0, p1 = Vector(p0), Vector(p1)
    d = p1 - p0
    rot = d.normalized().to_track_quat('Z', 'Y').to_matrix().to_4x4()
    M = Matrix.Translation((p0 + p1) / 2) @ rot
    vs = bmesh.ops.create_cone(bm, cap_ends=True, cap_tris=False, segments=seg, radius1=r0,
                               radius2=r1, depth=d.length, matrix=M)['verts']
    kill = []
    ax = d.normalized()
    for f in _new_faces(bm, vs):
        if len(f.verts) == 4:
            f.smooth = True
        else:
            f.smooth = False
            end1 = f.normal.dot(ax) > 0
            if (end1 and not cap1) or (not end1 and not cap0):
                kill.append(f)
    bmesh.ops.delete(bm, geom=kill, context='FACES_ONLY')

def prism(bm, c, r, h, seg=6, rot=0.0):
    """flat-shaded n-sided prism standing on c (nuts), top cap only"""
    M = Matrix.Translation(Vector(c) + Vector((0, 0, h / 2))) @ Matrix.Rotation(rot, 4, 'Z')
    vs = bmesh.ops.create_cone(bm, cap_ends=True, cap_tris=False, segments=seg, radius1=r,
                               radius2=r, depth=h, matrix=M)['verts']
    kill = []
    for f in _new_faces(bm, vs):
        f.smooth = False
        if len(f.verts) > 4 and f.normal.z < 0:
            kill.append(f)
    bmesh.ops.delete(bm, geom=kill, context='FACES_ONLY')

def box(bm, c, size, skip=()):
    """flat-shaded box centred at c with size (sx, sy, sz); skip: face normals to drop ('-z', ...)"""
    M = Matrix.Translation(Vector(c)) @ Matrix.Diagonal((size[0], size[1], size[2], 1))
    vs = bmesh.ops.create_cube(bm, size=1.0, matrix=M)['verts']
    kill = []
    for f in _new_faces(bm, vs):
        f.smooth = False
        n = f.normal
        for s in skip:
            axis = 'xyz'.index(s[1]); sign = -1 if s[0] == '-' else 1
            if n[axis] * sign > 0.9:
                kill.append(f)
    bmesh.ops.delete(bm, geom=kill, context='FACES_ONLY')

def gusset(bm, ang, r_in, length, height, t, z0=0.0, cx=0.0, cy=0.0):
    """triangular stiffener plate at a pole foot (cx, cy): radial direction ang, from r_in out"""
    c, s = math.cos(ang), math.sin(ang)
    u = Vector((c, s, 0)); w = Vector((-s, c, 0)) * (t / 2)
    o = Vector((cx, cy, z0))
    pts = [o + u * r_in, o + u * (r_in + length), o + u * r_in + Vector((0, 0, height))]
    a = [bm.verts.new(p - w) for p in pts]
    b = [bm.verts.new(p + w) for p in pts]
    # the bottom (on the plate) and the inner edge (on the pole) are hidden: not built
    for vs, out in (((a[0], a[1], a[2]), -w), ((b[0], b[1], b[2]), w),
                    ((a[1], a[2], b[2], b[1]), u * height + Vector((0, 0, length)))):
        f = bm.faces.new(vs)
        f.smooth = False
        f.normal_update()
        if f.normal.dot(out) < 0:
            f.normal_flip()

# ---------------------------------------------------------------- models
MODELS = []   # dicts: name, mount, legs, span, height, mountY0, mountY1, mountX, bm, budget

def finish(name, mount, legs, span, height, my0, my1, mx, bm, budget):
    MODELS.append(dict(name=name, mount=mount, legs=legs, span=span, height=height, mountY0=my0,
                       mountY1=my1, mountX=mx, bm=bm, budget=budget))

def make_post(name, d, h, plate, budget, seg):
    bm = bmesh.new()
    r = d / 2
    pt = 0.012 if d < 0.1 else 0.016
    tube(bm, (0, 0, pt), (0, 0, h), r, seg=seg)
    # pressed cap: a short wider cylinder and a low dome ring
    tube(bm, (0, 0, h - 0.035), (0, 0, h + 0.01), r * 1.12, seg=seg, cap0=True, cap1=True)
    box(bm, (0, 0, pt / 2), (plate, plate, pt), skip=('-z',))
    k = plate / 2 - 0.035
    for sx in (-1, 1):
        for sy in (-1, 1):
            prism(bm, (sx * k, sy * k, pt), 0.017, 0.016, 6)
    # welded collar at the foot
    tube(bm, (0, 0, pt), (0, 0, pt + 0.05), r * 1.25, r * 1.05, seg=seg, cap1=True)
    finish(name, 0, [(0.0, 0.0, max(r, plate / 2))], 0.0, h + 0.01, 2.0, h, 0.0, bm, budget)

# deck variant (_deck): the pole stands in a bridge barrier (0.25 m wide at its top, 0.85 m high,
# CorridorWorld.LoadRoads), which the Ø325 pole and its 0.75 m base plate would overhang. It gets
# a plinth instead: a 0.42 m (across) x 0.60 m (along) block, 1.0 m high, the pole on top with
# its plate and nuts; the plinth's inner face stands 0.085 m proud of the barrier face
PLINTH_W, PLINTH_L, PLINTH_H = 0.42, 0.60, 1.0

def make_cantilever(reach, side, deck=False):
    """side -1: arm reaches -x (_L), +1: +x (_R); tapered Ø325 pole 8.2 m, 2-chord truss arm"""
    name = f'cantilever_{reach}_{"L" if side < 0 else "R"}' + ('_deck' if deck else '')
    bm = bmesh.new()
    H, r0, r1 = 8.2, 0.1625, 0.11
    plate, pt = (0.40, 0.03) if deck else (0.75, 0.03)
    z0 = PLINTH_H if deck else 0.0             # top of the plinth: the pole's base plate
    if deck:
        box(bm, (0, 0, PLINTH_H / 2), (PLINTH_W, PLINTH_L, PLINTH_H), skip=('-z',))
    tube(bm, (0, 0, z0 + pt), (0, 0, H), r0, r1, seg=16)
    tube(bm, (0, 0, H - 0.04), (0, 0, H + 0.02), r1 * 1.12, seg=16, cap0=True, cap1=True)
    box(bm, (0, 0, z0 + pt / 2), (plate, plate, pt), skip=('-z',))
    k = plate / 2 - (0.05 if deck else 0.09)
    for sx in (-1, 1):
        for sy in (-1, 1):
            prism(bm, (sx * k, sy * k, z0 + pt), 0.03 if deck else 0.04, 0.036, 6)
            tube(bm, (sx * k, sy * k, z0 + pt + 0.036), (sx * k, sy * k, z0 + pt + 0.075), 0.019, seg=6, cap1=True)
    for i in range(4):
        gusset(bm, math.pi / 2 * i, r0 * 0.97, 0.17 if not deck else 0.03, 0.32, 0.016, z0 + pt)
    # arm: two chords (Ø140) in the x-z plane at the pole axis, verticals and diagonals (Ø60)
    yl, yu, rc, rw = 6.0, 7.2, 0.07, 0.03
    def pole_r(z): return r0 + (r1 - r0) * z / H
    x0 = side * (pole_r(yl) + 0.03)
    xt = side * reach
    for z in (yl, yu):
        tube(bm, (x0, 0, z), (xt, 0, z), rc, seg=12, cap1=True)
        # flange plate welded on the pole and the arm's end plate
        box(bm, (side * (pole_r(z) + 0.015), 0, z), (0.03, 0.34, 0.34))
    bays = max(3, round((reach - abs(x0)) / 1.2))
    xs = [x0 + (xt - x0) * i / bays for i in range(bays + 1)]
    xs[0] = x0 + side * 0.12; xs[-1] = xt - side * 0.06
    for i, x in enumerate(xs):
        tube(bm, (x, 0, yl + rc * 0.6), (x, 0, yu - rc * 0.6), rw, seg=12)
        if i < bays:
            a, b = (yl, yu) if i % 2 == 0 else (yu, yl)
            tube(bm, (x, 0, a + (rc * 0.6 if a < b else -rc * 0.6)),
                 (xs[i + 1], 0, b + (-rc * 0.6 if a < b else rc * 0.6)), rw, seg=12)
    finish(name, 1, [(0.0, 0.0, PLINTH_W / 2 if deck else plate / 2)], float(reach), H + 0.02, yl, yu, float(xt), bm, 2000)

def make_gantry(span):
    """two Ø400 legs (3 m below the reference) + 4-chord box truss, beam bottom 5.3 m"""
    bm = bmesh.new()
    rl, rc, rw = 0.2, 0.07, 0.03
    yb = 5.3 + rc                    # lower chord centre (beam bottom 5.3 m)
    yt = yb + 1.3                    # upper chord centre
    wz = 0.45                        # chords at y = +-wz (Blender y = Unity z)
    foot = -3.0
    plate, pt = 0.9, 0.035
    top = yt + rc + 0.25
    xl = span / 2
    for sx in (-1, 1):
        x = sx * xl
        tube(bm, (x, 0, foot + pt), (x, 0, top), rl, seg=16)
        tube(bm, (x, 0, top - 0.04), (x, 0, top + 0.02), rl * 1.1, seg=16, cap0=True, cap1=True)
        box(bm, (x, 0, foot + pt / 2), (plate, plate, pt), skip=('-z',))
        k = plate / 2 - 0.1
        for gx in (-1, 1):
            for gy in (-1, 1):
                prism(bm, (x + gx * k, gy * k, foot + pt), 0.045, 0.04, 6)
        for i in range(4):
            gusset(bm, math.pi / 2 * i, rl * 0.97, 0.2, 0.38, 0.018, foot + pt, x, 0.0)
        # end plate of the beam bolted to the leg
        box(bm, (x - sx * (rl + 0.02), 0, (yb + yt) / 2), (0.04, 2 * wz + 0.3, yt - yb + 2 * rc))
    xe = xl - rl - 0.04
    for z in (yb, yt):
        for y in (-wz, wz):
            tube(bm, (-xe, y, z), (xe, y, z), rc, seg=12)
    bays = max(4, round(2 * xe / 1.5))
    xs = [-xe + 2 * xe * i / bays for i in range(bays + 1)]
    xs[0] += 0.08; xs[-1] -= 0.08
    e = rc * 0.6
    web = []
    for i, x in enumerate(xs):
        for y in (-wz, wz):                                   # verticals, front and back
            web.append(((x, y, yb + e), (x, y, yt - e)))
        for z in (yb, yt):                                    # cross members, bottom and top
            web.append(((x, -wz + e, z), (x, wz - e, z)))
        if i < bays:
            xn = xs[i + 1]
            flip = i % 2 == 1
            for y in (-wz, wz):                               # front/back diagonals
                a, b = (yb + e, yt - e) if not flip else (yt - e, yb + e)
                web.append(((x, y, a), (xn, y, b)))
            for z in (yb, yt):                                # bottom/top diagonals
                a, b = (-wz + e, wz - e) if not flip else (wz - e, -wz + e)
                web.append(((x, a, z), (xn, b, z)))
    seg_w = 8
    fixed = 4 * 24 + 2 * (32 + 46) + 2 * (10 + 4 * 16 + 4 * 8 + 12)
    while fixed + len(web) * 2 * seg_w > 3900 and seg_w > 6:
        seg_w -= 1
    for a, b in web:
        tube(bm, a, b, rw, seg=seg_w)
    finish(f'gantry_{span}', 2, [(-xl, 0.0, plate / 2), (xl, 0.0, plate / 2)], float(span), top + 0.02,
           yb, yt, 0.0, bm, 4000)

make_post('post_76', 0.076, 3.8, 0.25, 200, 12)
make_post('post_114', 0.114, 6.0, 0.32, 250, 16)
for reach in (6, 9):
    for side in (-1, 1):
        make_cantilever(reach, side)
for span in (14, 18, 22, 26, 30, 36):
    make_gantry(span)
for reach in (6, 9):           # appended, so the indices of the models above stay
    for side in (-1, 1):
        make_cantilever(reach, side, deck=True)

# ---------------------------------------------------------------- export
def export(m):
    bm = m['bm']
    bmesh.ops.triangulate(bm, faces=bm.faces[:])
    me = bpy.data.meshes.new(m['name'])
    bm.to_mesh(me)
    me.update()
    cn = me.corner_normals
    verts, index, pos, nrm, idx = me.vertices, {}, [], [], []
    for poly in me.polygons:
        assert poly.loop_total == 3
        tri = []
        for li in range(poly.loop_start, poly.loop_start + 3):
            co = verts[me.loops[li].vertex_index].co
            n = cn[li].vector
            p = (co.x, co.z, co.y); q = (n.x, n.z, n.y)         # Blender Z-up -> Unity Y-up
            key = (round(p[0], 5), round(p[1], 5), round(p[2], 5), round(q[0], 3), round(q[1], 3), round(q[2], 3))
            k = index.get(key)
            if k is None:
                k = index[key] = len(pos); pos.append(p); nrm.append(q)
            tri.append(k)
        idx += (tri[0], tri[2], tri[1])         # reversed: clockwise from outside in Unity
    m['mesh'] = me
    return pos, nrm, idx

blob = bytearray(b'SGM1' + struct.pack('<I', len(MODELS)))
meta = []
for m in MODELS:
    pos, nrm, idx = export(m)
    nb = m['name'].encode()
    blob += struct.pack('<B', len(nb)) + nb
    blob += struct.pack('<BBH', m['mount'], len(m['legs']), 0)
    blob += struct.pack('<5f', m['span'], m['height'], m['mountY0'], m['mountY1'], m['mountX'])
    for lx, lz, lr in m['legs']:
        blob += struct.pack('<3f', lx, lz, lr)
    blob += struct.pack('<II', len(pos), len(idx))
    blob += struct.pack(f'<{3 * len(pos)}f', *[c for p in pos for c in p])
    blob += struct.pack(f'<{3 * len(nrm)}f', *[c for n in nrm for c in n])
    blob += struct.pack(f'<{len(idx)}I', *idx)
    meta.append(dict(name=m['name'], mount=['post', 'cantilever', 'gantry'][m['mount']],
                     legs=[[round(a, 4) for a in l] for l in m['legs']], span=m['span'],
                     height=round(m['height'], 4), mountY0=round(m['mountY0'], 4),
                     mountY1=round(m['mountY1'], 4), mountX=m['mountX'], tris=len(idx) // 3,
                     verts=len(pos), budget=m['budget']))
with open(os.path.join(OUT, 'sign_models.bytes'), 'wb') as f:
    f.write(blob)
with open(os.path.join(OUT, 'sign_models.json'), 'w') as f:
    json.dump({'models': meta}, f, indent=1)

# ---------------------------------------------------------------- re-read and check
def check(path):
    b = open(path, 'rb').read()
    assert b[:4] == b'SGM1'
    n, = struct.unpack_from('<I', b, 4); o = 8
    assert n == len(MODELS) == 16, n
    out = []
    for i in range(n):
        ln = b[o]; o += 1
        name = b[o:o + ln].decode(); o += ln
        mount, nl, z = struct.unpack_from('<BBH', b, o); o += 4
        span, height, my0, my1, mx = struct.unpack_from('<5f', b, o); o += 20
        legs = [struct.unpack_from('<3f', b, o + 12 * k) for k in range(nl)]; o += 12 * nl
        nv, ni = struct.unpack_from('<II', b, o); o += 8
        P = struct.unpack_from(f'<{3 * nv}f', b, o); o += 12 * nv
        N = struct.unpack_from(f'<{3 * nv}f', b, o); o += 12 * nv
        I = struct.unpack_from(f'<{ni}I', b, o); o += 4 * ni
        m = MODELS[i]
        assert name == m['name'] and mount == m['mount'] and nl == len(m['legs']) and z == 0, name
        assert ni % 3 == 0 and max(I) < nv and ni // 3 <= m['budget'], (name, ni // 3, m['budget'])
        ys = P[1::3]
        assert abs(max(ys) - height) < 0.05, (name, max(ys), height)
        # winding: Unity cross(b - a, c - a) of a clockwise front face points along the normals
        good = 0
        for t in range(0, ni, 3):
            a, bb, c = I[t], I[t + 1], I[t + 2]
            A_ = Vector(P[3 * a:3 * a + 3]); B_ = Vector(P[3 * bb:3 * bb + 3]); C_ = Vector(P[3 * c:3 * c + 3])
            nn = Vector(N[3 * a:3 * a + 3]) + Vector(N[3 * bb:3 * bb + 3]) + Vector(N[3 * c:3 * c + 3])
            good += (B_ - A_).cross(C_ - A_).dot(nn) > 0
        assert good >= 0.99 * ni // 3, (name, good, ni // 3)
        if mount == 1:
            xs = P[0::3]
            tip = min(xs) if mx < 0 else max(xs)
            assert abs(tip - mx) < 0.1 and (mx < 0) == ('_L' in name), (name, tip, mx)
        if mount == 2:
            low = min(P[1 + 3 * k] for k in range(nv) if P[1 + 3 * k] > 1 and abs(P[3 * k]) < span / 2 - 0.19)
            assert abs(low - 5.3) < 0.01 and abs(min(ys) + 3.0) < 0.01, (name, low, min(ys))
        out.append((name, ni // 3))
    assert o == len(b)
    return out

try:
    res = check(os.path.join(OUT, 'sign_models.bytes'))
except AssertionError:
    import traceback; traceback.print_exc()
    sys.exit(1)            # Blender's own exit code stays 0 on a script error
print('models ok: ' + ', '.join(f'{n} {t}' for n, t in res), flush=True)

# ---------------------------------------------------------------- preview
sc = bpy.context.scene
for o in list(sc.objects):
    bpy.data.objects.remove(o, do_unlink=True)
mat = bpy.data.materials.new('galvanised'); mat.use_nodes = True
bsdf = mat.node_tree.nodes['Principled BSDF']
bsdf.inputs['Base Color'].default_value = (0.56, 0.58, 0.6, 1)
bsdf.inputs['Metallic'].default_value = 0.85
bsdf.inputs['Roughness'].default_value = 0.42
x = 0.0
for m in MODELS:
    lo = min(l[0] for l in m['legs']) - m['legs'][0][2]
    if m['mount'] == 1:
        lo = min(lo, m['mountX'])
    hi = max(max(l[0] for l in m['legs']) + m['legs'][0][2], m['mountX'])
    ob = bpy.data.objects.new(m['name'], m['mesh'])
    m['mesh'].materials.append(mat)
    sc.collection.objects.link(ob)
    x += -lo + 1.5
    ob.location = (x, 0, 0)
    x += hi + 1.5
width = x
gm = bpy.data.meshes.new('ground')
gm.from_pydata([(-5, -30, 0), (width + 5, -30, 0), (width + 5, 30, 0), (-5, 30, 0)], [], [(0, 1, 2, 3)])
g = bpy.data.objects.new('ground', gm); sc.collection.objects.link(g)
gmat = bpy.data.materials.new('ground'); gmat.use_nodes = True
gmat.node_tree.nodes['Principled BSDF'].inputs['Base Color'].default_value = (0.18, 0.18, 0.17, 1)
gm.materials.append(gmat)
world = bpy.data.worlds.new('sky'); sc.world = world; world.use_nodes = True
nt = world.node_tree
bg = nt.nodes.get('Background') or nt.nodes.new('ShaderNodeBackground')
sky = nt.nodes.new('ShaderNodeTexSky')
for t in ('MULTIPLE_SCATTERING', 'SINGLE_SCATTERING', 'NISHITA', 'HOSEK_WILKIE'):
    try:
        sky.sky_type = t; break
    except TypeError:
        pass
try:
    sky.sun_elevation = math.radians(35); sky.sun_rotation = math.radians(200)
except AttributeError:
    pass
nt.links.new(sky.outputs[0], bg.inputs[0]); bg.inputs[1].default_value = 0.12
wo = nt.nodes.get('World Output') or nt.nodes.new('ShaderNodeOutputWorld')
nt.links.new(bg.outputs[0], wo.inputs[0])
sun_d = bpy.data.lights.new('sun', 'SUN'); sun_d.energy = 2.0; sun_d.angle = math.radians(1)
sun = bpy.data.objects.new('sun', sun_d); sc.collection.objects.link(sun)
sun.rotation_euler = (math.radians(55), 0, math.radians(-30))
cam_d = bpy.data.cameras.new('cam'); cam_d.type = 'ORTHO'; cam_d.ortho_scale = width + 4
cam = bpy.data.objects.new('cam', cam_d); sc.collection.objects.link(cam); sc.camera = cam
# looking along +y (the travel direction, as a driver sees the panels), a little from above
cam.rotation_euler = (math.radians(84), 0, math.radians(-6))
cam.location = (width / 2 - 120 * math.tan(math.radians(6)), -120, 4.8 + 120 * math.tan(math.radians(6)))
sc.render.engine = 'CYCLES'; sc.cycles.device = 'CPU'; sc.cycles.samples = 16; sc.cycles.use_denoising = True
sc.render.resolution_x = 9600; sc.render.resolution_y = int(9600 * 13.0 / (width + 4))
sc.render.resolution_percentage = 100
sc.view_settings.exposure = -1.0
sc.render.image_settings.file_format = 'PNG'
sc.render.filepath = os.path.join(OUT, 'sign_models_preview.png')
bpy.ops.render.render(write_still=True)
print('preview', sc.render.filepath, sc.render.resolution_x, 'x', sc.render.resolution_y, flush=True)

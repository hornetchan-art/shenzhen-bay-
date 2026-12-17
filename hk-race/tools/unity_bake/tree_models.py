"""Make the randomized mobile tree models of the HD tree pipeline (Blender 5.3, Cycles CPU).

From the CC0 Poly Haven trees (downloaded by tree_fetch.py) this builds 24 variants in TRM1
order: slot 0 island_tree_01 x10, slot 1 island_tree_02 x2, slot 2 island_tree_03 x2,
slot 3 jacaranda_tree x10. Per variant (seed = 1000 * slot + k; k = 0 keeps the file's own
values): the geometry-nodes leaf scatter is re-seeded, each leaf-cluster instance becomes one
textured card (thinned to the card budget), the trunk/branch mesh loses its small loose parts
and is decimated to the trunk budget, the crown is scaled/leaned/mirrored, and the light of a
soft gradient sky is baked by Cycles into a vertex colour (no lighting maths at run time).

Outputs in <out>: sprites/*.png (leaf sprites, 1024 px), bark/*.png, parts.json (slice ->
file), variants/<asset>_<k>.blend (emission materials: albedo x light) + .npz + .json,
models.json, tree_models.trm (raw TRM1, see tree_pack.py for the reader), preview/<name>.png
and preview/contact.png (all variants plus each species' Poly Haven LOD1 for reference).
Run: blender --background --factory-startup --python tree_models.py -- <src> <out> [--only <asset>]
"""
import bmesh, bpy, json, math, os, random, struct, sys
import numpy as np
from mathutils import Matrix, Vector

argv = sys.argv[sys.argv.index('--') + 1:]
SRC, OUT = os.path.abspath(argv[0]), os.path.abspath(argv[1])
ONLY = argv[argv.index('--only') + 1] if '--only' in argv else None

# asset, slot, variants, card budget, trunk budget (triangles)
SPECIES = [
    ('island_tree_01', 0, 10, 900, 1000),
    ('island_tree_02', 1, 2, 700, 800),
    ('island_tree_03', 2, 2, 700, 800),
    ('jacaranda_tree', 3, 10, 1400, 2400),
]
LIGHT_SCALE = 1.0          # baked light: light / p95(leaf vertices, per channel) * LIGHT_SCALE, clamped
LIGHT_MIN = 0.25
# Calibrated against the legacy atlas with tree_pack.py's colour/coverage ratios (0.9-1.1):
# leaf card side factor, and a linear RGB gain on each species' leaf sprites (the baked light
# must stay <= 1, so the brightness headroom is in the sprites).
CARD_FILL = {'island_tree_01': 1.28, 'island_tree_02': 1.42, 'island_tree_03': 0.7, 'jacaranda_tree': 2.25}
SPRITE_GAIN = {'island_tree_01': (3.45, 3.3, 2.8), 'island_tree_02': (1.6, 1.67, 2.4),
               'island_tree_03': (2.3, 2.9, 2.0), 'jacaranda_tree': (1.9, 1.8, 2.15)}
LOOSE_MIN = 0.5            # loose trunk/branch parts with a smaller bounding-box diagonal go
BRANCH_MIN_RADIUS = {'jacaranda_tree': 0.07}   # m; thinner branch tubes go (the leaf cards cover them)
SPRAY_DISC = 1.2           # jacaranda sprite: 5 leaves within a disc of this diameter (m)
SPRAY_LEAVES = 5
SPRITE_PX, SPRITE_SAMPLES = 1024, 64
BAKE_SAMPLES = 64
PREVIEW_PX, PREVIEW_SAMPLES = 512, 24
SKY = [(0.0, (0.30, 0.29, 0.25)), (0.5, (0.80, 0.84, 0.90)), (1.0, (0.92, 0.95, 1.00))]  # z = -1, 0, 1
TRM_SLICES, TRM_VIEWS, TRM_TILE = 20, 8, 512

for d in ('sprites', 'bark', 'variants', 'preview'):
    os.makedirs(os.path.join(OUT, d), exist_ok=True)


def cycles(sc, samples):
    sc.render.engine = 'CYCLES'
    sc.cycles.device = 'CPU'
    sc.cycles.samples = samples
    sc.render.threads_mode = 'FIXED'
    sc.render.threads = 4
    sc.view_settings.view_transform = 'Standard'
    sc.view_settings.look = 'None'
    sc.render.image_settings.file_format = 'PNG'
    sc.render.image_settings.color_mode = 'RGBA'
    sc.render.resolution_percentage = 100


def sky_world(sc):
    w = bpy.data.worlds.new('sky')
    sc.world = w
    nt = w.node_tree
    for n in list(nt.nodes): nt.nodes.remove(n)
    tc = nt.nodes.new('ShaderNodeTexCoord')
    sep = nt.nodes.new('ShaderNodeSeparateXYZ')
    mr = nt.nodes.new('ShaderNodeMapRange')
    mr.inputs['From Min'].default_value = -1.0
    mr.inputs['From Max'].default_value = 1.0
    ramp = nt.nodes.new('ShaderNodeValToRGB')
    els = ramp.color_ramp.elements
    els[0].position, els[0].color = SKY[0][0], (*SKY[0][1], 1)
    els[1].position, els[1].color = SKY[2][0], (*SKY[2][1], 1)
    e = els.new(SKY[1][0]); e.color = (*SKY[1][1], 1)
    bg = nt.nodes.new('ShaderNodeBackground'); bg.inputs[1].default_value = 1.0
    out = nt.nodes.new('ShaderNodeOutputWorld')
    nt.links.new(tc.outputs['Generated'], sep.inputs[0])
    nt.links.new(sep.outputs['Z'], mr.inputs['Value'])
    nt.links.new(mr.outputs['Result'], ramp.inputs['Fac'])
    nt.links.new(ramp.outputs['Color'], bg.inputs['Color'])
    nt.links.new(bg.outputs[0], out.inputs['Surface'])
    return w


def ortho_camera(sc, loc, right, up, scale):
    """Orthographic camera at loc looking along -(right x up)."""
    back = right.cross(up).normalized()
    cd = bpy.data.cameras.new('cam'); cd.type = 'ORTHO'; cd.ortho_scale = scale
    cd.clip_start = 0.01; cd.clip_end = 1000
    cam = bpy.data.objects.new('cam', cd); sc.collection.objects.link(cam)
    m = Matrix((right.normalized(), up.normalized(), back)).transposed().to_4x4()
    m.translation = loc
    cam.matrix_world = m
    sc.camera = cam
    return cam


def hide_all_render(sc, keep):
    for o in sc.objects:
        o.hide_render = o not in keep


def plane_axes(lo, hi):
    """Local card frame of a cluster: thin axis t, up axis v (largest), right = v x t."""
    size = hi - lo
    order = sorted(range(3), key=lambda i: size[i])
    t, v = order[0], order[2]
    et = Vector([1.0 if i == t else 0.0 for i in range(3)])
    ev = Vector([1.0 if i == v else 0.0 for i in range(3)])
    er = ev.cross(et)
    return et, ev, er, max(size[order[1]], size[order[2]]), size[t]


def local_bbox(obj):
    pts = [Vector(c) for c in obj.bound_box]
    lo = Vector([min(p[i] for p in pts) for i in range(3)])
    hi = Vector([max(p[i] for p in pts) for i in range(3)])
    return lo, hi


def render_to(sc, path, px, samples, transparent=True):
    cycles(sc, samples)
    sc.render.resolution_x = sc.render.resolution_y = px
    sc.render.film_transparent = transparent
    sc.cycles.use_denoising = True
    sc.render.filepath = path
    bpy.ops.render.render(write_still=True)


def sprite_gain(path, gain):
    """Multiply a rendered sprite by a linear RGB gain (in place)."""
    img = bpy.data.images.load(path)
    px = np.zeros(img.size[0] * img.size[1] * 4, np.float32); img.pixels.foreach_get(px); px = px.reshape(-1, 4)
    c = px[:, :3]
    lin = np.where(c <= 0.04045, c / 12.92, ((c + 0.055) / 1.055) ** 2.4) * np.array(gain, np.float32)
    lin = np.clip(lin, 0, 1)
    px[:, :3] = np.where(lin <= 0.0031308, lin * 12.92, 1.055 * np.power(lin, 1 / 2.4) - 0.055)
    img.pixels.foreach_set(px.ravel()); img.filepath_raw = path; img.file_format = 'PNG'; img.save()
    bpy.data.images.remove(img)


def leaf_letter(name):
    return name.split('_leaves_')[1][0]


# ---------------------------------------------------------------- sprites and bark (per species)

def species_parts(asset, slot):
    """Render the leaf sprites and copy the bark tiles of one species; returns {slice: file}."""
    bpy.ops.wm.open_mainfile(filepath=os.path.join(SRC, asset, f'{asset}_1k.blend'))
    sc = bpy.context.scene
    for o in list(sc.objects):
        if o.type in ('CAMERA', 'LIGHT'): bpy.data.objects.remove(o, do_unlink=True)
    sky_world(sc)
    parts = {}
    if asset != 'jacaranda_tree':
        clusters = sorted([o for o in bpy.data.objects if o.type == 'MESH' and '_leaves_' in o.name and o.name.endswith('_LOD0')],
                          key=lambda o: o.name)
        for i, src in enumerate(clusters[:3]):
            letter = leaf_letter(src.name)
            cl = bpy.data.objects.new(f'sprite_{letter}', src.data)     # at the origin, in a rendered collection
            sc.collection.objects.link(cl)
            lo, hi = local_bbox(cl)
            et, ev, er, side, thick = plane_axes(lo, hi)
            c = (lo + hi) / 2
            hide_all_render(sc, {cl})
            cam = ortho_camera(sc, c + et * (thick + 1.0), er, ev, side)
            f = os.path.join(OUT, 'sprites', f'{asset}_{letter}.png')
            render_to(sc, f, SPRITE_PX, SPRITE_SAMPLES)
            sprite_gain(f, SPRITE_GAIN[asset])
            bpy.data.objects.remove(cam, do_unlink=True)
            bpy.data.objects.remove(cl, do_unlink=True)
            parts[3 * slot + i] = f
        bark = [(12 + slot, f'{asset}_diff_1k.jpg', asset)]
    else:
        leaves = sorted([o for o in bpy.data.objects if o.type == 'MESH' and '_leaves_' in o.name and o.name.endswith('_LOD0')],
                        key=lambda o: o.name)
        rng = random.Random(3000)
        sprays = {}
        for j in range(3):
            objs = []
            for n in range(SPRAY_LEAVES):
                src = rng.choice(leaves)
                o = bpy.data.objects.new(f'spray{j}_{n}', src.data)
                sc.collection.objects.link(o)
                r = SPRAY_DISC / 2 * math.sqrt(rng.random()); a = rng.uniform(0, 2 * math.pi)
                o.matrix_world = (Matrix.Translation((r * math.cos(a), r * math.sin(a), rng.uniform(-0.05, 0.05)))
                                  @ Matrix.Rotation(rng.uniform(0, 2 * math.pi), 4, 'Z')
                                  @ Matrix.Scale(rng.uniform(0.85, 1.15), 4))
                objs.append(o)
            hide_all_render(sc, set(objs))
            pts = [o.matrix_world @ Vector(c) for o in objs for c in o.bound_box]
            lo = Vector([min(p[i] for p in pts) for i in range(3)]); hi = Vector([max(p[i] for p in pts) for i in range(3)])
            side = max(hi.x - lo.x, hi.y - lo.y)
            cam = ortho_camera(sc, Vector(((lo.x + hi.x) / 2, (lo.y + hi.y) / 2, hi.z + 1)),
                               Vector((1, 0, 0)), Vector((0, 1, 0)), side)
            f = os.path.join(OUT, 'sprites', f'{asset}_spray{j}.png')
            render_to(sc, f, SPRITE_PX, SPRITE_SAMPLES)
            sprite_gain(f, SPRITE_GAIN[asset])
            bpy.data.objects.remove(cam, do_unlink=True)
            for o in objs: bpy.data.objects.remove(o, do_unlink=True)
            parts[9 + j] = f
            sprays[9 + j] = side
        json.dump(sprays, open(os.path.join(OUT, 'sprites', 'sprays.json'), 'w'))
        bark = [(15, 'jacaranda_tree_trunk_diff_1k.png', 'jacaranda_tree_trunk'),
                (16, 'jacaranda_tree_branches_diff_1k.png', 'jacaranda_tree_branches')]
    for sl, tex, name in bark:
        img = bpy.data.images.load(os.path.join(SRC, asset, 'textures', tex))
        f = os.path.join(OUT, 'bark', f'{name}.png')
        img.file_format = 'PNG'
        img.save(filepath=f)
        parts[sl] = f
    return parts


# ---------------------------------------------------------------- geometry helpers

def mesh_arrays(me, M, slice_of_material, min_radius=None):
    """Triangles of a mesh as numpy arrays (positions transformed by M)."""
    me.calc_loop_triangles()
    nv, nt = len(me.vertices), len(me.loop_triangles)
    V = np.zeros(nv * 3, np.float64); me.vertices.foreach_get('co', V); V = V.reshape(-1, 3)
    A = np.array(M, np.float64)
    V = V @ A[:3, :3].T + A[:3, 3]
    T = np.zeros(nt * 3, np.int64); me.loop_triangles.foreach_get('vertices', T); T = T.reshape(-1, 3)
    L = np.zeros(nt * 3, np.int64); me.loop_triangles.foreach_get('loops', L)
    UVall = np.zeros(len(me.loops) * 2, np.float64); me.uv_layers.active.data.foreach_get('uv', UVall)
    UV = UVall.reshape(-1, 2)[L].reshape(-1, 3, 2)
    MI = np.zeros(nt, np.int64); me.loop_triangles.foreach_get('material_index', MI)
    names = [m.name if m else '' for m in me.materials]
    S = np.array([slice_of_material(names[i] if i < len(names) else '') for i in range(max(len(names), 1))], np.int64)[MI]
    if min_radius and 'radius' in me.attributes:
        # branch meshes made from curves keep the curve radius per point: drop the thin twigs
        # (thin triangular tubes, which the collapse decimator cannot reduce)
        r = np.zeros(nv, np.float32); me.attributes['radius'].data.foreach_get('value', r)
        keep = r[T].max(axis=1) >= min_radius
        T, UV, S = T[keep], UV[keep], S[keep]
    return V, T, UV, S


def drop_small_parts(V, T, UV, S, min_diag):
    """Remove connected parts whose bounding-box diagonal is below min_diag."""
    nv = len(V)
    lab = np.arange(nv)
    e = np.concatenate([T[:, [0, 1]], T[:, [1, 2]], T[:, [2, 0]]])
    while True:
        m = np.minimum(lab[e[:, 0]], lab[e[:, 1]])
        new = lab.copy()
        np.minimum.at(new, e[:, 0], m); np.minimum.at(new, e[:, 1], m)
        new = new[new]
        if np.array_equal(new, lab): break
        lab = new
    _, comp = np.unique(lab, return_inverse=True)
    nc = comp.max() + 1
    lo = np.full((nc, 3), 1e9); hi = np.full((nc, 3), -1e9)
    used = np.unique(T)
    np.minimum.at(lo, comp[used], V[used]); np.maximum.at(hi, comp[used], V[used])
    diag = np.linalg.norm(hi - lo, axis=1)
    keep = diag[comp[T[:, 0]]] >= min_diag
    uc = np.unique(comp[used])
    return T[keep], UV[keep], S[keep], int(len(uc)), int((diag[uc] < min_diag).sum())


def build_mesh(name, V, T, UV, S, slices):
    """Blender mesh from arrays; material index = position of the slice in `slices`."""
    me = bpy.data.meshes.new(name)
    me.vertices.add(len(V)); me.vertices.foreach_set('co', V.astype(np.float32).ravel())
    nt = len(T)
    me.loops.add(nt * 3); me.loops.foreach_set('vertex_index', T.astype(np.int32).ravel())
    me.polygons.add(nt)
    me.polygons.foreach_set('loop_start', (np.arange(nt) * 3).astype(np.int32))
    idx = {s: i for i, s in enumerate(slices)}
    me.polygons.foreach_set('material_index', np.array([idx[s] for s in S], np.int32))
    me.update(calc_edges=True)
    uv = me.uv_layers.new(name='UVMap')
    uv.data.foreach_set('uv', UV.astype(np.float32).ravel())
    return me


def compact(V, T):
    used, inv = np.unique(T, return_inverse=True)
    return V[used], inv.reshape(-1, 3)


def decimate(V, T, UV, S, budget):
    if len(T) <= budget: return V, T, UV, S
    slices = sorted(set(S.tolist()))
    sc = bpy.context.scene
    ratio = budget / len(T)
    mats = [bpy.data.materials.get(f'dec{s}') or bpy.data.materials.new(f'dec{s}') for s in slices]
    for _ in range(6):
        me = build_mesh('dec', V, T, UV, S, slices)
        for m in mats: me.materials.append(m)
        # close the open tube ends first: on open ends the collapse grows large flat fins
        bm = bmesh.new(); bm.from_mesh(me)
        bmesh.ops.holes_fill(bm, edges=bm.edges[:], sides=16)
        bmesh.ops.triangulate(bm, faces=[f for f in bm.faces if len(f.verts) > 3])
        bm.to_mesh(me); bm.free()
        ob = bpy.data.objects.new('dec', me); sc.collection.objects.link(ob)
        md = ob.modifiers.new('dec', 'DECIMATE'); md.decimate_type = 'COLLAPSE'; md.ratio = ratio
        md.use_collapse_triangulate = True
        dg = bpy.context.evaluated_depsgraph_get(); dg.update()
        ev = ob.evaluated_get(dg)
        em = bpy.data.meshes.new_from_object(ev, depsgraph=dg)
        sl = {f'dec{s}': s for s in slices}
        res = mesh_arrays(em, Matrix.Identity(4), lambda n: sl.get(n, slices[0]))
        bpy.data.objects.remove(ob, do_unlink=True); bpy.data.meshes.remove(me); bpy.data.meshes.remove(em)
        if len(res[1]) <= budget: return res
        ratio *= budget / len(res[1]) * 0.99
    return res


# ---------------------------------------------------------------- one variant

def read_species(asset, slot, k, seed, rng):
    """Open the species blend, re-seed the scatter, return trunk arrays and leaf instances."""
    bpy.ops.wm.open_mainfile(filepath=os.path.join(SRC, asset, f'{asset}_1k.blend'))
    gn = bpy.data.objects[f'{asset}_geometry_nodes']
    dens = 1.0 if k == 0 else rng.uniform(0.85, 1.15)
    for md in gn.modifiers:
        if md.type != 'NODES': continue
        for n in md.node_group.nodes:
            if n.bl_idname == 'GeometryNodeRealizeInstances': n.mute = True
        ins = md.properties.inputs
        if asset == 'jacaranda_tree':
            if k > 0:
                ins.Input_3.value = seed + (65 if md.name.endswith('tips') else 0)
                ins.Input_2.value = ins.Input_2.value * dens
        elif k > 0:
            ins.Input_3.value = seed
            ins.Input_12.value = seed
            ins.Input_8.value = ins.Input_8.value * dens
    gn.hide_viewport = False
    try: gn.hide_set(False)
    except RuntimeError: pass
    dg = bpy.context.evaluated_depsgraph_get(); dg.update()
    inv = gn.matrix_world.inverted()
    leaves, trunks = [], []
    for inst in dg.object_instances:
        if not (inst.is_instance and inst.parent and inst.parent.original == gn): continue
        nm = inst.object.original.name
        M = inv @ inst.matrix_world
        if '_leaves_' in nm: leaves.append((nm, M.copy()))
        elif 'trunk' in nm: trunks.append((nm, M.copy()))
    boxes = {nm: local_bbox(bpy.data.objects[nm]) for nm in set(n for n, _ in leaves)}
    if asset == 'jacaranda_tree':
        smap = lambda n: 15 if 'trunk' in n else 16
    else:
        smap = lambda n: 12 + slot
    parts = [mesh_arrays(gn.data, Matrix.Identity(4), smap, BRANCH_MIN_RADIUS.get(asset))]
    seen = set()
    for nm, M in trunks:            # the file instances the trunk twice at the same matrix
        key = tuple(round(v, 4) for r in M for v in r)
        if key in seen: continue
        seen.add(key)
        parts.append(mesh_arrays(bpy.data.objects[nm.replace('_LOD0', '_LOD1')].data, M, smap))
    return parts, leaves, boxes, dens


def trunk_mesh(parts, budget):
    """Clean and decimate each part (branch mesh first, then the trunk) and join them.

    Parts are decimated one by one: the collapse decimator cannot reduce thin tubes below a
    floor, and on a joined mesh it would then eat the trunk to reach the ratio."""
    out, src, ndrop, ncomp, left = [], 0, 0, 0, budget
    left_src = sum(len(p[1]) for p in parts)
    for V, T, UV, S in parts:
        T, UV, S, nc, nd = drop_small_parts(V, T, UV, S, LOOSE_MIN)
        V, T = compact(V, T)
        n = len(T); src += n; ncomp += nc; ndrop += nd
        V, T, UV, S = decimate(V, T, UV, S, max(int(left * n / max(left_src, 1)), 1))
        V, T = compact(V, T)
        left -= len(T); left_src -= n
        out.append((V, T, UV, S))
    off, Vs, Ts, UVs, Ss = 0, [], [], [], []
    for V, T, UV, S in out:
        Vs.append(V); Ts.append(T + off); UVs.append(UV); Ss.append(S); off += len(V)
    return np.concatenate(Vs), np.concatenate(Ts), np.concatenate(UVs), np.concatenate(Ss), src, ncomp, ndrop


def leaf_cards(asset, slot, leaves, boxes, budget, rng):
    """One square card per kept leaf instance. Returns V (4n,3), T, UV, S, card count."""
    n = len(leaves)
    kept = list(range(n))
    if n > budget:
        kept = sorted(rng.sample(kept, budget))
    jac = asset == 'jacaranda_tree'
    thin = math.sqrt(n / (len(kept) * (SPRAY_LEAVES if jac else 1)))
    fill = CARD_FILL[asset] * thin
    sprays = {int(k): v for k, v in json.load(open(os.path.join(OUT, 'sprites', 'sprays.json'))).items()} if jac else {}
    V, UV, S = [], [], []
    for ci, i in enumerate(kept):
        nm, M = leaves[i]
        lo, hi = boxes[nm]
        et, ev, er, side, _ = plane_axes(lo, hi)
        c = (lo + hi) / 2
        if jac:
            sl = 9 + (hash((i * 2654435761) & 0xffffffff) % 3)
            half = sprays[sl] / 2 * fill               # sprays are made of leaves at scale 1; M scales them
        else:
            sl = 3 * slot + 'abc'.index(leaf_letter(nm))
            half = side / 2 * fill
        for x, y in ((-1, -1), (1, -1), (1, 1), (-1, 1)):
            V.append(M @ (c + er * (x * half) + ev * (y * half)))
            UV.append(((x + 1) / 2, (y + 1) / 2))
        S.append(sl)
    V = np.array([tuple(v) for v in V], np.float64).reshape(-1, 3)
    UVc = np.array(UV, np.float64).reshape(-1, 4, 2)
    q = np.arange(len(kept))[:, None] * 4
    T = np.concatenate([q + [0, 1, 2], q + [0, 2, 3]], axis=1).reshape(-1, 3)
    UVt = np.concatenate([UVc[:, [0, 1, 2]], UVc[:, [0, 2, 3]]], axis=1).reshape(-1, 3, 2)
    St = np.repeat(np.array(S, np.int64), 2)
    return V, T, UVt, St, len(kept)


def bake_material(name, img_path, leaf):
    m = bpy.data.materials.new(name)
    nt = m.node_tree
    p = nt.nodes['Principled BSDF']
    tex = nt.nodes.new('ShaderNodeTexImage'); tex.image = bpy.data.images.load(img_path, check_existing=True)
    tex.interpolation = 'Linear'
    # the baked point itself is white and opaque (the DIFFUSE pass divides by its albedo, and a
    # transparent sprite texel is black); shadow and bounce rays see the real albedo and alpha
    lp = nt.nodes.new('ShaderNodeLightPath')
    mix = nt.nodes.new('ShaderNodeMix'); mix.data_type = 'RGBA'
    nt.links.new(lp.outputs['Is Camera Ray'], mix.inputs['Factor'])
    sock = lambda socks, nm: next(s for s in socks if s.name == nm and s.type == 'RGBA')
    nt.links.new(tex.outputs['Color'], sock(mix.inputs, 'A'))
    sock(mix.inputs, 'B').default_value = (1, 1, 1, 1)
    nt.links.new(sock(mix.outputs, 'Result'), p.inputs['Base Color'])
    if leaf:
        mx = nt.nodes.new('ShaderNodeMath'); mx.operation = 'MAXIMUM'
        nt.links.new(tex.outputs['Alpha'], mx.inputs[0]); nt.links.new(lp.outputs['Is Camera Ray'], mx.inputs[1])
        nt.links.new(mx.outputs[0], p.inputs['Alpha'])
    return m


def emission_material(name, img_path, leaf):
    """albedo x baked light as emission; alpha -> transparent (used by previews and impostors)."""
    m = bpy.data.materials.new(name)
    nt = m.node_tree
    for n in list(nt.nodes): nt.nodes.remove(n)
    tex = nt.nodes.new('ShaderNodeTexImage'); tex.image = bpy.data.images.load(img_path, check_existing=True)
    tex.interpolation = 'Linear'
    at = nt.nodes.new('ShaderNodeAttribute'); at.attribute_name = 'light'
    mul = nt.nodes.new('ShaderNodeVectorMath'); mul.operation = 'MULTIPLY'
    em = nt.nodes.new('ShaderNodeEmission'); em.inputs['Strength'].default_value = 1.0
    tr = nt.nodes.new('ShaderNodeBsdfTransparent')
    mix = nt.nodes.new('ShaderNodeMixShader')
    out = nt.nodes.new('ShaderNodeOutputMaterial')
    nt.links.new(tex.outputs['Color'], mul.inputs[0]); nt.links.new(at.outputs['Color'], mul.inputs[1])
    nt.links.new(mul.outputs['Vector'], em.inputs['Color'])
    if leaf: nt.links.new(tex.outputs['Alpha'], mix.inputs['Fac'])
    else: mix.inputs['Fac'].default_value = 1.0
    nt.links.new(tr.outputs[0], mix.inputs[1]); nt.links.new(em.outputs[0], mix.inputs[2])
    nt.links.new(mix.outputs[0], out.inputs['Surface'])
    return m


def preview_camera(sc, frame, height, radius):
    cd = bpy.data.cameras.new('pcam'); cd.lens = 50; cd.sensor_width = 36; cd.clip_end = 2000
    cam = bpy.data.objects.new('pcam', cd); sc.collection.objects.link(cam); sc.camera = cam
    fov = 2 * math.atan(18 / 50)
    dist = frame * 0.55 / math.tan(fov / 2) + radius
    el = math.radians(8)
    tgt = Vector((0, 0, frame / 2))
    cam.location = tgt + Vector((0, -math.cos(el), math.sin(el))) * dist
    cam.rotation_euler = (tgt - cam.location).to_track_quat('-Z', 'Y').to_euler()
    return cam


def on_grey(path, grey=0.5):
    """Composite a transparent render onto grey (in place)."""
    img = bpy.data.images.load(path)
    w, h = img.size
    px = np.zeros(w * h * 4, np.float32); img.pixels.foreach_get(px); px = px.reshape(-1, 4)
    a = px[:, 3:4]
    px[:, :3] = px[:, :3] * a + grey * (1 - a); px[:, 3] = 1
    img.pixels.foreach_set(px.ravel()); img.filepath_raw = path; img.file_format = 'PNG'; img.save()
    bpy.data.images.remove(img)


def make_variant(asset, slot, k, cards_budget, trunk_budget, parts):
    seed = 1000 * slot + k
    rng = random.Random(seed)
    name = f'{asset}_{k}'
    parts_geo, leaves, boxes, dens = read_species(asset, slot, k, seed, rng)
    TV, TT, TUV, TS, src_tris, ncomp, ndrop = trunk_mesh(parts_geo, trunk_budget)
    LV, LT, LUV, LS, ncards = leaf_cards(asset, slot, leaves, boxes, cards_budget, rng)
    # shape variation about the trunk base
    zmin = TV[:, 2].min(); low = TV[TV[:, 2] < zmin + 0.3]
    base = np.array([low[:, 0].mean(), low[:, 1].mean(), zmin])
    V = np.concatenate([TV, LV]) - base
    T = np.concatenate([TT, LT + len(TV)]); UV = np.concatenate([TUV, LUV]); S = np.concatenate([TS, LS])
    leafv = np.zeros(len(V), bool); leafv[len(TV):] = True
    if k > 0:
        sx, sy, sz = rng.uniform(0.88, 1.12), rng.uniform(0.88, 1.12), rng.uniform(0.92, 1.08)
        lean, az = math.radians(rng.uniform(0, 5)), rng.uniform(0, 2 * math.pi)
        mirror = rng.random() < 0.5
        col = (rng.uniform(0.94, 1.06), rng.uniform(0.96, 1.04), rng.uniform(0.90, 1.06))
    else:
        sx = sy = sz = 1.0; lean = az = 0.0; mirror = False; col = (1.0, 1.0, 1.0)
    R = np.array(Matrix.Rotation(lean, 3, Vector((-math.sin(az), math.cos(az), 0))))   # tilts +z towards az
    A = R @ np.diag([sx * (-1 if mirror else 1), sy, sz])
    V = V @ A.T
    if mirror:                      # keep outward winding so the baked normals face out
        T = T[:, [0, 2, 1]]; UV = UV[:, [0, 2, 1]]
    zmin = V[:len(TV), 2].min(); low = V[:len(TV)][V[:len(TV), 2] < zmin + 0.3]
    V -= np.array([low[:, 0].mean(), low[:, 1].mean(), zmin])
    height = float(V[:, 2].max())
    radius = float(np.sqrt(V[:, 0] ** 2 + V[:, 1] ** 2).max())
    frame = max(height, 2 * radius) * 1.04

    # bake the sky light
    bpy.ops.wm.read_factory_settings(use_empty=True)
    sc = bpy.context.scene
    cycles(sc, BAKE_SAMPLES)
    sky_world(sc)
    slices = sorted(set(S.tolist()))
    me = build_mesh(name, V, T, UV, S, slices)
    for s in slices: me.materials.append(bake_material(f'bake{s}', parts[s], s < 12))
    vn = np.zeros(len(V) * 3, np.float32); me.vertex_normals.foreach_get('vector', vn); vn = vn.reshape(-1, 3)
    cc = V[leafv].mean(axis=0) if leafv.any() else np.zeros(3)
    rad = V[leafv] - cc; rad /= np.maximum(np.linalg.norm(rad, axis=1, keepdims=True), 1e-6)
    ln = 0.7 * rad + 0.3 * np.array([0, 0, 1.0]); ln /= np.linalg.norm(ln, axis=1, keepdims=True)
    vn[leafv] = ln
    me.normals_split_custom_set_from_vertices([tuple(v) for v in vn])
    ob = bpy.data.objects.new(name, me); sc.collection.objects.link(ob)
    ca = me.color_attributes.new('light', 'FLOAT_COLOR', 'POINT'); me.color_attributes.active_color = ca
    bpy.ops.object.select_all(action='DESELECT'); ob.select_set(True); bpy.context.view_layer.objects.active = ob
    bpy.ops.object.bake(type='DIFFUSE', pass_filter={'DIRECT', 'INDIRECT'}, target='VERTEX_COLORS')
    Lg = np.zeros(len(V) * 4, np.float32); ca.data.foreach_get('color', Lg); Lg = Lg.reshape(-1, 4)[:, :3].astype(np.float64)
    # per channel: removes the sky's blue cast (the sprites already carry the sky colour once)
    p95 = np.percentile(Lg[leafv] if leafv.any() else Lg, 95, axis=0)
    Lg = np.clip(Lg / p95 * LIGHT_SCALE, LIGHT_MIN, 1.0)
    p95 = p95.tolist()
    Lg[leafv] = np.clip(Lg[leafv] * np.array(col), 0, 1.0)
    out4 = np.concatenate([Lg, np.ones((len(V), 1))], axis=1).astype(np.float32)
    ca.data.foreach_set('color', out4.ravel())
    # emission materials for previews and impostors
    for i, s in enumerate(slices): me.materials[i] = emission_material(f'em{s}', parts[s], s < 12)
    for m in list(bpy.data.materials):
        if m.name.startswith('bake'): bpy.data.materials.remove(m)
    sc.render.film_transparent = True
    sc.cycles.transparent_max_bounces = 64
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(OUT, 'variants', f'{name}.blend'))
    preview_camera(sc, frame, height, radius)
    sc.cycles.max_bounces = 0
    pf = os.path.join(OUT, 'preview', f'{name}.png')
    render_to(sc, pf, PREVIEW_PX, PREVIEW_SAMPLES)
    on_grey(pf)

    # TRM1 vertex arrays: one vertex per distinct (position, uv, slice)
    key = np.concatenate([T.reshape(-1, 1).astype(np.float64), UV.reshape(-1, 2), np.repeat(S, 3)[:, None]], axis=1)
    uk, inv = np.unique(key, axis=0, return_inverse=True)
    vi = uk[:, 0].astype(np.int64)
    pos = V[vi][:, [0, 2, 1]].astype(np.float32)                      # Unity axes (x, z, y)
    uvs = uk[:, 1:4].astype(np.float32)
    light = np.concatenate([np.round(Lg[vi] * 255), np.full((len(vi), 1), 255)], axis=1).astype(np.uint8)
    idx = inv.reshape(-1).astype(np.uint16)
    assert len(vi) <= 65535, (name, len(vi))
    np.savez(os.path.join(OUT, 'variants', f'{name}.npz'), pos=pos, uvs=uvs, light=light, idx=idx)
    info = dict(name=name, asset=asset, slot=slot, k=k, seed=seed, tris=int(len(T)), trunk_tris=int(len(TT)),
                trunk_src_tris=int(src_tris), parts_dropped=ndrop, parts=ncomp, cards=ncards, leaf_instances=len(leaves),
                frame=frame, height=height, radius=radius, nv=int(len(vi)), density=dens,
                scale=[sx, sy, sz], lean_deg=math.degrees(lean), lean_az_deg=math.degrees(az), mirror=mirror,
                leaf_colour=list(col), light_p95=p95)
    json.dump(info, open(os.path.join(OUT, 'variants', f'{name}.json'), 'w'), indent=1)
    print('VARIANT', json.dumps(info))
    return info


def reference(asset):
    """The species' Poly Haven LOD1 under the same sky, framed like the previews."""
    pf = os.path.join(OUT, 'preview', f'ref_{asset}.png')
    if os.path.exists(pf): return pf
    bpy.ops.wm.open_mainfile(filepath=os.path.join(SRC, asset, f'{asset}_1k.blend'))
    sc = bpy.context.scene
    for o in list(sc.objects):
        if o.type in ('CAMERA', 'LIGHT'): bpy.data.objects.remove(o, do_unlink=True)
    ob = bpy.data.objects[f'{asset}_LOD1']
    hide_all_render(sc, {ob})
    sky_world(sc)
    lo, hi = local_bbox(ob)
    ob.location = (0, 0, -lo.z)
    height = hi.z - lo.z
    radius = max(-lo.x, hi.x, -lo.y, hi.y)
    preview_camera(sc, max(height, 2 * radius) * 1.04, height, radius)
    sc.cycles.max_bounces = 4; sc.cycles.transparent_max_bounces = 32
    render_to(sc, pf, PREVIEW_PX, 32)
    on_grey(pf)
    return pf


def contact_sheet(rows, path, tile=300):
    """rows: list of lists of png paths (None = gap)."""
    cols = max(len(r) for r in rows)
    W, H = cols * tile, len(rows) * tile
    sheet = np.full((H, W, 4), 0.25, np.float32); sheet[..., 3] = 1
    for ri, r in enumerate(rows):
        for ci, f in enumerate(r):
            if not f or not os.path.exists(f): continue
            img = bpy.data.images.load(f); img.scale(tile, tile)
            px = np.zeros(tile * tile * 4, np.float32); img.pixels.foreach_get(px)
            y0 = H - (ri + 1) * tile           # bpy pixel rows go bottom-up
            sheet[y0:y0 + tile, ci * tile:(ci + 1) * tile] = px.reshape(tile, tile, 4)
            bpy.data.images.remove(img)
    out = bpy.data.images.new('contact', W, H, alpha=True)
    out.pixels.foreach_set(sheet.ravel()); out.filepath_raw = path; out.file_format = 'PNG'; out.save()


def write_trm(infos):
    with open(os.path.join(OUT, 'tree_models.trm'), 'wb') as f:
        f.write(b'TRM1' + struct.pack('<4I', len(infos), TRM_SLICES, TRM_VIEWS, TRM_TILE))
        for info in infos:
            d = np.load(os.path.join(OUT, 'variants', f'{info["name"]}.npz'))
            f.write(struct.pack('<BBH3f2I', info['slot'], info['k'], 0, info['frame'], info['height'], info['radius'],
                                len(d['pos']), len(d['idx'])))
            for a, t in (('pos', '<f4'), ('uvs', '<f4'), ('light', 'u1'), ('idx', '<u2')):
                f.write(np.ascontiguousarray(d[a], dtype=t).tobytes())


def main():
    pj = os.path.join(OUT, 'parts.json')
    parts = {int(k): v for k, v in json.load(open(pj)).items()} if os.path.exists(pj) else {}
    for asset, slot, nvar, cards, trunk in SPECIES:
        if ONLY and asset != ONLY: continue
        parts.update(species_parts(asset, slot))
        json.dump({str(k): v for k, v in sorted(parts.items())}, open(pj, 'w'), indent=1)
        for k in range(nvar):
            make_variant(asset, slot, k, cards, trunk, parts)
        reference(asset)
    infos, rows = [], []
    for asset, slot, nvar, _, _ in SPECIES:
        row = [os.path.join(OUT, 'preview', f'ref_{asset}.png')]
        for k in range(nvar):
            jf = os.path.join(OUT, 'variants', f'{asset}_{k}.json')
            if os.path.exists(jf): infos.append(json.load(open(jf)))
            row.append(os.path.join(OUT, 'preview', f'{asset}_{k}.png'))
        rows.append(row)
    rows = [rows[0], rows[1] + rows[2], rows[3]]
    contact_sheet(rows, os.path.join(OUT, 'preview', 'contact.png'))
    json.dump(infos, open(os.path.join(OUT, 'models.json'), 'w'), indent=1)
    if len(infos) == sum(s[2] for s in SPECIES):
        write_trm(infos)
        tris = [i['tris'] for i in infos]
        print(f'TRM1 written: {len(infos)} variants, tris min {min(tris)} max {max(tris)} mean {sum(tris) / len(tris):.0f}')
    else:
        print(f'{len(infos)} variants present, TRM1 not written')


main()

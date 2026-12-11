"""
Stylized low-poly Shenzhen Bay scene, built with Blender's Python API.

Run inside Blender:
    blender --background --python build_shenzhen_bay.py
or with the standalone bpy module:
    python build_shenzhen_bay.py

Outputs (next to this script):
    shenzhen_bay.blend   editable Blender scene
    shenzhen_bay.glb     glTF binary (Y-up, 1 unit = 10 m, sea toward -Z)

Blender is Z-up; the glTF exporter converts Blender +Y to glTF -Z,
so the sea is built on Blender +Y and ends up on glTF -Z.
Positions and proportions are schematic, not survey data.
"""

import math
import os
import random
import sys

import bpy  # must come first: the standalone bpy wheel registers bmesh/mathutils
import bmesh
from mathutils import Vector

OUT_DIR = os.path.dirname(os.path.abspath(__file__))
SEED = 2026
random.seed(SEED)

M = 0.1  # metres -> scene units (1 unit = 10 m)


# --------------------------------------------------------------------------
# helpers
# --------------------------------------------------------------------------
def reset_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def material(name, color, metallic=0.0, roughness=0.5, emission=None):
    mat = bpy.data.materials.get(name)
    if mat:
        return mat
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    bsdf = mat.node_tree.nodes["Principled BSDF"]
    bsdf.inputs["Base Color"].default_value = (*color, 1.0)
    bsdf.inputs["Metallic"].default_value = metallic
    bsdf.inputs["Roughness"].default_value = roughness
    if emission:
        bsdf.inputs["Emission Color"].default_value = (*emission, 1.0)
        bsdf.inputs["Emission Strength"].default_value = 1.0
    mat.diffuse_color = (*color, 1.0)
    return mat


def empty(name, parent=None):
    obj = bpy.data.objects.new(name, None)
    bpy.context.scene.collection.objects.link(obj)
    obj.parent = parent
    return obj


def mesh_object(name, bm, mat, parent=None, smooth=False):
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    for poly in me.polygons:
        poly.use_smooth = smooth
    obj = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(obj)
    obj.data.materials.append(mat)
    obj.parent = parent
    return obj


def box(name, size, location, mat, parent=None, rotation_z=0.0):
    bm = bmesh.new()
    bmesh.ops.create_cube(bm, size=1.0)
    bmesh.ops.scale(bm, vec=Vector(size), verts=bm.verts)
    obj = mesh_object(name, bm, mat, parent)
    obj.location = location
    obj.rotation_euler[2] = rotation_z
    return obj


def cylinder(name, radius, depth, location, mat, parent=None, segments=24):
    bm = bmesh.new()
    bmesh.ops.create_cone(bm, cap_ends=True, segments=segments,
                          radius1=radius, radius2=radius, depth=depth)
    obj = mesh_object(name, bm, mat, parent)
    obj.location = location
    return obj


def beam(name, p0, p1, thickness, mat, parent=None):
    """Thin square-section bar between two points (used for cables)."""
    p0, p1 = Vector(p0), Vector(p1)
    d = p1 - p0
    bm = bmesh.new()
    bmesh.ops.create_cube(bm, size=1.0)
    bmesh.ops.scale(bm, vec=Vector((thickness, thickness, d.length)), verts=bm.verts)
    obj = mesh_object(name, bm, mat, parent)
    obj.location = (p0 + p1) / 2
    obj.rotation_mode = "QUATERNION"
    obj.rotation_quaternion = Vector((0, 0, 1)).rotation_difference(d.normalized())
    return obj


def apply_modifiers(obj):
    bpy.context.view_layer.objects.active = obj
    for mod in list(obj.modifiers):
        bpy.ops.object.modifier_apply(modifier=mod.name)


# --------------------------------------------------------------------------
# materials
# --------------------------------------------------------------------------
def build_materials():
    return {
        "tower_glass": material("ChunSun_Glass", (0.42, 0.55, 0.62), 0.7, 0.12),
        "tower_rib": material("ChunSun_WhiteRibs", (0.88, 0.89, 0.90), 0.3, 0.35),
        "podium": material("Podium_Stone", (0.72, 0.71, 0.68), 0.0, 0.6),
        "cocoon": material("ChunJian_WhiteShell", (0.95, 0.95, 0.94), 0.1, 0.35),
        "cocoon_glass": material("ChunJian_InnerGlass", (0.30, 0.42, 0.50), 0.5, 0.15),
        "plaza": material("Plaza_Paving", (0.80, 0.78, 0.74), 0.0, 0.8),
        "beach": material("Park_Sand", (0.87, 0.80, 0.62), 0.0, 0.9),
        "grass": material("Park_Grass", (0.30, 0.55, 0.27), 0.0, 0.9),
        "tree": material("Park_TreeCanopy", (0.18, 0.42, 0.20), 0.0, 0.9),
        "road": material("Road_Asphalt", (0.22, 0.22, 0.24), 0.0, 0.8),
        "ground": material("Ground_Urban", (0.55, 0.55, 0.53), 0.0, 0.9),
        "sea": material("Sea_Water", (0.12, 0.38, 0.52), 0.2, 0.08),
        "bridge": material("Bridge_Concrete", (0.82, 0.82, 0.80), 0.0, 0.6),
        "cable": material("Bridge_Cables", (0.95, 0.95, 0.95), 0.8, 0.3),
        "hills": material("HongKong_Hills", (0.27, 0.45, 0.28), 0.0, 0.95),
        "glass_a": material("Skyline_GlassBlue", (0.35, 0.47, 0.58), 0.6, 0.18),
        "glass_b": material("Skyline_GlassTeal", (0.33, 0.52, 0.52), 0.6, 0.18),
        "glass_c": material("Skyline_GlassGrey", (0.55, 0.58, 0.60), 0.5, 0.22),
    }


# --------------------------------------------------------------------------
# 春笋 China Resources Headquarters (~393 m)
# --------------------------------------------------------------------------
TOWER_POS = Vector((16.0, -52.0, 0.0))
TOWER_HEIGHT = 393 * M      # 39.3 units
TOWER_BASE_R = 34 * M       # ~68 m footprint diameter


def tower_radius(t):
    """Bamboo-shoot profile: slight belly low down, smooth taper to a point."""
    belly = 1.0 + 0.07 * math.sin(math.pi * min(t / 0.55, 1.0))
    taper = (1.0 - t ** 2.4) ** 0.85
    return TOWER_BASE_R * belly * max(taper, 0.0)


def build_chunsun(mats, root):
    group = empty("ChunSun_ChinaResourcesHQ_Group", root)
    group.location = TOWER_POS

    podium_h = 18 * M
    seg = 56            # the real tower has 56 perimeter columns
    rings = 48
    rib_out = 1.035     # columns stand slightly proud of the glass

    # Glass body: fluted rings, alternating vertices pushed out to read as
    # vertical mullion grooves. Closed with a point at the top.
    bm = bmesh.new()
    ring_verts = []
    for r in range(rings):
        t = r / rings
        z = podium_h * 0.6 + t * (TOWER_HEIGHT - podium_h * 0.6)
        rad = tower_radius(t)
        ring = []
        for s in range(seg):
            a = 2 * math.pi * s / seg
            k = 1.0 if s % 2 == 0 else 0.985
            ring.append(bm.verts.new((rad * k * math.cos(a), rad * k * math.sin(a), z)))
        ring_verts.append(ring)
    apex = bm.verts.new((0, 0, TOWER_HEIGHT))
    for r in range(rings - 1):
        a_ring, b_ring = ring_verts[r], ring_verts[r + 1]
        for s in range(seg):
            n = (s + 1) % seg
            bm.faces.new((a_ring[s], a_ring[n], b_ring[n], b_ring[s]))
    for s in range(seg):
        bm.faces.new((ring_verts[-1][s], ring_verts[-1][(s + 1) % seg], apex))
    bm.faces.new(list(reversed(ring_verts[0])))
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    mesh_object("Tower_ChunSun_ChinaResourcesHQ", bm, mats["tower_glass"], group, smooth=True)

    # White structural columns converging at the crown.
    bm = bmesh.new()
    rib_w = 0.12
    for s in range(0, seg, 2):
        a = 2 * math.pi * s / seg
        prev_l = prev_r = None
        for r in range(rings + 1):
            t = min(r / rings, 0.995)
            z = podium_h * 0.6 + t * (TOWER_HEIGHT - podium_h * 0.6)
            rad = tower_radius(t) * rib_out + 0.02
            c = Vector((rad * math.cos(a), rad * math.sin(a), z))
            side = Vector((-math.sin(a), math.cos(a), 0)) * rib_w * max(1 - t, 0.15)
            vl, vr = bm.verts.new(c - side), bm.verts.new(c + side)
            if prev_l:
                bm.faces.new((prev_l, prev_r, vr, vl))
            prev_l, prev_r = vl, vr
    ribs = mesh_object("Tower_ChunSun_Columns", bm, mats["tower_rib"], group)
    solid = ribs.modifiers.new("Thickness", "SOLIDIFY")
    solid.thickness = 0.08
    apply_modifiers(ribs)

    # Podium: low rounded block wrapping the base.
    pod = cylinder("Tower_ChunSun_Podium", TOWER_BASE_R * 1.9, podium_h,
                   (0, 0, podium_h / 2), mats["podium"], group, segments=40)
    pod.scale = (1.25, 1.0, 1.0)
    bev = pod.modifiers.new("Bevel", "BEVEL")
    bev.width = 0.3
    bev.segments = 2
    apply_modifiers(pod)
    box("Tower_ChunSun_Plaza", (16, 13, 0.1), (0, 0, 0.05), mats["plaza"], group)
    return group


# --------------------------------------------------------------------------
# 春茧 Shenzhen Bay Sports Center
# --------------------------------------------------------------------------
COCOON_POS = Vector((-6.0, -24.0, 0.0))


def build_chunjian(mats, root):
    group = empty("ChunJian_ShenzhenBaySportsCenter_Group", root)
    group.location = COCOON_POS
    sx, sy, sz = 26.0, 14.0, 5.2   # ~520 m x 280 m, ~52 m tall shell

    # Shell: upper half of a squashed sphere, split into 3 pods (stadium,
    # arena, natatorium) blended into one continuous cocoon.
    bm = bmesh.new()
    bmesh.ops.create_uvsphere(bm, u_segments=64, v_segments=24, radius=1.0)
    bmesh.ops.delete(bm, geom=[v for v in bm.verts if v.co.z < -0.05], context="VERTS")
    for v in bm.verts:
        x, y, z = v.co
        z = max(z, 0.0)
        # three gentle humps along X
        hump = 0.82 + 0.18 * math.cos(x * math.pi * 1.5) ** 2
        v.co = Vector((x * sx, y * sy, z * sz * hump))
    shell = mesh_object("SportsCenter_ChunJian_Shell", bm, mats["cocoon"], group, smooth=True)

    # Lattice of the white diagrid, offset just outside the shell.
    lattice = shell.copy()
    lattice.data = shell.data.copy()
    lattice.name = lattice.data.name = "SportsCenter_ChunJian_Lattice"
    bpy.context.scene.collection.objects.link(lattice)
    lattice.parent = group
    lattice.scale = (1.008, 1.008, 1.015)
    dec = lattice.modifiers.new("Tri", "TRIANGULATE")
    wire = lattice.modifiers.new("Wire", "WIREFRAME")
    wire.thickness = 0.12
    wire.use_replace = True
    apply_modifiers(lattice)

    # Dark glazing band at the base of the shell.
    ring = cylinder("SportsCenter_ChunJian_Glazing", 1.0, 0.9,
                    (0, 0, 0.45), mats["cocoon_glass"], group, segments=64)
    ring.scale = (sx * 0.985, sy * 0.985, 1.0)

    plaza = cylinder("SportsCenter_ChunJian_PlazaBase", 1.0, 0.4,
                     (0, 0, 0.2), mats["plaza"], group, segments=64)
    plaza.scale = (sx * 1.25, sy * 1.2, 1.0)
    return group


# --------------------------------------------------------------------------
# ground, sea, 深圳湾公园
# --------------------------------------------------------------------------
def build_ground_and_park(mats, root):
    group = empty("ShenzhenBayPark_Group", root)
    box("Ground_Land", (320, 120, 0.2), (0, -60 - 4, -0.1), mats["ground"], group)
    box("Sea_ShenzhenBay", (420, 300, 0.2), (0, 150, -0.35), mats["sea"], group)

    # Wavy shoreline strips (beach, then park lawn, then coastal road).
    def strip(name, y0, y1, z, mat, amp, freq, phase):
        bm = bmesh.new()
        xs = [-160 + i * 4 for i in range(81)]
        top0, top1 = [], []
        for x in xs:
            w = amp * math.sin(x * freq + phase)
            top0.append(bm.verts.new((x, y0 + w, z)))
            top1.append(bm.verts.new((x, y1 + w, z)))
        for i in range(len(xs) - 1):
            bm.faces.new((top0[i], top0[i + 1], top1[i + 1], top1[i]))
        bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
        for f in bm.faces:
            if f.normal.z < 0:
                f.normal_flip()
        obj = mesh_object(name, bm, mat, group)
        sol = obj.modifiers.new("Thick", "SOLIDIFY")
        sol.thickness = 0.25
        apply_modifiers(obj)
        return obj

    strip("Park_Beach", -1.0, 3.5, 0.02, mats["beach"], 1.5, 0.05, 0.0)
    strip("Park_Greenbelt", -9.0, -1.0, 0.06, mats["grass"], 1.5, 0.05, 0.0)
    strip("Park_CoastalRoad_Binhai", -11.5, -9.0, 0.08, mats["road"], 1.5, 0.05, 0.0)

    # Low-poly tree canopies scattered on the lawn.
    trees = empty("Park_Trees", group)
    for i in range(140):
        x = random.uniform(-155, 155)
        y = random.uniform(-8.0, -2.0) + 1.5 * math.sin(x * 0.05)
        if (x - COCOON_POS.x) ** 2 / 34 ** 2 + (y - COCOON_POS.y) ** 2 / 22 ** 2 < 1:
            continue
        bm = bmesh.new()
        bmesh.ops.create_icosphere(bm, subdivisions=1, radius=random.uniform(0.6, 1.0))
        t = mesh_object(f"Park_Tree_{i:03d}", bm, mats["tree"], trees)
        t.location = (x, y, 0.9)
    return group


# --------------------------------------------------------------------------
# 深圳湾大桥 Shenzhen Bay Bridge (cable-stayed, two pylons)
# --------------------------------------------------------------------------
def build_bridge(mats, root):
    group = empty("Bridge_ShenzhenBay_Group", root)
    start = Vector((-95.0, -4.0, 0.0))
    end = Vector((-55.0, 172.0, 0.0))
    axis = (end - start)
    length = axis.length
    direction = axis.normalized()
    angle = math.atan2(direction.y, direction.x) - math.pi / 2
    deck_z = 3.0

    group.location = start
    group.rotation_euler[2] = angle
    # local frame: bridge runs along local +Y from 0 to `length`
    box("Bridge_ShenzhenBay_Deck", (3.4, length, 0.35), (0, length / 2, deck_z),
        mats["bridge"], group)
    box("Bridge_ShenzhenBay_Barrier_L", (0.1, length, 0.25), (-1.65, length / 2, deck_z + 0.3),
        mats["bridge"], group)
    box("Bridge_ShenzhenBay_Barrier_R", (0.1, length, 0.25), (1.65, length / 2, deck_z + 0.3),
        mats["bridge"], group)

    piers = empty("Bridge_ShenzhenBay_Piers", group)
    y = 8.0
    i = 0
    pylon_ys = (length * 0.42, length * 0.58)
    while y < length - 4:
        if all(abs(y - py) > 6 for py in pylon_ys):
            box(f"Bridge_Pier_{i:02d}", (2.4, 0.8, deck_z + 0.4), (0, y, (deck_z - 0.4) / 2),
                mats["bridge"], piers)
            i += 1
        y += 7.0

    cables = empty("Bridge_ShenzhenBay_Cables", group)
    pylon_h = 15.0
    for pi_, py in enumerate(pylon_ys):
        name = "Bridge_ShenzhenBay_Pylon_North" if pi_ == 0 else "Bridge_ShenzhenBay_Pylon_South"
        pylon = empty(name, group)
        pylon.location = (0, py, 0)
        box(f"{name}_Shaft", (1.0, 1.4, pylon_h + deck_z), (0, 0, (pylon_h + deck_z) / 2),
            mats["bridge"], pylon)
        box(f"{name}_Footing", (4.0, 3.0, deck_z - 0.3), (0, 0, (deck_z - 0.3) / 2),
            mats["bridge"], pylon)
        top = Vector((0, py, deck_z + pylon_h - 0.5))
        for k in range(1, 9):
            for side in (-1, 1):
                anchor = Vector((0, py + side * k * 2.6, deck_z + 0.2))
                beam(f"Bridge_Cable_{pi_}_{k}_{'a' if side < 0 else 'b'}",
                     top - Vector((0, 0, k * 0.55)), anchor, 0.07, mats["cable"], cables)
    return group


# --------------------------------------------------------------------------
# skyline (Houhai / Nanshan)
# --------------------------------------------------------------------------
def build_skyline(mats, root):
    group = empty("Skyline_Nanshan_Group", root)
    glass = [mats["glass_a"], mats["glass_b"], mats["glass_c"]]
    keep_out = [(TOWER_POS, 14.0), (COCOON_POS, 32.0)]
    idx = 0
    for gx in range(-150, 151, 9):
        for gy in range(-100, -24, 9):
            x = gx + random.uniform(-2.5, 2.5)
            y = gy + random.uniform(-2.5, 2.5)
            if any((Vector((x, y, 0)) - c).length < r for c, r in keep_out):
                continue
            if random.random() < 0.18:
                continue
            # taller blocks cluster near the tower (Houhai CBD)
            near = max(0.0, 1.0 - (Vector((x, y, 0)) - TOWER_POS).length / 90)
            h = random.uniform(4, 12) + near * random.uniform(6, 20)
            w = random.uniform(3.0, 5.5)
            d = random.uniform(3.0, 5.5)
            box(f"Skyline_Building_{idx:03d}", (w, d, h), (x, y, h / 2),
                random.choice(glass), group, rotation_z=random.uniform(-0.15, 0.15))
            idx += 1
    return group


# --------------------------------------------------------------------------
# Hong Kong side hills (across the bay)
# --------------------------------------------------------------------------
def build_hk_hills(mats, root):
    bm = bmesh.new()
    nx, ny = 60, 14
    x0, x1, y0, y1 = -200.0, 200.0, 160.0, 230.0
    grid = []
    for j in range(ny + 1):
        row = []
        for i in range(nx + 1):
            x = x0 + (x1 - x0) * i / nx
            y = y0 + (y1 - y0) * j / ny
            edge = min(j / 3.0, 1.0)  # rise from the shoreline
            h = (6 * math.sin(x * 0.035) + 4 * math.sin(x * 0.09 + 1.3)
                 + 3 * math.cos(y * 0.12 + x * 0.02) + 10)
            h = max(h, 1.0) * edge + random.uniform(-0.6, 0.6) * edge
            row.append(bm.verts.new((x + random.uniform(-1, 1), y, max(h, -0.2))))
        grid.append(row)
    for j in range(ny):
        for i in range(nx):
            bm.faces.new((grid[j][i], grid[j][i + 1], grid[j + 1][i + 1], grid[j + 1][i]))
    bmesh.ops.triangulate(bm, faces=bm.faces)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    for f in bm.faces:
        if f.normal.z < 0:
            f.normal_flip()
    return mesh_object("HongKong_Hills_YuenLong", bm, mats["hills"], root, smooth=False)


# --------------------------------------------------------------------------
# camera / light / world (for the .blend and the preview render)
# --------------------------------------------------------------------------
def build_view():
    scene = bpy.context.scene
    world = bpy.data.worlds.new("Sky")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs["Color"].default_value = (0.62, 0.76, 0.90, 1)
    world.node_tree.nodes["Background"].inputs["Strength"].default_value = 0.9
    scene.world = world

    sun_data = bpy.data.lights.new("Sun", "SUN")
    sun_data.energy = 3.5
    sun = bpy.data.objects.new("Sun", sun_data)
    scene.collection.objects.link(sun)
    sun.rotation_euler = (math.radians(50), math.radians(10), math.radians(-35))

    cam_data = bpy.data.cameras.new("Camera")
    cam_data.lens = 32
    cam_data.clip_end = 2000
    cam = bpy.data.objects.new("Camera", cam_data)
    scene.collection.objects.link(cam)
    cam.location = (70.0, 95.0, 42.0)
    target = Vector((-10.0, -25.0, 10.0))
    cam.rotation_euler = (target - cam.location).to_track_quat("-Z", "Y").to_euler()
    scene.camera = cam


def main():
    reset_scene()
    mats = build_materials()
    root = empty("ShenzhenBay")
    build_chunsun(mats, root)
    build_chunjian(mats, root)
    build_ground_and_park(mats, root)
    build_bridge(mats, root)
    build_skyline(mats, root)
    build_hk_hills(mats, root)
    build_view()

    blend_path = os.path.join(OUT_DIR, "shenzhen_bay.blend")
    glb_path = os.path.join(OUT_DIR, "shenzhen_bay.glb")
    bpy.ops.wm.save_as_mainfile(filepath=blend_path)
    bpy.ops.export_scene.gltf(
        filepath=glb_path,
        export_format="GLB",
        export_yup=True,
        export_apply=True,
        export_cameras=False,
        export_lights=False,
    )
    print("wrote", blend_path)
    print("wrote", glb_path)

    if "--render" in sys.argv:
        scene = bpy.context.scene
        scene.render.engine = "CYCLES"
        scene.cycles.samples = 24
        scene.cycles.device = "CPU"
        scene.render.resolution_x, scene.render.resolution_y = 1280, 720
        scene.render.filepath = os.path.join(OUT_DIR, "preview.png")
        bpy.ops.render.render(write_still=True)
        print("wrote", scene.render.filepath)


if __name__ == "__main__":
    main()

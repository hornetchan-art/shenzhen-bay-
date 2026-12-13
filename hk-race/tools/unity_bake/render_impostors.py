"""Render billboard impostor views of CC0 Poly Haven trees with Blender (Cycles, CPU).

For each tree: 8 orthographic side views (every 45 deg) on a transparent background, the
tree's base at the bottom centre of a square frame. Output: <name>_<k>.png and a json with
the frame size in metres, so the game can map a view onto a quad of the right size.
Run: python render_impostors.py <out_dir> <tree.blend> [<tree.blend> ...]
"""
import bpy, json, math, os, sys
from mathutils import Vector

out = sys.argv[1]
blends = sys.argv[2:]
RES = 512
VIEWS = 8
os.makedirs(out, exist_ok=True)
meta = {}

for path in blends:
    name = os.path.splitext(os.path.basename(path))[0]
    bpy.ops.wm.open_mainfile(filepath=path)
    sc = bpy.context.scene
    objs = [o for o in sc.objects if o.type == 'MESH' and o.visible_get()]
    for o in list(sc.objects):
        if o.type in ('CAMERA', 'LIGHT'): bpy.data.objects.remove(o, do_unlink=True)
    # always a fresh world: some files carry an HDRI (directional light) on theirs
    world = bpy.data.worlds.new('imp'); sc.world = world; world.use_nodes = True
    bg = world.node_tree.nodes.get('Background') or world.node_tree.nodes.new('ShaderNodeBackground')
    # soft sky light only: identical lighting from every side, so all 8 views match
    bg.inputs[0].default_value = (0.78, 0.82, 0.88, 1); bg.inputs[1].default_value = 1.6
    out_node = world.node_tree.nodes.get('World Output') or world.node_tree.nodes.new('ShaderNodeOutputWorld')
    world.node_tree.links.new(bg.outputs[0], out_node.inputs[0])
    sun_d = bpy.data.lights.new('sun', 'SUN'); sun_d.energy = 0.0; sun_d.angle = math.radians(8)
    sun = bpy.data.objects.new('sun', sun_d); sc.collection.objects.link(sun)
    cam_d = bpy.data.cameras.new('cam'); cam_d.type = 'ORTHO'
    cam = bpy.data.objects.new('cam', cam_d); sc.collection.objects.link(cam); sc.camera = cam
    sc.render.engine = 'CYCLES'; sc.cycles.device = 'CPU'; sc.cycles.samples = 40; sc.cycles.use_denoising = True
    sc.cycles.max_bounces = 4; sc.cycles.transparent_max_bounces = 16
    sc.render.film_transparent = True
    sc.render.resolution_x = sc.render.resolution_y = RES; sc.render.resolution_percentage = 100
    sc.render.image_settings.file_format = 'PNG'; sc.render.image_settings.color_mode = 'RGBA'
    sc.view_settings.view_transform = 'Standard'; sc.view_settings.look = 'None'
    only = os.environ.get('ONLY', 'LOD0')
    for vi, obj in enumerate(objs):
        if only and only not in obj.name: continue
        lo = Vector((1e9, 1e9, 1e9)); hi = -lo
        for c in obj.bound_box:
            w = obj.matrix_world @ Vector(c)
            lo = Vector(map(min, lo, w)); hi = Vector(map(max, hi, w))
        size = hi - lo
        if size.z < 2.0:
            print('skip small', obj.name, tuple(round(v, 2) for v in size)); continue
        for o in sc.objects:   # everything else off (instancers, curves, other LODs)
            if o.type not in ('CAMERA', 'LIGHT'): o.hide_render = (o is not obj and o.parent is not obj)
        height = size.z; radius = max(size.x, size.y) / 2
        frame = max(height, 2 * radius) * 1.04
        cx, cy = (lo.x + hi.x) / 2, (lo.y + hi.y) / 2
        cam_d.ortho_scale = frame
        vname = name
        print(vname, obj.name, 'size', tuple(round(v, 2) for v in size), 'frame', round(frame, 2))
        centre = Vector((cx, cy, lo.z + frame / 2))
        for k in range(VIEWS):
            a = 2 * math.pi * k / VIEWS
            d = Vector((math.sin(a), -math.cos(a), 0))          # view k looks from -Y rotated by a
            cam.location = centre + d * (radius * 4 + 20)
            cam.rotation_euler = (-d).to_track_quat('-Z', 'Y').to_euler()
            # light from the camera's upper-left, so every view is lit the same way
            sun.rotation_euler = (math.radians(45), 0, a + math.radians(-35))
            sc.render.filepath = os.path.join(out, f'{vname}_{k}.png')
            bpy.ops.render.render(write_still=True)
        meta[vname] = {'frame': frame, 'height': height, 'radius': radius, 'source': name, 'object': obj.name}
        json.dump(meta, open(os.path.join(out, 'impostors.json'), 'w'), indent=1)
print('done', meta)

"""Render the 8-view impostors of the HD trees from the very same models as the near trees.

For each variant blend written by tree_models.py (in TRM1 order, models.json): 8 orthographic
side views, view k shot from (sin a, -cos a, 0) with a = k * 45 deg (the convention of
render_impostors.py and the TreeImpostor shaders), the camera centred horizontally on the
origin (= trunk base), the base on the bottom edge, ortho_scale = frame. Emission-only
materials (albedo x baked light), transparent film, 1024 px, 16 samples.
Writes <out>/views/<row>_<k>.png and <out>/impostors.json (frame, height per row).
Run: blender --background --factory-startup --python tree_impostors.py -- <out>
"""
import bpy, json, math, os, sys
from mathutils import Matrix, Vector

OUT = os.path.abspath(sys.argv[sys.argv.index('--') + 1:][0])
VIEWS, PX, SAMPLES = 8, 1024, 16
os.makedirs(os.path.join(OUT, 'views'), exist_ok=True)
models = json.load(open(os.path.join(OUT, 'models.json')))
rows = []
for row, m in enumerate(models):
    bpy.ops.wm.open_mainfile(filepath=os.path.join(OUT, 'variants', f'{m["name"]}.blend'))
    sc = bpy.context.scene
    for o in list(sc.objects):
        if o.type in ('CAMERA', 'LIGHT'): bpy.data.objects.remove(o, do_unlink=True)
    w = bpy.data.worlds.new('none'); sc.world = w
    w.node_tree.nodes['Background'].inputs[1].default_value = 0.0
    sc.render.engine = 'CYCLES'; sc.cycles.device = 'CPU'; sc.cycles.samples = SAMPLES
    sc.render.threads_mode = 'FIXED'; sc.render.threads = 4
    sc.cycles.use_denoising = False
    sc.cycles.max_bounces = 0
    sc.cycles.diffuse_bounces = sc.cycles.glossy_bounces = sc.cycles.transmission_bounces = 0
    sc.cycles.transparent_max_bounces = 64
    sc.render.film_transparent = True
    sc.render.resolution_x = sc.render.resolution_y = PX; sc.render.resolution_percentage = 100
    sc.render.image_settings.file_format = 'PNG'; sc.render.image_settings.color_mode = 'RGBA'
    sc.view_settings.view_transform = 'Standard'; sc.view_settings.look = 'None'
    frame, height, radius = m['frame'], m['height'], m['radius']
    cd = bpy.data.cameras.new('cam'); cd.type = 'ORTHO'; cd.ortho_scale = frame
    cd.clip_start = 0.1; cd.clip_end = radius * 8 + 60
    cam = bpy.data.objects.new('cam', cd); sc.collection.objects.link(cam); sc.camera = cam
    up = Vector((0, 0, 1))
    for k in range(VIEWS):
        a = 2 * math.pi * k / VIEWS
        d = Vector((math.sin(a), -math.cos(a), 0))
        right = up.cross(d)
        mw = Matrix((right, up, d)).transposed().to_4x4()
        mw.translation = Vector((0, 0, frame / 2)) + d * (radius * 4 + 20)
        cam.matrix_world = mw
        sc.render.filepath = os.path.join(OUT, 'views', f'{row}_{k}.png')
        bpy.ops.render.render(write_still=True)
    rows.append({'row': row, 'name': m['name'], 'slot': m['slot'], 'k': m['k'], 'frame': frame, 'height': height})
    print('IMPOSTOR', row, m['name'], 'frame', round(frame, 3))
json.dump({'views': VIEWS, 'px': PX, 'rows': rows}, open(os.path.join(OUT, 'impostors.json'), 'w'), indent=1)
print('done', len(rows), 'rows')

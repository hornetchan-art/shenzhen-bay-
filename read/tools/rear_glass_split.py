#!/usr/bin/env python3
"""Split the rear-window faces out of the GlassTint slot into their own
RearGlass slot (lan 2027-01-02: 后玻璃不是整块，是后玻璃那块 - only that
rear-glass piece is 0.5 dark glass; the rest of the glass stays dark).
Rear = GlassTint faces whose centroid z < -150 cm (both cars are baked to
real cm, nose +z). Usage: rear_glass_split.py <in.fbx> <out.fbx>"""
import copy, importlib.util, math, sys
spec = importlib.util.spec_from_file_location("u", "read/tools/u8_bake_frame.py")
u = importlib.util.module_from_spec(spec); spec.loader.exec_module(u)
path, out = sys.argv[1], sys.argv[2]
ver, roots, footer = u.parse(open(path, 'rb').read()); nodes = list(u.walk(roots))
def find(n): return next(x for x in nodes if x.name == n)
verts = find('Vertices').props[0][1][1]; V = [verts[i:i+3] for i in range(0, len(verts), 3)]
idx = find('PolygonVertexIndex').props[0][1][1]
faces = []; cur = []
for i in idx:
    if i < 0: cur.append(~i); faces.append(cur); cur = []
    else: cur.append(i)
lem = find('LayerElementMaterial')
mats_node = next(c for c in lem.children if c.name == 'Materials')
mats = list(mats_node.props[0][1][1])
names = [n.props[1][1].split('\x00')[0] for n in nodes if n.name == 'Material']
glass = names.index('GlassTint')
rear = names.index('RearGlass') if 'RearGlass' in names else len(names)
moved = 0
for fi, f in enumerate(faces):
    if mats[fi] not in (glass, rear): continue
    cz = sum(V[i][2] for i in f) / len(f)
    a, b, d = V[f[0]], V[f[1]], V[f[2]]
    uu = [b[i]-a[i] for i in range(3)]; vv = [d[i]-a[i] for i in range(3)]
    nz = uu[0]*vv[1] - uu[1]*vv[0]
    nl = math.sqrt(sum(x*x for x in [uu[1]*vv[2]-uu[2]*vv[1], uu[2]*vv[0]-uu[0]*vv[2], nz])) or 1
    # rear-facing only: rear quarter windows (side-facing, z < -150 on the
    # SUV) are not the rear-glass piece and stay in GlassTint
    if cz < -150 and nz / nl < -0.35:
        mats[fi] = rear; moved += 1
    else:
        mats[fi] = glass
print(path, 'materials', names, 'rear faces -> RearGlass', moved)
if not moved: sys.exit(1)
mats_node.props[0] = ('i', (1, mats))
if rear == len(names):
    # clone the GlassTint material node as RearGlass, connect it to the model
    objects = next(n for n in roots if n.name == 'Objects')
    glass_node = [n for n in nodes if n.name == 'Material'][glass]
    m = copy.deepcopy(glass_node)
    mid = 900000101
    m.props[0] = ('L', mid); m.props[1] = ('S', 'RearGlass\x00\x01Material')
    objects.children.append(m)
    model = find('Model'); model_id = model.props[0][1]
    conns = next(n for n in roots if n.name == 'Connections')
    conns.children.append(u.Node('C', [('S', 'OO'), ('L', mid), ('L', model_id)], []))
for n in u.walk(roots):
    if n.name == 'ObjectType' and n.props[0][1] == 'Material':
        for c in n.children:
            if c.name == 'Count': c.props[0] = ('I', rear + 1)
open(out, 'wb').write(u.write(ver, roots, footer))
print('wrote', out)

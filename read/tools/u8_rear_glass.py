#!/usr/bin/env python3
"""Water SUV rear glass = the ORIGINAL rear-window faces in the GlassTint
slot (lan 2027-01-01 correction: 玻璃不贴合，原来那块改成0.5深色玻璃，
不要加新片 - the added pane did not fit; same for the MPV).

Input must be a pre-cut FBX (original window faces still present, e.g.
night16's u8_car.fbx). The added rear pane + liner faces (GlassTint/
CockpitDark, centre rear) are removed; the original rear-window faces
(body material, rear upper area, rear-facing, dark/grey texture - tailgate
paint and tail lights stay) move to GlassTint (alpha 0.5 in CarChoice).
Usage: u8_rear_glass.py <in.fbx> <out.fbx>
"""
import importlib.util, math, sys
from PIL import Image
spec = importlib.util.spec_from_file_location("u", "read/tools/u8_bake_frame.py")
u = importlib.util.module_from_spec(spec); spec.loader.exec_module(u)
path = sys.argv[1] if len(sys.argv) > 1 else 'Assets/Resources/u8_car.fbx'
out = sys.argv[2] if len(sys.argv) > 2 else path
ver, roots, footer = u.parse(open(path, 'rb').read()); nodes = list(u.walk(roots))
def find(n): return next(x for x in nodes if x.name == n)
verts = find('Vertices').props[0][1][1]; V = [verts[i:i+3] for i in range(0, len(verts), 3)]
idx_node = find('PolygonVertexIndex'); idx = idx_node.props[0][1][1]
faces = []; cur = []
for i in idx:
    if i < 0: cur.append(~i); faces.append(cur); cur = []
    else: cur.append(i)
lem = find('LayerElementMaterial')
mats_node = next(c for c in lem.children if c.name == 'Materials')
mats = mats_node.props[0][1][1]
uvs = find('UV').props[0][1][1]; UV = [uvs[i:i+2] for i in range(0, len(uvs), 2)]
uvidx_node = find('UVIndex'); uvidx = uvidx_node.props[0][1][1]
tex = Image.open('Assets/Resources/u8_car_tex.jpg').convert('RGB')
TW, TH = tex.size; TP = tex.load()
cut = set(); k = 0
for fi, f in enumerate(faces):
    fuv = [UV[uvidx[k+j]] for j in range(len(f))]; k += len(f)
    if mats[fi] != 0: continue
    c = [sum(V[i][a] for i in f) / len(f) for a in range(3)]
    a, b, d = V[f[0]], V[f[1]], V[f[2]]
    uu = [b[i]-a[i] for i in range(3)]; vv = [d[i]-a[i] for i in range(3)]
    n = [uu[1]*vv[2]-uu[2]*vv[1], uu[2]*vv[0]-uu[0]*vv[2], uu[0]*vv[1]-uu[1]*vv[0]]
    l = math.sqrt(sum(x*x for x in n)) or 1
    uu_ = sum(q[0] for q in fuv) / len(fuv) % 1; vv_ = sum(q[1] for q in fuv) / len(fuv) % 1
    r, g, bb = TP[int(uu_*(TW-1)), int((1-vv_)*(TH-1))]
    dark = r < 80 and g < 90 and bb < 110
    grey = r < 170 and abs(r-g) < 25 and abs(g-bb) < 25   # the baked grey window rectangle
    if abs(c[0]) < 84 and 128 < c[1] < 172 and c[2] < -195 and n[2]/l < -0.35 and (dark or grey):
        cut.add(fi)
print('rear window original faces -> GlassTint', len(cut))
if not cut:
    print('no original rear-window faces (already cut?) - use a pre-cut FBX'); sys.exit(1)
# added rear pane + liner: centre-rear GlassTint/CockpitDark faces
drop = set()
for fi, f in enumerate(faces):
    if mats[fi] in (1, 4):
        c = [sum(V[i][a] for i in f) / len(f) for a in range(3)]
        if abs(c[0]) < 10 and 130 < c[1] < 165 and c[2] < -200: drop.add(fi)
print('added rear pane/liner faces removed', len(drop))
nidx_node = find('NormalsIndex'); nidx = nidx_node.props[0][1][1]
kept, kept_mats, kept_nidx, kept_uvidx = [], [], [], []
k = 0
for fi, f in enumerate(faces):
    if fi not in drop:
        kept.append(f); kept_mats.append(5 if fi in cut else mats[fi])   # RearGlass slot (needs rear_glass_split.py material, or run that on the output)
        kept_nidx += nidx[k:k+len(f)]; kept_uvidx += uvidx[k:k+len(f)]
    k += len(f)
pvi = []
for f in kept: pvi += f[:-1] + [~f[-1]]
idx_node.props[0] = ('i', (1, pvi))
mats_node.props[0] = ('i', (1, kept_mats))
nidx_node.props[0] = ('i', (1, kept_nidx))
uvidx_node.props[0] = ('i', (1, kept_uvidx))
geo = find('Geometry'); geo.children = [c for c in geo.children if c.name != 'Edges']
open(out, 'wb').write(u.write(ver, roots, footer))
print('faces', len(faces), '->', len(kept), 'wrote', out)

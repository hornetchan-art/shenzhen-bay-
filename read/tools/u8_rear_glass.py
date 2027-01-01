#!/usr/bin/env python3
"""Cut the water SUV's original rear-window faces out (lan 2027-01-01:
SUV后玻璃也要抠了再加, same rule as the MPV rear glass).

The GlassTint rear pane + CockpitDark liner were added over the original
dark rear window (face at z=-216.7 cm) without cutting the window faces
behind it, so the textured grey window still showed through/around the
pane. This removes the original rear-window faces (body material, rear
upper area, rear-facing, dark texture colour - tailgate paint and tail
lights stay) and rebuilds the per-polygon-vertex normal/UV index arrays.
The existing glass pane + liner stay as the added glass. Idempotent:
refuses if no candidate faces remain (already cut).
"""
import importlib.util, math, sys
from PIL import Image
spec = importlib.util.spec_from_file_location("u", "read/tools/u8_bake_frame.py")
u = importlib.util.module_from_spec(spec); spec.loader.exec_module(u)
path = sys.argv[1] if len(sys.argv) > 1 else 'Assets/Resources/u8_car.fbx'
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
print('rear window faces cut', len(cut))
if not cut:
    print('already cut, nothing to do'); sys.exit(0)
nidx_node = find('NormalsIndex'); nidx = nidx_node.props[0][1][1]
kept, kept_mats, kept_nidx, kept_uvidx = [], [], [], []
k = 0
for fi, f in enumerate(faces):
    if fi not in cut:
        kept.append(f); kept_mats.append(mats[fi])
        kept_nidx += nidx[k:k+len(f)]; kept_uvidx += uvidx[k:k+len(f)]
    k += len(f)
pvi = []
for f in kept: pvi += f[:-1] + [~f[-1]]
idx_node.props[0] = ('i', (1, pvi))
mats_node.props[0] = ('i', (1, kept_mats))
nidx_node.props[0] = ('i', (1, kept_nidx))
uvidx_node.props[0] = ('i', (1, kept_uvidx))
geo = find('Geometry'); geo.children = [c for c in geo.children if c.name != 'Edges']
open(path, 'wb').write(u.write(ver, roots, footer))
print('faces', len(faces), '->', len(kept), 'wrote', path)

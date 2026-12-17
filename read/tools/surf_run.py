"""Run a road_surface.py on the pickled context (dump_ctx.py) into OUT, then copy the other corridor
files from BASE so the scanners can read OUT.
    python surf_run.py road_surface.py CTX_PKL OUT BASE [x0,z0,x1,z1]
e.g. python surf_run.py ../../hk-race/tools/unity_bake/road_surface.py /projects/sandbox/work/rf/ctx.pkl \
         /projects/sandbox/work/tmp/surf_try /projects/sandbox/work/corr/base18 1000,4300,1500,4800
BASE: a full corridor_build.py output folder (read only); the bbox limits the surface chunks built.
The build arguments are corridor_build.py's road_surface.build call (keep the two in step).
"""
import sys, os, pickle, json, shutil, importlib.util, numpy as np
if len(sys.argv) < 5: sys.exit(__doc__)
RS, PKL, OUT, BASE = sys.argv[1:5]
BBOX = [float(v) for v in sys.argv[5].split(',')] if len(sys.argv) > 5 else None
c = pickle.load(open(PKL, 'rb'))
os.makedirs(OUT, exist_ok=True)
X0, Z0, STEPM, rows, cols = c['X0'], c['Z0'], c['STEPM'], c['rows'], c['cols']
built_share = (c['acc_b'] / 49.0) if c['LC'] else np.zeros((rows, cols))
world = c['world']; LAN = c['LAN']
fr_ = world['shenzhen']; pos_ = np.array(fr_['pos']); fw_ = np.array(fr_['fwd']); up_ = np.array(fr_['up'])
rt_ = np.array([up_[1] * fw_[2] - up_[2] * fw_[1], up_[2] * fw_[0] - up_[0] * fw_[2], up_[0] * fw_[1] - up_[1] * fw_[0]])
sc_ = fr_.get('scale', [1, 1, 1])
lan_bb = json.load(open(LAN))['bbox'] if LAN else None
def in_city(x, z):
    if lan_bb is None: return np.zeros(np.shape(x), bool)
    dx = np.asarray(x) - pos_[0]; dz = np.asarray(z) - pos_[2]
    lx = (dx * rt_[0] + dz * rt_[2]) / sc_[0]; lz = (dx * fw_[0] + dz * fw_[2]) / sc_[2]
    return (lx > lan_bb[0]) & (lx < lan_bb[2]) & (lz > lan_bb[1]) & (lz < lan_bb[3])
def urban_share(x, z):
    cc_ = np.clip(np.round((np.asarray(x) - X0) / STEPM).astype(int), 0, cols - 1); rr_ = np.clip(np.round((np.asarray(z) - Z0) / STEPM).astype(int), 0, rows - 1)
    return built_share[rr_, cc_]
sys.path.insert(0, os.path.dirname(os.path.abspath(RS)))
spec = importlib.util.spec_from_file_location('road_surface_x', RS)
rs = importlib.util.module_from_spec(spec); spec.loader.exec_module(rs)
for f in os.listdir(BASE):
    if f.startswith(('surface_', 'details_')) or f in ('rails.bytes', 'ground20.bytes', 'surface_index.json', 'debug.npz'): continue
    if not os.path.exists(f'{OUT}/{f}'): shutil.copy(f'{BASE}/{f}', f'{OUT}/{f}')
rs.build(dict(OUT=OUT, roads=c['road_list'], XY=c['XY'], Z=c['Z'], lifts=c['WL'], halfs=c['HW'], X0=X0, Z0=Z0, STEPM=STEPM, rows=rows, cols=cols,
              U=c['U'], sea=c['sea_f'], photo_zone=c['photo_zone'], tint3=c['tint3'], rock=c['rock'], geoid=c['GEOID_N'],
              in_city=in_city, urban_share=urban_share,
              in_shenzhen=lambda x, z: z > 12500 or (x < -6000 and z > 7800), bbox=BBOX))

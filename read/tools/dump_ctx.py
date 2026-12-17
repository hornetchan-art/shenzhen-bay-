"""Run corridor_build.py up to its road-surface call and pickle what road_surface.build needs
(for fast experiments with road_surface.py: surf_run.py). Run in the corridor work folder
(corridor_build.py's inputs, e.g. /projects/sandbox/work/corr):
    python dump_ctx.py OUT_PKL [--scratch DIR] [--build corridor_build.py]
e.g. python dump_ctx.py /projects/sandbox/work/rf/ctx.pkl --scratch /projects/sandbox/work/tmp/ctx_out
--scratch: corridor_build.py's output folder (it writes the route tracks, world.json, trees.bytes
there; default a temp folder); --build: default the repository's hk-race/tools/unity_bake/corridor_build.py.
"""
import sys, os, pickle, argparse, tempfile
ap = argparse.ArgumentParser(); ap.add_argument('out_pkl'); ap.add_argument('--scratch')
ap.add_argument('--build', default=os.path.join(os.path.dirname(os.path.abspath(__file__)), '../../hk-race/tools/unity_bake/corridor_build.py'))
A = ap.parse_args()
SRC = A.build; PKL = A.out_pkl
src = open(SRC, encoding='utf-8').read()
cut = src.index('# ---------------------------------------------------------------- ground + road surface (road_surface.py)')
sys.argv = ['corridor_build.py', A.scratch or tempfile.mkdtemp(prefix='ctx_out')]
sys.path.insert(0, os.path.dirname(os.path.abspath(SRC)))
g = {'__name__': 'cb'}
exec(compile(src[:cut], 'corridor_build_prefix', 'exec'), g)
keep = {k: g[k] for k in ('road_list', 'XY', 'Z', 'X0', 'Z0', 'STEPM', 'rows', 'cols', 'U', 'sea_f', 'photo_zone', 'tint3', 'rock',
                          'GEOID_N', 'world', 'LAN', 'LC', 'WL', 'HW')}   # WL, HW: lifts and halfs (round 1)
keep['acc_b'] = g.get('acc_b')
keep['LC'] = None if g['LC'] is None else True
pickle.dump(keep, open(PKL, 'wb'), protocol=4)
print('saved', PKL)

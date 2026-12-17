"""Per-road metadata (OSM id, name, tags) in roads.bytes order, for the --names option of roadscan.py and
roadspot.py: runs corridor_build.py up to its edge list (DEM loading included) and writes a JSON list.
Run in the corridor work folder (corridor_build.py's inputs, e.g. /projects/sandbox/work/corr):
    python roadinfo.py OUT_JSON [--scratch DIR]
e.g. python roadinfo.py /projects/sandbox/work/rf/roadinfo.json --scratch /projects/sandbox/work/tmp/roadinfo_out
--scratch: corridor_build.py's output folder argument (only created, nothing written; default a temp folder).
"""
import json, sys, os, argparse, tempfile
ap = argparse.ArgumentParser(); ap.add_argument('out_json'); ap.add_argument('--scratch')
A = ap.parse_args()
CB = os.path.join(os.path.dirname(os.path.abspath(__file__)), '../../hk-race/tools/unity_bake/corridor_build.py')
src = open(CB, encoding='utf-8').read()
cut = src.index('\n# edges\n')
pre = src[:cut]
old = "'name': t.get('name') or t.get('name:en') or ''})"
assert old in pre
pre = pre.replace(old, "'name': t.get('name') or t.get('name:en') or '', 'osm': w['id'], 'tags': t})")
sys.argv = ['corridor_build.py', A.scratch or tempfile.mkdtemp(prefix='roadinfo_out')]
sys.path.insert(0, os.path.dirname(CB))
g = {'__name__': 'cb'}
exec(compile(pre, 'corridor_build_prefix', 'exec'), g)
rl = g['road_list']
out = [{'i': i, 'osm': r['osm'], 'name': r['name'], 'en': r['tags'].get('name:en', ''), 'hw': r['tags'].get('highway', ''),
        'class': r['class'], 'link': r['link'], 'bridge': r['bridge'], 'tunnel': r['tunnel'], 'layer': r['layer'],
        'w': r['w'], 'lanes': r['lanes'], 'oneway': r['oneway'], 'n': len(r['nodes']), 'first': int(r['nodes'][0]), 'last': int(r['nodes'][-1])}
       for i, r in enumerate(rl)]
json.dump(out, open(A.out_json, 'w', encoding='utf-8'), ensure_ascii=False)
print('roads', len(out))

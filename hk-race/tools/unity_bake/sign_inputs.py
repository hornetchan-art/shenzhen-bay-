"""Snapshot the OSM nodes the road-sign bake needs (exit numbers and place names).

Downloads (skipped when already present) the openstreetmap.fr PBF extracts
  https://download.openstreetmap.fr/extracts/asia/china/hong_kong-latest.osm.pbf
  https://download.openstreetmap.fr/extracts/asia/china/guangdong-latest.osm.pbf
into DL (env SIGN_DL, default /projects/sandbox/work/signs/dl) and keeps the nodes inside
22.19-22.60 N, 113.85-114.30 E that are
  highway=motorway_junction       (exit numbers: ref, name, all tags kept)
  place=* with name:en or name:zh*  (Chinese / English place names to fill sign texts)
    python sign_inputs.py OUT
Outputs (OUT):
  sign_nodes.json   {"elements": [{"type": "node", "id", "lat", "lon", "tags"}]} sorted by id
                    (Overpass-like, so road_signs.py reads it like the corridor inputs)
  README.txt        sources, the extracts' replication timestamps (PBF header), download date,
                    licence (OpenStreetMap contributors, ODbL 1.0)
  SHA256SUMS        of the two files above (sha256sum -c)
Prints node counts per kind and per region (InShenzhen rule on the corridor_build.py world frame).
Pack as read/data/sign-inputs.tar.gz:  tar -czf sign-inputs.tar.gz -C <parent of OUT> sign-inputs
"""
import json, math, sys, os, hashlib, datetime, subprocess
import numpy as np
import osmium

OUT = sys.argv[1] if len(sys.argv) > 1 else 'sign-inputs'
DL = os.environ.get('SIGN_DL', '/projects/sandbox/work/signs/dl')
BASE = 'https://download.openstreetmap.fr/extracts/asia/china/'
EXTRACTS = ['hong_kong-latest.osm.pbf', 'guangdong-latest.osm.pbf']
BBOX = (22.19, 22.60, 113.85, 114.30)       # lat0, lat1, lon0, lon1

# geodesy copied from corridor_build.py (h = 0)
ORIGIN = (22.40, 114.04)
A, F = 6378137.0, 1 / 298.257223563
E2 = F * (2 - F)

def ecef(lat, lon, h):
    la, lo = np.radians(lat), np.radians(lon)
    n = A / np.sqrt(1 - E2 * np.sin(la) ** 2)
    return np.stack([(n + h) * np.cos(la) * np.cos(lo), (n + h) * np.cos(la) * np.sin(lo), (n * (1 - E2) + h) * np.sin(la)], -1)

def enu_rot(lat, lon):
    la, lo = math.radians(lat), math.radians(lon)
    return np.array([[-math.sin(lo), math.cos(lo), 0],
                     [-math.sin(la) * math.cos(lo), -math.sin(la) * math.sin(lo), math.cos(la)],
                     [math.cos(la) * math.cos(lo), math.cos(la) * math.sin(lo), math.sin(la)]])

O = ecef(ORIGIN[0], ORIGIN[1], 0.0); R = enu_rot(*ORIGIN)
def to_world(lat, lon, h):          # -> (e, n, u)
    return (ecef(np.asarray(lat, float), np.asarray(lon, float), np.asarray(h, float)) - O) @ R.T

def in_shenzhen(x, z):              # CorridorWorld.InShenzhen
    return z > 12500 or (x < -6000 and z > 7800)

def download(name):
    path = os.path.join(DL, name)
    if os.path.exists(path):
        return path
    os.makedirs(DL, exist_ok=True)
    print('download', BASE + name, flush=True)
    # hard limit on the whole transfer (the 197 MB extract took 7 s on 2026-12-17)
    subprocess.run(['curl', '-fL', '--retry', '2', '--connect-timeout', '30', '--max-time', '900',
                    '-sS', '-o', path + '.part', BASE + name], check=True)
    os.replace(path + '.part', path)
    return path

def wanted(tags):
    if tags.get('highway') == 'motorway_junction':
        return 'junction'
    if 'place' in tags and ('name:en' in tags or any(k.startswith('name:zh') for k in tags)):
        return 'place'
    return None

def main():
    os.makedirs(OUT, exist_ok=True)
    nodes, stamps = {}, {}
    for name in EXTRACTS:
        path = download(name)
        fp = osmium.FileProcessor(path, osmium.osm.NODE).with_filter(osmium.filter.KeyFilter('highway', 'place'))
        h = fp.header
        stamps[name] = (h.get('osmosis_replication_timestamp', '') or h.get('timestamp', ''),
                        h.get('osmosis_replication_sequence_number', ''), os.path.getsize(path))
        n0 = len(nodes)
        for o in fp:
            loc = o.location
            if not loc.valid():
                continue
            lat, lon = loc.lat, loc.lon
            if not (BBOX[0] <= lat <= BBOX[1] and BBOX[2] <= lon <= BBOX[3]):
                continue
            tags = {t.k: t.v for t in o.tags}
            if wanted(tags) is None:
                continue
            nodes[o.id] = {'type': 'node', 'id': o.id, 'lat': round(lat, 7), 'lon': round(lon, 7), 'tags': tags}
        print(f'{name}: replication {stamps[name][0]} seq {stamps[name][1]}, {len(nodes) - n0} new nodes', flush=True)
    els = [nodes[k] for k in sorted(nodes)]
    with open(os.path.join(OUT, 'sign_nodes.json'), 'w', encoding='utf-8') as f:
        json.dump({'elements': els}, f, ensure_ascii=False, separators=(',', ':'))

    # counts per kind and region
    cnt = {(k, r): 0 for k in ('junction', 'junction_ref', 'place') for r in ('Shenzhen', 'Hong Kong')}
    if els:
        w = to_world([e['lat'] for e in els], [e['lon'] for e in els], np.zeros(len(els)))
        for e, (x, z) in zip(els, w[:, :2]):
            reg = 'Shenzhen' if in_shenzhen(x, z) else 'Hong Kong'
            k = wanted(e['tags'])
            cnt[(k, reg)] += 1
            if k == 'junction' and 'ref' in e['tags']:
                cnt[('junction_ref', reg)] += 1
    today = datetime.date.today().isoformat()
    lines = ['OSM nodes for the road-sign bake (hk-race/tools/unity_bake/sign_inputs.py).', '',
             f'bbox: {BBOX[0]}-{BBOX[1]} N, {BBOX[2]}-{BBOX[3]} E',
             'kept: highway=motorway_junction (all tags); place=* with name:en or name:zh*', '',
             f'downloaded: {today}', 'sources (extracts by openstreetmap.fr):']
    for name in EXTRACTS:
        ts, seq, size = stamps[name]
        lines.append(f'  {BASE}{name}  replication timestamp {ts}, sequence {seq}, {size} bytes')
    lines += ['', f'nodes: {len(els)}']
    for r in ('Shenzhen', 'Hong Kong'):
        lines.append(f'  {r}: motorway_junction {cnt[("junction", r)]} (with ref {cnt[("junction_ref", r)]}), place {cnt[("place", r)]}')
    lines += ['', 'Data (c) OpenStreetMap contributors, ODbL 1.0 (https://www.openstreetmap.org/copyright).', '']
    with open(os.path.join(OUT, 'README.txt'), 'w', encoding='utf-8') as f:
        f.write('\n'.join(lines))
    sums = []
    for fn in ('sign_nodes.json', 'README.txt'):
        with open(os.path.join(OUT, fn), 'rb') as f:
            sums.append(f'{hashlib.sha256(f.read()).hexdigest()}  {fn}\n')
    with open(os.path.join(OUT, 'SHA256SUMS'), 'w') as f:
        f.writelines(sums)
    print(f'nodes {len(els)} -> {OUT}')
    for r in ('Shenzhen', 'Hong Kong'):
        print(f'  {r}: junction nodes {cnt[("junction", r)]} (with ref {cnt[("junction_ref", r)]}), place nodes {cnt[("place", r)]}')

if __name__ == '__main__':
    main()

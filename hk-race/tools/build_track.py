"""Write hk-race/track.json: Peak Road centreline (local ENU metres) + frame origin."""
import json, os, sys
from geo import ORIGIN_LAT, ORIGIN_LON

out = sys.argv[1] if len(sys.argv) > 1 else 'track.json'
p = json.load(open('profile.json'))
pts = [[round(x, 2), round(y, 2), round(z, 2)] for x, y, z in zip(p['x'], p['y'], p['z'])]
json.dump({
    'name': 'Peak Road 山顶道',
    'source': 'Centreline: OpenStreetMap contributors (ODbL). Heights: sampled from LandsD 3D Visualisation Map.',
    'origin': {'lat': ORIGIN_LAT, 'lon': ORIGIN_LON},
    'frame': 'ENU metres from origin on the WGS84 ellipsoid: [east, north, up]',
    'step': p['step'],
    'points': pts,
}, open(out, 'w'), separators=(',', ':'))
print('wrote', out, len(pts), 'points', os.path.getsize(out), 'bytes')

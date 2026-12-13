# Peak Road photomesh bake for Unity

Produces `Assets/PeakRoad/Resources/PeakRoad/` (tiles, tileindex.json) from the LandsD 3D Visualisation Map.

```bash
cd hk-race/tools            # geo.py, road.py, track.json live one level up
python unity_bake/plan2.py selection.json          # picks 676 tiles by distance band, caches downloads in ./cache
cd unity_bake && npm install
cp node_modules/three/examples/jsm/libs/basis/basis_transcoder.js basis_transcoder.cjs
TILE_CACHE=../cache TRACK=../../track.json node --max-old-space-size=12000 bake.mjs ../selection.json out
for f in out/*.bytes; do gzip -9 -n -c "$f" > ../../../Assets/PeakRoad/Resources/PeakRoad/tiles/$(basename $f); done
cp out/*.jpg ../../../Assets/PeakRoad/Resources/PeakRoad/tiles/ && cp out/tiles.json ../../../Assets/PeakRoad/Resources/PeakRoad/tileindex.json
```

Bands (distance from the road → max geometricError → triangle cap per tile / texture size):
≤70 m → 1.6 → 6000 / 1024; ≤300 m → 6 → 3000 / 512; ≤1.2 km → 25 → 2500 / 512; ≤4.5 km → 110 → 4000 / 512.
Result: 100 M → 2.6 M triangles, the carriageway carved out (same rule as hk-race's shader).

Data © 香港特別行政區政府地政總署, via CSDI (free for commercial and non-commercial use with attribution).

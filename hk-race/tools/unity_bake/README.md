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

Near-road scenery (terrain, trees, buildings) replaces the photomesh within 62 m of the road:

```bash
python unity_bake/hk_scene.py scene_out      # needs selection.json + cache, track.json, peak_buildings.json (OSM footprints)
CARVE_RADIUS=62 TILE_CACHE=../cache TRACK=../../track.json node bake.mjs ../selection.json out   # photomesh with the corridor removed
# gzip scene_out/terrain_*.bytes + trees.bytes into Assets/PeakRoad/Resources/PeakRoad/scene/, copy buildings.json
```

hk_scene.py: DSM from photomesh vertices (1 m), DTM by morphological opening (15 m) with OSM buildings masked,
trees at canopy-height maxima (DSM - DTM > 3 m) plus understorey fill, building heights from the DSM.
`peak_osm_buildings.json` is the OSM footprint snapshot used (© OpenStreetMap contributors, ODbL).

Bands (distance from the road → max geometricError → triangle cap per tile / texture size):
≤70 m → 1.6 → 6000 / 1024; ≤300 m → 6 → 3000 / 512; ≤1.2 km → 25 → 2500 / 512; ≤4.5 km → 110 → 4000 / 512.
Result: 100 M → 2.6 M triangles, the carriageway carved out (same rule as hk-race's shader).

Data © 香港特別行政區政府地政總署, via CSDI (free for commercial and non-commercial use with attribution).

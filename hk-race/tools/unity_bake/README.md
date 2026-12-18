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

## Corridor world (深港全程: Shenzhen Bay → The Peak, one map)

`corridor_build.py` builds the merged map (`Assets/PeakRoad/Resources/Corridor`, loaded by `CorridorWorld.cs`):
the OSRM route from Shenzhen Bay to The Peak, every OSM road within 150 m of it plus lan's Shenzhen Bay
network, ground heights, terrain, and the frames that place the Peak Road map and lan's city in one world
(ENU metres from 22.40 N 114.04 E; y includes the earth's curvature).

Inputs, in the working folder:

| file | source |
|---|---|
| `route.json` | OSRM `route/v1/driving` Shenzhen Bay → The Peak, `steps=true&geometries=geojson&overview=full` |
| `corridor_osm.json` | Overpass: `way["highway"~"^(motorway\|trunk\|primary\|secondary\|tertiary\|unclassified\|residential)(_link)?$"](around:150, <route points>); out geom;` (chunked; mirror maps.mail.ru) |
| `sz_osm.json` | the same highway classes over lan's city bbox (22.47–22.58 N, 113.84–114.00 E) |
| `sz_east_osm.json` | the same over Futian (22.495–22.575 N, 113.96–114.035 E), so the Binhai Ave run reaches its finish |
| `worldcover/WC_N21E111.tif`, `worldcover/WC_N21E114.tif` | ESA WorldCover 2021 v200 10 m land cover (AWS `esa-worldcover`, CC BY 4.0) |
| `dem_N22_00_E113_00.tif`, `dem_N22_00_E114_00.tif` | Copernicus GLO-30 DEM (AWS open data `copernicus-dem-30m`) |
| `hk_dtm/Digital Terrain Model.tif` | LandsD 5 m DTM from CSDI (static.csdi.gov.hk) |
| `hk_track.json` | `hk-race/track.json` |

```bash
PHOTO_TILES=../../../Assets/PeakRoad/Resources/PeakRoad LAN_GAME_DATA=../../../Assets/Resources/game_data.json \
  WORLDCOVER=worldcover python corridor_build.py out
python corridor_check.py out        # drive the route with the game's road-level rules
# gzip -9 -n out/roads.bytes out/heightgrid.bytes out/trees.bytes out/terrain_*.bytes into Resources/Corridor/ (same names),
# copy out/world.json and out/route_track.json
```

Heights: Hong Kong land from the LandsD DTM (ellipsoidal = DTM − 4.1 m, calibrated on the Peak Road photomesh;
the DTM is 0 over the sea and over Shenzhen, so only cells > 0.5 m are used); elsewhere Copernicus with a
150 m grey opening restricted to land (removes buildings, keeps coastlines) + geoid −3.0 m. Roads are sampled
every ≤ 10 m and smoothed along the network (σ ≈ 65 m); bridges and tunnels are interpolated between their ground
anchors (sparse harmonic solve) with clearances as obstacles: bridges 5.5 m over crossing roads of a lower OSM
layer and 12 m over the sea; tunnels 7.5 m under the ground and the roads above them, 12 m under the sea; spread
at ≤ 6 % and never steeper than 12 % from the nearest anchor. Ways with `layer ≥ 1` count as bridges; the last
≤ 80 m of road before a land tunnel (to the first junction) descends with it, because OSM tags only the covered
part. At forks and merges, a branch (a ramp, or the smaller road) that shares a node with its trunk is held at
the trunk's height while their carriageways overlap and eases into its own profile over the next 40 m (OSM gives
each line its own profile, so ramps rose up to 1.3 m beside the main road and the car stepped up when it changed
road; on the route the steps over 0.5 m went from 9 to 1). The 60 m terrain is cut under every road (vertices above a road sample take the drop in proportion to
their height above it) and where the ground would show inside a tunnel (portal mouths; the game draws tunnels
from the inside only), and it is sunk 8 m under the Peak photomesh bands 0–1 (no off-road driving there).
Water is drawn only over sea cells, so road cuttings below sea level stay dry.

Data: © OpenStreetMap contributors (ODbL), route by OSRM; Copernicus DEM © DLR e.V. 2010–2014 and © Airbus
Defence and Space GmbH 2014–2018, provided under COPERNICUS by the European Union and ESA; LandsD DTM and
photomesh © 香港特別行政區政府地政總署 via CSDI.

## Corridor buildings (real Hong Kong buildings from the LandsD photomesh)

Along the Hong Kong part of the corridor route the buildings come from the LandsD photomesh: only
the triangles of OSM building footprints (`buildings_bake.json`, written by `corridor_build.py`) are
kept, so ground, roads, trees and bridges stay the game's own. Each building is moved vertically so
its street level (measured from the photomesh around it) sits on the game's terrain.

```bash
ROUTE=route.json TILE_CACHE=../cache python plan_corridor.py 9500 51300 '[[90, 3.0, 0], [200, 6.0, 1]]' selection_hk.json
#   3,334 tiles, 86 M triangles, ~4 GB download (cached)
TILE_CACHE=../cache TRACK=../../track.json node --max-old-space-size=14000 bake_buildings.mjs selection_hk.json out/buildings_bake.json photo_out
#   1,540 tiles with buildings, 3.7 M triangles, 72 MB geometry + 27 MB textures; 3,807 of 4,534 buildings
cp photo_out/photo_buildings.json .            # then run corridor_build.py again: those buildings get no box
for f in photo_out/*.bytes; do gzip -9 -n -c "$f" > ../../../Assets/PeakRoad/Resources/Corridor/photo/tiles/$(basename $f); done
cp photo_out/*.jpg ../../../Assets/PeakRoad/Resources/Corridor/photo/tiles/ && cp photo_out/tiles.json ../../../Assets/PeakRoad/Resources/Corridor/photo/tileindex.json
```

Inputs for `corridor_build.py` added in this step: `hk_buildings_osm.json` (Overpass `way["building"](around:320, <route
points south of the Shenzhen Bay Bridge mid-span>); out geom;`), `photo_buildings.json` (above) and `binhai_route.json`
(OSRM `route/v1/driving` through 9 points of the old Binhai track with `bearings=<heading>,30` and `continue_straight=true`,
so it stays on the eastbound carriageway; written as `binhai_track.json`).

Photomesh © 香港特別行政區政府地政總署 via CSDI; footprints © OpenStreetMap contributors (ODbL).

## Corridor ground and road surface (road_surface.py)

`corridor_build.py` calls `road_surface.py` (needs `pip install shapely triangle`), which replaces the 60 m terrain
chunks, the per-road ribbons and the verges with one seamless surface per 240 m cell: a constrained Delaunay
triangulation (Shewchuk's Triangle) of the terrain points and the outlines of the asphalt (union of all roads on
the ground, so junctions are one surface and roads never lie on top of each other), sidewalks (urban roads, 2–3 m,
15 cm kerb) and tunnel openings. The ground blends to the height of the nearest road within 30 m and covers tunnels
(no more digging under roads, which left pits). Lane markings are separate strips cut where other roads cross;
W-beam guardrails follow the outline of expressways (motorway, trunk, links) with gaps where other roads join.
Output: `surface_XX_YY.bytes`, `details_XX_YY.bytes`, `surface_index.json`, `ground20.bytes` (20 m ground raster
for the game's physics); gzip the `.bytes` into `Resources/Corridor` like the others.

Hong Kong Island: `hki_roads_osm.json` and `hki_buildings_osm.json` are Overpass `way["highway"~...](poly:"...")` and
`way["building"](poly:"...")` over a polygon around the island (north edge in the harbour). The terrain grid now
reaches x 23.4 km, z −24 km (Chai Wan, Stanley), the WorldCover window 22.18 N / 114.28 E.

Buildings: every OSM footprint is a clean box in the game; `bake_buildings.mjs` measures each photomesh building's
height (97th percentile above the street) and wall/roof colours (median texels) into `photo_buildings.json`, and
writes PRT2 tiles that carry each vertex's building centre. The game shows the box within 190 m and beyond 1 km and
the photomesh in between, switching per building with a dithered cross-fade (`PeakRoad/BuildingNear`,
`PeakRoad/BuildingFar`).

## HD trees (深港全程 near models + impostors, Blender 5.3.1)

Source: the CC0 Poly Haven trees island_tree_01, island_tree_02, island_tree_03 and jacaranda_tree. `W` is a work
dir outside the repo (here `/projects/sandbox/work/trees`); `blender` is Blender 5.3.1, Cycles on the CPU (4 threads).

```bash
python tree_fetch.py $W/src
# -> $W/src/<asset>/<asset>_1k.blend + textures/, SHA256SUMS, sources.json (urls, sha256, authors, CC0)
blender --background --factory-startup --python tree_models.py -- $W/src $W/out [--only <asset>]
# -> 24 variants (island_tree_01 x10, island_tree_02 x2, island_tree_03 x2, jacaranda_tree x10): re-seeded leaf
#    scatter, one textured card per leaf cluster, decimated trunk, crown scale/lean/mirror/leaf colour, sky light
#    baked into vertex colours. out/variants/*.blend|npz|json, sprites/, bark/, parts.json, models.json,
#    tree_models.trm (raw TRM1), preview/<variant>.png and preview/contact.png (with each Poly Haven LOD1)
blender --background --factory-startup --python tree_impostors.py -- $W/out
# -> out/views/<row>_<view>.png (24 x 8 orthographic views, 1024 px, view k from (sin a, -cos a), a = k * 45 deg),
#    out/impostors.json
python tree_pack.py $W/out --install ../../../Assets/PeakRoad/Resources/PeakRoad/trees
# -> tree_parts_4x5.png (2048x2560), tree_impostors_8x24.png (4096x12288, 512 px per view), tree_models.bytes
#    (gzip -n TRM1; tree_pack.py's read_trm is the reference reader), report.md/json; exits 1 if a check fails
#    (TRM1 layout, budgets <= 3000 / 5500 tris, mean <= 4000, colour and coverage within 0.9-1.1 of tree_atlas.png)
```

## Road signs (sign_inputs.py, sign_models.py, sign_faces.py, road_signs.py)

Direction, street-name and speed-limit signs on the corridor world, placed offline on the installed
`Resources/Corridor` data; the game re-checks every sign at load (`RoadSigns.cs`). Work dir
`S=/projects/sandbox/work/signs`, worktree `WT`. Commands as run on 2026-12-17:

```bash
# 1. OSM nodes (exit refs, place names) from the openstreetmap.fr PBF extracts -> sign_nodes.json
$S/venv/bin/python $WT/hk-race/tools/unity_bake/sign_inputs.py $S/inputs/sign-inputs
tar -czf $WT/read/data/sign-inputs.tar.gz -C $S/inputs sign-inputs
#   3,012 nodes: Shenzhen 129 junctions (76 with ref), 564 places; Hong Kong 312 (303), 2,007

# 2. Structures in Blender 5.2.6 (SGM1); prints "models ok" with the triangles per model
LD_LIBRARY_PATH=$S/syslibs/root/usr/lib64 $S/blender/blender -b --factory-startup -t 4 \
  --python $WT/hk-race/tools/unity_bake/sign_models.py -- $S/models
gzip -9 -n -c $S/models/sign_models.bytes > $WT/Assets/PeakRoad/Resources/Corridor/sign_models.bytes

# 3. Face sample sheet (every kind x region) to check styles and fonts
$S/venv/bin/python $WT/hk-race/tools/unity_bake/sign_faces.py $S/bake/faces

# 4. Placement + atlases (~57 s), the independent check, install
OMP_NUM_THREADS=4 MPLCONFIGDIR=$S/tmp $S/venv/bin/python $WT/hk-race/tools/unity_bake/road_signs.py \
  --corridor $WT/Assets/PeakRoad/Resources/Corridor --osm /projects/sandbox/work/inputs/corridor-inputs \
  --nodes $S/inputs/sign-inputs/sign_nodes.json --lan $WT/Assets/Resources/game_data.json \
  --models $S/models/sign_models.json --fonts $S/fonts $S/bake/out07
$S/venv/bin/python $WT/read/tools/signscan.py $WT/Assets/PeakRoad/Resources/Corridor $S/bake/out07 \
  --json $S/bake/out07/signscan.json          # 'violations: road 0, building 0, deck 0, support 0, tunnel 0, water 0, photo 0'
gzip -9 -n -c $S/bake/out07/signs.bytes > $WT/Assets/PeakRoad/Resources/Corridor/signs.bytes
cp $S/bake/out07/sign_atlas_0.png $S/bake/out07/sign_atlas_1.png $WT/Assets/PeakRoad/Resources/PeakRoad/signs/

# 5. Comparison composites (CI face shot | baked face | references); --faces-only without shots
$S/venv/bin/python $WT/read/tools/signcompare.py $S/shots/sign $S/refs $S/bake/out07 $S/compare --faces-only
```

Fonts in `$S/fonts` (OFL, rendered into the atlases only): `NotoSansSC[wght].ttf`, `NotoSansTC[wght].ttf`,
`NotoSans[wdth,wght].ttf` from `https://github.com/google/fonts/raw/main/ofl/`. Re-run step 4 after every road
re-bake (step 1-3 outputs stay). road_signs.py exits 1 if a sign text line is only brackets, punctuation or one
letter, or has one language missing (sign_faces.text_problems). Bake out07 (installed; road-fix's final data out19, after merging main
00c7236): 5,811 signs (direction 234, street 5,196, speed 381; 231 mounted on bridge decks, 7 shifted out of tunnels), two 4096² atlases. Formats SGM1 / SGN1: `read/SYSTEM.md` §7.

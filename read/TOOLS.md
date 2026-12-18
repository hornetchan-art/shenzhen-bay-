# 工具说明

写于 2026-12-15。仓库里已有的工具没有复制到这里（免得两份不同步），下面写了路径和用法；以前只在开发机上的脚本放在 `read/tools/`。

## 1. 环境

| 工具 | 版本 | 用在 |
|---|---|---|
| Python | 3.11，包见 `tools/requirements.txt`（numpy、scipy、shapely、triangle、pillow、matplotlib、fonttools、pyproj、tifffile、imagecodecs、mapbox_earcut） | 所有数据管线和检查脚本 |
| Node | ≥ 24（用过 24.23） | `bake.mjs`、`bake_buildings.mjs`（实景网格解码）：在 `hk-race/tools/unity_bake` 里 `npm install`，再 `cp node_modules/three/examples/jsm/libs/basis/basis_transcoder.js basis_transcoder.cjs` |
| .NET SDK | ≥ 8（用过 9.0） | `tools/cscheck` 编译检查 |
| Blender | 5.3.1，`blender --background --factory-startup --python <脚本> -- <参数>`，Cycles CPU（共用机器上 `threads_mode='FIXED'`、4 线程）；旧的 `render_impostors.py` 仍是 `bpy` 模块写法 `python render_impostors.py ...`（只用于旧图集 `tree_atlas.png`） | 高清树管线（`tree_models.py`、`tree_impostors.py`）和旧公告板树 |
| Blender | 5.2.6 LTS（Linux x64 发布包，解压在 `/projects/sandbox/work/signs/blender`），无界面运行 | `sign_models.py`（路牌的立柱、悬臂、门架） |
| Python 包（路牌） | `osmium`（pyosmium 4.4.0）、`pypinyin` 0.55.0、`opencc-python-reimplemented` 0.1.7，已写进 `requirements.txt` | `sign_inputs.py`（读 PBF）、`road_signs.py`（深圳英文补拼音、香港中文转港式繁体） |
| Unity | 6000.3.30f1 | 只在 CI 里（GameCI 的 Docker 镜像）；开发机上没有 |

在 Kiro 沙箱里：

```bash
python3 -m venv /projects/sandbox/work/venv && /projects/sandbox/work/venv/bin/pip install -r read/tools/requirements.txt
export MPLCONFIGDIR=/projects/sandbox/work/tmp          # matplotlib 要一个可写目录
```

沙箱的主目录是只读的（dotnet 会报 `Read-only file system: /root/.dotnet`）；`tools/cscheck/check.sh` 发现这种情况会自动改用 `/projects/sandbox/work` 下的 `dotnethome`、`nuget`、`tmp`。

沙箱里 `/tmp` 的文件到下一个命令可能就不见了，临时文件放 `/projects/sandbox/work/tmp`。

沙箱的 `/` 是只读的，装不了 Blender 要的系统库（libX11、libXrender、libSM 等）。这些库是从 AL2023 的 RPM 包里解出来的，放在 `/projects/sandbox/work/signs/syslibs/root/usr/lib64`，运行时用 `LD_LIBRARY_PATH` 指过去：

```bash
LD_LIBRARY_PATH=/projects/sandbox/work/signs/syslibs/root/usr/lib64 /projects/sandbox/work/signs/blender/blender \
  -b --factory-startup -t 4 --python <脚本> -- <参数>
```

Blender 脚本出错时退出码仍是 0，所以 `sign_models.py` 在自检失败时自己 `sys.exit(1)`。和修路的机器人共用一台机器时，烘焙用 `OMP_NUM_THREADS=4`、Blender 用 `-t 4`。

## 2. 仓库里的工具

### `hk-race/tools/`（山顶道赛道，网页版和 Unity 共用）

| 脚本 | 作用 |
|---|---|
| `geo.py` | 坐标换算和地政总署 3D Tiles 的公共函数（瓦片地址、缓存目录） |
| `road.py` | 把 OSM 的山顶道路段串成一条中心线 |
| `heights.py` | 下载沿路的实景瓦片，向下投射得到路面高度 |
| `profile.py` | 从实景高度里去掉树冠、车辆，拟合平滑的路面纵断面 |
| `build_track.py` | 输出 `hk-race/track.json`（山顶道中心线） |
| `plan_tiles.py` | 按离路距离规划网页版要的瓦片 |

### `hk-race/tools/unity_bake/`（Unity 的数据，详细命令见那里的 `README.md`）

| 工具 | 输出 | 命令 |
|---|---|---|
| `plan2.py` | 山顶道瓦片选择 `selection.json` | `cd hk-race/tools && python unity_bake/plan2.py selection.json` |
| `bake.mjs`、`decode.mjs` | 山顶道实景瓦片（挖掉车道）→ `Resources/PeakRoad/tiles` | `TILE_CACHE=../cache TRACK=../../track.json node --max-old-space-size=12000 bake.mjs ../selection.json out` |
| `hk_scene.py` | 山顶道路边 62 m 的地形、树、楼 → `Resources/PeakRoad/scene` | `python unity_bake/hk_scene.py scene_out` |
| `render_impostors.py` | 旧版：Poly Haven 树的 8 方向图 → `Resources/PeakRoad/trees/tree_atlas.png`（NearScenery 的山顶道树还在用） | `python render_impostors.py <out> <tree.blend> ...` |
| `tree_fetch.py` | 下载高清树的 4 个 Poly Haven 模型（1k `.blend` 和贴图）、`SHA256SUMS`、`sources.json`（作者、授权） | `python tree_fetch.py $W/src` |
| `tree_models.py` | 24 个随机移动端树模型（重设几何节点种子、叶片卡片、树干减面、天光烘进顶点色）、叶片/树皮贴图、预览 `preview/contact.png`、原始 TRM1 | `blender --background --factory-startup --python tree_models.py -- $W/src $W/out [--only <asset>]` |
| `tree_impostors.py` | 用同一批模型渲染 24 × 8 方向远景图（1024 px）→ `$W/out/views` | `blender --background --factory-startup --python tree_impostors.py -- $W/out` |
| `tree_pack.py` | 打包 `tree_parts_4x5.png`、`tree_impostors_8x24.png`、`tree_models.bytes`，检查 TRM1/三角形预算/新旧颜色，写 `report.md` | `python tree_pack.py $W/out [--install Assets/PeakRoad/Resources/PeakRoad/trees]` |
| `corridor_build.py`（调用 `road_surface.py`） | 深港全程的全部数据（第 3 节） | 见下 |
| `corridor_check.py` | 按游戏的路面规则沿路线开一遍：没路的点、超过 1 m 的台阶 | `python corridor_check.py <out>` |
| `plan_corridor.py`、`bake_buildings.mjs` | 香港沿路的实景楼宇 → `Resources/Corridor/photo` | 见 `README.md` 的 “Corridor buildings” |
| `ocean_normal.py` | 海浪法线贴图 `Resources/PeakRoad/pbr/sea_normal.png` | `python ocean_normal.py` |
| `facades.py` | 外墙纹理数组 `Resources/PeakRoad/facades/`、隧道瓷砖 `textures/tunnel_tiles.jpg`、预览 `facades_preview.jpg` | `python facades.py <ambientCG 目录>`（下载见第 5 节） |
| `sign_inputs.py` | 路牌用的 OSM 节点快照 `sign_nodes.json`（出口编号 `motorway_junction`、带中英文名的 `place`），从 download.openstreetmap.fr 的香港和广东 PBF 里取；加 `README.txt`、`SHA256SUMS` | `python sign_inputs.py /projects/sandbox/work/signs/inputs/sign-inputs`，再 `tar -czf read/data/sign-inputs.tar.gz -C /projects/sandbox/work/signs/inputs sign-inputs`（第 6 节） |
| `sign_models.py` | 路牌结构（`post_76`、`post_114`、`cantilever_6/9_L/_R`、`gantry_14…36`、桥面用的 `cantilever_6/9_L/_R_deck`（带墩座），镀锌钢，Blender 程序建模）→ `sign_models.bytes`（SGM1）、`sign_models.json`、预览图 | 第 1 节的 Blender 命令，`--python sign_models.py -- /projects/sandbox/work/signs/models`；打印 `models ok` 和每个模型的三角形数；`gzip -9 -n -c` 装进 `Resources/Corridor/sign_models.bytes` |
| `sign_faces.py`、`sign_terms.json` | 路牌牌面的排版（香港 TD 式、深圳 GB 5768.2）和图集打包，`road_signs.py` 调用；`sign_terms.json` 是香港中文的手工词表（每条有来源） | 样张：`python sign_faces.py /projects/sandbox/work/signs/bake/faces`（写 `faces_samples.jpg`） |
| `road_signs.py` | 在已安装的路网上放路牌（去向牌、路名牌、限速牌）→ `signs.bytes`（SGN1）、`sign_atlas_0/1.png`、`signs.json`、`signs_report.json` | 见第 3 节末尾 |
| `ui_font.py` | UI 字体 `Resources/PeakRoad/UIFont.ttf`（C# 字符串、路名、原字体里的字全收）；给第二个参数时还生成 HUD 数字字体 `HudFont.ttf`（Inter Display SemiBold：ASCII 和几个符号，数字指向等宽字形） | `python ui_font.py NotoSansSC[wght].ttf [InterDisplay-SemiBold.ttf]`（Google Fonts 的 `ofl/notosanssc`；Inter 4.1 发布包的 `extras/ttf/`）。**加了新的中文字符串后要重跑**，不然新字显示成方块 |

## 3. 重建深港全程的数据

```bash
REPO=/projects/sandbox/shenzhen_bay; W=/projects/sandbox/work/corr; mkdir -p $W/worldcover $W/hk_dtm && cd $W
tar -xzf $REPO/read/data/corridor-inputs.tar.gz --strip-components=1     # OSM、OSRM 等快照（第 6 节）
curl -L -o dem_N22_00_E113_00.tif https://copernicus-dem-30m.s3.amazonaws.com/Copernicus_DSM_COG_10_N22_00_E113_00_DEM/Copernicus_DSM_COG_10_N22_00_E113_00_DEM.tif
curl -L -o dem_N22_00_E114_00.tif https://copernicus-dem-30m.s3.amazonaws.com/Copernicus_DSM_COG_10_N22_00_E114_00_DEM/Copernicus_DSM_COG_10_N22_00_E114_00_DEM.tif
curl -L -o worldcover/WC_N21E111.tif https://esa-worldcover.s3.eu-central-1.amazonaws.com/v200/2021/map/ESA_WorldCover_10m_2021_v200_N21E111_Map.tif
curl -L -o worldcover/WC_N21E114.tif https://esa-worldcover.s3.eu-central-1.amazonaws.com/v200/2021/map/ESA_WorldCover_10m_2021_v200_N21E114_Map.tif
# hk_dtm/Digital Terrain Model.tif：地政总署 5 m DTM，从 CSDI 下载（README.txt 里有文件大小和 SHA-256）

PHOTO_TILES=$REPO/Assets/PeakRoad/Resources/PeakRoad LAN_GAME_DATA=$REPO/Assets/Resources/game_data.json \
  WORLDCOVER=worldcover MPLCONFIGDIR=/projects/sandbox/work/tmp \
  python $REPO/hk-race/tools/unity_bake/corridor_build.py out19           # 约 5 分钟；Triangle 打印几次 "Internal error" 无害

python $REPO/hk-race/tools/unity_bake/corridor_check.py out19            # 没路的点、超过 1 m 的台阶（out19：0 和 0）
python $REPO/read/tools/simgame.py out19                                 # 同样的检查（结果要和上一行一样）
python $REPO/read/tools/roadscan.py out19 --json out19/roadscan.json [--base 之前的/roadscan.json]   # 所有路面 bug（第 4 节）
python $REPO/read/tools/roadscan.py out19 --track binhai_track.json --json out19/roadscan-binhai.json
python $REPO/read/tools/roadinfo.py /projects/sandbox/work/rf/roadinfo.json   # 每条路的 OSM id、名字、类别（--names 用；约 2 分钟）
python $REPO/read/tools/roadspot.py out19 --s 20880 --names /projects/sandbox/work/rf/roadinfo.json --png spot_20880.png   # 截图的里程 -> 那里的路、共用点、J 问题、平面图
python $REPO/read/tools/stepscan.py out19 0 54.2 0.5                     # 路线上超过 0.5 m 的台阶
python $REPO/read/tools/jerkscan.py out19                                # 130 km/h 时的高度抖动（out18：4.58 mm，out19：1.56 mm）

# 安装：.bytes 用 gzip 压缩后放进 Resources/Corridor，json 直接复制；删掉不再生成的块
R=$REPO/Assets/PeakRoad/Resources/Corridor
for f in out19/{roads,heightgrid,trees,buildings,ground20,rails}.bytes out19/surface_*.bytes out19/details_*.bytes; do gzip -n -c "$f" > "$R/$(basename $f)"; done
cp out19/{world,route_track,binhai_track,surface_index}.json $R/
comm -23 <(cd $R && ls surface_*.bytes details_*.bytes | sort) <(cd out19 && ls surface_*.bytes details_*.bytes | sort)   # 这些要 git rm
```

`read/data` 里的快照对应的输出：`main` 上是 out18（用这份快照重建，和装进 `main` 的数据逐字节一样）；`road-fix` 分支上是 out19（2026-12-16，修路后的烘焙，`roads.bytes` 是 `RDS2` 加 `HWD1` 尾段，见 SYSTEM.md 第 7 节；比 out18 少 7 个路面块）。只改 C# 或着色器的话不用重建数据。

**每次重建路网之后都要重新烘焙路牌**：游戏加载时会用自己的路面查询重新检查每块路牌，压到路面、楼或桥面上的会被丢掉，smoke 因此失败。路牌的输入（`sign-inputs.tar.gz` 解压到 `/projects/sandbox/work/signs/inputs`）、字体（`/projects/sandbox/work/signs/fonts`：Noto Sans SC、TC 和 Noto Sans 可变字体，`ofl/notosanssc`、`ofl/notosanstc`、`ofl/notosans`）、结构模型（`sign_models.json`）不用重做：

```bash
WT=<仓库>; S=/projects/sandbox/work/signs; C=$WT/Assets/PeakRoad/Resources/Corridor
OMP_NUM_THREADS=4 MPLCONFIGDIR=$S/tmp $S/venv/bin/python $WT/hk-race/tools/unity_bake/road_signs.py \
  --corridor $C --osm /projects/sandbox/work/inputs/corridor-inputs --nodes $S/inputs/sign-inputs/sign_nodes.json \
  --lan $WT/Assets/Resources/game_data.json --models $S/models/sign_models.json --fonts $S/fonts $S/bake/out07   # 约 1 分钟
$S/venv/bin/python $WT/read/tools/signscan.py $C $S/bake/out07 --json $S/bake/out07/signscan.json   # 必须 road 0, building 0, deck 0
gzip -9 -n -c $S/bake/out07/signs.bytes > $C/signs.bytes
cp $S/bake/out07/sign_atlas_0.png $S/bake/out07/sign_atlas_1.png $WT/Assets/PeakRoad/Resources/PeakRoad/signs/
```

out07（2026-12-17，合并 `main` 00c7236 后在 road-fix 的最终数据 out19 上烘焙，装在游戏里）：5,811 块路牌（去向 234、路名 5,196、限速 381；深圳 3,410、香港 2,401；231 块立在自己的桥面上，7 块从隧道挪出来），丢掉的 752 个候选按原因：路面 482、楼 135、隧道 65、放不下 35、实景区 30、海 3、支撑 2、限速值不在系列里 1；signscan 0 违规（road、building、deck、support、tunnel、water、photo）。路宽按 `HWD1` 的每点半宽沿路段插值（同游戏的 `HalfAt`）；支撑规则留 1 cm 余量（`SUPPORT_EPS`：离 5 m、4 m 或最近路段的边界 1 cm 以内的路段两种算法都要通过），因为游戏用 float32 重新检查。每次换一个新的 `outNN` 目录，和上一次的 `signs_report.json` 比数字。

## 4. `read/tools/` 里的工具

| 文件 | 作用 | 用法 |
|---|---|---|
| `cscheck/check.sh` | C# 编译检查：NuGet 的 UnityEngine 2021.3 引用程序集 + URP 替身类型（`UrpShim.cs`）+ lan 三个脚本的改名副本（`make_shims.py`）。忽略两条已知错误（Unity 6 才有的 `FrameTiming` 字段）。不检查 `Assets/Editor` | `read/tools/cscheck/check.sh`，成功时打印 `compile check ok` |
| `stepscan.py` | 按 130 km/h 每帧的距离沿路线查路面高度（游戏的查询规则），列出超过阈值的台阶和所在道路 | `python stepscan.py <out> <起 km> <止 km> [阈值 m]` |
| `jerkscan.py` | 同样的采样，算帧间二阶差分的均方根（高度抖动），列出最差的 200 m 段 | `python jerkscan.py <out> [起 km 止 km]` |
| `simgame.py` | `CorridorWorld.Query` 和 `ProbeRoute` 的 Python 版（含路面抬高和当前道路优先），沿 2 m 一点的路线开一遍 | `python simgame.py <out>` |
| `simdrive.py` | 更早的简单版本（没有抬高和道路优先） | `python simdrive.py <out>` |
| `preview.py` | 小型软件渲染器：从路线上某点向前看，画地形、路带、旧式桥栏和隧道、海、车的位置（不画烘焙路面和楼） | `OUT=<out> python preview.py 20000:名字 ...` |
| `vehicle_profiles.py` | 画车流各车型的侧面轮廓、玻璃、车轮（数字抄自 `VehicleModels.cs`，两边要一起改） | `python vehicle_profiles.py [out.png]` |
| `hud_mock.py` | HUD 设计稿：iPhone 13 分辨率（2532 × 1170，3 像素每点），按线性光混合把玻璃面板、文字、小地图（真实路网、路线、海）画在一张截图上。画的是第一轮的大面板布局（190 × 112 pt 的卡片），第三轮的紧凑布局没有改进去 | `HUD_FONTS=<字体目录> python hud_mock.py <截图.jpg> <输出.png> [路线位置 m]`；字体目录里要有 `InterDisplay-SemiBold.ttf` 和 `NotoSansSC-500.ttf`（可变字体用 fontTools 的 instancer 取 500 字重） |
| `hud_glass_mock.py` | 紧凑布局（第三轮起）的设计稿，用来比较几种玻璃设置：同样按线性光混合，画在不带 GUI 的 autoshot 截图上，每种设置一列（`VARIANTS`：A = 第一到三轮的深色玻璃，D = 第四轮的透明玻璃和文字阴影）；小地图只是一块深色占位 | `HUD_FONTS=<字体目录> python hud_glass_mock.py <输出.jpg> <背景1.jpg> [<背景2.jpg> ...]`；背景用 `autoshot-<分支>` 的 `corridor/*_driving.jpg`（第四轮用了 01、05、07：桥上的天空、港岛的亮墙、山顶道的树） |
| `signscan.py` | 路牌的独立程序检查：只读 SGN1、SGM1 和路网数据，用 shapely 多边形（不是烘焙用的 32 m 格子）重新实现放置规则，按类型和地区计数，按规则数违规（road、building、deck、support：脚离地面或自己的桥面超过 0.3 m、tunnel：任何部分在隧道管里、water、photo）；`road`、`building`、`deck`、`support`、`tunnel` 有违规时退出码 1。`--selftest` 在内存里把一块路牌挪到车道上，必须正好报 1 个 road 违规 | `python signscan.py <Resources/Corridor> <烘焙目录> [--json 路径] [--selftest]`（命令见第 3 节） |
| `sign_rf2_check.py` | 路牌 × 修路第二轮合并检查：231 块桥面牌的杆对新护栏规则（被去掉的护栏 25.33 km、179 个桥头补面）逐块查——自己护栏被去掉的（汇合三角区）游戏加载时按 `barrier` 规则丢掉，杆在别的同层车行道里 / 补面里 / 别人补面弧护栏上算冲突；数字先和 STATUS 对（画 527.70 / 不画 25.33 km、补面弧 655/1432）。`--selftest` 把一块桥面牌挪到被去掉的护栏采样点上必须报出 | `python sign_rf2_check.py [--json 路径] [--selftest]`（读装进游戏的 Corridor 数据，约 80 s；2026-12-18 结果：231 块、运行时丢 1 块（sign 2256）、冲突 0、自己补面弧端点 4、邻桥被去掉护栏 0.6–0.8 m 外 2） |
| `signcompare.py` | 路牌对照图：每个 CI 地点一张，CI 截图按 `status.txt` 的 `rect=` 裁剪（放大 20 %）、烘焙出来的牌面（按 `signs.json` 的 UV 从图集裁）、参考图（`refs.json`，标注作者和授权）并排。`--faces-only` 不要截图 | `python signcompare.py <截图目录> /projects/sandbox/work/signs/refs <烘焙目录> <输出目录> [--faces-only]`；截图从 `git show origin/signshot-<分支>:sign/<名字>.jpg` 取 |
| `tree_compare.py` | 对比两次 autoshot `trees` 模式的结果（树改前 / 改后）：读两边的 `status.txt`，写 `table.md`（每个树点、每档 Detail 的 draw call、三角形、内存的前后差值，60 m 内树数，树的统计行），并把两边都有的截图拼成左右对照图（左前右后，带标签）。`--selftest` 用假数据自测 | `python tree_compare.py <改前目录> <改后目录> <输出目录>`；目录是 `treeshot-<分支>` 的 `trees/` |
| `roadscan.py` | 修路机器人的扫描程序（road-fix）：在 `corridor_build.py` 的输出目录（gzip 之前）上离线查所有种类的路面 bug，路面高度用 `corridor_check.query`（和游戏的 `CorridorWorld.Query` 一样的规则）。路线部分：2 m 一点开一遍（没路的点、超过 1 m 的台阶、最大台阶和位置，同 smoke 的 `ProbeRoute`）；130 km/h 每帧：去掉坡度后超过 0.10 m 的台阶、高度抖动均方根和最差的 200 m 段、二阶差分超过 40 mm 的帧，深港全程还有 smoke 五个平顺度探测点的复现；画出来的沥青和车的高度差；桥上地面高过桥面底的点。路网部分（`--route-only` 时跳过）：A 平交口高差、B 画的沥青离路面高度、上下两层的路叠在一起、D 桥隧两端的台阶、E 桥面接头的楔形缝、F 车道线浮空或埋进沥青、G 路面上的洞、桥面上和隧道里的地面、纵断面折角、网格预算（同 `SmokeTest.MemoryReport` 的算法），P 桥墩在别的路上、W 路接头的宽度突变、K 挡车的路沿（10/30/60/130 km/h，新旧规则）、L 路灯穿模、X 数据异常（NaN、重复、宽度、坡度、楼宇/树/护栏/草在路上、被海淹的路、桥下顺着走的低层路）、J 立交（road-fix-2，`interchange.py`：J1–J6，列出 `--track` 路线 15 m 内的每一处和最长的 15 处，键名 `J1_`…`J6_`，`_route` / `_binhai`；旁边是新规则的数字，键名 `*_new_*`；整个 J 部分约 140 s，全程约 225 s）。已知：X 的车行道用路段两端较大的半宽（不是游戏的按点插值），`X_rails_in_road` 报的 33 个护栏点是假的（按点插值是 0），A、level、F、桥面这几项也会稍微多算 | `python roadscan.py <out> [--track binhai_track.json] [--json 结果.json] [--base 之前的.json] [--route-only] [--names roadinfo.json]`；`--base` 对每个数字打印“之前 -> 之后”；X 的低层路检查要 `--names`（OSM 的 layer） |
| `interchange.py` | 立交检查的函数（road-fix-2，`roadscan.py` 的 J 部分和 `roadspot.py` 用），按游戏现在的规则（旧规则，所有桥栏和隧道侧墙都画）。“在车行道里”用 `CorridorWorld.Query` 的判断（t 夹到 [0, 1]、按 t 插值的半宽、圆形端头也算）。J1：桥栏（半宽 + 0.345 m）和隧道侧墙（半宽 + 0.45 m）的中线，采样点和 `LoadRoads` 画的四边形一样（每段 clamp(ceil(长度), 1, 16) 个），落在别的路（不是本路、不是首尾相接的那条）的车行道里：同层（高差 < 0.5 m）/ 相近（0.5–2.5 m），关系（交汇 / 同向平行 / 反向平行 / 交叉）、对方类型、只在端头里、J1c 车能穿过去（从桥面边 + 0.6 m 查得到路），3 m 以上的段。J2：3 条以上路点的汇合点上桥隧路端的圆端头没有画出来的面积（每个端头 36 个采样）。J3：桥面路带在别的桥面里（同层）或地面车行道里重叠的面积。J4：汇合点上路端比其他路宽出 0.5 m 以上。J5：重叠桥面之间换道时的台阶。J6：桥面板离下面的路不到 2 m。`load(OUT)` 不经 roadscan 直接读数据。新规则（road-fix-2 FEAT-002）：`Rules` 复现 `CorridorWorld.LoadRoads` / `BarrierAt` / `BarrierBlocks`（同样的采样和判断）：哪些桥栏采样画、扇形补面和弧上的桥栏、J3 画低的路带顶点；`j1_new`（画了的还在别的同层车行道里、车还能穿过去，都必须是 0）、`j3_new`（重叠桥面画出来的高度）、`route_drive` + `Rules.blocks`（路线 2 m 一点换路时穿过画出来的桥栏，必须是 0）；roadscan 的 J 部分把这些打印在旧数字旁边（键名 `*_new_*`），还打印游戏日志行 `CorridorWorld: ... barriers ...` 应有的数字，CI 里对照；`apron_check`：画出来的补面（`Rules.pieces`，和 `CutOthers` 一样的形状）每 0.25 m 一点，和别的路画出来的路面（含 J3 画低）比，补面不低于它 1 cm 的点数，和没被盖住的端头采样有几个不在补面里 | `import`（见 `roadspot.py`） |
| `roadspot.py` | 从截图的里程（或坐标）到数据：路线点和路名、路线前后 150 m 用到的路和换路点（游戏的查询规则）、半径内每条路（编号、名字、等级、桥/隧/单向/匝道、宽度、最近点的半宽和高度、距离）、共用的点（路端 / 穿过、首尾相接的对象）、半径内的 J1/J2/J4 问题（旧规则），以及游戏现在建出来的样子（新规则，`interchange.Rules`）：每条桥隧路两侧的桥栏画了多少 m、哪些段没画（被哪条同层的路占着）、扇形补面和弧上画了桥栏的几段、没有补面的端头、画低 5 cm 的路带点；`--png` 画新规则的平面图（地面、桥、隧道的车行道，画出来的桥栏和侧墙，没画的部分红色点线，扇形补面和弧上的桥栏，`rails.bytes` 的波形护栏，路线和车） | `python roadspot.py <out> (--s 米 \| --xz X Z) [--r 60] [--track route_track.json] [--names roadinfo.json] [--png 图.png]` |
| `roadinfo.py` | 每条路的元数据（OSM id、名字、英文名、highway、等级、桥隧、layer、宽度、车道、节点数），顺序同 `roads.bytes`：把 `corridor_build.py` 跑到边列表为止。`--names` 用的就是它的输出 | 在 `/projects/sandbox/work/corr` 里：`python roadinfo.py <输出.json> [--scratch 目录]`（例：`/projects/sandbox/work/rf/roadinfo.json`） |
| `smoothrep.py` | `SmokeTest.Smoothness` 的离线复现：按游戏的 `StepCorridor` 和 `PlaceCar` 开车（探测点的 PD 转向，每帧 1/60 s 两个子步），算 smoke 五个平顺度探测点的高度抖动；`RULES=base\|b6e1e9a\|new` 选游戏版本 | `python smoothrep.py <out> [位置:速度 ...] [--dump=位置]`（out19：0.00 / 0.13 / 0.37 / 1.43 / 0.78 mm） |
| `dump_ctx.py` | 把 `corridor_build.py` 跑到路面那一步，存下 `road_surface.build` 要的东西（pickle），给 `surf_run.py` 做快速实验 | 在 `/projects/sandbox/work/corr` 里：`python dump_ctx.py <输出.pkl> [--scratch 目录] [--build corridor_build.py]`（例：`/projects/sandbox/work/rf/ctx.pkl`） |
| `surf_run.py` | 在 `dump_ctx.py` 的 pickle 上跑一个 `road_surface.py`（可以是改过的副本），输出到新目录，其他文件从完整的输出目录复制过来，扫描程序就能读；可以只建一个范围内的块 | `python surf_run.py <road_surface.py> <ctx.pkl> <输出目录> <完整输出目录> [x0,z0,x1,z1]` |
| `kinkleft.py` | 桥隧纵断面超过 4 % 的折角（`roads.bytes` 存的高度）按原因分类（净空上下限、固定的支路/锚点、交汇点、短段、其他），用 `corridor_build.py` 的高度求解状态，标出在路线上的 | 在 `/projects/sandbox/work/corr` 里：`python kinkleft.py <out> [--scratch 目录] [--build corridor_build.py]`（out19：高速 28 个，其他桥隧 150 个） |
| `bounds_check.py` | 第一轮最差的几个桥隧折角处，每个节点的高度、固定支路前的高度、净空上下限和标志 | 在 `/projects/sandbox/work/corr` 里：`python bounds_check.py [--scratch 目录] [--build corridor_build.py]` |
| `requirements.txt` | 开发机的 Python 包版本 | `pip install -r requirements.txt` |

第一轮（road-fix）`.agents/tasks/road-fix/prototypes/` 里其余的原型没有搬进来：它们已经是 `roadscan.py` 的一部分（netscan、drawn_vs_physics、probe_steps、jerkpeaks、structscan、meshbudget → 路线部分、A–G、折角、网格预算；piers → P；joins、taper_proto → W；kerbs → K；lamps → L；datacheck、parallel_under → X），或者是只查一个地点的一次性脚本（现在用 `roadspot.py`）。

## 5. 没有脚本的手工步骤

- **PBR 路面贴图**（`Resources/PeakRoad/pbr`）：ambientCG 的 Asphalt023S（2K）、PavingStones128（1K）、Concrete030（1K）JPG 包。`<ID>_Color` → `<set>_color.jpg`；`<ID>_NormalGL` → `<set>_normal.jpg`（OpenGL 方向）；AmbientOcclusion 放 R 通道、Roughness 放 G 通道 → `<set>_mask.jpg`（线性）。导入设置由 `Assets/Editor/PbrTextureImport.cs` 自动处理。
- **ambientCG 下载**：`https://ambientcg.com/get?file=<ID>_1K-JPG.zip`，要带浏览器的 User-Agent，否则 403。`facades.py` 要的 7 套：Facade001、005、006、019A、021A、023A、025A，各自解压到 `<目录>/<ID>/`。
- **字体**：Noto Sans SC 可变字体从 `https://github.com/google/fonts/raw/main/ofl/notosanssc/NotoSansSC%5Bwght%5D.ttf` 下载；Inter 从 `https://github.com/rsms/inter/releases/download/v4.1/Inter-4.1.zip` 下载（用 `extras/ttf/InterDisplay-SemiBold.ttf`，授权文件 `LICENSE.txt` 复制成 `Resources/PeakRoad/HudFont-OFL.txt`）。再跑 `ui_font.py`（Noto 取 500 字重）。
- **HUD 设计稿**：改 HUD 前先用 `read/tools/hud_mock.py` 把设计画在 autoshot 截图上看比例和深浅（第 4 节）。它是手工照着 `PeakRoadHud.cs` 的数字画的，只表示设计，不等于游戏画面（现在的数字已经和它不一样，见第 4 节）；游戏里的样子看 autoshot `mode: hud`（Linux）和 `mode: sim`（iOS 模拟器）。
- **看 CI 结果**：见 SYSTEM.md 第 9 节的命令。smoke 只看 `SMOKE` 开头的行和 `Exception`；autoshot 截图用 `git show origin/autoshot-<分支>:corridor/<名字>.jpg > 文件.jpg` 取出来，和上一版同名图拼在一起比较。
- **核对 IPA**：下载 Release 里的 `ShenzhenBay-unsigned.ipa`，`sha256sum` 和 Release 说明里的值对上；用 Python 的 `zipfile` 跑 `testzip()`，并在 `Payload/*.app/Data` 和 `UnityFramework` 里搜新资源或新函数的名字（例：`PeakRoad/Rail`、`PR_LowPowerMode`）。发热锁帧补丁看 iOS 构建日志里的 `iOS thermal FPS patch applied`。

## 6. 数据输入（`read/data/corridor-inputs.tar.gz`）

`corridor_build.py` 用过的、现在重新下载会变的输入（解压后 `README.txt` 有逐项说明和 `SHA256SUMS`）：

- `route.json`、`binhai_route.json`：OSRM 路线（深圳湾 → 山顶；滨海大道东行）
- `corridor_osm.json`（查询语句 `corridor_query.txt`）、`sz_osm.json`、`sz_east_osm.json`（`sz_east_query.txt`）、`hki_roads_osm.json`：Overpass 的道路
- `hk_buildings_osm.json`、`hki_buildings_osm.json`：Overpass 的香港楼宇
- `photo_buildings.json`：哪些 OSM 楼宇有实景网格模型（`bake_buildings.mjs` 的输出）
- `selection_hk.json`：沿路的实景瓦片选择（`plan_corridor.py` 的输出）
- `hk_track.json`：等于 `hk-race/track.json`

`read/data/sign-inputs.tar.gz`（路牌，`sign_inputs.py` 生成，一个顶层目录 `sign-inputs/`）：`sign_nodes.json`（3,012 个 OSM 节点：深圳 129 个出口节点（76 个有编号）、564 个地名；香港 312 个（303 个有编号）、2,007 个地名，北纬 22.19–22.60、东经 113.85–114.30）、`README.txt`（来源、两个 PBF 的复制时间戳：香港 2026-12-17、广东 2026-12-09）、`SHA256SUMS`（解压后 `sha256sum -c SHA256SUMS`）。2026-12-16 时 overpass-api.de 回 406、几个镜像数据库出错，所以改用 PBF。

没打包、可以重新下载的：Copernicus DEM 两块和 WorldCover 两块（第 3 节的地址，大小和开发机上的一致）、地政总署 DTM（CSDI 门户）。实景网格瓦片缓存（约 4 GB）没有保留，重新烘焙实景楼宇时会重新下载。

## 7. 数据来源和授权

| 内容 | 来源 | 授权 |
|---|---|---|
| 道路、楼宇轮廓 | © OpenStreetMap contributors | ODbL 1.0，要署名 |
| 路线 | OSRM（基于 OSM） | 同上 |
| 香港实景网格、5 m DTM | © 香港特別行政區政府地政總署，經 CSDI | 免费商用和非商用，要署名 |
| 地形 | Copernicus GLO-30 DEM © DLR e.V. 2010–2014 和 © Airbus Defence and Space GmbH 2014–2018，EU/ESA Copernicus | 免费，要署名 |
| 地表覆盖 | ESA WorldCover 2021 v200 | CC BY 4.0 |
| 路面 PBR、照片外墙 | ambientCG | CC0 |
| 树、天空 | Poly Haven（树：island_tree_01、island_tree_02、island_tree_03、jacaranda_tree，作者 Rob Tuytel、Rico Cilliers；旧图集另有 tree_small_02）；由它们生成的移动端树模型、叶片/树皮贴图和远景图（`tree_models.bytes`、`tree_parts_4x5.png`、`tree_impostors_8x24.png`）是我们脚本做的派生作品 | CC0 |
| UI 字体 | Noto Sans SC | SIL OFL 1.1（`Resources/PeakRoad/UIFont-OFL.txt`） |
| 路牌牌面上的字 | Noto Sans SC、Noto Sans TC、Noto Sans（Google Fonts） | SIL OFL 1.1；只画进路牌贴图，字体文件不随应用发布 |
| 路牌结构模型 | 自己用 Blender 5.2.6 程序建模（`sign_models.py`） | 本项目自有 |
| 路牌的出口编号、地名 | © OpenStreetMap contributors（`sign-inputs.tar.gz`） | ODbL 1.0，要署名 |
| 路牌文字补全的工具 | pypinyin（拼音）、opencc-python-reimplemented（港式繁体）、pyosmium（读 PBF） | MIT、Apache-2.0、BSD-2-Clause；只在烘焙时用 |
| 路牌参考图 | Wikimedia Commons 的 GB 5768.2 / 香港标准图和照片（`/projects/sandbox/work/signs/refs/SOURCES.txt`） | 公有领域、CC0、CC BY-SA 4.0；只用来对照，不进仓库、不随应用发布 |
| HUD 数字字体 | Inter Display SemiBold 4.1（© The Inter Project Authors） | SIL OFL 1.1（`Resources/PeakRoad/HudFont-OFL.txt`） |
| 玩家车模 U9X | Sketchfab，Ddiaz Design | CC BY-NC-SA 4.0：只能非商业使用，要署名（HUD 底部有） |
| 深圳卫星图（lan） | Esri World Imagery | 不能随应用再分发，上架前要换（见 `docs/UNITY_ROADMAP.md`） |
| 春笋模型（lan） | 腾讯混元 3D 生成 | 上架前要核对混元 3D 的许可 |

游戏里的署名在 HUD 底部一行（`PeakRoadHud.cs` 的 `Credits`）。

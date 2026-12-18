# 系统说明

写于 2026-12-15，对应 `main`（合并 `apple-hud`，苹果风格的紧凑 HUD 之后；HUD 在第 4、9、10 节）。2026-12-17 补上 `road-fix` 分支（修路，还没合并）的改动：第 1、3、4、7、9 节里标了 `road-fix` 的地方，合并前 `main` 上还没有。

## 1. 仓库结构

```
Assets/
  Main.unity                      唯一的场景（菜单由 Bootstrap 放进来）
  Scripts/                        lan 的深圳城市和通用脚本：CityBuilder（OSM 城市）、CarController/RaceManager
                                  （lan 最早的赛车，现在不用）、GameMenu（选图菜单）、Bootstrap、SmokeTest、UiFont、ErrorOverlay
  PeakRoad/Scripts/               主游戏（第 4 节）
  PeakRoad/Shaders/               自写的 URP 着色器（第 6 节）
  PeakRoad/Resources/PeakRoad/    山顶道实景瓦片、近路场景、树、贴图、PBR、外墙、材质模板、UI 字体
  PeakRoad/Resources/Corridor/    深港全程地图的数据（第 7 节）
  Resources/                      lan 的数据：game_data.json（深圳 OSM 城市）、satellite.jpg、外墙照片、u9x.fbx、春笋
  Editor/                         BuildScript（CI 构建入口；lan 的 8c39d32 起产品名“湾区极速”、所有 iOS 图标位用 lan 的图标）、
                                  PbrTextureImport、FacadeArrayImport、IosThermalFrameRate、
                                  IosAppIcon（road-fix：iOS 构建后在 CPU 上把 lan 的图标缩放成 Xcode 工程图标集里的每个 PNG，
                                  因为 CI 上 Unity 自己缩放出来的是纯黑；构建日志打印 “BaySpeed icon: N app icon PNGs written”）
  AppIcon/BaySpeed-icon-1024.png  lan 的应用图标（1024 × 1024，road-fix 分支上）
  Plugins/iOS/ThermalState.mm     iOS 发热状态、省电模式、启动参数（PR_LaunchArgs）
  Settings/                       URP.asset、URP_Renderer.asset
Packages/manifest.json            URP 17.3.0、Input System 1.14.2、uGUI 和内置模块
ProjectSettings/
hk-race/                          网页版山顶道计时赛；tools/ 山顶道赛道脚本；tools/unity_bake/ 所有 Unity 数据烘焙工具
hk/                               网页版香港岛实景地图
game.html, index.html, models/,
  chunsun*.glb, u9x.glb,
  shenzhen_bay_preview.blend      lan 的网页版（GitHub Pages）和模型
docs/UNITY_ROADMAP.md             早期路线图和仓库审查（2026-12-13，部分已过时）
.github/workflows/                CI（第 9 节）
.github/ci/vk_gpu_layer/          CI 截图用的 Vulkan 层
.kiro/steering/                   给 Kiro 会话的规则
read/                             交接资料（本文件夹）
```

网页版：`https://hornetchan-art.github.io/shenzhen-bay-/game.html`（深圳湾）、`.../hk-race/`（山顶道）。

## 2. Unity 工程

- Unity 6000.3.30f1，URP 17.3.0，线性色彩空间，旧版输入管理器（`activeInputHandler: 0`）。
- `Assets/Settings/URP.asset`：HDR，4x MSAA，渲染比例 0.8，主光阴影 2048、2 级联、阴影距离 90 m、软阴影，SRP Batcher 开，GPU Resident Drawer 关。
- PlayerSettings：HDR 屏幕输出开（`allowHDRDisplaySupport`、`useHDRDisplay`，16 位）；Frame Timing Stats 开（HUD 的 CPU/GPU 毫秒要用）；iOS 发热调帧关（`adjustIOSFPSUsingThermalState: 0`）；iOS 最低 15.0；包名 `com.hornetchan.shenzhenbay`（BuildScript 设置）。
- 图层：8 = 玩家的车（不进反射探头）；9 = NoReflect（树、车流、路灯、标线、护栏、实景瓦片，不进反射）。
- 全局着色器参数：`_WorldOrigin`（浮动原点的偏移，世界坐标 UV 用）；`_PR_PhotoFar`（实景楼宇显示到多远，帧率保护改它）。

## 3. 启动和地图

- `Bootstrap` 在场景加载后放入 `GameMenu`。菜单三张图（`MapConfig`）：`peak` 香港 · 山顶道、`binhai` 深圳湾 · 滨海大道、`corridor` 深港全程。车色在菜单和 HUD 都能换（`CarPaint`）。
- 命令行参数：`-peakroad` / `-binhai`（`-shenzhen`）/ `-corridor` 直接进图；`-smoketest` 无头自检；`-autoshot <目录>` 自动截图（`-autoshot-gui` 也画 GUI；再加 `-autoshot-hud` 只拍 HUD；`-autoshot-road` 只拍路面 bug 的 24 处，road-fix 和 road-fix-2）；`-safe-insets l,r,b,t` 按屏幕比例模拟安全区（iPhone 13 横屏：`0.0557,0.0557,0.0538,0`）；`-nophoto` 不加载实景瓦片（诊断用）。
- `PeakRoadGame.Start` 分阶段加载，加载画面显示进度。深港全程的顺序：世界和高度 → 赛道 → 路网 → 赛道高度 → 深圳城市 → 地面和路面 → 海面 → 山顶道 → 香港楼宇 → 行道树 → 山林 → 路灯 → 护栏 → 路牌 → 拱门 → 赛车（加反射探头）→ Standard 材质转 URP → 路边地形和树 → 实景瓦片 → 实景楼宇 → 预加载 → 车流。

## 4. 运行时模块（`Assets/PeakRoad/Scripts`）

| 文件 | 作用 |
|---|---|
| `PeakRoadGame.cs` | 游戏主体：加载流程、驾驶物理（`Step`、`StepCorridor`、`WallHit`、`SolidHit`）、车身姿态、相机、浮动原点（`Recentre`）、路线进度和检查点、触屏和键盘输入（`ReadInput`）；在深港全程里建山顶道和 lan 的城市，用外墙数组重建深圳楼宇（`BuildShenzhenBuildings`）。road-fix 起，离开地面道路那一步的坡度按 max(这一帧走的距离, 1 m)（`EdgeRun`）量，所以 0.75 m 以下的路沿和路边任何车速都能直接开过去；桥、隧道、实景区的边、海、地图边界和护栏不变；树干和桥墩是实心的（`CollideObstacles`，车按三个圆；用户：“树和桥墩跟墙一样”），smoke 的 `ProbeObstacles` 查路线上会不会被它们挡住。road-fix-2：`StepCorridor` 换到另一条路时，中间如果有画出来的桥栏或隧道侧墙（`CorridorWorld.BarrierBlocks`），就当墙，车不会穿过画出来的桥栏（以前只要桥边外面有路就能开过去） |
| `PeakRoadHud.cs` | `PeakRoadGame` 的另一半（partial）：HUD 的布局和绘制（第 10 节）、触屏按钮的区域和点按（`Tap`）、暂停面板（`SetPaused`：`Time.timeScale = 0`、`AudioListener.pause`）、加载画面、小地图的创建和更新、autoshot/smoke 用的测试接口 |
| `Hud.cs` | 苹果风格的绘制工具（IMGUI）：点和安全区（`Hud.S`、`SafeL/R/T/B`、`-safe-insets`）、iOS 系统色、字体（`Num` = HudFont，`Cjk` = UIFont）、按基线画字（`Text`）、玻璃面板（`Glass`，9 宫格纹理按屏幕尺寸生成）、扁平圆角形（`Round`、`Capsule`、`Disc`）、分段条（`Segments`）、旋转、菜单用的透明按钮 |
| `MiniMap.cs` | 小地图：后台线程把车周围 3.2 km 的路网（r 小路、g 主路）、路线（b）、海（a）画进 640 × 640 的距离纹理（5 m 一格），主线程上传；车快到边缘时重画（约每 1 km）；`Draw` 用 `PeakRoad/HudMap` 画 |
| `LaunchArgs.cs` | 命令行参数（`-corridor`、`-autoshot …`、`-smoketest`、`-safe-insets`、`-nophoto`）：iOS 上从 `NSProcessInfo` 读（`ThermalState.mm` 的 `PR_LaunchArgs`），因为 IL2CPP 的 `GetCommandLineArgs` 读不到模拟器传的参数。所有地方都用它 |
| `CorridorWorld.cs` | 合并世界的数据：坐标框架、高度格网、地面栅格、路网（32 m 格子的路段索引、`Query` 查路面高度）、桥和隧道网格、烘焙路面块的加载和按距离显示、海、路灯（实例化）、香港楼宇和碰撞、山林。road-fix 起：读 `RDS2` 和 `HWD1`（第 7 节），路宽按点插值（`Seg.half` 到 `halfB`）；`Query` 在地面道路上取所有覆盖这一点、高差 1.5 m 以内的地面车行道的加权平均（平交口不再有台阶；`RoadHit.lead` 是权重最大的路，换路或换 lead 时车把台阶缓过去）；有烘焙路面时桥和隧道的接头也斜接；桥墩在所有路段建好索引后再放，挡在别的路的车行道上就沿桥面前后（±4–16 m）或横向挪开，没有空位就不放（`NearPier`）；路灯避开别的路的车行道和人行道、头上的桥面、香港和 lan 的楼、桥墩（`BuildLamps(blocked)`）；`CollidePiers`：桥墩方形截面（随桥面方向转）的碰撞，只在墩脚到墩顶之间。road-fix-2 起（立交，`.agents/tasks/road-fix-2/bugs.md` 的 J 类）：`LoadRoads` 分两遍，先建所有路段和格子（路段编号不变），再画；桥栏（半宽 + 0.345 m）和隧道侧墙（半宽 + 0.45 m）每段最多 16 个采样，采样点在别的路（不是本路、不是首尾相接的那条、不是山顶道）同层的车行道里（`OtherCarriageway`：`Query` 的判断、圆端头也算、路面高差 < 0.5 m，`BarrierLevel`）就不画，结果存在 `segBarrier`（左边 0–15 位、右边 16–31 位），断开的地方画桥栏截面（隧道是检修道的端面），栏杆按画出来的段连；隧道侧墙不画的那段也不画灯和出口标志，顶和风机照画；画出来的都是实的（`BarrierBlocks` / `BarrierAt`）；同层重叠的桥面：优先级低的（等级低 → 匝道 → 车道少 → 编号大）路带顶点在优先级高的桥面里就画低 5 cm（只是画，`Query` 的高度不变）；汇合/分出点（3 条以上路点）上桥的路端，如果圆端头有采样没被别的路面盖住，就画扇形补面（低 5 cm）、板底和弧上的桥栏与栏杆（`aprons`）；补面只画在别的路面没盖住的地方（半圆减去高差 0.5 m 以内的别的路段的车行道四边形，`CutOthers`，凸多边形），UV 用模板 0 的纯沥青带按米铺，和桥面一样有颗粒；桥栏的判断每段先收集一次候选路段（`BarrierCandidates`），再测这段的采样点（结果一样，加载快约 3 s）；日志行加桥栏 km（画 / 不画，桥和隧道）、补面个数和画出来的面积、画低的顶点数、这几步的毫秒数，离线复现是 `read/tools/interchange.py` 的 `Rules` |
| `Rails.cs` | 护栏：快速路波形护栏（`rails.bytes`）、桥栏杆、山顶道护栏；实例化绘制、碰撞、撞断和碎片、复原 |
| `Facades.cs` | 外墙纹理数组：读 `facades.json`、按类型选外墙、生成墙面/商铺/屋顶网格 |
| `Traffic.cs` | 车流：沿道路折线行驶，深圳靠右、香港靠左，路口转弯，跟车，被撞后停，远了回收到前方；和玩家的碰撞 |
| `VehicleModels.cs` | 车流的细节模型（代码生成）：轿车、的士、SUV、面包车、小巴、双层巴士、巴士、货车，香港涂装 |
| `PhotoTiles.cs` | 实景网格瓦片的流式加载（PRT1/PRT2），每帧 3 ms 预算 |
| `NearScenery.cs` | 山顶道路边 62 m 内重建的地形、树、楼 |
| `TreeImpostors.cs` | 公告板树，按距离显示。默认是高清版：24 个变体（按树的位置选，`TreeModels.VariantFor`），512 px 的视图纹理数组，512 m 一块，另存一张 64 m 的近处网格给 `TreeModels`。`Legacy = true`（NearScenery 的山顶道树，或高清数据缺失时）：旧的 4 种树图集，256 m 一块，样子不变；`Collide`：用近处网格做树干碰撞（半径树高的 3 %，高度到树高的 35 %），只有高清版有 |
| `TreeModels.cs` | 近处的 3D 树：读 `tree_models.bytes`（TRM1）和两个纹理数组，每个变体一次实例化绘制；60 / 45 / 33 m（按细节档）以内画模型，最后 10 m × 细节比例和公告板抖动交叉淡化；时速 180–220 km/h 之间近处半径平滑缩到 0，再快全部是公告板 |
| `Urp.cs` | 材质工厂（各着色器的模板）、Standard 转 URP Lit、相机和后处理、天空、反射探头、HDR 输出、帧率保护、HUD 的诊断数据 |
| `CarAudio.cs` | 程序生成的声音：电机、风噪胎噪、撞击（护栏是钢铁声） |
| `CarPaint.cs` | 车漆颜色预设 |
| `MeshKit.cs` | 网格工具（顶点、四边形、盒子、圆柱、屋顶三角化、最多 3 套 UV） |
| `PeakTrack.cs` | 赛道中心线查询 |
| `OpenRoads.cs` | lan 城市的路网和楼宇碰撞（滨海大道、深港全程的深圳部分） |
| `MapConfig.cs` | 三张地图的配置 |
| `AutoShot.cs` | CI 自动截图（第 9 节） |
| `RoadSigns.cs` | 路牌：读 `sign_models.bytes`（SGM1）和 `signs.bytes`（SGN1），加载时用游戏自己的查询重新检查每块路牌（压路面、进楼、立在别的桥面上、脚不在地面或自己的桥面上（0.3 m 内）、进隧道管、海、实景区、桥墩、出界的丢掉并按规则计数），结构按模型 GPU 实例化绘制（256 m 一格；去向牌 1,500 m、其他 450 m，乘 `Urp.DetailScale`；不投影，NoReflect 层），牌面合并成网格（近 512 m、远 1,024 m 一块，每块每页一个材质、一次绘制：正面用图集，背面和边用图集里的铝灰色块），每 0.25 s 按距离开关。接口：`Visible`、`Count`、`Dropped`、`Report`、`OwnBytes`、`Unload`、`Find` |
| `CorridorWorldSigns.cs` | `CorridorWorld` 的 partial：路牌检查用的 `SurfaceHit`、`RoadIsGround`、`OverheadClear`（32 m 路段格子） |
| `PeakRoadSigns.cs` | `PeakRoadGame` 的 partial：加载阶段“路牌”（`BuildSigns`）、`Signs`、测试接口 `PlaceOnRoadForTest`（把车放在离给定高度最近的那层路上）；`InSign`：行道树、山林和路灯不放进路牌的占地（`SignFootprints`），`SignClearance` 是 smoke 打印的去掉的棵数和盏数 |
| `SignFootprints.cs` | 路牌的平面占地：只读 `signs.bytes` 和 `sign_models.bytes` 的腿（不建网格、贴图或物体），在行道树之前读；腿的圆 + 0.5 m、牌面的平面矩形（宽 × 0.06 m）+ 0.5 m，32 m 格子；`Blocks(p)` |
| `AutoShotSigns.cs` | `AutoShot` 的 partial：autoshot `mode: sign` 的 11 个地点（第 9 节） |

`Assets/Scripts/SmokeTest.cs`：无头自检，打开菜单、加载三张图、开一段、打印内存、沿路线检查路面（`ProbeRoute`）、在路线各处传送、130 km/h 平顺度探测（关闭车流），最后输出 `SMOKE done ok=True/False`。

## 5. 坐标

- 世界：ENU 米，原点北纬 22.40、东经 114.04；x 东、y 上、z 北；y 含地球曲率下降；海平面 = 大地水准面 -3.0 m 减曲率。
- 香港框架（`PeakRoot`）：山顶道地图和地政总署瓦片的坐标；深圳框架（`ShenzhenRoot`）：lan 的城市坐标（略有缩放）。两者的位置、朝向、缩放在 `world.json`。
- 渲染坐标 = 世界坐标 - 浮动原点；`WorldRoot` 下的物体用世界坐标，车和相机用渲染坐标。

## 6. 着色器（`Assets/PeakRoad/Shaders`，都是 URP 前向）

| 着色器 | 用在 |
|---|---|
| `PBRSurface` | 沥青、人行道、混凝土（ambientCG 贴图，世界坐标 UV，`_Walls` 时竖直面贴竖向） |
| `CarPaint` / `CarGlass` | 玩家车漆（金属底漆 + 清漆）和车窗 |
| `Vehicle` | 车流：顶点色 + 每顶点光滑度/金属度/自发光/清漆 |
| `Facade` | 外墙纹理数组 + 光滑度数组；玻璃和釉面砖用 `PR_Reflective`；`PR_FADE` 时和实景楼宇交叉淡入 |
| `GlassFacade` | 程序化蓝玻璃幕墙（窗框、楼板带、每块玻璃略有不同的角度，反射天空）。**现在没有使用，保留以后用**：`Urp.GlassFacade(fade)` 可以直接拿到材质；它不需要 UV，用顶点色当色调、uv1 当楼中心。要用的话，在 `CorridorWorld.LoadBuildings` 或 `PeakRoadGame.BuildShenzhenBuildings` 里把选中的楼放进单独的 `MeshKit`，用这个材质画 |
| `BuildingNear` / `BuildingFar` | 旧的方块楼贴图（外墙数组不可用时）/ 实景网格楼宇（190 m 到 `_PR_PhotoFar`） |
| `Water` | 海：三层波浪法线、菲涅尔反射（上限 55 %）、太阳闪光 |
| `Rail` | 护栏和栏杆（实例化）：镀锌钢、反光片 |
| `Tunnel` | 隧道里：只受隧道灯照明，墙砖和路面有灯带的反光 |
| `TerrainBlend` | 地面：林地/草地/岩石按坡度混合 |
| `TreeImpostor` / `Foliage` | 旧的公告板树（只给山顶道的树）/ 树叶 |
| `TreeImpostorHD` | 高清公告板树：视图来自纹理数组（切片 = 变体行 × 8 + 视图），近处半径内按 `_NearFade` 抖动淡出 |
| `TreeModel` | 近处 3D 树（实例化，不受光，天光烘在顶点色里）：纹理数组里的树叶卡片和树皮，和 `TreeImpostorHD` 用互补的抖动交叉淡化（每个像素只显示其中一个） |
| `HudMap` | HUD 小地图（IMGUI 的 `Graphics.DrawTexture` 画）：按车头方向旋转距离纹理，Apple 地图深色配色（陆地、海、小路、主路、蓝色路线和浅色描边），用 `fwidth` 做锐利的抗锯齿边，裁圆角。普通 CG 着色器（不走 URP 的渲染通道） |
| `PeakRoadURP.hlsl` | 共用函数：顶点色转线性、Lambert、阴影偏移、抖动阈值、哈希、线条抗锯齿、`PR_Reflective` |
| `Assets/Shaders/FacadeVertexColor` | lan 的外墙着色器（URP 版），也用于车道线 |

材质模板都在 `Resources/PeakRoad/materials`（`Urp.cs` 用 `Template()` 读）。

## 7. 数据文件

`Assets/PeakRoad/Resources/Corridor`（`.bytes` 都是 gzip；数字小端）：

| 文件 | 格式 | 内容 | 由谁生成 |
|---|---|---|---|
| `roads.bytes` | `RDS1` 或 `RDS2`，u32 n；每条路：u8 等级（0 高速 1 干线 2 主干 3 次干 4 支路 5 其他）、u8 车道数、u8 人行道宽（分米）、u8 标志（1 桥 2 隧道 4 单行 8 匝道 16 山顶道 32 快速路）、f32 宽度、u32 点数、f32 xyz × 点数；山顶道在最后。`RDS2`（road-fix 起）布局一样，但 y 已经含路面抬高（每条路每个点一个值：地面 0.04 m、实景区按连续的权重加、桥和隧道两端从地面路的抬高 + 0.02 m 起 20 m 内过渡到自己的），游戏不再加抬高；读到 `RDS1` 时游戏照旧按规则加。路的后面可以跟一个 `HWD1` 尾段：u32 点数、按文件顺序每个点一个 f32 半宽（首尾相接的路沿链 40 m 平滑过渡，有高速时 80 m；其他点 = 宽度 / 2）。没有尾段时半宽 = 宽度 / 2，旧的读取方只读到山顶道为止，不受影响 | 全部道路折线 | corridor_build.py |
| `heightgrid.bytes` | `HGT2` u32 行、u32 列、f32 x0、z0、步长（60 m）、f32 高度[行×列]、u8 掩码[行×列]（0 陆地 1 海 2 实景区） | 高度格网（741 × 731） | corridor_build.py |
| `ground20.bytes` | `GRD1` u32 行、列、f32 x0、z0、步长（20 m）、i16 (h + 120) / 0.04 | 驾驶用的地面高度（2221 × 2191） | road_surface.py |
| `surface_XX_YY.bytes` | `SRF1` u32 子网格数、f32 ox、oz；每个子网格：u32 nv、u32 ni、u8 有颜色、u8 有 UV、u16 0、f32 xyz[nv]、(rgba8[nv])、(f32 uv[nv])、u32 索引[ni] | 960 m 一块的地面和路面：地面、lan 城市里的地面（卫星图）、沥青、人行道、混凝土 | road_surface.py |
| `details_XX_YY.bytes` | `SRF1` | 车道线（顶点色）；第二个子网格（以前的护栏条）现在为空 | road_surface.py |
| `surface_index.json` | `{chunk, x0, z0, surface: [[cx, cz]...], details: [...]}` | 有哪些块 | road_surface.py |
| `rails.bytes` | `RAL1` u32 n；每条线：u16 点数、u8 类型（0 波形护栏）、u8 0、f32 xyz × 点数（路在线的右边） | 快速路护栏线（395 km，1,592 条） | road_surface.py |
| `buildings.bytes` | `BLD2` u32 n；每栋：u16 点数、u8 类型（0 住宅 1 低层 < 14 m 2 商业/工业/办公 3 玻璃塔楼）、u8 有实景模型、f32 高度、u8 墙 rgb、u8 屋顶 rgb、2 字节填充、f32 (x, z) × 点数 | 香港楼宇（16,956 栋） | corridor_build.py |
| `trees.bytes` | `TRE1` u32 n；每棵 12 字节：f32 x、z、u16 高度（厘米）、u8 种子、u8 旋转 | 林地的树 | corridor_build.py |
| `world.json` | `{origin, geoid, peak{pos, fwd, up}, shenzhen{pos, fwd, up, scale}}` | 两个框架 | corridor_build.py |
| `route_track.json`、`binhai_track.json` | `{name, steps: [[s, 路名]...], source, origin, frame, step, points: [[东, 北, 上]...]}` | 路线（2 m 一点） | corridor_build.py |
| `sign_models.bytes` | `SGM1` u32 模型数；每个：u8 名字长度、名字、u8 类型（0 立柱 1 悬臂 2 门架）、u8 腿数、u16 0、f32 跨度、高度、挂牌区 y0、y1、悬臂端 x；腿 × (f32 x、z、半径)；u32 nv、u32 ni、f32 位置[3nv]、法线[3nv]、u32 索引[ni] | 路牌结构 16 个（立柱 2、悬臂 4、门架 6、桥面悬臂 4：立柱在护栏里的 0.42 × 0.60 × 1.0 m 墩座上），原点在脚下，+z = 行车方向 | sign_models.py（Blender） |
| `signs.bytes` | `SGN1` u32 路牌数、u16 图集页数、u16 标志（位 0：每页后面跟铝灰色块的 f32 u v）、页 × (u8 长度、Resources 路径[、f32 u v])；每块：u8 类型（0 去向 1 路名 2 限速）、u8 地区（0 深圳 1 香港）、u8 结构数、u8 牌面数、u32 id（`signs.json` 的序号）、f32 锚点 xyz（路中心线、路面高度）、f32 行车方向；结构 × (u8 模型、u8 支撑（0 地面，1 自己的桥面：立柱在护栏里）、u16 0、f32 xyz（脚的高度）、f32 朝向)；牌面 × (u8 页、u8 形状（0 矩形 1 圆）、u8 双面、u8 门架/悬臂上、f32 中心 xyz、f32 法线朝向、f32 宽高、f32 u0 v0 u1 v1（v 向上）) | 5,807 块路牌（out05） | road_signs.py |
| `photo/tileindex.json`、`photo/tiles/` | 瓦片索引（id、贴图、带、中心、半径、三角形数）；`PRT2` 瓦片 + jpg | 香港实景网格楼宇（1,542 块） | bake_buildings.mjs |

`PRT1`：u32 nv、u32 ni、f32 中心 xyz、f32 缩放 xyz、u32 宽索引、i16 位置 × 3nv、u16 uv × 2nv、索引；`PRT2` 在“宽索引”后加 u32 楼数，在 UV 后加每顶点 u16 楼号，最后是每栋楼的 f32 (x, z) 中心（`PhotoTiles.Decode`）。`TER1`（山顶道近路地形）：u32 nv、u32 ni、f32 xyz、rgba8、u32 索引。

`Assets/PeakRoad/Resources/PeakRoad`：`tiles/` + `tileindex.json`（山顶道实景瓦片，575 块）、`track.json`、`scene/`（近路地形 `TER1`、树、楼）、`trees/`（旧公告板树图集 `tree_atlas.png/json`；高清树 `tree_models.bytes`、`tree_parts_4x5.png`（树叶和树皮，20 片纹理数组）、`tree_impostors_8x24.png`（24 变体 × 8 视图，512 px 纹理数组），由 `tree_models.py`、`tree_impostors.py`、`tree_pack.py` 生成，导入规则 `Assets/Editor/TreeTextureImport.cs`；来源 `SOURCES.txt`）、`textures/`（地面、岩石、隧道瓷砖）、`pbr/`（沥青 2K、人行道和混凝土 1K、海浪法线 1K）、`facades/`（外墙数组 `facade_color_6x4.jpg`、`facade_mask_6x4.jpg`、`facades.json`）、`materials/`、`signs/`（路牌图集 `sign_atlas_0.png` 去向牌 64 px/m、`sign_atlas_1.png` 路名牌 128 px/m 和限速牌，都是 4096²，road_signs.py 生成；导入设置由 `Assets/Editor/SignTextureImport.cs` 按路径设：sRGB、mipmap、三线性、各向异性 8、clamp、最大 4096、CompressedHQ）、`UIFont.ttf`（Noto Sans SC 子集，OFL）、`HudFont.ttf`（Inter Display SemiBold 子集，数字指向等宽字形，OFL，`HudFont-OFL.txt`）。两个字体都由 `ui_font.py` 生成（TOOLS.md 第 2 节）。

`TRM1`（`tree_models.bytes`，gzip，小端，`TreeModels.Parse`，参考读取器是 `tree_pack.py`）：`"TRM1"`、u32 变体数（24）、u32 部件切片数（20）、u32 视图数（8）、u32 切片边长（512）；每个变体按 0、1、2、3 号树种排（= 公告板的行 0–23）：u8 树种、u8 种内序号、u16 0、f32 frame（公告板边长 = max(高, 2 × 半径) × 1.04）、f32 高、f32 半径、u32 nv（≤ 65535）、u32 ni、f32 位置 × 3nv（Unity 轴，原点在树干底）、f32 uv × 3nv（u、v、切片号）、u8 光照 × 4nv（线性 rgb × 255，a = 255）、u16 索引 × ni。

## 8. 帧率保护的档位（`Urp.cs`）

| 档 | 渲染比例 | MSAA | 细节 | 反射更新 | 阴影距离 | CPU 瓶颈时可用 |
|---|---|---|---|---|---|---|
| 0 | 0.80 | 4x | 0 | 开 | 90 m | |
| 1 | 0.75 | 4x | 0 | 开 | 90 m | |
| 2 | 0.75 | 4x | 1 | 开 | 90 m | 是 |
| 3 | 0.70 | 2x | 1 | 关 | 90 m | 是 |
| 4 | 0.70 | 2x | 2 | 关 | 60 m | 是 |
| 5 | 0.65 | 2x | 2 | 关 | 60 m | |
| 6 | 0.60 | 关 | 2 | 关 | 60 m | |

细节 1 / 2：实景楼宇显示到 750 / 550 m（否则 1 km），山林、街道树、路灯、标线、护栏、车流数量或距离为 75 % / 55 %。近处 3D 树（`TreeModels`）画到 60 / 45 / 33 m（细节 0 / 1 / 2），交叉淡化在 50–60、37.5–45、27.5–33 m；时速 180–220 km/h 之间这些距离平滑缩到 0。发热“很热”最低 3 档，“过热”最低 5 档并请求 30 fps。HUD 诊断（顶部中间岛下面的小胶囊）第一行：`帧率 · HDR · 渲染比例 · MSAA · 档 · 发热（· 省电模式 · 系统限帧）`；第二行：`CPU 毫秒 GPU 毫秒（* = 瓶颈）· 绘制次数 · 三角形 · 内存`。

## 9. CI 和发布

全部是手动触发（`workflow_dispatch`），提交信息带 `[skip ci]`。

| 工作流 | 做什么 | 时长 | 结果在哪 |
|---|---|---|---|
| `smoke.yml` | GameCI 构建 Linux 播放器，`-batchmode -nographics -smoketest` 运行 | 15–25 分钟 | 作业日志里的 `SMOKE` 行，必须有 `SMOKE done ok=True`；Unity 生成的文件上传为 artifact `unity-generated` |
| `autoshot.yml` | 构建 Linux 播放器，Xvfb + lavapipe（软件 Vulkan）运行 `-corridor -autoshot`。输入 `mode`：`route`（默认，沿路线、960 × 540、不画 GUI）、`hud`（`-autoshot-gui -autoshot-hud`，1266 × 585 + iPhone 13 安全区，拍 HUD 的 8 种情况）或 `sim`（同样的 8 种情况在 iOS 模拟器里拍，是 iOS 和 Metal 实际画出来的样子，见本节末尾），或 `road`（road-fix 起：`-corridor -force-vulkan -autoshot-road`，1280 × 720，不画 HUD，拍路面 bug 的 24 处，修之前和修之后各拍一次比较），或 `sign`（`-autoshot-signs`，路牌的 14 个地点，1280 × 720、不画 GUI） | route 60–95 分钟；hud 约 25 分钟；sim 约 25 分钟（两个作业先后跑，加上 macOS 排队）；road 播放器最多 6600 s；sign 播放器最多 7200 s | route：分支 `autoshot`（main）或 `autoshot-<分支>`：`corridor/*.jpg`、`status.txt`、`player.log`；hud：分支 `hudshot` / `hudshot-<分支>`：`hud/hud_*.jpg`；sim：分支 `simshot` / `simshot-<分支>`：`hud/hud_*.jpg`；road：分支 `roadshot` / `roadshot-<分支>`：`road/road_*.jpg`；sign：`signshot` / `signshot-<分支>`：`sign/*.jpg`、`sign/status.txt` |
| `ios-build.yml` | Ubuntu 上 GameCI 出 Xcode 工程，macOS 15 上用默认的 Xcode（16.4）`xcodebuild` 出未签名 IPA | 20–50 分钟（有缓存时 Unity 约 11 分钟、Xcode 约 6 分钟，加上 macOS 排队） | artifact；完成后自动触发 release-ipa |
| `release-ipa.yml` | 把 IPA 和 SHA-256 发布到 Release：`main` → `ios-latest`，其他分支 → `ios-<分支>` | 1 分钟 | `https://github.com/hornetchan-art/shenzhen-bay-/releases/download/<tag>/ShenzhenBay-unsigned.ipa` |
| `unity-build.yml` | 旧的 Linux 编译检查 | | |

常用命令（在仓库目录里）：

```bash
gh api -X POST repos/hornetchan-art/shenzhen-bay-/actions/workflows/smoke.yml/dispatches -f ref=<分支>
gh api -X POST repos/hornetchan-art/shenzhen-bay-/actions/workflows/autoshot.yml/dispatches -f ref=<分支> -f "inputs[mode]=hud"   # HUD 截图
gh api "repos/hornetchan-art/shenzhen-bay-/actions/runs?branch=<分支>&per_page=5" --jq '.workflow_runs[] | "\(.id) \(.name) \(.status) \(.conclusion)"'
gh api repos/hornetchan-art/shenzhen-bay-/actions/runs/<run>/jobs --jq '.jobs[].id'
gh api repos/hornetchan-art/shenzhen-bay-/actions/jobs/<job>/logs > job.log      # 然后 grep SMOKE
git fetch origin autoshot-<分支> && git show origin/autoshot-<分支>:corridor/status.txt
gh run rerun <run> --failed                                                         # macOS 机器没接单时
```

- 不能用 `gh pr` / `gh issue` 子命令（在 Kiro 沙箱里走 GraphQL，会失败），用 `gh api` 的 REST 接口；开 PR：`gh api repos/hornetchan-art/shenzhen-bay-/pulls -f title=... -f body=... -f head=<分支> -f base=main`。
- 沙箱里不能往 `uploads.github.com` 上传 Release 资产（401），只有 CI 能。
- Library 缓存：`Library-LinuxURP-`（回退 `Library-Linux-`）、`Library-iOSURP-`。
- Unity 许可证在 secrets（`UNITY_LICENSE`、`UNITY_EMAIL`、`UNITY_PASSWORD`）。
- autoshot 的顺序：护栏撞断（93、94）、隧道（95、96）、车流车模（90–92），然后沿路线 8 处（00–07，停车和行驶各一张）。每张图都会更新 `status.txt`，所以到时间被停也留得下结果。
- autoshot `mode: hud` 的顺序：加载画面（`hud_00_loading`）、起点（01）、深圳湾大桥上计时 180 km/h（02）、过第 1 个检查点（03）、港岛街道（04）、离开路线 45 m（05）、暂停面板（06）、山顶道（07）；`status.txt` 最后一行是小地图的光栅化统计。
- autoshot `mode: road`（road-fix）：`AutoShot.RoadSpots` 里的 24 处（`road_01_bay_bridge_ridge` 到 `road_18_kwai_chung` 是 road-fix，`road_19_yuen_long_merge` 到 `road_24_glenealy_robinson` 是 road-fix-2 的立交点；路线上的点按里程，别处按坐标和朝向），用测试接口 `PlaceAtForTest`（放到那一点最高的路面上）把车停在点前 20 m；相机是游戏的跟车相机（chase）或 low（车旁、贴路面）、high（后上方）、side（右边远处），有的点拍两种，共 29 张。比较修之前和修之后：把修之前的提交推成一个分支（这次是 `road-fix-before` = 08a6611），两边各跑一次，再把同名图拼在一起。smoke 的 `ProbeRoute` 行在 `largest step` 后面也打印位置（`at s=… m`）。
- autoshot `mode: sign` 的顺序：深圳的 sz_dongbin_shahe（去向）、sz_keyuan_dengliang（路名）、sz_side_link_70（限速）、sz_beihuan_g107（北环大道快速路门架，G107、出口 2B，不在路线上：按坐标找）、sz_bay_bridge_100（桥面限速），香港的 hk_kswh_80（限速）、hk_ha_tsuen、hk_ylh_route3、hk_tlh_route9、hk_wkh_deck_shatin（桥面悬臂）、hk_wkh_taikoktsui、hk_whc_central（去向）、hk_eastern_st、hk_robinson_garden（路名），路线上的按路线位置传送（`TeleportForTest`）。每处：在 400 m 内（hk_wkh_taikoktsui 450 m，它的路牌离表里的点 407 m）找朝着车的那类路牌（`RoadSigns.Find`），车停在它前面 70 m（去向牌）或 25 m（其他）的同一层路上（`PlaceOnRoadForTest`）；整个视距（雾的终点 + 500 m）里先藏路牌、再显示，各等 2 帧读绘制次数、三角形和内存，记 `sign <名字> full view: off … / on … / delta …`（预算：最多 +40 次绘制、+150k 三角形）；拍 `<名字>_chase`（游戏相机）；再停掉游戏，把相机放在锚点线上牌前 30 m / 12 m、路面上 1.4 m，对着牌面中心、视角缩小到牌面占画面宽的 40 %（只缩不放）拍 `<名字>_face`，记 `sign <名字>: #id 类型 SZ/HK rect=x0,y0,x1,y1`（牌面四角投到截图上的像素，y 从上往下）。找不到时记 `sign <名字>: NO <类型> sign within 400 m`。对照图用 `read/tools/signcompare.py`（TOOLS.md 第 4 节）。触发：`gh api -X POST repos/hornetchan-art/shenzhen-bay-/actions/workflows/autoshot.yml/dispatches -f ref=<分支> -f "inputs[mode]=sign"`，约 30–45 分钟；`git fetch origin signshot-<分支> && git show origin/signshot-<分支>:sign/status.txt`。
- autoshot `mode: sim`（iOS 模拟器）：两个作业。`sim-project`：Ubuntu 上 GameCI 用 `BuildScript.BuildIOSSimulator`（模拟器 SDK、arm64）出 Xcode 工程；`sim-shots`：macOS 15 上用 Xcode 26 编译模拟器版（模拟器系统是 iOS 26.2），建一台 iPhone 13 模拟器（没有就用最新的 iPhone），装上后用 `simctl launch` 带 `-corridor -autoshot <应用数据目录> -autoshot-gui -autoshot-hud -autoshot-wait` 启动。游戏每拍一张就写 `pending.txt` 并停住（`Time.timeScale = 0`），脚本用 `simctl io screenshot` 截整个屏幕、转成横屏、写 `taken.txt`，游戏再继续。截图在分支 `simshot-<分支>` 的 `hud/`，`player.log` 是应用的输出。游戏在模拟器里自动转成横屏（`Bootstrap`）。模拟器的 GPU 不支持浮点格式的 MSAA，`Urp.FitMsaa` 在模拟器里（GPU 名字含 “simulator”）把 MSAA 关掉，真机不变。模拟器版是开发版构建，帧率和真机没有可比性，截图只看样子。

## 10. HUD（`Hud.cs`、`PeakRoadHud.cs`、`MiniMap.cs`）

- **单位**：点（pt）。`Hud.S = min(屏宽 / 844, 屏高 / 390)` 像素每点，画布至少 844 × 390 pt（iPhone 13 正好 S = 3）。安全区来自 `Screen.safeArea`（或 `-safe-insets`），左右边距 12 pt，顶部 8 pt，底部 10 pt；面板之间 8 pt。
- **布局**（iPhone 13 横屏，pt，第三轮的紧凑版；尺寸常量在 `PeakRoadHud.cs` 开头）：
  - 左上比赛面板 168 × 66：计时（26 pt，没开始灰色、完赛绿色），右边“检查点 2/6”；下面 3 pt 的路线进度条；最下一行左边最佳成绩（黄色；自由驾驶时显示“自由驾驶”），右边已开 / 全程 km。
  - 右上车速面板 148 × 66：车速（38 pt）+ km/h，下面 20 格功率条（电机功率占满功率的比例，不写百分比）。
  - 上中“岛”高 30（路线箭头 + 路名中英文，放不下时只留中文；离开路线 25 m 以上变橙色，显示“离开路线 N m”和“跟着箭头回到路线”；有消息时变成 34 或 50 高显示消息，检查点黄点、逆行红色、完赛绿点）；岛下面 5 pt 是诊断小胶囊（9 pt，两行，加载实景时第三行）。
  - 比赛面板下面小地图 168 × 104；车速面板下面工具条，高 32、和车速面板差不多宽：↻ 重来、“视角”、⇥ 下一段（只在深港全程）、暂停（两竖条）。
  - 左下方向键两个 70 pt 圆钮；右下刹车 70、油门 80 圆钮；间距 12，触摸区域每边比按钮大 5 pt。左列底边离方向键约 100 pt，右列底边离踏板约 165 pt。
  - 最底下署名一行（7 pt）。没有档位和车名（第一、二轮有）。
- **玻璃**：`Hud.Glass` 的种类（数值在 `Hud.SpecOf`）：Panel（卡片、工具条，0.38）、Chip（面板里的小块，0.32，无阴影）、Rim（只画边，盖在小地图上）、Button / Green / Red 和按下的 …On（0.28 加红绿色调，按下时色调和不透明度变大）——这些是驾驶时的透明玻璃（第四轮）：后面的画面只暗约五分之一，边缘高光更亮，外面的阴影很淡；Sheet（暂停面板，0.97）和 Card（菜单的地图卡片，0.74）还是深色玻璃。纹理在 `MakeGlass` 里按线性光合成（阴影、填充、顶部高光、边缘高光）存成 sRGB，GPU 再按线性混合，和设计稿一致。
- **文字阴影**：`Hud.TextShadow` 大于 0 时，`Hud.Text` 先在下面 `Hud.ShadowDy`（0.6 pt，iPhone 13 上 2 像素）画一份黑色（不透明度 = TextShadow × 文字的不透明度），再画文字。`DrawHud` 画驾驶 HUD 时设成 0.55（暂停面板之前和出错时都会关掉），暂停键的两竖条也画同样的阴影。驾驶 HUD 的灰字比 iOS 的 secondary / tertiary 亮（0.81、0.54，`PeakRoadHud` 的 `Sec`、`Ter`），因为透明玻璃后面可能是亮的墙。每帧多 25 次左右的文字绘制。按下时按钮用 `GUIUtility.ScaleAroundPivot` 放大 6 %（不为每个尺寸生成新纹理）；按下样式的纹理在第一帧就生成好。
- **文字**：`Hud.Text(x, 基线, …)`，左 / 中 / 右对齐不需要先量宽度；`Hud.Width` 量宽度，固定文字缓存。字体纵向度量：Inter 上 0.969 / 下 0.241 em，Noto Sans SC 上 1.16 / 下 0.288 em。
- **触屏**：按钮区域在画的时候记下（像素，GUI 坐标），`ReadInput`（按住：方向、刹车、油门）和 `Tap`（点按：工具条、暂停面板）用。暂停时只处理面板：开关、色块、返回地图选择、继续；点面板外面也是继续。
- **小地图**：车在面板宽度中间、离底 38 %，车头朝上；宽度随车速 600 → 950 m；纹理覆盖 3.2 km，车离纹理中心够远、视野要出边时在后台重画（中心放在车前方，约每 1 km 一次）；上传 1.6 MB。下一个检查点（或终点）在图内时画黄点（红点）；指北针的 N 跟着转。山顶道单独的地图只有赛道。
- **只有 IMGUI**：HUD、菜单、加载画面都由 `Hud` 用 IMGUI 画，旋转（箭头、指北针）和按下放大用 `Hud.BeginRotate/BeginScale`（改 `GUI.matrix`）。第二轮的 iOS 原生视图（`NativeHud`，Liquid Glass）在第三轮删掉了（c765421；用户说手机很快发热、小屏幕太挤）。错误提示（`ErrorOverlay`）在屏幕中间，不会被角上的面板盖住。

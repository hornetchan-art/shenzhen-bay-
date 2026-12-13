# Unity 版路线图：从 hk-race 到"地平线风格"港深驾驶游戏

更新：2026-12-13。本文是规划和操作指南，没有改动 Unity 代码。

## 0. 目标和现实边界

"地平线级"拆开来是四件事：**开放世界地图、好的驾驶手感、写实画面、持续的活动内容**。
《极限竞速：地平线》是几百人的团队做了好几年的游戏，我们能做的是**一个有这四项的高质量垂直切片**，然后逐步扩大：

- 第一个可玩版本：港岛山顶道（3.84 km），照片级实景地图，写实超跑，真实物理，计时赛。
- 之后：港岛更多道路连成路网 → 自由驾驶 → 活动/对手/交通 → 深圳湾。
- 平台：iPhone 优先，所以渲染管线选 **URP**（HDRP 不支持移动端）。

## 1. 仓库现状审查

| 级别 | 问题 | 依据 | 建议 |
| --- | --- | --- | --- |
| 高 | **两个 CI 都在失败** | Linux：`unityci/editor:ubuntu-6000.3.30f1-linux-il2cpp-3` 镜像不存在（Docker Hub 上同版本只有 `-4`）。iOS：`unity license activate --file` 报 `Machine bindings don't match`，个人版 `.ulf` 绑定本机，不能在 GitHub 的 macOS 机器上直接激活 | 见第 6 节：改用 GameCI 在 Ubuntu 上出 Xcode 工程，再在 macOS 上 `xcodebuild` |
| 高 | **玩家车模不能商用** | `u9x.glb` 元数据：Sketchfab，作者 Ddiaz Design，许可 **CC BY-NC-SA 4.0**（非商业、相同方式共享、必须署名），仓库里没有署名 | 现在至少补署名；要上架或商用必须换成授权车模或自建车模。"仰望/U9"是比亚迪商标，商用要授权 |
| 高 | **卫星底图不能再分发** | README 写明来自 Esri World Imagery z16 | Esri 底图不能离线打包进 App 分发；正式版改用 Sentinel-2（10 m，免费）或买商业影像；香港一侧用地政总署数据 |
| 中 | 混元 3D 生成的春笋 | `chunsun*.glb`、`models/chunsun_original.glb` | 上架前核对腾讯混元 3D 社区许可（有地区和用途限制） |
| 中 | **大文件直接进 Git 和 Pages** | `models/chunsun_original.glb` 83 MB（GitHub 单文件上限 100 MB），`.git` 已 146 MB；Pages 会把 `.blend`、GLB 全部发布 | 大于 10 MB 的模型改用 Git LFS 或 Releases；Unity 工程以后放独立仓库或子目录，不要整个发布到 Pages |
| 中 | 画面上限低 | 内置渲染管线（`Packages/manifest.json` 没有 URP/HDRP），运行时用 `Shader.Find("Standard")` 现建材质 | 迁到 URP，材质做成资产 |
| 中 | 启动慢、不可扩展 | `CityBuilder` 每次启动从 2.2 MB JSON 现场生成 9561 栋楼 | 改成编辑器里预先烘焙成 Prefab，用 Addressables 分块加载 |
| 中 | 驾驶是"推箱子" | `CarController` 用 `AddForce` 推车身、直接抹掉横向速度、`MoveRotation` 转向，没有轮胎模型 | 换成 WheelCollider 或专业车辆物理插件（第 3 节） |
| 低 | 界面用 `OnGUI` | `CarController`、`RaceManager` | 换成 uGUI 或 UI Toolkit，配合新版 Input System 做触屏 |
| 低 | 三条产品线并行 | `game.html`（深圳湾网页）、`hk-race/`（山顶道网页）、Unity 工程 | 定下 Unity 是主线，网页版只做预览和测试 |
| 低 | 没有素材来源记录 | 许可信息散落在提交记录和 README 里 | 新建 `docs/SOURCES.csv`：每个素材的来源、许可、作者、能否商用 |

## 2. 把 hk-race 的做法搬到 Unity

| hk-race 网页版 | Unity 版对应做法 |
| --- | --- |
| three.js + 3d-tiles-renderer 加载地政总署瓦片 | **Cesium for Unity**（Apache-2.0，支持 iOS/Android、KTX2、3D Tiles）加载同一个 tileset，`Cesium3DTileset` 填 URL + `?key=` |
| 着色器里挖掉路面下的网格 | `CesiumPolygonRasterOverlay` 沿路画多边形裁剪（`excludeSelectedTiles` 可直接不加载完全在路面里的瓦片）；或者自定义材质 + `CesiumTileExcluder` |
| `track.json` 中心线 + 实景采样高度 | 同一份 `track.json` → Unity **Splines** 包（`com.unity.splines`）生成路面网格、路肩、护栏 |
| 护栏硬墙 | 护栏网格加 `MeshCollider`；路面网格单独做碰撞，实景网格只在需要时开 Cesium 的 "Create Physics Meshes" |
| 跳过超大瓦片 | 离线预处理：下载赛道周边瓦片，减面、重压贴图，导出成自己的 tileset 或 Prefab |
| Service Worker 本地缓存 | 数据直接打进 App 包，或首次启动下载数据包到本地；Cesium 自带磁盘缓存 |
| 航拍里的树像碎片 | 在树冠区域用多边形把实景网格挖掉，换成真正的树模型（SpeedTree 或程序化分枝树 + 镂空叶片） |
| 手写简化物理 | 真实车辆物理（第 3 节） |

`hk-race/tools/` 里的 Python 脚本（取 OSM 中心线、采样高度、规划瓦片）可以原样复用，输出格式不变。

## 3. 技术选型

| 项 | 选择 | 理由 |
| --- | --- | --- |
| 引擎 | Unity 6（保持现有 6000.3.30f1） | 工程已经是这个版本 |
| 渲染 | **URP** + 后处理（Bloom、色调映射、景深）+ 反射探针 + 实时阴影 | iPhone 可用，画质比内置管线高一档 |
| 实景地图 | Cesium for Unity | 直接支持 3D Tiles、物理网格、多边形裁剪、瓦片排除 |
| 道路 | Unity Splines | 官方包，适合按中心线拉路面和护栏 |
| 车辆物理 | 原型用 WheelCollider；正式版考虑 NWH Vehicle Physics 2 或 Edy's Vehicle Physics（付费） | 轮胎打滑、悬挂、差速器、ESC 这些自己写成本很高 |
| 镜头 | Cinemachine | 追尾、车内、电影镜头切换 |
| 输入 | Input System + 触屏控件（以后支持手柄） | 替换 `OnGUI` 按钮 |
| 数据加载 | Addressables | 按区域分块加载城市和赛道 |
| 车模 | 买授权车模，或者按公开尺寸自建 | 现在的 `u9x.glb` 不能商用 |

## 4. 分阶段计划

时间按 1 名开发者配合我（写代码和数据管线）粗估，只供排期参考。

### P0 地基（1–2 周）
- 修 CI（第 6 节），能自动出 iOS 包。
- 迁到 URP；大文件改 Git LFS；新建素材来源表。
- 给 `u9x.glb` 补署名，或先换成 hk-race 里的自建车模。
- **验收**：推送后 CI 产出可安装的 IPA；仓库里所有素材都有来源和许可记录。

### P1 山顶道垂直切片（3–4 周）
- Cesium for Unity 加载地政总署瓦片，地理原点设在山顶道。
- 读取 `hk-race/track.json`，用 Splines 生成路面、路肩、护栏和碰撞。
- 多边形裁剪掉路面下的实景网格。
- WheelCollider 车辆 + 追尾镜头 + 计时赛（起点、3 个检查点、终点）。
- **验收**：iPhone 上 30 fps 跑完全程；路面不穿模；撞护栏不会穿出去。

### P2 手感和画面（4–8 周）
- 车辆物理调校：抓地、漂移、重心转移、刹车点。
- 声音：引擎、轮胎、风噪。
- 画面：时间变化的天空和光照、反射、后处理、雨天。
- 把山顶道两侧航拍里的树换成真树模型。
- **验收**：不看界面，只看画面和听声音，就能分清是在加速、过弯还是打滑。

### P3 内容和开放世界（8 周以上）
- 更多港岛道路：浅水湾到赤柱、中环海滨、司徒拔道，连成路网。
- 自由驾驶 + 地图 + 活动点（地平线式的"嘉年华"活动）。
- AI 对手、路上交通。
- 深圳湾一侧接入（OSM 白模 + 材质 + 精修地标）。

**进度（2026-12）：深港全程地图第一步（先铺路）已完成。** 菜单第三项"深港全程 · 深圳湾→山顶"：
深圳湾 → 深圳湾公路大桥 → 港深西部公路 → 元朗 → 大榄隧道 → 汀九桥 → 长青隧道 → 西九龙 → 西区海底隧道 →
半山 → 马己仙峡道 → 山顶道 → 山顶，54.2 km（OSRM 路线）。路线 150 m 内所有 OSM 道路 + lan 的深圳湾路网共 7,778 条
都能开；桥有护栏、桥墩，隧道有墙和顶；地形 60 m（香港用地政总署 5 m DTM，其他用 Copernicus），路下面的地形都挖低了；
山顶道和 lan 的深圳城市按真实坐标放进同一个世界。数据管线见 `hk-race/tools/unity_bake/README.md` 的 "Corridor world"。
第二步（2026-12）：滨海大道计时也搬进这张开放地图；路两侧 4.5 m 路肩接到地形上；按车道和方向画标线（深圳黄色、
香港白色中线）；桥和高架有混凝土护墙加钢护栏，隧道有波形护栏和灯；主干道约 1.6 万盏路灯（GPU instancing）；
ESA WorldCover 树木覆盖区（路旁 140 m 内）约 8.7 万棵树，地形按土地覆盖着色；电机啸叫和风噪程序音效；
lan 城市坐标按 OSM 拟合了比例（边缘差 9 m）；补了福田路网。
下一步：香港一侧的建筑（OSM/CSDI 楼宇轮廓 + 高度）、更细的路边地形（60 m 地形在陡坡上会把路旁削成平台）。

### P4 发布准备
- 所有素材换成可商用版本；地政总署、OSM 署名放进游戏的"致谢"页。
- 性能和包体：按区域拆分数据，首次启动下载。
- TestFlight 测试，然后上架。

## 5. 外部参考

- [interactive-3d-city-sandbox](https://github.com/Kyrie11123/interactive-3d-city-sandbox)：**AGPL-3.0-only**。可以学方法，但不要把代码或模型复制进本仓库，否则本仓库也要按 AGPL 开源。
- [city-sandbox Skill](https://github.com/Kyrie11123/city-sandbox)：**MIT**，可以用，保留版权声明即可。对本项目有用的部分：
  - OSM 转局部米制坐标、楼高覆盖率统计（我们的 `hk-race/tools/geo.py` 已有同类功能）。
  - 防闪烁做法：OSM 重叠楼体去重、相邻墙体微内缩、单面渲染。
  - 分枝树干 + 镂空叶片的植被做法，可用于替换航拍里的树。
  - 素材来源表、地标工作卡的模板思路。
  - 它的主体是网页沙盘（单文件离线 HTML），渲染和打包部分对 Unity 用处不大。

## 6. CI 修复指南

现在两个失败的原因不同，建议合成一个流程：

1. **准备许可证**（按 [GameCI 激活文档](https://game.ci/docs/github/activation/)）：在自己电脑的 Unity Hub 里登录 → Preferences → Licenses → Add → Get a free personal license，拿到 `.ulf` 文件内容，存进仓库 Secrets 的 `UNITY_LICENSE`，另存 `UNITY_EMAIL`、`UNITY_PASSWORD`。复制完退出 Unity Hub 登录，把席位还回去。
2. **Ubuntu 上出 Xcode 工程**：`game-ci/unity-builder` 升到 v6（当前最新 v6.0.1），`targetPlatform: iOS`，`buildMethod: BuildScript.BuildIOS`。如果暂时留在 v4，就加 `customImage: unityci/editor:ubuntu-6000.3.30f1-ios-4`。
3. **macOS 上编译**：把上一步的 `Build/iOS` 作为产物传给 `macos-15` 任务，跑现在 `ios-build.yml` 里那段 `xcodebuild` 和打包 IPA。这样 macOS 上不需要激活 Unity。
4. **触发方式**：macOS 机器的计费是 Linux 的 10 倍，建议改成手动触发（`workflow_dispatch`）或打 tag 时触发，不要每次推送都跑。

## 7. 分工

| 谁 | 做什么 |
| --- | --- |
| 我（Kiro） | C# 脚本、数据管线（Python）、CI 配置、文档、网页预览版 |
| 你 / lan | 在 Unity 编辑器里打开、调场景和手感、真机测试、美术取舍、Apple 开发者账号和签名 |

我在这个环境里没法运行 Unity，所以每次改 C# 都要靠 CI 或你本地打开来确认能编译。

# 进度与待办

更新于 2026-12-15，`rails-tunnels-facades` 合并到 `main` 时。

## 版本和安装包

| 版本 | 提交 | 安装包（Release） | SHA-256 | 说明 |
|---|---|---|---|---|
| `main`（现在） | 合并 `rails-tunnels-facades` | `ios-latest` | 看 Release 页面（合并后 CI 重新出包） | 游戏内容和下一行一样；另外多了 `read/`、保留的蓝玻璃着色器、autoshot 的拍摄顺序 |
| `rails-tunnels-facades` | d9185e4 | `ios-rails-tunnels-facades`（305,472,554 字节） | `31a6bcde30d65339c5c55ac521d05b994f00882a6bd7e83f5acdcc120fe75afd` | 已下载核对 |
| `hk-perf-visuals` | 8d62ef0 | `ios-hk-perf-visuals` | `d732cae09ebc6a79959069a9b83d664cf92e6278bdbef7af8c35993ee3e3d340` | 等于合并前的 `main`（a058c2c） |
| `urp` | 242890c | `ios-urp` | `64c898f9b706b52a4cb7fa93c2d8696c58a78178492da3a15939bbb1ff0a7e3b` | 刚换 URP 时的版本 |

下载地址：`https://github.com/hornetchan-art/shenzhen-bay-/releases/download/<tag>/ShenzhenBay-unsigned.ipa`（用 Sideloadly 装）。`ios-latest` 每次 `main` 出包都会被替换，其他 Release 不会变。

## 怎么退回

- **代码**：合并是一个提交，历史都在，不会丢。要撤销就在 GitHub 那个 PR 页面点 “Revert”（会生成一个撤销用的 PR，合并它就回去了），或者在新分支上 `git revert -m 1 <合并提交>` 再开 PR。不要 force push，不要直接改 `main`。
- **安装包**：旧版本的包都在上表各自的 Release 里，直接装旧包就行。

## 这一版做了什么（`rails-tunnels-facades`）

- **60 fps**：去掉 Unity 6.3 在 iOS “很热”时的 30 fps 锁（iOS 构建日志确认：`iOS thermal FPS patch applied`）；外部限帧时帧率保护不再降档；升档等待从 30 秒改 20 秒；泛光从 1/4 分辨率开始；HUD 样式只建一次；UI 字体补齐“热”“绘”等字；HUD 显示省电模式和“系统限帧”。
- **护栏**：快速路 395 km 立体波形护栏，能撞断（碎片、减速、钢铁声），400 m 外复原；桥上混凝土护墙 + 钢栏杆（不能撞开）；深港全程里的山顶道护栏也换成波形护栏。
- **隧道**：只受隧道灯照明；检修道、瓷砖墙、灯带、射流风机、出口标志；隧道管挡住阳光。
- **外墙**：24 张外墙的纹理数组。深圳 9,561 栋楼按楼高、占地、屋顶颜色选外墙，很多底层是商铺；香港楼按类型和高度选，颜色向实景网格量出的墙色靠；写字楼 7 种照片外墙 + 3 种玻璃幕墙。
- **蓝玻璃**：程序化蓝玻璃着色器 `GlassFacade` 不再用于楼宇，但按用户要求保留在仓库里，`Urp.GlassFacade(fade)` 能直接用（用法见 SYSTEM.md 第 6 节）。lan 原来的两张蓝玻璃贴图 `Assets/Resources/blueglass.jpg`、`facade.jpg` 也还在。

## 已经验证的

- smoke（提交 0541839）：`SMOKE done ok=True errors=0`；路线 400 个点都在路上，最大台阶 0.95 m；130 km/h 平顺度和上一版相同；网格约 329 MB、710 万顶点。
- autoshot（提交 0541839）：沿路线 16 张图正常，深圳和香港的楼换上了多种外墙，桥墩是混凝土 PBR，桥上能看到栏杆，快速路旁能看到波形护栏。护栏撞断、隧道、车流车模那几张没拍到（软件渲染太慢，CI 到时间限制时还在拍路线）；已改成先拍这几张，时间限制放宽到 75 分钟，重新跑在 run 49490941505。
- IPA（提交 d9185e4）：下载后 SHA-256 一致，压缩包完整，里面有 `PeakRoad/Facade`、`PeakRoad/Rail`、`PeakRoad/Tunnel`、外墙数组、`Corridor/rails`、`PR_LowPowerMode`。

## 等验证

- autoshot 的 93/94（护栏撞断）、95/96（大榄隧道、西隧）、90–92（车流车模）：在分支 `autoshot-rails-tunnels-facades` 上看，有问题就修。
- 合并后 `main` 的 smoke 和 iOS 构建（恢复的 `GlassFacade` 着色器和以前通过编译的版本一样）。
- 真机：港岛玩久了还能不能保持 60 fps；如果还掉，要用户截 HUD 两行（发热状态、CPU/GPU 毫秒、档位、是否“系统限帧”）。
- 真机：撞护栏的手感（减速多少、声音）；隧道的亮度；外墙在手机上的观感。

## 已知问题

- 单独的山顶道地图（不是深港全程里的那段）护栏还是旧的平板加立柱。
- 编译检查有两条已知的假错误（`FrameTiming.cpuMainThreadFrameTime`、`cpuRenderThreadFrameTime`），`check.sh` 已经忽略。
- `road_surface.py` 烘焙时 Triangle 会打印几次 “Internal error in segmentintersection()”，但所有格子都建成了。
- HDR 屏幕输出在 CI 里测不了（CI 没有 HDR 屏幕）。
- 外墙是按深港常见样式做的，不是每栋楼的真实外观（没有逐栋的街景数据）。
- 上架或商用前要处理授权：U9X 车模是 CC BY-NC-SA（只能非商业），深圳卫星图来自 Esri（不能再分发），春笋模型要核对混元 3D 的许可（见 TOOLS.md 第 7 节）。

## 等用户决定

- 车辆物理：继续改进自己的操控（漂移、重心转移、胎噪），还是做一个 Randomation Vehicle Physics（MIT）的“物理模式”原型（要给路面做碰撞体、重写驾驶）。问过两次，还没回答。

## 下一步

1. 看 autoshot 新拍的护栏撞断、隧道、车模截图，修发现的问题。
2. 拿到真机的 HUD 数据后，调帧率保护的档位和预算。
3. 按用户对车辆物理的选择做操控。
4. 单独的山顶道地图也换成波形护栏。

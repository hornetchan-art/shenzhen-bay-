# 进度与待办

更新于 2026-12-15，工作分支 `apple-hud`（苹果风格 HUD）推送后。

## 版本和安装包

| 版本 | 提交 | 安装包（Release） | SHA-256 | 说明 |
|---|---|---|---|---|
| `apple-hud`（工作分支，PR #3） | a96d34f | `ios-apple-hud`（305,637,951 字节） | `86844c0d44e25691fceb78a09ef5ad1c1552570f7cdb738bd7d69c4cfcc8df31` | 苹果风格 HUD、小地图、暂停面板、新菜单；手机上用 iOS 原生界面（Liquid Glass）。已下载核对。之后的提交只改了模拟器和截图流程 |
| `main`（现在） | 合并 `rails-tunnels-facades` | `ios-latest` | 看 Release 页面（合并后 CI 重新出包） | 游戏内容和下一行一样；另外多了 `read/`、保留的蓝玻璃着色器、autoshot 的拍摄顺序 |
| `rails-tunnels-facades` | d9185e4 | `ios-rails-tunnels-facades`（305,472,554 字节） | `31a6bcde30d65339c5c55ac521d05b994f00882a6bd7e83f5acdcc120fe75afd` | 已下载核对 |
| `hk-perf-visuals` | 8d62ef0 | `ios-hk-perf-visuals` | `d732cae09ebc6a79959069a9b83d664cf92e6278bdbef7af8c35993ee3e3d340` | 等于合并前的 `main`（a058c2c） |
| `urp` | 242890c | `ios-urp` | `64c898f9b706b52a4cb7fa93c2d8696c58a78178492da3a15939bbb1ff0a7e3b` | 刚换 URP 时的版本 |

下载地址：`https://github.com/hornetchan-art/shenzhen-bay-/releases/download/<tag>/ShenzhenBay-unsigned.ipa`（用 Sideloadly 装）。`ios-latest` 每次 `main` 出包都会被替换，其他 Release 不会变。

## 怎么退回

- **代码**：合并是一个提交，历史都在，不会丢。要撤销就在 GitHub 那个 PR 页面点 “Revert”（会生成一个撤销用的 PR，合并它就回去了），或者在新分支上 `git revert -m 1 <合并提交>` 再开 PR。不要 force push，不要直接改 `main`。
- **安装包**：旧版本的包都在上表各自的 Release 里，直接装旧包就行。

## 这一版做了什么（`apple-hud`）

用户给了一张赛车游戏 HUD 的参考图（左上圈数/时间/名次，上中赛事名，右上大号车速和 BOOST 条，左下小地图，下中车名、档位、漂移分，右下氮气），要求“参考这个 ui 用苹果ui”。做法：布局照参考图，样式照 iOS 深色模式和 Liquid Glass；游戏里没有的数据不编（见下表）。

| 参考图 | 现在显示 |
|---|---|
| LAP 2/3 + 进度条 | 检查点 2/6 + 路线进度条（已开 km / 全程 km） |
| 01:34.62 | 计时（没开始是灰色，完赛变绿） |
| 1/8（名次） | 最佳成绩（黄色）；没有对手，所以不显示名次 |
| 竞速赛 - 深圳湾海岸赛道 | 顶部中间的“岛”：路名（中文 + 英文）和路线箭头；有消息（检查点、逆行、完赛）时岛变大显示消息 |
| 189 km/h + BOOST 85% | 车速 + 24 格功率条（电机功率占满功率的百分比；刹车时显示“制动”） |
| 小地图 | 车头朝上的小地图：真实路网、路线（蓝色）、海、下一个检查点、指北针、所在地（深圳/香港） |
| GEAR D、车名 | 底部中间：D / R，“仰望 U9X · 车色” |
| 漂移 +120、NITRO x3 | 游戏没有漂移计分和氮气，不显示 |

- **样式**（`Hud.cs`）：深色半透明玻璃面板（阴影、顶部高光、上亮下暗的边缘高光）、胶囊和圆形按钮、iOS 系统色；数字和英文用 Inter Display SemiBold（OFL，数字改成等宽，车速和计时不跳），中文还是 Noto Sans SC。按点（pt）排版：iPhone 13 上 1 pt = 3 像素，844 × 390 pt 的画布；避开刘海和底部横条的安全区（左右 47 pt，下 21 pt）。
- **小地图**（`MiniMap.cs`、着色器 `PeakRoad/HudMap`）：后台线程把车周围 3.2 km 的路网、路线、海画进 640 × 640 的距离纹理（5 m 一格），着色器按车头方向旋转并裁圆角；开出约 1 km 才重画一次。随车速缩放（650 → 1050 m 宽）。
- **按钮**：方向、刹车、油门是圆形玻璃按钮（按下时放大、变亮）；右侧工具条：重来、视角、下一段（深港全程）、暂停。原来的“菜单、声音、车色、车流、HDR”五个按钮放进暂停面板：三个 iOS 开关、9 个车色色块、“返回地图选择”“继续”。暂停时游戏和声音都停（`Time.timeScale = 0`），电脑上 Esc 也能暂停。
- **还在**：帧率和诊断两行（岛下面的小胶囊里，格式不变）、实景加载进度、底部署名一行。
- **菜单和加载画面**：同样的风格（地图卡片、色块）。
- **性能**：HUD 还是 IMGUI（HDR 输出下颜色正确）。`OnGUI` 只在 Repaint 画、关掉 GUILayout（以前每帧要跑两遍），玻璃纹理按屏幕尺寸只生成一次，常用字符串缓存。没有做真正的背景模糊（IMGUI 拿不到画面，要另写 URP 渲染通道）。
- **CI**：autoshot 加了 `mode: hud`（按 iPhone 13 的比例 1266 × 585 和安全区拍 HUD：加载、起点、桥上计时、过检查点、港岛、离开路线、暂停面板、山顶道），结果在分支 `hudshot-<分支>`；smoke 会打印一次小地图光栅化的结果。
- **第二轮：iOS 原生界面**（用户：“可以用ios的ui吧”）。手机上 HUD、菜单、加载画面都改成 iOS 自己的视图（`Plugins/iOS/NativeHud.mm` + `NativeHud.cs`）：iOS 26 上是 Liquid Glass（`UIGlassEffect`，要用 iOS 26 SDK 构建），更早的系统用系统模糊材质；字体是 SF Pro（数字等宽）和苹方；箭头、重来、下一段用 SF Symbols；暂停面板里是真的 `UISwitch`。布局还是 C# 那一套（IMGUI 和原生共用），每帧只把变了的元素送给原生；原生视图不接触摸，触屏还是 Unity 按自己的布局判断。小地图仍由 Unity 画，原生只画边框和上面的小块。暂停面板多了一个开关“iOS 原生界面”，关掉就回到 IMGUI 画的版本（方便对比，也是出问题时的退路）。
- **iOS 构建**改用 Xcode 26.3（iOS 26.2 SDK，Liquid Glass 需要），失败时自动用 Xcode 16.4 再构建（那样只有模糊材质）。
- **模拟器截图**：autoshot 加了 `mode: sim`：用模拟器 SDK 出 Xcode 工程，在 macOS 上用 Xcode 26 编译，在模拟的 iPhone 13 里跑 HUD 那一组画面，每张由 `simctl io screenshot` 截整个屏幕（包括原生视图；游戏用 `-autoshot-wait` 等截图完成），结果在分支 `simshot-<分支>`。

## 已经验证的

- `apple-hud`：本地 C# 编译检查通过（`compile check ok`，另外按 `UNITY_IOS` 编译一遍也只有那两条已知错误）。HUD 的设计稿（Python 按同样的尺寸、颜色和线性混合画在 autoshot 截图上，小地图用真实路网数据）看过，玻璃面板在线性混合下要 0.74 的不透明度才够深。
- smoke（提交 4c358c3，IMGUI 版 HUD）：`SMOKE done ok=True errors=0`；三张图的小地图光栅化都正常（山顶道 1,388 段赛道；滨海和深港全程起点 19,500 段路、1,440 段路线，主线程同步做一次 147 ms，游戏里在后台线程做）；网格约 330 MB、711 万顶点，和上一版相同；130 km/h 平顺度和上一版相同。
- autoshot `mode: hud`（提交 4c358c3，run 49506564296，分支 `hudshot-apple-hud`）：8 张都拍到（IMGUI 在 Xvfb 下不再卡第一帧，以前的“卡住”其实是没焦点暂停），25 分钟。文字基线、车速和 km/h 对齐、小地图车头朝上（桥、港岛路网、山顶道弯道都对）、离开路线时岛变橙色箭头指回路线、检查点消息、暂停面板都正常。暂停面板下面的 HUD 会透出来，已把面板改成 0.97 不透明、背景压暗 45 %（6081803）。
- autoshot `mode: sim`（提交 02a6022，run 49519605600，分支 `simshot-apple-hud`）：模拟的 iPhone 13（iOS 26.2）里原生 HUD 正常显示，日志 `NativeHud: iOS views, Liquid Glass`；液态玻璃面板、SF Pro / 苹方、SF Symbols、`UISwitch` 都对，布局和 IMGUI 版一致。发现两个问题：IL2CPP 在 iOS 上读不到 simctl 传的启动参数（已改用 `NSProcessInfo`，`LaunchArgs`）；模拟器 GPU 不支持浮点格式的 MSAA，4x MSAA 时每个渲染通道都报错（已改成按 GPU 支持的倍数，a96d34f，真机仍是 4x）。
- iOS Build（提交 e76df16，run 49509810546）：Xcode 26.3（iOS 26.2 SDK）编过 `NativeHud.mm`，第一次就过。
- iOS Build（提交 a96d34f，run 49527112741，现在 `ios-apple-hud` 里的包）：Xcode 26.3；IPA 305,637,951 字节，SHA-256 `86844c0d44e25691fceb78a09ef5ad1c1552570f7cdb738bd7d69c4cfcc8df31`，下载核对一致，压缩包完整；`UnityFramework` 里有 `PR_HudInit`、`PR_LaunchArgs`、`UIGlassEffect`，没有开发控制台；`resources.assets` 里有 HudFont、HudMap、UIFont；`Info.plist`：`DTSDKName iphoneos26.2`、`DTXcode 2630`、`MinimumOSVersion 15.0`。
- autoshot `mode: sim`（提交 bf45a9b，run 49532780443）：模拟器里关掉 MSAA 后没有任何报错（日志 `URP: no MSAA on Apple iOS simulator GPU (was 4x)`），8 张原生 HUD 截图都干净。过检查点那张，等截图的 12 秒里车开上了山坡（截图期间游戏没停）；已改成截图时游戏停住（AutoShot 握手时 `Time.timeScale = 0`），下次跑才生效。
- smoke（提交 0541839）：`SMOKE done ok=True errors=0`；路线 400 个点都在路上，最大台阶 0.95 m；130 km/h 平顺度和上一版相同；网格约 329 MB、710 万顶点。
- autoshot（提交 0541839）：沿路线 16 张图正常，深圳和香港的楼换上了多种外墙，桥墩是混凝土 PBR，桥上能看到栏杆，快速路旁能看到波形护栏。护栏撞断、隧道、车流车模那几张没拍到（软件渲染太慢，CI 到时间限制时还在拍路线）；已改成先拍这几张，时间限制放宽到 75 分钟，重新跑在 run 49490941505。
- IPA（提交 d9185e4）：下载后 SHA-256 一致，压缩包完整，里面有 `PeakRoad/Facade`、`PeakRoad/Rail`、`PeakRoad/Tunnel`、外墙数组、`Corridor/rails`、`PR_LowPowerMode`。

## 等验证

- `apple-hud` 的 CI：autoshot `mode: hud`（`hudshot-apple-hud`：文字基线、小地图方向是不是车头朝上、玻璃深浅）、autoshot `mode: sim`（`simshot-apple-hud`：原生视图的位置、Liquid Glass、SF 字体）、iOS Build（Xcode 26.3 能不能编过 `NativeHud.mm`）→ 下载 `ios-apple-hud` 的 IPA 核对。
- 真机：原生 HUD 的 Liquid Glass 会让系统每帧重新模糊下面的画面，要看帧率有没有掉（暂停面板里关掉“iOS 原生界面”对比）；HUD 的 CPU 开销（诊断行的 CPU 毫秒）；按钮大小和位置顺不顺手；HDR 下 HUD 的亮度。
- autoshot 的 93/94（护栏撞断）、95/96（大榄隧道、西隧）、90–92（车流车模）：在分支 `autoshot-rails-tunnels-facades` 上看，有问题就修。
- 合并后 `main` 的 smoke 和 iOS 构建（恢复的 `GlassFacade` 着色器和以前通过编译的版本一样）。
- 真机：港岛玩久了还能不能保持 60 fps；如果还掉，要用户截 HUD 两行（发热状态、CPU/GPU 毫秒、档位、是否“系统限帧”）。
- 真机：撞护栏的手感（减速多少、声音）；隧道的亮度；外墙在手机上的观感。

## 已知问题

- IMGUI 版 HUD（电脑、CI、或者关掉“iOS 原生界面”时）的玻璃没有背景模糊（只是深色半透明 + 高光）；原生版有。
- 模拟器截图到 run 49532780443 为止，`simctl` 截屏的几秒里游戏还在跑，所以车速比日志里的大一些（已改，见上）；`hud_00_loading` 截到时加载已经往后走了几步。模拟器版是 Unity 的开发版构建（出错时左下角有开发控制台），真机 IPA 不是。
- 真机 IPA（a96d34f）里还有一版按 `GetRenderTextureSupportedMSAASampleCount` 降 MSAA 的检查（bf45a9b 改成只看模拟器）。iPhone 13 支持 4x，诊断行应该还是 “4x”；如果显示 1x/2x，说明那个检查在真机上也降了，要重新出包。
- 原生 HUD 下，小地图下面没有玻璃阴影（原生视图都在 Unity 画面上面，盖住小地图就看不见了）。
- 单独的山顶道地图（不是深港全程里的那段）护栏还是旧的平板加立柱；它的小地图只有赛道本身（没有路网数据）。
- 编译检查有两条已知的假错误（`FrameTiming.cpuMainThreadFrameTime`、`cpuRenderThreadFrameTime`），`check.sh` 已经忽略。
- `road_surface.py` 烘焙时 Triangle 会打印几次 “Internal error in segmentintersection()”，但所有格子都建成了。
- HDR 屏幕输出在 CI 里测不了（CI 没有 HDR 屏幕）。
- 外墙是按深港常见样式做的，不是每栋楼的真实外观（没有逐栋的街景数据）。
- 上架或商用前要处理授权：U9X 车模是 CC BY-NC-SA（只能非商业），深圳卫星图来自 Esri（不能再分发），春笋模型要核对混元 3D 的许可（见 TOOLS.md 第 7 节）。

## 等用户决定

- **CI 由谁触发**：Kiro 沙箱一开始拦下了 `gh api ... /dispatches`（在共享仓库上触发工作流）；用户明确同意后可以触发。新会话里如果又被拦，先问用户。
- **HUD 用哪个版本**：真机上默认原生（Liquid Glass）。如果帧率不如 IMGUI 版，可以把默认改成 IMGUI（`NativeHud.Wanted` 的默认值）。
- 车辆物理：继续改进自己的操控（漂移、重心转移、胎噪），还是做一个 Randomation Vehicle Physics（MIT）的“物理模式”原型（要给路面做碰撞体、重写驾驶）。问过两次，还没回答。

## 下一步

1. 用户在 iPhone 13 上装 `ios-apple-hud`：看原生 HUD 的样子和手感，在暂停面板里切换“iOS 原生界面”比较两种 HUD 的帧率；按反馈调整，用户说“合并”再合并 PR #3。
2. 看 autoshot 新拍的护栏撞断、隧道、车模截图，修发现的问题。
3. 拿到真机的 HUD 数据后，调帧率保护的档位和预算。
4. 按用户对车辆物理的选择做操控。
5. 单独的山顶道地图也换成波形护栏。

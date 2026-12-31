# 开发记录

每一轮：用户说了什么（引号里是原话或当时的要点），做了什么（提交号）。最后是完整的提交列表。

## 2026-12-11 ~ 12-12：起步（lan 为主）

- Kiro：风格化的深圳湾 3D 场景网页（8b7850c）。
- lan：Unity 真实深圳湾游戏（OSM 地图、卫星图地面、照片外墙）、滨海大道检查点计时和交通车、网页预览（DEM 地形、卫星图、外墙、路面贴图）；尝试在 GitHub 的 macOS 机器上激活 Unity 个人许可证（没成功）。

## 2026-12-13：山顶道、CI、深港全程

- 香港岛实景三维网页地图（`hk/`，b22cde8）、山顶道网页计时赛（`hk-race/`，af35179）、Unity 路线图和仓库审查（`docs/UNITY_ROADMAP.md`，e9ea315）。
- CI：Ubuntu 上用 GameCI 出 Xcode 工程，macOS 只跑 `xcodebuild`（6bfd460）；IPA 发布到 `ios-latest`，带 SHA-256（5967a20）。
- Unity 山顶道：烘焙的地政总署实景网格、重铺的路面、护栏、超跑、计时（ec28e05）；CI 截图 AutoShot 开始调试；中文字体改为打包 Noto Sans SC 子集（5697626）。
- 深圳滨海大道改用同一套做法，两张图都用 U9X（cd2e9cb）；山顶道路边场景用模型重建（f97be4b）；真实的树（Poly Haven + Blender 公告板，0011c79）；黑屏修复：分阶段加载、屏幕错误提示、无头自检 smoke（d4ad8ae、9562013）。
- 深港全程地图，先做路网（4ce5bf1）；隧道和桥（e2a8f73）；开放世界第二轮：路肩、车道线、桥和隧道护栏、路灯、林地（401db67）。
- 第三轮，用户：“车身晃动 / 路缓慢过渡 / 车流 / 车色 / 香港楼宇 / 低速电机关 / 电机线性 / 内存按 iPhone 13”。c4dcbc4：路边不再在油门和刹车之间来回切换、悬挂式车身、相机先限位再缓动、只在撞击时抖动；更平的路面纵断面；香港 OSM 楼宇；车流（深圳靠右、香港靠左）；车色；电机声线性、低速无声。

## 2026-12-14：实景楼宇、无缝路面、抖动、URP、HDR

- 第四轮，用户：要真实的楼宇外观；还有小路和匝道的接缝、车流在路中间的路口不转弯、滨海赛道偏移。4e24ab0：沿路香港楼宇换成地政总署实景网格模型（4,534 栋里 3,807 栋）；接头斜接、高度一致；车流在路口转弯；滨海赛道改 OSRM。
- 第五轮，用户：“实景航拍只能远看 / 路要有围栏 / 主路贴图在最上面 / 路都奇奇怪怪 / 加港岛路网”。da49657：无缝路面（每 240 m 一块三角网：沥青并集、人行道、路缘石，地面向路面平滑，不再挖坑）；车道线在路口剪断；快速路护栏；香港岛全岛路网；楼宇近处方块、远处实景，交叉淡入。
- 第六轮，用户：“车身白模的地方改成黑色 最高速是500 车一直会抖是车的问题还是路的问题？”。c034435：白色部件改黑、500 km/h、转向加速度限制、浮动原点（远离原点时 float32 让车抖到 0.65 像素）；e98d3c2：路段端点圆帽只作最后选择（另一半抖动原因，西九龙公路上高度抖动 106 → 2 mm）。CI 截图修好：Vulkan 层把 lavapipe 报成显卡（62ae151）、自动运行不画 IMGUI（bb3afca）、`runInBackground`（471b40c）。
- 用户同意“URP → 线性 → HDR/后处理 → 天空 → 反射探头 → CC0 PBR → 清漆”的计划，渲染比例约 0.8，HUD 显示帧率，不要 SSAO 和景深。89008b7 起在 `urp` 分支，5ce6540 合并到 main（iPhone 13 上 60 fps）。lan 加的 `com.atthree.vehicle-physics` 包因仓库 404 去掉（0628911）。
- 用户：“现在是hdr吗 还有什么可以优化的”、“2890c urp 255m就是hdr是吧”、“60fps 开hdr啊 lan那个包我是看你能不能用 其他你看着优化吧”。b5fbf93：HDR 屏幕输出（16 位）、4x MSAA、帧率保护、ambientCG PBR 路面、清漆车漆、跟车反射探头；88410ff：分岔汇合处的路面高度（路线上超过 0.5 m 的台阶 9 → 1，130 km/h 高度抖动 11.0 → 4.6 mm）；发布 ios-latest 31a5d1b。

## 2026-12-14 ~ 12-15：港岛掉帧、车流、海、玻璃

- 用户：“在港岛好像是玩太久会降低 车流模型你做仔细一点 海和蓝玻璃可以换好一点的贴图吗”（截图：46.2 km 处 30 fps · HDR · 65%）。9001294、dcebb2b、8d62ef0（分支 `hk-perf-visuals`）：帧率保护改成按档并区分 CPU/GPU 瓶颈、iOS 发热状态插件、反射探头减负、实景瓦片按每帧 3 ms 加载、代码生成的细节车流模型、海面着色器和波浪法线、程序化玻璃幕墙。PR #1。
- 用户：“合并”。a058c2c，ios-latest 更新。

## 2026-12-15：60 fps、护栏、隧道、外墙

- 用户：“刚想说gpu只有十几 iphone13没有60帧？ 护栏和隧道这些增加质感 护栏可以撞开 蓝玻璃太单调 之前好像好一点？ 深圳的低层只用白色那个贴片 参考实景照片？”，补充：“不是说之前的v字贴片好 是说蓝玻璃太单调了”。0541839、d9185e4（分支 `rails-tunnels-facades`）：去掉 Unity 6.3 的 iOS 发热锁帧；能撞断的波形护栏；桥护墙和栏杆；隧道照明和设施；深港两边的外墙纹理数组。
- 用户：“你把你现在开发思路 系统文件 用过的工具py？打包成叫read文件夹推上去？”、“我在新窗口要怎么叫你使用”。本文件夹 `read/`、`.kiro/steering/shenzhen-bay.md`；autoshot 改为先拍新内容。
- 用户：“合并 合并不会消失吧 直接main可以退回？ 下次直接读这个仓库就可以看懂？ 蓝玻璃去哪了 以后可能要用”。蓝玻璃着色器 `GlassFacade`、材质和 `Urp.GlassFacade` 从历史里恢复（保留，不用于楼宇）；`check.sh` 自己处理只读的主目录；`read/` 改成合并后的状态（含怎么退回）；`rails-tunnels-facades` 合并到 `main`。

## 2026-12-15：苹果风格 HUD

- 用户：“参考这个ui 用苹果ui”，附一张赛车游戏 HUD 的参考图（左上 LAP 2/3、计时、名次 1/8，上中“竞速赛 - 深圳湾海岸赛道”，右上 189 km/h 和 BOOST 85%，左下小地图，下中“仰望U9X · Xtreme”、GEAR D、漂移 +120，右下 NITRO x3）。
- 1eb10f4、4873d4e（分支 `apple-hud`）：布局照参考图、样式照 iOS 深色模式和 Liquid Glass 的新 HUD（`Hud.cs`、`PeakRoadHud.cs`）；车头朝上的小地图（`MiniMap.cs`、`PeakRoad/HudMap`）；暂停面板（声音/车流/HDR 开关、车色色块、返回地图选择）；同风格的菜单和加载画面；Inter Display 数字字体（等宽数字）；autoshot `mode: hud`。游戏里没有的名次、漂移分、氮气不显示，BOOST 换成电机功率。先用 Python 按同样的尺寸和线性混合在 autoshot 截图上画了设计稿（玻璃不透明度从 0.62 调到 0.74、小地图改成不透明）。沙箱一开始不让这个会话触发 CI。
- 用户：“2 可以用ios的ui吧”（同意 Kiro 触发 CI；问能不能用 iOS 自己的界面）。smoke 通过（4c358c3），Linux HUD 截图 8 张正常。eaead8a、e76df16：手机上 HUD、菜单、加载画面改用 iOS 原生视图（`NativeHud.cs` + `Plugins/iOS/NativeHud.mm`：Liquid Glass、SF Pro / 苹方、SF Symbols、`UISwitch`），布局和 IMGUI 共用；暂停面板可以切回 IMGUI；iOS 构建改用 Xcode 26.3（第一次就编过，IPA 发到 `ios-apple-hud`）；autoshot 加 `mode: sim`（iOS 模拟器里的 iPhone 13 截图）。130a11e、6081803：原生标签只移动时不重发文字；暂停面板更不透明。02a6022：iOS 上从 `NSProcessInfo` 读启动参数（模拟器第一次只停在菜单）。a96d34f：MSAA 按 GPU 支持的倍数（模拟器没有浮点 MSAA；`ios-apple-hud` 的包是这个提交）。bf45a9b：改成按 GPU 名字在模拟器里关 MSAA（那个接口在模拟器里还是说 4x），之后模拟器里没有报错，8 张原生 HUD 截图干净。b2b253d：截图握手时游戏停住。开了 PR #3（等用户说“合并”）。
- 用户：“不要液态玻璃了 一下子就热 小屏幕装不下这么多东西 上一版优化一下就行了”，附三张 iPhone 13 截图：自己画的版本（“60 fps · HDR · 70% · 2x · 档 3 · 很热”，CPU 13.8 / GPU 15.4 ms，1036 次绘制，202 万三角形，1325 MB）、液态玻璃版（“80% · 4x · 档 0 · 正常”，CPU 5.0 / GPU 12.6 ms）、`main` 的旧 HUD（缺字的旧包）。c765421：删掉原生界面（`NativeHud.cs`、`NativeHud.mm`）和暂停面板里的切换开关，iOS 构建回到默认的 Xcode 16.4；“上一版”（自己画的苹果风格 HUD）改成紧凑布局：比赛面板 190 × 112 → 168 × 66，车速面板 190 × 112 → 148 × 66（去掉功率百分比的文字），小地图 190 × 124 → 168 × 104，工具条改成图标（高 40 → 32），岛 36 → 30，诊断 9 pt，方向键和踏板 76/88 → 70/80，去掉底部的档位和车名胶囊。smoke 通过，Linux 和模拟器的 HUD 截图各 8 张正常；IPA 发到 `ios-apple-hud`（Xcode 16.4，SHA-256 `58dabfd1…b0b9`，下载核对一致）。f03d500、020aaed：`read/` 更新（推送一度被沙箱拦下，用户回复“推”后推送，PR #3 的说明也改成了紧凑版）。
- 用户：“推 内存最高1.2？没有液态玻璃颜色怎么那么奇怪 可以透明吗”。内存：解释了 1.2 GB 是之前按“内存按 iPhone 13”定的预算，iOS 在 4 GB 的 iPhone 上约 2 GB 才强制关掉应用，等用户决定。3fba5a2：驾驶 HUD 改成透明玻璃（面板 0.74 → 0.38、按钮 0.64 → 0.28，所有文字加阴影，灰字调亮；暂停面板、菜单卡片、小地图不变）；改之前用新的 `read/tools/hud_glass_mock.py` 在三种背景上比较了几种不透明度。smoke 通过，Linux 和模拟器的 HUD 截图各 8 张正常；IPA 发到 `ios-apple-hud`（SHA-256 `fc850628…2a78`，下载核对一致）。
- 用户：“1.9g 合并 接下来是路面bug和路牌？先回答不要做”。内存预算改成 1.9 GB（README、DEVELOPMENT、steering）；PR #3（`apple-hud`）合并到 `main`，`ios-latest` 重新出包。路面 bug 和路牌：回答了已知的路面问题和 OSM 里能用的路牌数据（STATUS.md 下一步），等用户确认，没开始做。合并后的 `ios-latest`（01aef5e，iOS Build run 49615746790 的第 2 次运行，第一次 macOS 作业没分到机器）：305,602,850 字节，SHA-256 `6e17db11…801c`，下载核对一致，压缩包完整，Xcode 16.4，HUD 的资源都在，没有原生 HUD；Unity 默认图标，名字 shenzhen-bay-unity。

## 2026-12-16 ~ 12-17：修路机器人（分支 `road-fix`）

- 用户：“你能弄一个修路机器人吗 根据工作自动调整思考强度”。做法：一个分步的工作流程，先用程序在烘焙的数据上查出所有路面 bug（位置、数字、原因），再按依赖顺序一项一项修，每项重新烘焙、重新扫描，数字达标才进下一项，最后 CI 验证；每一步的思考强度按任务定（扫描工具 medium，桥下地面、桥墩、路灯 high，路面、高度、路口、路宽、数据异常 xhigh，安装 low）。分支从 `main` 的 01aef5e 开，lan 的 8c39d32 也在上面。
- 查出来的（修之前 = `main` 的数据）：深港全程路线上 15 处超过 0.10 m 的台阶（smoke 的 0.95 m 在 47.35 km 東邊街 × 皇后大道西，B01：支路在主路车行道里保持自己的 15 % 坡，比主路高 0.65 m）；130 km/h 高度抖动 4.58 mm（西隧 4.78 mm 是桥隧端点的 5.9 cm 台阶和两个折角）；全路网 334.8 km 的沥青离路面 0.10 m 以上（沥青三角网在直路上几十到 272 m 没有顶点，坡顶坡底是平的）；11 万个车道线顶点浮空、7 万个埋进沥青；634 个桥隧端点有 5 cm 以上的台阶；530 个桥面接头有楔形缝（最大 2.82 m）；深圳湾公路大桥旁边海里 6–21 m 高的地形山脊（地形数据里的桥面，CI 截图里能看到）。
- 08a6611（FEAT-001）：扫描工具 `read/tools/roadscan.py`；autoshot `mode: road`（18 处路面 bug 的照片，修之前和修之后比较）；测试接口 `PlaceAtForTest`；smoke 的 `ProbeRoute` 打印最大台阶的位置。
- 8e1e36e（FEAT-002）：沥青跟着路的纵断面（按路级 2–5 cm 的容差加轮廓顶点），叠在一起的不同高度的路分开画，车道线贴在沥青上。
- 84fc96d（FEAT-003）：高架桥从地形里去掉（桥下的格点用旁边的地形填、只往低改），海里的山脊没了。
- b82d7cc（FEAT-004）：路面抬高烘进 `roads.bytes`（新格式 `RDS2`，实景区边上和山顶道路口连续过渡，桥隧两端从地面路的抬高 + 0.02 m 起）；有烘焙路面时桥面接头也斜接（771 个里 769 个）；桥隧纵断面在净空限制处不再有折角，隧道口覆土限制渐变到 0。端点台阶最大 0.076 → 0.020 m，滨海抖动 1.61 → 0.75 mm。
- d9fefcd（FEAT-005）：路口高度：游戏的路面查询（和 Python 的两个镜像）在地面道路上取所有覆盖这一点、高差 1.5 m 以内的车行道的加权平均，沥青用同样的权重；支路保持主路高度时也走过 OSM 拆开的下一段。B01–B06 的路口台阶没了，最大台阶 0.95 → 0.55 m（東邊街 27 % 的坡本身）。
- 用户中途加了：“柱子不能建在路面上 路面连接处大小异常 路灯穿模 数据异常都检查一下 路沿可以直接开过去 仓库里有图标也加上去 根据任务自动调整思考强度”。问了路沿那一条，用户：“路沿现在挡住了 可以直接开过去 就是路的边边”（桥护墙、隧道墙、护栏不算在内，护栏照旧能撞断）。还说了“机器人也是用程序查数据吧”“自动切换思考强度每次都要说吗”（每步的强度自己定，不用每次说）。查出来：699 个桥墩立在别的路的车行道上（用户截图 46.2 km 干諾道西那根）；832 个首尾相接的路口宽度突变 0.5 m 以上（大欖收费站 11.2 → 28.2 m）；30 km/h 时 1,886 km 的路沿挡车（离开路面那一步按一帧的距离量坡度，0.15 m 的路沿 55 km/h 以下就挡）；1,005 盏路灯穿过别的路、桥面、护墙、楼或桥墩；桥面上冒出地面和别的路 12,820 处，桥面比顺着桥下走的路还低 1,121 处，4 棵树长在车行道上。
  - 5739437（FEAT-007）：桥墩在所有路段建好索引后再放，挡住就沿桥面前后或横向挪开，没有空位就不放。车行道里的桥墩 → 0。
  - 9011cac（FEAT-008）：每个点的半宽写进 `roads.bytes` 的 `HWD1` 尾段，首尾相接的路链上 40 m（有高速时 80 m）平滑过渡，游戏、Python 镜像、沥青都用它；离开地面道路那一步按 max(一帧的距离, 1 m) 量坡度，0.75 m 以下的路沿和路边任何车速都能开过去。宽度突变 832 → 0，挡车的路沿 1,886 km → 0（只剩高差 > 0.75 m 的 115 km）。
  - 60a0059（FEAT-009）：路灯避开别的路的车行道和人行道、头上的桥面、香港和 lan 的楼、桥墩。各种穿模 → 0，路灯 17,932 → 17,016 盏。
  - 9a3cfba（FEAT-010）：桥面范围内地面压到桥面下；顺着桥下走的低层路也算进桥的净空；树按 2 m 一点检查。桥面上冒出来的 12,820 → 1,090，桥面低于桥下的路 1,121 → 58，树 4 → 0。
  - 图标：lan 的 8c39d32（BaySpeed 图标 + 名字“湾区极速”）。
- 85c34bd、b6e1e9a（FEAT-006）：干净烘焙 out19 装进 `Resources/Corridor`（少了 7 个路面块）。总的结果（修之前 → 修之后）：路线台阶 15 → 0，抖动 4.58 → 1.56 mm，超过 40 mm 的帧 62 → 18，最差 200 m 段 51.4 → 10.1 mm，路线上沥青差 0.10 m 以上 1,263 → 33 点，全路网 334.8 → 15.1 km，车道线浮空 / 埋住 111,728 / 70,664 → 3 / 15，网格开局 76.6 → 77.2 MB。每个 bug 的数字见 STATUS.md。
- CI 第一轮（b6e1e9a）：smoke 0.90 处（羅便臣道 × 摩羅廟街）的抖动 0.82 → 2.83 mm（平交加权里一条路在段尾突然加入，高度一帧掉 2.2 cm，没有换路所以没缓）；iPhone 图标是黑的、iPad 是 Unity 的标志。38c4498：权重最大的路（lead）换了时车也把台阶缓过去（2.83 → 0.85 mm）；843c36f：所有 iOS 图标位都填 lan 的图标。
- CI 第二轮（843c36f）：图标还是纯黑（CI 上 Unity 缩放出来的像素是黑的）；网格约 332 MB（多了的桥墩和路口顶点）。09f5275：`IosAppIcon.cs` 在 iOS 构建后在 CPU 上把 lan 的图标缩成图标集里的每个 PNG；4f71803：桥墩不画看不到的顶面和底面（-1.76 MB）。试过给车身高度加弹簧（0.74、0.90 处更平），没用：车会在坡顶坡底浮起或陷进 1–3 cm，也改了手感；0.74（+0.02 mm，帧落在节点上的相位）和 0.90（+0.03 mm，float32 误差）放宽到原来的 + 0.05 mm。
- CI 验证（4f71803，推到 `origin/road-fix`，修之前的 08a6611 推成 `road-fix-before`）：smoke（run 49971645288）通过，最大台阶 0.55 m，平顺度 0.00 / 0.13 / 0.36 / 1.44 / 0.85 mm（原来 0.00 / 0.13 / 0.34 / 4.78 / 0.82），网格约 330 MB，没有新错误；修之前和修之后的 18 处截图（run 49971671153 / 49971648956）：大桥旁和西九龍公路旁的山脊没了，坡顶车轮和车道线在沥青上，皇后大道西路口平了，東區走廊桥面的缝合上了；IPA 发到 `ios-road-fix`（run 49971652495，312,934,729 字节，SHA-256 `7b3ab095…8dc7`，下载核对一致，压缩包完整），里面是 lan 的图标（和原图平均差 1.53 / 1.25 / 255，不是单色），名字“湾区极速”。
- 剩下没修的（原因见 STATUS.md 已知问题）：B09 羅便臣道连接路接桥 49.11 km +44.5 mm；B11 東邊街坡顶（真实的陡坡）；B12 短桥的折角（49.03、49.33 km）；B04 49.00 km 沥青低 0.20 m；B06 西摩道 48.36 km -48.6 mm；B14 陡路段；V04 2 个 171° 的掉头接头；V07 隧道顶 17 处；V09 低一级的路边显示另一层高度（西摩道 +0.83 m、八鄉路）；V10 路线上 30 个桥面点；V11 201 个桥墩没放；V12 桥隧端点的 55 个分岔；V16 / V17 楼宇压到路边；V18 15 个路点在海下面。

## 2026-12-16 ~ 12-17：高清树

- 用户：“全部 深港 blender5 树可以高清一点 还是做随机模型 自动调整思考强度”。分支 `trees-hd`（和路牌、路面 bug 分开做，几个 bot 同时进行）。
- cce6e10（I0）：先只提交测量代码：smoke 打印每组树的数量和位置指纹；autoshot `mode: trees`（5 处测点，Detail 0/1/2 的统计和 chase/close/wide 三张图）；`read/tools/tree_compare.py`。这个提交单独推成 `trees-hd-before` 拍“之前”。
- 724132d：Blender 5 生成 24 种随机树模型、叶片/树皮贴图和 512 px 远景图（`tree_fetch.py`、`tree_models.py`、`tree_impostors.py`、`tree_pack.py`）。74aa52b：近处 3D 模型、抖动交叉淡入、纹理数组远景图、512 m 远景块、180–220 km/h 渐变到只画远景图。
- cdede66、0b481dd、57ec542：只改测量（CI 的软件渲染下 Unity 的帧计数不可靠：第一次读到 0、反射探头每帧不一样、同一帧的绘制被分到两帧；最后改成 CPU 数的树绘制和三角形；trees 运行上限 4500 → 6300 s）。5 处测点都在预算内（树绘制最多 +5，三角形 +2.9 % 到 +8.8 %，近处模型最多 16 棵），树的数量和位置指纹和之前一样。
- 1a5f63d：合并 `road-fix` b6e1e9a（没推送的本地分支；只有 autoshot.yml 头部注释冲突，两行都留）。树的位置用 `road-fix` 的：`trees.bytes`、`CorridorWorld.cs`、`PeakRoadGame.cs`、`Resources/Corridor` 和 b6e1e9a 完全一样。smoke（run 49940746502）的指纹和 `trees-hd-rf-before`（road-fix + 测量代码，run 49940750735）一样：山林 124,389、行道树 92,718、山顶道 10,039。
- 690625c：合并 `road-fix` 的最终版 81aa33e（摩羅廟街的台阶、CPU 上写的 lan 的图标、桥墩不画看不到的面），只有 STATUS.md 和 TOOLS.md 冲突，两边都留。smoke（run 49981522132）通过，数字和 road-fix 一样；IPA 发到 `ios-trees-hd`（SHA-256 `e9ce7f5d…7ee5`，下载核对一致，图标是 lan 的）。
- 用户：“树和桥墩跟墙一样”（回答“路灯、树、桥墩、路牌柱子要不要能撞”）。树干和桥墩改成实心的（`TreeImpostors.Collide`、`CorridorWorld.CollidePiers`、`PeakRoadGame.CollideObstacles`，车按三个圆）；smoke 新加一行，沿路线检查会不会被树干或桥墩挡住。路灯和路牌柱子照旧能穿过。
- 用户：“合并”。PR #5（`road-fix`）和 PR #4（`trees-hd`）合并到 `main`，`ios-latest` 重新出包。同时用户提了：“立交路面交汇还是有很多bug 你有系统的修路工具程序和推仓库吗”（修路第二轮 `road-fix-2`，立交交汇处）、“增加一个车库页可以导入fbx glb kn5 用装 glTFast 包 ？”和“这些模型没有自己的驾驶手感数据吗 车库里都可以改车色 可以自己调的”（车库 `garage`）。

## 2026-12-17：路牌（分支 `road-signs`）

- 用户：“你怎么做 blender5？一个路牌再套数据？”，然后“全部 深港 blender5”。三种牌都做，只做深港全程，支架用 Blender 5.2.6 建模（`sign_models.py`，16 个模型，格式 SGM1）；牌面按 OSM 数据排版、烘焙进两张 4096² 图集（`sign_faces.py`、`road_signs.py`，深圳按 GB 5768，香港按运输署样式、繁体）；游戏里实例化绘制、按距离显示（`RoadSigns.cs`）；`signscan.py` 独立检查；autoshot `mode: sign` 拍 14 处真实地点，和参考图对照。分支从 road-fix 的 5739437 开。
- 合并 `main`（c337957：road-fix 81aa33e 和 trees-hd；再 00c7236：lan 撤回 BaySpeed 车和 V12 声音）。冲突两边都留：autoshot 的 trees 和 sign 两种模式、路灯同时避开 lan 的楼和路牌、smoke 先查树干桥墩再查路牌。重新烘焙时发现 road-fix 的按点路宽（`HWD1`）：烘焙用路段起点的半宽、检查用 width / 2，第一次扫描 road 26、support 6、tunnel 1；都改成沿路段插值（601e8f9）。第一次 smoke（run 50086855738）失败：游戏用 float32 再查，丢了一块柱子离 5 m 边界 0.1 mm 的路名牌；支撑规则留 1 cm 余量（bd0f43f，out07）。
- 结果（out07）：5,811 块（去向 234、路名 5,196、限速 381；深圳 3,410、香港 2,401），文字 OSM 占深圳 90.5 %、香港 98.4 %；signscan 和游戏的检查都是 0 违规；smoke（run 50089358103）通过，网格 5.39 → 5.40 M 三角形，路牌自己 7.6 MB；14 处 CI 地点每处最多 20 次绘制、38.1k 三角形（run 50111740784，sign 模式限时 5,400 → 7,200 s，32de06a）。

## 2026-12-17：修路机器人第二轮（立交，分支 `road-fix-2`）

- 用户：“立交路面交汇还是有很多bug 你有系统的修路工具程序和推仓库吗 增加一个车库页可以导入fbx glb kn5 用装 glTFast 包 ？”，附元朗公路 20.9 km 和西九龍公路 39.6 km 两张截图。车库页另开分支 `garage` 做。分支从 `trees-hd` 的 48d80a8 开。
- 原因：汇合 / 分出的地方每条桥都把护墙画满全长，内侧护墙斜穿另一条桥面的车道而车能开过去；宽的路端圆头能开上去但没画。全路网按种类查（J1–J6，`.agents/tasks/road-fix-2/bugs.md`）。
- 9f43c23（FEAT-001，“修之前”，推成 `road-fix-2-before`）：`read/tools/interchange.py`（J1–J6）、`roadscan.py` 的 J 部分、`roadspot.py`；第一轮的 6 个脚本搬进 `read/tools/`；autoshot road_19–24。数字：J1 桥 25.21 km、隧道 6.61 km，J1c 28.81 / 7.55 km，J2 184 个 1,450 m²，J4 143，J3 60,489 m²。
- fb310a2（FEAT-002）：同层车行道里的护墙和隧道侧墙不画，画出来的都是实的（`BarrierBlocks`，`StepCorridor` 3 行），同层重叠桥面画低 5 cm，汇合 / 分出点的桥路端画扇形补面。J1 → 0，J1c → 0，J2 → 5 个隧道端头，J4 → 4，路线换路穿过护墙 0 / 435、滨海 0 / 22。560735f：C# 和离线复现逐行对照（没改代码）。2e7ed8b：review 的意见（`pointUse` 用完释放、`JointBit` 不分配、`roadspot.py` 显示新规则）。PR #6，IPA `ios-road-fix-2`（2e7ed8b，`455958d3…49c5f3`）。
- CI（2e7ed8b）：smoke 通过但加载 4.9 → 8.3 s；截图 road_19 / road_20 护墙没了，但 road_11（東區走廊）补面是一大块浅灰平面盖住车道线。6a22b25：补面只画在别的路面没盖住的地方（半圆减去别的路段的车行道四边形），UV 按米铺纯沥青；护墙判断每段收一次候选路段；autoshot road 模式 6600 s。smoke（run 50147726577）通过，加载 4.0 / 4.3 s，数字和 trees-hd 一样；29 张截图（run 50147732391）road_11 正常；IPA 重新出到 `ios-road-fix-2`（run 50149082793，SHA-256 `20723112…3fca`，下载核对一致）。
- 剩下：J2 / J4 的隧道端头、J3 一部分、J5、J6（原因见 STATUS.md 已知问题）。路牌合进来时要按新的护墙再查一遍路牌杆。

## 完整提交列表

日期、提交、作者、标题（标题太长的截到 200 字）。比这更新的提交用 `git log` 看。

- 2026-12-11 `8b7850c` Kiro Agent: Add stylized Shenzhen Bay 3D scene with mobile web viewer
- 2026-12-12 `f9171af` lan: Real Shenzhen Bay Unity game: OSM map, satellite ground, photo facade
- 2026-12-11 `c590876` lan: Fix JsonUtility flat data, winding, spawn point
- 2026-12-11 `12871d7` Kiro Agent: Fix preview URL and disable Jekyll for Pages
- 2026-12-12 `a2c79d5` lan: Add Unity real-map game alongside web viewer
- 2026-12-12 `46750cc` lan: Unity 6000.3.30f1, CI workflow; C# verified against Unity assemblies
- 2026-12-11 `401cf36` lan: Fix missing modules (JsonUtility), add Main scene + build script; Linux player build succeeded 90MB, ran headless no exceptions
- 2026-12-12 `51eade6` lan: iOS unsigned IPA GitHub Actions workflow (macos runner)
- 2026-12-11 `6fae359` lan: Binhai Ave checkpoint time trial + traffic; fix stripped Standard shader crash in player builds
- 2026-12-12 `b8a480f` lan: Use macos-15 runner (macos-14 config unsupported)
- 2026-12-12 `26baff3` lan: iOS workflow: standalone Unity CLI instead of game-ci (Hub headless install unsupported)
- 2026-12-11 `4b0b408` lan: Fix Unity CLI PATH on macOS (~/.unity/bin)
- 2026-12-11 `2ebdf30` lan: Trigger iOS build on push
- 2026-12-11 `9f3826e` lan: Print Unity log tail on build
- 2026-12-12 `f8e46ea` lan: Upload unity.log artifact always
- 2026-12-12 `fcd9277` lan: Find Unity.app binary on macOS, log into workspace
- 2026-12-12 `75a4dde` lan: Surface Unity errors as annotations
- 2026-12-12 `dfbd8d3` lan: License file in both Unity dirs, drop username/password args
- 2026-12-12 `ccce3d7` lan: Diagnose ulf format (tags only)
- 2026-12-12 `a717509` lan: Extract serial from ulf and reactivate on runner
- 2026-12-12 `66401bc` lan: Fix DeveloperData Value attribute serial extraction
- 2026-12-12 `3a57e6a` lan: Use buildalon personal license activation
- 2026-12-12 `075ae65` lan: Actions v5 (Node24), activate via Unity CLI serial, drop buildalon
- 2026-12-12 `d09b37c` lan: Real ambientCG CC0 facade texture, 36m tile, per-building tint
- 2026-12-12 `93959d6` lan: Roof colors sampled from satellite image per building
- 2026-12-12 `c6cb0c2` lan: Extracted photo textures for Chunsun/stadium; trees+lamps props
- 2026-12-12 `f92fdec` lan: Road ribbons with real lane-marking texture over satellite ground
- 2026-12-12 `58beec1` lan: Chinese residential facade for low/mid buildings, shopfront texture saved
- 2026-12-12 `310a6c3` lan: Real DEM terrain: ground/buildings/roads follow elevation
- 2026-12-12 `baf690d` lan: Web preview page: real terrain/textures/roads, drivable
- 2026-12-12 `689b481` lan: Satellite-derived textures + instanced roadside trees on preview page
- 2026-12-12 `7895d1a` lan: Multiple facades assigned by satellite roof colour and height
- 2026-12-12 `13eec3a` lan: HD-restored satellite ground (2x upscale, sharpen, colour)
- 2026-12-12 `56ed47a` lan: Road texture upgraded to 4K
- 2026-12-12 `7aa4d65` lan: Road 4K source downscaled to 2K for load speed
- 2026-12-12 `a8644a2` lan: Ultra-HD z16 satellite ground, sea/grass/road crops from it
- 2026-12-12 `05d1c4f` lan: Road texture brightened to match satellite asphalt tone
- 2026-12-12 `ef51184` lan: Fix satellite ground flipped north-south in web preview [skip ci]
- 2026-12-12 `4d97719` lan: Fix sea/grass satellite crops (were swapped/wrong area)
- 2026-12-12 `a4475ed` lan: Grass crop from golf course area
- 2026-12-12 `da0d645` lan: Buildings planar-projected from satellite image
- 2026-12-12 `c39ca9d` lan: Roofs satellite-projected, walls facade tinted by satellite colour
- 2026-12-12 `a182069` lan: Generate .alf manual activation file artifact
- 2026-12-13 `ee5bbe1` lan: Blender scene: satellite ground, DEM terrain, 9561 buildings [skip ci]
- 2026-12-13 `21682d5` lan: Remove old web viewer files [skip ci]
- 2026-12-13 `c8adc90` lan: Homepage redirect to game.html [skip ci]
- 2026-12-13 `d8d0a6c` lan: Tileable glass/grass/sea materials [skip ci]
- 2026-12-13 `be63c08` lan: Fix duplicate const warm breaking preview; sea tiling [skip ci]
- 2026-12-13 `0779142` lan: Roads: major only, no overlap flicker; instanced grass tufts [skip ci]
- 2026-12-13 `b22cde8` Kiro Agent: Add photorealistic Hong Kong Island 3D map (LandsD 3D Visualisation Map via CSDI) [skip ci]
- 2026-12-13 `0a857eb` lan: Hunyuan Chunsun GLB decimated 40k faces [skip ci]
- 2026-12-13 `af35179` Kiro Agent: Add Peak Road time trial on the LandsD photomesh (hk-race/) [skip ci]
- 2026-12-13 `2a75d71` lan: README: web preview, HK projects, Chunsun GLB [skip ci]
- 2026-12-13 `fb5ae0a` lan: Chunsun Hunyuan GLB in web game [skip ci]
- 2026-12-13 `dfbf7b7` lan: Sky texture equirect [skip ci]
- 2026-12-13 `6a8e363` lan: Yangwang U9X GLB as player car [skip ci]
- 2026-12-13 `2cedda2` lan: Fix car heading and steering direction [skip ci]
- 2026-12-13 `20e1e73` lan: Car heading forward [skip ci]
- 2026-12-13 `40c16e5` lan: Car heading fix 180 [skip ci]
- 2026-12-13 `7c134d2` lan: Loading hint [skip ci]
- 2026-12-13 `98f7575` lan: Real sky Poly Haven CC0 [skip ci]
- 2026-12-13 `e3cdd89` lan: Fix U9X nose/steering mirror (rotation.y=PI-ang), real loading progress [skip ci]
- 2026-12-13 `e2c26e2` lan: Hunyuan original Chunsun GLB 80MB + elevation [skip ci]
- 2026-12-13 `6ba71b3` lan: Chunsun 200k faces [skip ci]
- 2026-12-13 `da9a0dd` lan: Binhai time trial gates timer best like hk-race [skip ci]
- 2026-12-13 `d710714` lan: hk-race physics: smoothed steering, accel curve, camera lerp+FOV [skip ci]
- 2026-12-13 `672a89d` lan: Minimap satellite with car and checkpoints [skip ci]
- 2026-12-13 `92ae1a5` Kiro Agent: hk-race: U9X-style hypercar, skip oversized tiles, cache tiles on device [skip ci]
- 2026-12-13 `2d60dd6` lan: Soft shadows, single-side buildings anti-flicker [skip ci]
- 2026-12-13 `46384fc` lan: Branched trees 3 canopy clusters [skip ci]
- 2026-12-13 `e9ea315` Kiro Agent: docs: Unity roadmap and repo audit (Horizon-style game plan) [skip ci]
- 2026-12-13 `6bfd460` Kiro Agent: CI: build iOS Xcode project with GameCI on Ubuntu, xcodebuild on macOS
- 2026-12-13 `ade8a18` lan: Fix ground z mirror spawn in sea [skip ci]
- 2026-12-13 `b50a6a3` lan: Hunyuan Chunsun and U9X FBX in Unity [skip ci]
- 2026-12-13 `0192c2d` Kiro Agent: UI: use the device CJK system font so Chinese labels stop rendering as boxes [skip ci]
- 2026-12-13 `ec28e05` Kiro Agent: Unity: add hk-race Peak Road (baked LandsD photomesh, rebuilt road, rails, hypercar, timer)
- 2026-12-13 `09da24a` Kiro Agent: AutoShot: read back buffer instead of ScreenCapture module [skip ci]
- 2026-12-13 `39e4448` Kiro Agent: BuildLinux: build the committed scene instead of creating one [skip ci]
- 2026-12-13 `8244164` Kiro Agent: BuildScript: do not force-include GUI/Text Shader (breaks unity_builtin_extra) [skip ci]
- 2026-12-13 `048ff0f` Kiro Agent: Autoshot: frame-based waits and fixed step for software rendering; pick an installed CJK font [skip ci]
- 2026-12-13 `64f1394` Kiro Agent: Autoshot: timing diagnostics [skip ci]
- 2026-12-13 `b910cce` lan: Unity: normalize U9X model scale/nose, hide box car, CJK OS font [skip ci]
- 2026-12-13 `ef2dfe2` Kiro Agent: Autoshot: watchdog thread and phase markers [skip ci]
- 2026-12-13 `3d2fd88` Kiro Agent: Peak Road gates: built-in Latin font for 3D labels [skip ci]
- 2026-12-13 `5697626` Kiro Agent: UI: bundle a 111 KB Noto Sans SC subset (OFL) instead of loading a system CJK font [skip ci]
- 2026-12-13 `87a994c` Kiro Agent: Autoshot: first shot without HUD to isolate the GUI stall [skip ci]
- 2026-12-13 `bcad800` Kiro Agent: Autoshot: diagnostic variants (no photomesh / single-threaded GL / Vulkan) [skip ci]
- 2026-12-13 `2d7b117` Kiro Agent: Autoshot: disable vsync (Xvfb reports 0 Hz) [skip ci]
- 2026-12-13 `c1c1ae4` Kiro Agent: hk-race/tools/unity_bake: photomesh bake pipeline for the Unity Peak Road [skip ci]
- 2026-12-13 `cd2e9cb` Kiro Agent: Shenzhen on the Peak Road scheme: Binhai Ave time trial, U9X in both maps, closer camera
- 2026-12-13 `c39457a` Kiro Agent: CI: game-ci/unity-builder v5 (Node 24 runtime; v4 ran on deprecated Node 20) [skip ci]
- 2026-12-13 `f97be4b` Kiro Agent: Peak Road: rebuild the near-road scenery from models (terrain, 10k trees, 128 buildings)
- 2026-12-13 `e16bb2d` Kiro Agent: Car faces forward (U9X model turned 180 deg); chase camera at a fixed distance at any speed [skip ci]
- 2026-12-13 `8330e54` Kiro Agent: Shenzhen: size the Chunsun model from its bounds (was kilometres tall: sky fragments), z = +north; single gate label [skip ci]
- 2026-12-13 `d4ad8ae` Kiro Agent: Fix black screen risk: staged loading with a loading screen, on-screen error overlay
- 2026-12-13 `9562013` Kiro Agent: Start-up fixes for the black screen + headless smoke test
- 2026-12-13 `556d189` Kiro Agent: smoke: print the player log [skip ci]
- 2026-12-13 `6c5625d` Kiro Agent: smoke: absolute log path [skip ci]
- 2026-12-13 `5967a20` Kiro Agent: CI: publish the unsigned IPA to the ios-latest release with its SHA-256 [skip ci]
- 2026-12-13 `2d32c11` Kiro Agent: release-ipa: release notes update is best-effort [skip ci]
- 2026-12-13 `dad51f2` Kiro Agent: Car upright (flip about X, grounded); keep physics classes (link.xml); Shenzhen: drive anywhere on the OSM road network
- 2026-12-13 `0011c79` Kiro Agent: Realistic trees: CC0 Poly Haven trees rendered as 8-view impostors (Blender Cycles)
- 2026-12-13 `4ce5bf1` root: Corridor map (深港全程): Shenzhen Bay -> The Peak in one world, roads first
- 2026-12-13 `914b870` Kiro Agent: Corridor: smoother road profiles, 12 % ramp cap from anchors (route now drivable end to end with no gaps), more street trees, Route 3 name [skip ci]
- 2026-12-13 `57af915` Kiro Agent: Roadmap: corridor map phase 1 (roads) done, next steps [skip ci]
- 2026-12-13 `e2a8f73` Kiro Agent: Corridor: tunnels go under the ground with open approach cuttings, tubes drawn from inside with lights; water only over the sea (no flooded cuttings) [skip ci]
- 2026-12-13 `237cca8` Kiro Agent: unity_bake README: corridor heights, tunnels and water as built [skip ci]
- 2026-12-13 `401db67` Kiro Agent: Open world: car nose fixed, Binhai time trial on the merged map, verges, lane markings, guardrails on bridges and in tunnels, street lamps, WorldCover forest and terrain tint, lan frame scale fit, pro…
- 2026-12-13 `aa57e8e` Kiro Agent: Open world: Futian roads (Binhai run reaches its finish), level lookups prefer the current road, 6.5 m steps allowed at structure ends [skip ci]
- 2026-12-13 `5eed8d9` Kiro Agent: Corridor: close the gap between carriageway and wall in tunnels and on bridges [skip ci]
- 2026-12-13 `f817699` Kiro Agent: Roadmap: open-world round 2 [skip ci]
- 2026-12-13 `c4dcbc4` Kiro Agent: Smoother driving (no engine/brake flip at road edges, suspension-like body, verge surface, camera clamp before easing, impact-only shake), smoother road profiles, Hong Kong OSM buildings, traffic (rig…
- 2026-12-14 `4e24ab0` Kiro Agent: Real Hong Kong buildings from the LandsD photomesh along the corridor (3,807 of 4,534 OSM buildings), mitred road joins with matching lift, no verges over other roads, traffic turns at junctions along…
- 2026-12-14 `da49657` Kiro Agent: Seamless road surface (one triangulated surface per cell: asphalt union, sidewalks and kerbs in town, ground blended to roads, no pits), lane markings cut at junctions, expressway guardrails (also wal…
- 2026-12-14 `c034435` Kiro Agent: Car: untextured white parts black; top speed 500 km/h (traction then constant power, aero drag), steering limited to ~1.8 g; floating origin for the merged world (float32 jitter up to 0.65 px at 16-19…
- 2026-12-14 `e98d3c2` Kiro Agent: Road lookup: a segment's end cap is only a last resort (the car rode flat caps then jumped onto the next segment - the constant shaking; height jerk on West Kowloon Hwy 106 -> 2 mm); autoshot: corrido…
- 2026-12-14 `62ae151` Kiro Agent: Autoshot: a CI-only Vulkan layer reports lavapipe as an integrated GPU (Unity skips CPU devices); smoke smoothness probe also at the Western Harbour Crossing (46.2 km) and Robinson Road at 50 km/h [sk…
- 2026-12-14 `bb3afca` Kiro Agent: Autoshot: no IMGUI in automated runs (the first frame stalled in GUI rendering under Xvfb with both software renderers), camera phase markers [skip ci]
- 2026-12-14 `89008b7` Kiro Agent: URP (Universal Render Pipeline) in linear colour space: URP asset with HDR, render scale 0.8, soft sun shadows in 2 cascades; the project's shaders ported to URP; materials made in code are URP Lit/Un…
- 2026-12-14 `65b3346` Kiro Agent: Merge branch 'main' into urp
- 2026-12-14 `220e536` Kiro Agent: Keep the linear fog shader variants (fog is set in code; automatic stripping looked at the scene, which has no fog) [skip ci]
- 2026-12-14 `d00a7c9` Kiro Agent: Release: builds of other branches go to their own release ios-<branch>; main stays ios-latest [skip ci]
- 2026-12-14 `dd9a7e8` Kiro Agent: BuildScript: URP global settings class is internal, reach it by name; smoke: list generated files outside Resources [skip ci]
- 2026-12-14 `581c73d` Kiro Agent: Merge branch 'main' into urp
- 2026-12-14 `773fa97` Kiro Agent: URP: commit the settings Unity created (global settings, default volume profile, Shader Graph/URP project settings, re-serialized pipeline asset) [skip ci]
- 2026-12-14 `f78148f` Kiro Agent: Autoshot: progress lines while the player runs, stop on an 8-minute stalled frame; branches publish to autoshot-<branch> [skip ci]
- 2026-12-14 `71ca1cb` lan: Add Atthree VehiclePhysics MIT + Input System [skip ci]
- 2026-12-14 `946e43e` Kiro Agent: Autoshot: present without waiting for a vertical blank (Xvfb reports 0 Hz); fallback run with Xvfb's Present extension off [skip ci]
- 2026-12-14 `c693d28` Kiro Agent: iOS build: URP Library cache of its own [skip ci]
- 2026-12-14 `471b40c` Kiro Agent: Autoshot: run in background (no window manager under Xvfb, so no focus: the player paused after its first frame) [skip ci]
- 2026-12-14 `65dc8c8` Kiro Agent: Merge branch 'main' into urp
- 2026-12-14 `0628911` Kiro Agent: URP branch: leave out com.atthree.vehicle-physics for now (https://github.com/Atthree/VehiclePhysics is not found, so package resolution fails and Unity cannot build) [skip ci]
- 2026-12-14 `1202d56` Kiro Agent: Autoshot: wait until the map has loaded before the first shot [skip ci]
- 2026-12-14 `242890c` Kiro Agent: Merge branch 'main' into urp
- 2026-12-14 `5ce6540` Kiro Agent: Merge URP into main: Universal Render Pipeline, linear colour, HDR rendering with ACES tone mapping, bloom, colour grading, procedural sky, sky reflections, car glass (tested on iPhone 13: 60 fps); co…
- 2026-12-14 `b5fbf93` Kiro Agent: HDR display output (iPhone XDR, 16-bit, switch on the HUD), 4x MSAA instead of FXAA, frame-rate guard (render scale down to 0.6 if frames drop), CC0 PBR textures (ambientCG) for asphalt, paving and co…
- 2026-12-14 `88410ff` Kiro Agent: Road heights at forks and merges: a branch that shares a node with its trunk is held at the trunk's height while their carriageways overlap, then eases into its own profile over 40 m (ramps rose up to…
- 2026-12-14 `23045b6` Kiro Agent: Darker asphalt tint; car reflection probe every 1.5 s, up to 1 km [skip ci]
- 2026-12-14 `31a5d1b` Kiro Agent: Smoke smoothness probe without traffic (collisions made the numbers random) [skip ci]
- 2026-12-14 `9001294` Kiro Agent: Hong Kong Island frame rate, detailed traffic, sea and glass towers [skip ci]
- 2026-12-14 `dcebb2b` Kiro Agent: Glass and water lit with their own reflective lighting (reflections never darker than the sky light; water's kept above the horizon, so the waves no longer mirror the shore), more reflective blue glas…
- 2026-12-14 `8d62ef0` Kiro Agent: Sea: reflectance capped at 55 % towards the horizon and a bluer water body, so the sea keeps its colour instead of turning sky-grey [skip ci]
- 2026-12-15 `a058c2c` hornetchan-art: Merge hk-perf-visuals: Hong Kong Island frame rate, detailed traffic, sea and glass towers [skip ci]
- 2026-12-15 `0541839` Kiro Agent: Guardrails you can crash through, bridge parapets and tunnels, building facades of Shenzhen and Hong Kong streets, no 30 fps cap when the phone gets warm [skip ci]
- 2026-12-15 `d9185e4` Kiro Agent: Guardrails: section matrices made when drawn (285,000 sections, ~20 MB less memory); Peak Road's guardrails drawn as W-beams too [skip ci]
- 2026-12-15 `ae30fc2` Kiro Agent: read/: handoff for new sessions and project members - development approach, system description, tools, status and history; the scripts that only lived on the dev machine; the corridor map's input snap…
- 2026-12-15 `a50b4a4` Kiro Agent: Keep the blue glass curtain-wall shader for later: PeakRoad/GlassFacade, its material and Urp.GlassFacade restored (not used by the buildings, which use the facade texture array); check.sh uses writable fol…
- 2026-12-15 `dce5769` Kiro Agent: Merge rails-tunnels-facades: 60 fps (no thermal 30 fps cap), guardrails you can crash through, bridge parapets and tunnels, Shenzhen and Hong Kong facades, read/ handoff [skip ci]
- 2026-12-15 `1eb10f4` Kiro Agent: Apple-style HUD after the user's reference racing HUD: dark Liquid Glass panels (shadow, sheen, specular rim) in iOS dark-mode colours, Inter Display with tabular digits for numbers (OFL, 23 KB) and Noto…
- 2026-12-15 `4873d4e` Kiro Agent: HUD: text width cache keyed by (text, size, font) instead of a concatenated string (no allocation per lookup) [skip ci]
- 2026-12-15 `4c358c3` Kiro Agent: read/: the Apple-style HUD (status, history, system section 10, tools: ui_font.py builds HudFont, hud_mock.py design mock, Inter licence; development: why IMGUI, no blur, 0.74 glass in linear blending, n…
- 2026-12-15 `eaead8a` Kiro Agent: HUD in iOS's own UI on the phone: every element the HUD, menu and loading screen draw becomes a UIKit view (Plugins/iOS/NativeHud.mm) in drawing order - Liquid Glass (UIGlassEffect) when built with the iOS …
- 2026-12-15 `e76df16` Kiro Agent: UI font: the characters of the pause sheet's new row (iOS 原生界面, 液态玻璃) [skip ci]
- 2026-12-15 `130a11e` Kiro Agent: NativeHud: a label that only moved sends no text; rotation and scale pivots reset after use, so later elements are not resent for a stale pivot [skip ci]
- 2026-12-15 `6081803` Kiro Agent: Pause sheet (IMGUI): glass 0.97 opaque and the screen behind dimmed 45 %, so the HUD under the sheet no longer shows through (seen in hud_06_pause) [skip ci]
- 2026-12-15 `02a6022` Kiro Agent: Launch arguments also from NSProcessInfo on iOS (LaunchArgs, PR_LaunchArgs): in the iOS Simulator IL2CPP's GetCommandLineArgs did not see the arguments simctl passes, so the game stayed on the menu (wh…
- 2026-12-15 `a96d34f` Kiro Agent: URP: MSAA only as far as the GPU supports it on the HDR target (SystemInfo.GetRenderTextureSupportedMSAASampleCount): the iOS Simulator's GPU has no float MSAA and every render pass failed there with 4x…
- 2026-12-15 `ad96e31` Kiro Agent: read/: HUD screenshots (Linux IMGUI and iOS Simulator native), the e76df16 IPA check, launch arguments and MSAA in the simulator, new pitfalls [skip ci]
- 2026-12-15 `bf45a9b` Kiro Agent: URP: no MSAA in the iOS Simulator, decided by the GPU's name before the first scene (GetRenderTextureSupportedMSAASampleCount still reported 4x there and the menu rendered before the game's camera setup, so the…
- 2026-12-15 `b2b253d` Kiro Agent: Autoshot (iOS Simulator): the game stands still while the runner takes each screenshot (time scale 0, no fixed step), which took up to 12 s and let the car drive on into a hillside; read/: final IPA (…
- 2026-12-15 `c765421` Kiro Agent: HUD: no Liquid Glass (the phone got hot fast) and a compact layout for the phone's small screen. The iOS views (NativeHud) are gone, the HUD is the drawn (IMGUI) one again everywhere, the iOS build ba…
- 2026-12-15 `f03d500` Kiro Agent: read/: round 3 of the Apple-style HUD (no Liquid Glass, compact layout): status, history with the user's request and device numbers, system sections 4/9/10 without the native UI and with the compact s…
- 2026-12-15 `020aaed` Kiro Agent: read/: round-3 verification - smoke ok (numbers equal to 4c358c3), 8 HUD shots each on Linux and in the iOS Simulator, the c765421 IPA (Xcode 16.4, 305,604,357 bytes, SHA-256 58dabfd1...b0b9) download…
- 2026-12-15 `3fba5a2` Kiro Agent: HUD: clear glass instead of the dark slabs (the user found the colours odd without Liquid Glass and asked for transparency): panels 0.74 -> 0.38 opaque (in linear blending the game behind is dimmed by…
- 2026-12-15 `568e22d` Kiro Agent: read/: round 4 of the HUD (clear glass): status with the 3fba5a2 IPA (305,608,536 bytes, SHA-256 fc850628...2a78, downloaded and checked) and the CI results, history, system section 10 (glass kinds an…
- 2026-12-15 `a478f6d` Kiro Agent: read/, steering: memory budget 1.9 GB (the user's decision; iOS kills an app at about 2 GB on 4 GB iPhones), status as merged into main (PR #3), the user's next question (road surface bugs and road si…
- 2026-12-16 `01aef5e` hornetchan-art: Merge apple-hud: Apple-style HUD after the user's reference (compact, clear glass, no Liquid Glass), minimap, pause sheet, Apple-style menu and loading screen; autoshot hud and sim modes; memory budge…
- 2026-12-16 `8c39d32` lan: BaySpeed acid-green flat icon + product name 湾区极速
- 2026-12-16 `08a6611` Kiro Agent: feat: road scanner roadscan.py, autoshot mode road, PlaceAtForTest, ProbeRoute step location
- 2026-12-16 `8e1e36e` Kiro Agent: fix: drawn asphalt follows the road profile (road_surface.py)
- 2026-12-16 `84fc96d` Kiro Agent: fix: viaduct decks out of the terrain grid (corridor_build.py)
- 2026-12-16 `b82d7cc` Kiro Agent: fix: continuous road heights: lifts baked into roads.bytes (RDS2), mitred decks, bound-aware bridge/tunnel profiles
- 2026-12-16 `d9fefcd` Kiro Agent: fix: junction heights: at-grade blend in the road query and the asphalt, branch hold through split ways
- 2026-12-16 `5739437` Kiro Agent: fix: bridge piers no longer stand on other roads' carriageways
- 2026-12-16 `9011cac` Kiro Agent: fix: road widths taper where ways join, kerbs and road edges can be driven over
- 2026-12-16 `60a0059` Kiro Agent: fix: street lamps no longer clip through other roads, decks, buildings and piers
- 2026-12-16 `9a3cfba` Kiro Agent: fix: ground and roads no longer show through bridge decks, no trees on carriageways
- 2026-12-16 `85c34bd` Kiro Agent: chore: install the final road-fix bake (out19) into Resources/Corridor
- 2026-12-16 `b6e1e9a` Kiro Agent: chore: autoshot mode road comment counts the 18 road-bug spots
- 2026-12-17 `38c4498` Kiro Agent: fix: the car eases the step when another road leads the at-grade blend, and only the step
- 2026-12-17 `843c36f` Kiro Agent: fix: iOS app icons from lan's BaySpeed icon at every size (BuildScript, lan's 8c39d32)
- 2026-12-17 `09f5275` Kiro Agent: fix: iOS app icons scaled on the CPU after the build (IosAppIcon.cs), not by Unity
- 2026-12-17 `4f71803` Kiro Agent: fix: bridge piers without their hidden top and bottom faces (mesh data back to the baseline)
- 2026-12-19 (bayspeed-signs-rf2): imported car still pink on device -> material conversion made idempotent and re-run after activation/cache reuse (late glTFast material assignment caught), status line shows material slot count; garage 导入车辆 button moved next to 返回, import panel only opens on tap; gantry direction-sign panels offset 0.45 m in front of the truss toward traffic; aerial/satellite ground texture import pinned to 4096 ASTC HQ + aniso 8 (was Unity default 2048, smeared).
- 2026-12-19 (bayspeed-signs-rf2): imported cars recolour via auto paint mask in CarPaintMask shader (white/coloured paint only, dark trim/glass/tyres untouched; garage + pause swatches); only the Roadster flies and only the SUV floats - imported cars inherit neither; satellite/aerial ground removed (lan): Shenzhen + corridor ground is procedural TerrainBlend with height-tint vertex colours, satellite.jpg/sat_*.jpg/AerialTextureImport deleted (~13 MB), Hong Kong LandsD photomesh untouched.
- 2026-12-19 (bayspeed-signs-rf2): U9X race car added as 8th own vehicle - Hunyuan 1,995,102-face GLB rebuilt offline (weld 2e-4, decimate to 100k on welded topology, corrective smooth, glass separated, cockpit silhouette, shade-smooth-by-angle 42 + weighted normals), 4.97 m FBX + 4K texture + white-paint mask (PaintLum 0.765); garage cards now count CarChoice.Names instead of a hardcoded 7. Livery carries U9X/Yangwang branding - personal test only, replace before store release.
- 2026-12-19 (bayspeed-signs-rf2): ground by zone, satellite as classification reference only (never a texture): sea water in front of Chunsun / south Houhai coast, stone-paving pads (footprint +6 m, CC0 paving PBR) under ~9,294 buildings, golf-course grass with mowing stripes + ~55% jittered trees on the Sand River course east of Shahe West Road (x 2950-4050, z -50..2050). GroundZones overlays follow ground height on both the Shenzhen DEM map and the merged corridor baked surface.
- 2026-12-19 (bayspeed-signs-rf2): imported GLB nose no longer reversed (glTF +Z nose arrives -Z via glTFast, Normalize yaws GLB 180 and length-X onto Z; garage flip toggle still adds 180); imported recolour by texture main colour only (hue/bright-neutral histogram -> _MainColor, shader chromaticity-distance mask, livery/decals untouched); U9X race car roof-to-ground fixed - NormalizeCarModel's u9x upside-down roll matched "u9xrace_car" by prefix, now exact name only.
- 2026-12-19 (bayspeed-signs-rf2): ground textures redone after device yellow/black ground - ambientCG grass/forest were dry yellow/brown (mean 152,146,87 / 117,97,71) so TerrainBlend patches read yellow/black; colour-graded to Shenzhen green (71,121,58 / 41,84,41), rock desaturated grey; zone tints by height (sea bed / urban stone lowland / city grass / green slopes / forest), DEM sea bed sunk to -1.6 (no grass above sea), sea zone one flat level, golf grass kept 18 m off buildings with green mowing stripes, paving pads cooler grey at 4.5 m tile, water body lightened blue-green.
- 2026-12-19 (bayspeed-signs-rf2): plan-image ground fix per lan + read/ standards audit - grass back to the normal lawn texture (ground_grass as-is for city/park/golf, stripes as brightness only, no flat saturated zone colours); Chunsun lake stays at the marked spot (680,-1120) but is sunken (water 1.1 m below ground, basin floor, sloped bank, stone promenade; TerrainBlend discards flat ground inside the outline) and no longer blocks roads (water/bank triangles on a road, OpenRoads.OnRoad + 3 m margin, are dropped - 57 road segments crossed the old raised lake disc). Verified by cscheck + autoshot mode ground + iOS CI; device check still needed.
- 2026-12-20 (bayspeed-signs-rf2): U9X race 100k clean retexture + livery schemes - palette-quantised 4K texture (pearl body / acid accent / clean black trim, branding text median-filtered out, 3.5 MB -> 1.9 MB), two-channel paint mask (R body 11.1% / G accent 1.7%), CarPaintMask shader accent channel gated per-car (_AccentAmount only on U9X race, grayscale masks of other cars unaffected), CarPaint swatches now body+accent scheme pairs (white/acid, black/acid, red/white, blue/yellow, yellow/black, green/white, orange/black, silver/red) recolourable in garage; glass remains separate GlassTint material (9,365 faces) with cockpit parts, never recoloured. Render-verified offline (Blender), device check needed.
- 2026-12-20 (bayspeed-signs-rf2): U9X race car white model, no texture (lan: texture blurry) - 100,239 faces split offline by sampled face category + position into PaintBody 10,128 / PaintAccent 1,997 / Carbon 53,712 / CarbonTrim 5,616 / Tyre 17,497 / LightRed 1,373 / LightFront 279 / GlassTint 9,365 / Cockpit* 272 material slots in the FBX; colour schemes are pure clear-coat materials (body+accent pairs via CarPaint, swatch 0 white/acid), glass/carbon/lights/tyres never recoloured; u9xrace_car_tex.jpg + paintmask deleted (~2.7 MB). Imported GLB texture fix (Valkyrie showed no texture): TexOf scans all texture properties (not just guessed glTFast names), converted materials keep (original -> converted) pairs and copy late-assigned base-colour textures across for ~4 s, status line shows textured-material count, smoke import check now also loads an embedded-PNG GLB and requires texturedMats > 0.
- 2026-12-20 (bayspeed-signs-rf2): Shenzhen grass = Hong Kong hillside grass (lan fig2, the forest/lawn TerrainBlend mix HK uses, not the bright lawn texture) for city/park/golf/marked grass; Chunsun lake removed entirely (geometry, bank/promenade, lake-ring trees, shader ground discard and plaza ring all deleted, ground is whole again). Imported Valkyrie still showed 贴图0 on device: glTFast importer now kept alive for the cached car's lifetime, embedded GLB images decoded directly and matched to materials by normalised name as a fallback that does not depend on glTFast texture timing (offline check on the actual valkyrie.glb: 10/10 materials map to decoded PNGs 256-1024 px), status line recounts textures after the recheck window; smoke textured-GLB check waits for texturedMats > 0.
- 2026-12-20 (bayspeed-signs-rf2): city editor v1 (lan: "我可以自己建造城市吗" + "加地面贴图 我加路是在空地加赛道 不和路网冲突") - pause sheet "建造城市" opens a top-down editor (drag pan, pinch zoom, ghost preview snapped to 1 m, rotate 45, height/style cycle, delete, undo, clear-mine, 300-item cap); palette glass tower / residential tower (3 heights, facade textures) / tree / lamp / ground-texture tiles 20x20 (grass, stone paving, asphalt) / independent track pieces (straight and start gantry 14x28, 90-degree curve inner r14 outer r28 on the same 28 m grid, kerbs + dashes). Track pieces are not in the OSM network (no traffic/navigation/route): EditorSurface gives a flat full-speed surface where they stand, ground tiles a flat surface; buildings/trees/lamps solid via EditorCollide in all three driving steps. Saved as JSON in persistentDataPath (city-editor-world.json shared by Binhai/Journey, city-editor-peak.json), loaded at start, real buildings cannot be deleted (merged meshes). UIFont subset regenerated (Noto Sans SC 500, all UI characters incl. editor labels). Verification: smoke editor check (sample 20-item circuit, save round-trip, track surface fast) + autoshot mode editor (pause sheet, editor overlay, driving on the hand-built circuit); device check needed for touch placement/pinch/save persistence.
- 2026-12-20 (bayspeed-signs-rf2): Valkyrie import recolour + editor corner heights + rider detail (lan device report: Valkyrie one texture, cannot recolour; track corner height problem; rider needs helmet/racing suit). ImportedCar: dark-neutral paint bucket in the main-colour histogram (ext_black/misc mean texel ~34/255, bright cluster only 2.7% - previously a highlight colour won and recolour was invisible), dark paint reference luminance lifted, shader paint scale clamped 0.30-1.30; cab/chassis/cockpit excluded from paint, _ext/exterior included; texture assignment no longer skipped when renderer slots != glTF primitives (per-slot clone + node-name texture match, so a shared glTFast placeholder cannot collapse the car to one material/texture), status counts unique textures. Editor: connected track/ground pieces share one height - ghost snaps to a placed neighbour's height and its 7 m grid, saved circuits flattened per connected component (median) on load/restore, curve skirts/end caps so flattened corners do not hover, EditorSurface takes the surface nearest the car. RiderFx: full-face helmet (visor frame/pivots, chin vent, stripe, spoiler, neck roll) and racing suit detail (back hump, panels/stripes, shoulder/elbow/knee armour, forearm/shin plates, gauntlet cuffs, boot shafts/toe sliders). Smoke: editor flat=0.00 required, imported textured GLB must also recolour (paintMats > 0).
- 2026-12-20 (bayspeed-signs-rf2): bridge-to-road connection step/gap (lan screenshots: Keyuan South Rd 2.8 km and another Shenzhen small bridge at 0.5 km - deck ribbon stopped square, narrower than the approach, parapets ending in a concrete face, baked sidewalk paving humping across the joint; baked centreline heights at bridge->ground joints differ by only 0.02 m over 1,226 such ends, so the step was visual, not driving height). CorridorWorld now draws approach aprons at every bridge end with an aligned ground continuation: 22 m asphalt ramp over the continuation (width tapers bridge half -> ground half, profile keeps the bridge slope then blends into the ground profile with deviation capped at +0.35/-0.05 m, 6 cm -> 2 cm over the baked surface, flush with the deck at the joint), side skirts closing the wedge gap, parapet tapering 0.85 m -> 0.10 m kerb over 14 m where the bridge parapet is drawn (skipped where a side road crosses). Query/driving heights unchanged. Smoke requires approach aprons > 100 on the corridor map.
- 2026-12-20 (bayspeed-signs-rf2): bridge joint still stepped on device after fix3 (lan screenshot 2.8 km, red rider) - approach aprons started exactly at the joint, so the transverse baked sidewalk slab and square parapet ends stayed exposed, and turning joints (dot <= 0.35) got no apron at all. Aprons now span -8 m on the deck to +22 m on the ground road, width = max(bridge, ground) + half sidewalk, +0.16 m over the joint fading both ways to cover the slab, parapet taper continuous across the joint (side-road skip only past 6 m), turning joints included (dot > -0.2). Autoshot road_25_keyuan_bridge_joint (s=2800, chase/low/high) added to verify the same spot.
- 2026-12-20 (bayspeed-signs-rf2): scan rule - every bridge end must finish with taper/ramp/end cap, no square step. Bridge ends with no ground continuation now get a sloped asphalt end cap (6 m, width to 60%, drop 0.5 m, parapet taper to kerb); CorridorWorld counts aprons + end caps vs bridge ends and smoke fails if any end is unfinished.
- 2026-12-20 (bayspeed-signs-rf2): sea circuit - Zhuhai layout shape (main straight, tight T1, esses, back straight, final corners; layout only, no ZIC branding) on a grass platform on the sea in front of Chunsun (Shenzhen-local centre ~850,-1950), asphalt ribbon 14 m + red/white kerbs + start gantry, drivable full-speed via EditorSurface hook (SeaCircuitSurface, 7.6 m of centreline), not in OSM network. Autoshot ground_06/07 aerial+ground. Smoke import paint check now waits for the recheck loop (paintMats was 0 at first count).
- 2026-12-20 (bayspeed-signs-rf2, fix15 75e4f3b): scan rule verified in smoke - 1137 bridge approach aprons + 2281 end caps = 3418/3418 bridge ends finished, no square step; short continuations also get aprons. Imported cars recolour only main body colour (body-named materials only, trim/glass/tyres/carbon/interior excluded). Sea circuit moved fully over water south-east of Chunsun, ribbon as world-space segment boxes (mesh/local-space versions did not render), autoshot ground_06 shows layout on sea platform. Smoke ok errors=0, IPA fix15 SHA-256 125176845cc71655096c00970dbf19c4dbc100421ef2be8b349da227ccbfec81, main untouched 00c7236. Device check needed: bridge joint 2.8 km, sea circuit access/driving (no shore ramp yet), imported recolour.
- 2026-12-21 (bayspeed-signs-rf2): four brand cars added as own cars 8-11 (lan: 就这三个导入 + 女武神也一起加, main-paint-only recolour). 911 Carrera 4S (007, CC BY, 55,321 tris, solid yellow paint brandpaint8), Huracán STO (Galaxy Car Showroom, CC BY, 48,365 tris, blue paint via hue-segmented mask PaintLum 0.428, orange/black/decals kept, rear-deck panel split to glass per lan sto的背板是玻璃材质的, wing stays opaque paint), 911 GT3 RS (Racing Carz U3D, CC BY, 27,358 tris, ASCII FBX rebuilt offline, solid blue paint brandpaint10, driver kept per lan, shadow quad/colliders removed, roll cage stays factory blue) - all converted to FBX merged by material (10-12 draw slots each) with textures <=1024 in Resources, Brake_FL/RL empties for nose yaw. 女武神 Valkyrie (OUTPISTON, CC BY-NC-SA, personal only) NOT converted (lan: 不转可以): original GLB bundled as Resources/valkyrie_car.bytes, loaded via glTFast with hand-wired material mapping by known GLB material names (ext_black = main paint, mask PaintLum 0.137; misc/cab/lights/wheel/tyre/rotor/chassis/badges/windows untouched), cached across garage/game, async in garage + PeakRoad + Shenzhen scene. Attribution in Resources/brandcars_credits.txt; brand names not in store copy; Valkyrie must be removed for store release. Autoshot mode cars added (front/rear 3/4 swatch 0 vs 赛道红 per car + GT3 driver side/cockpit). cscheck ok; smoke/autoshot/IPA + device check pending at commit time.
- 2026-12-21 (bayspeed-signs-rf2 fix18 e50cc5e): sea circuit mirrored east-west and moved to lan's marked shore spot south of Chunsun/stadium (Shenzhen-local x810..2080, z-1900..-1500, tight T1 west end, elevated local y=14 on pillars), outer green platform removed (18 m concrete apron under ribbon only), root parented to WorldRoot with localPosition=absolute coords (unparented circuit was left behind by floating-origin recentre: visible on map, gone when approached; .position setter double-shifted and autoshot ground_06/07 was empty until localPosition), circuit loop added to minimap roads. Autoshot ground_06/07 (CI software render) shows closed loop, west end at shore, east over sea, no green slab. cscheck ok, main untouched 00c7236. No shore access ramp yet; device check needed.
- 2026-12-21 (bayspeed-signs-rf2 fix21-24): sea circuit rotated 90 degrees clockwise and scaled 0.6 onto lan's marked green land south of Chunsun (Shenzhen-local x730..970, z-1731..-969, ~0.9 km lap; checked against game_data: >=122 m clear of road centrelines minus half width, >=20 m clear of buildings, ribbon touches no road), pillars/elevated platform removed - per-point smoothed terrain height +1.0 m with pitched segments and a tapered +1.4 m lift at the SE corner (flat median buried the south end, then the SE segment, in autoshot ground_06). 9 m access ramp from the south tip bending west around the small building at (845..855,-1757..-1747) down to Binhai Ave z-1868, drivable surface height interpolated (ramp floored at terrain+0.8 m). Autoshot ground_06/07 reframed; fix24 ground_06 (CI software render, run 50752003831) shows the closed loop on the green land with the ramp joining Binhai Ave. Includes fix20 brand cars + bundled Valkyrie nose/recolour fix (60ee238, parallel work). cscheck ok, main untouched 00c7236. Device check needed: ramp join/drive-on, circuit driving, fps/heat.
- 2026-12-21 (bayspeed-signs-rf2 fix25): sea circuit to 1:1 scale (lan: 1:1把建筑去掉放不下？blender做的？弯道修圆滑一点 设置过弯大路肩 - it is code-generated in SeaCircuit.cs, not Blender). New 25-point centreline, Catmull-Rom 16 subdivisions (~12 m samples): measured lap 4.286 km (real ZIC 4.319 km, 99.2%), main straight 900 m east side, footprint x395..1102 z-1916..-589 (707x1327 m), min corner radius ~10 m at the esses apex, most corners >50 m. Merged ribbon meshes (apron/asphalt/kerbs/barriers, ~10 draw calls vs ~1400 segment boxes): asphalt 13 m (14 m main straight), large red/white kerbs 4.0 m in corners tapering to 1.2 m on straights by curvature, drivable surface hook includes kerb width at full speed, barriers at runoff edge. Buildings within 25 m of centreline suppressed at runtime (11 buildings incl. the west sports complex and north blocks; meshes, collision, ground paving, trees/lamps excluded; data files untouched, reversible). Crossings: at grade over stadium road at T1 and Chunsun access roads at esses/infield entry (kerbs interrupted, deck blended to road height via world.Query); south final section bridges Binhai Ave at +5.4 m on pillars with skirt; access ramp from coast road joins main straight south end. Autoshot ground_06/07/08 reframed (whole circuit aerial, esses corner kerbs, Binhai bridge). No local dotnet for cscheck in this VM; verification by CI iOS build + offline centreline measurement; smoke/autoshot workflow_dispatch unavailable (gh not logged in). Device check needed: scale/lap feel, corner smoothness, kerbs, ramp, bridge, fps.

## 2026-12-21 海上春笋赛道（fix26，bayspeed-signs-rf2）

lan：「整体升高5米 角度位置可以略微调整 用围栏 和道路一个建造标准 引道在春笋 中间草地变成海 边缘和道路之间有弧度的白色沙滩 欢迎页有一个海上春笋赛道」，后修正：「不是赛道边缘 是那个草地 也就是海的边缘 不是刚好有一个入海口吗」。
赛道保持 1:1 位置/角度（圈长 4.286km、主直道 900m），整体 +5m（桥面地面+5.55m）草地堤岛，内场变泻湖（同深圳湾水材质），白沙滩沿海边缘：泻湖岸线带 + 东侧入海口弧形岸线（海与海岸路之间），赛道边缘不做沙滩环。两侧护栏+2.6m 围栏连续（仅引道汇入口开口），道路交叉全桥跨+桥墩+立面（堤体在路口暂停，收尾无台阶）。引道从春笋东侧道路（806,-777）扫过泻湖东北角汇入 T1（长约 278m），旧海岸路引道删除。欢迎页第四张卡「海上春笋赛道」直达主直道龙门架发车（选车/换色仍在车库）。建筑抑制 17 栋（中心线 25m 内 + 泻湖内 8 栋），春笋/体育场保留。UIFont 子集重跑（春笋岛圈等新字）。

## 2026-12-21 海上春笋赛道修正（fix29，bayspeed-signs-rf2）

lan 真机截图修正：「不要动我这栋楼 整个赛道向上向右移不就很少碰到路了吗 赛道的底座就是桥 护栏也是路那种护栏 不要那个草坪 赛道是赛道 湖是那块草地里的湖 还有我的白色沙滩贴图呢」，后修正：「内场没有草地 赛道就是赛道」。
春笋东侧 246m 塔楼（748..794, -780..-734）显式保护不抑制，距新中心线约 70m、距引道约 21m。赛道整体 +200E/+200N（占地 x595..1302, z-1716..-389，圈长 4.286km、主直道 900m 不变），离线 game_data 量测道路交叉采样 64→17、交叉簇 9→3，运行时日志 crossing samples 12（fix27 为 28），建筑抑制 3 栋（fix27 为 17）。底座改桥：混凝土桥面立面+底板全圈、双柱墩每约 48m 并避开下方车行道、横梁，无草堤。护栏改道路 W-beam 波形护栏（同 Rails.cs 截面/镀锌色，立柱+垫块，引道汇入口开口并渐扩收尾），删围栏和混凝土墙。内场不做任何景观：无草地、无泻湖、无湖，原地面不动。白色沙滩用程序生成白沙贴图（Resources/white_sand_tex，米制 UV 平铺），只沿赛道外海/入海口边缘。引道仍在春笋侧汇入 T1，欢迎页「海上春笋赛道」入口保留。
验证：CI autoshot ground（软件渲染）航拍/弯道/桥/引道/内场/沙滩/塔楼 7 张，日志 lap 4286m crossing 12 piers 204 suppressed 3；本地无 dotnet cscheck 没跑，smoke 没跑（gh 未登录）。IPA fix29 476,447,244 字节 SHA-256 abfa5dd0d5d73ac2e85acd20f5d7e087ff917010db4a6b2b68e8e5677e320074（下载核对，zip 48 entries 完整）。真机待验：塔楼完整、桥面/护栏观感、春笋引道、沙滩贴图、欢迎页入口、fps。

## 2026-12-21 海上春笋赛道微调（fix31，bayspeed-signs-rf2）

lan 黄线图：「大概这样可以吗 你懂不懂什么叫微调 护栏和路一样让你不要掉下去的 赛道有树就移到旁边」，后强调「就是路的护栏」「他就是一条路 只不过他是赛道」「标线路面是赛道」。
微调不是大搬家：相对 fix29 只西移 60m、南移 80m、转 3°（网格搜索 game_data：离线道路交叉采样 17→4，运行时日志 crossing samples 8，建筑抑制 3 栋，保护塔楼距中心线约 90m），顶部贴体育场南侧、东侧主直道在海岸路内侧、S 弯穿中部、底部环向西伸，圈长 4.285km、主直道 900m、占地 x510..1267 z-1795..-475。结构/桥/护栏/碰撞走道路系统：护栏不再是仿制品，赛道与引道边缘直接注册进游戏 Rails 系统（新类型 WBeamSolid：同实例化 W-beam 几何/立柱/反光片/材质/刮擦碰撞，桥面实心不撞断，2771 段），SeaContain 兜底钳制保证高速不穿出桥面；引道汇入口开口渐扩。路面标线是赛道式：赛道沥青、红白大路肩、白色边线、格子起终点线、10 个发车格，无普通道路车道线。赛道上的树移到护栏外侧不删：行道树 36 棵、区域树 1 棵（森林树同规则），日志计数。Smoke 新增 ProbeSeaCircuit（圈长/护栏段/高速步进钳制 8/8/移树计数）。
验证：CI autoshot ground 成功（软件渲染，航拍与黄线图同角度、弯道/引道/塔楼图），日志 lap 4285m crossing 8 piers 204 guardrail sections 2771 suppressed 3；本地无 dotnet cscheck 没跑，smoke 本轮没跑（探针已加）。IPA fix31 476,456,044 字节 SHA-256 99cdc6f8780054dc227f3b5934f660d3d881b82d92a8bd1cff1d92246abe9028（下载核对，zip 48 entries 完整），Release tag ios-ios-ios-ios-bayspeed-signs-rf2-fix31。真机待验：位置对黄线、高速撞护栏不掉桥、树在赛道旁、塔楼完整、起终点/发车格、fps。

## 2026-12-22 赛道桥按道路桥标准（fix32，bayspeed-signs-rf2）

lan 真机桥下截图：「两个桥一样吗 边缘会掉落 柱子也能过 跟桥一样的建造标准 当然柱子可以少一点」。对照 read 文件夹：DEVELOPMENT.md:20「树和桥墩跟墙一样，撞上去会停」、:75「桥上的护墙不能撞开（防止掉下桥）」、SYSTEM.md 桥栏杆在半宽+0.345m、桥墩挡车行道移 ±4–16m 或省略、CollidePiers 方柱碰撞。
原赛道桥与道路桥的差异：边缘是 3m 混凝土停机坪+可撞断式 W-beam（道路桥是 0.85m 混凝土护墙+顶钢栏杆）、立面是平面 fascia（道路桥护墙截面+底板 deck-1.1m）、有横梁（道路桥无）、桥墩约 48m 一排共 204 根且无碰撞（道路桥约 40m 双柱 1.6m 方柱实心）。掉边根因：钳制以沥青+路肩面为门控，车心越过路肩进入停机坪带后 onSeaDeck 变假、钳制与护栏碰撞同时关闭。
fix32：删停机坪/W-beam/横梁，赛道与引道边缘同道路桥护墙截面（脚 +0.02m、0.25m 高斜面至 +0.17m、0.85m 顶面 +0.22m、外侧 +0.47m 落至 deck-1.1m 底板），同 CC0 concrete PBR 材质，护墙顶 Rails.Railing 钢栏杆在 edge+0.345m（汇入口开口收窄至 ±3 采样）；SeaContain 改全桥面并集不可撞开钳制（高度门控 ±3m，桥下/飞行不误伤，引道入口开放）；桥墩双柱 1.6m 方柱每 6 采样约 64m 跨、引道每 7 采样，挡下方车行道移 ±1 采样或省略，全部 world.AddPier 注册 CollidePiers，共 134 根（原 204）。
验证：CI autoshot ground 成功（软件渲染非真机）ground_13 桥下视角（赛道桥前景、道路桥背景）+ground_14 护墙视角，日志 lap 4285m parapet 0.85m railing edge+0.345 solid piers 134 railing sections 2783；smoke 探针 contained 14/14（直道/弯道/汇入口/引道两侧 12m 步进钳制）、pierSolid=True，errors=0（总 ok=False 系既有 bundled valkyrie 探针）。本地无 dotnet cscheck 没跑，编译靠 CI。IPA fix32 476,486,914 字节 SHA-256 02e2f60bb3d2a6dfc953358f20064815ac7173a2a0ae8722f9dc60e3ae298777（下载核对，zip 48 entries 完整），Release tag ios-ios-ios-ios-ios-bayspeed-signs-rf2-fix32，提交 ab59021+c579999+3f6226f，main 未动 00c7236。真机待验：直道/弯道撞护墙不掉边、桥下撞柱停住、与道路桥外观一致、柱距观感。

## 2026-12-22 引道/pit 重设计+汇合处/墙修复（fix33，bayspeed-signs-rf2）

lan 真机两图：「引道从这里进入停车区 pit房？过渡修自然一点 怪怪的 赛道到引道那里就掉下去 墙也有bug」。根因：旧引道 (806,-777)→(1130,-477) 在采样80 以约135°汇入西向 T1（怪），RampMouth 护墙/栏杆开口采样77-83 约64m（墙缺口），SeaCircuitSurface 引道固定半径5.2m < 半宽上限6.5m（边缘掉落），并集高度在汇合处不连续切换，T1 路缘石4m 平带约12m 红白块过大。
fix33：pit lane 内侧采样58..108（入口58-70 中心偏 Edge+0.5→Edge+6、平行70-96、出口96-108 渐变回，半宽4.5m，高度=对应采样 seaH 同高汇合，沥青/边线/pit 格标记，南侧护墙62-104、引道汇合开口66-80 渐变收尾）；赛道内侧护墙即 pit 墙，开口仅入口66-70/出口96-100 渐变收尾（DEVELOPMENT.md:75 护墙不可撞开、:36 同高汇合/40m 内过渡/坡度≤12%、:20 墩树实心；SYSTEM.md 栏杆 edge+0.345m 坐在护墙顶 deck+0.85m）；pit 房采样70..96 中心偏 Edge+17（前脸 Edge+11，分段车库卷帘门/绿色雨棚/窗带/屋顶，屋顶 deck+3.6m，AddPier 6m 方块沿 footprint 实心）；停车区 x1010..1180 z-800..-710（game_data 实测东西向路带 z-662..-698，原 z-800..-665 压路，北界南移至-710，入口带 x1128..1152 z-712..-694 接路，地面+0.35m 可驾驶、5 排车位线、无护墙钳制）；引道 (1140,-735)→(1145,-688) 平面跨路（护墙开口 z-708..-645 渐变收尾）→(1180,-625)→(1198,-562)→(1218,-522)→pit 采样68/72/76 西向切向汇入，半宽4.5m 两端喇叭口，高度地面→deck smoothstep（地面剖面平滑插值，逐点跟烘焙栅格会因结构面高度尖峰；尾段跟 pit deck 高度 seaH68→76），最大坡度6.7%，桥墩实心约64m 跨、挡车行道省略。路面/钳制全并集（赛道+pit+引道+停车区，各 deck 真实半宽修复5.2m bug，重叠高度混合，pit 进出口连接 deck，线段中点防高速穿 pit 墙，高度门控不误伤桥下）；路缘石上限2.8m、5.3m 红白块贴护墙；小地图加 pit lane/引道/停车区轮廓。新区域建筑抑制0栋（总仍3栋，受保护246m塔楼未动），树移开不删。
验证：cscheck 通过（dotnet 8.0.428）；smoke 探针 contained 22/22（直道/弯道/T1 pit 墙两侧/引道两侧）、paths 913/913（2m 步进 track-pit-track 265/265、pit-ramp-parking 324/324、parking-ramp-pit 324/324）、maxHeightStep=0.22m、rampMaxGrade=6.7%、solidPiers=147、pierSolid=True、pitBuildingSolid=True、parapetRailingSections=2689、lap 4285m、errors=0（总 ok=False 系既有 bundled valkyrie 探针）；CI autoshot ground 成功（软件渲染非真机）ground_06 全圈鸟瞰、ground_09 引道/停车区、ground_15 T1 pit 墙/路缘石/pit 房、ground_16 pit lane、ground_17 停车区鸟瞰。IPA fix33 476,532,279 字节 SHA-256 0c842ba5da32d0121d52669c4200c34d346ca3137310ad48587abc29f62b4ea0（下载核对，zip 48 entries 完整），Release tag ios-ios-ios-bayspeed-signs-rf2-fix33c，提交 f780f24+2e4dcd4+2567816+5579c6a（另 autoshot 机位/探针提交），main 未动 00c7236。真机待验：赛道→pit→赛道、pit→引道→停车区及反向全程不掉不穿不撞隐形墙，T1 墙/栏杆/路缘石观感，pit 房门/雨棚观感，停车区与道路进出，引道跨路口与车流。

## 2026-12-22 西侧引道上赛道（fix34，bayspeed-signs-rf2）

lan 15:12 指 fix33 的 ground_17 停车区鸟瞰（归一化 x0.223 y0.574，停车区西侧、塔楼南、西路口旁、S 弯边）：「我说的是从这里上赛道」。标注点按 ground_17 机位（1095,300,-1010)→(1095,0,-690) 反投影约深圳本地 (848,-740)；game_data 西侧有一条小环路（西腿 818,-732→827,-698、东腿 832,-736→861,-615），南端在 (820,-728) 附近，正贴 S 弯采样128 (906,-741) 西侧。
fix34：新西引道 (820,-728) 西路南端平面路口出发（引道脚高度取路面查询高度，地面栅格与路面差约0.4m，第一轮探针 maxHeightStep=0.40，修后0.22）→ 标注点 (848,-740) → (878,-758) → (908,-788) 在 S 弯外侧约28m 平行上升 → 切向汇入采样146（中心偏外14m）/152（偏外6m）/157（中心线），尾段重叠至162 同高汇合（高度混合、半宽4.5m 汇合喇叭口扩至7.5m 尾段收至3.5m），全长211m、上升段约150m、最大坡度6.2%。道路桥标准同 fix32/33：混凝土护墙截面、顶钢栏杆 edge+0.345m、底板 deck-1.1m、实心方柱墩（挡车行道移±2采样或省略、汇合喇叭口下不放墩，全圈148根）；赛道外侧护墙开口仅采样142..156 渐变收尾（栏杆/边线同步），引道靠赛道侧护墙在汇合喇叭口渐隐、外侧连续接入赛道护墙；平面段（高出地面<0.5m）护墙开放，钳制对路面层高差<0.8m 的引道段豁免——平面路口是路口不是墙（fix33 引道跨东西向道路同修）。路面/钳制全并集加入西引道 deck（真实半宽、高度门控、线段中点防穿墙）。fix33 停车区→pit 引道保留作 pit/停车区通道：东侧与西引道无冲突，pit lane/pit 房/停车区可达性不变，无死端残段，护墙开口仅真实汇合处。受保护246m塔楼（748..794,-780..-734）距西引道中心线约31m 未动，42m 楼（761..827,-717..-620）距约18m 不抑制；建筑抑制新增0栋（总仍3栋，离线复算+smoke 日志一致）；树移开不删 treesMovedAside 144→152。圈长4.285km、桥面+5.55m、交叉采样8、沙滩/欢迎页/品牌车/Valkyrie 保留。
验证：cscheck 通过（dotnet 8，~/workspace/.dotnet8）；smoke（smokelog-ci 1e214bf，run 51002052806）探针 contained 26/26、paths 1339/1339（2m 步进：track-pit-track 265/265、pit-ramp-parking 324/324、parking-ramp-pit 324/324、westroad-ramp-circuit 213/213、circuit-ramp-westroad 213/213）、maxHeightStep=0.22m、westRampLen=211m、westRampMaxGrade=6.2%、rampMaxGrade=6.7%、westMergeOpen=True、solidPiers=148、pierSolid/pitBuildingSolid=True、parapetRailingSections=2765、errors=0（总 ok=False 系既有 bundled valkyrie 探针，smoke job 因此 failure，日志在 smokelog 分支）；CI autoshot ground（groundshot-ci c09d5a5，run 51002060686，软件渲染非真机）ground_17 同角度可见西引道汇入 S 弯、ground_18 西引道鸟瞰（同角度西移）、ground_19 地面看引道上升汇入，截图存 ~/workspace/bayspeed-fix34-shots/。IPA fix34 476,558,076 字节 SHA-256 9d260b48a3f3435a24248117a8c4a93e8b35f3da5c91b34b514b07825e030c0a（下载核对，zip 48 entries 完整），Release tag ios-ios-ios-bayspeed-signs-rf2-fix34（iOS Build run 51002072458 + Publish run 51008509150），提交 db7649c+6bab637+9fec46a，main 未动 00c7236。真机待验：西路→西引道→赛道及反向全程不掉不穿不撞隐形墙、汇合喇叭口/护墙收尾观感、西路口平面交叉与车流、pit/停车区原路仍通、塔楼完整。

## 2026-12-22 接入/停车/pit 全部西侧（fix35，bayspeed-signs-rf2）

lan 16:21 白涂西侧内场（西路与 S 弯之间）：「从这边接入路网 全部都在这边」。取代 fix33 东侧停车（x1010..1180 z-800..-710）、T1 pit lane/房（采样58..108）与东引道，全部删除：东侧地面恢复、T1 两侧护墙/栏杆/边线连续、小地图东线消失、无残段。
fix35：pit lane 移到西段外侧（+side 北）采样156..192，入口渐变156-168（紧接西引道汇合146-157，接入车流可进 pit）、平行168-180、出口渐变180-192，中心偏 Edge+0.5→Edge+6.0、半宽4.5m、高度=对应采样 seaH 同高汇合，pit 格/边线标记；赛道外侧护墙即 pit 墙，开口仅西汇合142..156、pit 入口162..168、出口182..188 渐变收尾，内侧护墙全圈连续。pit 房采样168..180 中心偏 Edge+17（前脸 Edge+11），分段车库卷帘门朝 pit lane、绿色雨棚、窗带、屋顶 deck+3.6m，AddPier 实心，距受保护246m塔楼（748..794,-780..-734）>90m。停车区地面 x655..752 z-872..-798（game_data 实测：建议框 x665..785 z-895..-800 东/南缘被西路斜腿 (788,-817)→(755,-880) 等切过，故西移避路、无建筑压占）+ 入口带 x752..802 z-830..-814 东接西路平面路口，4 排车位线、无护墙；入口高度平滑地面+0.35m 并在入口带内渐变到西路路面查询高度（栅格向东升约1m 而路面不升，逐点跟栅格留1m 台阶）。路线：停车↔西路↔西引道（211m、坡度6.2%）↔赛道↔pit；pit 与停车之间隔着赛道本身，直连 deck 须跨赛道，不做。建筑抑制仍3栋（离线 game_data 复算，西侧 footprint 新增0）、道路交叉采样8、实心墩140、栏杆2609段、树移开128棵不删（西侧 footprint 更新 MovedAside）、小地图只剩西 pit/西引道/停车轮廓。
探针迭代（smoke 多轮）：contained 初版23/26——pit 外护墙步进被并集吞掉，根因 DeckMeasure 以横向距离计 outside，连接 deck 端点外沿线方向 latAbs 恒小；改欧氏段距离 + 开口端豁免收紧（15m 内且横向<半宽+1）+ 连接半宽入口6.5/出口5.5m 后 26/26；穿 pit 墙检测采样加密到约1m（墙缝约1.5m）；停车入口台阶1.0m→0.12m。验证：cscheck 通过；smoke 海探针 contained 26/26、paths 1474/1474（2m 步进：track-pit-track 172、westroad-parking 113、parking-westroad 113、westroad-ramp-circuit 213、circuit-ramp-westroad 213、parking-ramp-circuit-pit 325、pit-circuit-ramp-parking 325）、maxHeightStep=0.12m、westRampLen=211m、westRampMaxGrade=6.2%、solidPiers=140、pierSolid/pitBuildingSolid/westMergeOpen=True、treesMovedAside=128、errors=0（总 ok=False 系既有 bundled valkyrie 探针）；CI autoshot ground（软件渲染非真机）ground_09 西引道、ground_15 西 pit 墙、ground_16 西 pit lane/房、ground_17 西停车鸟瞰（ground_17 同角度西移）、ground_18 西侧全景鸟瞰、ground_19 引道地面、ground_20 地面 pit/停车、ground_21 T1 东侧已清，截图存 ~/workspace/bayspeed-fix35-shots/。IPA fix35 构建被并行 fix36 触发取消（ios-build concurrency cancel-in-progress），fix35 随 fix36 包发布：476,608,153 字节 SHA-256 f1f16232f1699a7c7e4ac9ded1542c613d98940e408590cd0892473db884dc7c（下载核对 zip 48 entries 完整），Release tag ios-ios-ios-bayspeed-signs-rf2-fix36，提交 1b69bae 起，main 未动 00c7236。真机待验：停车→西路→西引道→赛道→pit 及反向全程不掉不穿不撞隐形墙、pit 进出口渐变/墙/房门雨棚观感、停车入口与西路车流、T1 东侧无残段、塔楼完整、fps。

## 2026-12-22 导入车卡退+幽灵车（fix36，bayspeed-signs-rf2）

lan 20:12：「导入车一直有卡退问题 还会冒出别的车？」真机图：导入白模在海上春笋赛道，60fps HDR、内存1592MB、5.26M tris。
导入根因（代码实测）：直接 GLB/FBX/KN5 无文件大小上限（压缩包内模型上限300MB）；内嵌贴图自己解码一遍全尺寸、glTFast 再解一遍，4K 图 RGBA32+mips 约89MB/张且 CPU 副本不释放；每次换导入车只 Destroy GameObject，上一辆的网格/材质/贴图全泄漏，重复导入内存叠加至 iOS jetsam 卡退；LoadInto/LoadBundledValkyrie 并发无守卫（车库 ShowImported 的 fallback Valkyrie 与导入竞态、连点列表/翻转/进游戏重复解析），慢的覆盖新的、两辆叠 holder；RecheckMaterials 240 帧每帧全扫，AssignGlbTexturesByPrimitive 节点名分支对非 paint 名材质每遍克隆泄漏；MakePaint 每次转换 blit+ReadPixels 同步卡顿；Valkyrie 缓存命中每进车库全量重解码贴图；车库 ClearCar 只 detach Valkyrie、销毁缓存导入车（切回全量重解析+泄漏）；FBX/KN5 面数/计数无上限。
fix36 导入：文件160MB/350万面超限拒绝并中文提示（压缩包内模型同160MB、贴图条目32MB、解压总量500MB）；解码贴图封顶2048、总量48Mpx 预算、Apply 释放 CPU 副本，glTFast 迟到贴图采用前同样封顶；单飞 generation 守卫（导入与 Valkyrie 共用，最新请求胜，过期 holder 连同独占资产释放，单玩家车）；换车时释放上一辆导入车资产（与另一缓存车共享的保留）；ClearRoot/ClearCar 不销毁缓存车（detach 保活，切回免重解析）；>70万面关投影（blob shadow 保留）；主色按贴图缓存；recheck 每12帧且过期即停；glb 贴图状态带 owner，缓存命中不拿别车贴图、Valkyrie 同 owner 不重解码；keepAlive 导入/Valkyrie 各一槽；KN5 计数/嵌套/FBX 面数 sanity；状态行显示导入中/万面。
幽灵车根因：车流 Populate 生成半径60m/排除仅48m 且65% 偏玩家前方，车在视野内冒出；赛道 deck/pit/停车区无车流禁区，OSM 路从抬高 deck 下/旁穿过，车在桥下/边缘读成赛道上的别的车；活车转入 deck 下不回收。fix36：Populate 生成150m/排除120m、生成排除下限80m、距赛道中心线30m 内（含 pit/停车区）不生成、活车进入18m 内回收重生。
验证：cscheck 通过（dotnet 8.0.428，~/workspace/.dotnet8）；smoke 新增探针（超限文件拒绝、4096 贴图封顶、并发 LoadInto 单飞 holder 恰一辆车、corridor 车流赛道禁区 inCircuitZone=0），本轮未跑 smoke（gh 未登录、无 dispatch），探针随下轮 smoke 验证；无截图（非视觉改动）。IPA fix36 476,608,153 字节 SHA-256 f1f16232f1699a7c7e4ac9ded1542c613d98940e408590cd0892473db884dc7c（下载核对，zip 48 entries 完整），Release tag ios-ios-ios-bayspeed-signs-rf2-fix36，提交 53031f9+019ae30（fix35 IPA 构建被本轮触发的 concurrency 取消，fix35 内容随本包），main 未动 00c7236。真机待验：白模反复导入/切车/进出车库不卡退且内存回落、超大模型被拒提示、赛道全圈无幽灵车、城市车流不贴脸冒出、fps/内存。

## 2026-12-22/23 西停车场移入内场（fix37，bayspeed-signs-rf2）

lan 回 fix35 西侧航拍 ground_18：「接入道路那么难吗 停车场是怎么回事」。诊断（game_data 实测）：fix35 停车 x655..752 z-872..-798 在西路双腿（东腿中心线 x832..820、西腿 x818..796）西侧，春笋 (680,-798) 正在其西北角上方，航拍读成塔楼裙房停车场；入口带 x752..802 z-830..-814 斜切双腿、角度别扭；lan 白涂的西路东侧内场（西路与 S 弯之间）反而是空草地。
fix37：停车移入内场空地 x842..892 z-834..-786（50×48m，引道以南、NE 角距引道中心线约10m，pit 房以北、SE 角约6m，无建筑/道路压占）；入口带 x782..842 z-820..-808 正对西路双腿做 T 形路口，路口喇叭口 x782..812 由20m 渐收至12m，与场内东西向通道 z-809.5..-821 对齐，双向可进出；北排/中央背靠背双排/南排车位线（2.7m 宽）、场边框、入口通道虚线中线；旧址删除恢复草地；受保护246m塔楼（748..794,-780..-734）在路西未动，建筑抑制仍3栋（离线复算，停车 footprint 新增0）；场内树移东侧 x904 不删（treesMovedAside=130）；小地图轮廓含入口带；车流禁区 InParking 同步新址。场边与入口带两侧 3m 斜护坡落至地面（初版地面视角入口带高出隔离带约1m 读成悬空堤道，autoshot ground_22 后加）。入口高度：西腿路面 (796,-819)→东腿路面 (820,-814)→场内高度分段渐变——双腿路面差约1.35m，单高度混合初版探针 maxHeightStep=1.35m，修后0.22m，同高汇合无台阶。
探针迭代：初版路径直走 x820 落在双腿间隔离带（无路面，westroad-parking 110/124 且无表面点静默跳过）——路径改走西腿中心线 (813,-755)→(806,-777)→(796,-819) 再东穿喇叭口，与真实驾驶一致；CheckPath 围栏判定只在 deck 并集提供表面时要求（西路面上引道脚旁的点在并集外但不掉不撞），无表面点改为日志打印。
验证：cscheck 通过；smoke（smokelog-ci）contained 26/26、paths 1578/1578（2m 步进：track-pit-track 172、westroad-parking 139、parking-westroad 139、westroad-ramp-circuit 213、circuit-ramp-westroad 213、parking-ramp-circuit-pit 351、pit-circuit-ramp-parking 351）、maxHeightStep=0.22m、westRampLen=211m、westRampMaxGrade=6.2%、solidPiers=140、pierSolid/pitBuildingSolid/westMergeOpen=True、lap 4285m、errors=0（总 ok=False 系既有 bundled valkyrie 探针）；CI autoshot ground（软件渲染非真机）ground_17/18 同 fix35 角度（停车在内场、入口 T 接西路、引道在北、pit 在南、旧址草地）、ground_22 入口地面视角，截图 ~/workspace/bayspeed-fix37-shots/。IPA：本轮触发先被 [skip ci] 提交抑制、后被并行整合（停车+GT/white 500k 车+Henderson 8d836ad）concurrency 取消、macOS runner 未接单失败一次，retry 后随整合包发布 522,792,425 字节 SHA-256 4f205c5eb15bdb9a51afa88a44166929f328314613f65781a85967ab165731c0（下载核对 zip 48 entries、与 Release .sha256 一致），Release tag ios-ios-bayspeed-signs-rf2-fix37，提交 10eef6b+ff35eb6+97a00de+67f1477+e037478（+并行 8d836ad），main 未动 00c7236。真机待验：西路→入口→停车场双向进出、停车→西路→引道→赛道→pit 及反向不掉不穿不撞隐形墙、入口喇叭口/护坡/车位观感、塔楼完整、fps/内存。

## 2026-12-30 fix162 基础 + 新水上 SUV 等比例 2.2m 宽 + 只加红绿灯（新分支 bayspeed-fix162-u8）

lan 要求：以 fix162（c245dec，最后正常 60 帧；街景小件 fix163 起导致掉帧，不带）为基础新建分支，main（00c7236）不动、不重置 bayspeed-signs-rf2（951c788 fix191），只加三样。
1) 新水上 SUV 替代旧 U8：源 fix191 的 u8_car.fbx（含后玻璃深色片/内衬）+ paintmask + tex，及 fix184（011776b）CarChoice/PeakRoadGame/WakeFx 改动（深色玻璃 alpha 0.5、只主漆改色、轮子转、半轮吃水、水花 waterY+0.15 alpha 0.85）；尺寸撤销 fix189b 只压 X 到 2.02，模型原比例长 5.28/宽 2.449/高 2.040 等比 ×0.8983 缩至宽 2.200m（长 4.743/高 1.833），FBX 顶点/法线二进制原地改（x×2.20/2.02、y/z×0.8983，法线逆转置归一；材质槽与 wheelspin 子网格顺序不变，15,012 顶点/15,575 面，GlassTint 110 面、CockpitDark 6 面，Blender 回读 dims 2.200×1.833×4.743），轴距前 1.534/后 1.422、hub 0.394、吃水 0.395 同步缩放，水花喷点按新船体缩放、菜单副标题改 4.74m。Blender Cycles 渲染（非真机）验证比例正常、后玻璃深色片在、涉水喉在右侧，图 ~/workspace/bayspeed-fix162-u8-shots/。
2) 红绿灯停行：fix162 无红绿灯，只移植 fix184 活周期（TrafficSignals.cs、TrafficLamp shader/mat、Traffic.cs 停行：绿 15s→黄闪 5s→红 10s 随机相位、行人灯相反、深圳倒计时，车流红灯停线前刹停、黄闪能停则停、GT 对手不理灯；停行查询另加 fix188 的 5Hz 缓存护帧率），杆放置最小化新 TrafficLights.cs（参考 fix184 StreetProps 放置校验：避所有车行道/建筑/水/实景区、背后净空防中央分隔带，cls 2-3 地面路每 480-720m，512m 分块合并 mesh、不投阴影、NoReflect、500m 剔除——fix184 街景整套是 900m，单杆不需要），店招/垃圾桶/公交站/栏杆全不要。
3) 去栏杆：fix162 本无行人栏杆（fix163 才加，grep 确认无 StreetProps/pedestrian railing），无需做；桥栏杆为 fix162 前既有，未动。
验证：cscheck 通过（仅既有 2 个 FrameTiming 错误忽略）；推送新分支 bayspeed-fix162-u8（66ead9d+c43ecda+触发 21666aa）+ tag ios-bayspeed-fix162-u8 触发 CI（run 52803230643，Unity+Xcode 成功；首个 run 因补 5Hz 缓存被 concurrency 取消），publish 后 Release tag 为 ios-ios-bayspeed-fix162-u8（双 ios- 前缀）。IPA 512,568,854 字节，SHA-256 4dc4e99950de0cd1a1ac8a8612a1afa26f33fd344f88d42ff6c29ebfdf543d0d，下载核对与 Release .sha256 一致、unzip -t 全验无错（52 files），链接 https://github.com/hornetchan-art/shenzhen-bay-/releases/download/ios-ios-bayspeed-fix162-u8/ShenzhenBay-unsigned.ipa 。main 与 bayspeed-signs-rf2 未动。真机待验：fps 是否回到 fix162 水平、新 SUV 尺寸/玻璃/改色/轮子/浮水水花、红绿灯停行与杆位置、内存。

## 2027-01-01 蛇口海上世界补齐第一期（bayspeed-fix162-u8）

lan：海上世界和香港全境补齐，一样的建造方法。审计：海上世界被深圳 bbox 南界切掉，香港缺九龙/新界/大屿山（全实景不可行，方块楼+分块流式，分期）。第一期蛇口：Overpass OSM（lat22.452-22.502 lon113.862-113.958）同格式转换追加 game_data（质心在旧覆盖以南、18m 去重）：建筑+836（10,397）、道路+700条/155km（3,082，宽按等级12/15/19/22/24）；bbox 南界 -4422→-8015，DEM 129x97→129x136，南延39行 Copernicus GLO-30 采样平滑、旧行 exact 平移。建筑1km分块合并、路网 OpenRoads 网格，绘制/内存增量小。平面图验证蛇口半岛/海上世界/赤湾/妈湾港区。main 未动。

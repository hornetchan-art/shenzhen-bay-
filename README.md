# 真实深圳湾驾驶 · Shenzhen Bay Driving

真实地图驾驶游戏：深圳湾卫星地面 + 9,561 栋 OSM 真实建筑 + 真实路网，
春笋 / 春茧 / 湾区之光摩天轮 / 深圳湾大桥地标，滨海大道计时赛。

## 在线玩（网页版）

**https://hornetchan-art.github.io/shenzhen-bay-/game.html**

虚拟按键（◀ ▶ 刹车 油门）+ WASD/方向键。手机浏览器直接打开。

## 内容

| 路径 | 说明 |
|---|---|
| `game.html` | 网页版驾驶预览（three.js，卫星地面、DEM 地形、混合贴图建筑） |
| `Assets/` `Packages/` `ProjectSettings/` | Unity 6 iPhone 工程（真实地图、计时赛、26 辆交通车、建筑碰撞） |
| `chunsun.glb` | 春笋模型（混元3D 由官方立面图生成，减面至 4 万面） |
| `shenzhen_bay_preview.blend` | Blender 场景（卫星地面 + DEM + 9,561 栋建筑） |
| `hk/` | 香港岛实景三维地图（地政总署 LandsD 经 CSDI） |
| `hk-race/` | 山顶道计时赛（LandsD 实景网格） |

## Unity 版运行

1. Unity Hub 安装 Unity 6（6000.3.30f1）+ iOS Build Support
2. Add 本仓库为项目，打开 `Assets/Main.unity`，Play 即可驾驶
3. 打包 iPhone：Build Settings 切 iOS → Build 出 Xcode 工程 → 签名运行

## 数据

- 建筑/路网：OpenStreetMap（9,561 栋 h≥12m 建筑，2,382 条道路）
- 地面：Esri World Imagery z16 卫星图（6059×4037）
- 地形：AWS terrarium DEM（129×97 网格，最高 323m）
- 贴图：ambientCG CC0 + 中国住宅/玻璃幕墙生成贴图 + 卫星图屋顶投影
- 春笋：KPF 官方立面轮廓 + 混元3D 生成

个人项目，贴图/模型仅供个人游玩，商用需替换授权素材。

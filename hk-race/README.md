# 山顶道计时赛（港岛实景）

在线玩：https://hornetchan-art.github.io/shenzhen-bay-/hk-race/ （手机横屏）

从黄泥涌峡一端沿山顶道开到山顶，全长约 3.84 km，途中有 3 个检查点（1、2、3 km），最佳成绩保存在本机。

操作：◀ ▶ 转向，油门 / 刹车（停住后长按刹车为倒车），「重来」回到起点。电脑上可用方向键或 WASD，空格刹车，R 重来。

## 做法

| 层 | 内容 |
| --- | --- |
| 1. 路面 | 按 OSM 山顶道中心线重新铺 7.6 m 宽路面（程序生成沥青、双白线、黄色路边线、路缘石），高度取自实景网格并去掉树冠等突起 |
| 2. 两侧 | 地政总署 3D Visualisation Map（倾斜航拍照片网格）实时串流；路面范围内的网格在着色器里挖掉，避免和新路面重叠 |
| 3. 碰撞 | 两侧护栏是硬墙：撞击按角度减速，擦边只轻微减速 |
| 4. 细节 | 护栏与立柱、约 36 m 一盏的路灯、起点/检查点/终点拱门、U9X 风格超跑（按公开尺寸手工建模，无厂商模型和标志） |
| 加载 | 跳过沿路 302 个超大瓦片（单个 6–96 MB，见 `heavy.json`）；Service Worker（`sw.js`）把下载过的瓦片存在手机上，第二次起从本地读取 |

## 目录

- `index.html`, `main.js`, `track.json`, `basis/`：网页本体（`main.js` 为打包产物）
- `src/main.js`：游戏源码，`npm install && npm run build` 重新打包
- `tools/`：赛道生成脚本（Python 3，需要 numpy、scipy）
  1. `road.py`：把 OSM 道路段（`peak_osm.json`）串成一条中心线
  2. `heights.py`：下载沿路 28 m 范围内的实景瓦片，提取三角形
  3. `profile.py`：沿路采样高度，稳健拟合，去掉树冠、车辆等
  4. `build_track.py`：输出 `track.json`
  5. `plan_tiles.py`：按离路距离规划需要的瓦片并统计大小（用于生成 `heavy.json`）

## 已知限制

- 实景网格是航拍重建的，贴近路面看时树冠像碎片，墙面偏糊。
- 3D 数据来自香港政府服务器，首次加载要等数据下载；内地网络速度未测。
- 页面里的 API key 是 CSDI 文档公开的示例 key，正式发布请到 https://portal.csdi.gov.hk 申请自己的 key 并替换 `src/main.js` 里的 `API_KEY`。

## 数据来源与署名

- 实景三维：© 香港特別行政區政府地政總署，來源：空間數據共享平台 CSDI（portal.csdi.gov.hk）。按 CSDI 使用條款可免費作商業及非商業用途，須註明來源。
- 道路走向：© OpenStreetMap contributors，ODbL（`tools/peak_osm.json`、`track.json` 中的中心线）。
- three.js（MIT）、3d-tiles-renderer（Apache-2.0）、Basis Universal 转码器（Apache-2.0）。

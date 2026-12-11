# 深圳湾 3D 场景（春笋 · 春茧）

风格化低多边形场景，用 Blender 4.2 脚本生成。位置和比例是示意的，不是测绘数据。

在线预览（手机可直接打开）：https://hornetchan-art.github.io/shenzhen-bay-3d/

![preview](preview.png)

## 文件

| 文件 | 说明 |
| --- | --- |
| `shenzhen_bay.glb` | glTF 模型，Y 轴向上，1 单位 ≈ 10 m，海在 -Z 方向 |
| `shenzhen_bay.blend` | Blender 场景（含相机、灯光、天空） |
| `build_shenzhen_bay.py` | 生成脚本 |
| `index.html` | 网页预览，基于 [model-viewer](https://modelviewer.dev/) 4.1.0（`model-viewer.min.js`，BSD-3-Clause） |

## 重新生成

```bash
blender --background --python build_shenzhen_bay.py            # 输出 .blend 和 .glb
blender --background --python build_shenzhen_bay.py -- --render # 另外渲染 preview.png
```

## 主要节点

- `Tower_ChunSun_ChinaResourcesHQ` / `_Columns` / `_Podium`：春笋（华润总部大厦，约 393 m）
- `SportsCenter_ChunJian_Shell` / `_Lattice`：春茧（深圳湾体育中心）
- `Park_Beach` / `Park_Greenbelt` / `Park_CoastalRoad_Binhai`：深圳湾公园
- `Bridge_ShenzhenBay_*`：深圳湾大桥
- `Skyline_Building_*`：周边楼群
- `HongKong_Hills_YuenLong`：香港一侧山丘

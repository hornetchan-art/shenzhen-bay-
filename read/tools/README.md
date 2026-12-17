# read/tools

以前只在开发机上的检查和分析脚本。用法和说明见 [../TOOLS.md](../TOOLS.md) 第 4 节。

- `cscheck/check.sh`：C# 编译检查（不需要 Unity）
- `stepscan.py`、`jerkscan.py`：路线上的路面台阶、130 km/h 的高度抖动（要 `hk-race/tools/unity_bake/corridor_check.py`）
- `simgame.py`、`simdrive.py`：按游戏的规则沿路线开一遍（Python 版）
- `preview.py`：路网和地形的预览渲染
- `vehicle_profiles.py`：车流车型的侧面轮廓图
- `interchange.py`：立交检查 J1–J6 的函数（`roadscan.py` 的 J 部分和 `roadspot.py` 用）
- `roadspot.py`：从截图的里程或坐标查那里的路、共用点、立交问题，画平面图
- `roadinfo.py`：每条路的 OSM id、名字、类别（`--names` 用的 roadinfo.json）
- `smoothrep.py`：smoke 平顺度探测的离线复现
- `dump_ctx.py`、`surf_run.py`：`road_surface.py` 的快速实验（存下上下文，只重建路面）
- `kinkleft.py`、`bounds_check.py`：桥隧纵断面折角的原因、净空上下限
- `requirements.txt`：Python 包

脚本读 `corridor_build.py` 的输出目录（gzip 之前的 `.bytes`）。从仓库任何位置运行都可以，它们按自己的位置找仓库里的文件。

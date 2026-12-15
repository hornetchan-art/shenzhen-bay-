# read/tools

以前只在开发机上的检查和分析脚本。用法和说明见 [../TOOLS.md](../TOOLS.md) 第 4 节。

- `cscheck/check.sh`：C# 编译检查（不需要 Unity）
- `stepscan.py`、`jerkscan.py`：路线上的路面台阶、130 km/h 的高度抖动（要 `hk-race/tools/unity_bake/corridor_check.py`）
- `simgame.py`、`simdrive.py`：按游戏的规则沿路线开一遍（Python 版）
- `preview.py`：路网和地形的预览渲染
- `vehicle_profiles.py`：车流车型的侧面轮廓图
- `requirements.txt`：Python 包

脚本读 `corridor_build.py` 的输出目录（gzip 之前的 `.bytes`）。从仓库任何位置运行都可以，它们按自己的位置找仓库里的文件。

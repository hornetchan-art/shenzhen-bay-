---
inclusion: always
---

# 深港实景驾驶（hornetchan-art/shenzhen-bay-）

- 开始工作前先读 `read/README.md`（交接资料：进度、开发思路、系统说明、工具、开发记录）。做完重要改动后更新 `read/STATUS.md`，在 `read/HISTORY.md` 追加一节。
- 用中文回复。用户在浏览器里，看不到文件和终端：结果、截图对比、安装包链接和 SHA-256 直接写在回复里。
- 硬性要求：只做 iOS；iPhone 13 上 60 fps（HDR 开）；内存 < 1.2 GB；真实地图数据；不用低多边形素材包（CC0 和开源素材可以，Asset Store 的声音、物理插件可以）。
- 改动流程：`read/tools/cscheck/check.sh` 编译检查 → 提交并推送工作分支（不直接提交 `main`）→ CI smoke（要有 `SMOKE done ok=True`）→ autoshot 截图 → iOS Build → 发布到 `ios-<分支>` → 下载 IPA 核对 SHA-256。用户说“合并”再合并到 `main`（发布 `ios-latest`）。命令在 `read/SYSTEM.md` 第 9 节。
- 提交信息用英文，写清改了什么、为什么、量化结果，末尾加 `[skip ci]`。
- lan 也在这个仓库提交（`Assets/Scripts`、网页版）：提交前 `git pull --ff-only`，不要改坏 lan 的代码。

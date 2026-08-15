restic 二进制说明
================

本目录在 git 仓库中不包含 restic.exe（它是第三方二进制，体积较大，按各自许可证分发）。

构建/运行前请手动放置 restic：

1. 从 restic 官方 release 下载 Windows amd64 版本：
   https://github.com/restic/restic/releases
   例如：restic_0.19.0_windows_amd64.zip

2. 解压，把其中的 restic.exe 放到本目录，即：
   tools/restic.exe

   或者设置环境变量 RESTIC_PATH 指向 restic.exe 的完整路径。

程序启动时会自动检测 restic：
- 依次查找 RESTIC_PATH 环境变量、<程序目录>/tools/restic.exe、仓库根目录的 tools/restic.exe。
- 找不到时会明确提示"restic 不可用"，并禁用备份与恢复（不会静默降级为普通复制）。

restic 的许可证见 THIRD_PARTY_NOTICES.txt 与 restic 官方仓库。

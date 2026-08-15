HardcoreRollback
================

一个运行在 Minecraft 进程之外的 Windows 桌面回档工具，用于 Minecraft Java Edition
世界的高频备份与安全回滚。它不依赖 Forge/Fabric/NeoForge，不注入 Minecraft 进程，
不解析 NBT/MCA 存档格式；它把世界当作一个"游戏运行期间持续变化的普通文件夹"。代码由Claude code完成

工作原理
--------
1. 你选择一个 Java 版世界目录（需包含 level.dat）。
2. 程序每隔若干分钟调用 restic 子进程，使用 --use-fs-snapshot 让 Windows VSS
   创建文件系统时间点快照，restic 从该快照读取文件并做增量/去重/压缩备份。
3. GUI 展示所有历史快照。死亡后退出世界，选择死亡前的快照。
4. 程序先把快照恢复到临时目录并验证，再安全替换原世界目录。
5. 原世界不会被立即删除，而是保留为 rollback-old 安全副本，恢复失败可反向恢复。

重要说明（关于一致性）
----------------------
VSS 保证 restic 从同一个 Windows 文件系统时间点读取文件，不会因备份耗时十几秒而
分别读到十几个时间点。但 Minecraft 未作为 VSS Writer 主动执行 /save-all flush，
所以这不是严格的 application-consistent 快照，而是"文件系统时间点快照 /
crash-consistent backup"。它不保证保存所有仍留在 Minecraft 内存、尚未写盘的数据。
因此本程序会保留多个历史快照，而不是只保留最新一份。

系统要求
--------
- Windows 10/11 x64
- 程序启动时会请求管理员权限（Windows VSS 需要），仅弹一次 UAC。
- 需要 .NET 8 运行时（若以 self-contained 发布则自带）。

目录结构
--------
    HardcoreRollback.exe        主程序
    tools/restic.exe            restic 备份引擎（随程序提供）
    THIRD_PARTY_NOTICES.txt     第三方组件声明
    README.txt                  本文件

使用
----
1. 启动程序（UAC 授权）。
2. 点击"选择世界"，选择世界目录（需包含 level.dat）。
3. 程序会在 saves 的同级目录自动创建 saves_backup 备份文件夹（每个世界一个独立的 restic repository），并开始定时备份（默认每 3 分钟）。
4. 点击"查看历史 / 回档"选择要恢复的快照，按提示二次确认。
5. 恢复前请先退回 Minecraft 标题界面（程序会检测 session.lock）。
6. 可在主界面设置"最多保留备份数"和"最大存储空间（GB）"（0 表示不限）。超出任一限制时，程序会自动删除最早的备份（restic forget + prune）来腾出空间。

应用数据存放位置：%LOCALAPPDATA%\HardcoreRollback\（配置、历史、日志、密钥）。
repository 密码用 Windows DPAPI 保护，绝不写入命令行或日志。

restic 备份密钥导出
-------------------
如果需要在其它机器或工具上打开备份，可在程序的密钥管理界面导出明文 recovery key。
请妥善保存；遗失密码将无法恢复备份。

# HardcoreRollback

> 一个完全运行在 Minecraft 进程之外的 **Windows 桌面回档工具**：用 [restic](https://github.com/restic/restic) + Windows VSS，为 Minecraft Java 版世界做高频备份与安全回滚。代码由 Claude Code 完成。

[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](LICENSE)

适用于 Minecraft 极限模式或普通单人世界：每隔几分钟自动备份，玩家死亡后回退到死亡前的快照，且**绝不因工具自身 bug 损坏你唯一的存档**。

---

## 特性

- 不依赖 Forge / Fabric / NeoForge / Quilt，不注入 Minecraft 进程，不解析 NBT / MCA / level.dat 等存档格式。
- 只把世界当作"游戏运行期间持续变化的普通文件夹"。
- 备份引擎固定为 restic：增量、去重、压缩、加密（每世界一个独立 repository）。
- 使用 restic `--use-fs-snapshot`（Windows VSS）做文件系统时间点快照，世界开着也能备份。
- 数据安全优先的恢复流程：**先恢复到 staging 验证 → 再安全替换原目录 → 原目录保留为 rollback-old 可反向恢复**。
- GUI 可设置：自动备份间隔、最多保留备份数、最大存储空间（超出自动删除最早的备份）。

## 核心安全保证

1. 备份世界时**必须**使用 `--use-fs-snapshot`；VSS 失败时**不会**静默退化成普通文件复制。
2. **绝不**直接恢复/覆盖一个正在被 Minecraft 加载的世界（恢复前检测 `session.lock` 独占状态）。
3. 恢复**先到 staging 目录**，验证（`level.dat` 存在、非空）通过后才动原世界。
4. 原世界**先改名为 rollback-old**，而不是删除；新目录切换失败时自动尝试回滚。
5. 只有 restic `exit code == 0` 且拿到合法 snapshot ID 才会更新"最后安全快照"；`exit code 3`（部分文件未读）一律标记为"不完整"，绝不当作安全点。

## 环境要求

- Windows 10 / 11 x64
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)（构建时需要）
- [restic](https://github.com/restic/restic/releases)（`tools/restic.exe`，见 [tools/README.txt](tools/README.txt)）
- 程序启动时请求管理员权限（Windows VSS 需要），仅弹一次 UAC。

## 快速开始

1. 下载 restic Windows amd64 版，解压出 `restic.exe` 放到 `tools/restic.exe`（或设置环境变量 `RESTIC_PATH`）。
2. 构建并运行：

```bash
dotnet build HardcoreRollback.sln
dotnet run --project src/HardcoreRollback.App
```

3. 点击"选择世界"，选择世界目录（需包含 `level.dat`）。程序会在 `saves` 的同级目录自动创建 `saves_backup` 备份文件夹。
4. 默认每 3 分钟自动备份。死亡后退出世界，在"查看历史 / 回档"里选死亡前的快照即可回滚。

## 发布（生成自包含可执行文件）

```bash
dotnet publish src/HardcoreRollback.App -c Release -r win-x64 --self-contained true -o publish
cp tools/restic.exe publish/tools/restic.exe
cp README.txt THIRD_PARTY_NOTICES.txt publish/
```

发布产物结构：

```
HardcoreRollback/
  HardcoreRollback.exe        主程序（requireAdministrator）
  HardcoreRollback.dll / 运行时
  tools/restic.exe            restic 备份引擎
  README.txt                  用户说明
  THIRD_PARTY_NOTICES.txt     第三方组件声明
```

## 测试

```bash
dotnet test HardcoreRollback.sln
```

- 单元测试：路径父子关系、restic JSON 解析、exit code 分类、retention 调度、`session.lock` 检测、历史合并等。
- 恢复故障注入测试：模拟 restore 失败 / 目录改名失败 / 回滚失败，验证原世界始终不被破坏。
- 真实 restic 集成测试（备份→改文件→备份→恢复→校验 SHA-256）需要**管理员权限**（VSS 需要）；非管理员环境下会自动跳过。

## 架构

三项目结构，业务逻辑全部在 `HardcoreRollback.Core`，UI 只是薄薄的 MVVM 壳：

```
src/
  HardcoreRollback.Core/     Models / Services / State（restic 封装、恢复状态机、调度器、密钥管理）
  HardcoreRollback.App/      WPF 界面（ViewModels / Views）
  HardcoreRollback.Tests/    Unit / Integration
```

关键不变量：所有 restic 调用都经过 `ResticProcessRunner`（`ArgumentList`、异步流读取、取消支持）；`ResticService` 是唯一知道 restic 命令行细节的层；每个世界用 `SemaphoreSlim(1,1)` 串行化所有写操作；repository 密码用 Windows DPAPI 保护、经 `RESTIC_PASSWORD_FILE` 环境变量传入、绝不写入命令行或日志。

## 目录结构

```
HardcoreRollback/
  LICENSE                       MIT 许可证
  README.md                     本文件（GitHub 项目主页）
  HardcoreRollback.sln          解决方案
  CLAUDE.md                     面向 Claude Code 的仓库说明
  src/                          源代码
  tools/                        restic 下载说明（restic.exe 不随 git 提交）
  THIRD_PARTY_NOTICES.txt       第三方组件声明
```

## 许可证

[MIT](LICENSE)。restic 及其它第三方组件按其各自许可证授权，见 [THIRD_PARTY_NOTICES.txt](THIRD_PARTY_NOTICES.txt)。

## 免责声明

VSS 提供的是"文件系统时间点快照 / crash-consistent backup"，**不是**严格的 application-consistent 快照——它不保证保存所有仍留在 Minecraft 内存、尚未写盘的数据。请保持多个历史快照，不要把最新一份当作唯一备份。

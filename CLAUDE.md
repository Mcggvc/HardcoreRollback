# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## What this is

HardcoreRollback is a **data-safety-critical** Windows desktop app for backing up Minecraft Java Edition worlds and rolling them back after death. It runs entirely **outside** the Minecraft process: it treats a world as "a folder that changes while the game runs," drives the `restic` binary as a subprocess (with `--use-fs-snapshot` → Windows VSS), and never parses NBT/MCA, never injects into the JVM, and never depends on Forge/Fabric/NeoForge.

**The #1 invariant, in priority order:** 不损坏原世界 > 能恢复旧世界 > 备份完整性 > 自动化程度 > 速度 > UI 美观. When any requirement is ambiguous, choose the behavior that protects the user's only copy of their world.

The authoritative spec is `HardcoreRollback_REQUIREMENTS.md` (37 sections). **Read it completely before making changes.** The 21 hard safety rules are in §32; the final restore state machine (§15) is the most important logic in the project and must not be "simplified."

> Note: `HardcoreRollback_REQUIREMENTS.md`, `IMPLEMENTATION_CHECKLIST.md`, and `PROGRESS.md` are development-process docs kept **local-only** (git-ignored, not committed to the public repo). They may not exist in a fresh clone.

## Commands

```bash
# Build everything (requires .NET 8 SDK)
dotnet build HardcoreRollback.sln

# Run all tests (requires .NET 8 SDK + restic.exe on PATH or in src/HardcoreRollback.Tests/tools/)
dotnet test HardcoreRollback.sln

# Run a single test class / test
dotnet test src/HardcoreRollback.Tests --filter "FullyQualifiedName~PathUtilsTests"
dotnet test src/HardcoreRollback.Tests --filter "FullyQualifiedName~ResticIntegrationTests"

# Publish self-contained win-x64 (restic must be copied to publish/tools/restic.exe)
dotnet publish src/HardcoreRollback.App -c Release -r win-x64 --self-contained true
```

.NET 8 SDK is **not yet installed** in this environment (only a .NET 7 runtime exists) and `restic` is **not** installed. Install: `winget install Microsoft.DotNet.SDK.8`, and download restic from https://github.com/restic/restic/releases into `tools/restic.exe`.

## Architecture

Three projects under `src/`:

- **`HardcoreRollback.Core`** (class library, `net8.0-windows`) — all business logic. Models in `Models/`, services in `Services/`, per-profile concurrency in `State/`. No WPF references.
- **`HardcoreRollback.App`** (WPF, `net8.0-windows`) — thin MVVM UI over Core. `ViewModels/` + `Views/`. App manifest requests `requireAdministrator` (VSS needs it). Single-instance via a named `Mutex`.
- **`HardcoreRollback.Tests`** (xUnit) — `Unit/` + `Integration/`. Integration tests need a real `restic.exe`; they locate it via `RESTIC_PATH` env var or a `tools/restic.exe`, and `Skip` when absent.

Key architectural rules that require reading multiple files to see:

- **Every restic invocation goes through `ResticProcessRunner`** (§8). Nothing else may call `Process.Start` for restic. It always uses `ProcessStartInfo.ArgumentList` (never hand-built quoted command strings), redirects stdout/stderr, and returns a `ResticResult`. The repository password is passed via the `RESTIC_PASSWORD_FILE` env var pointing at a temp file (`SecretService`), never on the command line or in logs.
- **`ResticService` is the only layer that knows restic CLI details** (§27). ViewModels never build restic args. All restic calls are `async`; the UI thread is never blocked (§25).
- **One world = one restic repository.** `WorldProfile.Id` is a program-generated GUID, never the folder name. `RepositoryPath` must not be inside `WorldPath` and vice versa (`PathUtils.IsSubPathOf`, case-insensitive, boundary-safe — `C:\World` vs `C:\World2` must not be confused).
- **Backup success is exit-code-0 + snapshot ID only** (§12, §24). `LastSafeSnapshotId` is never cleared by a failed operation. restic exit code 3 = "Incomplete", never Safe. Unknown non-zero exit = failed.
- **Restore never touches the live world directly** (§15). The only allowed path is: restore to a staging dir in the world's parent (same volume) → validate (`level.dat` present, non-empty) → `Directory.Move(Original, Old)` → `Directory.Move(Staged, Original)` → on failure roll back `Old`→`Original`. `Old` is never auto-deleted. `session.lock` is re-checked (exclusive-open attempt) immediately before the rename, and restore is refused if the world is loaded.
- **Concurrency** (§11, §19): each `WorldProfile` is guarded by a `SemaphoreSlim(1,1)` in `WorldOperationState`; backup/forget/prune/check/restore all serialize through it. `BackupScheduler` never launches a second backup while one is running — it collapses to at most one pending request, and does not "catch up" missed backups after sleep.
- **Maintenance cadence** (§17): backup is high-frequency (default 3 min); `forget` ~6 h; `prune` ≤ once/day; `check` ~weekly. Never `prune` after every backup.

## Development protocol (§34)

- Work phase-by-phase (the doc's §33 sequence). Re-read the relevant spec sections before each phase; don't re-implement an existing service.
- After each phase run `dotnet build` and `dotnet test`. Do **not** delete or weaken tests to make them pass; do **not** leave TODOs as "done".
- When restic/Windows filesystem behavior is uncertain, write a minimal integration test to measure it — never rely on memory (esp. `RestoredPayloadLocator`, `session.lock` exclusive-open, `Directory.Move` failure modes).
- Record each phase in `PROGRESS.md` (done / test results / open issues / next). Map the 21 safety rules to code+tests in `IMPLEMENTATION_CHECKLIST.md`.
- Treat any uncertain state as **unsafe**. Never add a silent "just `Directory.Copy`" fallback. Never implement the explicitly-banned behaviors in §2.

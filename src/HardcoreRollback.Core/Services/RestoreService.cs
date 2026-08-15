using System.IO;
using HardcoreRollback.Core.Models;
using HardcoreRollback.Core.State;

namespace HardcoreRollback.Core.Services;

/// <summary>
/// The safe-restore state machine (§15). The ONLY allowed sequence is:
///   restore to staging → validate → re-check lock → rename Original→Old → rename Staged→Original.
/// It never restores directly into the live world, never deletes the world first, and never
/// overwrites files in place. On any failure the original is left untouched, and <c>Old</c> is
/// never auto-deleted. Once the directory switch begins the operation is not cancellable.
/// </summary>
public sealed class RestoreService
{
    private readonly IResticOperations _restic;
    private readonly WorldLockDetector _lockDetector;
    private readonly IDirectoryMover _mover;
    private readonly WorldOperationStateRegistry _registry;

    public RestoreService(
        IResticOperations restic,
        WorldOperationStateRegistry registry,
        WorldLockDetector? lockDetector = null,
        IDirectoryMover? mover = null)
    {
        _restic = restic;
        _registry = registry;
        _lockDetector = lockDetector ?? new WorldLockDetector();
        _mover = mover ?? new SystemDirectoryMover();
    }

    private const string RollbackOldPrefix = "rollback-old-";

    public async Task<RestoreResult> RestoreAsync(
        WorldProfile profile,
        string snapshotId,
        IProgress<string>? progress,
        CancellationToken ct)
    {
        // Resolve the SAME per-world state the backup scheduler uses, so restore is fully
        // mutually exclusive with backup/forget/prune/check.
        var state = _registry.Get(profile.Id);
        using var lease = await state.AcquireAsync(OperationState.Restoring, ct).ConfigureAwait(false);

        var worldPath = PathUtils.Normalize(profile.WorldPath);
        var worldName = new DirectoryInfo(worldPath).Name;
        var parent = Path.GetDirectoryName(worldPath)
            ?? throw new InvalidOperationException("世界目录没有父目录。");

        void Report(string msg) { progress?.Report(msg); AppLogger.Info($"restore [{profile.Id:N}] {msg}"); }
        RestoreResult Fail(string message)
        {
            AppLogger.Error($"restore [{profile.Id:N}] {message}");
            state.SetError(message);
            return new RestoreResult { Success = false, ErrorMessage = message };
        }

        // 1. World must exist.
        if (!_mover.DirectoryExists(worldPath))
            return Fail("世界目录不存在，无法恢复。");

        // 2. Refuse while the world is (or may be) loaded.
        var lockState = _lockDetector.Detect(worldPath);
        if (lockState != WorldLockDetector.WorldState.Unlocked)
            return Fail("世界仍可能被 Minecraft 加载，请先退回标题界面后重试。");

        // 3. Snapshot must exist and be readable.
        Report("检查快照…");
        if (!await _restic.SnapshotExistsAsync(profile, snapshotId, ct).ConfigureAwait(false))
            return Fail($"快照 {snapshotId} 不存在或无法读取。");

        // 4. Estimate restore size.
        var size = await _restic.GetRestoreSizeAsync(profile, snapshotId, ct).ConfigureAwait(false) ?? 0L;

        // 5. Enforce free-space floor.
        var shortBy = DiskSpaceService.CheckRestoreSpace(worldPath, size);
        if (shortBy is not null)
        {
            var gb = size / (double)DiskSpaceService.OneGiB;
            return Fail($"磁盘空间不足（预计恢复约 {gb:0.0} GiB），已阻止恢复以保护原世界。");
        }

        // 6. Staging on the same volume as the world (its parent).
        var stagingRoot = Path.Combine(parent, $".{worldName}.restore-{Guid.NewGuid():N}");
        _mover.CreateDirectory(stagingRoot);

        // 7. Phase 1 — restore into staging (cancellable).
        Report("恢复到 staging…");
        ResticResult restoreResult;
        try
        {
            restoreResult = await _restic.RestoreToTargetAsync(profile, snapshotId, stagingRoot, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            _mover.TryDeleteDirectory(stagingRoot);
            state.SetError("恢复已取消。");
            return new RestoreResult { Success = false, ErrorMessage = "恢复已取消。", StagingPath = stagingRoot, WasCancelled = true };
        }

        if (!restoreResult.Succeeded)
        {
            // Original untouched; keep staging for diagnosis.
            return Fail($"restic restore 失败：{restoreResult.ExitCodeDescription}（原世界未动）。");
        }

        // 8. Locate the payload root.
        var staged = RestoredPayloadLocator.Locate(stagingRoot, worldName);
        if (staged is null)
            return Fail($"staging 结构不符合预期，恢复立即终止（原世界未动）。staging={stagingRoot}");

        // 9. Validate staging before touching the original.
        if (!_mover.DirectoryExists(staged))
            return Fail("staging 校验失败：payload 根目录不存在（原世界未动）。");
        if (!_mover.FileExists(Path.Combine(staged, "level.dat")))
            return Fail("staging 校验失败：缺少 level.dat（原世界未动）。");
        if (_mover.GetFileSystemEntries(staged).Length == 0)
            return Fail("staging 校验失败：恢复结果为空（原世界未动）。");

        // 10. Double-check session.lock right before touching the original.
        if (_lockDetector.Detect(worldPath) != WorldLockDetector.WorldState.Unlocked)
            return Fail("切换前检测到世界被重新打开，已中止替换（原世界未动）。");

        // ------------------------------------------------------------------
        // Phase 2 — directory switch. NOT cancellable from here on.
        // ------------------------------------------------------------------
        // rollback-old lives in the backup folder (next to the repository), NOT inside the saves
        // folder, so Minecraft's world list is not polluted with leftover copies.
        var repoParent = Path.GetDirectoryName(PathUtils.Normalize(profile.RepositoryPath))
            ?? throw new InvalidOperationException("无法确定 repository 的父目录。");
        var oldPath = Path.Combine(repoParent, $"{RollbackOldPrefix}{DateTimeOffset.UtcNow:yyyyMMddHHmmss}-{Guid.NewGuid():N}");
        Report("切换世界目录（此阶段不可取消）…");

        // B. Original -> Old
        try
        {
            _mover.Move(worldPath, oldPath);
            AppLogger.Info($"restore [{profile.Id:N}] Original->Old: {worldPath} -> {oldPath}");
        }
        catch (Exception ex)
        {
            AppLogger.Error($"restore [{profile.Id:N}] Original->Old 失败，已停止且未删除任何内容。", ex);
            return Fail("重命名原世界目录失败，恢复已中止（原世界未动）。");
        }

        // C. Staged -> Original
        try
        {
            _mover.Move(staged, worldPath);
            AppLogger.Info($"restore [{profile.Id:N}] Staged->Original: {staged} -> {worldPath}");
        }
        catch (Exception ex)
        {
            AppLogger.Error($"restore [{profile.Id:N}] Staged->Original 失败，尝试回滚 Old->Original。", ex);
            bool rolledBack = false;
            try
            {
                _mover.Move(oldPath, worldPath);
                rolledBack = true;
                AppLogger.Info($"restore [{profile.Id:N}] 已回滚 Old->Original。");
            }
            catch (Exception rbEx)
            {
                AppLogger.Error($"restore [{profile.Id:N}] 回滚 Old->Original 也失败。严重错误，绝不删除 Old。", rbEx);
            }

            state.SetError(rolledBack ? "切换新世界失败，已自动恢复原世界。" : "切换新世界失败且自动恢复失败。");
            return new RestoreResult
            {
                Success = false,
                ErrorMessage = rolledBack
                    ? "切换新世界失败，已自动恢复原世界。"
                    : $"切换新世界失败，且自动恢复也失败。原世界安全副本保留在：{oldPath}",
                OldPath = oldPath,
                StagingPath = stagingRoot,
                RolledBack = rolledBack,
            };
        }

        // Success — Old is deliberately NOT deleted. Clean up the now-empty staging parent (best effort).
        _mover.TryDeleteDirectory(stagingRoot);
        Report($"恢复成功，原世界安全副本保留在 {oldPath}");
        return new RestoreResult { Success = true, OldPath = oldPath, RestoredPath = worldPath };
    }

    /// <summary>
    /// Startup recovery scan (§22). Detects orphaned staging directories in the world's parent and
    /// orphaned rollback-old directories in the backup folder (next to the repository), without
    /// deleting anything, and reports the severity + suggested action.
    /// </summary>
    public StartupRecoveryReport ScanStartupState(WorldProfile profile)
    {
        var worldPath = PathUtils.Normalize(profile.WorldPath);
        var parent = Path.GetDirectoryName(worldPath)
            ?? throw new InvalidOperationException("世界目录没有父目录。");
        var worldName = new DirectoryInfo(worldPath).Name;

        var stagingPrefix = $".{worldName}.restore-";

        // staging is still in the world's parent (saves); rollback-old is now in the backup folder.
        var stagings = GetDirsWithPrefix(parent, stagingPrefix);

        var repoParent = Path.GetDirectoryName(PathUtils.Normalize(profile.RepositoryPath));
        var rollbackOlds = repoParent is null
            ? new List<string>()
            : GetDirsWithPrefix(repoParent, RollbackOldPrefix);

        var originalExists = _mover.DirectoryExists(worldPath);

        var report = new StartupRecoveryReport
        {
            OriginalExists = originalExists,
            RollbackOldPaths = rollbackOlds,
            StagingPaths = stagings,
        };

        if (!originalExists && rollbackOlds.Count > 0)
        {
            // Case B — high risk.
            report.Severity = StartupSeverity.Danger;
            report.Message = "世界目录缺失但存在 rollback-old 安全副本。已禁止自动备份，请立即将 rollback-old 恢复为原世界。";
            report.SuggestedAction = "RecoverRollbackOld";
        }
        else if (originalExists && rollbackOlds.Count > 0)
        {
            // Case A.
            report.Severity = StartupSeverity.Info;
            report.Message = "存在上一次回档前的安全副本（rollback-old），可稍后手动清理。";
            report.SuggestedAction = "CleanupRollbackOld";
        }
        else if (originalExists && stagings.Count > 0)
        {
            // Case C.
            report.Severity = StartupSeverity.Info;
            report.Message = "存在残留的 staging 目录（此前恢复可能被取消或中断），原世界安全。";
            report.SuggestedAction = "CleanupStaging";
        }
        else
        {
            report.Severity = StartupSeverity.None;
            report.Message = string.Empty;
            report.SuggestedAction = null;
        }

        return report;
    }

    private static List<string> GetDirsWithPrefix(string directory, string prefix)
    {
        string[] all;
        try { all = Directory.GetDirectories(directory); }
        catch { return new List<string>(); }

        return all
            .Where(d => Path.GetFileName(d).StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    /// <summary>Recover a rollback-old directory back into the original world path (Case B repair, user-confirmed).</summary>
    public void RecoverRollbackOld(string rollbackOldPath, string worldPath)
    {
        _mover.Move(rollbackOldPath, worldPath);
        AppLogger.Info($"已把 rollback-old 恢复为原世界：{rollbackOldPath} -> {worldPath}");
    }

    /// <summary>Delete a rollback-old directory (user-confirmed).</summary>
    public void DeleteRollbackOld(string rollbackOldPath) => _mover.DeleteDirectory(rollbackOldPath, recursive: true);
}

public sealed class RestoreResult
{
    public bool Success { get; init; }
    public string? ErrorMessage { get; init; }
    public string? OldPath { get; init; }
    public string? StagingPath { get; init; }
    public string? RestoredPath { get; init; }
    public bool RolledBack { get; init; }
    public bool WasCancelled { get; init; }
}

public sealed class StartupRecoveryReport
{
    public bool OriginalExists { get; init; }
    public IReadOnlyList<string> RollbackOldPaths { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> StagingPaths { get; init; } = Array.Empty<string>();
    public StartupSeverity Severity { get; set; }
    public string Message { get; set; } = string.Empty;
    public string? SuggestedAction { get; set; }
}

public enum StartupSeverity
{
    None,
    Info,
    Danger,
}

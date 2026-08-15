using HardcoreRollback.Core.Models;

namespace HardcoreRollback.Core.Services;

/// <summary>
/// Forget / prune / check scheduling and execution. Cadence is conservative (§17): forget ~6 h,
/// prune ≤ once/day, check ~7 days. Prune is never run after every backup.
/// </summary>
public sealed class RetentionService
{
    private readonly ResticService _restic;

    public RetentionService(ResticService restic) => _restic = restic;

    public TimeSpan ForgetInterval { get; set; } = TimeSpan.FromHours(6);
    public TimeSpan PruneInterval { get; set; } = TimeSpan.FromDays(1);
    public TimeSpan CheckInterval { get; set; } = TimeSpan.FromDays(7);

    /// <summary>Pure due-check (unit-testable). A null last-run counts as due (runs once, then resets).</summary>
    public static bool IsDue(DateTimeOffset nowUtc, DateTimeOffset? lastRunUtc, TimeSpan interval)
        => !lastRunUtc.HasValue || nowUtc - lastRunUtc.Value >= interval;

    public Task<ResticResult> ForgetAsync(WorldProfile profile, CancellationToken ct = default) =>
        _restic.ApplyRetentionAsync(profile, ct);

    public Task<ResticResult> PruneAsync(WorldProfile profile, CancellationToken ct = default) =>
        _restic.PruneAsync(profile, ct);

    public Task<ResticResult> CheckAsync(WorldProfile profile, CancellationToken ct = default) =>
        _restic.CheckAsync(profile, ct);

    /// <summary>
    /// Enforce the user-configured retention limits. When the snapshot count exceeds
    /// <see cref="Models.WorldProfile.MaxSnapshotCount"/> or the repository size exceeds
    /// <see cref="Models.WorldProfile.MaxRepositorySizeBytes"/>, the oldest snapshots are
    /// forgotten (and, for the size cap, pruned) until the limit is met. Never deletes below
    /// one snapshot. Caller is responsible for holding the per-world operation lock.
    /// </summary>
    public async Task EnforceUserLimitsAsync(WorldProfile profile, CancellationToken ct = default)
    {
        if (profile.MaxSnapshotCount > 0)
        {
            try
            {
                await _restic.ForgetByKeepLastAsync(profile, profile.MaxSnapshotCount, ct).ConfigureAwait(false);
                AppLogger.Info($"retention [{profile.Id:N}] 已按 keep-last {profile.MaxSnapshotCount} 清理快照。");
            }
            catch (Exception ex) { AppLogger.Warn($"retention [{profile.Id:N}] keep-last 清理失败：{ex.Message}"); }
        }

        if (profile.MaxRepositorySizeBytes > 0)
        {
            await EnforceSpaceLimitAsync(profile, ct).ConfigureAwait(false);
        }
    }

    private async Task EnforceSpaceLimitAsync(WorldProfile profile, CancellationToken ct)
    {
        const int MaxIterations = 5;

        for (int i = 0; i < MaxIterations; i++)
        {
            var size = DiskSpaceService.GetDirectorySize(profile.RepositoryPath);
            if (size <= profile.MaxRepositorySizeBytes) return;

            var count = await _restic.GetSnapshotCountAsync(profile, ct).ConfigureAwait(false);
            if (count <= 1) return; // never delete the only remaining snapshot

            var keepLast = Math.Max(1, count - 1);
            await _restic.ForgetByKeepLastAsync(profile, keepLast, ct).ConfigureAwait(false);
            await _restic.PruneAsync(profile, ct).ConfigureAwait(false);

            AppLogger.Info($"retention [{profile.Id:N}] 空间超限（{size / (1024L * 1024L)} MiB），已 forget+prune 到 keep-last {keepLast}。");
        }
    }
}

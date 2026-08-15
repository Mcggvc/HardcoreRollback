using HardcoreRollback.Core.Models;

namespace HardcoreRollback.Core.Services;

/// <summary>
/// The subset of restic operations the restore flow needs, extracted as an interface so the
/// restore state machine can be tested with a fake backend (failure injection, §29.4) without a
/// real restic repository.
/// </summary>
public interface IResticOperations
{
    Task<bool> SnapshotExistsAsync(WorldProfile profile, string snapshotId, CancellationToken ct = default);

    Task<long?> GetRestoreSizeAsync(WorldProfile profile, string snapshotId, CancellationToken ct = default);

    Task<ResticResult> RestoreToTargetAsync(WorldProfile profile, string snapshotId, string target, CancellationToken ct = default);
}

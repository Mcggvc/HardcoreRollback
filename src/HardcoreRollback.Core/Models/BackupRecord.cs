namespace HardcoreRollback.Core.Models;

/// <summary>
/// One local history JSONL record. Written on every backup attempt, success or failure.
/// This is GUI metadata only — it is NOT the source of truth for restorable snapshots
/// (that is the restic repository itself, rediscoverable via <c>restic snapshots --json</c>).
/// </summary>
public sealed class BackupRecord
{
    public Guid OperationId { get; set; } = Guid.NewGuid();

    public Guid WorldId { get; set; }

    public BackupTrigger Trigger { get; set; }

    public DateTimeOffset StartedAtUtc { get; set; }

    public DateTimeOffset FinishedAtUtc { get; set; }

    public BackupOutcome Result { get; set; }

    public int ResticExitCode { get; set; }

    public string? SnapshotId { get; set; }

    public string? ErrorSummary { get; set; }
}

public enum BackupTrigger
{
    Auto,
    Manual,
}

public enum BackupOutcome
{
    Safe,
    Failed,
    Incomplete,
    Cancelled,
}

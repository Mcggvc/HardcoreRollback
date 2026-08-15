namespace HardcoreRollback.Core.Models;

/// <summary>
/// A managed Minecraft world. <see cref="Id"/> is a program-generated GUID and is the
/// only stable identity — never the folder name (two worlds may share a name, and the
/// folder may be renamed).
/// </summary>
public sealed class WorldProfile
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Absolute path to the world folder (e.g. ...\saves\Hardcore).</summary>
    public string WorldPath { get; set; } = string.Empty;

    /// <summary>Absolute path to the per-world restic repository (never inside WorldPath).</summary>
    public string RepositoryPath { get; set; } = string.Empty;

    public bool Enabled { get; set; } = true;

    public int BackupIntervalMinutes { get; set; } = 3;

    /// <summary>Most recent snapshot ID verified Safe. Nullable; never cleared by a failed backup.</summary>
    public string? LastSafeSnapshotId { get; set; }

    /// <summary>UTC time of the most recent Safe snapshot. Nullable.</summary>
    public DateTimeOffset? LastSafeSnapshotTime { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>True once a repository has been initialized and verified for this profile.</summary>
    public bool RepositoryInitialized { get; set; }

    // Maintenance bookkeeping (UTC). Persisted so forget/prune/check cadence survives restarts
    // and missed jobs run at most once on next launch (§17).

    public DateTimeOffset? LastForgetUtc { get; set; }
    public DateTimeOffset? LastPruneUtc { get; set; }
    public DateTimeOffset? LastCheckUtc { get; set; }

    // User-configurable retention limits (0 = unlimited).

    /// <summary>Max number of snapshots to keep. 0 = unlimited.</summary>
    public int MaxSnapshotCount { get; set; }

    /// <summary>Max repository size in bytes. 0 = unlimited.</summary>
    public long MaxRepositorySizeBytes { get; set; }
}

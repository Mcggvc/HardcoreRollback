namespace HardcoreRollback.Core.Models;

/// <summary>
/// A snapshot discovered from <c>restic snapshots --json</c>, merged with local history metadata.
/// </summary>
public sealed class SnapshotInfo
{
    public string Id { get; set; } = string.Empty;

    /// <summary>First 8–12 chars of the snapshot id, for display.</summary>
    public string ShortId => Id.Length >= 8 ? Id[..8] : Id;

    public DateTimeOffset Time { get; set; }

    public IReadOnlyList<string> Paths { get; set; } = Array.Empty<string>();

    public IReadOnlyList<string> Tags { get; set; } = Array.Empty<string>();

    /// <summary>Safe / Incomplete / Unknown — see <see cref="Models.SnapshotSafety"/>.</summary>
    public SnapshotSafety Safety { get; set; } = SnapshotSafety.Unknown;

    /// <summary>"auto" / "manual" / null when tags do not carry a trigger.</summary>
    public string? Trigger => Tags.FirstOrDefault(t => t.StartsWith("trigger:", StringComparison.Ordinal));

    public bool FromLocalHistory { get; set; }
}

public enum SnapshotSafety
{
    /// <summary>Exit code 0 + a valid snapshot id recorded locally.</summary>
    Safe,

    /// <summary>Known to be partial (e.g. restic exit code 3). Never restorable as a safe point.</summary>
    Incomplete,

    /// <summary>Present in restic but not confirmed by local history metadata.</summary>
    Unknown,
}

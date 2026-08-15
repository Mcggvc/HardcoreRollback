using System.Text.Json;
using HardcoreRollback.Core.Models;

namespace HardcoreRollback.Core.Services;

/// <summary>
/// Parsing of restic <c>--json</c> output. Deliberately tolerant: restic may interleave
/// non-JSON lines, and message shapes may change across versions, so every accessor is defensive.
/// </summary>
public static class ResticJson
{
    private const string MessageTypeKey = "message_type";
    private const string SummaryType = "summary";

    /// <summary>
    /// Extract the final snapshot id from a <c>restic backup --json</c> result's summary message.
    /// Returns null when no summary with a non-empty snapshot_id is present.
    /// </summary>
    public static string? TryGetSnapshotId(ResticResult result)
    {
        // The summary is the last message of type "summary"; scan in reverse.
        for (int i = result.ParsedJsonMessages.Count - 1; i >= 0; i--)
        {
            var msg = result.ParsedJsonMessages[i];
            if (msg.ValueKind != JsonValueKind.Object) continue;
            if (!msg.TryGetProperty(MessageTypeKey, out var type) || type.GetString() != SummaryType) continue;
            if (msg.TryGetProperty("snapshot_id", out var id) &&
                id.ValueKind == JsonValueKind.String &&
                !string.IsNullOrWhiteSpace(id.GetString()))
            {
                return id.GetString();
            }
        }

        return null;
    }

    /// <summary>Parse a <c>restic snapshots --json</c> array into <see cref="SnapshotInfo"/> objects.</summary>
    public static IReadOnlyList<SnapshotInfo> ParseSnapshots(ResticResult result)
    {
        var snapshots = new List<SnapshotInfo>();

        foreach (var msg in result.ParsedJsonMessages)
        {
            if (msg.ValueKind != JsonValueKind.Array) continue;

            foreach (var item in msg.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) continue;

                var snap = new SnapshotInfo();

                if (item.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String)
                    snap.Id = id.GetString() ?? string.Empty;

                if (item.TryGetProperty("time", out var time) && time.ValueKind == JsonValueKind.String)
                {
                    if (DateTimeOffset.TryParse(time.GetString(), out var t))
                        snap.Time = t;
                }

                if (item.TryGetProperty("paths", out var paths) && paths.ValueKind == JsonValueKind.Array)
                    snap.Paths = paths.EnumerateArray()
                        .Where(p => p.ValueKind == JsonValueKind.String)
                        .Select(p => p.GetString()!)
                        .ToArray();

                if (item.TryGetProperty("tags", out var tags) && tags.ValueKind == JsonValueKind.Array)
                    snap.Tags = tags.EnumerateArray()
                        .Where(p => p.ValueKind == JsonValueKind.String)
                        .Select(p => p.GetString()!)
                        .ToArray();

                if (snap.Id.Length > 0)
                    snapshots.Add(snap);
            }
        }

        return snapshots;
    }
}

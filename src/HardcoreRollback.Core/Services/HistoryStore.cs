using System.Text.Json;
using HardcoreRollback.Core.Models;

namespace HardcoreRollback.Core.Services;

/// <summary>
/// Appends local backup records to a per-world JSONL file. One record per line + flush keeps a
/// single corrupt line from destroying the whole history. History is GUI metadata only — deleting
/// it must never make a snapshot unrecoverable.
/// </summary>
public sealed class HistoryStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public async Task AppendAsync(BackupRecord record, CancellationToken ct = default)
    {
        AppPaths.EnsureCreated();
        var line = JsonSerializer.Serialize(record, JsonOptions) + Environment.NewLine;
        var path = AppPaths.HistoryFileFor(record.WorldId);

        await File.AppendAllTextAsync(path, line, ct).ConfigureAwait(false);
    }

    public IReadOnlyList<BackupRecord> Load(Guid worldId)
    {
        var path = AppPaths.HistoryFileFor(worldId);
        if (!File.Exists(path)) return Array.Empty<BackupRecord>();

        var records = new List<BackupRecord>();
        foreach (var line in File.ReadLines(path))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            try
            {
                var rec = JsonSerializer.Deserialize<BackupRecord>(line, JsonOptions);
                if (rec is not null) records.Add(rec);
            }
            catch (JsonException)
            {
                // Skip a single corrupt line; do not discard the rest.
            }
        }

        return records;
    }
}

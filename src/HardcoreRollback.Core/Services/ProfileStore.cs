using System.Text.Json;
using HardcoreRollback.Core.Models;

namespace HardcoreRollback.Core.Services;

/// <summary>
/// Loads and saves the world profile list from <c>worlds.json</c>. Writes are atomic
/// (write-temp-then-replace) so a crash mid-write cannot corrupt the profile list.
/// </summary>
public sealed class ProfileStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<List<WorldProfile>> LoadAsync(CancellationToken ct = default)
    {
        var path = AppPaths.WorldsFile;
        if (!File.Exists(path)) return new List<WorldProfile>();

        var json = await File.ReadAllTextAsync(path, ct).ConfigureAwait(false);
        try
        {
            return JsonSerializer.Deserialize<List<WorldProfile>>(json, JsonOptions) ?? new List<WorldProfile>();
        }
        catch (JsonException ex)
        {
            AppLogger.Error($"worlds.json 解析失败，返回空列表。", ex);
            return new List<WorldProfile>();
        }
    }

    public async Task SaveAsync(IReadOnlyList<WorldProfile> profiles, CancellationToken ct = default)
    {
        AppPaths.EnsureCreated();
        var path = AppPaths.WorldsFile;
        var json = JsonSerializer.Serialize(profiles, JsonOptions);
        var tmp = path + ".tmp";

        await File.WriteAllTextAsync(tmp, json, ct).ConfigureAwait(false);
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>Thread-safe upsert of a single profile within the persisted list.</summary>
    public async Task SaveOneAsync(WorldProfile profile, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var profiles = await LoadAsync(ct).ConfigureAwait(false);
            var idx = profiles.FindIndex(p => p.Id == profile.Id);
            if (idx >= 0) profiles[idx] = profile;
            else profiles.Add(profile);
            await SaveAsync(profiles, ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }
}

using HardcoreRollback.Core.Models;

namespace HardcoreRollback.Core.Services;

/// <summary>
/// The only class that knows restic command-line details. Every restic operation for a world goes
/// through <see cref="ResticProcessRunner"/>, with the repository supplied via <c>-r</c> and the
/// password via the <c>RESTIC_PASSWORD_FILE</c> environment variable (never on the command line).
/// ViewModels never build restic arguments.
/// </summary>
public sealed class ResticService : IResticOperations
{
    private readonly ResticProcessRunner _runner;
    private readonly SecretService _secrets;

    public ResticService(string? resticPath = null, SecretService? secrets = null)
    {
        var path = resticPath ?? AppPaths.ResticExecutable()
            ?? throw new InvalidOperationException("找不到 restic 可执行文件 (tools/restic.exe)。");

        _runner = new ResticProcessRunner(path);
        _secrets = secrets ?? new SecretService();
    }

    /// <summary>Verify restic is present and runnable. Returns false when the binary is unusable.</summary>
    public async Task<bool> IsResticAvailableAsync(CancellationToken ct = default)
    {
        var result = await _runner.VersionAsync(ct).ConfigureAwait(false);
        return result.ExitCode == ResticExitCodes.Success;
    }

    // ------------------------------------------------------------------ repository lifecycle

    /// <summary>Create the repository directory, generate/store a password, and run <c>restic init</c>.</summary>
    public async Task InitializeRepositoryAsync(WorldProfile profile, CancellationToken ct = default)
    {
        var repoPath = profile.RepositoryPath;

        // Refuse to init into a non-empty directory that is not already a recognized restic repo.
        if (Directory.Exists(repoPath))
        {
            var entries = Directory.GetFileSystemEntries(repoPath);
            var looksLikeRepo = Directory.Exists(Path.Combine(repoPath, "keys"))
                || File.Exists(Path.Combine(repoPath, "config"));
            if (entries.Length > 0 && !looksLikeRepo)
                throw new InvalidOperationException("目标目录非空且不是已识别的 restic repository，已拒绝自动 init。");
        }
        else
        {
            Directory.CreateDirectory(repoPath);
        }

        var password = _secrets.LoadPassword(profile.Id) ?? SecretService.GeneratePassword();
        _secrets.StorePassword(profile.Id, password);

        var args = new List<string> { "-r", repoPath, "init" };
        var result = await RunWithPasswordAsync(profile, args, workingDir: null, parseJson: false, ct).ConfigureAwait(false);

        if (!result.Succeeded)
            throw new InvalidOperationException($"restic init 失败：{result.ExitCodeDescription}");
    }

    /// <summary>Test that the repository is accessible and the password is correct.</summary>
    public async Task<ResticResult> TestRepositoryAsync(WorldProfile profile, CancellationToken ct = default)
    {
        var args = new List<string> { "-r", profile.RepositoryPath, "snapshots", "--json" };
        return await RunWithPasswordAsync(profile, args, workingDir: null, parseJson: true, ct).ConfigureAwait(false);
    }

    // ------------------------------------------------------------------ backup

    /// <summary>
    /// Run a backup. Uses <c>--use-fs-snapshot</c> (Windows VSS) unconditionally; there is no silent
    /// fallback to reading a live-changing world. Returns the classified outcome and (if any) snapshot id.
    /// </summary>
    public async Task<BackupResult> BackupAsync(WorldProfile profile, BackupTrigger trigger, CancellationToken ct = default)
    {
        var worldDir = new DirectoryInfo(profile.WorldPath);
        var workingDir = worldDir.Parent?.FullName
            ?? throw new InvalidOperationException("世界目录没有父目录，无法作为相对路径备份。");
        var sourceArg = worldDir.Name;

        var tags = new[] { "hardcore-rollback", $"world:{profile.Id:N}", $"trigger:{(trigger == BackupTrigger.Auto ? "auto" : "manual")}" };

        var args = new List<string>
        {
            "-r", profile.RepositoryPath,
            "backup", sourceArg,
            "--use-fs-snapshot",
            "--json",
            "--exclude", "session.lock",
            "--tag", string.Join(',', tags),
        };

        var result = await RunWithPasswordAsync(profile, args, workingDir, parseJson: true, ct).ConfigureAwait(false);

        var outcome = ResticExitCodes.ClassifyBackup(result.ExitCode, result.WasCancelled);
        string? snapshotId = null;

        if (result.Succeeded)
        {
            snapshotId = ResticJson.TryGetSnapshotId(result);
            if (string.IsNullOrWhiteSpace(snapshotId))
            {
                // Exit 0 but no snapshot id: do not fabricate a safe point.
                outcome = BackupOutcome.Failed;
            }
        }
        else if (outcome == BackupOutcome.Incomplete)
        {
            // Exit 3 may still carry a snapshot id; record it, but never mark Safe.
            snapshotId = ResticJson.TryGetSnapshotId(result);
        }

        return new BackupResult(outcome, snapshotId, result);
    }

    // ------------------------------------------------------------------ listing / stats

    public async Task<ResticResult> ListSnapshotsRawAsync(WorldProfile profile, CancellationToken ct = default)
    {
        var args = new List<string> { "-r", profile.RepositoryPath, "snapshots", "--json" };
        return await RunWithPasswordAsync(profile, args, workingDir: null, parseJson: true, ct).ConfigureAwait(false);
    }

    /// <summary>List snapshots, merged with local history metadata for Safe/Incomplete/Unknown classification.</summary>
    public async Task<IReadOnlyList<SnapshotInfo>> ListSnapshotsAsync(WorldProfile profile, IReadOnlyList<BackupRecord>? history, CancellationToken ct = default)
    {
        var result = await ListSnapshotsRawAsync(profile, ct).ConfigureAwait(false);
        var snapshots = ResticJson.ParseSnapshots(result);
        return MergeWithHistory(snapshots, history);
    }

    /// <summary>Estimate the uncompressed restore size of a snapshot in bytes.</summary>
    public async Task<long?> GetRestoreSizeAsync(WorldProfile profile, string snapshotId, CancellationToken ct = default)
    {
        var args = new List<string> { "-r", profile.RepositoryPath, "stats", snapshotId, "--json" };
        var result = await RunWithPasswordAsync(profile, args, workingDir: null, parseJson: true, ct).ConfigureAwait(false);
        if (!result.Succeeded) return null;

        foreach (var msg in result.ParsedJsonMessages)
        {
            if (msg.ValueKind == System.Text.Json.JsonValueKind.Object &&
                msg.TryGetProperty("total_size", out var size) &&
                size.ValueKind == System.Text.Json.JsonValueKind.Number &&
                size.TryGetInt64(out var bytes))
            {
                return bytes;
            }
        }

        return null;
    }

    /// <summary>True when a snapshot with the given id exists in the repository.</summary>
    public async Task<bool> SnapshotExistsAsync(WorldProfile profile, string snapshotId, CancellationToken ct = default)
    {
        var args = new List<string> { "-r", profile.RepositoryPath, "snapshots", snapshotId, "--json" };
        var result = await RunWithPasswordAsync(profile, args, workingDir: null, parseJson: true, ct).ConfigureAwait(false);
        return result.Succeeded && ResticJson.ParseSnapshots(result).Any(s => s.Id == snapshotId || s.ShortId == snapshotId);
    }

    // ------------------------------------------------------------------ restore (low-level: restore into a staging target only)

    /// <summary>Run <c>restic restore &lt;id&gt; --target &lt;target&gt;</c>. Does NOT touch the live world.</summary>
    public async Task<ResticResult> RestoreToTargetAsync(WorldProfile profile, string snapshotId, string target, CancellationToken ct = default)
    {
        var args = new List<string>
        {
            "-r", profile.RepositoryPath,
            "restore", snapshotId,
            "--target", target,
        };
        return await RunWithPasswordAsync(profile, args, workingDir: null, parseJson: false, ct).ConfigureAwait(false);
    }

    // ------------------------------------------------------------------ maintenance

    public async Task<ResticResult> ForgetSnapshotAsync(WorldProfile profile, string snapshotId, CancellationToken ct = default)
    {
        var args = new List<string> { "-r", profile.RepositoryPath, "forget", snapshotId };
        return await RunWithPasswordAsync(profile, args, workingDir: null, parseJson: false, ct).ConfigureAwait(false);
    }

    /// <summary>Keep only the most recent <paramref name="keepLast"/> snapshots (forget the rest).</summary>
    public async Task<ResticResult> ForgetByKeepLastAsync(WorldProfile profile, int keepLast, CancellationToken ct = default)
    {
        var args = new List<string>
        {
            "-r", profile.RepositoryPath,
            "forget",
            "--keep-last", Math.Max(1, keepLast).ToString(),
        };
        return await RunWithPasswordAsync(profile, args, workingDir: null, parseJson: false, ct).ConfigureAwait(false);
    }

    /// <summary>Number of snapshots currently in the repository.</summary>
    public async Task<int> GetSnapshotCountAsync(WorldProfile profile, CancellationToken ct = default)
    {
        var result = await ListSnapshotsRawAsync(profile, ct).ConfigureAwait(false);
        return ResticJson.ParseSnapshots(result).Count;
    }

    public async Task<ResticResult> ApplyRetentionAsync(WorldProfile profile, CancellationToken ct = default)
    {
        var args = new List<string>
        {
            "-r", profile.RepositoryPath,
            "forget",
            "--keep-within", "1h",
            "--keep-hourly", "24",
            "--keep-daily", "7",
        };
        return await RunWithPasswordAsync(profile, args, workingDir: null, parseJson: false, ct).ConfigureAwait(false);
    }

    public async Task<ResticResult> PruneAsync(WorldProfile profile, CancellationToken ct = default)
    {
        var args = new List<string> { "-r", profile.RepositoryPath, "prune" };
        return await RunWithPasswordAsync(profile, args, workingDir: null, parseJson: false, ct).ConfigureAwait(false);
    }

    public async Task<ResticResult> CheckAsync(WorldProfile profile, CancellationToken ct = default)
    {
        var args = new List<string> { "-r", profile.RepositoryPath, "check" };
        return await RunWithPasswordAsync(profile, args, workingDir: null, parseJson: false, ct).ConfigureAwait(false);
    }

    /// <summary>Explicit unlock. Only call after confirming no other restic process for this profile is running.</summary>
    public async Task<ResticResult> UnlockAsync(WorldProfile profile, CancellationToken ct = default)
    {
        var args = new List<string> { "-r", profile.RepositoryPath, "unlock" };
        return await RunWithPasswordAsync(profile, args, workingDir: null, parseJson: false, ct).ConfigureAwait(false);
    }

    // ------------------------------------------------------------------ helpers

    public static IReadOnlyList<SnapshotInfo> MergeWithHistory(IReadOnlyList<SnapshotInfo> snapshots, IReadOnlyList<BackupRecord>? history)
    {
        if (history is null || history.Count == 0) return snapshots;

        var byId = new Dictionary<string, BackupRecord>(StringComparer.OrdinalIgnoreCase);
        foreach (var rec in history)
        {
            if (!string.IsNullOrWhiteSpace(rec.SnapshotId))
                byId[rec.SnapshotId] = rec;
        }

        foreach (var snap in snapshots)
        {
            if (byId.TryGetValue(snap.Id, out var rec))
            {
                snap.FromLocalHistory = true;
                snap.Safety = rec.Result switch
                {
                    BackupOutcome.Safe => SnapshotSafety.Safe,
                    BackupOutcome.Incomplete => SnapshotSafety.Incomplete,
                    _ => SnapshotSafety.Unknown,
                };
            }
        }

        return snapshots;
    }

    private async Task<ResticResult> RunWithPasswordAsync(
        WorldProfile profile,
        IReadOnlyList<string> args,
        string? workingDir,
        bool parseJson,
        CancellationToken ct)
    {
        var password = _secrets.LoadPassword(profile.Id)
            ?? throw new InvalidOperationException("该世界没有已保存的 repository 密码，无法执行 restic。");

        var tempFile = _secrets.WriteTempPasswordFile(profile.Id, password);
        try
        {
            var env = new Dictionary<string, string>
            {
                ["RESTIC_PASSWORD_FILE"] = tempFile,
            };
            return await _runner.RunAsync(args, workingDir, parseJson, env, ct).ConfigureAwait(false);
        }
        finally
        {
            _secrets.DeleteTempFile(tempFile);
        }
    }
}

/// <summary>Outcome of a single backup attempt.</summary>
public sealed class BackupResult
{
    public BackupResult(BackupOutcome outcome, string? snapshotId, ResticResult resticResult)
    {
        Outcome = outcome;
        SnapshotId = snapshotId;
        ResticResult = resticResult;
    }

    public BackupOutcome Outcome { get; }

    public string? SnapshotId { get; }

    public ResticResult ResticResult { get; }

    public bool IsSafe => Outcome == BackupOutcome.Safe;
}

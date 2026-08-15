using HardcoreRollback.Core.Models;
using HardcoreRollback.Core.State;

namespace HardcoreRollback.Core.Services;

public enum ManualBackupStatus
{
    Started,
    QueuedAfterCurrent,
}

public sealed class BackupCompletedEventArgs : EventArgs
{
    public WorldProfile Profile { get; init; } = null!;
    public BackupRecord Record { get; init; } = null!;
}

/// <summary>
/// Per-world auto-backup scheduler (§11). A single <see cref="System.Threading.Timer"/> ticks every
/// 30s and, when due, runs one backup. Concurrency rules:
///   - never two restic writes per world at once (guarded by the profile's SemaphoreSlim);
///   - a tick that arrives while a backup is running does NOT queue a second backup — it sets a
///     pending flag that is consumed by the next tick (at most one catch-up);
///   - after sleep/wakeup the interval check naturally fires exactly one backup, never a backlog.
/// </summary>
public sealed class BackupScheduler : IDisposable
{
    private static readonly TimeSpan TickPeriod = TimeSpan.FromSeconds(30);

    private readonly ResticService _restic;
    private readonly HistoryStore _history;
    private readonly ProfileStore _profileStore;
    private readonly RetentionService _retention;
    private readonly WorldOperationStateRegistry _registry;
    private readonly object _gate = new();
    private readonly Dictionary<Guid, Entry> _entries = new();

    public BackupScheduler(
        ResticService restic,
        HistoryStore history,
        ProfileStore profileStore,
        RetentionService retention,
        WorldOperationStateRegistry registry)
    {
        _restic = restic;
        _history = history;
        _profileStore = profileStore;
        _retention = retention;
        _registry = registry;
    }

    public event EventHandler<BackupCompletedEventArgs>? BackupCompleted;

    private sealed class Entry
    {
        public WorldProfile Profile = null!;
        public WorldOperationState State = null!;
        public Timer? Timer;
        public bool ManualRequested;
        public DateTimeOffset LastBackupUtc = DateTimeOffset.MinValue;
    }

    public void Start(WorldProfile profile)
    {
        lock (_gate)
        {
            if (_entries.ContainsKey(profile.Id)) return;
            var entry = new Entry { Profile = profile, State = _registry.Get(profile.Id) };
            _entries[profile.Id] = entry;
            entry.Timer = new Timer(_ => _ = TickAsync(entry), null, TickPeriod, TickPeriod);
        }
    }

    public void Stop(Guid worldId)
    {
        lock (_gate)
        {
            if (!_entries.TryGetValue(worldId, out var entry)) return;
            entry.Timer?.Dispose();
            _entries.Remove(worldId);
        }
    }

    /// <summary>Manual "back up now". Runs immediately when idle, otherwise merges into one pending request.</summary>
    public async Task<ManualBackupStatus> RequestManualBackupAsync(WorldProfile profile)
    {
        Entry entry;
        lock (_gate)
        {
            if (!_entries.TryGetValue(profile.Id, out entry!))
            {
                entry = new Entry { Profile = profile, State = _registry.Get(profile.Id) };
                _entries[profile.Id] = entry;
            }
        }

        if (await entry.State.Gate.WaitAsync(0).ConfigureAwait(false))
        {
            try
            {
                await RunBackupAsync(entry, BackupTrigger.Manual, CancellationToken.None).ConfigureAwait(false);
                await RunDueMaintenanceAsync(entry, DateTimeOffset.UtcNow).ConfigureAwait(false);
            }
            finally
            {
                entry.State.Gate.Release();
            }
            return ManualBackupStatus.Started;
        }

        entry.ManualRequested = true;
        return ManualBackupStatus.QueuedAfterCurrent;
    }

    private async Task TickAsync(Entry entry)
    {
        if (!entry.Profile.Enabled) return;

        // Non-blocking acquire: if a backup is already running, only mark a pending request.
        if (!await entry.State.Gate.WaitAsync(0).ConfigureAwait(false))
        {
            return;
        }

        try
        {
            var now = DateTimeOffset.UtcNow;
            var interval = TimeSpan.FromMinutes(Math.Clamp(entry.Profile.BackupIntervalMinutes, 1, 60));
            var due = now - entry.LastBackupUtc >= interval;
            var manual = entry.ManualRequested;
            entry.ManualRequested = false;

            if (due || manual)
            {
                await RunBackupAsync(entry, manual ? BackupTrigger.Manual : BackupTrigger.Auto, CancellationToken.None).ConfigureAwait(false);
                await RunDueMaintenanceAsync(entry, DateTimeOffset.UtcNow).ConfigureAwait(false);
            }
        }
        finally
        {
            entry.State.Gate.Release();
        }
    }

    private async Task RunBackupAsync(Entry entry, BackupTrigger trigger, CancellationToken ct)
    {
        var profile = entry.Profile;
        entry.State.SetState(OperationState.BackingUp);

        var started = DateTimeOffset.UtcNow;
        BackupResult result;
        try
        {
            result = await _restic.BackupAsync(profile, trigger, ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            AppLogger.Error($"backup [{profile.Id:N}] 抛异常。", ex);
            entry.State.SetError(ex.Message);
            entry.State.SetState(OperationState.Error);
            var failRecord = new BackupRecord
            {
                WorldId = profile.Id,
                Trigger = trigger,
                StartedAtUtc = started,
                FinishedAtUtc = DateTimeOffset.UtcNow,
                Result = BackupOutcome.Failed,
                ResticExitCode = -1,
                ErrorSummary = ex.Message,
            };
            await _history.AppendAsync(failRecord, ct).ConfigureAwait(false);
            BackupCompleted?.Invoke(this, new BackupCompletedEventArgs { Profile = profile, Record = failRecord });
            entry.State.SetState(OperationState.Idle);
            return;
        }

        var finished = DateTimeOffset.UtcNow;
        entry.LastBackupUtc = finished;

        var record = new BackupRecord
        {
            WorldId = profile.Id,
            Trigger = trigger,
            StartedAtUtc = started,
            FinishedAtUtc = finished,
            Result = result.Outcome,
            ResticExitCode = result.ResticResult.ExitCode,
            SnapshotId = result.SnapshotId,
            ErrorSummary = result.Outcome == BackupOutcome.Safe ? null : result.ResticResult.ExitCodeDescription,
        };

        // Only exit 0 + a valid snapshot id updates the safe point. A failure never clears it.
        if (result.IsSafe && result.SnapshotId is not null)
        {
            profile.LastSafeSnapshotId = result.SnapshotId;
            profile.LastSafeSnapshotTime = finished;
        }

        await _history.AppendAsync(record, ct).ConfigureAwait(false);
        await _profileStore.SaveOneAsync(profile, ct).ConfigureAwait(false);

        // Exit 3 with a snapshot id: best-effort forget so it does not appear as a normal snapshot.
        if (result.Outcome == BackupOutcome.Incomplete && result.SnapshotId is not null)
        {
            try { await _restic.ForgetSnapshotAsync(profile, result.SnapshotId, ct).ConfigureAwait(false); }
            catch { /* best-effort; the local record stays Incomplete regardless */ }
        }

        // User-configured retention (best-effort; never fail the backup because retention failed).
        try
        {
            await _retention.EnforceUserLimitsAsync(profile, ct).ConfigureAwait(false);
        }
        catch (Exception ex) { AppLogger.Warn($"backup [{profile.Id:N}] retention 执行失败：{ex.Message}"); }

        entry.State.SetError(result.Outcome == BackupOutcome.Safe ? null : record.ErrorSummary);
        entry.State.SetState(OperationState.Idle);
        BackupCompleted?.Invoke(this, new BackupCompletedEventArgs { Profile = profile, Record = record });
    }

    private async Task RunDueMaintenanceAsync(Entry entry, DateTimeOffset now)
    {
        var profile = entry.Profile;

        if (RetentionService.IsDue(now, profile.LastForgetUtc, _retention.ForgetInterval))
        {
            entry.State.SetState(OperationState.Forgetting);
            try
            {
                await _retention.ForgetAsync(profile, CancellationToken.None).ConfigureAwait(false);
                profile.LastForgetUtc = now;
                await _profileStore.SaveOneAsync(profile, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex) { AppLogger.Warn($"forget [{profile.Id:N}] 失败：{ex.Message}"); }
        }

        if (RetentionService.IsDue(now, profile.LastPruneUtc, _retention.PruneInterval))
        {
            entry.State.SetState(OperationState.Pruning);
            try
            {
                await _retention.PruneAsync(profile, CancellationToken.None).ConfigureAwait(false);
                profile.LastPruneUtc = now;
                await _profileStore.SaveOneAsync(profile, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex) { AppLogger.Warn($"prune [{profile.Id:N}] 失败：{ex.Message}"); }
        }

        if (RetentionService.IsDue(now, profile.LastCheckUtc, _retention.CheckInterval))
        {
            entry.State.SetState(OperationState.CheckingRepository);
            try
            {
                await _retention.CheckAsync(profile, CancellationToken.None).ConfigureAwait(false);
                profile.LastCheckUtc = now;
                await _profileStore.SaveOneAsync(profile, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex) { AppLogger.Warn($"check [{profile.Id:N}] 失败：{ex.Message}"); }
        }

        entry.State.SetState(OperationState.Idle);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            foreach (var entry in _entries.Values) entry.Timer?.Dispose();
            _entries.Clear();
        }
    }
}

using HardcoreRollback.Core.Services;

namespace HardcoreRollback.App;

/// <summary>Simple composition root shared by the ViewModels.</summary>
public sealed class AppServices
{
    public ProfileStore Profiles { get; } = new();
    public HistoryStore History { get; } = new();
    public SecretService Secrets { get; } = new();

    public ResticService? Restic { get; init; }
    public RestoreService? Restore { get; init; }
    public BackupScheduler? Scheduler { get; init; }

    public bool ResticAvailable => Restic is not null;
}

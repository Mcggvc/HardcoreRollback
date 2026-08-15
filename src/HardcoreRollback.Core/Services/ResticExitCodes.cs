using HardcoreRollback.Core.Models;

namespace HardcoreRollback.Core.Services;

/// <summary>
/// restic exit-code semantics (per the restic scripting docs). Only 0 is success;
/// every other value is treated as a failure. Exit code 3 is special: it means the
/// backup produced a possibly-partial snapshot and must NEVER be recorded as Safe.
/// </summary>
public static class ResticExitCodes
{
    public const int Success = 0;
    public const int GeneralFailure = 1;
    public const int GoRuntimeError = 2;
    public const int IncompleteBackup = 3; // source files unreadable; may still emit a snapshot
    public const int RepositoryNotFound = 10;
    public const int RepositoryLockFailed = 11;
    public const int PasswordWrong = 12;
    public const int Cancelled = 130;

    public static bool IsSuccess(int code) => code == Success;

    public static bool IsIncomplete(int code) => code == IncompleteBackup;

    /// <summary>
    /// Classify a backup exit code into a <see cref="Models.BackupOutcome"/>. Unknown non-zero
    /// values are treated as failed (never as success). Exit code 130 (cancelled) is recognized
    /// even when the local cancellation flag was not the trigger (e.g. restic was signalled externally).
    /// </summary>
    public static BackupOutcome ClassifyBackup(int exitCode, bool wasCancelled)
    {
        if (wasCancelled || exitCode == Cancelled) return BackupOutcome.Cancelled;
        if (exitCode == Success) return BackupOutcome.Safe;
        if (exitCode == IncompleteBackup) return BackupOutcome.Incomplete;
        return BackupOutcome.Failed;
    }

    public static string Describe(int code) => code switch
    {
        Success => "success (0)",
        GeneralFailure => "general failure (1)",
        GoRuntimeError => "go runtime error (2)",
        IncompleteBackup => "incomplete backup (3) — some source files unreadable",
        RepositoryNotFound => "repository not found (10)",
        RepositoryLockFailed => "repository locked (11)",
        PasswordWrong => "wrong repository password (12)",
        Cancelled => "cancelled (130)",
        _ => $"unknown failure ({code})",
    };
}

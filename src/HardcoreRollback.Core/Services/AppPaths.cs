using System.IO;

namespace HardcoreRollback.Core.Services;

/// <summary>
/// Central definition of the on-disk layout under <c>%LOCALAPPDATA%\HardcoreRollback\</c>.
/// The app never stores its own data, logs, or repositories inside the Minecraft world folder.
/// </summary>
public static class AppPaths
{
    public static string AppDataRoot
    {
        get
        {
            // Test override: set HARDCOREROLLBACK_DATA_ROOT to isolate test data from real app data.
            var env = Environment.GetEnvironmentVariable("HARDCOREROLLBACK_DATA_ROOT");
            if (!string.IsNullOrWhiteSpace(env)) return env;

            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HardcoreRollback");
        }
    }

    public static string ConfigFile => Path.Combine(AppDataRoot, "config.json");
    public static string WorldsFile => Path.Combine(AppDataRoot, "worlds.json");
    public static string HistoryDir => Path.Combine(AppDataRoot, "history");
    public static string LogsDir => Path.Combine(AppDataRoot, "logs");
    public static string SecretsDir => Path.Combine(AppDataRoot, "secrets");
    public static string TempSecretsDir => Path.Combine(AppDataRoot, "temp-secrets");

    public static string HistoryFileFor(Guid worldId) => Path.Combine(HistoryDir, $"{worldId:N}.jsonl");
    public static string SecretFileFor(Guid worldId) => Path.Combine(SecretsDir, $"{worldId:N}.secret");

    public static void EnsureCreated()
    {
        foreach (var dir in new[] { AppDataRoot, HistoryDir, LogsDir, SecretsDir, TempSecretsDir })
        {
            Directory.CreateDirectory(dir);
        }
    }

    /// <summary>Path to restic.exe. Resolves RESTIC_PATH, then the publish-layout tools/restic.exe,
    /// then a dev-tree tools/restic.exe relative to CWD or the executing assembly.</summary>
    public static string? ResticExecutable()
    {
        var env = Environment.GetEnvironmentVariable("RESTIC_PATH");
        if (!string.IsNullOrWhiteSpace(env) && File.Exists(env))
            return env;

        // Publish layout: tools/restic.exe next to the app executable.
        var bundled = Path.Combine(AppContext.BaseDirectory, "tools", "restic.exe");
        if (File.Exists(bundled))
            return bundled;

        // Dev/test runs from the repo root: <cwd>/tools/restic.exe.
        var cwd = Path.Combine(Directory.GetCurrentDirectory(), "tools", "restic.exe");
        if (File.Exists(cwd))
            return cwd;

        // Walk up from the executing assembly to find a repo-root tools/restic.exe.
        var probe = AppContext.BaseDirectory;
        for (int i = 0; i < 8 && probe is not null; i++)
        {
            var candidate = Path.Combine(probe, "tools", "restic.exe");
            if (File.Exists(candidate)) return candidate;
            probe = Directory.GetParent(probe)?.FullName;
        }

        return null;
    }
}

using System.IO;

namespace HardcoreRollback.Core.Services;

/// <summary>
/// Free-space checks. Backup uses a lenient threshold; restore uses a stricter one because the
/// original world + staging restore must coexist on the same volume during the switch.
/// </summary>
public static class DiskSpaceService
{
    public const long OneGiB = 1024L * 1024L * 1024L;

    public static long GetFreeSpace(string path)
    {
        var full = PathUtils.Normalize(path);
        var root = Path.GetPathRoot(full) ?? full;
        return new DriveInfo(root).AvailableFreeSpace;
    }

    /// <summary>Backup gate: warn/block if the repository volume has less than the given floor.</summary>
    public static bool HasEnoughForBackup(string repositoryPath, long floorBytes = OneGiB) =>
        GetFreeSpace(repositoryPath) >= floorBytes;

    /// <summary>
    /// Restore gate: require <c>FreeSpace &gt;= RestoreSize + max(1 GiB, RestoreSize * 10%)</c>.
    /// Returns the required bytes, or null when there is enough space.
    /// </summary>
    public static long? CheckRestoreSpace(string worldPath, long restoreSizeBytes)
    {
        var required = restoreSizeBytes + Math.Max(OneGiB, restoreSizeBytes / 10);
        var free = GetFreeSpace(worldPath);
        return free >= required ? null : required - free;
    }

    /// <summary>Total size in bytes of all files under a directory (best-effort; used for the repository size cap).</summary>
    public static long GetDirectorySize(string path)
    {
        try
        {
            var dir = new DirectoryInfo(path);
            if (!dir.Exists) return 0;

            long total = 0;
            foreach (var file in dir.EnumerateFiles("*", SearchOption.AllDirectories))
            {
                try { total += file.Length; } catch { /* ignore locked files */ }
            }
            return total;
        }
        catch
        {
            return 0;
        }
    }
}

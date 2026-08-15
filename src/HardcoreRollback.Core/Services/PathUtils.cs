using System.IO;

namespace HardcoreRollback.Core.Services;

/// <summary>
/// Windows path helpers. All comparisons normalize to a full path with a trailing separator
/// trimmed, and use case-insensitive semantics. Boundary-safe: <c>C:\World</c> is NOT a parent
/// of <c>C:\World2</c>.
/// </summary>
public static class PathUtils
{
    public static bool IsSubPathOf(string? path, string? parent)
    {
        if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(parent))
            return false;

        var fullPath = Normalize(path);
        var fullParent = Normalize(parent);

        if (fullPath.Length < fullParent.Length)
            return false;

        // Boundary check: require the parent to end with a separator, or the path to
        // continue with a separator right after the parent prefix.
        return fullPath.StartsWith(fullParent, StringComparison.OrdinalIgnoreCase)
            && (fullParent.EndsWith('\\')
                || (fullPath.Length > fullParent.Length && fullPath[fullParent.Length] == '\\'));
    }

    /// <summary>True when <paramref name="a"/> equals <paramref name="b"/> ignoring case and trailing separators.</summary>
    public static bool PathsEqual(string? a, string? b)
    {
        if (a is null || b is null) return false;
        return string.Equals(Normalize(a), Normalize(b), StringComparison.OrdinalIgnoreCase);
    }

    public static string Normalize(string path)
    {
        var full = Path.GetFullPath(path);
        // Trim trailing separators so "...\World" and "...\World\" compare equal.
        return full.TrimEnd('\\', '/');
    }

    /// <summary>
    /// Returns the full path with a trailing separator, used when constructing child paths.
    /// </summary>
    public static string WithTrailingSeparator(string path) => Path.GetFullPath(path).TrimEnd('\\', '/') + '\\';

    /// <summary>Validates a world/repository path relationship, returning an error message or null when ok.</summary>
    public static string? ValidateRepositoryLocation(string worldPath, string repositoryPath)
    {
        if (IsSubPathOf(repositoryPath, worldPath))
            return "repository 路径不能位于世界目录内部（会递归备份自身）。";

        if (IsSubPathOf(worldPath, repositoryPath))
            return "世界目录不能位于 repository 路径内部。";

        if (PathsEqual(worldPath, repositoryPath))
            return "世界目录与 repository 路径不能相同。";

        return null;
    }

    /// <summary>
    /// Default backup root: a "saves_backup" folder in the same directory as the world's parent
    /// (i.e. a sibling of the Minecraft "saves" folder). Always on the same volume as the world,
    /// so rollback-old/staging renames never cross volumes.
    /// </summary>
    public static string GetDefaultBackupRoot(string worldPath)
    {
        var savesDir = Path.GetDirectoryName(Normalize(worldPath))
            ?? throw new InvalidOperationException("无法确定世界目录的父目录（saves）。");
        var savesParent = Path.GetDirectoryName(savesDir) ?? savesDir;
        return Path.Combine(savesParent, "saves_backup");
    }
}

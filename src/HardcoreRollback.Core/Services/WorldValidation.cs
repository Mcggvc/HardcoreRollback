using System.IO;

namespace HardcoreRollback.Core.Services;

/// <summary>
/// Basic validation that a user-selected directory looks like a Minecraft Java world (§6).
/// We only check for the presence of <c>level.dat</c>; we never parse its NBT content.
/// </summary>
public static class WorldValidation
{
    public static string? ValidateWorldDirectory(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "路径为空。";
        if (!Directory.Exists(path)) return "路径不存在。";
        if (!File.Exists(Path.Combine(path, "level.dat")))
            return "该目录看起来不像 Minecraft Java 世界（缺少 level.dat）。";
        return null;
    }
}

using System.IO;

namespace HardcoreRollback.Core.Services;

/// <summary>
/// Detects whether a Minecraft world is currently loaded. The key signal is whether the
/// world root's <c>session.lock</c> can be opened with <c>FileShare.None</c>. A file that merely
/// exists does NOT prove the world is open (the lock file can linger); only a sharing violation
/// does.
/// </summary>
public sealed class WorldLockDetector
{
    public enum WorldState
    {
        Unlocked,
        Locked,
        Unknown,
    }

    public WorldState Detect(string worldPath)
    {
        var lockFile = Path.Combine(worldPath, "session.lock");
        if (!File.Exists(lockFile))
            return WorldState.Unlocked;

        try
        {
            using var fs = new FileStream(lockFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            // We were able to get an exclusive handle → Minecraft is not holding it.
            return WorldState.Unlocked;
        }
        catch (IOException)
        {
            // Sharing violation / IO error while opening exclusively → very likely loaded.
            return WorldState.Locked;
        }
        catch (UnauthorizedAccessException)
        {
            // Can't even open it; treat as unknown and refuse-by-default in the restore path.
            return WorldState.Unknown;
        }
        catch (Exception)
        {
            return WorldState.Unknown;
        }
    }

    /// <summary>True only when the world is definitively NOT locked (restore may proceed).</summary>
    public bool IsDefinitelyUnlocked(string worldPath) => Detect(worldPath) == WorldState.Unlocked;
}

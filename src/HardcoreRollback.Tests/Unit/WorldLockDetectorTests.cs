using System.IO;
using HardcoreRollback.Core.Services;
using Xunit;

namespace HardcoreRollback.Tests.Unit;

public class WorldLockDetectorTests
{
    private static string NewTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "hrl-lock", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Fact]
    public void Detect_NoSessionLockFile_Unlocked()
    {
        var dir = NewTempDir();
        var detector = new WorldLockDetector();
        Assert.Equal(WorldLockDetector.WorldState.Unlocked, detector.Detect(dir));
    }

    [Fact]
    public void Detect_LockedWhenHeldExclusively_ThenUnlockedAfterRelease()
    {
        var dir = NewTempDir();
        var lockFile = Path.Combine(dir, "session.lock");
        File.WriteAllText(lockFile, "locked");

        // Hold the file with FileShare.None, mimicking Minecraft holding the lock.
        using (var handle = new FileStream(lockFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var detector = new WorldLockDetector();
            Assert.Equal(WorldLockDetector.WorldState.Locked, detector.Detect(dir));
        }

        // After release, an exclusive open succeeds → Unlocked.
        var detector2 = new WorldLockDetector();
        Assert.Equal(WorldLockDetector.WorldState.Unlocked, detector2.Detect(dir));
    }

    [Fact]
    public void Detect_FileExistsButNotHeld_Unlocked()
    {
        // A lock file that merely exists (Minecraft crashed) must not be treated as loaded.
        var dir = NewTempDir();
        File.WriteAllText(Path.Combine(dir, "session.lock"), "stale");
        var detector = new WorldLockDetector();
        Assert.Equal(WorldLockDetector.WorldState.Unlocked, detector.Detect(dir));
    }
}

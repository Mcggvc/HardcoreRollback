using System.IO;

namespace HardcoreRollback.Core.Services;

/// <summary>
/// Determines where restic actually placed the restored world inside a staging target.
///
/// Because the backup is taken with <c>WorkingDirectory = world parent</c> and
/// <c>SourceArgument = world folder name</c>, the snapshot path is the relative folder name,
/// and <c>restic restore &lt;id&gt; --target &lt;staging-root&gt;</c> restores it to
/// <c>staging-root\&lt;world-name&gt;\...</c>. This MUST be confirmed by the integration test
/// (§15.3); if restic behavior differs, the primary expectation below is the single place to fix.
/// </summary>
public static class RestoredPayloadLocator
{
    /// <summary>Returns the payload root (the directory containing level.dat), or null when the staging layout is unexpected.</summary>
    public static string? Locate(string stagingRoot, string worldName)
    {
        var expected = Path.Combine(stagingRoot, worldName);
        if (Directory.Exists(expected) && File.Exists(Path.Combine(expected, "level.dat")))
            return expected;

        // Defensive fallback: if restic restored the payload directly into the target root.
        if (File.Exists(Path.Combine(stagingRoot, "level.dat")))
            return stagingRoot;

        return null;
    }
}

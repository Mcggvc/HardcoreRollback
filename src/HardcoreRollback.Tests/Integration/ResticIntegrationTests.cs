using System.Security.Cryptography;
using HardcoreRollback.Core.Models;
using HardcoreRollback.Core.Services;
using HardcoreRollback.Tests.TestSupport;
using Xunit;

namespace HardcoreRollback.Tests.Integration;

/// <summary>
/// §29.2 / §29.3 — real restic round-trip. Requires a real restic.exe and an elevated session
/// (backup uses --use-fs-snapshot / VSS). When either precondition is missing the test is skipped.
/// </summary>
public class ResticIntegrationTests
{
    private readonly string _dataRoot;

    public ResticIntegrationTests()
    {
        _dataRoot = Path.Combine(Path.GetTempPath(), "hrl-integration", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dataRoot);
        Environment.SetEnvironmentVariable("HARDCOREROLLBACK_DATA_ROOT", _dataRoot);
    }

    private static string? FindRestic() => AppPaths.ResticExecutable();

    [SkippableFact]
    public async Task Backup_Modify_Restore_Roundtrip()
    {
        var resticPath = FindRestic();
        Skip.If(resticPath is null, "restic.exe not found (set RESTIC_PATH or add tools/restic.exe).");

        Skip.IfNot(TestHelpers.IsAdministrator(),
            "--use-fs-snapshot (VSS) requires an elevated session. Run `dotnet test` from an administrator terminal.");

        var worldRoot = Path.Combine(_dataRoot, "saves", "Hardcore");
        Directory.CreateDirectory(Path.Combine(worldRoot, "region"));
        Directory.CreateDirectory(Path.Combine(worldRoot, "playerdata"));
        File.WriteAllText(Path.Combine(worldRoot, "level.dat"), "level");
        File.WriteAllBytes(Path.Combine(worldRoot, "region", "r.0.0.mca"), RandomBytes(4096));
        File.WriteAllBytes(Path.Combine(worldRoot, "playerdata", "a.dat"), RandomBytes(512));

        var profile = new WorldProfile
        {
            DisplayName = "Hardcore",
            WorldPath = worldRoot,
            RepositoryPath = Path.Combine(_dataRoot, "repo"),
        };

        var service = new ResticService(resticPath);

        // 1. init
        await service.InitializeRepositoryAsync(profile);

        // 2. first backup
        var first = await service.BackupAsync(profile, BackupTrigger.Auto);
        Assert.True(first.IsSafe, $"first backup not safe: {first.ResticResult.ExitCodeDescription}");
        Assert.False(string.IsNullOrWhiteSpace(first.SnapshotId));
        var firstHash = HashTree(worldRoot);

        // 3. modify region file
        var mcaPath = Path.Combine(worldRoot, "region", "r.0.0.mca");
        var bytes = File.ReadAllBytes(mcaPath);
        bytes[0] = (byte)(bytes[0] ^ 0xFF);
        File.WriteAllBytes(mcaPath, bytes);

        // 4. second backup
        var second = await service.BackupAsync(profile, BackupTrigger.Manual);
        Assert.True(second.IsSafe);
        var secondHash = HashTree(worldRoot);

        // 5. two snapshots
        var snapshots = await service.ListSnapshotsAsync(profile, history: null);
        Assert.Equal(2, snapshots.Count);

        // 6. restore first → SHA-256 matches pre-modification state
        var staging1 = Path.Combine(_dataRoot, "staging1");
        Directory.CreateDirectory(staging1);
        var r1 = await service.RestoreToTargetAsync(profile, first.SnapshotId!, staging1);
        Assert.True(r1.Succeeded, r1.ExitCodeDescription);
        var payload1 = RestoredPayloadLocator.Locate(staging1, "Hardcore");
        Assert.NotNull(payload1);
        Assert.Equal(firstHash, HashTree(payload1!));

        // 7. restore second → matches post-modification state
        var staging2 = Path.Combine(_dataRoot, "staging2");
        Directory.CreateDirectory(staging2);
        var r2 = await service.RestoreToTargetAsync(profile, second.SnapshotId!, staging2);
        Assert.True(r2.Succeeded, r2.ExitCodeDescription);
        var payload2 = RestoredPayloadLocator.Locate(staging2, "Hardcore");
        Assert.NotNull(payload2);
        Assert.Equal(secondHash, HashTree(payload2!));
    }

    [SkippableFact]
    public async Task RestoredPayloadLocator_BackupRelative_RestoresUnderWorldName()
    {
        var resticPath = FindRestic();
        Skip.If(resticPath is null, "restic.exe not found (set RESTIC_PATH or add tools/restic.exe).");

        Skip.IfNot(TestHelpers.IsAdministrator(),
            "--use-fs-snapshot (VSS) requires an elevated session. Run `dotnet test` from an administrator terminal.");

        var worldRoot = Path.Combine(_dataRoot, "saves", "LocateTest");
        Directory.CreateDirectory(worldRoot);
        File.WriteAllText(Path.Combine(worldRoot, "level.dat"), "level");

        var profile = new WorldProfile
        {
            DisplayName = "LocateTest",
            WorldPath = worldRoot,
            RepositoryPath = Path.Combine(_dataRoot, "repo-locate"),
        };

        var service = new ResticService(resticPath);
        await service.InitializeRepositoryAsync(profile);
        var backup = await service.BackupAsync(profile, BackupTrigger.Auto);
        Assert.True(backup.IsSafe);

        var staging = Path.Combine(_dataRoot, "staging-locate");
        Directory.CreateDirectory(staging);
        var result = await service.RestoreToTargetAsync(profile, backup.SnapshotId!, staging);
        Assert.True(result.Succeeded);

        // The primary expectation (§15.3): payload lands at staging\<worldName>\level.dat.
        var payload = RestoredPayloadLocator.Locate(staging, "LocateTest");
        Assert.NotNull(payload);
        Assert.True(File.Exists(Path.Combine(payload!, "level.dat")));
    }

    private static byte[] RandomBytes(int length)
    {
        var buffer = new byte[length];
        RandomNumberGenerator.Fill(buffer);
        return buffer;
    }

    private static string HashTree(string root)
    {
        var files = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .ToList();

        using var sha = SHA256.Create();
        using var stream = new MemoryStream();
        foreach (var file in files)
        {
            var rel = Path.GetRelativePath(root, file);
            var relBytes = System.Text.Encoding.UTF8.GetBytes(rel);
            stream.Write(relBytes);
            stream.Write(File.ReadAllBytes(file));
        }

        stream.Position = 0;
        return Convert.ToHexString(sha.ComputeHash(stream));
    }
}

using System.IO;
using HardcoreRollback.Core.Services;
using HardcoreRollback.Core.State;
using HardcoreRollback.Tests.TestSupport;
using Xunit;

namespace HardcoreRollback.Tests.Integration;

/// <summary>
/// §29.4 — restore failure injection. Uses a fake restic backend + a directory mover that can
/// throw at specific rename steps, so the safety state machine is exercised without a real repository.
/// </summary>
public class RestoreFailureInjectionTests
{
    private static string NewTempRoot()
    {
        var dir = Path.Combine(Path.GetTempPath(), "hrl-restore", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static RestoreService Build(FakeResticOperations restic, FakeDirectoryMover mover)
    {
        return new RestoreService(restic, new WorldOperationStateRegistry(), new WorldLockDetector(), mover);
    }

    [Fact]
    public async Task Scenario1_RestoreToStagingFails_OriginalUntouched()
    {
        var root = NewTempRoot();
        var (world, profile) = TestWorld.Create(root);

        var restic = new FakeResticOperations { RestoreFails = true };
        var mover = new FakeDirectoryMover();
        var service = Build(restic, mover);

        var result = await service.RestoreAsync(profile, "snap1", null, CancellationToken.None);

        Assert.False(result.Success);
        Assert.True(Directory.Exists(world));                          // original intact
        Assert.Equal("level", File.ReadAllText(Path.Combine(world, "level.dat")));
        Assert.Equal(0, mover.MoveCallCount);                          // no rename ever happened
    }

    [Fact]
    public async Task Scenario2_OriginalToOldFails_OriginalUntouched()
    {
        var root = NewTempRoot();
        var (world, profile) = TestWorld.Create(root);

        var restic = new FakeResticOperations();
        var mover = new FakeDirectoryMover { FailMoveCallIndex = 1 };  // first move (Original->Old) fails
        var service = Build(restic, mover);

        var result = await service.RestoreAsync(profile, "snap1", null, CancellationToken.None);

        Assert.False(result.Success);
        Assert.True(Directory.Exists(world));
        Assert.Equal("level", File.ReadAllText(Path.Combine(world, "level.dat")));
    }

    [Fact]
    public async Task Scenario3_OriginalToOldOk_StagedToOriginalFails_RollsBack()
    {
        var root = NewTempRoot();
        var (world, profile) = TestWorld.Create(root);

        var restic = new FakeResticOperations();
        var mover = new FakeDirectoryMover { FailMoveCallIndex = 2 };  // second move (Staged->Original) fails
        var service = Build(restic, mover);

        var result = await service.RestoreAsync(profile, "snap1", null, CancellationToken.None);

        Assert.False(result.Success);
        Assert.True(result.RolledBack);
        Assert.True(Directory.Exists(world));                          // rolled back Old->Original
        Assert.Equal("level", File.ReadAllText(Path.Combine(world, "level.dat")));
    }

    [Fact]
    public async Task SuccessfulRestore_OldIsNeverDeleted()
    {
        var root = NewTempRoot();
        var (world, profile) = TestWorld.Create(root);

        var restic = new FakeResticOperations();
        var mover = new FakeDirectoryMover();
        var service = Build(restic, mover);

        var result = await service.RestoreAsync(profile, "snap1", null, CancellationToken.None);

        Assert.True(result.Success);
        Assert.NotNull(result.OldPath);
        Assert.True(Directory.Exists(result.OldPath!));                 // rollback-old kept
        Assert.DoesNotContain(result.OldPath!, mover.DeletedPaths);     // never explicitly deleted

        // The world path now holds the restored payload.
        Assert.Equal("restored-level", File.ReadAllText(Path.Combine(world, "level.dat")));
    }

    [Fact]
    public async Task Restore_RefusedWhenWorldLocked()
    {
        var root = NewTempRoot();
        var (world, profile) = TestWorld.Create(root);

        // Hold session.lock exclusively, simulating a loaded world.
        var lockFile = Path.Combine(world, "session.lock");
        File.WriteAllText(lockFile, "locked");
        using (var handle = new FileStream(lockFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var restic = new FakeResticOperations();
            var mover = new FakeDirectoryMover();
            var service = Build(restic, mover);

            var result = await service.RestoreAsync(profile, "snap1", null, CancellationToken.None);

            Assert.False(result.Success);
            Assert.Equal(0, mover.MoveCallCount);                       // no rename happened
            Assert.True(Directory.Exists(world));
        }
    }
}

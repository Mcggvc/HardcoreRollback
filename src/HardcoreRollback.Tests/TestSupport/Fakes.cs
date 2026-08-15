using System.IO;
using HardcoreRollback.Core.Models;
using HardcoreRollback.Core.Services;

namespace HardcoreRollback.Tests.TestSupport;

/// <summary>Fake restic backend: creates a valid staging payload, or fails on demand.</summary>
public sealed class FakeResticOperations : IResticOperations
{
    public bool SnapshotExists { get; set; } = true;
    public bool RestoreFails { get; set; }

    public Task<bool> SnapshotExistsAsync(WorldProfile profile, string snapshotId, CancellationToken ct = default) =>
        Task.FromResult(SnapshotExists);

    public Task<long?> GetRestoreSizeAsync(WorldProfile profile, string snapshotId, CancellationToken ct = default) =>
        Task.FromResult<long?>(0);

    public Task<ResticResult> RestoreToTargetAsync(WorldProfile profile, string snapshotId, string target, CancellationToken ct = default)
    {
        if (RestoreFails)
        {
            return Task.FromResult(new ResticResult
            {
                ExitCode = 1,
                StderrLines = new[] { "injected restore failure" },
            });
        }

        // Simulate restic restoring a relative-path backup into target\<worldName>\...
        var worldName = new DirectoryInfo(profile.WorldPath).Name;
        var payload = Path.Combine(target, worldName);
        Directory.CreateDirectory(Path.Combine(payload, "region"));
        File.WriteAllText(Path.Combine(payload, "level.dat"), "restored-level");
        File.WriteAllText(Path.Combine(payload, "region", "r.0.0.mca"), "restored-region");

        return Task.FromResult(new ResticResult { ExitCode = 0 });
    }
}

/// <summary>Directory mover that records calls and can throw on a specific Move call (1-based).</summary>
public sealed class FakeDirectoryMover : IDirectoryMover
{
    private readonly SystemDirectoryMover _inner = new();

    public int MoveCallCount { get; private set; }
    public List<string> DeletedPaths { get; } = new();

    /// <summary>1-based move call to fail; 0 = never fail.</summary>
    public int FailMoveCallIndex { get; set; }

    public bool DirectoryExists(string path) => _inner.DirectoryExists(path);
    public bool FileExists(string path) => _inner.FileExists(path);
    public void CreateDirectory(string path) => _inner.CreateDirectory(path);

    public void Move(string sourceDir, string destDir)
    {
        MoveCallCount++;
        if (FailMoveCallIndex != 0 && MoveCallCount == FailMoveCallIndex)
            throw new IOException($"injected move failure at call {MoveCallCount}");
        _inner.Move(sourceDir, destDir);
    }

    public string[] GetFileSystemEntries(string path) => _inner.GetFileSystemEntries(path);

    public void DeleteDirectory(string path, bool recursive)
    {
        DeletedPaths.Add(path);
        _inner.DeleteDirectory(path, recursive);
    }

    public void TryDeleteDirectory(string path) => _inner.TryDeleteDirectory(path);
}

public static class TestWorld
{
    /// <summary>Create a fake world on disk: level.dat + region/r.0.0.mca.</summary>
    public static (string WorldPath, WorldProfile Profile) Create(string tmpRoot, string name = "Hardcore")
    {
        var world = Path.Combine(tmpRoot, "saves", name);
        Directory.CreateDirectory(Path.Combine(world, "region"));
        File.WriteAllText(Path.Combine(world, "level.dat"), "level");
        File.WriteAllText(Path.Combine(world, "region", "r.0.0.mca"), "region");

        var profile = new WorldProfile
        {
            DisplayName = name,
            WorldPath = world,
            RepositoryPath = Path.Combine(tmpRoot, "repo"),
        };

        return (world, profile);
    }
}

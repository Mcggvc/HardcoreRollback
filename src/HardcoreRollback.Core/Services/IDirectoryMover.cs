using System.IO;

namespace HardcoreRollback.Core.Services;

/// <summary>
/// Abstraction over directory rename/delete so the restore state machine can be tested with
/// injected failures (see §29.4). The production implementation wraps System.IO.
/// </summary>
public interface IDirectoryMover
{
    bool DirectoryExists(string path);
    bool FileExists(string path);
    void CreateDirectory(string path);

    /// <summary>Rename a directory. Same-volume semantics; throws on failure (as Directory.Move does).</summary>
    void Move(string sourceDir, string destDir);

    string[] GetFileSystemEntries(string path);

    void DeleteDirectory(string path, bool recursive);

    /// <summary>Best-effort delete that never throws.</summary>
    void TryDeleteDirectory(string path);
}

public sealed class SystemDirectoryMover : IDirectoryMover
{
    public bool DirectoryExists(string path) => Directory.Exists(path);
    public bool FileExists(string path) => File.Exists(path);
    public void CreateDirectory(string path) => Directory.CreateDirectory(path);

    public void Move(string sourceDir, string destDir) => Directory.Move(sourceDir, destDir);

    public string[] GetFileSystemEntries(string path) => Directory.GetFileSystemEntries(path);

    public void DeleteDirectory(string path, bool recursive) => Directory.Delete(path, recursive);

    public void TryDeleteDirectory(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); }
        catch { /* best effort */ }
    }
}

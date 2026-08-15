using System.Security.Cryptography;
using System.Text;

namespace HardcoreRollback.Core.Services;

/// <summary>
/// Manages per-world restic repository passwords. The password is generated as 32 random bytes,
/// base64-encoded, and stored DPAPI-protected (CurrentUser). It is never written to the command
/// line or to logs. Before each restic invocation the password is decrypted to a temporary file
/// and passed via the <c>RESTIC_PASSWORD_FILE</c> environment variable; the file is deleted in a
/// <c>finally</c> block.
/// </summary>
public sealed class SecretService
{
    /// <summary>Generate a fresh repository password (base64 of 32 cryptographically-random bytes).</summary>
    public static string GeneratePassword()
    {
        var bytes = RandomNumberGenerator.GetBytes(32);
        return Convert.ToBase64String(bytes);
    }

    /// <summary>Persist a password DPAPI-protected for this world. Returns the secret file path.</summary>
    public void StorePassword(Guid worldId, string password)
    {
        AppPaths.EnsureCreated();
        var protectedBytes = ProtectedData.Protect(
            Encoding.UTF8.GetBytes(password),
            optionalEntropy: null,
            DataProtectionScope.CurrentUser);
        File.WriteAllBytes(AppPaths.SecretFileFor(worldId), protectedBytes);
    }

    /// <summary>Load and decrypt a stored password. Returns null if no secret exists.</summary>
    public string? LoadPassword(Guid worldId)
    {
        var path = AppPaths.SecretFileFor(worldId);
        if (!File.Exists(path)) return null;

        var protectedBytes = File.ReadAllBytes(path);
        var bytes = ProtectedData.Unprotect(protectedBytes, null, DataProtectionScope.CurrentUser);
        return Encoding.UTF8.GetString(bytes);
    }

    /// <summary>Export the plaintext password to a user-chosen location (explicit user action).</summary>
    public void ExportPassword(Guid worldId, string destinationPath)
    {
        var password = LoadPassword(worldId)
            ?? throw new InvalidOperationException("没有找到该世界的 repository 密码。");
        File.WriteAllText(destinationPath, password + Environment.NewLine, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        AppLogger.Info($"Exported recovery key for world {worldId:N} to {destinationPath}");
    }

    /// <summary>
    /// Write the password to a temporary file (deleting any stale ones first), returning the temp path.
    /// The caller is responsible for deleting it via <see cref="DeleteTempFile"/>.
    /// </summary>
    public string WriteTempPasswordFile(Guid worldId, string password)
    {
        CleanupStaleTempFiles();
        var path = Path.Combine(AppPaths.TempSecretsDir, $"{Guid.NewGuid():N}.txt");
        File.WriteAllText(path, password, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        // The temp file lives in a per-user directory (%LOCALAPPDATA%\HardcoreRollback\temp-secrets),
        // is deleted in a finally after each restic call, and the at-rest secret is DPAPI-protected.
        return path;
    }

    public void DeleteTempFile(string? path)
    {
        if (path is null) return;
        try { if (File.Exists(path)) File.Delete(path); } catch { /* ignore */ }
    }

    /// <summary>Remove temp-secret files left behind by an abnormal exit. Called at startup.</summary>
    public void CleanupStaleTempFiles()
    {
        try
        {
            AppPaths.EnsureCreated();
            foreach (var file in Directory.EnumerateFiles(AppPaths.TempSecretsDir))
            {
                try { File.Delete(file); } catch { /* ignore */ }
            }
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"Failed to clean stale temp-secret files: {ex.Message}");
        }
    }
}

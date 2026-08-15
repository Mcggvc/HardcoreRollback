using System.Diagnostics;
using System.Text;
using System.Text.Json;
using HardcoreRollback.Core.Models;

namespace HardcoreRollback.Core.Services;

/// <summary>
/// The single place all restic subprocesses are launched. Enforces:
///   - UseShellExecute = false, redirected stdout/stderr
///   - ProcessStartInfo.ArgumentList (never a hand-built quoted command string)
///   - async streaming reads of both streams to avoid deadlock from full buffers
///   - CancellationToken support
/// </summary>
public sealed class ResticProcessRunner
{
    private readonly string _resticPath;

    public ResticProcessRunner(string resticPath)
    {
        if (string.IsNullOrWhiteSpace(resticPath) || !File.Exists(resticPath))
            throw new FileNotFoundException("restic 可执行文件不存在。", resticPath);
        _resticPath = resticPath;
    }

    /// <summary>Run <c>restic --version</c> to verify the binary is usable.</summary>
    public async Task<ResticResult> VersionAsync(CancellationToken ct = default) =>
        await RunAsync(new[] { "version" }, workingDirectory: null, parseJson: false, ct: ct).ConfigureAwait(false);

    /// <summary>
    /// Run a restic command. When <paramref name="parseJson"/> is true, every stdout line is parsed
    /// as a JSON object; lines that fail to parse are ignored (restic may emit non-JSON warnings).
    /// </summary>
    public async Task<ResticResult> RunAsync(
        IReadOnlyList<string> arguments,
        string? workingDirectory,
        bool parseJson,
        IDictionary<string, string>? environment = null,
        CancellationToken ct = default)
    {
        var startedAt = DateTimeOffset.UtcNow;
        var psi = new ProcessStartInfo
        {
            FileName = _resticPath,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            CreateNoWindow = true,
        };

        foreach (var arg in arguments)
            psi.ArgumentList.Add(arg);

        if (!string.IsNullOrWhiteSpace(workingDirectory))
            psi.WorkingDirectory = workingDirectory;

        if (environment is not null)
        {
            foreach (var kv in environment)
                psi.Environment[kv.Key] = kv.Value;
        }

        var stdout = new List<string>();
        var stderr = new List<string>();
        var parsed = new List<JsonElement>();

        using var process = new Process { StartInfo = psi };
        var wasCancelled = false;

        try
        {
            if (!process.Start())
                throw new InvalidOperationException("无法启动 restic 进程。");
        }
        catch (Exception ex)
        {
            AppLogger.Error("restic 进程启动失败。", ex);
            return new ResticResult
            {
                ExitCode = -1,
                StdoutLines = stdout,
                StderrLines = new[] { ex.Message },
                StartedAtUtc = startedAt,
                FinishedAtUtc = DateTimeOffset.UtcNow,
                WasCancelled = false,
            };
        }

        // Read both streams concurrently so a full buffer can never deadlock the child.
        // These readers are not tied to the cancellation token: they drain to EOF once the
        // process exits or is killed.
        var stdoutTask = Task.Run(() => ReadLines(process.StandardOutput, stdout, parseJson, parsed));
        var stderrTask = Task.Run(() => ReadLines(process.StandardError, stderr, parseJson: false, parsed: null));

        try
        {
            await process.WaitForExitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            wasCancelled = true;
            TryKill(process);
        }

        // If cancellation was requested after WaitForExitAsync returned normally (race), still ensure exit.
        if (ct.IsCancellationRequested && !process.HasExited)
        {
            wasCancelled = true;
            TryKill(process);
        }

        await Task.WhenAll(stdoutTask, stderrTask).ConfigureAwait(false);

        return new ResticResult
        {
            ExitCode = wasCancelled ? ResticExitCodes.Cancelled : process.ExitCode,
            StdoutLines = stdout,
            StderrLines = stderr,
            ParsedJsonMessages = parsed,
            StartedAtUtc = startedAt,
            FinishedAtUtc = DateTimeOffset.UtcNow,
            WasCancelled = wasCancelled,
        };
    }

    private static void ReadLines(StreamReader reader, List<string> sink, bool parseJson, List<JsonElement>? parsed)
    {
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            lock (sink)
            {
                sink.Add(line);
            }

            if (parseJson && parsed is not null)
            {
                var trimmed = line.TrimStart();
                if (trimmed.Length > 0 && (trimmed[0] == '{' || trimmed[0] == '['))
                {
                    try
                    {
                        var element = JsonSerializer.Deserialize<JsonElement>(trimmed);
                        lock (parsed)
                        {
                            parsed.Add(element);
                        }
                    }
                    catch (JsonException)
                    {
                        // Not a JSON line; ignore.
                    }
                }
            }
        }
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch
        {
            // Ignore kill failures; the process may already be gone.
        }
    }
}

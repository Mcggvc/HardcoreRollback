using System.Text.Json;
using HardcoreRollback.Core.Services;

namespace HardcoreRollback.Core.Models;

/// <summary>
/// Normalized result of a single restic subprocess invocation. The single return type for
/// every <see cref="Services.ResticProcessRunner"/> call.
/// </summary>
public sealed class ResticResult
{
    public int ExitCode { get; init; }

    /// <summary>Raw stdout lines.</summary>
    public IReadOnlyList<string> StdoutLines { get; init; } = Array.Empty<string>();

    /// <summary>Raw stderr lines.</summary>
    public IReadOnlyList<string> StderrLines { get; init; } = Array.Empty<string>();

    /// <summary>
    /// Parsed JSON messages from stdout when <c>--json</c> was used. Empty when stdout was not JSON.
    /// </summary>
    public IReadOnlyList<JsonElement> ParsedJsonMessages { get; init; } = Array.Empty<JsonElement>();

    public DateTimeOffset StartedAtUtc { get; init; }

    public DateTimeOffset FinishedAtUtc { get; init; }

    public bool WasCancelled { get; init; }

    public bool Succeeded => ExitCode == 0;

    /// <summary>Short human-readable description of the exit code, for logs and the GUI.</summary>
    public string ExitCodeDescription => ResticExitCodes.Describe(ExitCode);
}

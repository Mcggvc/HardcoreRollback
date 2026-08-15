using System.IO;

namespace HardcoreRollback.Core.Services;

/// <summary>
/// Minimal file logger. Every line carries a UTC timestamp. Logs paths but never the
/// repository password or temporary secret contents.
/// </summary>
public static class AppLogger
{
    private static readonly object Gate = new();

    public static void Info(string message) => Write("INFO", message);

    public static void Warn(string message) => Write("WARN", message);

    public static void Error(string message, Exception? ex = null) =>
        Write("ERROR", ex is null ? message : $"{message}\n{ex}");

    private static void Write(string level, string message)
    {
        try
        {
            AppPaths.EnsureCreated();
            var line = $"{DateTimeOffset.UtcNow:O} [{level}] {message}{Environment.NewLine}";
            var file = Path.Combine(AppPaths.LogsDir, $"app-{DateTimeOffset.UtcNow:yyyy-MM-dd}.log");
            lock (Gate)
            {
                File.AppendAllText(file, line);
            }
        }
        catch
        {
            // Logging must never crash the app or, worse, the safety flow.
        }
    }
}

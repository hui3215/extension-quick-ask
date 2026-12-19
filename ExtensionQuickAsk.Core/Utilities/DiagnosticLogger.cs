using System.Diagnostics;

namespace ExtensionQuickAsk.Core.Utilities;

/// <summary>
/// Lightweight, secret-redacted rolling diagnostic log for connectivity tests and provider errors.
/// Never throws; silently no-ops if the log directory is inaccessible.
/// </summary>
public static class DiagnosticLogger
{
    private const long MaxLogBytes = 256 * 1024;
    private static readonly object SyncLock = new();
    private static string? _logFilePath;

    public static string DefaultLogFilePath =>
        _logFilePath ??= Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ExtensionQuickAsk",
            "diagnostics.log");

    public static void Log(string category, string message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return;
        }

        var safeMessage = SecretRedactor.Redact(message)
            .Replace("\r", " ", StringComparison.Ordinal)
            .Replace("\n", " ", StringComparison.Ordinal);
        var line = $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff}] [{category}] {safeMessage}";
        Debug.WriteLine(line);

        try
        {
            var path = DefaultLogFilePath;
            var dir = Path.GetDirectoryName(path);
            if (string.IsNullOrWhiteSpace(dir))
            {
                return;
            }

            lock (SyncLock)
            {
                Directory.CreateDirectory(dir);
                if (File.Exists(path) && new FileInfo(path).Length > MaxLogBytes)
                {
                    var backup = path + ".old";
                    File.Move(path, backup, overwrite: true);
                }

                File.AppendAllText(path, line + Environment.NewLine);
            }
        }
        catch
        {
            // Never fail user flows due to log write errors
        }
    }
}

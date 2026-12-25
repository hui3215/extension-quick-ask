using System.Diagnostics;
using System.Globalization;

namespace ExtensionQuickAsk.Core.Utilities;

/// <summary>
/// Lightweight, secret-redacted rolling diagnostic logger with an in-memory tail ring buffer.
/// Never throws; silently falls back to the ring buffer if the log directory is inaccessible.
/// </summary>
public static class DiagnosticLogger
{
    private const long DefaultMaxLogBytes = 512 * 1024;
    private const int MaxRotatedFiles = 5;
    private const int MaxBufferedEntries = 200;
    private const string PrimaryLogFileName = "quickask.log";
    private const string LegacyLogFileName = "diagnostics.log";

    private static readonly Lock SyncLock = new();
    private static readonly Queue<string> RingBuffer = new(MaxBufferedEntries);
    private static string? _configuredLogDirectory;
    private static long _maxLogBytes = DefaultMaxLogBytes;

    public static string LegacyLogDirectory =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ExtensionQuickAsk");

    public static string ActiveLogDirectory
    {
        get
        {
            lock (SyncLock)
            {
                return string.IsNullOrWhiteSpace(_configuredLogDirectory)
                    ? LegacyLogDirectory
                    : _configuredLogDirectory;
            }
        }
    }

    public static string DefaultLogFilePath
    {
        get
        {
            lock (SyncLock)
            {
                return string.IsNullOrWhiteSpace(_configuredLogDirectory)
                    ? Path.Combine(LegacyLogDirectory, LegacyLogFileName)
                    : Path.Combine(_configuredLogDirectory, PrimaryLogFileName);
            }
        }
    }

    public static void ConfigureLogDirectory(string? directory, long maxLogBytes = DefaultMaxLogBytes)
    {
        lock (SyncLock)
        {
            _configuredLogDirectory = string.IsNullOrWhiteSpace(directory) ? null : Path.GetFullPath(directory.Trim());
            _maxLogBytes = Math.Clamp(maxLogBytes, 4 * 1024, 10 * 1024 * 1024);
        }
    }

    public static void ResetConfigurationForTests()
    {
        lock (SyncLock)
        {
            _configuredLogDirectory = null;
            _maxLogBytes = DefaultMaxLogBytes;
            RingBuffer.Clear();
        }
    }

    public static void Log(string category, string message) =>
        WriteEntry("INFO", category, message);

    public static void LogInfo(string category, string message) =>
        WriteEntry("INFO", category, message);

    public static void LogWarning(string category, string message) =>
        WriteEntry("WARN", category, message);

    public static void LogError(string category, string message, Exception? exception = null)
    {
        var full = exception is null
            ? message
            : $"{message} | {exception.GetType().Name}: {exception.Message}";
        WriteEntry("ERROR", category, full);
    }

    public static IReadOnlyList<string> GetBufferedEntriesSnapshot()
    {
        lock (SyncLock)
        {
            return [.. RingBuffer];
        }
    }

    public static IReadOnlyList<string> GetAllLogFilePaths(bool includeLegacyDirectory = true)
    {
        string activeDir;
        string legacyDir;
        lock (SyncLock)
        {
            activeDir = string.IsNullOrWhiteSpace(_configuredLogDirectory)
                ? LegacyLogDirectory
                : _configuredLogDirectory;
            legacyDir = LegacyLogDirectory;
        }

        var results = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        CollectLogFilesFromDirectory(activeDir, results, seen);
        if (includeLegacyDirectory && !string.Equals(activeDir, legacyDir, StringComparison.OrdinalIgnoreCase))
        {
            CollectLogFilesFromDirectory(legacyDir, results, seen);
        }

        return results;
    }

    public static (int FileCount, long TotalBytes) GetLogStorageStats(bool includeLegacyDirectory = true)
    {
        var files = GetAllLogFilePaths(includeLegacyDirectory);
        long totalBytes = 0;
        var existingCount = 0;
        foreach (var path in files)
        {
            try
            {
                var info = new FileInfo(path);
                if (info.Exists)
                {
                    existingCount++;
                    totalBytes += info.Length;
                }
            }
            catch
            {
                // Ignore inaccessible files during summary stat scan
            }
        }

        return (existingCount, totalBytes);
    }

    private static void WriteEntry(string level, string category, string message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return;
        }

        var safeCategory = string.IsNullOrWhiteSpace(category) ? "General" : category.Trim();
        var safeMessage = SecretRedactor.Redact(message)
            .Replace("\r", " ", StringComparison.Ordinal)
            .Replace("\n", " ", StringComparison.Ordinal);
        var line = string.Create(
            CultureInfo.InvariantCulture,
            $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff}] [{level}] [{safeCategory}] {safeMessage}");
        Debug.WriteLine(line);

        try
        {
            lock (SyncLock)
            {
                if (RingBuffer.Count >= MaxBufferedEntries)
                {
                    RingBuffer.Dequeue();
                }

                RingBuffer.Enqueue(line);

                var path = string.IsNullOrWhiteSpace(_configuredLogDirectory)
                    ? Path.Combine(LegacyLogDirectory, LegacyLogFileName)
                    : Path.Combine(_configuredLogDirectory, PrimaryLogFileName);
                var dir = Path.GetDirectoryName(path);
                if (string.IsNullOrWhiteSpace(dir))
                {
                    return;
                }

                Directory.CreateDirectory(dir);
                RotateIfNeededLocked(path, _maxLogBytes);
                File.AppendAllText(path, line + Environment.NewLine);
            }
        }
        catch
        {
            // Never fail user flows due to log write errors
        }
    }

    private static void RotateIfNeededLocked(string activePath, long maxBytes)
    {
        if (!File.Exists(activePath))
        {
            return;
        }

        var info = new FileInfo(activePath);
        if (info.Length <= maxBytes)
        {
            return;
        }

        var dir = Path.GetDirectoryName(activePath) ?? string.Empty;
        var baseName = Path.GetFileNameWithoutExtension(activePath);
        var ext = Path.GetExtension(activePath);

        for (var i = MaxRotatedFiles; i >= 1; i--)
        {
            var src = i == 1
                ? activePath
                : Path.Combine(dir, string.Create(CultureInfo.InvariantCulture, $"{baseName}.{i - 1}{ext}"));
            var dst = Path.Combine(dir, string.Create(CultureInfo.InvariantCulture, $"{baseName}.{i}{ext}"));

            if (!File.Exists(src))
            {
                continue;
            }

            if (i == MaxRotatedFiles && File.Exists(dst))
            {
                File.Delete(dst);
            }

            File.Move(src, dst, overwrite: true);
        }
    }

    private static void CollectLogFilesFromDirectory(string directory, List<string> target, HashSet<string> seen)
    {
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
        {
            return;
        }

        try
        {
            foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.TopDirectoryOnly)
                .OrderBy(static p => p, StringComparer.OrdinalIgnoreCase))
            {
                var name = Path.GetFileName(file);
                var isLogFile = name.EndsWith(".log", StringComparison.OrdinalIgnoreCase) ||
                                name.EndsWith(".log.old", StringComparison.OrdinalIgnoreCase);
                if (!isLogFile)
                {
                    continue;
                }

                var full = Path.GetFullPath(file);
                if (seen.Add(full))
                {
                    target.Add(full);
                }
            }
        }
        catch
        {
            // Ignore directory enumeration failures
        }
    }
}

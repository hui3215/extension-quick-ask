using System.Globalization;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ExtensionQuickAsk.Core.Localization;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Rendering;
using ExtensionQuickAsk.Core.Serialization;
using ExtensionQuickAsk.Core.Storage;
using ExtensionQuickAsk.Core.Utilities;

namespace ExtensionQuickAsk.Core.Services;

/// <summary>
/// Exports a complete, strictly secret-redacted diagnostic bundle (.zip) containing all extension
/// rolling log files, runtime tail logs, environment info, redacted settings/provider summaries,
/// rendering telemetry, and redacted recent error metadata.
/// Never exports API keys, DPAPI blobs, conversation text, memories, or todo contents.
/// </summary>
public sealed class ExtensionLogExportService
{
    private readonly string _baseStorageDirectory;
    private readonly string _settingsFilePath;
    private readonly string _attachmentsDirectory;
    private readonly string _exportDirectory;
    private readonly IChatRepository _repository;
    private readonly RenderTelemetryService _renderTelemetry;
    private readonly string _appVersion;
    private readonly bool _isPackaged;
    private readonly Func<IReadOnlyList<string>> _logFilesProvider;
    private readonly Func<IReadOnlyList<string>> _bufferedEntriesProvider;

    public ExtensionLogExportService(
        string baseStorageDirectory,
        string settingsFilePath,
        string attachmentsDirectory,
        string exportDirectory,
        IChatRepository repository,
        RenderTelemetryService renderTelemetry,
        string appVersion,
        bool isPackaged = false,
        Func<IReadOnlyList<string>>? logFilesProvider = null,
        Func<IReadOnlyList<string>>? bufferedEntriesProvider = null)
    {
        _baseStorageDirectory = baseStorageDirectory ?? throw new ArgumentNullException(nameof(baseStorageDirectory));
        _settingsFilePath = settingsFilePath ?? throw new ArgumentNullException(nameof(settingsFilePath));
        _attachmentsDirectory = attachmentsDirectory ?? throw new ArgumentNullException(nameof(attachmentsDirectory));
        _exportDirectory = string.IsNullOrWhiteSpace(exportDirectory)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "QuickAskExports")
            : exportDirectory;
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _renderTelemetry = renderTelemetry ?? throw new ArgumentNullException(nameof(renderTelemetry));
        _appVersion = string.IsNullOrWhiteSpace(appVersion) ? "unknown" : appVersion.Trim();
        _isPackaged = isPackaged;
        _logFilesProvider = logFilesProvider ?? (() => DiagnosticLogger.GetAllLogFilePaths(includeLegacyDirectory: true));
        _bufferedEntriesProvider = bufferedEntriesProvider ?? DiagnosticLogger.GetBufferedEntriesSnapshot;
    }

    public string ExportDirectory => _exportDirectory;

    public LogExportResult ExportAllLogs(string? outputDirectory = null)
    {
        var targetDir = string.IsNullOrWhiteSpace(outputDirectory) ? _exportDirectory : outputDirectory.Trim();
        Directory.CreateDirectory(targetDir);

        var stamp = DateTimeOffset.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
        var finalZipPath = ResolveUniqueZipPath(targetDir, $"QuickAsk_Logs_{stamp}.zip");
        var tempZipPath = finalZipPath + $".{Guid.NewGuid():N}.tmp";

        DiagnosticLogger.LogInfo("LogExport", $"Exporting diagnostic log bundle to {Path.GetFileName(finalZipPath)}");

        var logFiles = _logFilesProvider();
        var bufferedEntries = _bufferedEntriesProvider();
        var dbDiag = SafeGetDatabaseDiagnostics();

        var logFileCount = 0;
        var diagnosticFileCount = 0;

        try
        {
            using (var zipStream = new FileStream(tempZipPath, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var archive = new ZipArchive(zipStream, ZipArchiveMode.Create, leaveOpen: false))
            {
                // 1. README
                WriteUtf8Entry(archive, "README.txt", CoreStrings.LogExportReadmeContent);
                diagnosticFileCount++;

                // 2. Environment & storage summary
                var envDto = BuildEnvironmentDto(dbDiag, logFiles);
                WriteUtf8Entry(
                    archive,
                    "environment.json",
                    JsonSerializer.Serialize(envDto, MaintenanceJsonContext.Default.LogExportEnvironmentDto));
                diagnosticFileCount++;

                // 3. Redacted settings.json snapshot
                var redactedSettingsJson = BuildRedactedSettingsJson();
                WriteUtf8Entry(archive, "settings-redacted.json", redactedSettingsJson);
                diagnosticFileCount++;

                // 4. Redacted provider / web search / AI tool summary
                var providersDto = BuildRedactedProvidersSnapshot();
                WriteUtf8Entry(
                    archive,
                    "providers-redacted.json",
                    JsonSerializer.Serialize(providersDto, MaintenanceJsonContext.Default.RedactedProvidersSnapshotDto));
                diagnosticFileCount++;

                // 5. Render telemetry
                WriteUtf8Entry(archive, "render-telemetry.md", _renderTelemetry.FormatMarkdownSummary());
                diagnosticFileCount++;

                // 6. Recent redacted error metadata (zero prompt/reply text)
                WriteUtf8Entry(
                    archive,
                    "recent-errors-redacted.json",
                    JsonSerializer.Serialize(dbDiag.RecentErrors, MaintenanceJsonContext.Default.ListRedactedErrorEntryDto));
                diagnosticFileCount++;

                // 7. All on-disk rolling log files (re-redacted line-by-line for defense in depth)
                var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var filePath in logFiles)
                {
                    if (!File.Exists(filePath))
                    {
                        continue;
                    }

                    var baseName = Path.GetFileName(filePath);
                    var entryFileName = EnsureUniqueEntryName(baseName, usedNames);
                    var content = ReadAndRedactTextFile(filePath);
                    WriteUtf8Entry(archive, $"logs/{entryFileName}", content);
                    logFileCount++;
                }

                // 8. In-memory tail buffer (always included if non-empty)
                if (bufferedEntries.Count > 0)
                {
                    var tailBuilder = new StringBuilder();
                    foreach (var line in bufferedEntries)
                    {
                        tailBuilder.AppendLine(SecretRedactor.Redact(line));
                    }

                    WriteUtf8Entry(archive, "logs/in-memory-tail.log", tailBuilder.ToString());
                    logFileCount++;
                }
            }

            File.Move(tempZipPath, finalZipPath, overwrite: true);
            var zipLength = new FileInfo(finalZipPath).Length;
            DiagnosticLogger.LogInfo(
                "LogExport",
                $"Exported {logFileCount} log files and {diagnosticFileCount} diagnostic summaries ({zipLength} bytes).");
            return new LogExportResult(finalZipPath, logFileCount, diagnosticFileCount, zipLength);
        }
        catch (Exception ex)
        {
            TryDeleteFile(tempZipPath);
            DiagnosticLogger.LogError("LogExport", "Failed to export diagnostic log bundle", ex);
            throw;
        }
    }

    private DatabaseDiagnosticsSnapshot SafeGetDatabaseDiagnostics()
    {
        try
        {
            return _repository.GetDiagnosticsSnapshot();
        }
        catch (Exception ex)
        {
            DiagnosticLogger.LogError("LogExport", "Failed to query database diagnostics snapshot", ex);
            return new DatabaseDiagnosticsSnapshot();
        }
    }

    private LogExportEnvironmentDto BuildEnvironmentDto(DatabaseDiagnosticsSnapshot dbDiag, IReadOnlyList<string> logFiles)
    {
        var dbPath = _repository is SqliteChatRepository sqliteRepo
            ? sqliteRepo.DatabasePath
            : Path.Combine(_baseStorageDirectory, "quickask.db");
        var walPath = dbPath + "-wal";

        long logsBytes = 0;
        foreach (var logPath in logFiles)
        {
            logsBytes += SafeFileLength(logPath);
        }

        return new LogExportEnvironmentDto
        {
            ExportedAtUtc = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture),
            AppVersion = _appVersion,
            RuntimeVersion = RuntimeInformation.FrameworkDescription,
            OsDescription = RuntimeInformation.OSDescription,
            ProcessArchitecture = RuntimeInformation.ProcessArchitecture.ToString(),
            IsPackaged = _isPackaged,
            BaseStorageDirectory = _baseStorageDirectory,
            ActiveLogDirectory = DiagnosticLogger.ActiveLogDirectory,
            DatabaseBytes = SafeFileLength(dbPath),
            DatabaseWalBytes = SafeFileLength(walPath),
            AttachmentsBytes = ComputeDirectorySize(_attachmentsDirectory),
            LogsBytes = logsBytes,
            EntityCounts = dbDiag.Counts,
        };
    }

    private string BuildRedactedSettingsJson()
    {
        if (string.IsNullOrWhiteSpace(_settingsFilePath) || !File.Exists(_settingsFilePath))
        {
            return "{}";
        }

        try
        {
            var raw = File.ReadAllText(_settingsFilePath, Encoding.UTF8);
            var root = JsonNode.Parse(raw);
            if (root is JsonObject rootObj)
            {
                SanitizeSettingsNode(rootObj);
                return SecretRedactor.Redact(rootObj.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            }

            return SecretRedactor.Redact(raw);
        }
        catch (Exception ex)
        {
            return $"{{\"error\": \"{SecretRedactor.Redact(ex.Message).Replace("\"", "'", StringComparison.Ordinal)}\"}}";
        }
    }

    private static void SanitizeSettingsNode(JsonObject obj)
    {
        // Supports both Toolkit nested format { "properties": { "quickask.xxx": { "value": ... } } } and flat format
        if (obj["properties"] is JsonObject props)
        {
            SanitizeSettingsMap(props);
        }

        SanitizeSettingsMap(obj);
    }

    private static void SanitizeSettingsMap(JsonObject map)
    {
        foreach (var kv in map.ToList())
        {
            var key = kv.Key;
            if (key.EndsWith("defaultSystemPrompt", StringComparison.OrdinalIgnoreCase))
            {
                RedactSettingEntry(kv.Value, static val =>
                {
                    if (string.IsNullOrWhiteSpace(val) || GlobalChatSettings.IsBuiltInDefaultSystemPrompt(val))
                    {
                        return "<built-in-default>";
                    }

                    return string.Create(CultureInfo.InvariantCulture, $"<custom-prompt-redacted length={val.Length}>");
                });
            }
            else if (key.EndsWith("httpProxy", StringComparison.OrdinalIgnoreCase))
            {
                RedactSettingEntry(kv.Value, RedactUrlCredentials);
            }
            else if (key.Contains("key", StringComparison.OrdinalIgnoreCase) ||
                     key.Contains("secret", StringComparison.OrdinalIgnoreCase) ||
                     key.Contains("token", StringComparison.OrdinalIgnoreCase) ||
                     key.Contains("password", StringComparison.OrdinalIgnoreCase))
            {
                RedactSettingEntry(kv.Value, static _ => SecretRedactor.RedactedPlaceholder);
            }
        }
    }

    private static void RedactSettingEntry(JsonNode? node, Func<string, string> transform)
    {
        if (node is JsonObject entryObj && entryObj["value"] is JsonValue valNode && valNode.TryGetValue<string>(out var strVal))
        {
            entryObj["value"] = transform(strVal);
        }
        else if (node is JsonValue directVal && directVal.TryGetValue<string>(out var directStr))
        {
            if (node.Parent is JsonObject parentObj)
            {
                var propName = node.GetPropertyName();
                parentObj[propName] = transform(directStr);
            }
        }
    }

    private RedactedProvidersSnapshotDto BuildRedactedProvidersSnapshot()
    {
        var dto = new RedactedProvidersSnapshotDto();
        try
        {
            foreach (var p in _repository.GetAllProviderConfigs())
            {
                dto.Providers.Add(new RedactedProviderSummaryDto
                {
                    ProviderId = p.ProviderId,
                    DisplayName = p.DisplayName,
                    Enabled = p.Enabled,
                    IsCustom = p.IsCustom,
                    Protocol = p.Protocol,
                    BaseUrl = RedactUrlCredentials(p.BaseUrl),
                    ProxyUrl = string.IsNullOrWhiteSpace(p.ProxyUrl) ? null : RedactUrlCredentials(p.ProxyUrl),
                    DefaultModel = p.DefaultModel,
                    ModelCount = p.GetEffectiveModels().Count,
                    HasApiKey = p.HasApiKey,
                    CustomHeaderNames = p.CustomHeaders is { Count: > 0 }
                        ? [.. p.CustomHeaders.Keys.OrderBy(static k => k, StringComparer.OrdinalIgnoreCase)]
                        : [],
                });
            }

            foreach (var w in _repository.GetAllWebSearchEngineConfigs())
            {
                dto.WebSearchEngines.Add(new RedactedWebSearchSummaryDto
                {
                    EngineId = w.EngineId,
                    BaseUrl = RedactUrlCredentials(w.BaseUrl),
                    HasApiKey = w.HasApiKey,
                });
            }

            foreach (var t in _repository.GetAllAiToolConfigs())
            {
                dto.AiTools.Add(new RedactedAiToolSummaryDto
                {
                    ToolId = t.ToolId,
                    Enabled = t.Enabled,
                    HasCustomConfig = !string.IsNullOrWhiteSpace(t.ConfigJson),
                });
            }
        }
        catch (Exception ex)
        {
            DiagnosticLogger.LogError("LogExport", "Failed to build redacted providers snapshot", ex);
        }

        return dto;
    }

    internal static string RedactUrlCredentials(string? rawUrl)
    {
        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            return string.Empty;
        }

        var trimmed = rawUrl.Trim();
        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            var builder = new UriBuilder(uri);
            if (!string.IsNullOrEmpty(builder.UserName) || !string.IsNullOrEmpty(builder.Password))
            {
                builder.UserName = SecretRedactor.RedactedPlaceholder;
                builder.Password = string.Empty;
            }

            return SecretRedactor.Redact(builder.Uri.AbsoluteUri);
        }

        return SecretRedactor.Redact(trimmed);
    }

    private static string ReadAndRedactTextFile(string filePath)
    {
        try
        {
            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            var sb = new StringBuilder();
            string? line;
            while ((line = reader.ReadLine()) is not null)
            {
                sb.AppendLine(SecretRedactor.Redact(line));
            }

            return sb.ToString();
        }
        catch (Exception ex)
        {
            return $"[Failed to read log file: {SecretRedactor.Redact(ex.Message)}]";
        }
    }

    private static void WriteUtf8Entry(ZipArchive archive, string entryName, string content)
    {
        var entry = archive.CreateEntry(entryName, CompressionLevel.Optimal);
        using var stream = entry.Open();
        using var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        writer.Write(content);
    }

    private static string EnsureUniqueEntryName(string baseName, HashSet<string> usedNames)
    {
        if (usedNames.Add(baseName))
        {
            return baseName;
        }

        var stem = Path.GetFileNameWithoutExtension(baseName);
        var ext = Path.GetExtension(baseName);
        for (var i = 2; i < 1000; i++)
        {
            var candidate = string.Create(CultureInfo.InvariantCulture, $"{stem}_{i}{ext}");
            if (usedNames.Add(candidate))
            {
                return candidate;
            }
        }

        return $"{stem}_{Guid.NewGuid():N}{ext}";
    }

    private static string ResolveUniqueZipPath(string directory, string fileName)
    {
        var candidate = Path.Combine(directory, fileName);
        if (!File.Exists(candidate))
        {
            return candidate;
        }

        var stem = Path.GetFileNameWithoutExtension(fileName);
        var ext = Path.GetExtension(fileName);
        for (var i = 2; i < 1000; i++)
        {
            var next = Path.Combine(directory, string.Create(CultureInfo.InvariantCulture, $"{stem}_{i}{ext}"));
            if (!File.Exists(next))
            {
                return next;
            }
        }

        return Path.Combine(directory, $"{stem}_{Guid.NewGuid():N}{ext}");
    }

    private static long SafeFileLength(string path)
    {
        try
        {
            return File.Exists(path) ? new FileInfo(path).Length : 0;
        }
        catch
        {
            return 0;
        }
    }

    private static long ComputeDirectorySize(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
        {
            return 0;
        }

        long total = 0;
        try
        {
            foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
            {
                total += SafeFileLength(file);
            }
        }
        catch
        {
        }

        return total;
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
        }
    }
}

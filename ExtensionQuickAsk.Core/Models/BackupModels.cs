using System.Text.Json.Serialization;

namespace ExtensionQuickAsk.Core.Models;

public static class BackupSecretModes
{
    public const string None = "none";
    public const string DpapiSameUser = "dpapiSameUser";
    public const string AesGcmPassphrase = "aesGcmPassphrase";
}

public sealed class BackupManifest
{
    public const string CurrentFormatId = "ExtensionQuickAsk.Backup";
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    public string FormatId { get; set; } = CurrentFormatId;

    public string CreatedAtUtc { get; set; } = string.Empty;

    public string AppVersion { get; set; } = string.Empty;

    public string SecretMode { get; set; } = BackupSecretModes.None;

    public BackupEntityCounts Counts { get; set; } = new();

    public List<BackupFileEntry> Files { get; set; } = [];
}

public sealed class BackupEntityCounts
{
    public int Sessions { get; set; }

    public int Messages { get; set; }

    public int Providers { get; set; }

    public int CustomProviders { get; set; }

    public int PromptTemplates { get; set; }

    public int Memories { get; set; }

    public int Todos { get; set; }

    public int TokenUsageRecords { get; set; }

    public int WebSearchConfigs { get; set; }

    public int AiToolConfigs { get; set; }

    public int AttachmentFiles { get; set; }

    public int CustomCorpusFiles { get; set; }
}

public sealed class BackupFileEntry
{
    public string RelativePath { get; set; } = string.Empty;

    public long SizeBytes { get; set; }

    public string Sha256 { get; set; } = string.Empty;
}

public sealed class BackupSecretsEnvelope
{
    public const string CurrentAlgorithm = "PBKDF2-SHA256-AES256-GCM";
    public const int CurrentIterations = 600_000;

    public string Algorithm { get; set; } = CurrentAlgorithm;

    public int Iterations { get; set; } = CurrentIterations;

    public string SaltBase64 { get; set; } = string.Empty;

    public string NonceBase64 { get; set; } = string.Empty;

    public string CiphertextBase64 { get; set; } = string.Empty;

    public string TagBase64 { get; set; } = string.Empty;
}

public sealed class BackupSecretsPayload
{
    public Dictionary<string, string> ProviderKeys { get; set; } = [];

    public Dictionary<string, string> WebSearchKeys { get; set; } = [];
}

public sealed record BackupOptions(
    bool IncludeApiKeys = true,
    string? Passphrase = null,
    string? OutputDirectory = null);

public sealed record BackupCreateResult(
    string ZipFilePath,
    long FileSizeBytes,
    string SecretMode,
    BackupEntityCounts Counts,
    int ExportedSecretCount);

public sealed record BackupInspectResult(
    bool IsValid,
    string? ErrorMessage,
    string ZipFilePath,
    long FileSizeBytes,
    BackupManifest? Manifest)
{
    [JsonIgnore]
    public bool RequiresPassphrase =>
        IsValid &&
        Manifest is not null &&
        string.Equals(Manifest.SecretMode, BackupSecretModes.AesGcmPassphrase, StringComparison.OrdinalIgnoreCase);
}

public sealed record BackupRestoreResult(
    BackupManifest Manifest,
    int RestoredSecretCount,
    int RemappedAttachmentCount,
    IReadOnlyList<string> UnreadableSecretProviders,
    IReadOnlyList<string> UnreadableSecretSearchEngines);

public sealed record LogExportResult(
    string ZipFilePath,
    int LogFileCount,
    int DiagnosticFileCount,
    long TotalBytes);

public sealed class DatabaseDiagnosticsSnapshot
{
    public BackupEntityCounts Counts { get; set; } = new();

    public List<RedactedErrorEntryDto> RecentErrors { get; set; } = [];
}

public sealed class RedactedErrorEntryDto
{
    public string Scope { get; set; } = string.Empty;

    public string TimestampUtc { get; set; } = string.Empty;

    public string ProviderId { get; set; } = string.Empty;

    public string Model { get; set; } = string.Empty;

    public string Message { get; set; } = string.Empty;
}

public sealed class LogExportEnvironmentDto
{
    public string ExportedAtUtc { get; set; } = string.Empty;

    public string AppVersion { get; set; } = string.Empty;

    public string RuntimeVersion { get; set; } = string.Empty;

    public string OsDescription { get; set; } = string.Empty;

    public string ProcessArchitecture { get; set; } = string.Empty;

    public bool IsPackaged { get; set; }

    public string BaseStorageDirectory { get; set; } = string.Empty;

    public string ActiveLogDirectory { get; set; } = string.Empty;

    public long DatabaseBytes { get; set; }

    public long DatabaseWalBytes { get; set; }

    public long AttachmentsBytes { get; set; }

    public long LogsBytes { get; set; }

    public BackupEntityCounts EntityCounts { get; set; } = new();
}

public sealed class RedactedProvidersSnapshotDto
{
    public List<RedactedProviderSummaryDto> Providers { get; set; } = [];

    public List<RedactedWebSearchSummaryDto> WebSearchEngines { get; set; } = [];

    public List<RedactedAiToolSummaryDto> AiTools { get; set; } = [];
}

public sealed class RedactedProviderSummaryDto
{
    public string ProviderId { get; set; } = string.Empty;

    public string DisplayName { get; set; } = string.Empty;

    public bool Enabled { get; set; }

    public bool IsCustom { get; set; }

    public string Protocol { get; set; } = string.Empty;

    public string BaseUrl { get; set; } = string.Empty;

    public string? ProxyUrl { get; set; }

    public string DefaultModel { get; set; } = string.Empty;

    public int ModelCount { get; set; }

    public bool HasApiKey { get; set; }

    public List<string> CustomHeaderNames { get; set; } = [];
}

public sealed class RedactedWebSearchSummaryDto
{
    public string EngineId { get; set; } = string.Empty;

    public string BaseUrl { get; set; } = string.Empty;

    public bool HasApiKey { get; set; }
}

public sealed class RedactedAiToolSummaryDto
{
    public string ToolId { get; set; } = string.Empty;

    public bool Enabled { get; set; }

    public bool HasCustomConfig { get; set; }
}

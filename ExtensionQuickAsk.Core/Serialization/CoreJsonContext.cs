using System.Text.Json.Serialization;
using ExtensionQuickAsk.Core.Catalog;
using ExtensionQuickAsk.Core.Models;

namespace ExtensionQuickAsk.Core.Serialization;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    WriteIndented = false)]
[JsonSerializable(typeof(List<string>))]
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(Dictionary<string, string>))]
[JsonSerializable(typeof(List<AiModelInfo>))]
[JsonSerializable(typeof(AiModelInfo))]
[JsonSerializable(typeof(ModelCatalogCacheMeta))]
[JsonSerializable(typeof(List<PersistedAttachmentMeta>))]
[JsonSerializable(typeof(PersistedAttachmentMeta))]
[JsonSerializable(typeof(UserMemory))]
[JsonSerializable(typeof(List<UserMemory>))]
[JsonSerializable(typeof(MemoryBackupPayload))]
[JsonSerializable(typeof(ExtractedMemoryDto))]
[JsonSerializable(typeof(List<ExtractedMemoryDto>))]
[JsonSerializable(typeof(ExtractedTodoDto))]
[JsonSerializable(typeof(List<ExtractedTodoDto>))]
[JsonSerializable(typeof(ExecutionTraceSearchHit))]
[JsonSerializable(typeof(List<ExecutionTraceSearchHit>))]
[JsonSerializable(typeof(ExecutionTraceNode))]
[JsonSerializable(typeof(List<ExecutionTraceNode>))]
internal sealed partial class CoreJsonContext : JsonSerializerContext
{
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    WriteIndented = true)]
[JsonSerializable(typeof(BackupManifest))]
[JsonSerializable(typeof(BackupEntityCounts))]
[JsonSerializable(typeof(BackupFileEntry))]
[JsonSerializable(typeof(List<BackupFileEntry>))]
[JsonSerializable(typeof(BackupSecretsEnvelope))]
[JsonSerializable(typeof(BackupSecretsPayload))]
[JsonSerializable(typeof(DatabaseDiagnosticsSnapshot))]
[JsonSerializable(typeof(RedactedErrorEntryDto))]
[JsonSerializable(typeof(List<RedactedErrorEntryDto>))]
[JsonSerializable(typeof(LogExportEnvironmentDto))]
[JsonSerializable(typeof(RedactedProvidersSnapshotDto))]
[JsonSerializable(typeof(RedactedProviderSummaryDto))]
[JsonSerializable(typeof(List<RedactedProviderSummaryDto>))]
[JsonSerializable(typeof(RedactedWebSearchSummaryDto))]
[JsonSerializable(typeof(List<RedactedWebSearchSummaryDto>))]
[JsonSerializable(typeof(RedactedAiToolSummaryDto))]
[JsonSerializable(typeof(List<RedactedAiToolSummaryDto>))]
internal sealed partial class MaintenanceJsonContext : JsonSerializerContext
{
}

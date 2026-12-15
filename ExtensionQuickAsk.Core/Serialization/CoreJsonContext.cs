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
internal sealed partial class CoreJsonContext : JsonSerializerContext
{
}

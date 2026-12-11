using System.Text.Json.Serialization;
using ExtensionQuickAsk.Core.Models;

namespace ExtensionQuickAsk.Core.Serialization;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    WriteIndented = false)]
[JsonSerializable(typeof(List<string>))]
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(List<AiModelInfo>))]
[JsonSerializable(typeof(AiModelInfo))]
internal sealed partial class CoreJsonContext : JsonSerializerContext
{
}

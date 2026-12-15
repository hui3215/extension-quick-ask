using System.Text.Json.Serialization;

namespace ExtensionQuickAsk.Core.Providers;

internal sealed class OpenAiChatRequestDto
{
    [JsonPropertyName("model")]
    public string Model { get; set; } = string.Empty;

    [JsonPropertyName("messages")]
    public List<OpenAiMessageDto> Messages { get; set; } = [];

    [JsonPropertyName("stream")]
    public bool Stream { get; set; } = true;

    [JsonPropertyName("temperature")]
    public double? Temperature { get; set; }

    [JsonPropertyName("max_tokens")]
    public int? MaxTokens { get; set; }

    [JsonPropertyName("max_completion_tokens")]
    public int? MaxCompletionTokens { get; set; }

    [JsonPropertyName("reasoning_effort")]
    public string? ReasoningEffort { get; set; }

    [JsonPropertyName("thinking")]
    public OpenAiThinkingToggleDto? Thinking { get; set; }

    [JsonPropertyName("stream_options")]
    public OpenAiStreamOptionsDto? StreamOptions { get; set; }
}

internal sealed class OpenAiThinkingToggleDto
{
    [JsonPropertyName("type")]
    public string Type { get; set; } = "enabled";
}

internal sealed class OpenAiStreamOptionsDto
{
    [JsonPropertyName("include_usage")]
    public bool IncludeUsage { get; set; } = true;
}

internal sealed class OpenAiMessageDto
{
    [JsonPropertyName("role")]
    public string Role { get; set; } = string.Empty;

    [JsonPropertyName("content")]
    public string Content { get; set; } = string.Empty;
}

internal sealed class OpenAiResponsesRequestDto
{
    [JsonPropertyName("model")]
    public string Model { get; set; } = string.Empty;

    [JsonPropertyName("instructions")]
    public string? Instructions { get; set; }

    [JsonPropertyName("input")]
    public List<OpenAiMessageDto> Input { get; set; } = [];

    [JsonPropertyName("stream")]
    public bool Stream { get; set; } = true;

    [JsonPropertyName("temperature")]
    public double? Temperature { get; set; }

    [JsonPropertyName("max_output_tokens")]
    public int? MaxOutputTokens { get; set; }

    [JsonPropertyName("reasoning")]
    public OpenAiResponsesReasoningDto? Reasoning { get; set; }
}

internal sealed class OpenAiResponsesReasoningDto
{
    [JsonPropertyName("effort")]
    public string Effort { get; set; } = "medium";
}

internal sealed class AnthropicRequestDto
{
    [JsonPropertyName("model")]
    public string Model { get; set; } = string.Empty;

    [JsonPropertyName("max_tokens")]
    public int MaxTokens { get; set; } = 8192;

    [JsonPropertyName("system")]
    public string? System { get; set; }

    [JsonPropertyName("messages")]
    public List<OpenAiMessageDto> Messages { get; set; } = [];

    [JsonPropertyName("temperature")]
    public double? Temperature { get; set; }

    [JsonPropertyName("thinking")]
    public AnthropicThinkingDto? Thinking { get; set; }

    [JsonPropertyName("output_config")]
    public AnthropicOutputConfigDto? OutputConfig { get; set; }

    [JsonPropertyName("stream")]
    public bool Stream { get; set; } = true;
}

internal sealed class AnthropicThinkingDto
{
    [JsonPropertyName("type")]
    public string Type { get; set; } = "adaptive";

    [JsonPropertyName("budget_tokens")]
    public int? BudgetTokens { get; set; }
}

internal sealed class AnthropicOutputConfigDto
{
    [JsonPropertyName("effort")]
    public string Effort { get; set; } = "medium";
}

internal sealed class GeminiRequestDto
{
    [JsonPropertyName("systemInstruction")]
    public GeminiContentDto? SystemInstruction { get; set; }

    [JsonPropertyName("contents")]
    public List<GeminiContentDto> Contents { get; set; } = [];

    [JsonPropertyName("generationConfig")]
    public GeminiGenerationConfigDto? GenerationConfig { get; set; }
}

internal sealed class GeminiContentDto
{
    [JsonPropertyName("role")]
    public string? Role { get; set; }

    [JsonPropertyName("parts")]
    public List<GeminiPartDto> Parts { get; set; } = [];
}

internal sealed class GeminiPartDto
{
    [JsonPropertyName("text")]
    public string Text { get; set; } = string.Empty;
}

internal sealed class GeminiGenerationConfigDto
{
    [JsonPropertyName("temperature")]
    public double? Temperature { get; set; }

    [JsonPropertyName("maxOutputTokens")]
    public int? MaxOutputTokens { get; set; }

    [JsonPropertyName("thinkingConfig")]
    public GeminiThinkingConfigDto? ThinkingConfig { get; set; }
}

internal sealed class GeminiThinkingConfigDto
{
    [JsonPropertyName("thinkingLevel")]
    public string? ThinkingLevel { get; set; }

    [JsonPropertyName("thinkingBudget")]
    public int? ThinkingBudget { get; set; }

    [JsonPropertyName("includeThoughts")]
    public bool? IncludeThoughts { get; set; }
}

[JsonSourceGenerationOptions(
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    WriteIndented = false)]
[JsonSerializable(typeof(OpenAiChatRequestDto))]
[JsonSerializable(typeof(OpenAiThinkingToggleDto))]
[JsonSerializable(typeof(OpenAiStreamOptionsDto))]
[JsonSerializable(typeof(OpenAiResponsesRequestDto))]
[JsonSerializable(typeof(OpenAiResponsesReasoningDto))]
[JsonSerializable(typeof(AnthropicRequestDto))]
[JsonSerializable(typeof(AnthropicThinkingDto))]
[JsonSerializable(typeof(AnthropicOutputConfigDto))]
[JsonSerializable(typeof(GeminiRequestDto))]
[JsonSerializable(typeof(GeminiThinkingConfigDto))]
internal sealed partial class ProviderJsonContext : JsonSerializerContext
{
}

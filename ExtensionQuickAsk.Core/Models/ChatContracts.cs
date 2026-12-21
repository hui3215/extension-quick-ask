using ExtensionQuickAsk.Core.Catalog;

namespace ExtensionQuickAsk.Core.Models;

public sealed record ChatTurn(
    int TurnIndex,
    ChatMessage? UserMessage,
    ChatMessage? AssistantMessage,
    long CreatedAtUtc);

public enum AiChunkKind
{
    Content = 0,
    Reasoning = 1,
    Usage = 2,
    ToolCall = 3,
}

public sealed record AiToolDefinition(
    string Name,
    string Description,
    string ParametersJsonSchema);

public sealed record AiToolCall(
    string CallId,
    string Name,
    string ArgumentsJson,
    string? ThoughtSignature = null);

public readonly record struct AiStreamChunk(
    AiChunkKind Kind,
    string Text,
    int InputTokens = 0,
    int OutputTokens = 0,
    int CachedTokens = 0,
    string? ToolCallId = null,
    string? ToolName = null,
    string? ToolArgumentsJson = null,
    string? ThoughtSignature = null,
    int ThoughtsTokens = 0);

public enum AiToolChoiceMode
{
    Auto = 0,
    None = 1,
}

public sealed record AiChatMessage(
    string Role,
    string Content,
    IReadOnlyList<ChatAttachment>? Attachments = null,
    IReadOnlyList<AiToolCall>? ToolCalls = null,
    string? ToolCallId = null,
    string? ToolName = null,
    string? ThoughtSignature = null,
    string? ReasoningContent = null);

public sealed record AiChatRequest(
    string Model,
    string? SystemPrompt,
    IReadOnlyList<AiChatMessage> Messages,
    double? Temperature,
    IReadOnlyList<AiToolDefinition>? Tools = null,
    int? MaxOutputTokens = null,
    string? ReasoningEffort = null,
    bool IsReasoningEffortExplicit = false,
    ReasoningMappingStrategy ReasoningStrategy = ReasoningMappingStrategy.None,
    IReadOnlyDictionary<string, int>? ReasoningBudgetTokens = null,
    bool SupportsTemperature = true,
    AiToolChoiceMode ToolChoice = AiToolChoiceMode.Auto);

public sealed record ConnectionTestResult(
    bool Success,
    string Message,
    long ElapsedMs,
    int? HttpStatusCode = null);

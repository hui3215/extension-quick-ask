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
}

public readonly record struct AiStreamChunk(
    AiChunkKind Kind,
    string Text,
    int InputTokens = 0,
    int OutputTokens = 0,
    int CachedTokens = 0);

public sealed record AiChatMessage(
    string Role,
    string Content,
    IReadOnlyList<ChatAttachment>? Attachments = null);

public sealed record AiChatRequest(
    string Model,
    string? SystemPrompt,
    IReadOnlyList<AiChatMessage> Messages,
    double Temperature);

public sealed record ConnectionTestResult(
    bool Success,
    string Message,
    long ElapsedMs,
    int? HttpStatusCode = null);

namespace ExtensionQuickAsk.Core.Models;

public enum MessageStatus
{
    Complete = 0,
    Streaming = 1,
    Paused = 2,
    Error = 3,
}

public static class ChatMessageRole
{
    public const string User = "user";
    public const string Assistant = "assistant";
    public const string Tool = "tool";
    public const string SystemDivider = "system_divider";
    public const string ContextSummary = "context_summary";
}

public sealed class ChatMessage
{
    public long Id { get; set; }

    public string SessionId { get; set; } = string.Empty;

    public int TurnIndex { get; set; }

    public string Role { get; set; } = ChatMessageRole.User;

    public string Content { get; set; } = string.Empty;

    public string? ReasoningContent { get; set; }

    public string? ProviderId { get; set; }

    public string? Model { get; set; }

    public MessageStatus Status { get; set; } = MessageStatus.Complete;

    public string? ErrorMessage { get; set; }

    public long ElapsedMs { get; set; }

    public int InputTokens { get; set; }

    public int OutputTokens { get; set; }

    public int CachedTokens { get; set; }

    public string? AttachmentsJson { get; set; }

    public string? ExecutionTraceJson { get; set; }

    public long CreatedAtUtc { get; set; }

    public long UpdatedAtUtc { get; set; }
}

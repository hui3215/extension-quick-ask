using ExtensionQuickAsk.Core.Models;

namespace ExtensionQuickAsk.Core.Services;

public sealed record ChatRuntimeSnapshot(
    string SessionId,
    long ActiveMessageId,
    SessionRunStatus Status,
    string CurrentContent,
    string? CurrentReasoning,
    string? ErrorMessage,
    long ElapsedMs,
    int InputTokens = 0,
    int OutputTokens = 0,
    int CachedTokens = 0,
    string? ActiveToolStatus = null,
    IReadOnlyList<ExecutionTraceNode>? TraceNodes = null,
    int TraceRevision = 0)
{
    public int TotalGeneratedChars => (CurrentContent?.Length ?? 0) + (CurrentReasoning?.Length ?? 0);

    public double TokensPerSecond =>
        OutputTokens > 0 && ElapsedMs >= 200 ? OutputTokens / (ElapsedMs / 1000.0) : 0.0;
}

public sealed record SessionUpdateInfo(
    string SessionId,
    SessionRunStatus Status,
    bool IsContentDelta,
    bool RequiresListRefresh);

public sealed record BackgroundNotificationInfo(
    string SessionId,
    string SessionTitle,
    SessionRunStatus Status,
    string Summary);

public sealed record DockStatusSummary(
    int StreamingCount,
    int UnreadCount,
    int ErrorCount,
    int PausedCount,
    ChatSession? PrimaryFocusSession,
    ChatRuntimeSnapshot? PrimaryFocusSnapshot)
{
    public bool IsAllIdle => StreamingCount == 0 && UnreadCount == 0 && ErrorCount == 0 && PausedCount == 0;

    public int TotalAttentionCount => StreamingCount + UnreadCount + ErrorCount;
}

using ExtensionQuickAsk.Core.Models;

namespace ExtensionQuickAsk.Core.Storage;

public sealed record SessionTurnsPage(
    IReadOnlyList<ChatTurn> Turns,
    bool HasMore,
    int TotalTurnCount);

public interface IChatRepository : IDisposable
{
    void Initialize();

    // Provider configs
    IReadOnlyList<ProviderConfig> GetAllProviderConfigs();

    ProviderConfig GetProviderConfig(string providerId);

    void SaveProviderConfig(ProviderConfig config);

    bool DeleteCustomProvider(string providerId);

    // Prompt templates
    IReadOnlyList<PromptTemplate> GetAllPromptTemplates();

    void SavePromptTemplate(PromptTemplate promptTemplate);

    bool DeletePromptTemplate(string templateId);

    void ResetBuiltInPromptTemplates();

    // Sessions
    ChatSession CreateSession(ChatSession session);

    ChatSession? GetSession(string sessionId);

    IReadOnlyList<ChatSession> QuerySessions(string? searchQuery = null, string? filterId = null, int limit = 100);

    int GetSessionCount();

    void UpdateSessionMetadata(ChatSession session);

    void UpdateSessionState(
        string sessionId,
        SessionRunStatus status,
        string? lastError,
        int unreadCount,
        long updatedAtUtc);

    void MarkSessionRead(string sessionId);

    void SetSessionPinned(string sessionId, bool isPinned);

    void RenameSession(string sessionId, string newTitle, bool isTemporary = false);

    void UpdateSessionModel(string sessionId, string providerId, string model);

    void SetContextBoundary(string sessionId, long boundaryMessageId);

    void ClearSessionMessages(string sessionId);

    void DeleteSession(string sessionId);

    void DeleteAllSessions();

    void RecoverInterruptedStreamingSessions();

    // Messages & pagination
    int GetNextTurnIndex(string sessionId);

    ChatMessage AddMessage(ChatMessage message);

    void UpdateMessage(
        long messageId,
        string content,
        string? reasoningContent,
        MessageStatus status,
        string? errorMessage,
        long elapsedMs,
        long updatedAtUtc,
        string? sessionPreview = null,
        int? inputTokens = null,
        int? outputTokens = null,
        int? cachedTokens = null,
        string? attachmentsJson = null);

    void DeleteMessage(long messageId, string sessionId);

    ChatMessage? GetLastMessage(string sessionId, string? role = null);

    IReadOnlyList<ChatMessage> GetRecentMessagesForDisplay(string sessionId, int maxTurns);

    IReadOnlyList<ChatMessage> GetMessagesForContext(string sessionId, long afterMessageId, int maxTurns);

    IReadOnlyList<ChatMessage> GetAllMessagesForExport(string sessionId);

    SessionTurnsPage GetSessionTurnsPage(
        string sessionId,
        int? beforeTurnIndex,
        int pageSize,
        string? searchQuery = null);

    ChatTurn? GetTurn(string sessionId, int turnIndex);

    IReadOnlyDictionary<string, ChatTurn> GetLatestTurnsBySessionIds(IReadOnlyList<string> sessionIds);
}

using ExtensionQuickAsk.Core.Models;

namespace ExtensionQuickAsk.Core.Storage;

public sealed record SessionTurnsPage(
    IReadOnlyList<ChatTurn> Turns,
    bool HasMore,
    int TotalTurnCount);

public interface ITokenUsageRepository
{
    void RecordTokenUsage(TokenUsageRecord record);

    TokenUsageQuickSummary GetQuickTokenSummary();

    TokenUsageReport QueryTokenUsageReport(
        TokenUsageTimeRange range,
        string? searchQuery = null,
        int trendDays = 14);

    TokenUsageDashboardData QueryTokenUsageDashboard(
        TokenTrendWindow trendWindow = TokenTrendWindow.Last7Days,
        DateOnly? referenceToday = null);

    IReadOnlyList<TokenUsageRecord> QueryTokenUsageRecordsForExport(
        TokenUsageTimeRange range,
        string? searchQuery = null);

    void ResetTokenUsageHistory();
}

public interface IMemoryRepository
{
    UserMemory SaveMemory(UserMemory memory);

    UserMemory? GetMemory(string memoryId);

    IReadOnlyList<UserMemory> QueryMemories(string? searchQuery = null, string? filterId = null, int limit = 200);

    IReadOnlyList<UserMemory> GetPinnedEnabledMemories();

    IReadOnlyList<UserMemory> GetEnabledNonPinnedMemories(int limit = 200);

    IReadOnlyList<UserMemory> SearchEnabledMemoriesByFts(IReadOnlyList<string> phrases, int limit = 40);

    void SetMemoryEnabled(string memoryId, bool isEnabled);

    void SetMemoryPinned(string memoryId, bool isPinned);

    bool DeleteMemory(string memoryId);

    void RecordMemoriesUsed(IReadOnlyList<string> memoryIds, long usedAtUtc);

    MemorySummaryCounts GetMemorySummaryCounts();

    (int Added, int Skipped) ImportMemories(IReadOnlyList<UserMemory> incoming);
}

public interface ITodoRepository
{
    TodoItem SaveTodo(TodoItem todo);

    TodoItem? GetTodo(string todoId);

    IReadOnlyList<TodoItem> QueryTodos(string? searchQuery = null, string? filterId = null, int limit = 200);

    void SetTodoStatus(string todoId, TodoStatus status);

    void SetTodoPriority(string todoId, TodoPriority priority);

    bool DeleteTodo(string todoId);

    int DeleteCompletedTodos();

    IReadOnlyList<TodoItem> GetDueUnremindedTodos(long nowUtcMs);

    void MarkTodoReminded(string todoId);

    TodoSummaryCounts GetTodoSummaryCounts(DateTimeOffset? nowLocal = null);

    (int Added, int Skipped) ImportTodosDeduplicated(IReadOnlyList<TodoItem> incoming);
}

public interface IWebSearchConfigRepository
{
    IReadOnlyList<WebSearchEngineConfig> GetAllWebSearchEngineConfigs();

    WebSearchEngineConfig GetWebSearchEngineConfig(string engineId);

    void SaveWebSearchEngineConfig(WebSearchEngineConfig config);
}

public interface IAiToolConfigRepository
{
    IReadOnlyList<AiToolConfig> GetAllAiToolConfigs();

    AiToolConfig GetAiToolConfig(string toolId);

    void SaveAiToolConfig(AiToolConfig config);

    void SetAiToolEnabled(string toolId, bool enabled);

    void SetAiToolGroupEnabled(string groupId, bool enabled);

    void ResetAllAiToolConfigs();
}

public interface IChatRepository : ITokenUsageRepository, IMemoryRepository, ITodoRepository, IWebSearchConfigRepository, IAiToolConfigRepository, IDisposable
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

    IReadOnlyDictionary<string, ChatSession> GetSessionsByIds(IReadOnlyList<string> sessionIds);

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

    void SetSessionUseMemory(string sessionId, bool useMemory);

    void SetSessionUseWebSearch(string sessionId, bool useWebSearch);

    void SetSessionUseReasoning(string sessionId, bool? useReasoning);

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
        string? attachmentsJson = null,
        string? executionTraceJson = null);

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

    // Maintenance, diagnostics & backup
    DatabaseDiagnosticsSnapshot GetDiagnosticsSnapshot();

    void CreateConsistentBackupTo(string destinationDbPath);
}

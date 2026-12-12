using System.Globalization;
using System.Text;
using System.Text.Json;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Serialization;
using Microsoft.Data.Sqlite;

namespace ExtensionQuickAsk.Core.Storage;

public sealed class SqliteChatRepository : IChatRepository
{
    private readonly string _databasePath;
    private readonly string _connectionString;
    private readonly Lock _writeLock = new();
    private bool _ftsEnabled;
    private bool _initialized;

    public SqliteChatRepository(string databasePath)
    {
        _databasePath = databasePath ?? throw new ArgumentNullException(nameof(databasePath));
        var dir = Path.GetDirectoryName(_databasePath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = _databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared,
            Pooling = true,
            DefaultTimeout = 10,
        }.ToString();
    }

    public string DatabasePath => _databasePath;

    public void Initialize()
    {
        lock (_writeLock)
        {
            if (_initialized)
            {
                return;
            }

            using var conn = OpenConnection();
            _ftsEnabled = SqliteSchemaInitializer.Initialize(conn);
            _initialized = true;
        }
    }

    public IReadOnlyList<ProviderConfig> GetAllProviderConfigs()
    {
        EnsureInitialized();
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT ProviderId, DisplayName, Enabled, BaseUrl, DefaultModel, PresetModelsJson, EncryptedApiKey, ApiKeyHint, UpdatedAtUtc, ModelsJson
            FROM ProviderConfigs
            ORDER BY CASE ProviderId
                WHEN 'openai' THEN 0
                WHEN 'anthropic' THEN 1
                WHEN 'deepseek' THEN 2
                WHEN 'gemini' THEN 3
                WHEN 'zhipu' THEN 4
                ELSE 99
            END;
            """;

        var list = new List<ProviderConfig>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            list.Add(ReadProviderConfig(reader));
        }

        return list;
    }

    public ProviderConfig GetProviderConfig(string providerId)
    {
        EnsureInitialized();
        var normalizedId = AiProviderMetadata.ParseProviderId(providerId).ToProviderId();
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT ProviderId, DisplayName, Enabled, BaseUrl, DefaultModel, PresetModelsJson, EncryptedApiKey, ApiKeyHint, UpdatedAtUtc, ModelsJson
            FROM ProviderConfigs
            WHERE ProviderId = $id;
            """;
        cmd.Parameters.AddWithValue("$id", normalizedId);
        using var reader = cmd.ExecuteReader();
        if (reader.Read())
        {
            return ReadProviderConfig(reader);
        }

        return AiProviderMetadata.CreateDefaultConfig(AiProviderMetadata.ParseProviderId(normalizedId));
    }

    public void SaveProviderConfig(ProviderConfig config)
    {
        EnsureInitialized();
        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO ProviderConfigs
                    (ProviderId, DisplayName, Enabled, BaseUrl, DefaultModel, PresetModelsJson, ModelsJson, EncryptedApiKey, ApiKeyHint, UpdatedAtUtc)
                VALUES
                    ($id, $displayName, $enabled, $baseUrl, $defaultModel, $presets, $modelsJson, $encKey, $hint, $updated)
                ON CONFLICT(ProviderId) DO UPDATE SET
                    DisplayName = excluded.DisplayName,
                    Enabled = excluded.Enabled,
                    BaseUrl = excluded.BaseUrl,
                    DefaultModel = excluded.DefaultModel,
                    PresetModelsJson = excluded.PresetModelsJson,
                    ModelsJson = excluded.ModelsJson,
                    EncryptedApiKey = excluded.EncryptedApiKey,
                    ApiKeyHint = excluded.ApiKeyHint,
                    UpdatedAtUtc = excluded.UpdatedAtUtc;
                """;
            var effectiveModels = config.GetEffectiveModels().ToList();
            var effectivePresets = effectiveModels.Select(m => m.Id).ToList();
            cmd.Parameters.AddWithValue("$id", config.ProviderId);
            cmd.Parameters.AddWithValue("$displayName", config.DisplayName);
            cmd.Parameters.AddWithValue("$enabled", config.Enabled ? 1 : 0);
            cmd.Parameters.AddWithValue("$baseUrl", config.BaseUrl.Trim());
            cmd.Parameters.AddWithValue("$defaultModel", config.DefaultModel.Trim());
            cmd.Parameters.AddWithValue("$presets", JsonSerializer.Serialize(effectivePresets, CoreJsonContext.Default.ListString));
            cmd.Parameters.AddWithValue("$modelsJson", JsonSerializer.Serialize(effectiveModels, CoreJsonContext.Default.ListAiModelInfo));
            cmd.Parameters.AddWithValue("$encKey", (object?)config.EncryptedApiKey ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$hint", (object?)config.ApiKeyHint ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$updated", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            cmd.ExecuteNonQuery();
        }
    }

    public ChatSession CreateSession(ChatSession session)
    {
        EnsureInitialized();
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (string.IsNullOrWhiteSpace(session.Id))
        {
            session.Id = Guid.NewGuid().ToString("N");
        }

        if (session.CreatedAtUtc == 0)
        {
            session.CreatedAtUtc = now;
        }

        if (session.UpdatedAtUtc == 0)
        {
            session.UpdatedAtUtc = now;
        }

        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO Sessions
                    (Id, Title, IsTitleAutoGenerated, IsTemporary, IsPinned, ProviderId, Model, SystemPrompt,
                     Status, LastError, UnreadCount, MessageCount, TurnCount, LastMessagePreview,
                     ContextBoundaryId, CreatedAtUtc, UpdatedAtUtc)
                VALUES
                    ($id, $title, $autoTitle, $isTemp, $isPinned, $providerId, $model, $sysPrompt,
                     $status, $lastError, $unread, $msgCount, $turnCount, $preview,
                     $boundary, $created, $updated);
                """;
            cmd.Parameters.AddWithValue("$id", session.Id);
            cmd.Parameters.AddWithValue("$title", session.Title);
            cmd.Parameters.AddWithValue("$autoTitle", session.IsTitleAutoGenerated ? 1 : 0);
            cmd.Parameters.AddWithValue("$isTemp", session.IsTemporary ? 1 : 0);
            cmd.Parameters.AddWithValue("$isPinned", session.IsPinned ? 1 : 0);
            cmd.Parameters.AddWithValue("$providerId", session.ProviderId);
            cmd.Parameters.AddWithValue("$model", session.Model);
            cmd.Parameters.AddWithValue("$sysPrompt", (object?)session.SystemPrompt ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$status", (int)session.Status);
            cmd.Parameters.AddWithValue("$lastError", (object?)session.LastError ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$unread", session.UnreadCount);
            cmd.Parameters.AddWithValue("$msgCount", session.MessageCount);
            cmd.Parameters.AddWithValue("$turnCount", session.TurnCount);
            cmd.Parameters.AddWithValue("$preview", session.LastMessagePreview);
            cmd.Parameters.AddWithValue("$boundary", session.ContextBoundaryId);
            cmd.Parameters.AddWithValue("$created", session.CreatedAtUtc);
            cmd.Parameters.AddWithValue("$updated", session.UpdatedAtUtc);
            cmd.ExecuteNonQuery();
        }

        return session;
    }

    public ChatSession? GetSession(string sessionId)
    {
        EnsureInitialized();
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT Id, Title, IsTitleAutoGenerated, IsTemporary, IsPinned, ProviderId, Model, SystemPrompt,
                   Status, LastError, UnreadCount, MessageCount, TurnCount, LastMessagePreview,
                   ContextBoundaryId, CreatedAtUtc, UpdatedAtUtc
            FROM Sessions
            WHERE Id = $id;
            """;
        cmd.Parameters.AddWithValue("$id", sessionId);
        using var reader = cmd.ExecuteReader();
        return reader.Read() ? ReadSession(reader) : null;
    }

    public IReadOnlyList<ChatSession> QuerySessions(string? searchQuery = null, string? filterId = null, int limit = 100)
    {
        EnsureInitialized();
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();

        var whereClauses = new List<string>();
        if (!string.IsNullOrWhiteSpace(filterId) && !string.Equals(filterId, "all", StringComparison.OrdinalIgnoreCase))
        {
            if (string.Equals(filterId, "active", StringComparison.OrdinalIgnoreCase))
            {
                whereClauses.Add("s.Status IN (1, 2, 3)");
            }
            else if (string.Equals(filterId, "unread", StringComparison.OrdinalIgnoreCase))
            {
                whereClauses.Add("(s.Status = 4 OR s.UnreadCount > 0)");
            }
            else if (string.Equals(filterId, "error", StringComparison.OrdinalIgnoreCase))
            {
                whereClauses.Add("s.Status = 6");
            }
            else if (filterId.StartsWith("provider:", StringComparison.OrdinalIgnoreCase))
            {
                var pid = filterId["provider:".Length..].Trim();
                whereClauses.Add("s.ProviderId = $filterProvider");
                cmd.Parameters.AddWithValue("$filterProvider", pid);
            }
        }

        var trimmedQuery = searchQuery?.Trim();
        if (!string.IsNullOrEmpty(trimmedQuery))
        {
            var escapedLike = EscapeLike(trimmedQuery);
            cmd.Parameters.AddWithValue("$likePattern", $"%{escapedLike}%");

            if (_ftsEnabled && trimmedQuery.Length >= 3)
            {
                cmd.Parameters.AddWithValue("$ftsQuery", BuildFtsPhrase(trimmedQuery));
                whereClauses.Add("""
                    (
                        s.Title LIKE $likePattern ESCAPE '\'
                        OR s.LastMessagePreview LIKE $likePattern ESCAPE '\'
                        OR s.Model LIKE $likePattern ESCAPE '\'
                        OR EXISTS (
                            SELECT 1 FROM MessagesFts f
                            WHERE f.SessionId = s.Id AND MessagesFts MATCH $ftsQuery
                        )
                    )
                    """);
            }
            else
            {
                whereClauses.Add("""
                    (
                        s.Title LIKE $likePattern ESCAPE '\'
                        OR s.LastMessagePreview LIKE $likePattern ESCAPE '\'
                        OR s.Model LIKE $likePattern ESCAPE '\'
                        OR EXISTS (
                            SELECT 1 FROM Messages m
                            WHERE m.SessionId = s.Id
                              AND (m.Content LIKE $likePattern ESCAPE '\' OR COALESCE(m.ReasoningContent, '') LIKE $likePattern ESCAPE '\')
                        )
                    )
                    """);
            }
        }

        var whereSql = whereClauses.Count > 0 ? "WHERE " + string.Join(" AND ", whereClauses) : string.Empty;
        cmd.CommandText = $"""
            SELECT s.Id, s.Title, s.IsTitleAutoGenerated, s.IsTemporary, s.IsPinned, s.ProviderId, s.Model, s.SystemPrompt,
                   s.Status, s.LastError, s.UnreadCount, s.MessageCount, s.TurnCount, s.LastMessagePreview,
                   s.ContextBoundaryId, s.CreatedAtUtc, s.UpdatedAtUtc
            FROM Sessions s
            {whereSql}
            ORDER BY
                s.IsPinned DESC,
                CASE
                    WHEN s.Status IN (1, 2) THEN 0
                    WHEN s.Status = 4 OR s.UnreadCount > 0 THEN 1
                    WHEN s.Status = 3 THEN 2
                    WHEN s.Status = 6 THEN 3
                    ELSE 4
                END ASC,
                s.UpdatedAtUtc DESC
            LIMIT $limit;
            """;
        cmd.Parameters.AddWithValue("$limit", Math.Clamp(limit, 1, 500));

        var sessions = new List<ChatSession>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            sessions.Add(ReadSession(reader));
        }

        return sessions;
    }

    public int GetSessionCount()
    {
        EnsureInitialized();
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM Sessions;";
        return Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    public void UpdateSessionMetadata(ChatSession session)
    {
        EnsureInitialized();
        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                UPDATE Sessions SET
                    Title = $title,
                    IsTitleAutoGenerated = $autoTitle,
                    IsTemporary = $isTemp,
                    IsPinned = $isPinned,
                    ProviderId = $providerId,
                    Model = $model,
                    SystemPrompt = $sysPrompt,
                    UpdatedAtUtc = $updated
                WHERE Id = $id;
                """;
            cmd.Parameters.AddWithValue("$id", session.Id);
            cmd.Parameters.AddWithValue("$title", session.Title);
            cmd.Parameters.AddWithValue("$autoTitle", session.IsTitleAutoGenerated ? 1 : 0);
            cmd.Parameters.AddWithValue("$isTemp", session.IsTemporary ? 1 : 0);
            cmd.Parameters.AddWithValue("$isPinned", session.IsPinned ? 1 : 0);
            cmd.Parameters.AddWithValue("$providerId", session.ProviderId);
            cmd.Parameters.AddWithValue("$model", session.Model);
            cmd.Parameters.AddWithValue("$sysPrompt", (object?)session.SystemPrompt ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$updated", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            cmd.ExecuteNonQuery();
        }
    }

    public void UpdateSessionState(
        string sessionId,
        SessionRunStatus status,
        string? lastError,
        int unreadCount,
        long updatedAtUtc)
    {
        EnsureInitialized();
        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                UPDATE Sessions SET
                    Status = $status,
                    LastError = $lastError,
                    UnreadCount = $unread,
                    UpdatedAtUtc = $updated
                WHERE Id = $id;
                """;
            cmd.Parameters.AddWithValue("$id", sessionId);
            cmd.Parameters.AddWithValue("$status", (int)status);
            cmd.Parameters.AddWithValue("$lastError", (object?)lastError ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$unread", Math.Max(0, unreadCount));
            cmd.Parameters.AddWithValue("$updated", updatedAtUtc);
            cmd.ExecuteNonQuery();
        }
    }

    public void MarkSessionRead(string sessionId)
    {
        EnsureInitialized();
        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                UPDATE Sessions SET
                    UnreadCount = 0,
                    Status = CASE WHEN Status = 4 THEN 5 ELSE Status END
                WHERE Id = $id;
                """;
            cmd.Parameters.AddWithValue("$id", sessionId);
            cmd.ExecuteNonQuery();
        }
    }

    public void SetSessionPinned(string sessionId, bool isPinned)
    {
        EnsureInitialized();
        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE Sessions SET IsPinned = $pinned WHERE Id = $id;";
            cmd.Parameters.AddWithValue("$id", sessionId);
            cmd.Parameters.AddWithValue("$pinned", isPinned ? 1 : 0);
            cmd.ExecuteNonQuery();
        }
    }

    public void RenameSession(string sessionId, string newTitle, bool isTemporary = false)
    {
        EnsureInitialized();
        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                UPDATE Sessions SET
                    Title = $title,
                    IsTitleAutoGenerated = 0,
                    IsTemporary = $isTemp,
                    UpdatedAtUtc = $updated
                WHERE Id = $id;
                """;
            cmd.Parameters.AddWithValue("$id", sessionId);
            cmd.Parameters.AddWithValue("$title", newTitle.Trim());
            cmd.Parameters.AddWithValue("$isTemp", isTemporary ? 1 : 0);
            cmd.Parameters.AddWithValue("$updated", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            cmd.ExecuteNonQuery();
        }
    }

    public void UpdateSessionModel(string sessionId, string providerId, string model)
    {
        EnsureInitialized();
        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                UPDATE Sessions SET
                    ProviderId = $providerId,
                    Model = $model,
                    UpdatedAtUtc = $updated
                WHERE Id = $id;
                """;
            cmd.Parameters.AddWithValue("$id", sessionId);
            cmd.Parameters.AddWithValue("$providerId", providerId);
            cmd.Parameters.AddWithValue("$model", model);
            cmd.Parameters.AddWithValue("$updated", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            cmd.ExecuteNonQuery();
        }
    }

    public void SetContextBoundary(string sessionId, long boundaryMessageId)
    {
        EnsureInitialized();
        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                UPDATE Sessions SET
                    ContextBoundaryId = $boundary,
                    UpdatedAtUtc = $updated
                WHERE Id = $id;
                """;
            cmd.Parameters.AddWithValue("$id", sessionId);
            cmd.Parameters.AddWithValue("$boundary", boundaryMessageId);
            cmd.Parameters.AddWithValue("$updated", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            cmd.ExecuteNonQuery();
        }
    }

    public void ClearSessionMessages(string sessionId)
    {
        EnsureInitialized();
        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var tx = conn.BeginTransaction();
            using (var delCmd = conn.CreateCommand())
            {
                delCmd.Transaction = tx;
                delCmd.CommandText = "DELETE FROM Messages WHERE SessionId = $id;";
                delCmd.Parameters.AddWithValue("$id", sessionId);
                delCmd.ExecuteNonQuery();
            }

            using (var updCmd = conn.CreateCommand())
            {
                updCmd.Transaction = tx;
                updCmd.CommandText = """
                    UPDATE Sessions SET
                        Status = 0,
                        LastError = NULL,
                        UnreadCount = 0,
                        MessageCount = 0,
                        TurnCount = 0,
                        LastMessagePreview = '',
                        ContextBoundaryId = 0,
                        UpdatedAtUtc = $updated
                    WHERE Id = $id;
                    """;
                updCmd.Parameters.AddWithValue("$id", sessionId);
                updCmd.Parameters.AddWithValue("$updated", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                updCmd.ExecuteNonQuery();
            }

            tx.Commit();
        }
    }

    public void DeleteSession(string sessionId)
    {
        EnsureInitialized();
        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM Sessions WHERE Id = $id;";
            cmd.Parameters.AddWithValue("$id", sessionId);
            cmd.ExecuteNonQuery();
        }
    }

    public void DeleteAllSessions()
    {
        EnsureInitialized();
        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var tx = conn.BeginTransaction();
            using (var delMsgs = conn.CreateCommand())
            {
                delMsgs.Transaction = tx;
                delMsgs.CommandText = "DELETE FROM Messages;";
                delMsgs.ExecuteNonQuery();
            }

            using (var delSessions = conn.CreateCommand())
            {
                delSessions.Transaction = tx;
                delSessions.CommandText = "DELETE FROM Sessions;";
                delSessions.ExecuteNonQuery();
            }

            tx.Commit();
        }
    }

    public void RecoverInterruptedStreamingSessions()
    {
        EnsureInitialized();
        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var tx = conn.BeginTransaction();
            using (var msgCmd = conn.CreateCommand())
            {
                msgCmd.Transaction = tx;
                msgCmd.CommandText = "UPDATE Messages SET Status = 2 WHERE Status = 1;";
                msgCmd.ExecuteNonQuery();
            }

            using (var sessCmd = conn.CreateCommand())
            {
                sessCmd.Transaction = tx;
                sessCmd.CommandText = "UPDATE Sessions SET Status = 3 WHERE Status IN (1, 2);";
                sessCmd.ExecuteNonQuery();
            }

            tx.Commit();
        }
    }

    public int GetNextTurnIndex(string sessionId)
    {
        EnsureInitialized();
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COALESCE(MAX(TurnIndex), 0) + 1 FROM Messages WHERE SessionId = $id;";
        cmd.Parameters.AddWithValue("$id", sessionId);
        return Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    public ChatMessage AddMessage(ChatMessage message)
    {
        EnsureInitialized();
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (message.CreatedAtUtc == 0)
        {
            message.CreatedAtUtc = now;
        }

        if (message.UpdatedAtUtc == 0)
        {
            message.UpdatedAtUtc = now;
        }

        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var tx = conn.BeginTransaction();
            using (var insertCmd = conn.CreateCommand())
            {
                insertCmd.Transaction = tx;
                insertCmd.CommandText = """
                    INSERT INTO Messages
                        (SessionId, TurnIndex, Role, Content, ReasoningContent, ProviderId, Model, Status, ErrorMessage, ElapsedMs, CreatedAtUtc, UpdatedAtUtc)
                    VALUES
                        ($sid, $turn, $role, $content, $reasoning, $providerId, $model, $status, $error, $elapsed, $created, $updated);
                    SELECT last_insert_rowid();
                    """;
                insertCmd.Parameters.AddWithValue("$sid", message.SessionId);
                insertCmd.Parameters.AddWithValue("$turn", message.TurnIndex);
                insertCmd.Parameters.AddWithValue("$role", message.Role);
                insertCmd.Parameters.AddWithValue("$content", message.Content);
                insertCmd.Parameters.AddWithValue("$reasoning", (object?)message.ReasoningContent ?? DBNull.Value);
                insertCmd.Parameters.AddWithValue("$providerId", (object?)message.ProviderId ?? DBNull.Value);
                insertCmd.Parameters.AddWithValue("$model", (object?)message.Model ?? DBNull.Value);
                insertCmd.Parameters.AddWithValue("$status", (int)message.Status);
                insertCmd.Parameters.AddWithValue("$error", (object?)message.ErrorMessage ?? DBNull.Value);
                insertCmd.Parameters.AddWithValue("$elapsed", message.ElapsedMs);
                insertCmd.Parameters.AddWithValue("$created", message.CreatedAtUtc);
                insertCmd.Parameters.AddWithValue("$updated", message.UpdatedAtUtc);
                message.Id = Convert.ToInt64(insertCmd.ExecuteScalar(), CultureInfo.InvariantCulture);
            }

            if (!string.Equals(message.Role, ChatMessageRole.SystemDivider, StringComparison.Ordinal))
            {
                var preview = BuildPreview(message.Content);
                using var updCmd = conn.CreateCommand();
                updCmd.Transaction = tx;
                updCmd.CommandText = """
                    UPDATE Sessions SET
                        MessageCount = MessageCount + 1,
                        TurnCount = CASE WHEN $isUser = 1 THEN MAX(TurnCount, $turn) ELSE TurnCount END,
                        LastMessagePreview = CASE WHEN $preview <> '' THEN $preview ELSE LastMessagePreview END,
                        UpdatedAtUtc = $updated
                    WHERE Id = $sid;
                    """;
                updCmd.Parameters.AddWithValue("$sid", message.SessionId);
                updCmd.Parameters.AddWithValue("$isUser", string.Equals(message.Role, ChatMessageRole.User, StringComparison.Ordinal) ? 1 : 0);
                updCmd.Parameters.AddWithValue("$turn", message.TurnIndex);
                updCmd.Parameters.AddWithValue("$preview", preview);
                updCmd.Parameters.AddWithValue("$updated", message.UpdatedAtUtc);
                updCmd.ExecuteNonQuery();
            }

            tx.Commit();
        }

        return message;
    }

    public void UpdateMessage(
        long messageId,
        string content,
        string? reasoningContent,
        MessageStatus status,
        string? errorMessage,
        long elapsedMs,
        long updatedAtUtc,
        string? sessionPreview = null)
    {
        EnsureInitialized();
        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var tx = conn.BeginTransaction();
            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = """
                    UPDATE Messages SET
                        Content = $content,
                        ReasoningContent = $reasoning,
                        Status = $status,
                        ErrorMessage = $error,
                        ElapsedMs = $elapsed,
                        UpdatedAtUtc = $updated
                    WHERE Id = $id;
                    """;
                cmd.Parameters.AddWithValue("$id", messageId);
                cmd.Parameters.AddWithValue("$content", content);
                cmd.Parameters.AddWithValue("$reasoning", (object?)reasoningContent ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$status", (int)status);
                cmd.Parameters.AddWithValue("$error", (object?)errorMessage ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$elapsed", elapsedMs);
                cmd.Parameters.AddWithValue("$updated", updatedAtUtc);
                cmd.ExecuteNonQuery();
            }

            var preview = sessionPreview ?? BuildPreview(string.IsNullOrWhiteSpace(content) ? reasoningContent : content);
            if (!string.IsNullOrEmpty(preview))
            {
                using var sessCmd = conn.CreateCommand();
                sessCmd.Transaction = tx;
                sessCmd.CommandText = """
                    UPDATE Sessions SET
                        LastMessagePreview = $preview,
                        UpdatedAtUtc = $updated
                    WHERE Id = (SELECT SessionId FROM Messages WHERE Id = $id);
                    """;
                sessCmd.Parameters.AddWithValue("$id", messageId);
                sessCmd.Parameters.AddWithValue("$preview", preview);
                sessCmd.Parameters.AddWithValue("$updated", updatedAtUtc);
                sessCmd.ExecuteNonQuery();
            }

            tx.Commit();
        }
    }

    public void DeleteMessage(long messageId, string sessionId)
    {
        EnsureInitialized();
        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var tx = conn.BeginTransaction();
            using (var delCmd = conn.CreateCommand())
            {
                delCmd.Transaction = tx;
                delCmd.CommandText = "DELETE FROM Messages WHERE Id = $id;";
                delCmd.Parameters.AddWithValue("$id", messageId);
                delCmd.ExecuteNonQuery();
            }

            using (var syncCmd = conn.CreateCommand())
            {
                syncCmd.Transaction = tx;
                syncCmd.CommandText = """
                    UPDATE Sessions SET
                        MessageCount = (SELECT COUNT(*) FROM Messages WHERE SessionId = $sid AND Role <> 'system_divider'),
                        TurnCount = COALESCE((SELECT MAX(TurnIndex) FROM Messages WHERE SessionId = $sid AND Role = 'user'), 0),
                        UpdatedAtUtc = $updated
                    WHERE Id = $sid;
                    """;
                syncCmd.Parameters.AddWithValue("$sid", sessionId);
                syncCmd.Parameters.AddWithValue("$updated", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                syncCmd.ExecuteNonQuery();
            }

            tx.Commit();
        }
    }

    public ChatMessage? GetLastMessage(string sessionId, string? role = null)
    {
        EnsureInitialized();
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        if (string.IsNullOrWhiteSpace(role))
        {
            cmd.CommandText = """
                SELECT Id, SessionId, TurnIndex, Role, Content, ReasoningContent, ProviderId, Model, Status, ErrorMessage, ElapsedMs, CreatedAtUtc, UpdatedAtUtc
                FROM Messages
                WHERE SessionId = $sid
                ORDER BY Id DESC
                LIMIT 1;
                """;
        }
        else
        {
            cmd.CommandText = """
                SELECT Id, SessionId, TurnIndex, Role, Content, ReasoningContent, ProviderId, Model, Status, ErrorMessage, ElapsedMs, CreatedAtUtc, UpdatedAtUtc
                FROM Messages
                WHERE SessionId = $sid AND Role = $role
                ORDER BY Id DESC
                LIMIT 1;
                """;
            cmd.Parameters.AddWithValue("$role", role);
        }

        cmd.Parameters.AddWithValue("$sid", sessionId);
        using var reader = cmd.ExecuteReader();
        return reader.Read() ? ReadMessage(reader) : null;
    }

    public IReadOnlyList<ChatMessage> GetRecentMessagesForDisplay(string sessionId, int maxTurns)
    {
        EnsureInitialized();
        var safeTurns = Math.Clamp(maxTurns, 1, 50);
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            WITH RecentTurns AS (
                SELECT DISTINCT TurnIndex
                FROM Messages
                WHERE SessionId = $sid AND Role <> 'system_divider'
                ORDER BY TurnIndex DESC
                LIMIT $maxTurns
            ),
            MinAnchor AS (
                SELECT COALESCE(MIN(Id), 0) AS FirstId
                FROM Messages
                WHERE SessionId = $sid
                  AND TurnIndex IN (SELECT TurnIndex FROM RecentTurns)
            )
            SELECT m.Id, m.SessionId, m.TurnIndex, m.Role, m.Content, m.ReasoningContent, m.ProviderId, m.Model, m.Status, m.ErrorMessage, m.ElapsedMs, m.CreatedAtUtc, m.UpdatedAtUtc
            FROM Messages m, MinAnchor a
            WHERE m.SessionId = $sid
              AND (a.FirstId = 0 OR m.Id >= a.FirstId)
            ORDER BY m.Id ASC;
            """;
        cmd.Parameters.AddWithValue("$sid", sessionId);
        cmd.Parameters.AddWithValue("$maxTurns", safeTurns);

        var list = new List<ChatMessage>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            list.Add(ReadMessage(reader));
        }

        return list;
    }

    public IReadOnlyList<ChatMessage> GetMessagesForContext(string sessionId, long afterMessageId, int maxTurns)
    {
        EnsureInitialized();
        var safeTurns = Math.Clamp(maxTurns, 1, 100);
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            WITH EligibleTurns AS (
                SELECT DISTINCT TurnIndex
                FROM Messages
                WHERE SessionId = $sid
                  AND Id > $afterId
                  AND Role IN ('user', 'assistant')
                ORDER BY TurnIndex DESC
                LIMIT $maxTurns
            )
            SELECT Id, SessionId, TurnIndex, Role, Content, ReasoningContent, ProviderId, Model, Status, ErrorMessage, ElapsedMs, CreatedAtUtc, UpdatedAtUtc
            FROM Messages
            WHERE SessionId = $sid
              AND Id > $afterId
              AND Role IN ('user', 'assistant')
              AND TurnIndex IN (SELECT TurnIndex FROM EligibleTurns)
            ORDER BY Id ASC;
            """;
        cmd.Parameters.AddWithValue("$sid", sessionId);
        cmd.Parameters.AddWithValue("$afterId", afterMessageId);
        cmd.Parameters.AddWithValue("$maxTurns", safeTurns);

        var list = new List<ChatMessage>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            list.Add(ReadMessage(reader));
        }

        return list;
    }

    public IReadOnlyList<ChatMessage> GetAllMessagesForExport(string sessionId)
    {
        EnsureInitialized();
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT Id, SessionId, TurnIndex, Role, Content, ReasoningContent, ProviderId, Model, Status, ErrorMessage, ElapsedMs, CreatedAtUtc, UpdatedAtUtc
            FROM Messages
            WHERE SessionId = $sid
            ORDER BY Id ASC;
            """;
        cmd.Parameters.AddWithValue("$sid", sessionId);
        var list = new List<ChatMessage>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            list.Add(ReadMessage(reader));
        }

        return list;
    }

    public SessionTurnsPage GetSessionTurnsPage(
        string sessionId,
        int? beforeTurnIndex,
        int pageSize,
        string? searchQuery = null)
    {
        EnsureInitialized();
        var safePageSize = Math.Clamp(pageSize, 1, 100);
        var trimmedQuery = searchQuery?.Trim();

        using var conn = OpenConnection();

        int totalTurnCount;
        using (var countCmd = conn.CreateCommand())
        {
            countCmd.CommandText = "SELECT TurnCount FROM Sessions WHERE Id = $sid;";
            countCmd.Parameters.AddWithValue("$sid", sessionId);
            totalTurnCount = Convert.ToInt32(countCmd.ExecuteScalar() ?? 0, CultureInfo.InvariantCulture);
        }

        var turnIndices = new List<int>();
        using (var turnsCmd = conn.CreateCommand())
        {
            var sb = new StringBuilder();
            if (!string.IsNullOrEmpty(trimmedQuery))
            {
                if (_ftsEnabled && trimmedQuery.Length >= 3)
                {
                    sb.Append("""
                        SELECT DISTINCT m.TurnIndex
                        FROM Messages m
                        INNER JOIN MessagesFts f ON f.rowid = m.Id
                        WHERE m.SessionId = $sid
                          AND m.Role IN ('user', 'assistant')
                          AND MessagesFts MATCH $ftsQuery
                        """);
                    turnsCmd.Parameters.AddWithValue("$ftsQuery", BuildFtsPhrase(trimmedQuery));
                }
                else
                {
                    sb.Append("""
                        SELECT DISTINCT m.TurnIndex
                        FROM Messages m
                        WHERE m.SessionId = $sid
                          AND m.Role IN ('user', 'assistant')
                          AND (m.Content LIKE $likePattern ESCAPE '\' OR COALESCE(m.ReasoningContent, '') LIKE $likePattern ESCAPE '\')
                        """);
                    turnsCmd.Parameters.AddWithValue("$likePattern", $"%{EscapeLike(trimmedQuery)}%");
                }
            }
            else
            {
                sb.Append("""
                    SELECT DISTINCT m.TurnIndex
                    FROM Messages m
                    WHERE m.SessionId = $sid
                      AND m.Role IN ('user', 'assistant')
                    """);
            }

            if (beforeTurnIndex.HasValue)
            {
                sb.Append(" AND m.TurnIndex < $beforeTurn");
                turnsCmd.Parameters.AddWithValue("$beforeTurn", beforeTurnIndex.Value);
            }

            sb.Append(" ORDER BY m.TurnIndex DESC LIMIT $fetchLimit;");
            turnsCmd.CommandText = sb.ToString();
            turnsCmd.Parameters.AddWithValue("$sid", sessionId);
            turnsCmd.Parameters.AddWithValue("$fetchLimit", safePageSize + 1);

            using var reader = turnsCmd.ExecuteReader();
            while (reader.Read())
            {
                turnIndices.Add(reader.GetInt32(0));
            }
        }

        var hasMore = turnIndices.Count > safePageSize;
        if (hasMore)
        {
            turnIndices.RemoveAt(turnIndices.Count - 1);
        }

        if (turnIndices.Count == 0)
        {
            return new SessionTurnsPage([], false, totalTurnCount);
        }

        var messagesByTurn = new Dictionary<int, List<ChatMessage>>();
        using (var msgCmd = conn.CreateCommand())
        {
            var placeholders = new string[turnIndices.Count];
            for (var i = 0; i < turnIndices.Count; i++)
            {
                var p = $"$t{i}";
                placeholders[i] = p;
                msgCmd.Parameters.AddWithValue(p, turnIndices[i]);
            }

            msgCmd.CommandText = $"""
                SELECT Id, SessionId, TurnIndex, Role, Content, ReasoningContent, ProviderId, Model, Status, ErrorMessage, ElapsedMs, CreatedAtUtc, UpdatedAtUtc
                FROM Messages
                WHERE SessionId = $sid
                  AND Role IN ('user', 'assistant')
                  AND TurnIndex IN ({string.Join(",", placeholders)})
                ORDER BY TurnIndex DESC, Id ASC;
                """;
            msgCmd.Parameters.AddWithValue("$sid", sessionId);

            using var reader = msgCmd.ExecuteReader();
            while (reader.Read())
            {
                var m = ReadMessage(reader);
                if (!messagesByTurn.TryGetValue(m.TurnIndex, out var bucket))
                {
                    bucket = [];
                    messagesByTurn[m.TurnIndex] = bucket;
                }

                bucket.Add(m);
            }
        }

        var turns = new List<ChatTurn>(turnIndices.Count);
        foreach (var turnIdx in turnIndices)
        {
            if (!messagesByTurn.TryGetValue(turnIdx, out var bucket))
            {
                continue;
            }

            var userMsg = bucket.FirstOrDefault(m => string.Equals(m.Role, ChatMessageRole.User, StringComparison.Ordinal));
            var assistantMsg = bucket.LastOrDefault(m => string.Equals(m.Role, ChatMessageRole.Assistant, StringComparison.Ordinal));
            var createdAt = userMsg?.CreatedAtUtc ?? assistantMsg?.CreatedAtUtc ?? 0;
            turns.Add(new ChatTurn(turnIdx, userMsg, assistantMsg, createdAt));
        }

        return new SessionTurnsPage(turns, hasMore, totalTurnCount);
    }

    public ChatTurn? GetTurn(string sessionId, int turnIndex)
    {
        EnsureInitialized();
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT Id, SessionId, TurnIndex, Role, Content, ReasoningContent, ProviderId, Model, Status, ErrorMessage, ElapsedMs, CreatedAtUtc, UpdatedAtUtc
            FROM Messages
            WHERE SessionId = $sid AND TurnIndex = $turn AND Role IN ('user', 'assistant')
            ORDER BY Id ASC;
            """;
        cmd.Parameters.AddWithValue("$sid", sessionId);
        cmd.Parameters.AddWithValue("$turn", turnIndex);

        ChatMessage? userMsg = null;
        ChatMessage? assistantMsg = null;
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            var m = ReadMessage(reader);
            if (string.Equals(m.Role, ChatMessageRole.User, StringComparison.Ordinal))
            {
                userMsg ??= m;
            }
            else if (string.Equals(m.Role, ChatMessageRole.Assistant, StringComparison.Ordinal))
            {
                assistantMsg = m;
            }
        }

        if (userMsg is null && assistantMsg is null)
        {
            return null;
        }

        return new ChatTurn(turnIndex, userMsg, assistantMsg, userMsg?.CreatedAtUtc ?? assistantMsg!.CreatedAtUtc);
    }

    public IReadOnlyDictionary<string, ChatTurn> GetLatestTurnsBySessionIds(IReadOnlyList<string> sessionIds)
    {
        var result = new Dictionary<string, ChatTurn>(StringComparer.Ordinal);
        if (sessionIds is null || sessionIds.Count == 0)
        {
            return result;
        }

        EnsureInitialized();
        var uniqueIds = sessionIds
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (uniqueIds.Count == 0)
        {
            return result;
        }

        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        var placeholders = new string[uniqueIds.Count];
        for (var i = 0; i < uniqueIds.Count; i++)
        {
            var paramName = $"$s{i}";
            placeholders[i] = paramName;
            cmd.Parameters.AddWithValue(paramName, uniqueIds[i]);
        }

        cmd.CommandText = $"""
            WITH MaxTurns AS (
                SELECT SessionId, MAX(TurnIndex) AS MaxTurn
                FROM Messages
                WHERE SessionId IN ({string.Join(",", placeholders)})
                  AND Role IN ('user', 'assistant')
                GROUP BY SessionId
            )
            SELECT m.Id, m.SessionId, m.TurnIndex, m.Role, m.Content, m.ReasoningContent, m.ProviderId, m.Model, m.Status, m.ErrorMessage, m.ElapsedMs, m.CreatedAtUtc, m.UpdatedAtUtc
            FROM Messages m
            INNER JOIN MaxTurns mt ON m.SessionId = mt.SessionId AND m.TurnIndex = mt.MaxTurn
            WHERE m.Role IN ('user', 'assistant')
            ORDER BY m.SessionId ASC, m.Id ASC;
            """;

        var grouped = new Dictionary<string, (int TurnIndex, ChatMessage? User, ChatMessage? Assistant)>(StringComparer.Ordinal);
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            var msg = ReadMessage(reader);
            if (!grouped.TryGetValue(msg.SessionId, out var slot))
            {
                slot = (msg.TurnIndex, null, null);
            }

            if (string.Equals(msg.Role, ChatMessageRole.User, StringComparison.Ordinal))
            {
                slot.User ??= msg;
            }
            else if (string.Equals(msg.Role, ChatMessageRole.Assistant, StringComparison.Ordinal))
            {
                slot.Assistant = msg;
            }

            grouped[msg.SessionId] = slot;
        }

        foreach (var (sid, slot) in grouped)
        {
            var createdAt = slot.User?.CreatedAtUtc ?? slot.Assistant?.CreatedAtUtc ?? 0;
            result[sid] = new ChatTurn(slot.TurnIndex, slot.User, slot.Assistant, createdAt);
        }

        return result;
    }

    public void Dispose()
    {
        using var conn = new SqliteConnection(_connectionString);
        SqliteConnection.ClearPool(conn);
    }

    private void EnsureInitialized()
    {
        if (!_initialized)
        {
            Initialize();
        }
    }

    private SqliteConnection OpenConnection()
    {
        var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var pragma = conn.CreateCommand();
        pragma.CommandText = "PRAGMA foreign_keys = ON; PRAGMA busy_timeout = 5000;";
        pragma.ExecuteNonQuery();
        return conn;
    }

    private static ProviderConfig ReadProviderConfig(SqliteDataReader r)
    {
        var presetsJson = r.GetString(5);
        List<string> presets;
        try
        {
            presets = JsonSerializer.Deserialize(presetsJson, CoreJsonContext.Default.ListString) ?? [];
        }
        catch (JsonException)
        {
            presets = [];
        }

        List<AiModelInfo> models = [];
        if (r.FieldCount > 9 && !r.IsDBNull(9))
        {
            try
            {
                models = JsonSerializer.Deserialize(r.GetString(9), CoreJsonContext.Default.ListAiModelInfo) ?? [];
            }
            catch (JsonException)
            {
                models = [];
            }
        }

        var cfg = new ProviderConfig
        {
            ProviderId = r.GetString(0),
            DisplayName = r.GetString(1),
            Enabled = r.GetInt32(2) != 0,
            BaseUrl = r.GetString(3),
            DefaultModel = r.GetString(4),
            PresetModels = presets,
            Models = models,
            EncryptedApiKey = r.IsDBNull(6) ? null : r.GetString(6),
            ApiKeyHint = r.IsDBNull(7) ? null : r.GetString(7),
            UpdatedAtUtc = r.GetInt64(8),
        };

        if (cfg.Models.Count == 0)
        {
            cfg.Models = [.. cfg.GetEffectiveModels()];
        }

        return cfg;
    }

    private static ChatSession ReadSession(SqliteDataReader r) => new()
    {
        Id = r.GetString(0),
        Title = r.GetString(1),
        IsTitleAutoGenerated = r.GetInt32(2) != 0,
        IsTemporary = r.GetInt32(3) != 0,
        IsPinned = r.GetInt32(4) != 0,
        ProviderId = r.GetString(5),
        Model = r.GetString(6),
        SystemPrompt = r.IsDBNull(7) ? null : r.GetString(7),
        Status = (SessionRunStatus)r.GetInt32(8),
        LastError = r.IsDBNull(9) ? null : r.GetString(9),
        UnreadCount = r.GetInt32(10),
        MessageCount = r.GetInt32(11),
        TurnCount = r.GetInt32(12),
        LastMessagePreview = r.GetString(13),
        ContextBoundaryId = r.GetInt64(14),
        CreatedAtUtc = r.GetInt64(15),
        UpdatedAtUtc = r.GetInt64(16),
    };

    private static ChatMessage ReadMessage(SqliteDataReader r) => new()
    {
        Id = r.GetInt64(0),
        SessionId = r.GetString(1),
        TurnIndex = r.GetInt32(2),
        Role = r.GetString(3),
        Content = r.GetString(4),
        ReasoningContent = r.IsDBNull(5) ? null : r.GetString(5),
        ProviderId = r.IsDBNull(6) ? null : r.GetString(6),
        Model = r.IsDBNull(7) ? null : r.GetString(7),
        Status = (MessageStatus)r.GetInt32(8),
        ErrorMessage = r.IsDBNull(9) ? null : r.GetString(9),
        ElapsedMs = r.GetInt64(10),
        CreatedAtUtc = r.GetInt64(11),
        UpdatedAtUtc = r.GetInt64(12),
    };

    private static string BuildPreview(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var compact = text.Replace("\r", " ", StringComparison.Ordinal)
            .Replace("\n", " ", StringComparison.Ordinal)
            .Trim();
        while (compact.Contains("  ", StringComparison.Ordinal))
        {
            compact = compact.Replace("  ", " ", StringComparison.Ordinal);
        }

        return compact.Length <= 80 ? compact : compact[..80] + "…";
    }

    private static string EscapeLike(string input) =>
        input.Replace(@"\", @"\\", StringComparison.Ordinal)
             .Replace("%", @"\%", StringComparison.Ordinal)
             .Replace("_", @"\_", StringComparison.Ordinal);

    private static string BuildFtsPhrase(string input) =>
        "\"" + input.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
}

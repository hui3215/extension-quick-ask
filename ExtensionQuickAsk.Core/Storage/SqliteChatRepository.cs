using System.Globalization;
using System.Text;
using System.Text.Json;
using ExtensionQuickAsk.Core.Localization;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Serialization;
using Microsoft.Data.Sqlite;

namespace ExtensionQuickAsk.Core.Storage;

public sealed partial class SqliteChatRepository : IChatRepository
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
            SELECT ProviderId, DisplayName, Enabled, BaseUrl, DefaultModel, PresetModelsJson, EncryptedApiKey, ApiKeyHint, UpdatedAtUtc, ModelsJson,
                   Protocol, Alias, CustomHeadersJson, IsCustom, ProxyUrl
            FROM ProviderConfigs
            ORDER BY IsCustom ASC, CASE ProviderId
                WHEN 'openai' THEN 0
                WHEN 'anthropic' THEN 1
                WHEN 'deepseek' THEN 2
                WHEN 'gemini' THEN 3
                WHEN 'zhipu' THEN 4
                ELSE 99
            END, DisplayName ASC;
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
        var rawId = providerId?.Trim() ?? string.Empty;
        var lookupId = AiProviderMetadata.IsBuiltInProviderId(rawId)
            ? rawId.ToLowerInvariant()
            : rawId;

        if (!string.IsNullOrEmpty(lookupId))
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT ProviderId, DisplayName, Enabled, BaseUrl, DefaultModel, PresetModelsJson, EncryptedApiKey, ApiKeyHint, UpdatedAtUtc, ModelsJson,
                       Protocol, Alias, CustomHeadersJson, IsCustom, ProxyUrl
                FROM ProviderConfigs
                WHERE ProviderId = $id;
                """;
            cmd.Parameters.AddWithValue("$id", lookupId);
            using var reader = cmd.ExecuteReader();
            if (reader.Read())
            {
                return ReadProviderConfig(reader);
            }
        }

        return AiProviderMetadata.CreateDefaultConfig(AiProviderMetadata.ParseProviderId(rawId));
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
                    (ProviderId, DisplayName, Enabled, Protocol, Alias, CustomHeadersJson, IsCustom, BaseUrl, ProxyUrl, DefaultModel, PresetModelsJson, ModelsJson, EncryptedApiKey, ApiKeyHint, UpdatedAtUtc)
                VALUES
                    ($id, $displayName, $enabled, $protocol, $alias, $headersJson, $isCustom, $baseUrl, $proxyUrl, $defaultModel, $presets, $modelsJson, $encKey, $hint, $updated)
                ON CONFLICT(ProviderId) DO UPDATE SET
                    DisplayName = excluded.DisplayName,
                    Enabled = excluded.Enabled,
                    Protocol = excluded.Protocol,
                    Alias = excluded.Alias,
                    CustomHeadersJson = excluded.CustomHeadersJson,
                    IsCustom = excluded.IsCustom,
                    BaseUrl = excluded.BaseUrl,
                    ProxyUrl = excluded.ProxyUrl,
                    DefaultModel = excluded.DefaultModel,
                    PresetModelsJson = excluded.PresetModelsJson,
                    ModelsJson = excluded.ModelsJson,
                    EncryptedApiKey = excluded.EncryptedApiKey,
                    ApiKeyHint = excluded.ApiKeyHint,
                    UpdatedAtUtc = excluded.UpdatedAtUtc;
                """;
            var effectiveModels = config.Models.Count > 0
                ? config.Models.Where(m => !string.IsNullOrWhiteSpace(m.Id)).ToList()
                : config.GetEffectiveModels().ToList();
            if (!string.IsNullOrWhiteSpace(config.DefaultModel) &&
                !effectiveModels.Any(m => string.Equals(m.Id.Trim(), config.DefaultModel.Trim(), StringComparison.OrdinalIgnoreCase)))
            {
                effectiveModels.Insert(0, new AiModelInfo
                {
                    Id = config.DefaultModel.Trim(),
                    Enabled = true,
                    OverrideSchemaVersion = AiModelInfo.CurrentOverrideSchemaVersion,
                });
            }

            foreach (var model in effectiveModels)
            {
                model.Id = model.Id.Trim();
                if (model.OverrideSchemaVersion < AiModelInfo.CurrentOverrideSchemaVersion)
                {
                    model.OverrideSchemaVersion = AiModelInfo.CurrentOverrideSchemaVersion;
                }
            }

            var effectivePresets = effectiveModels.Select(m => m.Id).ToList();
            var headersJson = config.CustomHeaders is { Count: > 0 }
                ? JsonSerializer.Serialize(config.CustomHeaders, CoreJsonContext.Default.DictionaryStringString)
                : null;
            var alias = string.IsNullOrWhiteSpace(config.Alias)
                ? null
                : config.Alias.Trim().TrimStart('@').ToLowerInvariant();
            var proxyUrl = string.IsNullOrWhiteSpace(config.ProxyUrl)
                ? null
                : config.ProxyUrl.Trim();
            cmd.Parameters.AddWithValue("$id", config.ProviderId);
            cmd.Parameters.AddWithValue("$displayName", config.DisplayName);
            cmd.Parameters.AddWithValue("$enabled", config.Enabled ? 1 : 0);
            cmd.Parameters.AddWithValue("$protocol", ProviderProtocols.Normalize(config.Protocol, config.ProviderId));
            cmd.Parameters.AddWithValue("$alias", (object?)alias ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$headersJson", (object?)headersJson ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$isCustom", config.IsCustom ? 1 : 0);
            cmd.Parameters.AddWithValue("$baseUrl", config.BaseUrl.Trim());
            cmd.Parameters.AddWithValue("$proxyUrl", (object?)proxyUrl ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$defaultModel", config.DefaultModel.Trim());
            cmd.Parameters.AddWithValue("$presets", JsonSerializer.Serialize(effectivePresets, CoreJsonContext.Default.ListString));
            cmd.Parameters.AddWithValue("$modelsJson", JsonSerializer.Serialize(effectiveModels, CoreJsonContext.Default.ListAiModelInfo));
            cmd.Parameters.AddWithValue("$encKey", (object?)config.EncryptedApiKey ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$hint", (object?)config.ApiKeyHint ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$updated", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            cmd.ExecuteNonQuery();
        }
    }

    public bool DeleteCustomProvider(string providerId)
    {
        if (string.IsNullOrWhiteSpace(providerId) || AiProviderMetadata.IsBuiltInProviderId(providerId))
        {
            return false;
        }

        EnsureInitialized();
        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM ProviderConfigs WHERE ProviderId = $id AND IsCustom = 1;";
            cmd.Parameters.AddWithValue("$id", providerId.Trim());
            return cmd.ExecuteNonQuery() > 0;
        }
    }

    public IReadOnlyList<PromptTemplate> GetAllPromptTemplates()
    {
        EnsureInitialized();
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT Id, Command, Title, Subtitle, SystemPrompt, DefaultProviderId, DefaultModel, AttachClipboard, IsBuiltIn, SortOrder, UpdatedAtUtc
            FROM PromptTemplates
            ORDER BY IsBuiltIn ASC, SortOrder ASC, Command ASC;
            """;

        var list = new List<PromptTemplate>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            list.Add(PromptTemplate.ProjectLocalizedBuiltIn(new PromptTemplate
            {
                Id = reader.GetString(0),
                Command = reader.GetString(1),
                Title = reader.GetString(2),
                Subtitle = reader.GetString(3),
                SystemPrompt = reader.GetString(4),
                DefaultProviderId = reader.IsDBNull(5) ? null : reader.GetString(5),
                DefaultModel = reader.IsDBNull(6) ? null : reader.GetString(6),
                AttachClipboard = reader.GetInt32(7) != 0,
                IsBuiltIn = reader.GetInt32(8) != 0,
                SortOrder = reader.GetInt32(9),
                UpdatedAtUtc = reader.GetInt64(10),
            }));
        }

        return list;
    }

    public void SavePromptTemplate(PromptTemplate promptTemplate)
    {
        EnsureInitialized();
        var cmdToken = promptTemplate.Command.Trim();
        if (!cmdToken.StartsWith('/'))
        {
            cmdToken = "/" + cmdToken;
        }

        cmdToken = cmdToken.ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(promptTemplate.Id))
        {
            promptTemplate.Id = $"custom.{Guid.NewGuid():N}";
        }

        promptTemplate.Command = cmdToken;
        promptTemplate.UpdatedAtUtc = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO PromptTemplates
                    (Id, Command, Title, Subtitle, SystemPrompt, DefaultProviderId, DefaultModel, AttachClipboard, IsBuiltIn, SortOrder, UpdatedAtUtc)
                VALUES
                    ($id, $command, $title, $subtitle, $sysPrompt, $providerId, $model, $attachClip, $isBuiltIn, $sortOrder, $updated)
                ON CONFLICT(Id) DO UPDATE SET
                    Command = excluded.Command,
                    Title = excluded.Title,
                    Subtitle = excluded.Subtitle,
                    SystemPrompt = excluded.SystemPrompt,
                    DefaultProviderId = excluded.DefaultProviderId,
                    DefaultModel = excluded.DefaultModel,
                    AttachClipboard = excluded.AttachClipboard,
                    SortOrder = excluded.SortOrder,
                    UpdatedAtUtc = excluded.UpdatedAtUtc;
                """;
            cmd.Parameters.AddWithValue("$id", promptTemplate.Id);
            cmd.Parameters.AddWithValue("$command", promptTemplate.Command);
            cmd.Parameters.AddWithValue("$title", promptTemplate.Title.Trim());
            cmd.Parameters.AddWithValue("$subtitle", promptTemplate.Subtitle?.Trim() ?? string.Empty);
            cmd.Parameters.AddWithValue("$sysPrompt", promptTemplate.SystemPrompt?.Trim() ?? string.Empty);
            cmd.Parameters.AddWithValue("$providerId", string.IsNullOrWhiteSpace(promptTemplate.DefaultProviderId) ? DBNull.Value : promptTemplate.DefaultProviderId.Trim());
            cmd.Parameters.AddWithValue("$model", string.IsNullOrWhiteSpace(promptTemplate.DefaultModel) ? DBNull.Value : promptTemplate.DefaultModel.Trim());
            cmd.Parameters.AddWithValue("$attachClip", promptTemplate.AttachClipboard ? 1 : 0);
            cmd.Parameters.AddWithValue("$isBuiltIn", promptTemplate.IsBuiltIn ? 1 : 0);
            cmd.Parameters.AddWithValue("$sortOrder", promptTemplate.SortOrder);
            cmd.Parameters.AddWithValue("$updated", promptTemplate.UpdatedAtUtc);
            cmd.ExecuteNonQuery();
        }
    }

    public bool DeletePromptTemplate(string templateId)
    {
        if (string.IsNullOrWhiteSpace(templateId))
        {
            return false;
        }

        EnsureInitialized();
        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM PromptTemplates WHERE Id = $id AND IsBuiltIn = 0;";
            cmd.Parameters.AddWithValue("$id", templateId.Trim());
            return cmd.ExecuteNonQuery() > 0;
        }
    }

    public void ResetBuiltInPromptTemplates()
    {
        EnsureInitialized();
        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var tx = conn.BeginTransaction();
            foreach (var tmpl in PromptTemplate.CreateBuiltInDefaults())
            {
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = """
                    INSERT INTO PromptTemplates
                        (Id, Command, Title, Subtitle, SystemPrompt, DefaultProviderId, DefaultModel, AttachClipboard, IsBuiltIn, SortOrder, UpdatedAtUtc)
                    VALUES
                        ($id, $command, $title, $subtitle, $sysPrompt, NULL, NULL, $attachClip, 1, $sortOrder, $updated)
                    ON CONFLICT(Id) DO UPDATE SET
                        Command = excluded.Command,
                        Title = excluded.Title,
                        Subtitle = excluded.Subtitle,
                        SystemPrompt = excluded.SystemPrompt,
                        DefaultProviderId = NULL,
                        DefaultModel = NULL,
                        AttachClipboard = excluded.AttachClipboard,
                        SortOrder = excluded.SortOrder,
                        UpdatedAtUtc = excluded.UpdatedAtUtc;
                    """;
                cmd.Parameters.AddWithValue("$id", tmpl.Id);
                cmd.Parameters.AddWithValue("$command", tmpl.Command);
                cmd.Parameters.AddWithValue("$title", tmpl.Title);
                cmd.Parameters.AddWithValue("$subtitle", tmpl.Subtitle);
                cmd.Parameters.AddWithValue("$sysPrompt", tmpl.SystemPrompt);
                cmd.Parameters.AddWithValue("$attachClip", tmpl.AttachClipboard ? 1 : 0);
                cmd.Parameters.AddWithValue("$sortOrder", tmpl.SortOrder);
                cmd.Parameters.AddWithValue("$updated", tmpl.UpdatedAtUtc);
                cmd.ExecuteNonQuery();
            }

            tx.Commit();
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
                     ContextBoundaryId, UseMemory, UseWebSearch, UseReasoning, CreatedAtUtc, UpdatedAtUtc)
                VALUES
                    ($id, $title, $autoTitle, $isTemp, $isPinned, $providerId, $model, $sysPrompt,
                     $status, $lastError, $unread, $msgCount, $turnCount, $preview,
                     $boundary, $useMemory, $useWebSearch, $useReasoning, $created, $updated);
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
            cmd.Parameters.AddWithValue("$useMemory", session.UseMemory ? 1 : 0);
            cmd.Parameters.AddWithValue("$useWebSearch", session.UseWebSearch ? 1 : 0);
            cmd.Parameters.AddWithValue("$useReasoning", session.UseReasoning.HasValue ? (session.UseReasoning.Value ? 1 : 0) : DBNull.Value);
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
                   ContextBoundaryId, CreatedAtUtc, UpdatedAtUtc, UseMemory, UseWebSearch, UseReasoning
            FROM Sessions
            WHERE Id = $id;
            """;
        cmd.Parameters.AddWithValue("$id", sessionId);
        using var reader = cmd.ExecuteReader();
        return reader.Read() ? ReadSession(reader) : null;
    }

    public IReadOnlyDictionary<string, ChatSession> GetSessionsByIds(IReadOnlyList<string> sessionIds)
    {
        var result = new Dictionary<string, ChatSession>(StringComparer.Ordinal);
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
            SELECT Id, Title, IsTitleAutoGenerated, IsTemporary, IsPinned, ProviderId, Model, SystemPrompt,
                   Status, LastError, UnreadCount, MessageCount, TurnCount, LastMessagePreview,
                   ContextBoundaryId, CreatedAtUtc, UpdatedAtUtc, UseMemory, UseWebSearch, UseReasoning
            FROM Sessions
            WHERE Id IN ({string.Join(",", placeholders)});
            """;

        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            var session = ReadSession(reader);
            result[session.Id] = session;
        }

        return result;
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
                   s.ContextBoundaryId, s.CreatedAtUtc, s.UpdatedAtUtc, s.UseMemory, s.UseWebSearch, s.UseReasoning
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
                    UseMemory = $useMemory,
                    UseWebSearch = $useWebSearch,
                    UseReasoning = $useReasoning,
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
            cmd.Parameters.AddWithValue("$useMemory", session.UseMemory ? 1 : 0);
            cmd.Parameters.AddWithValue("$useWebSearch", session.UseWebSearch ? 1 : 0);
            cmd.Parameters.AddWithValue("$useReasoning", session.UseReasoning.HasValue ? (session.UseReasoning.Value ? 1 : 0) : DBNull.Value);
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

    public void SetSessionUseMemory(string sessionId, bool useMemory)
    {
        EnsureInitialized();
        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE Sessions SET UseMemory = $useMemory WHERE Id = $id;";
            cmd.Parameters.AddWithValue("$id", sessionId);
            cmd.Parameters.AddWithValue("$useMemory", useMemory ? 1 : 0);
            cmd.ExecuteNonQuery();
        }
    }

    public void SetSessionUseWebSearch(string sessionId, bool useWebSearch)
    {
        EnsureInitialized();
        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE Sessions SET UseWebSearch = $useWebSearch WHERE Id = $id;";
            cmd.Parameters.AddWithValue("$id", sessionId);
            cmd.Parameters.AddWithValue("$useWebSearch", useWebSearch ? 1 : 0);
            cmd.ExecuteNonQuery();
        }
    }

    public void SetSessionUseReasoning(string sessionId, bool? useReasoning)
    {
        EnsureInitialized();
        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE Sessions SET UseReasoning = $useReasoning WHERE Id = $id;";
            cmd.Parameters.AddWithValue("$id", sessionId);
            cmd.Parameters.AddWithValue("$useReasoning", useReasoning.HasValue ? (useReasoning.Value ? 1 : 0) : DBNull.Value);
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
                        (SessionId, TurnIndex, Role, Content, ReasoningContent, ProviderId, Model, Status, ErrorMessage, ElapsedMs, InputTokens, OutputTokens, CachedTokens, AttachmentsJson, ExecutionTraceJson, CreatedAtUtc, UpdatedAtUtc)
                    VALUES
                        ($sid, $turn, $role, $content, $reasoning, $providerId, $model, $status, $error, $elapsed, $inTok, $outTok, $cacheTok, $attJson, $traceJson, $created, $updated);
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
                insertCmd.Parameters.AddWithValue("$inTok", message.InputTokens);
                insertCmd.Parameters.AddWithValue("$outTok", message.OutputTokens);
                insertCmd.Parameters.AddWithValue("$cacheTok", message.CachedTokens);
                insertCmd.Parameters.AddWithValue("$attJson", (object?)message.AttachmentsJson ?? DBNull.Value);
                insertCmd.Parameters.AddWithValue("$traceJson", (object?)message.ExecutionTraceJson ?? DBNull.Value);
                insertCmd.Parameters.AddWithValue("$created", message.CreatedAtUtc);
                insertCmd.Parameters.AddWithValue("$updated", message.UpdatedAtUtc);
                message.Id = Convert.ToInt64(insertCmd.ExecuteScalar(), CultureInfo.InvariantCulture);
            }

            if (message.Role is ChatMessageRole.User or ChatMessageRole.Assistant)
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
        string? sessionPreview = null,
        int? inputTokens = null,
        int? outputTokens = null,
        int? cachedTokens = null,
        string? attachmentsJson = null,
        string? executionTraceJson = null)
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
                        InputTokens = COALESCE($inTok, InputTokens),
                        OutputTokens = COALESCE($outTok, OutputTokens),
                        CachedTokens = COALESCE($cacheTok, CachedTokens),
                        AttachmentsJson = CASE WHEN $updateAtt = 1 THEN $attJson ELSE AttachmentsJson END,
                        ExecutionTraceJson = CASE WHEN $updateTrace = 1 THEN $traceJson ELSE ExecutionTraceJson END,
                        UpdatedAtUtc = $updated
                    WHERE Id = $id;
                    """;
                cmd.Parameters.AddWithValue("$id", messageId);
                cmd.Parameters.AddWithValue("$content", content);
                cmd.Parameters.AddWithValue("$reasoning", (object?)reasoningContent ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$status", (int)status);
                cmd.Parameters.AddWithValue("$error", (object?)errorMessage ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$elapsed", elapsedMs);
                cmd.Parameters.AddWithValue("$inTok", inputTokens.HasValue ? inputTokens.Value : DBNull.Value);
                cmd.Parameters.AddWithValue("$outTok", outputTokens.HasValue ? outputTokens.Value : DBNull.Value);
                cmd.Parameters.AddWithValue("$cacheTok", cachedTokens.HasValue ? cachedTokens.Value : DBNull.Value);
                cmd.Parameters.AddWithValue("$updateAtt", attachmentsJson is not null ? 1 : 0);
                cmd.Parameters.AddWithValue("$attJson", (object?)attachmentsJson ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$updateTrace", executionTraceJson is not null ? 1 : 0);
                cmd.Parameters.AddWithValue("$traceJson", (object?)executionTraceJson ?? DBNull.Value);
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
                SELECT Id, SessionId, TurnIndex, Role, Content, ReasoningContent, ProviderId, Model, Status, ErrorMessage, ElapsedMs, CreatedAtUtc, UpdatedAtUtc, InputTokens, OutputTokens, CachedTokens, AttachmentsJson, ExecutionTraceJson
                FROM Messages
                WHERE SessionId = $sid
                ORDER BY Id DESC
                LIMIT 1;
                """;
        }
        else
        {
            cmd.CommandText = """
                SELECT Id, SessionId, TurnIndex, Role, Content, ReasoningContent, ProviderId, Model, Status, ErrorMessage, ElapsedMs, CreatedAtUtc, UpdatedAtUtc, InputTokens, OutputTokens, CachedTokens, AttachmentsJson, ExecutionTraceJson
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
                WHERE SessionId = $sid AND Role IN ('user', 'assistant')
                ORDER BY TurnIndex DESC
                LIMIT $maxTurns
            ),
            MinAnchor AS (
                SELECT COALESCE(MIN(Id), 0) AS FirstId
                FROM Messages
                WHERE SessionId = $sid
                  AND TurnIndex IN (SELECT TurnIndex FROM RecentTurns)
            )
            SELECT m.Id, m.SessionId, m.TurnIndex, m.Role, m.Content, m.ReasoningContent, m.ProviderId, m.Model, m.Status, m.ErrorMessage, m.ElapsedMs, m.CreatedAtUtc, m.UpdatedAtUtc, m.InputTokens, m.OutputTokens, m.CachedTokens, m.AttachmentsJson, m.ExecutionTraceJson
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
            SELECT Id, SessionId, TurnIndex, Role, Content, ReasoningContent, ProviderId, Model, Status, ErrorMessage, ElapsedMs, CreatedAtUtc, UpdatedAtUtc, InputTokens, OutputTokens, CachedTokens, AttachmentsJson, ExecutionTraceJson
            FROM Messages
            WHERE SessionId = $sid
              AND Id > $afterId
              AND (
                  Role = 'context_summary'
                  OR (Role IN ('user', 'assistant') AND TurnIndex IN (SELECT TurnIndex FROM EligibleTurns))
              )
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
            SELECT Id, SessionId, TurnIndex, Role, Content, ReasoningContent, ProviderId, Model, Status, ErrorMessage, ElapsedMs, CreatedAtUtc, UpdatedAtUtc, InputTokens, OutputTokens, CachedTokens, AttachmentsJson, ExecutionTraceJson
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
                SELECT Id, SessionId, TurnIndex, Role, Content, ReasoningContent, ProviderId, Model, Status, ErrorMessage, ElapsedMs, CreatedAtUtc, UpdatedAtUtc, InputTokens, OutputTokens, CachedTokens, AttachmentsJson, ExecutionTraceJson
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
            SELECT Id, SessionId, TurnIndex, Role, Content, ReasoningContent, ProviderId, Model, Status, ErrorMessage, ElapsedMs, CreatedAtUtc, UpdatedAtUtc, InputTokens, OutputTokens, CachedTokens, AttachmentsJson, ExecutionTraceJson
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

        var protocol = r.FieldCount > 10 && !r.IsDBNull(10)
            ? ProviderProtocols.Normalize(r.GetString(10), r.GetString(0))
            : ProviderProtocols.Normalize(null, r.GetString(0));
        var alias = r.FieldCount > 11 && !r.IsDBNull(11) ? r.GetString(11) : null;
        Dictionary<string, string> customHeaders = [];
        if (r.FieldCount > 12 && !r.IsDBNull(12))
        {
            try
            {
                customHeaders = JsonSerializer.Deserialize(r.GetString(12), CoreJsonContext.Default.DictionaryStringString) ?? [];
            }
            catch (JsonException)
            {
                customHeaders = [];
            }
        }

        var isCustom = r.FieldCount > 13 && !r.IsDBNull(13) && r.GetInt32(13) != 0;
        var proxyUrl = r.FieldCount > 14 && !r.IsDBNull(14) ? r.GetString(14) : null;

        var providerId = r.GetString(0);
        var rawDisplayName = r.GetString(1);
        var cfg = new ProviderConfig
        {
            ProviderId = providerId,
            DisplayName = isCustom ? rawDisplayName : CoreStrings.ResolveLocalizedProviderDisplayName(providerId, rawDisplayName),
            Enabled = r.GetInt32(2) != 0,
            Protocol = protocol,
            Alias = alias,
            CustomHeaders = customHeaders,
            IsCustom = isCustom,
            BaseUrl = r.GetString(3),
            ProxyUrl = proxyUrl,
            DefaultModel = r.GetString(4),
            PresetModels = presets,
            Models = models,
            EncryptedApiKey = r.IsDBNull(6) ? null : r.GetString(6),
            ApiKeyHint = r.IsDBNull(7) ? null : r.GetString(7),
            UpdatedAtUtc = r.GetInt64(8),
        };

        if (cfg.Models.Count == 0 || cfg.Models.Any(m => m.OverrideSchemaVersion < AiModelInfo.CurrentOverrideSchemaVersion))
        {
            ProviderModelMigrator.MigrateProviderConfig(cfg);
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
        UseMemory = r.FieldCount <= 17 || r.IsDBNull(17) || r.GetInt32(17) != 0,
        UseWebSearch = r.FieldCount <= 18 || r.IsDBNull(18) || r.GetInt32(18) != 0,
        UseReasoning = r.FieldCount > 19 && !r.IsDBNull(19) ? r.GetInt32(19) != 0 : null,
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
        InputTokens = r.FieldCount > 13 && !r.IsDBNull(13) ? r.GetInt32(13) : 0,
        OutputTokens = r.FieldCount > 14 && !r.IsDBNull(14) ? r.GetInt32(14) : 0,
        CachedTokens = r.FieldCount > 15 && !r.IsDBNull(15) ? r.GetInt32(15) : 0,
        AttachmentsJson = r.FieldCount > 16 && !r.IsDBNull(16) ? r.GetString(16) : null,
        ExecutionTraceJson = r.FieldCount > 17 && !r.IsDBNull(17) ? r.GetString(17) : null,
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

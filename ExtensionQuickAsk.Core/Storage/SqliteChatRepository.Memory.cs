using System.Globalization;
using ExtensionQuickAsk.Core.Models;
using Microsoft.Data.Sqlite;

namespace ExtensionQuickAsk.Core.Storage;

public sealed partial class SqliteChatRepository
{
    public UserMemory SaveMemory(UserMemory memory)
    {
        ArgumentNullException.ThrowIfNull(memory);
        EnsureInitialized();

        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (string.IsNullOrWhiteSpace(memory.Id))
        {
            memory.Id = Guid.NewGuid().ToString("N");
        }

        memory.Content = memory.Content?.Trim() ?? string.Empty;
        memory.Title = string.IsNullOrWhiteSpace(memory.Title)
            ? UserMemory.DeriveShortTitle(memory.Content)
            : memory.Title.Trim();
        memory.Category = MemoryCategories.Normalize(memory.Category);
        memory.Keywords = NormalizeKeywords(memory.Keywords);
        if (memory.CreatedAtUtc <= 0)
        {
            memory.CreatedAtUtc = now;
        }

        memory.UpdatedAtUtc = now;

        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO UserMemories
                    (Id, Title, Content, Category, Keywords, IsPinned, IsEnabled, SourceSessionId, UseCount, LastUsedAtUtc, CreatedAtUtc, UpdatedAtUtc)
                VALUES
                    ($id, $title, $content, $category, $keywords, $isPinned, $isEnabled, $sourceSessionId, $useCount, $lastUsed, $created, $updated)
                ON CONFLICT(Id) DO UPDATE SET
                    Title = excluded.Title,
                    Content = excluded.Content,
                    Category = excluded.Category,
                    Keywords = excluded.Keywords,
                    IsPinned = excluded.IsPinned,
                    IsEnabled = excluded.IsEnabled,
                    SourceSessionId = COALESCE(excluded.SourceSessionId, UserMemories.SourceSessionId),
                    UpdatedAtUtc = excluded.UpdatedAtUtc;
                """;
            cmd.Parameters.AddWithValue("$id", memory.Id);
            cmd.Parameters.AddWithValue("$title", memory.Title);
            cmd.Parameters.AddWithValue("$content", memory.Content);
            cmd.Parameters.AddWithValue("$category", memory.Category);
            cmd.Parameters.AddWithValue("$keywords", memory.Keywords);
            cmd.Parameters.AddWithValue("$isPinned", memory.IsPinned ? 1 : 0);
            cmd.Parameters.AddWithValue("$isEnabled", memory.IsEnabled ? 1 : 0);
            cmd.Parameters.AddWithValue("$sourceSessionId", string.IsNullOrWhiteSpace(memory.SourceSessionId) ? DBNull.Value : memory.SourceSessionId.Trim());
            cmd.Parameters.AddWithValue("$useCount", Math.Max(0, memory.UseCount));
            cmd.Parameters.AddWithValue("$lastUsed", memory.LastUsedAtUtc.HasValue ? memory.LastUsedAtUtc.Value : DBNull.Value);
            cmd.Parameters.AddWithValue("$created", memory.CreatedAtUtc);
            cmd.Parameters.AddWithValue("$updated", memory.UpdatedAtUtc);
            cmd.ExecuteNonQuery();
        }

        return memory;
    }

    public UserMemory? GetMemory(string memoryId)
    {
        if (string.IsNullOrWhiteSpace(memoryId))
        {
            return null;
        }

        EnsureInitialized();
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT Id, Title, Content, Category, Keywords, IsPinned, IsEnabled, SourceSessionId, UseCount, LastUsedAtUtc, CreatedAtUtc, UpdatedAtUtc
            FROM UserMemories
            WHERE Id = $id;
            """;
        cmd.Parameters.AddWithValue("$id", memoryId.Trim());
        using var reader = cmd.ExecuteReader();
        return reader.Read() ? ReadUserMemory(reader) : null;
    }

    public IReadOnlyList<UserMemory> QueryMemories(string? searchQuery = null, string? filterId = null, int limit = 200)
    {
        EnsureInitialized();
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();

        var whereClauses = new List<string>(3);
        var normFilter = filterId?.Trim().ToLowerInvariant();
        if (!string.IsNullOrWhiteSpace(normFilter) && normFilter != "all")
        {
            if (normFilter == "enabled")
            {
                whereClauses.Add("m.IsEnabled = 1");
            }
            else if (normFilter == "pinned")
            {
                whereClauses.Add("m.IsEnabled = 1 AND m.IsPinned = 1");
            }
            else if (normFilter == "disabled")
            {
                whereClauses.Add("m.IsEnabled = 0");
            }
            else if (normFilter.StartsWith("cat:", StringComparison.Ordinal))
            {
                var cat = MemoryCategories.Normalize(normFilter["cat:".Length..]);
                whereClauses.Add("m.Category = $filterCategory");
                cmd.Parameters.AddWithValue("$filterCategory", cat);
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
                        m.Title LIKE $likePattern ESCAPE '\'
                        OR m.Content LIKE $likePattern ESCAPE '\'
                        OR m.Keywords LIKE $likePattern ESCAPE '\'
                        OR m.rowid IN (
                            SELECT rowid FROM UserMemoriesFts WHERE UserMemoriesFts MATCH $ftsQuery
                        )
                    )
                    """);
            }
            else
            {
                whereClauses.Add("""
                    (
                        m.Title LIKE $likePattern ESCAPE '\'
                        OR m.Content LIKE $likePattern ESCAPE '\'
                        OR m.Keywords LIKE $likePattern ESCAPE '\'
                    )
                    """);
            }
        }

        var whereSql = whereClauses.Count > 0 ? "WHERE " + string.Join(" AND ", whereClauses) : string.Empty;
        cmd.CommandText = $"""
            SELECT m.Id, m.Title, m.Content, m.Category, m.Keywords, m.IsPinned, m.IsEnabled, m.SourceSessionId,
                   m.UseCount, m.LastUsedAtUtc, m.CreatedAtUtc, m.UpdatedAtUtc
            FROM UserMemories m
            {whereSql}
            ORDER BY m.IsEnabled DESC, m.IsPinned DESC, m.UpdatedAtUtc DESC
            LIMIT $limit;
            """;
        cmd.Parameters.AddWithValue("$limit", Math.Clamp(limit, 1, 500));

        var list = new List<UserMemory>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            list.Add(ReadUserMemory(reader));
        }

        return list;
    }

    public IReadOnlyList<UserMemory> GetPinnedEnabledMemories()
    {
        EnsureInitialized();
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT Id, Title, Content, Category, Keywords, IsPinned, IsEnabled, SourceSessionId, UseCount, LastUsedAtUtc, CreatedAtUtc, UpdatedAtUtc
            FROM UserMemories
            WHERE IsEnabled = 1 AND IsPinned = 1
            ORDER BY UpdatedAtUtc DESC;
            """;

        var list = new List<UserMemory>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            list.Add(ReadUserMemory(reader));
        }

        return list;
    }

    public IReadOnlyList<UserMemory> GetEnabledNonPinnedMemories(int limit = 200)
    {
        EnsureInitialized();
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT Id, Title, Content, Category, Keywords, IsPinned, IsEnabled, SourceSessionId, UseCount, LastUsedAtUtc, CreatedAtUtc, UpdatedAtUtc
            FROM UserMemories
            WHERE IsEnabled = 1 AND IsPinned = 0
            ORDER BY UpdatedAtUtc DESC
            LIMIT $limit;
            """;
        cmd.Parameters.AddWithValue("$limit", Math.Clamp(limit, 1, 500));

        var list = new List<UserMemory>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            list.Add(ReadUserMemory(reader));
        }

        return list;
    }

    public IReadOnlyList<UserMemory> SearchEnabledMemoriesByFts(IReadOnlyList<string> phrases, int limit = 40)
    {
        EnsureInitialized();
        if (phrases is null || phrases.Count == 0)
        {
            return [];
        }

        var validPhrases = phrases
            .Where(static p => !string.IsNullOrWhiteSpace(p))
            .Select(static p => p.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(10)
            .ToList();
        if (validPhrases.Count == 0)
        {
            return [];
        }

        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();

        var ftsEligible = validPhrases.Where(static p => p.Length >= 3).ToList();
        var conditions = new List<string>(validPhrases.Count + 1);
        if (_ftsEnabled && ftsEligible.Count > 0)
        {
            var orExpr = string.Join(" OR ", ftsEligible.Select(BuildFtsPhrase));
            cmd.Parameters.AddWithValue("$ftsExpr", orExpr);
            conditions.Add("m.rowid IN (SELECT rowid FROM UserMemoriesFts WHERE UserMemoriesFts MATCH $ftsExpr)");
        }

        for (var i = 0; i < validPhrases.Count; i++)
        {
            var pName = $"$lk{i}";
            cmd.Parameters.AddWithValue(pName, $"%{EscapeLike(validPhrases[i])}%");
            conditions.Add($"(m.Title LIKE {pName} ESCAPE '\\' OR m.Content LIKE {pName} ESCAPE '\\' OR m.Keywords LIKE {pName} ESCAPE '\\')");
        }

        cmd.CommandText = $"""
            SELECT m.Id, m.Title, m.Content, m.Category, m.Keywords, m.IsPinned, m.IsEnabled, m.SourceSessionId,
                   m.UseCount, m.LastUsedAtUtc, m.CreatedAtUtc, m.UpdatedAtUtc
            FROM UserMemories m
            WHERE m.IsEnabled = 1 AND m.IsPinned = 0
              AND ({string.Join(" OR ", conditions)})
            ORDER BY m.UpdatedAtUtc DESC
            LIMIT $limit;
            """;
        cmd.Parameters.AddWithValue("$limit", Math.Clamp(limit, 1, 100));

        var list = new List<UserMemory>();
        try
        {
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                list.Add(ReadUserMemory(reader));
            }
        }
        catch (SqliteException)
        {
            // Fallback gracefully if an unusual token upsets FTS5 parser
            return [];
        }

        return list;
    }

    public void SetMemoryEnabled(string memoryId, bool isEnabled)
    {
        EnsureInitialized();
        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE UserMemories SET IsEnabled = $enabled, UpdatedAtUtc = $updated WHERE Id = $id;";
            cmd.Parameters.AddWithValue("$id", memoryId);
            cmd.Parameters.AddWithValue("$enabled", isEnabled ? 1 : 0);
            cmd.Parameters.AddWithValue("$updated", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            cmd.ExecuteNonQuery();
        }
    }

    public void SetMemoryPinned(string memoryId, bool isPinned)
    {
        EnsureInitialized();
        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE UserMemories SET IsPinned = $pinned, UpdatedAtUtc = $updated WHERE Id = $id;";
            cmd.Parameters.AddWithValue("$id", memoryId);
            cmd.Parameters.AddWithValue("$pinned", isPinned ? 1 : 0);
            cmd.Parameters.AddWithValue("$updated", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            cmd.ExecuteNonQuery();
        }
    }

    public bool DeleteMemory(string memoryId)
    {
        if (string.IsNullOrWhiteSpace(memoryId))
        {
            return false;
        }

        EnsureInitialized();
        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM UserMemories WHERE Id = $id;";
            cmd.Parameters.AddWithValue("$id", memoryId.Trim());
            return cmd.ExecuteNonQuery() > 0;
        }
    }

    public void RecordMemoriesUsed(IReadOnlyList<string> memoryIds, long usedAtUtc)
    {
        if (memoryIds is null || memoryIds.Count == 0)
        {
            return;
        }

        EnsureInitialized();
        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var tx = conn.BeginTransaction();
            foreach (var id in memoryIds)
            {
                if (string.IsNullOrWhiteSpace(id))
                {
                    continue;
                }

                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = """
                    UPDATE UserMemories SET
                        UseCount = UseCount + 1,
                        LastUsedAtUtc = $usedAt
                    WHERE Id = $id;
                    """;
                cmd.Parameters.AddWithValue("$id", id);
                cmd.Parameters.AddWithValue("$usedAt", usedAtUtc);
                cmd.ExecuteNonQuery();
            }

            tx.Commit();
        }
    }

    public MemorySummaryCounts GetMemorySummaryCounts()
    {
        EnsureInitialized();
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT
                COUNT(*),
                COALESCE(SUM(CASE WHEN IsEnabled = 1 THEN 1 ELSE 0 END), 0),
                COALESCE(SUM(CASE WHEN IsEnabled = 1 AND IsPinned = 1 THEN 1 ELSE 0 END), 0)
            FROM UserMemories;
            """;
        using var reader = cmd.ExecuteReader();
        if (reader.Read())
        {
            return new MemorySummaryCounts(
                Total: reader.GetInt32(0),
                Enabled: reader.GetInt32(1),
                Pinned: reader.GetInt32(2));
        }

        return new MemorySummaryCounts(0, 0, 0);
    }

    public (int Added, int Skipped) ImportMemories(IReadOnlyList<UserMemory> incoming)
    {
        if (incoming is null || incoming.Count == 0)
        {
            return (0, 0);
        }

        var existing = QueryMemories(limit: 500);
        var existingSignatures = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in existing)
        {
            existingSignatures.Add(BuildMemoryDedupKey(e.Title, e.Content));
            existingSignatures.Add(NormalizeDedupText(e.Content));
        }

        var added = 0;
        var skipped = 0;
        foreach (var raw in incoming)
        {
            if (raw is null || string.IsNullOrWhiteSpace(raw.Content))
            {
                skipped++;
                continue;
            }

            var contentNorm = NormalizeDedupText(raw.Content);
            var title = string.IsNullOrWhiteSpace(raw.Title)
                ? UserMemory.DeriveShortTitle(raw.Content)
                : raw.Title.Trim();
            var sig = BuildMemoryDedupKey(title, raw.Content);
            if (existingSignatures.Contains(sig) || existingSignatures.Contains(contentNorm))
            {
                skipped++;
                continue;
            }

            var copy = new UserMemory
            {
                Id = Guid.NewGuid().ToString("N"),
                Title = title,
                Content = raw.Content.Trim(),
                Category = MemoryCategories.Normalize(raw.Category),
                Keywords = NormalizeKeywords(raw.Keywords),
                IsPinned = raw.IsPinned,
                IsEnabled = raw.IsEnabled,
                SourceSessionId = raw.SourceSessionId,
                UseCount = Math.Max(0, raw.UseCount),
                LastUsedAtUtc = raw.LastUsedAtUtc,
                CreatedAtUtc = raw.CreatedAtUtc > 0 ? raw.CreatedAtUtc : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                UpdatedAtUtc = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            };

            SaveMemory(copy);
            existingSignatures.Add(sig);
            existingSignatures.Add(contentNorm);
            added++;
        }

        return (added, skipped);
    }

    private static UserMemory ReadUserMemory(SqliteDataReader r) => new()
    {
        Id = r.GetString(0),
        Title = r.GetString(1),
        Content = r.GetString(2),
        Category = r.GetString(3),
        Keywords = r.IsDBNull(4) ? string.Empty : r.GetString(4),
        IsPinned = r.GetInt32(5) != 0,
        IsEnabled = r.GetInt32(6) != 0,
        SourceSessionId = r.IsDBNull(7) ? null : r.GetString(7),
        UseCount = r.GetInt32(8),
        LastUsedAtUtc = r.IsDBNull(9) ? null : r.GetInt64(9),
        CreatedAtUtc = r.GetInt64(10),
        UpdatedAtUtc = r.GetInt64(11),
    };

    private static string NormalizeKeywords(string? keywords)
    {
        if (string.IsNullOrWhiteSpace(keywords))
        {
            return string.Empty;
        }

        var parts = keywords
            .Split([',', '，', ';', '；', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(static k => !string.IsNullOrWhiteSpace(k))
            .Distinct(StringComparer.OrdinalIgnoreCase);
        return string.Join(", ", parts);
    }

    private static string BuildMemoryDedupKey(string title, string content) =>
        NormalizeDedupText(title) + "||" + NormalizeDedupText(content);

    private static string NormalizeDedupText(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var sb = new System.Text.StringBuilder(text.Length);
        foreach (var ch in text.Trim())
        {
            if (!char.IsWhiteSpace(ch) && !char.IsPunctuation(ch))
            {
                sb.Append(char.ToLower(ch, CultureInfo.InvariantCulture));
            }
        }

        return sb.ToString();
    }
}

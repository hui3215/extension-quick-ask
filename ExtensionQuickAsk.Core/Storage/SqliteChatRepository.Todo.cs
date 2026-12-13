using ExtensionQuickAsk.Core.Models;
using Microsoft.Data.Sqlite;

namespace ExtensionQuickAsk.Core.Storage;

public sealed partial class SqliteChatRepository
{
    public TodoItem SaveTodo(TodoItem todo)
    {
        ArgumentNullException.ThrowIfNull(todo);
        EnsureInitialized();

        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (string.IsNullOrWhiteSpace(todo.Id))
        {
            todo.Id = Guid.NewGuid().ToString("N");
        }

        todo.Title = todo.Title?.Trim() ?? string.Empty;
        todo.Notes = todo.Notes?.Trim() ?? string.Empty;
        todo.Category = string.IsNullOrWhiteSpace(todo.Category) ? null : todo.Category.Trim().TrimStart('#');
        if (todo.CreatedAtUtc <= 0)
        {
            todo.CreatedAtUtc = now;
        }

        todo.UpdatedAtUtc = now;
        if (todo.Status == TodoStatus.Completed && !todo.CompletedAtUtc.HasValue)
        {
            todo.CompletedAtUtc = now;
        }
        else if (todo.Status is TodoStatus.Pending or TodoStatus.InProgress)
        {
            todo.CompletedAtUtc = null;
        }

        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO TodoItems
                    (Id, Title, Notes, Status, Priority, Category, DueAtUtc, RemindAtUtc, IsReminded,
                     SourceSessionId, SourceMessageId, CreatedAtUtc, UpdatedAtUtc, CompletedAtUtc)
                VALUES
                    ($id, $title, $notes, $status, $priority, $category, $dueAt, $remindAt, $isReminded,
                     $sourceSessionId, $sourceMessageId, $created, $updated, $completed)
                ON CONFLICT(Id) DO UPDATE SET
                    Title = excluded.Title,
                    Notes = excluded.Notes,
                    Status = excluded.Status,
                    Priority = excluded.Priority,
                    Category = excluded.Category,
                    DueAtUtc = excluded.DueAtUtc,
                    RemindAtUtc = excluded.RemindAtUtc,
                    IsReminded = CASE
                        WHEN COALESCE(TodoItems.RemindAtUtc, -1) <> COALESCE(excluded.RemindAtUtc, -1) THEN 0
                        ELSE excluded.IsReminded
                    END,
                    UpdatedAtUtc = excluded.UpdatedAtUtc,
                    CompletedAtUtc = excluded.CompletedAtUtc;
                """;
            cmd.Parameters.AddWithValue("$id", todo.Id);
            cmd.Parameters.AddWithValue("$title", todo.Title);
            cmd.Parameters.AddWithValue("$notes", todo.Notes);
            cmd.Parameters.AddWithValue("$status", (int)todo.Status);
            cmd.Parameters.AddWithValue("$priority", (int)todo.Priority);
            cmd.Parameters.AddWithValue("$category", (object?)todo.Category ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$dueAt", todo.DueAtUtc.HasValue ? todo.DueAtUtc.Value : DBNull.Value);
            cmd.Parameters.AddWithValue("$remindAt", todo.RemindAtUtc.HasValue ? todo.RemindAtUtc.Value : DBNull.Value);
            cmd.Parameters.AddWithValue("$isReminded", todo.IsReminded ? 1 : 0);
            cmd.Parameters.AddWithValue("$sourceSessionId", string.IsNullOrWhiteSpace(todo.SourceSessionId) ? DBNull.Value : todo.SourceSessionId.Trim());
            cmd.Parameters.AddWithValue("$sourceMessageId", todo.SourceMessageId.HasValue ? todo.SourceMessageId.Value : DBNull.Value);
            cmd.Parameters.AddWithValue("$created", todo.CreatedAtUtc);
            cmd.Parameters.AddWithValue("$updated", todo.UpdatedAtUtc);
            cmd.Parameters.AddWithValue("$completed", todo.CompletedAtUtc.HasValue ? todo.CompletedAtUtc.Value : DBNull.Value);
            cmd.ExecuteNonQuery();
        }

        return todo;
    }

    public TodoItem? GetTodo(string todoId)
    {
        if (string.IsNullOrWhiteSpace(todoId))
        {
            return null;
        }

        EnsureInitialized();
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT Id, Title, Notes, Status, Priority, Category, DueAtUtc, RemindAtUtc, IsReminded,
                   SourceSessionId, SourceMessageId, CreatedAtUtc, UpdatedAtUtc, CompletedAtUtc
            FROM TodoItems
            WHERE Id = $id;
            """;
        cmd.Parameters.AddWithValue("$id", todoId.Trim());
        using var reader = cmd.ExecuteReader();
        return reader.Read() ? ReadTodoItem(reader) : null;
    }

    public IReadOnlyList<TodoItem> QueryTodos(string? searchQuery = null, string? filterId = null, int limit = 200)
    {
        EnsureInitialized();
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();

        var nowLocal = DateTimeOffset.Now;
        var todayEndUtc = new DateTimeOffset(nowLocal.Date.AddDays(1).AddTicks(-1), nowLocal.Offset).ToUnixTimeMilliseconds();

        var whereClauses = new List<string>(3);
        var normFilter = filterId?.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(normFilter) || normFilter == "open")
        {
            whereClauses.Add("t.Status IN (0, 1)");
        }
        else if (normFilter == "today_overdue")
        {
            whereClauses.Add("t.Status IN (0, 1) AND t.DueAtUtc IS NOT NULL AND t.DueAtUtc <= $todayEnd");
            cmd.Parameters.AddWithValue("$todayEnd", todayEndUtc);
        }
        else if (normFilter == "high")
        {
            whereClauses.Add("t.Status IN (0, 1) AND t.Priority >= 2");
        }
        else if (normFilter == "in_progress")
        {
            whereClauses.Add("t.Status = 1");
        }
        else if (normFilter == "completed")
        {
            whereClauses.Add("t.Status = 2");
        }
        else if (normFilter != "all")
        {
            whereClauses.Add("t.Status <> 3");
        }

        var trimmedQuery = searchQuery?.Trim();
        if (!string.IsNullOrEmpty(trimmedQuery))
        {
            var escaped = EscapeLike(trimmedQuery);
            cmd.Parameters.AddWithValue("$likePattern", $"%{escaped}%");

            if (_ftsEnabled && trimmedQuery.Length >= 3)
            {
                cmd.Parameters.AddWithValue("$ftsQuery", BuildFtsPhrase(trimmedQuery));
                whereClauses.Add("""
                    (
                        t.Title LIKE $likePattern ESCAPE '\'
                        OR t.Notes LIKE $likePattern ESCAPE '\'
                        OR COALESCE(t.Category, '') LIKE $likePattern ESCAPE '\'
                        OR t.rowid IN (
                            SELECT rowid FROM TodosFts WHERE TodosFts MATCH $ftsQuery
                        )
                    )
                    """);
            }
            else
            {
                whereClauses.Add("""
                    (
                        t.Title LIKE $likePattern ESCAPE '\'
                        OR t.Notes LIKE $likePattern ESCAPE '\'
                        OR COALESCE(t.Category, '') LIKE $likePattern ESCAPE '\'
                    )
                    """);
            }
        }

        var whereSql = whereClauses.Count > 0 ? "WHERE " + string.Join(" AND ", whereClauses) : string.Empty;
        cmd.CommandText = $"""
            SELECT t.Id, t.Title, t.Notes, t.Status, t.Priority, t.Category, t.DueAtUtc, t.RemindAtUtc, t.IsReminded,
                   t.SourceSessionId, t.SourceMessageId, t.CreatedAtUtc, t.UpdatedAtUtc, t.CompletedAtUtc
            FROM TodoItems t
            {whereSql}
            ORDER BY
                CASE WHEN t.Status IN (0, 1) THEN 0 ELSE 1 END ASC,
                t.Priority DESC,
                CASE WHEN t.DueAtUtc IS NULL THEN 1 ELSE 0 END ASC,
                t.DueAtUtc ASC,
                t.UpdatedAtUtc DESC
            LIMIT $limit;
            """;
        cmd.Parameters.AddWithValue("$limit", Math.Clamp(limit, 1, 500));

        var list = new List<TodoItem>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            list.Add(ReadTodoItem(reader));
        }

        return list;
    }

    public void SetTodoStatus(string todoId, TodoStatus status)
    {
        EnsureInitialized();
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                UPDATE TodoItems SET
                    Status = $status,
                    CompletedAtUtc = CASE WHEN $status = 2 THEN $now ELSE NULL END,
                    UpdatedAtUtc = $now
                WHERE Id = $id;
                """;
            cmd.Parameters.AddWithValue("$id", todoId);
            cmd.Parameters.AddWithValue("$status", (int)status);
            cmd.Parameters.AddWithValue("$now", now);
            cmd.ExecuteNonQuery();
        }
    }

    public void SetTodoPriority(string todoId, TodoPriority priority)
    {
        EnsureInitialized();
        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE TodoItems SET Priority = $priority, UpdatedAtUtc = $now WHERE Id = $id;";
            cmd.Parameters.AddWithValue("$id", todoId);
            cmd.Parameters.AddWithValue("$priority", (int)priority);
            cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            cmd.ExecuteNonQuery();
        }
    }

    public bool DeleteTodo(string todoId)
    {
        if (string.IsNullOrWhiteSpace(todoId))
        {
            return false;
        }

        EnsureInitialized();
        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM TodoItems WHERE Id = $id;";
            cmd.Parameters.AddWithValue("$id", todoId.Trim());
            return cmd.ExecuteNonQuery() > 0;
        }
    }

    public int DeleteCompletedTodos()
    {
        EnsureInitialized();
        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM TodoItems WHERE Status IN (2, 3);";
            return cmd.ExecuteNonQuery();
        }
    }

    public IReadOnlyList<TodoItem> GetDueUnremindedTodos(long nowUtcMs)
    {
        EnsureInitialized();
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT Id, Title, Notes, Status, Priority, Category, DueAtUtc, RemindAtUtc, IsReminded,
                   SourceSessionId, SourceMessageId, CreatedAtUtc, UpdatedAtUtc, CompletedAtUtc
            FROM TodoItems
            WHERE Status IN (0, 1)
              AND IsReminded = 0
              AND RemindAtUtc IS NOT NULL
              AND RemindAtUtc <= $now
            ORDER BY RemindAtUtc ASC
            LIMIT 20;
            """;
        cmd.Parameters.AddWithValue("$now", nowUtcMs);

        var list = new List<TodoItem>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            list.Add(ReadTodoItem(reader));
        }

        return list;
    }

    public void MarkTodoReminded(string todoId)
    {
        EnsureInitialized();
        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE TodoItems SET IsReminded = 1 WHERE Id = $id;";
            cmd.Parameters.AddWithValue("$id", todoId);
            cmd.ExecuteNonQuery();
        }
    }

    public TodoSummaryCounts GetTodoSummaryCounts(DateTimeOffset? nowLocal = null)
    {
        EnsureInitialized();
        var referenceNow = nowLocal ?? DateTimeOffset.Now;
        var nowUtcMs = referenceNow.ToUnixTimeMilliseconds();
        var todayStartMs = new DateTimeOffset(referenceNow.Date, referenceNow.Offset).ToUnixTimeMilliseconds();
        var todayEndMs = new DateTimeOffset(referenceNow.Date.AddDays(1).AddTicks(-1), referenceNow.Offset).ToUnixTimeMilliseconds();

        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT
                COALESCE(SUM(CASE WHEN Status IN (0, 1) THEN 1 ELSE 0 END), 0),
                COALESCE(SUM(CASE WHEN Status IN (0, 1) AND DueAtUtc IS NOT NULL AND DueAtUtc >= $todayStart AND DueAtUtc <= $todayEnd AND DueAtUtc >= $now THEN 1 ELSE 0 END), 0),
                COALESCE(SUM(CASE WHEN Status IN (0, 1) AND DueAtUtc IS NOT NULL AND DueAtUtc < $now THEN 1 ELSE 0 END), 0),
                COALESCE(SUM(CASE WHEN Status = 2 THEN 1 ELSE 0 END), 0)
            FROM TodoItems;
            """;
        cmd.Parameters.AddWithValue("$todayStart", todayStartMs);
        cmd.Parameters.AddWithValue("$todayEnd", todayEndMs);
        cmd.Parameters.AddWithValue("$now", nowUtcMs);

        using var reader = cmd.ExecuteReader();
        if (reader.Read())
        {
            return new TodoSummaryCounts(
                OpenCount: reader.GetInt32(0),
                DueTodayCount: reader.GetInt32(1),
                OverdueCount: reader.GetInt32(2),
                CompletedCount: reader.GetInt32(3));
        }

        return new TodoSummaryCounts(0, 0, 0, 0);
    }

    public (int Added, int Skipped) ImportTodosDeduplicated(IReadOnlyList<TodoItem> incoming)
    {
        if (incoming is null || incoming.Count == 0)
        {
            return (0, 0);
        }

        var existingOpen = QueryTodos(filterId: "open", limit: 400);
        var existingKeys = new HashSet<string>(
            existingOpen.Select(static t => NormalizeDedupText(t.Title)),
            StringComparer.OrdinalIgnoreCase);

        var added = 0;
        var skipped = 0;
        foreach (var item in incoming)
        {
            if (item is null || string.IsNullOrWhiteSpace(item.Title))
            {
                skipped++;
                continue;
            }

            var norm = NormalizeDedupText(item.Title);
            if (string.IsNullOrEmpty(norm) || !existingKeys.Add(norm))
            {
                skipped++;
                continue;
            }

            SaveTodo(item);
            added++;
        }

        return (added, skipped);
    }

    private static TodoItem ReadTodoItem(SqliteDataReader r) => new()
    {
        Id = r.GetString(0),
        Title = r.GetString(1),
        Notes = r.IsDBNull(2) ? string.Empty : r.GetString(2),
        Status = (TodoStatus)r.GetInt32(3),
        Priority = (TodoPriority)r.GetInt32(4),
        Category = r.IsDBNull(5) ? null : r.GetString(5),
        DueAtUtc = r.IsDBNull(6) ? null : r.GetInt64(6),
        RemindAtUtc = r.IsDBNull(7) ? null : r.GetInt64(7),
        IsReminded = r.GetInt32(8) != 0,
        SourceSessionId = r.IsDBNull(9) ? null : r.GetString(9),
        SourceMessageId = r.IsDBNull(10) ? null : r.GetInt64(10),
        CreatedAtUtc = r.GetInt64(11),
        UpdatedAtUtc = r.GetInt64(12),
        CompletedAtUtc = r.IsDBNull(13) ? null : r.GetInt64(13),
    };
}

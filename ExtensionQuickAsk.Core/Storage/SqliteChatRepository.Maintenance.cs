using System.Globalization;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Utilities;
using Microsoft.Data.Sqlite;

namespace ExtensionQuickAsk.Core.Storage;

public sealed partial class SqliteChatRepository
{
    public DatabaseDiagnosticsSnapshot GetDiagnosticsSnapshot()
    {
        EnsureInitialized();
        var snapshot = new DatabaseDiagnosticsSnapshot();
        using var conn = OpenConnection();

        snapshot.Counts = ReadEntityCounts(conn);
        snapshot.RecentErrors = ReadRecentRedactedErrors(conn);
        return snapshot;
    }

    public void CreateConsistentBackupTo(string destinationDbPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationDbPath);
        EnsureInitialized();

        var fullDest = Path.GetFullPath(destinationDbPath);
        var dir = Path.GetDirectoryName(fullDest);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        DeleteSqliteFileSet(fullDest);

        lock (_writeLock)
        {
            using var source = OpenConnection();
            var destConnStr = new SqliteConnectionStringBuilder
            {
                DataSource = fullDest,
                Mode = SqliteOpenMode.ReadWriteCreate,
                Pooling = false,
                DefaultTimeout = 15,
            }.ToString();
            using var dest = new SqliteConnection(destConnStr);
            dest.Open();
            source.BackupDatabase(dest);
        }
    }

    public void RestoreFromDatabaseFile(string sourceDbPath, Action<SqliteConnection>? postRestoreTransform = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceDbPath);
        var fullSource = Path.GetFullPath(sourceDbPath);
        if (!File.Exists(fullSource))
        {
            throw new FileNotFoundException("Backup database file not found.", fullSource);
        }

        EnsureInitialized();

        lock (_writeLock)
        {
            // Release idle pooled connections so BackupDatabase can take exclusive destination lock cleanly
            using (var poolHandle = new SqliteConnection(_connectionString))
            {
                SqliteConnection.ClearPool(poolHandle);
            }

            var srcConnStr = new SqliteConnectionStringBuilder
            {
                DataSource = fullSource,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false,
                DefaultTimeout = 15,
            }.ToString();

            using var source = new SqliteConnection(srcConnStr);
            source.Open();

            using var dest = OpenConnection();
            source.BackupDatabase(dest);

            // Re-run schema initializer to apply any migrations & ensure triggers/FTS5 exist
            _ftsEnabled = SqliteSchemaInitializer.Initialize(dest);
            _initialized = true;

            postRestoreTransform?.Invoke(dest);

            // Normalize any streaming status captured mid-flight in the backup into Paused
            RecoverInterruptedStreamingSessionsOnConnection(dest);

            // Rebuild FTS5 indexes to guarantee search consistency with restored rows
            TryRebuildFtsTable(dest, "MessagesFts");
            TryRebuildFtsTable(dest, "UserMemoriesFts");
            TryRebuildFtsTable(dest, "TodosFts");

            // Flush WAL frames into the main DB file
            using (var ckpt = dest.CreateCommand())
            {
                ckpt.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
                ckpt.ExecuteNonQuery();
            }

            SqliteConnection.ClearPool(dest);
        }
    }

    internal static BackupEntityCounts ReadEntityCounts(SqliteConnection connection) => new()
    {
        Sessions = ExecuteScalarCount(connection, "SELECT COUNT(*) FROM Sessions;"),
        Messages = ExecuteScalarCount(connection, "SELECT COUNT(*) FROM Messages;"),
        Providers = ExecuteScalarCount(connection, "SELECT COUNT(*) FROM ProviderConfigs;"),
        CustomProviders = ExecuteScalarCount(connection, "SELECT COUNT(*) FROM ProviderConfigs WHERE IsCustom = 1;"),
        PromptTemplates = ExecuteScalarCount(connection, "SELECT COUNT(*) FROM PromptTemplates;"),
        Memories = ExecuteScalarCount(connection, "SELECT COUNT(*) FROM UserMemories;"),
        Todos = ExecuteScalarCount(connection, "SELECT COUNT(*) FROM TodoItems;"),
        TokenUsageRecords = ExecuteScalarCount(connection, "SELECT COUNT(*) FROM TokenUsageRecords;"),
        WebSearchConfigs = ExecuteScalarCount(connection, "SELECT COUNT(*) FROM WebSearchEngineConfigs;"),
        AiToolConfigs = ExecuteScalarCount(connection, "SELECT COUNT(*) FROM AiToolConfigs;"),
    };

    private static List<RedactedErrorEntryDto> ReadRecentRedactedErrors(SqliteConnection connection)
    {
        var list = new List<RedactedErrorEntryDto>(25);

        try
        {
            using var msgCmd = connection.CreateCommand();
            msgCmd.CommandText = """
                SELECT COALESCE(ProviderId, ''), COALESCE(Model, ''), COALESCE(ErrorMessage, ''), UpdatedAtUtc
                FROM Messages
                WHERE Status = 4 AND ErrorMessage IS NOT NULL AND ErrorMessage != ''
                ORDER BY UpdatedAtUtc DESC
                LIMIT 20;
                """;
            using var reader = msgCmd.ExecuteReader();
            while (reader.Read())
            {
                var updatedMs = reader.GetInt64(3);
                list.Add(new RedactedErrorEntryDto
                {
                    Scope = "message",
                    ProviderId = reader.GetString(0),
                    Model = reader.GetString(1),
                    Message = TruncateRedacted(reader.GetString(2), 400),
                    TimestampUtc = updatedMs > 0
                        ? DateTimeOffset.FromUnixTimeMilliseconds(updatedMs).ToString("O", CultureInfo.InvariantCulture)
                        : string.Empty,
                });
            }
        }
        catch
        {
            // Ignore partial schema errors during diagnostics export
        }

        try
        {
            using var sessCmd = connection.CreateCommand();
            sessCmd.CommandText = """
                SELECT COALESCE(ProviderId, ''), COALESCE(Model, ''), COALESCE(LastError, ''), UpdatedAtUtc
                FROM Sessions
                WHERE Status = 6 AND LastError IS NOT NULL AND LastError != ''
                ORDER BY UpdatedAtUtc DESC
                LIMIT 10;
                """;
            using var reader = sessCmd.ExecuteReader();
            while (reader.Read())
            {
                var updatedMs = reader.GetInt64(3);
                list.Add(new RedactedErrorEntryDto
                {
                    Scope = "session",
                    ProviderId = reader.GetString(0),
                    Model = reader.GetString(1),
                    Message = TruncateRedacted(reader.GetString(2), 400),
                    TimestampUtc = updatedMs > 0
                        ? DateTimeOffset.FromUnixTimeMilliseconds(updatedMs).ToString("O", CultureInfo.InvariantCulture)
                        : string.Empty,
                });
            }
        }
        catch
        {
            // Ignore partial schema errors during diagnostics export
        }

        return list;
    }

    private static void RecoverInterruptedStreamingSessionsOnConnection(SqliteConnection conn)
    {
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

    private static void TryRebuildFtsTable(SqliteConnection conn, string tableName)
    {
        try
        {
            using var existsCmd = conn.CreateCommand();
            existsCmd.CommandText = "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = $name LIMIT 1;";
            existsCmd.Parameters.AddWithValue("$name", tableName);
            if (existsCmd.ExecuteScalar() is null)
            {
                return;
            }

            using var rebuildCmd = conn.CreateCommand();
            rebuildCmd.CommandText = $"INSERT INTO {tableName}({tableName}) VALUES('rebuild');";
            rebuildCmd.ExecuteNonQuery();
        }
        catch (SqliteException)
        {
            // FTS5 might not be enabled or table might not be an external-content FTS5 table
        }
    }

    private static int ExecuteScalarCount(SqliteConnection conn, string sql)
    {
        try
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = sql;
            var scalar = cmd.ExecuteScalar();
            return scalar is null || scalar == DBNull.Value
                ? 0
                : Convert.ToInt32(scalar, CultureInfo.InvariantCulture);
        }
        catch
        {
            return 0;
        }
    }

    private static string TruncateRedacted(string raw, int maxChars)
    {
        var redacted = SecretRedactor.Redact(raw)
            .Replace("\r", " ", StringComparison.Ordinal)
            .Replace("\n", " ", StringComparison.Ordinal)
            .Trim();
        return redacted.Length <= maxChars ? redacted : redacted[..maxChars] + "…";
    }

    private static void DeleteSqliteFileSet(string dbPath)
    {
        foreach (var path in new[] { dbPath, dbPath + "-wal", dbPath + "-shm" })
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch
            {
            }
        }
    }
}

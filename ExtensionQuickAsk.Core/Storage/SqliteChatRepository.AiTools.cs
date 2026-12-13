using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Services;
using Microsoft.Data.Sqlite;

namespace ExtensionQuickAsk.Core.Storage;

public sealed partial class SqliteChatRepository
{
    public IReadOnlyList<AiToolConfig> GetAllAiToolConfigs()
    {
        EnsureInitialized();
        var map = new Dictionary<string, AiToolConfig>(StringComparer.OrdinalIgnoreCase);

        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT ToolId, Enabled, ConfigJson, UpdatedAtUtc
            FROM AiToolConfigs;
            """;
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            var cfg = ReadAiToolConfig(reader);
            map[cfg.ToolId] = cfg;
        }

        var ordered = new List<AiToolConfig>(AiToolRegistry.AllTools.Count);
        foreach (var desc in AiToolRegistry.AllTools)
        {
            ordered.Add(map.TryGetValue(desc.ToolId, out var existing)
                ? existing
                : AiToolRegistry.CreateDefaultConfig(desc.ToolId));
        }

        return ordered;
    }

    public AiToolConfig GetAiToolConfig(string toolId)
    {
        EnsureInitialized();
        var desc = AiToolRegistry.GetDescriptor(toolId);
        var normalizedId = desc?.ToolId ?? toolId?.Trim().ToLowerInvariant() ?? string.Empty;

        if (!string.IsNullOrEmpty(normalizedId))
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT ToolId, Enabled, ConfigJson, UpdatedAtUtc
                FROM AiToolConfigs
                WHERE ToolId = $toolId;
                """;
            cmd.Parameters.AddWithValue("$toolId", normalizedId);
            using var reader = cmd.ExecuteReader();
            if (reader.Read())
            {
                return ReadAiToolConfig(reader);
            }
        }

        return AiToolRegistry.CreateDefaultConfig(normalizedId);
    }

    public void SaveAiToolConfig(AiToolConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        EnsureInitialized();

        var desc = AiToolRegistry.GetDescriptor(config.ToolId);
        var normalizedId = desc?.ToolId ?? config.ToolId.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(normalizedId))
        {
            return;
        }

        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO AiToolConfigs
                    (ToolId, Enabled, ConfigJson, UpdatedAtUtc)
                VALUES
                    ($toolId, $enabled, $configJson, $updated)
                ON CONFLICT(ToolId) DO UPDATE SET
                    Enabled = excluded.Enabled,
                    ConfigJson = excluded.ConfigJson,
                    UpdatedAtUtc = excluded.UpdatedAtUtc;
                """;
            cmd.Parameters.AddWithValue("$toolId", normalizedId);
            cmd.Parameters.AddWithValue("$enabled", config.Enabled ? 1 : 0);
            cmd.Parameters.AddWithValue("$configJson", string.IsNullOrWhiteSpace(config.ConfigJson) ? DBNull.Value : config.ConfigJson);
            cmd.Parameters.AddWithValue("$updated", now);
            cmd.ExecuteNonQuery();
        }
    }

    public void SetAiToolEnabled(string toolId, bool enabled)
    {
        var existing = GetAiToolConfig(toolId);
        existing.Enabled = enabled;
        SaveAiToolConfig(existing);
    }

    public void SetAiToolGroupEnabled(string groupId, bool enabled)
    {
        EnsureInitialized();
        var tools = AiToolRegistry.GetToolsByGroup(groupId);
        if (tools.Count == 0)
        {
            return;
        }

        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var tx = conn.BeginTransaction();
            foreach (var tool in tools)
            {
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = """
                    INSERT INTO AiToolConfigs
                        (ToolId, Enabled, ConfigJson, UpdatedAtUtc)
                    VALUES
                        ($toolId, $enabled, $defaultJson, $updated)
                    ON CONFLICT(ToolId) DO UPDATE SET
                        Enabled = excluded.Enabled,
                        UpdatedAtUtc = excluded.UpdatedAtUtc;
                    """;
                var defaultJson = AiToolRegistry.GetDefaultConfigJson(tool.ToolId);
                cmd.Parameters.AddWithValue("$toolId", tool.ToolId);
                cmd.Parameters.AddWithValue("$enabled", enabled ? 1 : 0);
                cmd.Parameters.AddWithValue("$defaultJson", string.IsNullOrWhiteSpace(defaultJson) ? DBNull.Value : defaultJson);
                cmd.Parameters.AddWithValue("$updated", now);
                cmd.ExecuteNonQuery();
            }

            tx.Commit();
        }
    }

    public void ResetAllAiToolConfigs()
    {
        EnsureInitialized();
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var tx = conn.BeginTransaction();
            foreach (var tool in AiToolRegistry.AllTools)
            {
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = """
                    INSERT INTO AiToolConfigs
                        (ToolId, Enabled, ConfigJson, UpdatedAtUtc)
                    VALUES
                        ($toolId, $enabled, $configJson, $updated)
                    ON CONFLICT(ToolId) DO UPDATE SET
                        Enabled = excluded.Enabled,
                        ConfigJson = excluded.ConfigJson,
                        UpdatedAtUtc = excluded.UpdatedAtUtc;
                    """;
                var defaultJson = AiToolRegistry.GetDefaultConfigJson(tool.ToolId);
                cmd.Parameters.AddWithValue("$toolId", tool.ToolId);
                cmd.Parameters.AddWithValue("$enabled", tool.DefaultEnabled ? 1 : 0);
                cmd.Parameters.AddWithValue("$configJson", string.IsNullOrWhiteSpace(defaultJson) ? DBNull.Value : defaultJson);
                cmd.Parameters.AddWithValue("$updated", now);
                cmd.ExecuteNonQuery();
            }

            tx.Commit();
        }
    }

    private static AiToolConfig ReadAiToolConfig(SqliteDataReader r) => new()
    {
        ToolId = r.GetString(0),
        Enabled = r.GetInt32(1) != 0,
        ConfigJson = r.IsDBNull(2) ? null : r.GetString(2),
        UpdatedAtUtc = r.IsDBNull(3) ? 0 : r.GetInt64(3),
    };
}

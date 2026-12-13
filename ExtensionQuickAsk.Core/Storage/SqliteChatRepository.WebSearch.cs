using ExtensionQuickAsk.Core.Models;
using Microsoft.Data.Sqlite;

namespace ExtensionQuickAsk.Core.Storage;

public sealed partial class SqliteChatRepository
{
    public IReadOnlyList<WebSearchEngineConfig> GetAllWebSearchEngineConfigs()
    {
        EnsureInitialized();
        var map = new Dictionary<string, WebSearchEngineConfig>(StringComparer.OrdinalIgnoreCase);

        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT EngineId, BaseUrl, EncryptedApiKey, ApiKeyHint, UpdatedAtUtc
            FROM WebSearchEngineConfigs;
            """;
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            var cfg = ReadWebSearchEngineConfig(reader);
            map[cfg.EngineId] = cfg;
        }

        var ordered = new List<WebSearchEngineConfig>(WebSearchEngineMetadata.AllEngines.Count);
        foreach (var descriptor in WebSearchEngineMetadata.AllEngines)
        {
            if (map.TryGetValue(descriptor.EngineId, out var existing))
            {
                ordered.Add(existing);
            }
            else
            {
                ordered.Add(WebSearchEngineMetadata.CreateDefaultConfig(descriptor.EngineId));
            }
        }

        return ordered;
    }

    public WebSearchEngineConfig GetWebSearchEngineConfig(string engineId)
    {
        EnsureInitialized();
        var normalized = WebSearchEngineMetadata.NormalizeEngineId(engineId);

        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT EngineId, BaseUrl, EncryptedApiKey, ApiKeyHint, UpdatedAtUtc
            FROM WebSearchEngineConfigs
            WHERE EngineId = $engineId;
            """;
        cmd.Parameters.AddWithValue("$engineId", normalized);
        using var reader = cmd.ExecuteReader();
        return reader.Read()
            ? ReadWebSearchEngineConfig(reader)
            : WebSearchEngineMetadata.CreateDefaultConfig(normalized);
    }

    public void SaveWebSearchEngineConfig(WebSearchEngineConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        EnsureInitialized();

        var normalized = WebSearchEngineMetadata.NormalizeEngineId(config.EngineId);
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var baseUrl = config.BaseUrl?.Trim() ?? string.Empty;

        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO WebSearchEngineConfigs
                    (EngineId, BaseUrl, EncryptedApiKey, ApiKeyHint, UpdatedAtUtc)
                VALUES
                    ($engineId, $baseUrl, $encKey, $hint, $updated)
                ON CONFLICT(EngineId) DO UPDATE SET
                    BaseUrl = excluded.BaseUrl,
                    EncryptedApiKey = excluded.EncryptedApiKey,
                    ApiKeyHint = excluded.ApiKeyHint,
                    UpdatedAtUtc = excluded.UpdatedAtUtc;
                """;
            cmd.Parameters.AddWithValue("$engineId", normalized);
            cmd.Parameters.AddWithValue("$baseUrl", baseUrl);
            cmd.Parameters.AddWithValue("$encKey", string.IsNullOrWhiteSpace(config.EncryptedApiKey) ? DBNull.Value : config.EncryptedApiKey);
            cmd.Parameters.AddWithValue("$hint", string.IsNullOrWhiteSpace(config.ApiKeyHint) ? DBNull.Value : config.ApiKeyHint);
            cmd.Parameters.AddWithValue("$updated", now);
            cmd.ExecuteNonQuery();
        }
    }

    private static WebSearchEngineConfig ReadWebSearchEngineConfig(SqliteDataReader r) => new()
    {
        EngineId = WebSearchEngineMetadata.NormalizeEngineId(r.GetString(0)),
        BaseUrl = r.IsDBNull(1) ? string.Empty : r.GetString(1),
        EncryptedApiKey = r.IsDBNull(2) ? null : r.GetString(2),
        ApiKeyHint = r.IsDBNull(3) ? null : r.GetString(3),
        UpdatedAtUtc = r.IsDBNull(4) ? 0 : r.GetInt64(4),
    };
}

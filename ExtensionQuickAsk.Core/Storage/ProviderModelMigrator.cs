using System.Text.Json;
using ExtensionQuickAsk.Core.Catalog;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Serialization;
using Microsoft.Data.Sqlite;

namespace ExtensionQuickAsk.Core.Storage;

/// <summary>
/// Losslessly migrates legacy ProviderConfigs (PresetModelsJson and non-nullable v1 ModelsJson)
/// into override-only v2 AiModelInfo entries without discarding any user-added models,
/// explicit toggles, custom prices, or customized capabilities/context windows.
/// </summary>
public static class ProviderModelMigrator
{
    public const string MigrationMetaKey = "provider_models_override_v2";

    public static bool MigrateProviderConfig(ProviderConfig cfg, IModelCatalogService? catalogService = null)
    {
        ArgumentNullException.ThrowIfNull(cfg);

        var catalog = catalogService ?? ModelCatalogService.Default;
        var changed = false;

        var merged = new List<AiModelInfo>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 1. Migrate existing ModelsJson entries
        foreach (var entry in cfg.Models)
        {
            if (string.IsNullOrWhiteSpace(entry.Id))
            {
                changed = true;
                continue;
            }

            var id = entry.Id.Trim();
            if (!seen.Add(id))
            {
                changed = true;
                continue;
            }

            if (entry.OverrideSchemaVersion >= AiModelInfo.CurrentOverrideSchemaVersion)
            {
                entry.Id = id;
                merged.Add(entry);
                continue;
            }

            changed = true;
            var migrated = MigrateLegacyEntry(cfg.ProviderId, entry, catalog);
            merged.Add(migrated);
        }

        // 2. Ensure DefaultModel is present and enabled if missing
        var defaultModel = cfg.DefaultModel?.Trim();
        if (!string.IsNullOrWhiteSpace(defaultModel) && seen.Add(defaultModel))
        {
            changed = true;
            merged.Insert(0, CreateMigratedStub(cfg.ProviderId, defaultModel, catalog));
        }

        // 3. Merge any legacy PresetModels not already in ModelsJson (zero data loss)
        foreach (var rawPreset in cfg.PresetModels)
        {
            var presetId = rawPreset?.Trim();
            if (string.IsNullOrWhiteSpace(presetId) || !seen.Add(presetId))
            {
                continue;
            }

            changed = true;
            merged.Add(CreateMigratedStub(cfg.ProviderId, presetId, catalog));
        }

        if (changed)
        {
            cfg.Models = merged;
        }

        return changed;
    }

    internal static void MigrateDatabaseIfNeeded(SqliteConnection connection, IModelCatalogService? catalogService = null)
    {
        using (var checkCmd = connection.CreateCommand())
        {
            checkCmd.CommandText = "SELECT Value FROM SchemaMeta WHERE Key = $key LIMIT 1;";
            checkCmd.Parameters.AddWithValue("$key", MigrationMetaKey);
            if (checkCmd.ExecuteScalar() is not null)
            {
                return;
            }
        }

        var catalog = catalogService ?? ModelCatalogService.Default;
        var updates = new List<(string ProviderId, string ModelsJson, string PresetsJson)>();

        using (var queryCmd = connection.CreateCommand())
        {
            queryCmd.CommandText = """
                SELECT ProviderId, DefaultModel, PresetModelsJson, ModelsJson
                FROM ProviderConfigs;
                """;
            using var reader = queryCmd.ExecuteReader();
            while (reader.Read())
            {
                var providerId = reader.GetString(0);
                var defaultModel = reader.GetString(1);
                var presetsJson = reader.IsDBNull(2) ? "[]" : reader.GetString(2);
                var modelsJson = reader.IsDBNull(3) ? null : reader.GetString(3);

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
                if (!string.IsNullOrWhiteSpace(modelsJson))
                {
                    try
                    {
                        models = JsonSerializer.Deserialize(modelsJson, CoreJsonContext.Default.ListAiModelInfo) ?? [];
                    }
                    catch (JsonException)
                    {
                        models = [];
                    }
                }

                var tempCfg = new ProviderConfig
                {
                    ProviderId = providerId,
                    DefaultModel = defaultModel,
                    PresetModels = presets,
                    Models = models,
                };

                var migrated = MigrateProviderConfig(tempCfg, catalog);
                if (migrated || string.IsNullOrWhiteSpace(modelsJson))
                {
                    var newModelsJson = JsonSerializer.Serialize(tempCfg.Models, CoreJsonContext.Default.ListAiModelInfo);
                    var newPresetsJson = JsonSerializer.Serialize(tempCfg.Models.Select(m => m.Id).ToList(), CoreJsonContext.Default.ListString);
                    updates.Add((providerId, newModelsJson, newPresetsJson));
                }
            }
        }

        using var tx = connection.BeginTransaction();
        foreach (var (providerId, modelsJson, presetsJson) in updates)
        {
            using var updCmd = connection.CreateCommand();
            updCmd.Transaction = tx;
            updCmd.CommandText = """
                UPDATE ProviderConfigs
                SET ModelsJson = $modelsJson,
                    PresetModelsJson = $presetsJson
                WHERE ProviderId = $id;
                """;
            updCmd.Parameters.AddWithValue("$modelsJson", modelsJson);
            updCmd.Parameters.AddWithValue("$presetsJson", presetsJson);
            updCmd.Parameters.AddWithValue("$id", providerId);
            updCmd.ExecuteNonQuery();
        }

        using (var markCmd = connection.CreateCommand())
        {
            markCmd.Transaction = tx;
            markCmd.CommandText = """
                INSERT INTO SchemaMeta (Key, Value, UpdatedAtUtc)
                VALUES ($key, '1', $now)
                ON CONFLICT(Key) DO UPDATE SET Value = '1', UpdatedAtUtc = excluded.UpdatedAtUtc;
                """;
            markCmd.Parameters.AddWithValue("$key", MigrationMetaKey);
            markCmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            markCmd.ExecuteNonQuery();
        }

        tx.Commit();
    }

    private static AiModelInfo MigrateLegacyEntry(string providerId, AiModelInfo legacy, IModelCatalogService catalog)
    {
        var id = legacy.Id.Trim();
        var lower = id.ToLowerInvariant();

        var legacyCtx = LegacyInferContextWindow(lower);
        var legacyVision = LegacyInferSupportsVision(lower);
        var legacyReasoning = LegacyInferSupportsReasoning(lower);

        // Preserve any value that differs from the legacy hardcoded baseline (indicating user edit or API value);
        // clear values that merely echoed the old baseline so the model benefits from smart catalog defaults.
        int? overrideCtx = legacy.ContextWindowTokens is > 0 && legacy.ContextWindowTokens.Value != legacyCtx
            ? legacy.ContextWindowTokens.Value
            : null;
        bool? overrideVision = legacy.SupportsVision.HasValue && legacy.SupportsVision.Value != legacyVision
            ? legacy.SupportsVision.Value
            : null;
        bool? overrideReasoning = legacy.SupportsReasoning.HasValue && legacy.SupportsReasoning.Value != legacyReasoning
            ? legacy.SupportsReasoning.Value
            : null;

        var inCatalog = catalog.CurrentCatalog.IsCatalogModelForProvider(providerId, id) ||
                        catalog.FindModelEntry(providerId, id) is not null;

        return new AiModelInfo
        {
            Id = id,
            DisplayName = string.IsNullOrWhiteSpace(legacy.DisplayName) ? null : legacy.DisplayName.Trim(),
            ContextWindowTokens = overrideCtx,
            MaxOutputTokens = legacy.MaxOutputTokens is > 0 ? legacy.MaxOutputTokens : null,
            SupportsVision = overrideVision,
            SupportsReasoning = overrideReasoning,
            SupportsToolCalling = legacy.SupportsToolCalling,
            ReasoningEffort = ModelCatalogDisplayHelpers.NormalizeReasoningLevel(legacy.ReasoningEffort),
            Temperature = legacy.Temperature,
            Enabled = legacy.Enabled ?? true,
            InputPricePerMillionUsd = legacy.InputPricePerMillionUsd,
            OutputPricePerMillionUsd = legacy.OutputPricePerMillionUsd,
            CachedInputPricePerMillionUsd = legacy.CachedInputPricePerMillionUsd,
            IsUserAdded = legacy.IsUserAdded || !inCatalog,
            IsFromRemoteApi = legacy.IsFromRemoteApi,
            ApiDisplayName = legacy.ApiDisplayName,
            ApiContextWindowTokens = legacy.ApiContextWindowTokens,
            ApiMaxOutputTokens = legacy.ApiMaxOutputTokens,
            ApiSupportsVision = legacy.ApiSupportsVision,
            ApiSupportsReasoning = legacy.ApiSupportsReasoning,
            ApiSupportsToolCalling = legacy.ApiSupportsToolCalling,
            OverrideSchemaVersion = AiModelInfo.CurrentOverrideSchemaVersion,
        };
    }

    private static AiModelInfo CreateMigratedStub(string providerId, string modelId, IModelCatalogService catalog)
    {
        var inCatalog = catalog.CurrentCatalog.IsCatalogModelForProvider(providerId, modelId) ||
                        catalog.FindModelEntry(providerId, modelId) is not null;
        return new AiModelInfo
        {
            Id = modelId,
            Enabled = true,
            IsUserAdded = !inCatalog,
            OverrideSchemaVersion = AiModelInfo.CurrentOverrideSchemaVersion,
        };
    }

    // Exact v1 hardcoded inference formulas, preserved strictly for lossless v1 -> v2 migration diffing.
    private static int LegacyInferContextWindow(string lower)
    {
        if (lower.Contains("gemini-2.5", StringComparison.Ordinal) ||
            lower.Contains("gemini-2.0", StringComparison.Ordinal) ||
            lower.Contains("gemini-1.5", StringComparison.Ordinal) ||
            lower.Contains("gpt-4.1", StringComparison.Ordinal))
        {
            return 1_000_000;
        }

        if (lower.Contains("glm-5", StringComparison.Ordinal))
        {
            return 200_000;
        }

        if (lower.Contains("claude", StringComparison.Ordinal) ||
            lower.Contains("o3", StringComparison.Ordinal) ||
            lower.Contains("o4", StringComparison.Ordinal))
        {
            return 200_000;
        }

        if (lower.Contains("deepseek", StringComparison.Ordinal))
        {
            return 64_000;
        }

        return 128_000;
    }

    private static bool LegacyInferSupportsVision(string lower) =>
        lower.Contains("gpt-4o", StringComparison.Ordinal) ||
        lower.Contains("gpt-4.1", StringComparison.Ordinal) ||
        lower.Contains("gpt-5", StringComparison.Ordinal) ||
        lower.Contains("o4", StringComparison.Ordinal) ||
        lower.Contains("claude-3", StringComparison.Ordinal) ||
        lower.Contains("claude-4", StringComparison.Ordinal) ||
        lower.Contains("claude-sonnet-4", StringComparison.Ordinal) ||
        lower.Contains("claude-opus-4", StringComparison.Ordinal) ||
        lower.Contains("gemini", StringComparison.Ordinal) ||
        lower.Contains("glm-4v", StringComparison.Ordinal) ||
        lower.Contains("glm-4.5v", StringComparison.Ordinal) ||
        lower.Contains("glm-5", StringComparison.Ordinal) ||
        lower.Contains("vision", StringComparison.Ordinal) ||
        lower.Contains("-vl", StringComparison.Ordinal);

    private static bool LegacyInferSupportsReasoning(string lower) =>
        lower.Contains("reasoner", StringComparison.Ordinal) ||
        lower.Contains("-r1", StringComparison.Ordinal) ||
        lower.StartsWith("o1", StringComparison.Ordinal) ||
        lower.StartsWith("o3", StringComparison.Ordinal) ||
        lower.StartsWith("o4", StringComparison.Ordinal) ||
        lower.Contains("glm-z1", StringComparison.Ordinal) ||
        lower.Contains("glm-4.5", StringComparison.Ordinal) ||
        lower.Contains("glm-5", StringComparison.Ordinal) ||
        lower.Contains("gemini-2.5", StringComparison.Ordinal) ||
        lower.Contains("claude-3-7", StringComparison.Ordinal) ||
        lower.Contains("claude-sonnet-4", StringComparison.Ordinal) ||
        lower.Contains("claude-opus-4", StringComparison.Ordinal);
}

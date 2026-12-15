using ExtensionQuickAsk.Core.Catalog;

namespace ExtensionQuickAsk.Core.Models;

public static class ProviderProtocols
{
    public const string OpenAi = "openai";
    public const string Anthropic = "anthropic";
    public const string Gemini = "gemini";

    public static string Normalize(string? protocol, string? providerId = null)
    {
        var p = protocol?.Trim().ToLowerInvariant();
        if (p is OpenAi or Anthropic or Gemini)
        {
            return p;
        }

        return providerId?.Trim().ToLowerInvariant() switch
        {
            AiProviderMetadata.AnthropicId => Anthropic,
            AiProviderMetadata.GeminiId => Gemini,
            _ => OpenAi,
        };
    }
}

public sealed record CustomProviderPreset(
    string PresetId,
    string DisplayName,
    string Subtitle,
    string Protocol,
    string BaseUrl,
    string DefaultModel,
    string Alias,
    bool RequiresApiKey,
    IReadOnlyDictionary<string, string>? DefaultHeaders = null,
    IReadOnlyList<string>? RecommendedModels = null);

public sealed class ProviderConfig
{
    public static IReadOnlyList<CustomProviderPreset> CustomPresets =>
        ModelCatalogService.Default.GetCustomPresets();

    public string ProviderId { get; set; } = AiProviderMetadata.OpenAiId;

    public string DisplayName { get; set; } = string.Empty;

    public bool Enabled { get; set; } = true;

    public string Protocol { get; set; } = ProviderProtocols.OpenAi;

    public string? Alias { get; set; }

    public Dictionary<string, string> CustomHeaders { get; set; } = [];

    public bool IsCustom { get; set; }

    public string BaseUrl { get; set; } = string.Empty;

    public string DefaultModel { get; set; } = string.Empty;

    /// <summary>
    /// Retained solely for lossless migration from older SQLite databases and downgrade compatibility.
    /// Active model management is unified under <see cref="Models"/> and <see cref="IModelCatalogService"/>.
    /// </summary>
    public List<string> PresetModels { get; set; } = [];

    public List<AiModelInfo> Models { get; set; } = [];

    public string? EncryptedApiKey { get; set; }

    public string? ApiKeyHint { get; set; }

    public long UpdatedAtUtc { get; set; }

    public bool HasApiKey => !string.IsNullOrWhiteSpace(EncryptedApiKey);

    public AiProviderType ProviderType => AiProviderMetadata.ParseProviderId(ProviderId);

    public string GetShortDisplayTag()
    {
        if (!IsCustom)
        {
            return AiProviderMetadata.GetShortTagName(ProviderId);
        }

        if (!string.IsNullOrWhiteSpace(Alias))
        {
            return Alias.Trim();
        }

        var name = DisplayName.Trim();
        return name.Length <= 10 ? name : name[..10];
    }

    public static ProviderConfig CreateFromCustomPreset(CustomProviderPreset preset, string? customSlug = null)
    {
        var slug = string.IsNullOrWhiteSpace(customSlug)
            ? preset.PresetId
            : customSlug.Trim().ToLowerInvariant();

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var models = new List<AiModelInfo>();
        if (!string.IsNullOrWhiteSpace(preset.DefaultModel) && seen.Add(preset.DefaultModel.Trim()))
        {
            models.Add(new AiModelInfo
            {
                Id = preset.DefaultModel.Trim(),
                Enabled = true,
                OverrideSchemaVersion = AiModelInfo.CurrentOverrideSchemaVersion,
            });
        }

        if (preset.RecommendedModels is { Count: > 0 })
        {
            foreach (var rec in preset.RecommendedModels)
            {
                if (!string.IsNullOrWhiteSpace(rec) && seen.Add(rec.Trim()))
                {
                    models.Add(new AiModelInfo
                    {
                        Id = rec.Trim(),
                        Enabled = true,
                        OverrideSchemaVersion = AiModelInfo.CurrentOverrideSchemaVersion,
                    });
                }
            }
        }

        return new ProviderConfig
        {
            ProviderId = $"custom.{slug}",
            DisplayName = preset.DisplayName,
            Enabled = true,
            Protocol = preset.Protocol,
            Alias = preset.Alias,
            CustomHeaders = preset.DefaultHeaders is not null
                ? new Dictionary<string, string>(preset.DefaultHeaders, StringComparer.OrdinalIgnoreCase)
                : [],
            IsCustom = true,
            BaseUrl = preset.BaseUrl,
            DefaultModel = preset.DefaultModel,
            PresetModels = [.. models.Select(m => m.Id)],
            Models = models,
            UpdatedAtUtc = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
        };
    }

    public IReadOnlyList<AiModelInfo> GetEffectiveModels()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<AiModelInfo>();

        foreach (var model in Models)
        {
            if (string.IsNullOrWhiteSpace(model.Id))
            {
                continue;
            }

            var trimmed = model.Id.Trim();
            if (seen.Add(trimmed))
            {
                model.Id = trimmed;
                list.Add(model);
            }
        }

        if (!string.IsNullOrWhiteSpace(DefaultModel) && seen.Add(DefaultModel.Trim()))
        {
            list.Insert(0, new AiModelInfo
            {
                Id = DefaultModel.Trim(),
                Enabled = true,
                OverrideSchemaVersion = AiModelInfo.CurrentOverrideSchemaVersion,
            });
        }

        foreach (var preset in PresetModels)
        {
            var trimmed = preset?.Trim();
            if (!string.IsNullOrWhiteSpace(trimmed) && seen.Add(trimmed))
            {
                list.Add(new AiModelInfo
                {
                    Id = trimmed,
                    Enabled = true,
                    OverrideSchemaVersion = AiModelInfo.CurrentOverrideSchemaVersion,
                });
            }
        }

        return list;
    }

    public IReadOnlyList<AiModelInfo> GetEnabledModels()
    {
        var enabled = GetEffectiveModels().Where(m => m.Enabled != false).ToList();
        if (enabled.Count == 0 && !string.IsNullOrWhiteSpace(DefaultModel))
        {
            enabled.Add(new AiModelInfo
            {
                Id = DefaultModel.Trim(),
                Enabled = true,
                OverrideSchemaVersion = AiModelInfo.CurrentOverrideSchemaVersion,
            });
        }

        return enabled;
    }

    public IReadOnlyList<string> GetAllSelectableModels() =>
        GetEnabledModels().Select(m => m.Id).ToList();

    public IReadOnlyList<ResolvedModelConfig> GetResolvedModels(
        IModelCatalogService? catalog = null,
        GlobalChatSettings? globalSettings = null,
        bool includeUnenabledCatalogModels = true) =>
        (catalog ?? ModelCatalogService.Default).ResolveProviderModels(this, globalSettings, includeUnenabledCatalogModels);

    public IReadOnlyList<ResolvedModelConfig> GetResolvedEnabledModels(
        IModelCatalogService? catalog = null,
        GlobalChatSettings? globalSettings = null) =>
        GetResolvedModels(catalog, globalSettings, includeUnenabledCatalogModels: false)
            .Where(m => m.IsEnabled)
            .ToList();

    public void SyncPresetsFromModels()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ids = new List<string>();
        foreach (var model in Models)
        {
            var trimmed = model.Id?.Trim();
            if (!string.IsNullOrWhiteSpace(trimmed) && seen.Add(trimmed))
            {
                ids.Add(trimmed);
            }
        }

        if (!string.IsNullOrWhiteSpace(DefaultModel) && seen.Add(DefaultModel.Trim()))
        {
            ids.Insert(0, DefaultModel.Trim());
        }

        PresetModels = ids;
    }

    /// <summary>
    /// Merges models returned from a remote provider /models endpoint into <see cref="Models"/>.
    /// User override fields and explicit Enabled states are strictly preserved; remote API data
    /// only updates the Api* metadata fields.
    /// </summary>
    public void MergeFetchedModels(IReadOnlyList<AiModelInfo> fetched)
    {
        var existingById = GetEffectiveModels()
            .ToDictionary(m => m.Id, StringComparer.OrdinalIgnoreCase);

        var merged = new List<AiModelInfo>();
        var addedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var incoming in fetched)
        {
            if (string.IsNullOrWhiteSpace(incoming.Id))
            {
                continue;
            }

            var id = incoming.Id.Trim();
            if (!addedIds.Add(id))
            {
                continue;
            }

            var incomingApiCtx = incoming.ApiContextWindowTokens ?? incoming.ContextWindowTokens;
            var incomingApiMaxOut = incoming.ApiMaxOutputTokens ?? incoming.MaxOutputTokens;
            var incomingApiVision = incoming.ApiSupportsVision ?? incoming.SupportsVision;
            var incomingApiReasoning = incoming.ApiSupportsReasoning ?? incoming.SupportsReasoning;
            var incomingApiTools = incoming.ApiSupportsToolCalling ?? incoming.SupportsToolCalling;
            var incomingApiDisplay = incoming.ApiDisplayName ?? incoming.DisplayName;

            if (existingById.TryGetValue(id, out var old))
            {
                merged.Add(new AiModelInfo
                {
                    Id = id,
                    // Preserve all user overrides verbatim
                    DisplayName = old.DisplayName,
                    ContextWindowTokens = old.ContextWindowTokens,
                    MaxOutputTokens = old.MaxOutputTokens,
                    SupportsVision = old.SupportsVision,
                    SupportsReasoning = old.SupportsReasoning,
                    SupportsToolCalling = old.SupportsToolCalling,
                    ReasoningEffort = old.ReasoningEffort,
                    Temperature = old.Temperature,
                    Enabled = old.Enabled ?? true,
                    InputPricePerMillionUsd = old.InputPricePerMillionUsd,
                    OutputPricePerMillionUsd = old.OutputPricePerMillionUsd,
                    CachedInputPricePerMillionUsd = old.CachedInputPricePerMillionUsd,
                    IsUserAdded = old.IsUserAdded,
                    IsFromRemoteApi = true,
                    // Refresh API metadata without touching user overrides
                    ApiDisplayName = incomingApiDisplay ?? old.ApiDisplayName,
                    ApiContextWindowTokens = incomingApiCtx is > 0 ? incomingApiCtx : old.ApiContextWindowTokens,
                    ApiMaxOutputTokens = incomingApiMaxOut is > 0 ? incomingApiMaxOut : old.ApiMaxOutputTokens,
                    ApiSupportsVision = incomingApiVision ?? old.ApiSupportsVision,
                    ApiSupportsReasoning = incomingApiReasoning ?? old.ApiSupportsReasoning,
                    ApiSupportsToolCalling = incomingApiTools ?? old.ApiSupportsToolCalling,
                    OverrideSchemaVersion = AiModelInfo.CurrentOverrideSchemaVersion,
                });
            }
            else
            {
                merged.Add(new AiModelInfo
                {
                    Id = id,
                    Enabled = true,
                    IsFromRemoteApi = true,
                    IsUserAdded = false,
                    ApiDisplayName = incomingApiDisplay,
                    ApiContextWindowTokens = incomingApiCtx is > 0 ? incomingApiCtx : null,
                    ApiMaxOutputTokens = incomingApiMaxOut is > 0 ? incomingApiMaxOut : null,
                    ApiSupportsVision = incomingApiVision,
                    ApiSupportsReasoning = incomingApiReasoning,
                    ApiSupportsToolCalling = incomingApiTools,
                    OverrideSchemaVersion = AiModelInfo.CurrentOverrideSchemaVersion,
                });
            }
        }

        // Preserve user's existing models that weren't in the remote list
        foreach (var old in existingById.Values)
        {
            if (addedIds.Add(old.Id))
            {
                merged.Add(old);
            }
        }

        Models = merged;
        SyncPresetsFromModels();
    }
}

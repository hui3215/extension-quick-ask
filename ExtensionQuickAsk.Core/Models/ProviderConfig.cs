namespace ExtensionQuickAsk.Core.Models;

public sealed class ProviderConfig
{
    public string ProviderId { get; set; } = AiProviderMetadata.OpenAiId;

    public string DisplayName { get; set; } = string.Empty;

    public bool Enabled { get; set; } = true;

    public string BaseUrl { get; set; } = string.Empty;

    public string DefaultModel { get; set; } = string.Empty;

    public List<string> PresetModels { get; set; } = [];

    public List<AiModelInfo> Models { get; set; } = [];

    public string? EncryptedApiKey { get; set; }

    public string? ApiKeyHint { get; set; }

    public long UpdatedAtUtc { get; set; }

    public bool HasApiKey => !string.IsNullOrWhiteSpace(EncryptedApiKey);

    public AiProviderType ProviderType => AiProviderMetadata.ParseProviderId(ProviderId);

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
            list.Insert(0, AiModelInfo.InferMetadata(DefaultModel.Trim()));
        }

        foreach (var preset in PresetModels)
        {
            var trimmed = preset?.Trim();
            if (!string.IsNullOrWhiteSpace(trimmed) && seen.Add(trimmed))
            {
                list.Add(AiModelInfo.InferMetadata(trimmed));
            }
        }

        return list;
    }

    public IReadOnlyList<AiModelInfo> GetEnabledModels()
    {
        var enabled = GetEffectiveModels().Where(m => m.Enabled).ToList();
        if (enabled.Count == 0 && !string.IsNullOrWhiteSpace(DefaultModel))
        {
            enabled.Add(AiModelInfo.InferMetadata(DefaultModel.Trim()));
        }

        return enabled;
    }

    public IReadOnlyList<string> GetAllSelectableModels() =>
        GetEnabledModels().Select(m => m.Id).ToList();

    public void SyncPresetsFromModels()
    {
        PresetModels = GetEffectiveModels().Select(m => m.Id).ToList();
    }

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

            if (existingById.TryGetValue(id, out var old))
            {
                // Keep user's enabled toggle, update context/capabilities only if incoming provided richer API data
                merged.Add(new AiModelInfo
                {
                    Id = id,
                    DisplayName = old.DisplayName ?? incoming.DisplayName,
                    ContextWindowTokens = old.ContextWindowTokens > 0 ? old.ContextWindowTokens : incoming.ContextWindowTokens,
                    SupportsVision = old.SupportsVision || incoming.SupportsVision,
                    SupportsReasoning = old.SupportsReasoning || incoming.SupportsReasoning,
                    Enabled = old.Enabled,
                });
            }
            else
            {
                incoming.Id = id;
                merged.Add(incoming);
            }
        }

        // Preserve user's custom/existing models that weren't in remote list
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

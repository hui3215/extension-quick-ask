using ExtensionQuickAsk.Core.Catalog;

namespace ExtensionQuickAsk.Core.Models;

public sealed record ApiFormatOption(
    string Value,
    string Title,
    string ShortLabel,
    string BaseUrlPlaceholder,
    string EndpointHint);

public static class ProviderProtocols
{
    public const string OpenAi = "openai";
    public const string OpenAiResponses = "openai_responses";
    public const string Anthropic = "anthropic";
    public const string Gemini = "gemini";
    public const string GeminiInteractions = "gemini_interactions";

    public static readonly IReadOnlyList<ApiFormatOption> AllFormats =
    [
        new(
            Value: OpenAi,
            Title: "OpenAI Chat Completions (/chat/completions)",
            ShortLabel: "OpenAI Chat",
            BaseUrlPlaceholder: "https://api.openai.com/v1",
            EndpointHint: "POST {BaseUrl}/chat/completions"),
        new(
            Value: OpenAiResponses,
            Title: "OpenAI Responses API (/responses)",
            ShortLabel: "OpenAI Responses",
            BaseUrlPlaceholder: "https://api.openai.com/v1",
            EndpointHint: "POST {BaseUrl}/responses"),
        new(
            Value: Anthropic,
            Title: "Anthropic Messages (/v1/messages)",
            ShortLabel: "Anthropic",
            BaseUrlPlaceholder: "https://api.anthropic.com",
            EndpointHint: "POST {BaseUrl}/v1/messages"),
        new(
            Value: Gemini,
            Title: "Gemini GenerateContent (:streamGenerateContent)",
            ShortLabel: "Gemini GenerateContent",
            BaseUrlPlaceholder: "https://generativelanguage.googleapis.com",
            EndpointHint: "POST {BaseUrl}/v1beta/models/{model}:streamGenerateContent?alt=sse"),
        new(
            Value: GeminiInteractions,
            Title: "Gemini Interactions API (/v1beta/interactions)",
            ShortLabel: "Gemini Interactions",
            BaseUrlPlaceholder: "https://generativelanguage.googleapis.com",
            EndpointHint: "POST {BaseUrl}/v1beta/interactions?alt=sse (Api-Revision: 2026-05-20)"),
    ];

    public static string Normalize(string? protocol, string? providerId = null)
    {
        var p = protocol?.Trim().ToLowerInvariant();
        switch (p)
        {
            case OpenAi:
            case "openai-chat":
            case "chat_completions":
            case "chat-completions":
                return OpenAi;
            case OpenAiResponses:
            case "openai-responses":
            case "responses":
                return OpenAiResponses;
            case Anthropic:
            case "anthropic-messages":
            case "messages":
                return Anthropic;
            case Gemini:
            case "gemini-generate-content":
            case "generate_content":
            case "generatecontent":
                return Gemini;
            case GeminiInteractions:
            case "gemini-interactions":
            case "interactions":
                return GeminiInteractions;
        }

        return providerId?.Trim().ToLowerInvariant() switch
        {
            AiProviderMetadata.AnthropicId => Anthropic,
            AiProviderMetadata.GeminiId => Gemini,
            _ => OpenAi,
        };
    }

    public static bool IsOpenAiFamily(string? protocol, string? providerId = null) =>
        Normalize(protocol, providerId) is OpenAi or OpenAiResponses;

    public static bool IsAnthropicFamily(string? protocol, string? providerId = null) =>
        Normalize(protocol, providerId) == Anthropic;

    public static bool IsGeminiFamily(string? protocol, string? providerId = null) =>
        Normalize(protocol, providerId) is Gemini or GeminiInteractions;

    public static ApiFormatOption GetFormatOption(string? protocol, string? providerId = null)
    {
        var normalized = Normalize(protocol, providerId);
        foreach (var opt in AllFormats)
        {
            if (string.Equals(opt.Value, normalized, StringComparison.Ordinal))
            {
                return opt;
            }
        }

        return AllFormats[0];
    }

    public static string GetDisplayName(string? protocol, string? providerId = null) =>
        GetFormatOption(protocol, providerId).Title;

    public static string GetShortLabel(string? protocol, string? providerId = null) =>
        GetFormatOption(protocol, providerId).ShortLabel;

    public static string GetBaseUrlPlaceholder(string? protocol, string? providerId = null) =>
        GetFormatOption(protocol, providerId).BaseUrlPlaceholder;

    public static string ResolveEffectiveProtocol(string? protocol, string? baseUrl, string? providerId = null)
    {
        var normalized = Normalize(protocol, providerId);
        if (string.IsNullOrWhiteSpace(baseUrl))
        {
            return normalized;
        }

        var trimmed = baseUrl.Trim().TrimEnd('/');
        if (normalized == OpenAi)
        {
            if (IsAnthropicLikeBaseUrl(trimmed))
            {
                return Anthropic;
            }

            if (trimmed.EndsWith("/responses", StringComparison.OrdinalIgnoreCase))
            {
                return OpenAiResponses;
            }
        }
        else if (normalized == Gemini && IsInteractionsLikeBaseUrl(trimmed))
        {
            return GeminiInteractions;
        }

        return normalized;
    }

    public static string ResolveEndpointPreview(
        string? protocol,
        string? baseUrl,
        string? model = null,
        string? providerId = null)
    {
        if (string.IsNullOrWhiteSpace(baseUrl))
        {
            return GetFormatOption(protocol, providerId).EndpointHint;
        }

        var trimmed = baseUrl.Trim().TrimEnd('/');
        var effectiveProtocol = ResolveEffectiveProtocol(protocol, trimmed, providerId);
        var effectiveModel = string.IsNullOrWhiteSpace(model) ? "{model}" : model.Trim();

        return effectiveProtocol switch
        {
            OpenAiResponses => ResolveOpenAiResponsesEndpoint(trimmed),
            Anthropic => ResolveAnthropicMessagesEndpoint(trimmed),
            GeminiInteractions => ResolveGeminiInteractionsEndpoint(trimmed),
            Gemini => ResolveGeminiGenerateContentEndpoint(trimmed, effectiveModel),
            _ => ResolveOpenAiChatEndpoint(trimmed),
        };
    }

    public static string ResolveOpenAiChatEndpoint(string baseUrl)
    {
        var trimmed = baseUrl.Trim().TrimEnd('/');
        if (trimmed.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase))
        {
            return trimmed;
        }

        return $"{trimmed}/chat/completions";
    }

    public static string ResolveOpenAiResponsesEndpoint(string baseUrl)
    {
        var trimmed = baseUrl.Trim().TrimEnd('/');
        if (trimmed.EndsWith("/responses", StringComparison.OrdinalIgnoreCase))
        {
            return trimmed;
        }

        if (trimmed.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[..^"/chat/completions".Length].TrimEnd('/');
        }

        return $"{trimmed}/responses";
    }

    public static string ResolveAnthropicMessagesEndpoint(string baseUrl)
    {
        var trimmed = baseUrl.Trim().TrimEnd('/');
        if (trimmed.EndsWith("/v1/messages", StringComparison.OrdinalIgnoreCase))
        {
            return trimmed;
        }

        if (trimmed.EndsWith("/v1", StringComparison.OrdinalIgnoreCase))
        {
            return $"{trimmed}/messages";
        }

        return $"{trimmed}/v1/messages";
    }

    public static string ResolveGeminiGenerateContentEndpoint(string baseUrl, string model)
    {
        var trimmed = baseUrl.Trim().TrimEnd('/');
        if (trimmed.Contains(":streamGenerateContent", StringComparison.OrdinalIgnoreCase))
        {
            return trimmed.Contains("alt=sse", StringComparison.OrdinalIgnoreCase)
                ? trimmed
                : $"{trimmed}{(trimmed.Contains('?') ? '&' : '?')}alt=sse";
        }

        if (trimmed.EndsWith("/interactions", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[..^"/interactions".Length].TrimEnd('/');
        }

        var normalizedModel = model.StartsWith("models/", StringComparison.OrdinalIgnoreCase)
            ? model["models/".Length..]
            : model;
        var escapedModel = string.Equals(normalizedModel, "{model}", StringComparison.Ordinal)
            ? "{model}"
            : Uri.EscapeDataString(normalizedModel);

        if (trimmed.EndsWith("/v1beta", StringComparison.OrdinalIgnoreCase) ||
            trimmed.EndsWith("/v1", StringComparison.OrdinalIgnoreCase))
        {
            return $"{trimmed}/models/{escapedModel}:streamGenerateContent?alt=sse";
        }

        return $"{trimmed}/v1beta/models/{escapedModel}:streamGenerateContent?alt=sse";
    }

    public static string ResolveGeminiInteractionsEndpoint(string baseUrl, bool forStreaming = true)
    {
        var trimmed = baseUrl.Trim().TrimEnd('/');
        var query = string.Empty;
        var queryIdx = trimmed.IndexOf('?');
        if (queryIdx >= 0)
        {
            query = trimmed[queryIdx..];
            trimmed = trimmed[..queryIdx].TrimEnd('/');
        }

        string resolvedPath;
        if (trimmed.EndsWith("/interactions", StringComparison.OrdinalIgnoreCase))
        {
            resolvedPath = trimmed;
        }
        else
        {
            var modelsIdx = trimmed.IndexOf("/models/", StringComparison.OrdinalIgnoreCase);
            if (modelsIdx > 0)
            {
                trimmed = trimmed[..modelsIdx].TrimEnd('/');
            }

            if (trimmed.EndsWith("/v1beta", StringComparison.OrdinalIgnoreCase) ||
                trimmed.EndsWith("/v1", StringComparison.OrdinalIgnoreCase))
            {
                resolvedPath = $"{trimmed}/interactions";
            }
            else
            {
                resolvedPath = $"{trimmed}/v1beta/interactions";
            }
        }

        var full = $"{resolvedPath}{query}";
        if (!forStreaming || full.Contains("alt=sse", StringComparison.OrdinalIgnoreCase))
        {
            return full;
        }

        return $"{full}{(full.Contains('?') ? '&' : '?')}alt=sse";
    }

    private static bool IsInteractionsLikeBaseUrl(string trimmedBaseUrl)
    {
        var pathOnly = trimmedBaseUrl;
        var queryIdx = pathOnly.IndexOf('?');
        if (queryIdx >= 0)
        {
            pathOnly = pathOnly[..queryIdx].TrimEnd('/');
        }

        return pathOnly.EndsWith("/interactions", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsAnthropicLikeBaseUrl(string trimmedBaseUrl)
    {
        if (!Uri.TryCreate(trimmedBaseUrl, UriKind.Absolute, out var uri))
        {
            return false;
        }

        var path = uri.AbsolutePath.TrimEnd('/');
        return path.Contains("/anthropic", StringComparison.OrdinalIgnoreCase) ||
               path.EndsWith("/v1/messages", StringComparison.OrdinalIgnoreCase) ||
               path.EndsWith("/messages", StringComparison.OrdinalIgnoreCase);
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

    public string? ProxyUrl { get; set; }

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

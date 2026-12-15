using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Services;

namespace ExtensionQuickAsk.Core.Catalog;

public enum ReasoningMappingStrategy
{
    None = 0,
    AlwaysOn = 1,
    OpenAiEffort = 2,
    AnthropicAdaptive = 3,
    AnthropicBudget = 4,
    GeminiThinkingLevel = 5,
    GeminiThinkingBudget = 6,
    DeepSeekThinking = 7,
    ZhipuThinking = 8,
}

public enum ModelValueSource
{
    UserOverride = 0,
    RemoteApi = 1,
    Catalog = 2,
    InferenceRule = 3,
    GlobalFallback = 4,
}

public enum CatalogLoadSource
{
    EmbeddedSnapshot = 0,
    LocalCache = 1,
    RemotePrimary = 2,
    RemoteMirror = 3,
}

public enum InferenceMatchType
{
    Prefix = 0,
    Contains = 1,
    Regex = 2,
}

public readonly record struct ResolvedValue<T>(T Value, ModelValueSource Source);

public sealed record CatalogCapabilities(
    bool? Vision = null,
    bool? Reasoning = null,
    bool? ToolCalling = null);

public sealed record CatalogReasoningConfig(
    IReadOnlyList<string> Levels,
    string DefaultLevel,
    ReasoningMappingStrategy Strategy,
    IReadOnlyDictionary<string, int>? BudgetTokens = null);

public sealed record CatalogPricing(
    double? Input,
    double? Output,
    double? CachedInput);

public sealed record CatalogModelEntry(
    string Id,
    string? DisplayName,
    int ContextWindow,
    int? MaxOutputTokens,
    bool? SupportsTemperature,
    CatalogCapabilities Capabilities,
    CatalogReasoningConfig? Reasoning,
    CatalogPricing? Pricing,
    bool Deprecated,
    string? DeprecatedNote,
    string? ReleasedAt);

public sealed record CatalogProviderEntry(
    string Id,
    string DisplayName,
    string ShortName,
    string Protocol,
    string DefaultBaseUrl,
    string DefaultModel,
    int DefaultMaxOutputTokensCap,
    IReadOnlyList<string> RecommendedModels,
    IReadOnlyList<CatalogModelEntry> Models);

public sealed record CatalogCustomPresetEntry(
    string PresetId,
    string DisplayName,
    string Subtitle,
    string Protocol,
    string DefaultBaseUrl,
    string DefaultModel,
    IReadOnlyList<string> RecommendedModels,
    string Alias,
    bool RequiresApiKey,
    IReadOnlyDictionary<string, string>? DefaultHeaders);

public sealed class CatalogInferenceRule
{
    private readonly Regex? _compiledRegex;

    public CatalogInferenceRule(
        string name,
        InferenceMatchType matchType,
        string pattern,
        string? providerId,
        int? contextWindow,
        int? maxOutputTokens,
        bool? supportsTemperature,
        CatalogCapabilities? capabilities,
        CatalogReasoningConfig? reasoning)
    {
        Name = name;
        MatchType = matchType;
        Pattern = pattern;
        ProviderId = string.IsNullOrWhiteSpace(providerId) ? null : providerId.Trim().ToLowerInvariant();
        ContextWindow = contextWindow;
        MaxOutputTokens = maxOutputTokens;
        SupportsTemperature = supportsTemperature;
        Capabilities = capabilities;
        Reasoning = reasoning;

        if (matchType == InferenceMatchType.Regex)
        {
            _compiledRegex = new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(200));
        }
    }

    public string Name { get; }

    public InferenceMatchType MatchType { get; }

    public string Pattern { get; }

    public string? ProviderId { get; }

    public int? ContextWindow { get; }

    public int? MaxOutputTokens { get; }

    public bool? SupportsTemperature { get; }

    public CatalogCapabilities? Capabilities { get; }

    public CatalogReasoningConfig? Reasoning { get; }

    public bool Matches(string normalizedModelId, string? normalizedProviderId)
    {
        if (!string.IsNullOrEmpty(ProviderId) &&
            !string.Equals(ProviderId, normalizedProviderId, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return MatchType switch
        {
            InferenceMatchType.Prefix => normalizedModelId.StartsWith(Pattern, StringComparison.OrdinalIgnoreCase),
            InferenceMatchType.Contains => normalizedModelId.Contains(Pattern, StringComparison.OrdinalIgnoreCase),
            InferenceMatchType.Regex => _compiledRegex is not null && SafeRegexIsMatch(_compiledRegex, normalizedModelId),
            _ => false,
        };
    }

    private static bool SafeRegexIsMatch(Regex regex, string input)
    {
        try
        {
            return regex.IsMatch(input);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }
}

public sealed class ModelCatalogDocument
{
    public const int SupportedSchemaVersion = 1;

    private readonly Dictionary<string, CatalogProviderEntry> _providersById;
    private readonly Dictionary<string, Dictionary<string, CatalogModelEntry>> _modelsByProviderAndId;
    private readonly Dictionary<string, CatalogModelEntry> _globalModelsById;

    public ModelCatalogDocument(
        int schemaVersion,
        string catalogVersion,
        string minAppVersion,
        IReadOnlyList<CatalogProviderEntry> providers,
        IReadOnlyList<CatalogCustomPresetEntry> customPresets,
        IReadOnlyList<CatalogInferenceRule> inferenceRules)
    {
        SchemaVersion = schemaVersion;
        CatalogVersion = catalogVersion;
        MinAppVersion = minAppVersion;
        Providers = providers;
        CustomPresets = customPresets;
        InferenceRules = inferenceRules;

        _providersById = new Dictionary<string, CatalogProviderEntry>(StringComparer.OrdinalIgnoreCase);
        _modelsByProviderAndId = new Dictionary<string, Dictionary<string, CatalogModelEntry>>(StringComparer.OrdinalIgnoreCase);
        _globalModelsById = new Dictionary<string, CatalogModelEntry>(StringComparer.OrdinalIgnoreCase);

        foreach (var provider in providers)
        {
            _providersById[provider.Id] = provider;
            var modelMap = new Dictionary<string, CatalogModelEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (var model in provider.Models)
            {
                modelMap[model.Id] = model;
                _globalModelsById.TryAdd(model.Id, model);
            }

            _modelsByProviderAndId[provider.Id] = modelMap;
        }
    }

    public int SchemaVersion { get; }

    public string CatalogVersion { get; }

    public string MinAppVersion { get; }

    public IReadOnlyList<CatalogProviderEntry> Providers { get; }

    public IReadOnlyList<CatalogCustomPresetEntry> CustomPresets { get; }

    public IReadOnlyList<CatalogInferenceRule> InferenceRules { get; }

    public CatalogProviderEntry? FindProvider(string? providerId) =>
        !string.IsNullOrWhiteSpace(providerId) && _providersById.TryGetValue(providerId.Trim(), out var entry)
            ? entry
            : null;

    public CatalogModelEntry? FindModel(string? providerId, string? modelId)
    {
        if (string.IsNullOrWhiteSpace(modelId))
        {
            return null;
        }

        var trimmed = modelId.Trim();
        var pid = providerId?.Trim();

        if (!string.IsNullOrEmpty(pid) &&
            _modelsByProviderAndId.TryGetValue(pid, out var providerModels) &&
            providerModels.TryGetValue(trimmed, out var exactProviderMatch))
        {
            return exactProviderMatch;
        }

        if (_globalModelsById.TryGetValue(trimmed, out var globalMatch))
        {
            return globalMatch;
        }

        // Strip vendor namespace prefix (e.g., "anthropic/claude-sonnet-5-5" -> "claude-sonnet-5-5")
        var slashIdx = trimmed.LastIndexOf('/');
        if (slashIdx >= 0 && slashIdx + 1 < trimmed.Length)
        {
            var stripped = trimmed[(slashIdx + 1)..];
            if (_globalModelsById.TryGetValue(stripped, out var strippedMatch))
            {
                return strippedMatch;
            }
        }

        return null;
    }

    public bool IsCatalogModelForProvider(string? providerId, string? modelId)
    {
        if (string.IsNullOrWhiteSpace(providerId) || string.IsNullOrWhiteSpace(modelId))
        {
            return false;
        }

        return _modelsByProviderAndId.TryGetValue(providerId.Trim(), out var map) &&
               map.ContainsKey(modelId.Trim());
    }
}

public sealed class ModelCatalogCacheMeta
{
    [JsonPropertyName("etag")]
    public string? ETag { get; set; }

    [JsonPropertyName("lastModified")]
    public string? LastModified { get; set; }

    [JsonPropertyName("fetchedAtUtc")]
    public DateTimeOffset FetchedAtUtc { get; set; }

    [JsonPropertyName("catalogVersion")]
    public string CatalogVersion { get; set; } = string.Empty;

    [JsonPropertyName("sourceUrl")]
    public string? SourceUrl { get; set; }
}

public sealed record CatalogRefreshResult(
    bool Success,
    bool Updated,
    bool NotModified,
    string CatalogVersion,
    CatalogLoadSource Source,
    string Message);

public sealed record ResolvedModelConfig(
    string Id,
    string ProviderId,
    ResolvedValue<string> DisplayName,
    ResolvedValue<string> SmartDefaultDisplayName,
    ResolvedValue<int> ContextWindowTokens,
    ResolvedValue<int> SmartDefaultContextWindowTokens,
    ResolvedValue<int> MaxOutputTokens,
    ResolvedValue<int> SmartDefaultMaxOutputTokens,
    ResolvedValue<bool> SupportsVision,
    ResolvedValue<bool> SmartDefaultSupportsVision,
    ResolvedValue<bool> SupportsReasoning,
    ResolvedValue<bool> SmartDefaultSupportsReasoning,
    ResolvedValue<bool> SupportsToolCalling,
    ResolvedValue<bool> SmartDefaultSupportsToolCalling,
    ResolvedValue<bool> SupportsTemperature,
    ResolvedValue<string?> ReasoningEffort,
    ResolvedValue<string?> SmartDefaultReasoningEffort,
    IReadOnlyList<string> SupportedReasoningLevels,
    ReasoningMappingStrategy ReasoningStrategy,
    IReadOnlyDictionary<string, int>? ReasoningBudgetTokens,
    ResolvedValue<double?> Temperature,
    ResolvedValue<double?> SmartDefaultTemperature,
    ResolvedValue<ModelPricing?> Pricing,
    ResolvedValue<ModelPricing?> SmartDefaultPricing,
    bool IsEnabled,
    bool IsDefault,
    bool IsBuiltInCatalogModel,
    bool IsUserAdded,
    bool IsFromRemoteApi,
    bool IsRecommended,
    bool IsDeprecated,
    string? DeprecatedNote,
    string? ReleasedAt,
    bool HasAnyUserOverride,
    string CatalogVersion,
    CatalogLoadSource CatalogSource,
    AiModelInfo? UserOverride)
{
    public string ContextBadge => AiModelInfo.FormatTokensBadge(ContextWindowTokens.Value);

    public string MaxOutputBadge => AiModelInfo.FormatTokensBadge(MaxOutputTokens.Value);
}

public static class ModelCatalogDisplayHelpers
{
    public static string GetSourceLabel(ModelValueSource source) => source switch
    {
        ModelValueSource.UserOverride => "用户自定义",
        ModelValueSource.RemoteApi => "远程接口",
        ModelValueSource.Catalog => "目录默认",
        ModelValueSource.InferenceRule => "推断",
        ModelValueSource.GlobalFallback => "全局兜底",
        _ => "默认",
    };

    public static string GetLoadSourceLabel(CatalogLoadSource source) => source switch
    {
        CatalogLoadSource.LocalCache => "本地缓存",
        CatalogLoadSource.RemotePrimary => "GitHub 远程目录",
        CatalogLoadSource.RemoteMirror => "jsDelivr 镜像目录",
        CatalogLoadSource.EmbeddedSnapshot => "内嵌快照",
        _ => "内嵌快照",
    };

    public static string GetReasoningLevelLabel(string? level) => level?.Trim().ToLowerInvariant() switch
    {
        null or "" or "auto" => "自动",
        "off" or "none" => "关闭",
        "minimal" => "极低",
        "low" => "低",
        "medium" => "中",
        "high" => "高",
        "xhigh" => "极高",
        "max" => "最大",
        _ => level!,
    };

    public static string GetStrategyLabel(ReasoningMappingStrategy strategy) => strategy switch
    {
        ReasoningMappingStrategy.OpenAiEffort => "OpenAI Effort",
        ReasoningMappingStrategy.AnthropicAdaptive => "Anthropic Adaptive Effort",
        ReasoningMappingStrategy.AnthropicBudget => "Anthropic Thinking Budget",
        ReasoningMappingStrategy.GeminiThinkingLevel => "Gemini Thinking Level",
        ReasoningMappingStrategy.GeminiThinkingBudget => "Gemini Thinking Budget",
        ReasoningMappingStrategy.DeepSeekThinking => "DeepSeek Thinking",
        ReasoningMappingStrategy.ZhipuThinking => "GLM Thinking",
        ReasoningMappingStrategy.AlwaysOn => "模型原生推理",
        _ => "无",
    };

    public static string? NormalizeReasoningLevel(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        return raw.Trim().ToLowerInvariant() switch
        {
            "auto" => null,
            "none" or "off" => "off",
            "minimal" => "minimal",
            "low" => "low",
            "medium" => "medium",
            "high" => "high",
            "xhigh" => "xhigh",
            "max" => "max",
            _ => null,
        };
    }

    public static ReasoningMappingStrategy ParseStrategy(string? raw) => raw?.Trim().ToLowerInvariant() switch
    {
        "always_on" => ReasoningMappingStrategy.AlwaysOn,
        "openai_effort" => ReasoningMappingStrategy.OpenAiEffort,
        "anthropic_adaptive" => ReasoningMappingStrategy.AnthropicAdaptive,
        "anthropic_budget" => ReasoningMappingStrategy.AnthropicBudget,
        "gemini_thinking_level" => ReasoningMappingStrategy.GeminiThinkingLevel,
        "gemini_thinking_budget" => ReasoningMappingStrategy.GeminiThinkingBudget,
        "deepseek_thinking" => ReasoningMappingStrategy.DeepSeekThinking,
        "zhipu_thinking" => ReasoningMappingStrategy.ZhipuThinking,
        _ => ReasoningMappingStrategy.None,
    };
}

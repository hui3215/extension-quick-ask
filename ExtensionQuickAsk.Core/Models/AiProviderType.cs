using ExtensionQuickAsk.Core.Catalog;

namespace ExtensionQuickAsk.Core.Models;

public enum AiProviderType
{
    OpenAI = 0,
    Anthropic = 1,
    DeepSeek = 2,
    Gemini = 3,
    Zhipu = 4,
}

public static class AiProviderMetadata
{
    public const string OpenAiId = "openai";
    public const string AnthropicId = "anthropic";
    public const string DeepSeekId = "deepseek";
    public const string GeminiId = "gemini";
    public const string ZhipuId = "zhipu";

    public static readonly IReadOnlyList<AiProviderType> AllProviders =
    [
        AiProviderType.OpenAI,
        AiProviderType.Anthropic,
        AiProviderType.DeepSeek,
        AiProviderType.Gemini,
        AiProviderType.Zhipu,
    ];

    public static string ToProviderId(this AiProviderType provider) => provider switch
    {
        AiProviderType.OpenAI => OpenAiId,
        AiProviderType.Anthropic => AnthropicId,
        AiProviderType.DeepSeek => DeepSeekId,
        AiProviderType.Gemini => GeminiId,
        AiProviderType.Zhipu => ZhipuId,
        _ => OpenAiId,
    };

    public static AiProviderType ParseProviderId(string? providerId) => providerId?.Trim().ToLowerInvariant() switch
    {
        OpenAiId => AiProviderType.OpenAI,
        AnthropicId => AiProviderType.Anthropic,
        DeepSeekId => AiProviderType.DeepSeek,
        GeminiId => AiProviderType.Gemini,
        ZhipuId => AiProviderType.Zhipu,
        _ => AiProviderType.OpenAI,
    };

    public static string GetDefaultDisplayName(AiProviderType provider) =>
        ModelCatalogService.Default.GetBuiltInProvider(provider.ToProviderId())?.DisplayName
        ?? provider switch
        {
            AiProviderType.OpenAI => "OpenAI / 兼容接口",
            AiProviderType.Anthropic => "Anthropic (Claude)",
            AiProviderType.DeepSeek => "DeepSeek",
            AiProviderType.Gemini => "Google Gemini",
            AiProviderType.Zhipu => "智谱 GLM (ZhipuAI)",
            _ => "OpenAI / 兼容接口",
        };

    public static string GetShortTagName(string? providerId)
    {
        var fromCatalog = ModelCatalogService.Default.GetBuiltInProvider(providerId)?.ShortName;
        if (!string.IsNullOrWhiteSpace(fromCatalog))
        {
            return fromCatalog;
        }

        return ParseProviderId(providerId) switch
        {
            AiProviderType.OpenAI => "OpenAI",
            AiProviderType.Anthropic => "Claude",
            AiProviderType.DeepSeek => "DeepSeek",
            AiProviderType.Gemini => "Gemini",
            AiProviderType.Zhipu => "GLM",
            _ => "AI",
        };
    }

    public static string GetDefaultBaseUrl(AiProviderType provider) =>
        ModelCatalogService.Default.GetBuiltInProvider(provider.ToProviderId())?.DefaultBaseUrl
        ?? provider switch
        {
            AiProviderType.OpenAI => "https://api.openai.com/v1",
            AiProviderType.Anthropic => "https://api.anthropic.com",
            AiProviderType.DeepSeek => "https://api.deepseek.com",
            AiProviderType.Gemini => "https://generativelanguage.googleapis.com",
            AiProviderType.Zhipu => "https://open.bigmodel.cn/api/paas/v4",
            _ => "https://api.openai.com/v1",
        };

    public static string GetDefaultModel(AiProviderType provider) =>
        ModelCatalogService.Default.GetBuiltInProvider(provider.ToProviderId())?.DefaultModel
        ?? "gpt-6.2-sol";

    public static IReadOnlyList<string> GetDefaultPresetModels(AiProviderType provider)
    {
        var entry = ModelCatalogService.Default.GetBuiltInProvider(provider.ToProviderId());
        if (entry is not null && entry.RecommendedModels.Count > 0)
        {
            return entry.RecommendedModels;
        }

        return [GetDefaultModel(provider)];
    }

    public static bool IsBuiltInProviderId(string? providerId) => providerId?.Trim().ToLowerInvariant() switch
    {
        OpenAiId or AnthropicId or DeepSeekId or GeminiId or ZhipuId => true,
        _ => false,
    };

    public static ProviderConfig CreateDefaultConfig(AiProviderType provider, IModelCatalogService? catalog = null)
    {
        var svc = catalog ?? ModelCatalogService.Default;
        var providerId = provider.ToProviderId();
        var entry = svc.GetBuiltInProvider(providerId);

        var defaultModel = entry?.DefaultModel ?? GetDefaultModel(provider);
        var recommended = entry?.RecommendedModels is { Count: > 0 }
            ? entry.RecommendedModels
            : [defaultModel];

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var models = new List<AiModelInfo>();
        if (seen.Add(defaultModel))
        {
            models.Add(new AiModelInfo
            {
                Id = defaultModel,
                Enabled = true,
                OverrideSchemaVersion = AiModelInfo.CurrentOverrideSchemaVersion,
            });
        }

        foreach (var rec in recommended)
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

        return new ProviderConfig
        {
            ProviderId = providerId,
            DisplayName = entry?.DisplayName ?? GetDefaultDisplayName(provider),
            Enabled = true,
            Protocol = entry?.Protocol ?? provider switch
            {
                AiProviderType.Anthropic => ProviderProtocols.Anthropic,
                AiProviderType.Gemini => ProviderProtocols.Gemini,
                _ => ProviderProtocols.OpenAi,
            },
            IsCustom = false,
            BaseUrl = entry?.DefaultBaseUrl ?? GetDefaultBaseUrl(provider),
            DefaultModel = defaultModel,
            PresetModels = [.. models.Select(m => m.Id)],
            Models = models,
            UpdatedAtUtc = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
        };
    }
}

using ExtensionQuickAsk.Core.Models;

namespace ExtensionQuickAsk.Core.Providers;

public sealed class AiProviderFactory
{
    private readonly Dictionary<AiProviderType, IAiChatProvider> _providers;

    public AiProviderFactory(Func<GlobalChatSettings, HttpClient>? httpClientFactory = null)
    {
        _providers = new Dictionary<AiProviderType, IAiChatProvider>
        {
            [AiProviderType.OpenAI] = new OpenAiCompatibleProvider(httpClientFactory),
            [AiProviderType.Anthropic] = new AnthropicProvider(httpClientFactory),
            [AiProviderType.DeepSeek] = new DeepSeekProvider(httpClientFactory),
            [AiProviderType.Gemini] = new GeminiProvider(httpClientFactory),
            [AiProviderType.Zhipu] = new ZhipuGlmProvider(httpClientFactory),
        };
    }

    public AiProviderFactory(IEnumerable<IAiChatProvider> providers)
    {
        _providers = providers.ToDictionary(p => p.ProviderType);
    }

    public IAiChatProvider GetProvider(AiProviderType providerType)
    {
        if (_providers.TryGetValue(providerType, out var provider))
        {
            return provider;
        }

        return _providers[AiProviderType.OpenAI];
    }

    public IAiChatProvider GetProvider(string providerId) =>
        GetProvider(AiProviderMetadata.ParseProviderId(providerId));

    public IAiChatProvider GetProvider(ProviderConfig config)
    {
        if (config is null)
        {
            return _providers[AiProviderType.OpenAI];
        }

        if (!config.IsCustom && AiProviderMetadata.IsBuiltInProviderId(config.ProviderId))
        {
            return GetProvider(AiProviderMetadata.ParseProviderId(config.ProviderId));
        }

        return ProviderProtocols.Normalize(config.Protocol, config.ProviderId) switch
        {
            ProviderProtocols.Anthropic => GetProvider(AiProviderType.Anthropic),
            ProviderProtocols.Gemini => GetProvider(AiProviderType.Gemini),
            _ => GetProvider(AiProviderType.OpenAI),
        };
    }
}

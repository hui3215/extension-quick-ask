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
}

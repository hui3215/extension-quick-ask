using ExtensionQuickAsk.Core.Models;

namespace ExtensionQuickAsk.Core.Providers;

public sealed class ZhipuGlmProvider : OpenAiCompatibleProvider
{
    public ZhipuGlmProvider(Func<GlobalChatSettings, HttpClient>? httpClientFactory = null)
        : base(httpClientFactory)
    {
    }

    public override AiProviderType ProviderType => AiProviderType.Zhipu;

    protected override bool SupportsTemperature(string model) => true;
}

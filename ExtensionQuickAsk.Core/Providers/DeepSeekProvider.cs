using ExtensionQuickAsk.Core.Models;

namespace ExtensionQuickAsk.Core.Providers;

public sealed class DeepSeekProvider : OpenAiCompatibleProvider
{
    public DeepSeekProvider(Func<GlobalChatSettings, HttpClient>? httpClientFactory = null)
        : base(httpClientFactory)
    {
    }

    public override AiProviderType ProviderType => AiProviderType.DeepSeek;

    protected override bool SupportsTemperature(string model) =>
        !model.Contains("reasoner", StringComparison.OrdinalIgnoreCase);
}

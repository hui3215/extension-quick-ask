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

    public static string GetDefaultDisplayName(AiProviderType provider) => provider switch
    {
        AiProviderType.OpenAI => "OpenAI / 兼容接口",
        AiProviderType.Anthropic => "Anthropic (Claude)",
        AiProviderType.DeepSeek => "DeepSeek",
        AiProviderType.Gemini => "Google Gemini",
        AiProviderType.Zhipu => "智谱 GLM (ZhipuAI)",
        _ => "OpenAI / 兼容接口",
    };

    public static string GetShortTagName(string? providerId) => ParseProviderId(providerId) switch
    {
        AiProviderType.OpenAI => "OpenAI",
        AiProviderType.Anthropic => "Claude",
        AiProviderType.DeepSeek => "DeepSeek",
        AiProviderType.Gemini => "Gemini",
        AiProviderType.Zhipu => "GLM",
        _ => "AI",
    };

    public static string GetDefaultBaseUrl(AiProviderType provider) => provider switch
    {
        AiProviderType.OpenAI => "https://api.openai.com/v1",
        AiProviderType.Anthropic => "https://api.anthropic.com",
        AiProviderType.DeepSeek => "https://api.deepseek.com",
        AiProviderType.Gemini => "https://generativelanguage.googleapis.com",
        AiProviderType.Zhipu => "https://open.bigmodel.cn/api/paas/v4",
        _ => "https://api.openai.com/v1",
    };

    public static string GetDefaultModel(AiProviderType provider) => provider switch
    {
        AiProviderType.OpenAI => "gpt-4.1-mini",
        AiProviderType.Anthropic => "claude-sonnet-4-6",
        AiProviderType.DeepSeek => "deepseek-chat",
        AiProviderType.Gemini => "gemini-2.5-flash",
        AiProviderType.Zhipu => "glm-4.5-flash",
        _ => "gpt-4.1-mini",
    };

    public static IReadOnlyList<string> GetDefaultPresetModels(AiProviderType provider) => provider switch
    {
        AiProviderType.OpenAI => ["gpt-4.1", "gpt-4.1-mini", "gpt-4o", "gpt-4o-mini", "o4-mini"],
        AiProviderType.Anthropic => ["claude-sonnet-4-6", "claude-opus-4-6", "claude-3-7-sonnet-latest", "claude-3-5-haiku-latest"],
        AiProviderType.DeepSeek => ["deepseek-chat", "deepseek-reasoner"],
        AiProviderType.Gemini => ["gemini-2.5-flash", "gemini-2.5-pro", "gemini-2.0-flash"],
        AiProviderType.Zhipu => ["glm-4.5", "glm-4.5-flash", "glm-4-plus", "glm-4-flash", "glm-z1-flash"],
        _ => ["gpt-4.1-mini"],
    };

    public static bool IsBuiltInProviderId(string? providerId) => providerId?.Trim().ToLowerInvariant() switch
    {
        OpenAiId or AnthropicId or DeepSeekId or GeminiId or ZhipuId => true,
        _ => false,
    };

    public static ProviderConfig CreateDefaultConfig(AiProviderType provider) => new()
    {
        ProviderId = provider.ToProviderId(),
        DisplayName = GetDefaultDisplayName(provider),
        Enabled = true,
        Protocol = provider switch
        {
            AiProviderType.Anthropic => ProviderProtocols.Anthropic,
            AiProviderType.Gemini => ProviderProtocols.Gemini,
            _ => ProviderProtocols.OpenAi,
        },
        IsCustom = false,
        BaseUrl = GetDefaultBaseUrl(provider),
        DefaultModel = GetDefaultModel(provider),
        PresetModels = [.. GetDefaultPresetModels(provider)],
        UpdatedAtUtc = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
    };
}

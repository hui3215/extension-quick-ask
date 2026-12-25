namespace ExtensionQuickAsk.Core.Services;

/// <summary>
/// Authoritative relative SVG asset path mapping for every <see cref="BrandIconKey"/> across
/// Light and Dark themes, aligned 1:1 with <c>IconCatalog</c> in the UI project.
/// </summary>
public static class BrandIconAssetPaths
{
    public static string GetRelativeSvgPath(BrandIconKey key, bool isDark) => key switch
    {
        BrandIconKey.OpenAI => isDark ? @"Assets\Icons\Brands\openai-dark.svg" : @"Assets\Icons\Brands\openai-light.svg",
        BrandIconKey.Anthropic => isDark ? @"Assets\Icons\Brands\anthropic-dark.svg" : @"Assets\Icons\Brands\anthropic-light.svg",
        BrandIconKey.Claude => @"Assets\Icons\Brands\claude.svg",
        BrandIconKey.DeepSeek => @"Assets\Icons\Brands\deepseek.svg",
        BrandIconKey.Gemini => @"Assets\Icons\Brands\gemini.svg",
        BrandIconKey.Gemma => @"Assets\Icons\Brands\gemma.svg",
        BrandIconKey.Google => @"Assets\Icons\Brands\google.svg",
        BrandIconKey.Zhipu => @"Assets\Icons\Brands\zhipu.svg",
        BrandIconKey.ChatGlm => @"Assets\Icons\Brands\chatglm.svg",
        BrandIconKey.Ollama => isDark ? @"Assets\Icons\Brands\ollama-dark.svg" : @"Assets\Icons\Brands\ollama-light.svg",
        BrandIconKey.OpenRouter => isDark ? @"Assets\Icons\Brands\openrouter-dark.svg" : @"Assets\Icons\Brands\openrouter-light.svg",
        BrandIconKey.SiliconFlow => @"Assets\Icons\Brands\siliconflow.svg",
        BrandIconKey.Volcengine => @"Assets\Icons\Brands\volcengine.svg",
        BrandIconKey.Doubao => @"Assets\Icons\Brands\doubao.svg",
        BrandIconKey.Qwen => isDark ? @"Assets\Icons\Brands\qwen-dark.svg" : @"Assets\Icons\Brands\qwen-light.svg",
        BrandIconKey.Meta => @"Assets\Icons\Brands\meta.svg",
        BrandIconKey.Mistral => @"Assets\Icons\Brands\mistral.svg",
        BrandIconKey.Grok => isDark ? @"Assets\Icons\Brands\grok-dark.svg" : @"Assets\Icons\Brands\grok-light.svg",
        BrandIconKey.Xai => isDark ? @"Assets\Icons\Brands\xai-dark.svg" : @"Assets\Icons\Brands\xai-light.svg",
        BrandIconKey.Kimi => isDark ? @"Assets\Icons\Brands\kimi-dark.svg" : @"Assets\Icons\Brands\kimi-light.svg",
        BrandIconKey.MiniMax => @"Assets\Icons\Brands\minimax.svg",
        BrandIconKey.Hunyuan => @"Assets\Icons\Brands\hunyuan.svg",
        BrandIconKey.Cohere => @"Assets\Icons\Brands\cohere.svg",
        BrandIconKey.Perplexity => @"Assets\Icons\Brands\perplexity.svg",
        BrandIconKey.Yi => isDark ? @"Assets\Icons\Brands\yi-dark.svg" : @"Assets\Icons\Brands\yi-light.svg",
        BrandIconKey.StepFun => @"Assets\Icons\Brands\stepfun.svg",
        BrandIconKey.Baichuan => @"Assets\Icons\Brands\baichuan.svg",
        BrandIconKey.Wenxin => @"Assets\Icons\Brands\wenxin.svg",
        BrandIconKey.Spark => @"Assets\Icons\Brands\spark.svg",
        BrandIconKey.Microsoft => @"Assets\Icons\Brands\microsoft.svg",
        BrandIconKey.Nvidia => @"Assets\Icons\Brands\nvidia.svg",
        BrandIconKey.Groq => isDark ? @"Assets\Icons\Brands\groq-dark.svg" : @"Assets\Icons\Brands\groq-light.svg",
        BrandIconKey.Together => @"Assets\Icons\Brands\together.svg",
        BrandIconKey.Fireworks => isDark ? @"Assets\Icons\Brands\fireworks-dark.svg" : @"Assets\Icons\Brands\fireworks-light.svg",
        BrandIconKey.AzureAi => @"Assets\Icons\Brands\azureai.svg",
        BrandIconKey.Bedrock => @"Assets\Icons\Brands\bedrock.svg",
        BrandIconKey.VertexAi => @"Assets\Icons\Brands\vertexai.svg",
        BrandIconKey.HuggingFace => @"Assets\Icons\Brands\huggingface.svg",
        BrandIconKey.GitHub => isDark ? @"Assets\Icons\Brands\github-dark.svg" : @"Assets\Icons\Brands\github-light.svg",
        BrandIconKey.GenericGateway => @"Assets\Icons\Commands\provider-config.svg",
        _ => isDark ? @"Assets\Icons\ai-chat-dark.svg" : @"Assets\Icons\ai-chat-light.svg",
    };
}

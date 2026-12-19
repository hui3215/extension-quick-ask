using System;
using System.Text.RegularExpressions;
using ExtensionQuickAsk.Core.Models;

namespace ExtensionQuickAsk.Core.Services;

public enum BrandIconKey
{
    AppBrand = 0,
    OpenAI,
    Anthropic,
    Claude,
    DeepSeek,
    Gemini,
    Gemma,
    Google,
    Zhipu,
    ChatGlm,
    Ollama,
    OpenRouter,
    SiliconFlow,
    Volcengine,
    Doubao,
    Qwen,
    Meta,
    Mistral,
    Grok,
    Xai,
    Kimi,
    MiniMax,
    Hunyuan,
    Cohere,
    Perplexity,
    Yi,
    StepFun,
    Baichuan,
    Wenxin,
    Spark,
    Microsoft,
    Nvidia,
    Groq,
    Together,
    Fireworks,
    AzureAi,
    Bedrock,
    VertexAi,
    HuggingFace,
    GitHub,
    GenericGateway,
}

public enum SearchEngineIconKey
{
    Auto = 0,
    Bing,
    DuckDuckGo,
    Tavily,
    Brave,
    Google,
    Bocha,
    SearXng,
}

/// <summary>
/// Deterministic resolver mapping AI providers, custom presets, model IDs (including aggregated
/// org/model slugs on OpenRouter, SiliconFlow, Ollama, etc.), and web search engines to their
/// official brand icon keys.
/// </summary>
public static partial class ModelBrandResolver
{
    [GeneratedRegex(@"(^|[^a-z0-9])o[134]($|[-_:.])", RegexOptions.CultureInvariant)]
    private static partial Regex OpenAiOSeriesRegex();

    [GeneratedRegex(@"(^|[^a-z0-9])(gpt|chatgpt|codex|dall-e|whisper)($|[-_.:0-9])", RegexOptions.CultureInvariant)]
    private static partial Regex OpenAiModelRegex();

    [GeneratedRegex(@"(^|[^a-z0-9])(glm|chatglm|codegeex)($|[-_.:0-9])", RegexOptions.CultureInvariant)]
    private static partial Regex GlmModelRegex();

    [GeneratedRegex(@"(^|[^a-z0-9])(yi)([-_.:][a-z0-9]|$)", RegexOptions.CultureInvariant)]
    private static partial Regex YiModelRegex();

    [GeneratedRegex(@"(^|[^a-z0-9])(phi)([-_.:0-9]|$)", RegexOptions.CultureInvariant)]
    private static partial Regex PhiModelRegex();

    [GeneratedRegex(@"(^|[^a-z0-9])(step)([-_.:][a-z0-9])", RegexOptions.CultureInvariant)]
    private static partial Regex StepFunModelRegex();

    public static BrandIconKey ResolveProviderBrandKey(ProviderConfig? cfg)
    {
        if (cfg is null)
        {
            return BrandIconKey.AppBrand;
        }

        return ResolveProviderBrandKey(cfg.ProviderId, cfg.DisplayName, cfg.BaseUrl, cfg.Protocol);
    }

    public static BrandIconKey ResolvePresetBrandKey(CustomProviderPreset? preset)
    {
        if (preset is null)
        {
            return BrandIconKey.GenericGateway;
        }

        return ResolveProviderBrandKey($"custom.{preset.PresetId}", preset.DisplayName, preset.BaseUrl, preset.Protocol);
    }

    public static BrandIconKey ResolveProviderBrandKey(
        string? providerId,
        string? displayName = null,
        string? baseUrl = null,
        string? protocol = null)
    {
        var id = providerId?.Trim().ToLowerInvariant() ?? string.Empty;

        // 1. Exact built-in provider IDs
        switch (id)
        {
            case AiProviderMetadata.OpenAiId:
                return BrandIconKey.OpenAI;
            case AiProviderMetadata.AnthropicId:
                return BrandIconKey.Anthropic;
            case AiProviderMetadata.DeepSeekId:
                return BrandIconKey.DeepSeek;
            case AiProviderMetadata.GeminiId:
                return BrandIconKey.Gemini;
            case AiProviderMetadata.ZhipuId:
                return BrandIconKey.Zhipu;
        }

        // 2. Official custom preset slugs (including numbered duplicates like custom.ollama-2)
        var slug = id.StartsWith("custom.", StringComparison.Ordinal) ? id["custom.".Length..] : id;
        if (MatchesSlugPrefix(slug, "ollama"))
        {
            return BrandIconKey.Ollama;
        }

        if (MatchesSlugPrefix(slug, "openrouter"))
        {
            return BrandIconKey.OpenRouter;
        }

        if (MatchesSlugPrefix(slug, "siliconflow") || MatchesSlugPrefix(slug, "siliconcloud"))
        {
            return BrandIconKey.SiliconFlow;
        }

        if (MatchesSlugPrefix(slug, "volcengine") || MatchesSlugPrefix(slug, "ark") || MatchesSlugPrefix(slug, "doubao"))
        {
            return BrandIconKey.Volcengine;
        }

        if (MatchesSlugPrefix(slug, "custom-openai"))
        {
            return BrandIconKey.OpenAI;
        }

        if (MatchesSlugPrefix(slug, "custom-anthropic"))
        {
            return BrandIconKey.Anthropic;
        }

        // 3. Base URL host/port signals (authoritative for user-renamed custom endpoints)
        if (TryResolveFromBaseUrl(baseUrl, out var urlBrand))
        {
            return urlBrand;
        }

        // 4. Provider ID / display name brand hints
        var combined = $"{slug} {displayName?.Trim().ToLowerInvariant() ?? string.Empty}".Trim();
        if (!string.IsNullOrEmpty(combined) && TryResolveFromProviderText(combined, out var textBrand))
        {
            return textBrand;
        }

        // 5. Protocol fallback
        var proto = protocol?.Trim().ToLowerInvariant();
        if (proto is not null && ProviderProtocols.IsAnthropicFamily(proto))
        {
            return BrandIconKey.Anthropic;
        }

        if (proto is not null && ProviderProtocols.IsGeminiFamily(proto))
        {
            return BrandIconKey.Gemini;
        }

        return string.IsNullOrWhiteSpace(id) ? BrandIconKey.AppBrand : BrandIconKey.GenericGateway;
    }

    public static BrandIconKey ResolveModelBrandKey(
        string? modelId,
        ProviderConfig? cfg)
    {
        return ResolveModelBrandKey(
            modelId,
            cfg?.ProviderId,
            cfg?.DisplayName,
            cfg?.BaseUrl,
            cfg?.Protocol);
    }

    public static BrandIconKey ResolveModelBrandKey(
        string? modelId,
        string? providerId = null,
        string? providerDisplayName = null,
        string? baseUrl = null,
        string? protocol = null)
    {
        if (!string.IsNullOrWhiteSpace(modelId) && TryResolveFromModelId(modelId, out var modelBrand))
        {
            return modelBrand;
        }

        // Fall back to provider brand (mapping Anthropic -> Claude / Zhipu -> ChatGLM only when model matched above)
        var providerBrand = ResolveProviderBrandKey(providerId, providerDisplayName, baseUrl, protocol);
        return providerBrand;
    }

    public static SearchEngineIconKey ResolveWebSearchEngineIconKey(string? engineId) =>
        WebSearchEngineMetadata.NormalizeEngineId(engineId) switch
        {
            WebSearchEngineIds.Bing => SearchEngineIconKey.Bing,
            WebSearchEngineIds.DuckDuckGo => SearchEngineIconKey.DuckDuckGo,
            WebSearchEngineIds.Tavily => SearchEngineIconKey.Tavily,
            WebSearchEngineIds.Brave => SearchEngineIconKey.Brave,
            WebSearchEngineIds.Serper => SearchEngineIconKey.Google,
            WebSearchEngineIds.Bocha => SearchEngineIconKey.Bocha,
            WebSearchEngineIds.SearXng => SearchEngineIconKey.SearXng,
            _ => SearchEngineIconKey.Auto,
        };

    private static bool MatchesSlugPrefix(string slug, string prefix)
    {
        if (string.IsNullOrEmpty(slug))
        {
            return false;
        }

        return slug.Equals(prefix, StringComparison.Ordinal) ||
               slug.StartsWith(prefix + "-", StringComparison.Ordinal) ||
               slug.StartsWith(prefix + "_", StringComparison.Ordinal);
    }

    private static bool TryResolveFromBaseUrl(string? baseUrl, out BrandIconKey brand)
    {
        brand = BrandIconKey.GenericGateway;
        if (string.IsNullOrWhiteSpace(baseUrl) || !Uri.TryCreate(baseUrl.Trim(), UriKind.Absolute, out var uri))
        {
            return false;
        }

        var host = uri.Host.ToLowerInvariant();
        if (uri.Port == 11434 || host.Contains("ollama", StringComparison.Ordinal))
        {
            brand = BrandIconKey.Ollama;
            return true;
        }

        if (host.Contains("openrouter.ai", StringComparison.Ordinal))
        {
            brand = BrandIconKey.OpenRouter;
            return true;
        }

        if (host.Contains("siliconflow", StringComparison.Ordinal) || host.Contains("siliconcloud", StringComparison.Ordinal))
        {
            brand = BrandIconKey.SiliconFlow;
            return true;
        }

        if (host.Contains("volces.com", StringComparison.Ordinal) || host.Contains("volcengine", StringComparison.Ordinal))
        {
            brand = BrandIconKey.Volcengine;
            return true;
        }

        if (host.Contains("api.openai.com", StringComparison.Ordinal))
        {
            brand = BrandIconKey.OpenAI;
            return true;
        }

        if (host.Contains("api.anthropic.com", StringComparison.Ordinal))
        {
            brand = BrandIconKey.Anthropic;
            return true;
        }

        if (host.Contains("deepseek.com", StringComparison.Ordinal))
        {
            brand = BrandIconKey.DeepSeek;
            return true;
        }

        if (host.Contains("generativelanguage.googleapis.com", StringComparison.Ordinal))
        {
            brand = BrandIconKey.Gemini;
            return true;
        }

        if (host.Contains("aiplatform.googleapis.com", StringComparison.Ordinal))
        {
            brand = BrandIconKey.VertexAi;
            return true;
        }

        if (host.Contains("bigmodel.cn", StringComparison.Ordinal) || host.Contains("zhipuai", StringComparison.Ordinal) || host.EndsWith(".z.ai", StringComparison.Ordinal) || host == "z.ai")
        {
            brand = BrandIconKey.Zhipu;
            return true;
        }

        if (host.Contains("dashscope.aliyuncs.com", StringComparison.Ordinal) || host.Contains("dashscope-intl", StringComparison.Ordinal))
        {
            brand = BrandIconKey.Qwen;
            return true;
        }

        if (host == "api.x.ai" || host.EndsWith(".x.ai", StringComparison.Ordinal))
        {
            brand = BrandIconKey.Xai;
            return true;
        }

        if (host.Contains("moonshot", StringComparison.Ordinal))
        {
            brand = BrandIconKey.Kimi;
            return true;
        }

        if (host.Contains("minimax", StringComparison.Ordinal))
        {
            brand = BrandIconKey.MiniMax;
            return true;
        }

        if (host.Contains("hunyuan", StringComparison.Ordinal))
        {
            brand = BrandIconKey.Hunyuan;
            return true;
        }

        if (host.Contains("mistral.ai", StringComparison.Ordinal))
        {
            brand = BrandIconKey.Mistral;
            return true;
        }

        if (host.Contains("cohere.", StringComparison.Ordinal))
        {
            brand = BrandIconKey.Cohere;
            return true;
        }

        if (host.Contains("perplexity.ai", StringComparison.Ordinal))
        {
            brand = BrandIconKey.Perplexity;
            return true;
        }

        if (host.Contains("lingyiwanwu.com", StringComparison.Ordinal))
        {
            brand = BrandIconKey.Yi;
            return true;
        }

        if (host.Contains("stepfun.com", StringComparison.Ordinal))
        {
            brand = BrandIconKey.StepFun;
            return true;
        }

        if (host.Contains("baichuan-ai.com", StringComparison.Ordinal))
        {
            brand = BrandIconKey.Baichuan;
            return true;
        }

        if (host.Contains("baidubce.com", StringComparison.Ordinal))
        {
            brand = BrandIconKey.Wenxin;
            return true;
        }

        if (host.Contains("xf-yun.com", StringComparison.Ordinal) || host.Contains("spark-api", StringComparison.Ordinal))
        {
            brand = BrandIconKey.Spark;
            return true;
        }

        if (host.Contains("api.groq.com", StringComparison.Ordinal))
        {
            brand = BrandIconKey.Groq;
            return true;
        }

        if (host.Contains("together.xyz", StringComparison.Ordinal) || host.Contains("together.ai", StringComparison.Ordinal))
        {
            brand = BrandIconKey.Together;
            return true;
        }

        if (host.Contains("fireworks.ai", StringComparison.Ordinal))
        {
            brand = BrandIconKey.Fireworks;
            return true;
        }

        if (host.Contains("models.github.ai", StringComparison.Ordinal) || host.Contains("models.inference.ai.azure.com", StringComparison.Ordinal))
        {
            brand = BrandIconKey.GitHub;
            return true;
        }

        if (host.Contains("azure.com", StringComparison.Ordinal))
        {
            brand = BrandIconKey.AzureAi;
            return true;
        }

        if (host.Contains("bedrock", StringComparison.Ordinal))
        {
            brand = BrandIconKey.Bedrock;
            return true;
        }

        if (host.Contains("nvidia.com", StringComparison.Ordinal))
        {
            brand = BrandIconKey.Nvidia;
            return true;
        }

        if (host.Contains("huggingface.co", StringComparison.Ordinal) || host.Contains("hf.co", StringComparison.Ordinal))
        {
            brand = BrandIconKey.HuggingFace;
            return true;
        }

        return false;
    }

    private static bool TryResolveFromProviderText(string text, out BrandIconKey brand)
    {
        brand = BrandIconKey.GenericGateway;

        if (text.Contains("ollama", StringComparison.Ordinal))
        {
            brand = BrandIconKey.Ollama;
            return true;
        }

        if (text.Contains("openrouter", StringComparison.Ordinal))
        {
            brand = BrandIconKey.OpenRouter;
            return true;
        }

        if (text.Contains("siliconflow", StringComparison.Ordinal) || text.Contains("siliconcloud", StringComparison.Ordinal) || text.Contains("硅基", StringComparison.Ordinal))
        {
            brand = BrandIconKey.SiliconFlow;
            return true;
        }

        if (text.Contains("volcengine", StringComparison.Ordinal) || text.Contains("火山", StringComparison.Ordinal))
        {
            brand = BrandIconKey.Volcengine;
            return true;
        }

        if (text.Contains("doubao", StringComparison.Ordinal) || text.Contains("豆包", StringComparison.Ordinal))
        {
            brand = BrandIconKey.Doubao;
            return true;
        }

        if (text.Contains("deepseek", StringComparison.Ordinal))
        {
            brand = BrandIconKey.DeepSeek;
            return true;
        }

        if (text.Contains("anthropic", StringComparison.Ordinal))
        {
            brand = BrandIconKey.Anthropic;
            return true;
        }

        if (text.Contains("claude", StringComparison.Ordinal))
        {
            brand = BrandIconKey.Claude;
            return true;
        }

        if (text.Contains("gemini", StringComparison.Ordinal))
        {
            brand = BrandIconKey.Gemini;
            return true;
        }

        if (text.Contains("vertex", StringComparison.Ordinal))
        {
            brand = BrandIconKey.VertexAi;
            return true;
        }

        if (text.Contains("zhipu", StringComparison.Ordinal) || text.Contains("智谱", StringComparison.Ordinal))
        {
            brand = BrandIconKey.Zhipu;
            return true;
        }

        if (text.Contains("chatglm", StringComparison.Ordinal))
        {
            brand = BrandIconKey.ChatGlm;
            return true;
        }

        if (text.Contains("qwen", StringComparison.Ordinal) || text.Contains("通义", StringComparison.Ordinal) || text.Contains("千问", StringComparison.Ordinal) || text.Contains("dashscope", StringComparison.Ordinal))
        {
            brand = BrandIconKey.Qwen;
            return true;
        }

        if (text.Contains("mistral", StringComparison.Ordinal))
        {
            brand = BrandIconKey.Mistral;
            return true;
        }

        if (text.Contains("grok", StringComparison.Ordinal))
        {
            brand = BrandIconKey.Grok;
            return true;
        }

        if (text.Contains("xai", StringComparison.Ordinal) || text.Contains("x.ai", StringComparison.Ordinal))
        {
            brand = BrandIconKey.Xai;
            return true;
        }

        if (text.Contains("kimi", StringComparison.Ordinal) || text.Contains("moonshot", StringComparison.Ordinal) || text.Contains("月之暗面", StringComparison.Ordinal))
        {
            brand = BrandIconKey.Kimi;
            return true;
        }

        if (text.Contains("minimax", StringComparison.Ordinal))
        {
            brand = BrandIconKey.MiniMax;
            return true;
        }

        if (text.Contains("hunyuan", StringComparison.Ordinal) || text.Contains("混元", StringComparison.Ordinal))
        {
            brand = BrandIconKey.Hunyuan;
            return true;
        }

        if (text.Contains("cohere", StringComparison.Ordinal))
        {
            brand = BrandIconKey.Cohere;
            return true;
        }

        if (text.Contains("perplexity", StringComparison.Ordinal))
        {
            brand = BrandIconKey.Perplexity;
            return true;
        }

        if (text.Contains("lingyi", StringComparison.Ordinal) || text.Contains("零一万物", StringComparison.Ordinal))
        {
            brand = BrandIconKey.Yi;
            return true;
        }

        if (text.Contains("stepfun", StringComparison.Ordinal) || text.Contains("阶跃", StringComparison.Ordinal))
        {
            brand = BrandIconKey.StepFun;
            return true;
        }

        if (text.Contains("baichuan", StringComparison.Ordinal) || text.Contains("百川", StringComparison.Ordinal))
        {
            brand = BrandIconKey.Baichuan;
            return true;
        }

        if (text.Contains("wenxin", StringComparison.Ordinal) || text.Contains("文心", StringComparison.Ordinal) || text.Contains("千帆", StringComparison.Ordinal))
        {
            brand = BrandIconKey.Wenxin;
            return true;
        }

        if (text.Contains("spark", StringComparison.Ordinal) || text.Contains("星火", StringComparison.Ordinal))
        {
            brand = BrandIconKey.Spark;
            return true;
        }

        if (text.Contains("groq", StringComparison.Ordinal))
        {
            brand = BrandIconKey.Groq;
            return true;
        }

        if (text.Contains("together", StringComparison.Ordinal))
        {
            brand = BrandIconKey.Together;
            return true;
        }

        if (text.Contains("fireworks", StringComparison.Ordinal))
        {
            brand = BrandIconKey.Fireworks;
            return true;
        }

        if (text.Contains("github", StringComparison.Ordinal))
        {
            brand = BrandIconKey.GitHub;
            return true;
        }

        if (text.Contains("azure", StringComparison.Ordinal))
        {
            brand = BrandIconKey.AzureAi;
            return true;
        }

        if (text.Contains("bedrock", StringComparison.Ordinal))
        {
            brand = BrandIconKey.Bedrock;
            return true;
        }

        if (text.Contains("nvidia", StringComparison.Ordinal))
        {
            brand = BrandIconKey.Nvidia;
            return true;
        }

        if (text.Contains("huggingface", StringComparison.Ordinal))
        {
            brand = BrandIconKey.HuggingFace;
            return true;
        }

        if (text.Contains("openai", StringComparison.Ordinal))
        {
            brand = BrandIconKey.OpenAI;
            return true;
        }

        return false;
    }

    private static bool TryResolveFromModelId(string modelId, out BrandIconKey brand)
    {
        brand = BrandIconKey.GenericGateway;
        var raw = modelId.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(raw))
        {
            return false;
        }

        // Separate org prefix(es) from model leaf (e.g. "anthropic/claude-sonnet-5-5", "accounts/fireworks/models/deepseek-v3")
        var slashIdx = raw.LastIndexOf('/');
        var orgPrefix = slashIdx > 0 ? raw[..slashIdx] : string.Empty;
        var leaf = slashIdx >= 0 ? raw[(slashIdx + 1)..] : raw;

        // Strip trailing variant tags like ":free", ":thinking", ":7b" when checking prefixes
        var colonIdx = leaf.IndexOf(':');
        var leafBase = colonIdx > 0 ? leaf[..colonIdx] : leaf;

        // 1. Model leaf matching (most specific — accurately identifies models on aggregators)
        if (leafBase.Contains("claude", StringComparison.Ordinal))
        {
            brand = BrandIconKey.Claude;
            return true;
        }

        if (OpenAiModelRegex().IsMatch(leafBase) || OpenAiOSeriesRegex().IsMatch(leafBase))
        {
            brand = BrandIconKey.OpenAI;
            return true;
        }

        if (leafBase.Contains("deepseek", StringComparison.Ordinal))
        {
            brand = BrandIconKey.DeepSeek;
            return true;
        }

        if (leafBase.Contains("gemini", StringComparison.Ordinal))
        {
            brand = BrandIconKey.Gemini;
            return true;
        }

        if (leafBase.Contains("gemma", StringComparison.Ordinal))
        {
            brand = BrandIconKey.Gemma;
            return true;
        }

        if (GlmModelRegex().IsMatch(leafBase))
        {
            brand = BrandIconKey.ChatGlm;
            return true;
        }

        if (leafBase.Contains("qwen", StringComparison.Ordinal) ||
            leafBase.StartsWith("qwq", StringComparison.Ordinal) ||
            leafBase.StartsWith("qvq", StringComparison.Ordinal))
        {
            brand = BrandIconKey.Qwen;
            return true;
        }

        if (leafBase.Contains("llama", StringComparison.Ordinal))
        {
            brand = BrandIconKey.Meta;
            return true;
        }

        if (leafBase.Contains("doubao", StringComparison.Ordinal))
        {
            brand = BrandIconKey.Doubao;
            return true;
        }

        if (leafBase.Contains("mistral", StringComparison.Ordinal) ||
            leafBase.Contains("mixtral", StringComparison.Ordinal) ||
            leafBase.Contains("codestral", StringComparison.Ordinal) ||
            leafBase.Contains("pixtral", StringComparison.Ordinal) ||
            leafBase.Contains("ministral", StringComparison.Ordinal) ||
            leafBase.Contains("magistral", StringComparison.Ordinal) ||
            leafBase.Contains("devstral", StringComparison.Ordinal))
        {
            brand = BrandIconKey.Mistral;
            return true;
        }

        if (leafBase.Contains("grok", StringComparison.Ordinal))
        {
            brand = BrandIconKey.Grok;
            return true;
        }

        if (leafBase.Contains("kimi", StringComparison.Ordinal) || leafBase.Contains("moonshot", StringComparison.Ordinal))
        {
            brand = BrandIconKey.Kimi;
            return true;
        }

        if (leafBase.Contains("minimax", StringComparison.Ordinal) || leafBase.StartsWith("abab", StringComparison.Ordinal))
        {
            brand = BrandIconKey.MiniMax;
            return true;
        }

        if (leafBase.Contains("hunyuan", StringComparison.Ordinal))
        {
            brand = BrandIconKey.Hunyuan;
            return true;
        }

        if (leafBase.StartsWith("command", StringComparison.Ordinal) ||
            leafBase.StartsWith("c4ai-", StringComparison.Ordinal) ||
            leafBase.StartsWith("aya-", StringComparison.Ordinal))
        {
            brand = BrandIconKey.Cohere;
            return true;
        }

        if (leafBase.StartsWith("sonar", StringComparison.Ordinal) || leafBase.StartsWith("pplx-", StringComparison.Ordinal))
        {
            brand = BrandIconKey.Perplexity;
            return true;
        }

        if (YiModelRegex().IsMatch(leafBase))
        {
            brand = BrandIconKey.Yi;
            return true;
        }

        if (StepFunModelRegex().IsMatch(leafBase))
        {
            brand = BrandIconKey.StepFun;
            return true;
        }

        if (leafBase.Contains("baichuan", StringComparison.Ordinal))
        {
            brand = BrandIconKey.Baichuan;
            return true;
        }

        if (leafBase.Contains("ernie", StringComparison.Ordinal) || leafBase.Contains("wenxin", StringComparison.Ordinal))
        {
            brand = BrandIconKey.Wenxin;
            return true;
        }

        if (leafBase.Contains("spark", StringComparison.Ordinal))
        {
            brand = BrandIconKey.Spark;
            return true;
        }

        if (PhiModelRegex().IsMatch(leafBase))
        {
            brand = BrandIconKey.Microsoft;
            return true;
        }

        if (leafBase.Contains("nemotron", StringComparison.Ordinal))
        {
            brand = BrandIconKey.Nvidia;
            return true;
        }

        // 2. Fallback to org namespace prefix when leaf name is generic
        if (!string.IsNullOrEmpty(orgPrefix))
        {
            if (orgPrefix.Contains("anthropic", StringComparison.Ordinal))
            {
                brand = BrandIconKey.Claude;
                return true;
            }

            if (orgPrefix.Contains("openai", StringComparison.Ordinal))
            {
                brand = BrandIconKey.OpenAI;
                return true;
            }

            if (orgPrefix.Contains("deepseek", StringComparison.Ordinal))
            {
                brand = BrandIconKey.DeepSeek;
                return true;
            }

            if (orgPrefix.Contains("google", StringComparison.Ordinal))
            {
                brand = BrandIconKey.Google;
                return true;
            }

            if (orgPrefix.Contains("thudm", StringComparison.Ordinal) || orgPrefix.Contains("zhipu", StringComparison.Ordinal) || orgPrefix.Contains("zai-org", StringComparison.Ordinal))
            {
                brand = BrandIconKey.ChatGlm;
                return true;
            }

            if (orgPrefix.Contains("qwen", StringComparison.Ordinal))
            {
                brand = BrandIconKey.Qwen;
                return true;
            }

            if (orgPrefix.Contains("meta", StringComparison.Ordinal))
            {
                brand = BrandIconKey.Meta;
                return true;
            }

            if (orgPrefix.Contains("mistral", StringComparison.Ordinal))
            {
                brand = BrandIconKey.Mistral;
                return true;
            }

            if (orgPrefix.Contains("x-ai", StringComparison.Ordinal) || orgPrefix == "xai")
            {
                brand = BrandIconKey.Xai;
                return true;
            }

            if (orgPrefix.Contains("moonshot", StringComparison.Ordinal))
            {
                brand = BrandIconKey.Kimi;
                return true;
            }

            if (orgPrefix.Contains("minimax", StringComparison.Ordinal))
            {
                brand = BrandIconKey.MiniMax;
                return true;
            }

            if (orgPrefix.Contains("cohere", StringComparison.Ordinal))
            {
                brand = BrandIconKey.Cohere;
                return true;
            }

            if (orgPrefix.Contains("perplexity", StringComparison.Ordinal))
            {
                brand = BrandIconKey.Perplexity;
                return true;
            }

            if (orgPrefix.Contains("01-ai", StringComparison.Ordinal))
            {
                brand = BrandIconKey.Yi;
                return true;
            }

            if (orgPrefix.Contains("baichuan", StringComparison.Ordinal))
            {
                brand = BrandIconKey.Baichuan;
                return true;
            }

            if (orgPrefix.Contains("microsoft", StringComparison.Ordinal))
            {
                brand = BrandIconKey.Microsoft;
                return true;
            }

            if (orgPrefix.Contains("nvidia", StringComparison.Ordinal))
            {
                brand = BrandIconKey.Nvidia;
                return true;
            }
        }

        return false;
    }
}

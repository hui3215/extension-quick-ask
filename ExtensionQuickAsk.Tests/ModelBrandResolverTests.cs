using ExtensionQuickAsk.Core.Catalog;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Services;
using Xunit;

namespace ExtensionQuickAsk.Tests;

public sealed class ModelBrandResolverTests
{
    [Theory]
    [InlineData(AiProviderMetadata.OpenAiId, BrandIconKey.OpenAI)]
    [InlineData(AiProviderMetadata.AnthropicId, BrandIconKey.Anthropic)]
    [InlineData(AiProviderMetadata.DeepSeekId, BrandIconKey.DeepSeek)]
    [InlineData(AiProviderMetadata.GeminiId, BrandIconKey.Gemini)]
    [InlineData(AiProviderMetadata.ZhipuId, BrandIconKey.Zhipu)]
    public void BuiltInProviders_ResolveToExactOfficialBrand(string providerId, BrandIconKey expected)
    {
        Assert.Equal(expected, ModelBrandResolver.ResolveProviderBrandKey(providerId));
    }

    [Theory]
    [InlineData("ollama", BrandIconKey.Ollama)]
    [InlineData("openrouter", BrandIconKey.OpenRouter)]
    [InlineData("siliconflow", BrandIconKey.SiliconFlow)]
    [InlineData("volcengine", BrandIconKey.Volcengine)]
    [InlineData("custom-openai", BrandIconKey.OpenAI)]
    [InlineData("custom-anthropic", BrandIconKey.Anthropic)]
    public void BuiltInCatalogCustomPresets_ResolveToOfficialBrand(string presetId, BrandIconKey expected)
    {
        var preset = ModelCatalogService.Default.GetCustomPresets()
            .FirstOrDefault(p => string.Equals(p.PresetId, presetId, StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(preset);
        Assert.Equal(expected, ModelBrandResolver.ResolvePresetBrandKey(preset));

        // Duplicate slug variants (e.g. custom.ollama-2) must also resolve consistently
        var dupCfg = ProviderConfig.CreateFromCustomPreset(preset!, $"{presetId}-2");
        Assert.Equal(expected, ModelBrandResolver.ResolveProviderBrandKey(dupCfg));
    }

    [Theory]
    [InlineData("https://api.groq.com/openai/v1", BrandIconKey.Groq)]
    [InlineData("https://api.together.xyz/v1", BrandIconKey.Together)]
    [InlineData("https://api.fireworks.ai/inference/v1", BrandIconKey.Fireworks)]
    [InlineData("https://api.x.ai/v1", BrandIconKey.Xai)]
    [InlineData("https://api.moonshot.cn/v1", BrandIconKey.Kimi)]
    [InlineData("https://dashscope.aliyuncs.com/compatible-mode/v1", BrandIconKey.Qwen)]
    [InlineData("https://api.mistral.ai/v1", BrandIconKey.Mistral)]
    [InlineData("https://my-resource.openai.azure.com/openai/v1", BrandIconKey.AzureAi)]
    [InlineData("https://models.github.ai/inference", BrandIconKey.GitHub)]
    [InlineData("https://integrate.api.nvidia.com/v1", BrandIconKey.Nvidia)]
    [InlineData("http://localhost:11434/v1", BrandIconKey.Ollama)]
    public void CustomProviderBaseUrl_ResolvesToOfficialBrand(string baseUrl, BrandIconKey expected)
    {
        var cfg = new ProviderConfig
        {
            ProviderId = "custom.work-gateway",
            DisplayName = "My Work Endpoint",
            BaseUrl = baseUrl,
            Protocol = ProviderProtocols.OpenAi,
            IsCustom = true,
        };

        Assert.Equal(expected, ModelBrandResolver.ResolveProviderBrandKey(cfg));
    }

    [Theory]
    [InlineData("gpt-6.3-astra", "openai", BrandIconKey.OpenAI)]
    [InlineData("gpt-4o-mini", "openai", BrandIconKey.OpenAI)]
    [InlineData("o4-mini", "openai", BrandIconKey.OpenAI)]
    [InlineData("o3", "openai", BrandIconKey.OpenAI)]
    [InlineData("claude-sonnet-5-5", "anthropic", BrandIconKey.Claude)]
    [InlineData("claude-fable-5-2", "anthropic", BrandIconKey.Claude)]
    [InlineData("deepseek-flash", "deepseek", BrandIconKey.DeepSeek)]
    [InlineData("deepseek-v4-pro", "deepseek", BrandIconKey.DeepSeek)]
    [InlineData("gemini-4-neon", "gemini", BrandIconKey.Gemini)]
    [InlineData("gemma-3-27b-it", "gemini", BrandIconKey.Gemma)]
    [InlineData("glm-5.3-flash", "zhipu", BrandIconKey.ChatGlm)]
    [InlineData("glm-5v-turbo", "zhipu", BrandIconKey.ChatGlm)]
    // Aggregator & local models (OpenRouter, SiliconFlow, Ollama, Volcengine)
    [InlineData("anthropic/claude-sonnet-5-5", "custom.openrouter", BrandIconKey.Claude)]
    [InlineData("openai/gpt-6.2-sol", "custom.openrouter", BrandIconKey.OpenAI)]
    [InlineData("google/gemini-4-hydrogen", "custom.openrouter", BrandIconKey.Gemini)]
    [InlineData("deepseek/deepseek-flash", "custom.openrouter", BrandIconKey.DeepSeek)]
    [InlineData("meta-llama/llama-3.3-70b-instruct", "custom.openrouter", BrandIconKey.Meta)]
    [InlineData("mistralai/mistral-large-2411", "custom.openrouter", BrandIconKey.Mistral)]
    [InlineData("x-ai/grok-4", "custom.openrouter", BrandIconKey.Grok)]
    [InlineData("deepseek-ai/DeepSeek-R1", "custom.siliconflow", BrandIconKey.DeepSeek)]
    [InlineData("Qwen/Qwen2.5-72B-Instruct", "custom.siliconflow", BrandIconKey.Qwen)]
    [InlineData("THUDM/glm-4-9b-chat", "custom.siliconflow", BrandIconKey.ChatGlm)]
    [InlineData("qwen2.5-coder:7b", "custom.ollama", BrandIconKey.Qwen)]
    [InlineData("llama3.2", "custom.ollama", BrandIconKey.Meta)]
    [InlineData("deepseek-r1:8b", "custom.ollama", BrandIconKey.DeepSeek)]
    [InlineData("phi4:14b", "custom.ollama", BrandIconKey.Microsoft)]
    [InlineData("doubao-1-5-pro-32k-250115", "custom.volcengine", BrandIconKey.Doubao)]
    [InlineData("kimi-k2-0711-preview", "custom.moonshot", BrandIconKey.Kimi)]
    [InlineData("MiniMax-M1", "custom.minimax", BrandIconKey.MiniMax)]
    [InlineData("hunyuan-turbos-latest", "custom.hunyuan", BrandIconKey.Hunyuan)]
    [InlineData("command-a-03-2025", "custom.cohere", BrandIconKey.Cohere)]
    [InlineData("sonar-pro", "custom.perplexity", BrandIconKey.Perplexity)]
    [InlineData("yi-lightning", "custom.yi", BrandIconKey.Yi)]
    [InlineData("step-2-16k", "custom.stepfun", BrandIconKey.StepFun)]
    [InlineData("baichuan4-turbo", "custom.baichuan", BrandIconKey.Baichuan)]
    [InlineData("ernie-4.5-turbo-128k", "custom.wenxin", BrandIconKey.Wenxin)]
    [InlineData("spark-max", "custom.spark", BrandIconKey.Spark)]
    [InlineData("nvidia/llama-3.1-nemotron-70b-instruct", "custom.openrouter", BrandIconKey.Meta)]
    [InlineData("nvidia/nemotron-4-340b-instruct", "custom.openrouter", BrandIconKey.Nvidia)]
    public void ModelId_ResolvesToOfficialModelFamilyBrand(string modelId, string providerId, BrandIconKey expected)
    {
        Assert.Equal(expected, ModelBrandResolver.ResolveModelBrandKey(modelId, providerId));
    }

    [Fact]
    public void UnknownCustomModelId_FallsBackToProviderBrand()
    {
        var openRouterCfg = new ProviderConfig
        {
            ProviderId = "custom.openrouter",
            DisplayName = "OpenRouter",
            BaseUrl = "https://openrouter.ai/api/v1",
            IsCustom = true,
        };

        Assert.Equal(
            BrandIconKey.OpenRouter,
            ModelBrandResolver.ResolveModelBrandKey("my-private-deployment-v1", openRouterCfg));

        // Guard against false-positive short substring matches (e.g. "my-api" must not match "yi")
        Assert.Equal(
            BrandIconKey.OpenRouter,
            ModelBrandResolver.ResolveModelBrandKey("aliyun-myapi-prod", openRouterCfg));
    }

    [Fact]
    public void AllBuiltInCatalogModels_ResolveToExpectedOfficialBrands()
    {
        var catalog = ModelCatalogService.Default.CurrentCatalog;
        foreach (var provider in catalog.Providers)
        {
            var providerBrand = ModelBrandResolver.ResolveProviderBrandKey(provider.Id);
            Assert.NotEqual(BrandIconKey.GenericGateway, providerBrand);
            Assert.NotEqual(BrandIconKey.AppBrand, providerBrand);

            foreach (var model in provider.Models)
            {
                var modelBrand = ModelBrandResolver.ResolveModelBrandKey(model.Id, provider.Id);
                Assert.NotEqual(BrandIconKey.GenericGateway, modelBrand);
                Assert.NotEqual(BrandIconKey.AppBrand, modelBrand);
            }
        }
    }

    [Theory]
    [InlineData(WebSearchEngineIds.Auto, SearchEngineIconKey.Auto)]
    [InlineData(WebSearchEngineIds.Bing, SearchEngineIconKey.Bing)]
    [InlineData(WebSearchEngineIds.DuckDuckGo, SearchEngineIconKey.DuckDuckGo)]
    [InlineData(WebSearchEngineIds.Tavily, SearchEngineIconKey.Tavily)]
    [InlineData(WebSearchEngineIds.Brave, SearchEngineIconKey.Brave)]
    [InlineData(WebSearchEngineIds.Serper, SearchEngineIconKey.Google)]
    [InlineData(WebSearchEngineIds.Bocha, SearchEngineIconKey.Bocha)]
    [InlineData(WebSearchEngineIds.SearXng, SearchEngineIconKey.SearXng)]
    public void WebSearchEngines_ResolveToOfficialIcons(string engineId, SearchEngineIconKey expected)
    {
        Assert.Equal(expected, ModelBrandResolver.ResolveWebSearchEngineIconKey(engineId));
    }
}

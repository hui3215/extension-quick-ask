using System.Net;
using System.Text;
using System.Text.Json;
using ExtensionQuickAsk.Core.Catalog;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Providers;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Core.Storage;
using ExtensionQuickAsk.Core.Utilities;
using Microsoft.Data.Sqlite;
using Xunit;

namespace ExtensionQuickAsk.Tests;

public sealed class ApiFormatSelectionTests
{
    [Fact]
    public void ProviderProtocols_AllFormatsNormalizationAndEndpointPreviews_WorkAcrossAllFiveFormats()
    {
        Assert.Equal(5, ProviderProtocols.AllFormats.Count);
        Assert.Equal(5, ProviderProtocols.AllFormats.Select(f => f.Value).Distinct(StringComparer.Ordinal).Count());
        foreach (var opt in ProviderProtocols.AllFormats)
        {
            Assert.False(string.IsNullOrWhiteSpace(opt.Title));
            Assert.False(string.IsNullOrWhiteSpace(opt.ShortLabel));
            Assert.False(string.IsNullOrWhiteSpace(opt.BaseUrlPlaceholder));
            Assert.False(string.IsNullOrWhiteSpace(opt.EndpointHint));
        }

        // Normalization including aliases
        Assert.Equal(ProviderProtocols.OpenAi, ProviderProtocols.Normalize("openai"));
        Assert.Equal(ProviderProtocols.OpenAi, ProviderProtocols.Normalize("chat-completions"));
        Assert.Equal(ProviderProtocols.OpenAiResponses, ProviderProtocols.Normalize("openai_responses"));
        Assert.Equal(ProviderProtocols.OpenAiResponses, ProviderProtocols.Normalize("responses"));
        Assert.Equal(ProviderProtocols.Anthropic, ProviderProtocols.Normalize("anthropic"));
        Assert.Equal(ProviderProtocols.Gemini, ProviderProtocols.Normalize("gemini"));
        Assert.Equal(ProviderProtocols.GeminiInteractions, ProviderProtocols.Normalize("gemini_interactions"));
        Assert.Equal(ProviderProtocols.GeminiInteractions, ProviderProtocols.Normalize("interactions"));

        // Endpoint previews for all 5 formats
        Assert.Equal(
            "https://api.openai.com/v1/chat/completions",
            ProviderProtocols.ResolveEndpointPreview(ProviderProtocols.OpenAi, "https://api.openai.com/v1", "gpt-6.2-sol"));

        Assert.Equal(
            "https://api.openai.com/v1/responses",
            ProviderProtocols.ResolveEndpointPreview(ProviderProtocols.OpenAiResponses, "https://api.openai.com/v1", "gpt-6.2-sol"));

        Assert.Equal(
            "https://api.openai.com/v1/responses",
            ProviderProtocols.ResolveEndpointPreview(ProviderProtocols.OpenAiResponses, "https://api.openai.com/v1/chat/completions", "gpt-6.2-sol"));

        Assert.Equal(
            "https://api.anthropic.com/v1/messages",
            ProviderProtocols.ResolveEndpointPreview(ProviderProtocols.Anthropic, "https://api.anthropic.com", "claude-sonnet-5-5"));

        Assert.Equal(
            "https://generativelanguage.googleapis.com/v1beta/models/gemini-helium:streamGenerateContent?alt=sse",
            ProviderProtocols.ResolveEndpointPreview(ProviderProtocols.Gemini, "https://generativelanguage.googleapis.com", "gemini-helium"));

        Assert.Equal(
            "https://generativelanguage.googleapis.com/v1beta/interactions?alt=sse",
            ProviderProtocols.ResolveEndpointPreview(ProviderProtocols.GeminiInteractions, "https://generativelanguage.googleapis.com", "gemini-helium"));

        Assert.Equal(
            "https://generativelanguage.googleapis.com/v1beta/interactions?alt=sse",
            ProviderProtocols.ResolveEndpointPreview(ProviderProtocols.GeminiInteractions, "https://generativelanguage.googleapis.com/v1beta/interactions", "gemini-helium"));

        Assert.Equal(
            "https://generativelanguage.googleapis.com/v1beta/interactions?alt=sse",
            ProviderProtocols.ResolveEndpointPreview(ProviderProtocols.GeminiInteractions, "https://generativelanguage.googleapis.com/v1beta/interactions?alt=sse", "gemini-helium"));

        // Auto-detection from explicit BaseUrl suffix
        Assert.Equal(
            ProviderProtocols.GeminiInteractions,
            ProviderProtocols.ResolveEffectiveProtocol(ProviderProtocols.Gemini, "https://generativelanguage.googleapis.com/v1beta/interactions"));
        Assert.Equal(
            ProviderProtocols.GeminiInteractions,
            ProviderProtocols.ResolveEffectiveProtocol(ProviderProtocols.Gemini, "https://generativelanguage.googleapis.com/v1beta/interactions?alt=sse"));
        Assert.Equal(
            ProviderProtocols.OpenAiResponses,
            ProviderProtocols.ResolveEffectiveProtocol(ProviderProtocols.OpenAi, "https://api.openai.com/v1/responses"));
        Assert.Equal(
            ProviderProtocols.Anthropic,
            ProviderProtocols.ResolveEffectiveProtocol(ProviderProtocols.OpenAi, "https://api.z.ai/api/anthropic"));
    }

    [Fact]
    public void AiProviderFactory_RespectsExplicitApiFormat_ForBothBuiltInAndCustomProviders()
    {
        var factory = new AiProviderFactory();

        // Built-in Gemini switched to Interactions stays on GeminiProvider; switched to OpenAI routes to OpenAiCompatibleProvider
        var geminiInteractions = AiProviderMetadata.CreateDefaultConfig(AiProviderType.Gemini);
        geminiInteractions.Protocol = ProviderProtocols.GeminiInteractions;
        Assert.IsType<GeminiProvider>(factory.GetProvider(geminiInteractions));

        var geminiViaOpenAiProxy = AiProviderMetadata.CreateDefaultConfig(AiProviderType.Gemini);
        geminiViaOpenAiProxy.Protocol = ProviderProtocols.OpenAi;
        Assert.IsType<OpenAiCompatibleProvider>(factory.GetProvider(geminiViaOpenAiProxy));

        // Built-in Zhipu & DeepSeek preserve specialized subclasses on OpenAI family, and switch to AnthropicProvider when Anthropic format is selected
        var zhipuOpenAi = AiProviderMetadata.CreateDefaultConfig(AiProviderType.Zhipu);
        Assert.IsType<ZhipuGlmProvider>(factory.GetProvider(zhipuOpenAi));

        var zhipuAnthropic = AiProviderMetadata.CreateDefaultConfig(AiProviderType.Zhipu);
        zhipuAnthropic.Protocol = ProviderProtocols.Anthropic;
        Assert.IsType<AnthropicProvider>(factory.GetProvider(zhipuAnthropic));

        var deepSeekOpenAi = AiProviderMetadata.CreateDefaultConfig(AiProviderType.DeepSeek);
        Assert.IsType<DeepSeekProvider>(factory.GetProvider(deepSeekOpenAi));

        var deepSeekAnthropic = AiProviderMetadata.CreateDefaultConfig(AiProviderType.DeepSeek);
        deepSeekAnthropic.Protocol = ProviderProtocols.Anthropic;
        Assert.IsType<AnthropicProvider>(factory.GetProvider(deepSeekAnthropic));

        // Custom provider with Gemini Interactions routes to GeminiProvider
        var customGemini = new ProviderConfig
        {
            ProviderId = "custom.my-google",
            DisplayName = "My Google Proxy",
            IsCustom = true,
            Protocol = ProviderProtocols.GeminiInteractions,
            BaseUrl = "https://generativelanguage.googleapis.com",
            DefaultModel = "gemini-helium",
        };
        Assert.IsType<GeminiProvider>(factory.GetProvider(customGemini));
    }

    [Fact]
    public async Task OpenAiCompatibleProvider_ExplicitResponsesProtocol_RoutesToResponsesWithoutUrlSuffix()
    {
        string? capturedUrl = null;
        string? capturedBody = null;
        using var client = CreateClient((req, ct) =>
        {
            capturedUrl = req.RequestUri?.ToString();
            capturedBody = req.Content?.ReadAsStringAsync(ct).GetAwaiter().GetResult();
            return CreateSseResponse(
                "event: response.output_text.delta\ndata: {\"type\":\"response.output_text.delta\",\"delta\":\"Responses OK\"}\n\n");
        });

        var provider = new OpenAiCompatibleProvider(_ => client);
        var config = AiProviderMetadata.CreateDefaultConfig(AiProviderType.OpenAI);
        config.Protocol = ProviderProtocols.OpenAiResponses;
        config.BaseUrl = "https://api.openai.com/v1";

        var reqModel = new AiChatRequest(
            Model: "gpt-6.2-sol",
            SystemPrompt: "Be concise.",
            Messages: [new AiChatMessage(ChatMessageRole.User, "Hi")],
            Temperature: null,
            MaxOutputTokens: 4096,
            ReasoningEffort: "high",
            IsReasoningEffortExplicit: true,
            ReasoningStrategy: ReasoningMappingStrategy.OpenAiEffort,
            SupportsTemperature: false);

        var chunks = new List<AiStreamChunk>();
        await foreach (var c in provider.StreamChatAsync(reqModel, config, "sk-test", GlobalChatSettings.Default, CancellationToken.None))
        {
            chunks.Add(c);
        }

        Assert.Equal("https://api.openai.com/v1/responses", capturedUrl);
        Assert.Equal("Responses OK", string.Concat(chunks.Where(c => c.Kind == AiChunkKind.Content).Select(c => c.Text)));

        using var doc = JsonDocument.Parse(capturedBody!);
        Assert.Equal("gpt-6.2-sol", doc.RootElement.GetProperty("model").GetString());
        Assert.Equal("Be concise.", doc.RootElement.GetProperty("instructions").GetString());
        Assert.Equal("high", doc.RootElement.GetProperty("reasoning").GetProperty("effort").GetString());
        Assert.Equal(4096, doc.RootElement.GetProperty("max_output_tokens").GetInt32());
        Assert.True(doc.RootElement.TryGetProperty("input", out _));
    }

    [Fact]
    public async Task GeminiProvider_InteractionsApi_SendsRevisionHeader_StreamsStepsThoughtsToolCallsAndUsage()
    {
        const string interactionsSse = """
            event: interaction.created
            data: {"event_type":"interaction.created","interaction":{"id":"int_001","status":"in_progress"}}

            event: step.start
            data: {"event_type":"step.start","index":0,"step":{"type":"thought"}}

            event: step.delta
            data: {"event_type":"step.delta","index":0,"delta":{"type":"thought_summary","content":{"type":"text","text":"先分析问题"}}}

            event: step.delta
            data: {"event_type":"step.delta","index":0,"delta":{"type":"thought_signature","signature":"SIG_INT_777"}}

            event: step.stop
            data: {"event_type":"step.stop","index":0}

            event: step.start
            data: {"event_type":"step.start","index":1,"step":{"type":"function_call","id":"call_w1","name":"web_search"}}

            event: step.delta
            data: {"event_type":"step.delta","index":1,"delta":{"type":"arguments","partial_arguments":"{\"query\":"}}

            event: step.delta
            data: {"event_type":"step.delta","index":1,"delta":{"type":"arguments","partial_arguments":"\"gemini helium\"}"}}

            event: step.stop
            data: {"event_type":"step.stop","index":1}

            event: step.start
            data: {"event_type":"step.start","index":2,"step":{"type":"model_output"}}

            event: step.delta
            data: {"event_type":"step.delta","index":2,"delta":{"type":"text","text":"AI 通过学习数据模式运行。"}}

            event: step.stop
            data: {"event_type":"step.stop","index":2}

            event: interaction.completed
            data: {"event_type":"interaction.completed","interaction":{"id":"int_001","status":"completed","usage":{"total_input_tokens":120,"total_output_tokens":45,"total_thought_tokens":300,"total_cached_tokens":20,"total_tokens":465}}}

            event: done
            data: [DONE]

            """;

        string? capturedUrl = null;
        string? capturedApiKey = null;
        string? capturedRevision = null;
        string? capturedBody = null;

        using var client = CreateClient((req, ct) =>
        {
            capturedUrl = req.RequestUri?.ToString();
            capturedApiKey = req.Headers.TryGetValues("x-goog-api-key", out var k) ? k.FirstOrDefault() : null;
            capturedRevision = req.Headers.TryGetValues("Api-Revision", out var rev) ? rev.FirstOrDefault() : null;
            capturedBody = req.Content?.ReadAsStringAsync(ct).GetAwaiter().GetResult();
            return CreateSseResponse(interactionsSse);
        });

        var provider = new GeminiProvider(_ => client);
        var config = AiProviderMetadata.CreateDefaultConfig(AiProviderType.Gemini);
        config.Protocol = ProviderProtocols.GeminiInteractions;
        config.BaseUrl = "https://generativelanguage.googleapis.com";

        var reqModel = new AiChatRequest(
            Model: "gemini-helium",
            SystemPrompt: "Answer concisely.",
            Messages: [new AiChatMessage(ChatMessageRole.User, "Explain how AI works in a few words")],
            Temperature: 0.6,
            MaxOutputTokens: 8192,
            ReasoningEffort: "high",
            IsReasoningEffortExplicit: true,
            ReasoningStrategy: ReasoningMappingStrategy.GeminiThinkingLevel,
            Tools: WebSearchAiToolExecutor.ToolDefinitions,
            SupportsTemperature: true);

        var chunks = new List<AiStreamChunk>();
        await foreach (var c in provider.StreamChatAsync(reqModel, config, "AIza-helium-key", GlobalChatSettings.Default, CancellationToken.None))
        {
            chunks.Add(c);
        }

        Assert.Equal("https://generativelanguage.googleapis.com/v1beta/interactions?alt=sse", capturedUrl);
        Assert.Equal("AIza-helium-key", capturedApiKey);
        Assert.Equal(GeminiProvider.InteractionsApiRevision, capturedRevision);

        using (var doc = JsonDocument.Parse(capturedBody!))
        {
            var root = doc.RootElement;
            Assert.Equal("gemini-helium", root.GetProperty("model").GetString());
            Assert.Equal("Explain how AI works in a few words", root.GetProperty("input").GetString());
            Assert.Equal("Answer concisely.", root.GetProperty("system_instruction").GetString());
            Assert.True(root.GetProperty("stream").GetBoolean());
            Assert.False(root.TryGetProperty("store", out _));

            var genCfg = root.GetProperty("generation_config");
            Assert.Equal(0.6, genCfg.GetProperty("temperature").GetDouble(), precision: 2);
            Assert.Equal(8192, genCfg.GetProperty("max_output_tokens").GetInt32());
            Assert.Equal("high", genCfg.GetProperty("thinking_level").GetString());
            Assert.Equal("auto", genCfg.GetProperty("thinking_summaries").GetString());

            var tools = root.GetProperty("tools");
            Assert.True(tools.GetArrayLength() > 0);
            Assert.Equal("function", tools[0].GetProperty("type").GetString());
        }

        Assert.Equal("先分析问题", string.Concat(chunks.Where(c => c.Kind == AiChunkKind.Reasoning).Select(c => c.Text)));
        Assert.Equal("AI 通过学习数据模式运行。", string.Concat(chunks.Where(c => c.Kind == AiChunkKind.Content).Select(c => c.Text)));

        var toolCall = Assert.Single(chunks, c => c.Kind == AiChunkKind.ToolCall);
        Assert.Equal("call_w1", toolCall.ToolCallId);
        Assert.Equal("web_search", toolCall.ToolName);
        Assert.Equal("""{"query":"gemini helium"}""", toolCall.ToolArgumentsJson);
        Assert.Equal("SIG_INT_777", toolCall.ThoughtSignature);

        var usage = Assert.Single(chunks, c => c.Kind == AiChunkKind.Usage);
        Assert.Equal(120, usage.InputTokens);
        Assert.Equal(345, usage.OutputTokens); // 45 + 300 thoughts
        Assert.Equal(300, usage.ThoughtsTokens);
        Assert.Equal(20, usage.CachedTokens);
    }

    [Fact]
    public async Task GeminiProvider_InteractionsApi_MultiTurnImagesTools_NonStreamingFallback_AndFetchModels()
    {
        // 1. Multi-turn stateless payload with image, thought signature, function_call, function_result + non-streaming JSON response
        const string nonStreamingJson = """
            {
              "id": "int_nonstream",
              "status": "completed",
              "steps": [
                {
                  "type": "thought",
                  "summary": [{ "type": "text", "text": "汇总工具结果" }],
                  "signature": "SIG_NS_1"
                },
                {
                  "type": "model_output",
                  "content": [{ "type": "text", "text": "北京今天晴，22°C。" }]
                }
              ],
              "usage": {
                "total_input_tokens": 200,
                "total_output_tokens": 500,
                "total_thought_tokens": 400,
                "total_tokens": 700
              }
            }
            """;

        string? capturedBody = null;
        string? capturedRevision = null;
        using var client = CreateClient((req, ct) =>
        {
            if (req.Method == HttpMethod.Get)
            {
                Assert.Equal("https://generativelanguage.googleapis.com/v1beta/models", req.RequestUri?.ToString());
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        """{"models":[{"name":"models/gemini-helium","displayName":"Gemini Helium","inputTokenLimit":1048576,"outputTokenLimit":65536,"supportedGenerationMethods":["generateContent"]}]}""",
                        Encoding.UTF8,
                        "application/json"),
                };
            }

            capturedRevision = req.Headers.TryGetValues("Api-Revision", out var rev) ? rev.FirstOrDefault() : null;
            capturedBody = req.Content?.ReadAsStringAsync(ct).GetAwaiter().GetResult();
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(nonStreamingJson, Encoding.UTF8, "application/json"),
            };
        });

        var provider = new GeminiProvider(_ => client);
        var config = AiProviderMetadata.CreateDefaultConfig(AiProviderType.Gemini);
        // Even with legacy protocol selected, pasting /v1beta/interactions auto-routes to Interactions API
        config.Protocol = ProviderProtocols.Gemini;
        config.BaseUrl = "https://generativelanguage.googleapis.com/v1beta/interactions";
        config.CustomHeaders["Api-Revision"] = "2026-08-01";

        var img = new ChatAttachment("pic.png", "image/png", IsImage: true, Base64Data: "iVBORw0KGgo=", SizeBytes: 128);
        var reqModel = new AiChatRequest(
            Model: "gemini-helium",
            SystemPrompt: null,
            Messages:
            [
                new AiChatMessage(ChatMessageRole.User, "看图并查天气", [img]),
                new AiChatMessage(
                    ChatMessageRole.Assistant,
                    string.Empty,
                    ToolCalls: [new AiToolCall("call_1", "web_search", """{"query":"北京天气"}""", "SIG_PREV")]),
                new AiChatMessage(ChatMessageRole.Tool, """{"temp":22}""", ToolCallId: "call_1", ToolName: "web_search"),
            ],
            Temperature: 0.5);

        var chunks = new List<AiStreamChunk>();
        await foreach (var c in provider.StreamChatAsync(reqModel, config, "AIza-test", GlobalChatSettings.Default, CancellationToken.None))
        {
            chunks.Add(c);
        }

        // Custom Api-Revision header overrides default
        Assert.Equal("2026-08-01", capturedRevision);

        using (var doc = JsonDocument.Parse(capturedBody!))
        {
            var input = doc.RootElement.GetProperty("input");
            Assert.Equal(JsonValueKind.Array, input.ValueKind);
            Assert.Equal("user_input", input[0].GetProperty("type").GetString());
            var userContent = input[0].GetProperty("content");
            Assert.Equal("text", userContent[0].GetProperty("type").GetString());
            Assert.Equal("image", userContent[1].GetProperty("type").GetString());
            Assert.Equal("image/png", userContent[1].GetProperty("mime_type").GetString());
            Assert.Equal("iVBORw0KGgo=", userContent[1].GetProperty("data").GetString());

            Assert.Equal("thought", input[1].GetProperty("type").GetString());
            Assert.Equal("SIG_PREV", input[1].GetProperty("signature").GetString());
            Assert.Equal("function_call", input[2].GetProperty("type").GetString());
            Assert.Equal("call_1", input[2].GetProperty("id").GetString());
            Assert.Equal("web_search", input[2].GetProperty("name").GetString());
            Assert.Equal("function_result", input[3].GetProperty("type").GetString());
            Assert.Equal("call_1", input[3].GetProperty("call_id").GetString());
        }

        Assert.Equal("汇总工具结果", string.Concat(chunks.Where(c => c.Kind == AiChunkKind.Reasoning).Select(c => c.Text)));
        Assert.Equal("北京今天晴，22°C。", string.Concat(chunks.Where(c => c.Kind == AiChunkKind.Content).Select(c => c.Text)));

        // Anti-double-counting: 200 + 500 == 700, so do NOT add 400 again
        var usage = Assert.Single(chunks, c => c.Kind == AiChunkKind.Usage);
        Assert.Equal(200, usage.InputTokens);
        Assert.Equal(500, usage.OutputTokens);
        Assert.Equal(400, usage.ThoughtsTokens);

        // FetchModels strips /interactions cleanly
        var fetchRes = await provider.FetchModelsAsync(config, "AIza-test", GlobalChatSettings.Default, CancellationToken.None);
        Assert.True(fetchRes.Success);
        Assert.Contains(fetchRes.Models, m => m.Id == "gemini-helium");
    }

    [Fact]
    public async Task GeminiProvider_InteractionsApi_FallsBackGracefullyOnUnsupportedThinkingTemperatureOrGenerationConfig()
    {
        var bodies = new List<string>();
        using var client = CreateClient((req, ct) =>
        {
            var body = req.Content!.ReadAsStringAsync(ct).GetAwaiter().GetResult();
            bodies.Add(body);
            if (bodies.Count == 1)
            {
                return new HttpResponseMessage(HttpStatusCode.BadRequest)
                {
                    Content = new StringContent("""[{"error":{"code":400,"message":"Parameter temperature is not supported for this model"}}]""", Encoding.UTF8, "application/json"),
                };
            }

            if (bodies.Count == 2)
            {
                return new HttpResponseMessage(HttpStatusCode.BadRequest)
                {
                    Content = new StringContent("""{"error":{"message":"Unknown field thinking_summaries"}}""", Encoding.UTF8, "application/json"),
                };
            }

            // Also verify JSON array stream response parsing (e.g. when a proxy returns application/json array of SSE events)
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """[{"event_type":"step.delta","index":0,"delta":{"type":"text","text":"降级成功"}}]""",
                    Encoding.UTF8,
                    "application/json"),
            };
        });

        var provider = new GeminiProvider(_ => client);
        var config = AiProviderMetadata.CreateDefaultConfig(AiProviderType.Gemini);
        config.Protocol = ProviderProtocols.GeminiInteractions;

        var reqModel = new AiChatRequest(
            Model: "gemini-helium",
            SystemPrompt: null,
            Messages: [new AiChatMessage(ChatMessageRole.User, "hi")],
            Temperature: 0.7,
            ReasoningEffort: "medium",
            IsReasoningEffortExplicit: true,
            ReasoningStrategy: ReasoningMappingStrategy.GeminiThinkingLevel,
            SupportsTemperature: true);

        var chunks = new List<AiStreamChunk>();
        await foreach (var c in provider.StreamChatAsync(reqModel, config, "AIza-key", GlobalChatSettings.Default, CancellationToken.None))
        {
            chunks.Add(c);
        }

        Assert.Equal(3, bodies.Count);
        Assert.Contains("\"temperature\"", bodies[0], StringComparison.Ordinal);
        Assert.DoesNotContain("\"temperature\"", bodies[1], StringComparison.Ordinal);
        Assert.Contains("thinking_summaries", bodies[1], StringComparison.Ordinal);
        Assert.DoesNotContain("thinking_summaries", bodies[2], StringComparison.Ordinal);
        Assert.Equal("降级成功", string.Concat(chunks.Where(c => c.Kind == AiChunkKind.Content).Select(c => c.Text)));
    }

    [Fact]
    public async Task GeminiProvider_InteractionsApi_TestConnectionAsync_UsesAltSseMinimalThinkingNoTemperature_AndUnwrapsArrayErrors()
    {
        string? capturedUrl = null;
        string? capturedBody = null;
        string? capturedRevision = null;
        using var okClient = CreateClient((req, ct) =>
        {
            capturedUrl = req.RequestUri?.ToString();
            capturedRevision = req.Headers.TryGetValues("Api-Revision", out var rev) ? rev.FirstOrDefault() : null;
            capturedBody = req.Content?.ReadAsStringAsync(ct).GetAwaiter().GetResult();
            // Test interaction.completed fallback when response arrives only in final interaction.steps
            return CreateSseResponse(
                """
                event: interaction.completed
                data: {"event_type":"interaction.completed","interaction":{"id":"int_ok","status":"completed","steps":[{"type":"model_output","content":[{"type":"text","text":"OK"}]}]}}

                """);
        });

        var provider = new GeminiProvider(_ => okClient);
        var config = AiProviderMetadata.CreateDefaultConfig(AiProviderType.Gemini);
        config.Protocol = ProviderProtocols.GeminiInteractions;
        config.DefaultModel = "gemini-helium";

        var okResult = await provider.TestConnectionAsync(config, "AIza-ok", GlobalChatSettings.Default, CancellationToken.None);
        Assert.True(okResult.Success, okResult.Message);
        Assert.Equal("https://generativelanguage.googleapis.com/v1beta/interactions?alt=sse", capturedUrl);
        Assert.Equal(GeminiProvider.InteractionsApiRevision, capturedRevision);

        using (var doc = JsonDocument.Parse(capturedBody!))
        {
            var genCfg = doc.RootElement.GetProperty("generation_config");
            Assert.False(genCfg.TryGetProperty("temperature", out _));
            Assert.Equal("minimal", genCfg.GetProperty("thinking_level").GetString());
            Assert.Equal(2048, genCfg.GetProperty("max_output_tokens").GetInt32());
        }

        // Verify Google's array-wrapped 400 error JSON produces clean error detail
        using var errClient = CreateClient((_, _) => new HttpResponseMessage(HttpStatusCode.BadRequest)
        {
            Content = new StringContent("""[{"error":{"code":400,"message":"Model gemini-invalid not found on interactions"}}]""", Encoding.UTF8, "application/json"),
        });
        var errProvider = new GeminiProvider(_ => errClient);
        var errResult = await errProvider.TestConnectionAsync(config, "AIza-ok", GlobalChatSettings.Default, CancellationToken.None, overrideModel: "gemini-invalid");
        Assert.False(errResult.Success);
        Assert.Contains("Model gemini-invalid not found on interactions", errResult.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void SqliteRepository_PersistsNewApiFormats_AndCatalogResolvesGeminiHelium()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"quickask_proto_{Guid.NewGuid():N}.db");
        using var repo = new SqliteChatRepository(dbPath);
        try
        {
            repo.Initialize();

            var gemCfg = repo.GetProviderConfig(AiProviderMetadata.GeminiId);
            gemCfg.Protocol = ProviderProtocols.GeminiInteractions;
            gemCfg.ProxyUrl = "127.0.0.1:7897";
            repo.SaveProviderConfig(gemCfg);

            var openAiCfg = repo.GetProviderConfig(AiProviderMetadata.OpenAiId);
            openAiCfg.Protocol = ProviderProtocols.OpenAiResponses;
            openAiCfg.ProxyUrl = "direct";
            repo.SaveProviderConfig(openAiCfg);

            var reloadedGem = repo.GetProviderConfig(AiProviderMetadata.GeminiId);
            var reloadedOpenAi = repo.GetProviderConfig(AiProviderMetadata.OpenAiId);
            Assert.Equal(ProviderProtocols.GeminiInteractions, reloadedGem.Protocol);
            Assert.Equal("127.0.0.1:7897", reloadedGem.ProxyUrl);
            Assert.Equal(ProviderProtocols.OpenAiResponses, reloadedOpenAi.Protocol);
            Assert.Equal("direct", reloadedOpenAi.ProxyUrl);

            // Embedded catalog resolves gemini-helium with full metadata and gemini_thinking_level
            var resolved = ModelCatalogService.Default.ResolveModel(reloadedGem, "gemini-helium");
            Assert.Equal("Gemini Helium", resolved.DisplayName.Value);
            Assert.Equal(1_048_576, resolved.ContextWindowTokens.Value);
            Assert.Equal(65_536, resolved.MaxOutputTokens.Value);
            Assert.True(resolved.SupportsVision.Value);
            Assert.True(resolved.SupportsReasoning.Value);
            Assert.True(resolved.SupportsToolCalling.Value);
            Assert.Equal(ReasoningMappingStrategy.GeminiThinkingLevel, resolved.ReasoningStrategy);
            Assert.Contains("minimal", resolved.SupportedReasoningLevels);
            Assert.Contains("xhigh", resolved.SupportedReasoningLevels);
            Assert.NotNull(resolved.Pricing.Value);
            Assert.Equal(1.5, resolved.Pricing.Value!.InputPricePerMillionUsd);

            // Brand resolution for gemini_interactions custom provider
            var customGem = new ProviderConfig
            {
                ProviderId = "custom.proxy",
                DisplayName = "My Proxy",
                IsCustom = true,
                BaseUrl = "https://proxy.example.com",
                Protocol = ProviderProtocols.GeminiInteractions,
            };
            Assert.Equal(BrandIconKey.Gemini, ModelBrandResolver.ResolveProviderBrandKey(customGem));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            foreach (var p in new[] { dbPath, dbPath + "-wal", dbPath + "-shm" })
            {
                try
                {
                    if (File.Exists(p))
                    {
                        File.Delete(p);
                    }
                }
                catch
                {
                }
            }
        }
    }

    [Fact]
    public void NetworkProxyResolver_NormalizesHostPort_HandlesPrecedence_ParsesWindowsProxyString_AndRedactsCredentials()
    {
        // Auto-prepends http:// for bare host:port including localhost:7897 (never misparsed as scheme "localhost")
        Assert.True(NetworkProxyResolver.TryNormalizeProxyInput("127.0.0.1:7890", out var fd1, out var u1));
        Assert.False(fd1);
        Assert.Equal("http://127.0.0.1:7890/", u1!.AbsoluteUri);

        Assert.True(NetworkProxyResolver.TryNormalizeProxyInput("localhost:7897", out var fd2, out var u2));
        Assert.False(fd2);
        Assert.Equal("http", u2!.Scheme);
        Assert.Equal("localhost", u2.Host);
        Assert.Equal(7897, u2.Port);

        Assert.True(NetworkProxyResolver.TryNormalizeProxyInput("socks5://127.0.0.1:7891", out var fd3, out var u3));
        Assert.False(fd3);
        Assert.Equal("socks5", u3!.Scheme);
        Assert.Equal(7891, u3.Port);

        Assert.True(NetworkProxyResolver.TryNormalizeProxyInput("direct", out var fd4, out var u4));
        Assert.True(fd4);
        Assert.Null(u4);

        Assert.False(NetworkProxyResolver.TryNormalizeProxyInput("ftp://127.0.0.1:21", out _, out _));
        Assert.False(NetworkProxyResolver.TryNormalizeProxyInput("not a valid proxy", out _, out _));

        // Windows registry ProxyServer formats
        var single = NetworkProxyResolver.ParseWindowsProxyServerString("127.0.0.1:7897", preferHttps: true);
        Assert.Equal("http://127.0.0.1:7897/", single!.AbsoluteUri);

        var keyed = NetworkProxyResolver.ParseWindowsProxyServerString("http=127.0.0.1:7890;https=127.0.0.1:7891", preferHttps: true);
        Assert.Equal("http://127.0.0.1:7891/", keyed!.AbsoluteUri);

        var socksOnly = NetworkProxyResolver.ParseWindowsProxyServerString("socks=127.0.0.1:1080", preferHttps: true);
        Assert.Equal("socks5://127.0.0.1:1080/", socksOnly!.AbsoluteUri);

        // Precedence: per-provider proxy > per-provider direct > global proxy; loopback target always direct
        var targetGoogle = new Uri("https://generativelanguage.googleapis.com/v1beta/interactions");
        var provOverride = NetworkProxyResolver.ResolveEffectiveProxy("http://user:secret@127.0.0.1:7897", "http://127.0.0.1:7890", targetGoogle);
        Assert.Equal(ProxyResolutionMode.ProviderProxy, provOverride.Mode);
        Assert.Contains("http://127.0.0.1:7897", provOverride.DisplayLabel, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", provOverride.DisplayLabel, StringComparison.Ordinal);

        var provDirect = NetworkProxyResolver.ResolveEffectiveProxy("direct", "http://127.0.0.1:7890", targetGoogle);
        Assert.Equal(ProxyResolutionMode.ForceDirect, provDirect.Mode);
        Assert.Null(provDirect.ProxyUri);

        var localTarget = new Uri("http://127.0.0.1:11434/v1");
        var localInfo = NetworkProxyResolver.ResolveEffectiveProxy("http://127.0.0.1:7897", "http://127.0.0.1:7890", localTarget);
        Assert.Equal(ProxyResolutionMode.Direct, localInfo.Mode);
        Assert.Null(localInfo.ProxyUri);

        // HttpClient pooling respects per-provider proxy override and force-direct
        var globalSettings = GlobalChatSettings.Default with { HttpProxy = "http://127.0.0.1:7890" };
        var gemCfg = AiProviderMetadata.CreateDefaultConfig(AiProviderType.Gemini);
        gemCfg.ProxyUrl = "127.0.0.1:7897";
        var dsCfg = AiProviderMetadata.CreateDefaultConfig(AiProviderType.DeepSeek);
        dsCfg.ProxyUrl = "direct";
        var cGlobal = AiProviderBase.GetPooledHttpClient(globalSettings);
        var cGem = AiProviderBase.GetPooledHttpClient(globalSettings, gemCfg);
        var cDs = AiProviderBase.GetPooledHttpClient(globalSettings, dsCfg);
        Assert.NotSame(cGlobal, cGem);
        Assert.NotSame(cGlobal, cDs);
        Assert.NotSame(cGem, cDs);
    }

    [Fact]
    public async Task TestConnectionAsync_InternalTimeoutReportsTimeoutWithProxyDiagnostics_NotCanceled()
    {
        using var _ = AppLocalization.BeginScope(AppLanguage.ZhCn);
        using var hangingClient = new HttpClient(new DelayHandler(TimeSpan.FromSeconds(5)));
        var provider = new GeminiProvider(_ => hangingClient)
        {
            ConnectTimeoutOverride = TimeSpan.FromMilliseconds(150),
            StreamIdleTimeoutOverride = TimeSpan.FromMilliseconds(150),
        };
        var config = AiProviderMetadata.CreateDefaultConfig(AiProviderType.Gemini);
        config.Protocol = ProviderProtocols.GeminiInteractions;
        config.ProxyUrl = "direct";

        using var outerCts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var result = await provider.TestConnectionAsync(config, "AIza-test", GlobalChatSettings.Default, outerCts.Token);

        Assert.False(result.Success);
        Assert.Contains("超时", result.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("已取消", result.Message, StringComparison.Ordinal);
        Assert.Contains("强制直连", result.Message, StringComparison.Ordinal);
        Assert.Contains("generativelanguage.googleapis.com/v1beta/interactions?alt=sse", result.Message, StringComparison.Ordinal);
    }

    private static HttpClient CreateClient(Func<HttpRequestMessage, CancellationToken, HttpResponseMessage> responder) =>
        new(new StubHandler(responder));

    private static HttpResponseMessage CreateSseResponse(string sseText) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(sseText, Encoding.UTF8, "text/event-stream"),
        };

    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request, cancellationToken));
    }

    private sealed class DelayHandler(TimeSpan delay) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }
}

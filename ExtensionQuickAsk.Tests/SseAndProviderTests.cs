using System.Net;
using System.Text;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Providers;
using Xunit;

namespace ExtensionQuickAsk.Tests;

public sealed class SseAndProviderTests
{
    [Fact]
    public async Task OpenAiChatCompletions_ParsesStreamChunksCorrectly()
    {
        var ssePayload = """
            data: {"choices":[{"delta":{"content":"你好"}}]}

            data: {"choices":[{"delta":{"content":"，世界！"}}]}

            data: [DONE]

            """;

        string? capturedAuth = null;
        string? capturedUrl = null;
        using var client = CreateMockClient((req, _) =>
        {
            capturedAuth = req.Headers.Authorization?.ToString();
            capturedUrl = req.RequestUri?.ToString();
            return CreateSseResponse(ssePayload);
        });

        var provider = new OpenAiCompatibleProvider(_ => client);
        var config = AiProviderMetadata.CreateDefaultConfig(AiProviderType.OpenAI);
        var reqModel = new AiChatRequest("gpt-4.1-mini", "Be concise", [new AiChatMessage("user", "hi")], 0.7);

        var chunks = new List<AiStreamChunk>();
        await foreach (var c in provider.StreamChatAsync(reqModel, config, "sk-test-123", GlobalChatSettings.Default, CancellationToken.None))
        {
            chunks.Add(c);
        }

        Assert.Equal("Bearer sk-test-123", capturedAuth);
        Assert.Equal("https://api.openai.com/v1/chat/completions", capturedUrl);
        Assert.Equal("你好，世界！", string.Concat(chunks.Where(c => c.Kind == AiChunkKind.Content).Select(c => c.Text)));
    }

    [Fact]
    public async Task OpenAiResponsesApi_ParsesReasoningAndOutputText()
    {
        var ssePayload = """
            event: response.reasoning_summary_text.delta
            data: {"type":"response.reasoning_summary_text.delta","delta":"先分析问题"}

            event: response.output_text.delta
            data: {"type":"response.output_text.delta","delta":"最终答案是 42"}

            """;

        using var client = CreateMockClient((_, _) => CreateSseResponse(ssePayload));
        var provider = new OpenAiCompatibleProvider(_ => client);
        var config = AiProviderMetadata.CreateDefaultConfig(AiProviderType.OpenAI);
        config.BaseUrl = "https://api.openai.com/v1/responses";
        var reqModel = new AiChatRequest("gpt-4.1", null, [new AiChatMessage("user", "test")], 0.5);

        var chunks = new List<AiStreamChunk>();
        await foreach (var c in provider.StreamChatAsync(reqModel, config, "sk-resp", GlobalChatSettings.Default, CancellationToken.None))
        {
            chunks.Add(c);
        }

        Assert.Contains(chunks, c => c.Kind == AiChunkKind.Reasoning && c.Text == "先分析问题");
        Assert.Contains(chunks, c => c.Kind == AiChunkKind.Content && c.Text == "最终答案是 42");
    }

    [Fact]
    public async Task AnthropicProvider_SendsNativeHeaders_AndParsesThinkingAndText()
    {
        var ssePayload = """
            event: content_block_delta
            data: {"type":"content_block_delta","delta":{"type":"thinking_delta","thinking":"思考步骤1"}}

            event: content_block_delta
            data: {"type":"content_block_delta","delta":{"type":"text_delta","text":"Claude 回复"}}

            event: message_stop
            data: {"type":"message_stop"}

            """;

        string? apiKeyHeader = null;
        string? versionHeader = null;
        string? bodySent = null;
        using var client = CreateMockClient((req, ct) =>
        {
            apiKeyHeader = req.Headers.TryGetValues("x-api-key", out var v1) ? v1.FirstOrDefault() : null;
            versionHeader = req.Headers.TryGetValues("anthropic-version", out var v2) ? v2.FirstOrDefault() : null;
            bodySent = req.Content?.ReadAsStringAsync(ct).GetAwaiter().GetResult();
            return CreateSseResponse(ssePayload);
        });

        var provider = new AnthropicProvider(_ => client);
        var config = AiProviderMetadata.CreateDefaultConfig(AiProviderType.Anthropic);
        var reqModel = new AiChatRequest("claude-sonnet-4-6", "You are helpful.", [new AiChatMessage("user", "hello")], 0.6);

        var chunks = new List<AiStreamChunk>();
        await foreach (var c in provider.StreamChatAsync(reqModel, config, "sk-ant-key", GlobalChatSettings.Default, CancellationToken.None))
        {
            chunks.Add(c);
        }

        Assert.Equal("sk-ant-key", apiKeyHeader);
        Assert.Equal(AnthropicProvider.AnthropicApiVersion, versionHeader);
        Assert.Contains("\"system\":[{\"type\":\"text\",\"text\":\"You are helpful.\",\"cache_control\":{\"type\":\"ephemeral\"}}]", bodySent, StringComparison.Ordinal);
        Assert.Equal("思考步骤1", string.Concat(chunks.Where(c => c.Kind == AiChunkKind.Reasoning).Select(c => c.Text)));
        Assert.Equal("Claude 回复", string.Concat(chunks.Where(c => c.Kind == AiChunkKind.Content).Select(c => c.Text)));
    }

    [Fact]
    public async Task DeepSeekReasoner_ParsesReasoningContentAndAnswer_AndOmitsTemperature()
    {
        var ssePayload = """
            data: {"choices":[{"delta":{"reasoning_content":"推理链 A -> "}}]}

            data: {"choices":[{"delta":{"reasoning_content":"B"}}]}

            data: {"choices":[{"delta":{"content":"最终结论"}}]}

            data: [DONE]

            """;

        string? bodySent = null;
        using var client = CreateMockClient((req, ct) =>
        {
            bodySent = req.Content?.ReadAsStringAsync(ct).GetAwaiter().GetResult();
            return CreateSseResponse(ssePayload);
        });

        var provider = new DeepSeekProvider(_ => client);
        var config = AiProviderMetadata.CreateDefaultConfig(AiProviderType.DeepSeek);
        var reqModel = new AiChatRequest("deepseek-reasoner", null, [new AiChatMessage("user", "1+1?")], 0.7);

        var chunks = new List<AiStreamChunk>();
        await foreach (var c in provider.StreamChatAsync(reqModel, config, "sk-ds-key", GlobalChatSettings.Default, CancellationToken.None))
        {
            chunks.Add(c);
        }

        Assert.DoesNotContain("\"temperature\"", bodySent ?? string.Empty, StringComparison.Ordinal);
        Assert.Equal("推理链 A -> B", string.Concat(chunks.Where(c => c.Kind == AiChunkKind.Reasoning).Select(c => c.Text)));
        Assert.Equal("最终结论", string.Concat(chunks.Where(c => c.Kind == AiChunkKind.Content).Select(c => c.Text)));
    }

    [Fact]
    public async Task GeminiProvider_UsesHeaderAuth_AndParsesThoughtAndTextParts()
    {
        var ssePayload = """
            data: {"candidates":[{"content":{"parts":[{"text":"内部思考","thought":true}]}}]}

            data: {"candidates":[{"content":{"parts":[{"text":"Gemini 正文回复"}]}}]}

            """;

        string? googKeyHeader = null;
        string? url = null;
        using var client = CreateMockClient((req, _) =>
        {
            googKeyHeader = req.Headers.TryGetValues("x-goog-api-key", out var vals) ? vals.FirstOrDefault() : null;
            url = req.RequestUri?.ToString();
            return CreateSseResponse(ssePayload);
        });

        var provider = new GeminiProvider(_ => client);
        var config = AiProviderMetadata.CreateDefaultConfig(AiProviderType.Gemini);
        var reqModel = new AiChatRequest("gemini-2.5-flash", "sys", [new AiChatMessage("user", "hi")], 0.5);

        var chunks = new List<AiStreamChunk>();
        await foreach (var c in provider.StreamChatAsync(reqModel, config, "AIza-secret", GlobalChatSettings.Default, CancellationToken.None))
        {
            chunks.Add(c);
        }

        Assert.Equal("AIza-secret", googKeyHeader);
        Assert.DoesNotContain("AIza-secret", url ?? string.Empty, StringComparison.Ordinal);
        Assert.Contains(":streamGenerateContent?alt=sse", url, StringComparison.Ordinal);
        Assert.Equal("内部思考", string.Concat(chunks.Where(c => c.Kind == AiChunkKind.Reasoning).Select(c => c.Text)));
        Assert.Equal("Gemini 正文回复", string.Concat(chunks.Where(c => c.Kind == AiChunkKind.Content).Select(c => c.Text)));
    }

    [Fact]
    public async Task ZhipuGlmProvider_ParsesGlmStreamAndReasoning()
    {
        var ssePayload = """
            data: {"choices":[{"delta":{"reasoning_content":"GLM思考"}}]}

            data: {"choices":[{"delta":{"content":"智谱回复内容"}}]}

            data: [DONE]

            """;

        using var client = CreateMockClient((_, _) => CreateSseResponse(ssePayload));
        var provider = new ZhipuGlmProvider(_ => client);
        var config = AiProviderMetadata.CreateDefaultConfig(AiProviderType.Zhipu);
        var reqModel = new AiChatRequest("glm-4.5-flash", null, [new AiChatMessage("user", "你好")], 0.7);

        var chunks = new List<AiStreamChunk>();
        await foreach (var c in provider.StreamChatAsync(reqModel, config, "zhipu-key", GlobalChatSettings.Default, CancellationToken.None))
        {
            chunks.Add(c);
        }

        Assert.Equal("GLM思考", string.Concat(chunks.Where(c => c.Kind == AiChunkKind.Reasoning).Select(c => c.Text)));
        Assert.Equal("智谱回复内容", string.Concat(chunks.Where(c => c.Kind == AiChunkKind.Content).Select(c => c.Text)));
    }

    [Fact]
    public async Task ZhipuGlmProvider_WithAnthropicBaseUrl_AutoRoutesToAnthropicMessagesProtocol()
    {
        var ssePayload = """
            event: content_block_delta
            data: {"type":"content_block_delta","delta":{"type":"thinking_delta","thinking":"索引分类梳理"}}

            event: content_block_delta
            data: {"type":"content_block_delta","delta":{"type":"text_delta","text":"MySQL 索引主要分为 B+Tree、Hash、Full-Text 等。"}}

            event: message_stop
            data: {"type":"message_stop"}

            """;

        string? capturedUrl = null;
        string? capturedApiKey = null;
        using var client = CreateMockClient((req, _) =>
        {
            capturedUrl = req.RequestUri?.ToString();
            capturedApiKey = req.Headers.TryGetValues("x-api-key", out var vals) ? vals.FirstOrDefault() : null;
            return CreateSseResponse(ssePayload);
        });

        var provider = new ZhipuGlmProvider(_ => client);
        var config = AiProviderMetadata.CreateDefaultConfig(AiProviderType.Zhipu);
        config.BaseUrl = "https://api.z.ai/api/anthropic";
        config.DefaultModel = "GLM-5.3-Flash";
        var reqModel = new AiChatRequest("GLM-5.3-Flash", null, [new AiChatMessage("user", "mysql的索引分为哪几类")], 0.7);

        var chunks = new List<AiStreamChunk>();
        await foreach (var c in provider.StreamChatAsync(reqModel, config, "zai-key", GlobalChatSettings.Default, CancellationToken.None))
        {
            chunks.Add(c);
        }

        Assert.Equal("https://api.z.ai/api/anthropic/v1/messages", capturedUrl);
        Assert.Equal("zai-key", capturedApiKey);
        Assert.Equal("索引分类梳理", string.Concat(chunks.Where(c => c.Kind == AiChunkKind.Reasoning).Select(c => c.Text)));
        Assert.Equal("MySQL 索引主要分为 B+Tree、Hash、Full-Text 等。", string.Concat(chunks.Where(c => c.Kind == AiChunkKind.Content).Select(c => c.Text)));
    }

    [Fact]
    public async Task OpenAiProvider_NonStreamingJsonFallback_ExtractsContentAndEmptyReturnsFailureOnTest()
    {
        using var _ = AppLocalization.BeginScope(AppLanguage.ZhCn);
        using var jsonClient = CreateMockClient((_, _) => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"choices":[{"message":{"role":"assistant","content":"非流式兜底回复"}}]}""", Encoding.UTF8, "application/json"),
        });

        var provider = new OpenAiCompatibleProvider(_ => jsonClient);
        var config = AiProviderMetadata.CreateDefaultConfig(AiProviderType.OpenAI);
        var reqModel = new AiChatRequest("gpt-4.1-mini", null, [new AiChatMessage("user", "hi")], 0.7);

        var chunks = new List<AiStreamChunk>();
        await foreach (var c in provider.StreamChatAsync(reqModel, config, "sk-ok", GlobalChatSettings.Default, CancellationToken.None))
        {
            chunks.Add(c);
        }

        Assert.Equal("非流式兜底回复", string.Concat(chunks.Select(c => c.Text)));

        // Empty HTTP 200 must fail connectivity test instead of silently succeeding
        using var emptyClient = CreateMockClient((_, _) => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(string.Empty, Encoding.UTF8, "text/plain"),
        });
        var emptyProvider = new OpenAiCompatibleProvider(_ => emptyClient);
        var testRes = await emptyProvider.TestConnectionAsync(config, "sk-ok", GlobalChatSettings.Default, CancellationToken.None);
        Assert.False(testRes.Success);
        Assert.Contains("未解析到任何有效回复内容", testRes.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FetchModelsAsync_AndMultimodalImagePayload_AndMermaidRenderer_WorkCorrectly()
    {
        using var _ = AppLocalization.BeginScope(AppLanguage.ZhCn);
        // 1. Fetch models + merge preserving toggle state
        using var modelsClient = CreateMockClient((req, _) =>
        {
            if (req.Method == HttpMethod.Get && req.RequestUri!.AbsolutePath.EndsWith("/models", StringComparison.OrdinalIgnoreCase))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"data":[{"id":"GLM-5.4","context_length":500000},{"id":"GLM-5.3-Flash","context_length":200000}]}""", Encoding.UTF8, "application/json"),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var zhipu = new ZhipuGlmProvider(_ => modelsClient);
        var cfg = AiProviderMetadata.CreateDefaultConfig(AiProviderType.Zhipu);
        cfg.Models = [new AiModelInfo { Id = "GLM-5.4", ContextWindowTokens = 500_000, SupportsVision = true, Enabled = false }];
        var fetchRes = await zhipu.FetchModelsAsync(cfg, "zai-key", GlobalChatSettings.Default, CancellationToken.None);
        Assert.True(fetchRes.Success);
        Assert.Equal(2, fetchRes.Models.Count);

        cfg.MergeFetchedModels(fetchRes.Models);
        var glm54 = cfg.Models.Single(m => m.Id == "GLM-5.4");
        Assert.Equal("500K", glm54.FormatContextBadge());
        Assert.True(glm54.SupportsVision);
        Assert.False(glm54.Enabled); // preserved user disabled state

        // 2. Multimodal image payload for Anthropic-compatible endpoint
        string? sentJson = null;
        using var visionClient = CreateMockClient((req, ct) =>
        {
            sentJson = req.Content?.ReadAsStringAsync(ct).GetAwaiter().GetResult();
            return CreateSseResponse("event: content_block_delta\ndata: {\"type\":\"content_block_delta\",\"delta\":{\"type\":\"text_delta\",\"text\":\"看到图片\"}}\n\n");
        });

        var visionProvider = new AnthropicProvider(_ => visionClient);
        var imgAtt = new ChatAttachment("photo_01.jpg", "image/jpeg", IsImage: true, Base64Data: "AAAA", SizeBytes: 4);
        var reqModel = new AiChatRequest("claude-sonnet-4-6", null, [new AiChatMessage("user", "描述图片", [imgAtt])], 0.5);
        var chunks = new List<AiStreamChunk>();
        await foreach (var c in visionProvider.StreamChatAsync(reqModel, AiProviderMetadata.CreateDefaultConfig(AiProviderType.Anthropic), "sk-ant", GlobalChatSettings.Default, CancellationToken.None))
        {
            chunks.Add(c);
        }

        Assert.Contains("\"type\":\"image\"", sentJson ?? string.Empty, StringComparison.Ordinal);
        Assert.Contains("\"media_type\":\"image/jpeg\"", sentJson ?? string.Empty, StringComparison.Ordinal);
        Assert.Equal("看到图片", string.Concat(chunks.Select(c => c.Text)));

        // 3. Mermaid renderer caching + Markdown transform
        var fakePng = new byte[120];
        fakePng[0] = 0x89;
        fakePng[1] = 0x50;
        fakePng[2] = 0x4E;
        fakePng[3] = 0x47;
        using var mermaidHttp = CreateMockClient((_, _) => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(fakePng),
        });
        var tempCacheDir = Path.Combine(Path.GetTempPath(), $"quickask_mmd_{Guid.NewGuid():N}");
        try
        {
            var onlineMermaidSettings = GlobalChatSettings.Default with { MermaidRenderMode = MermaidRenderMode.OnlineOnly };
            var renderer = new ExtensionQuickAsk.Core.Services.MermaidDiagramRenderer(tempCacheDir, _ => mermaidHttp);
            var entry = await renderer.RenderAndCacheAsync("graph TD\n  A[开始] --> B[结束]", onlineMermaidSettings);
            Assert.Equal(ExtensionQuickAsk.Core.Services.MermaidRenderState.Ready, entry.State);
            Assert.True(File.Exists(entry.ImageFilePath));

            var md = "架构如下：\n```mermaid\ngraph TD\n  A[开始] --> B[结束]\n```";
            var transformed = ExtensionQuickAsk.Core.Services.MarkdownConversationFormatter.TransformMermaidBlocks(
                md,
                code => renderer.GetOrQueueRender(code, onlineMermaidSettings));
            Assert.Contains("![Mermaid 图表](file:///", transformed, StringComparison.Ordinal);
            Assert.Contains("--x-cmdpal-fit=fit", transformed, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(tempCacheDir))
            {
                Directory.Delete(tempCacheDir, recursive: true);
            }
        }
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "401")]
    [InlineData(HttpStatusCode.TooManyRequests, "429")]
    [InlineData(HttpStatusCode.NotFound, "404")]
    public async Task TestConnectionAsync_MapsHttpErrorsToClearChineseMessages(HttpStatusCode code, string expectedCodeText)
    {
        using var client = CreateMockClient((_, _) => new HttpResponseMessage(code)
        {
            Content = new StringContent("""{"error":{"message":"upstream error"}}""", Encoding.UTF8, "application/json"),
        });

        var provider = new OpenAiCompatibleProvider(_ => client);
        var config = AiProviderMetadata.CreateDefaultConfig(AiProviderType.OpenAI);

        var result = await provider.TestConnectionAsync(config, "sk-bad", GlobalChatSettings.Default, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal((int)code, result.HttpStatusCode);
        Assert.Contains(expectedCodeText, result.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("sk-bad", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StreamChatAsync_SupportsMidStreamCancellation()
    {
        using var cts = new CancellationTokenSource();
        var slowStream = new SlowChunkStream(
            [
                "data: {\"choices\":[{\"delta\":{\"content\":\"第一段\"}}]}\n\n",
                "data: {\"choices\":[{\"delta\":{\"content\":\"第二段\"}}]}\n\n",
                "data: {\"choices\":[{\"delta\":{\"content\":\"第三段\"}}]}\n\n",
            ],
            delayMs: 20);

        using var client = CreateMockClient((_, _) => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StreamContent(slowStream),
        });

        var provider = new OpenAiCompatibleProvider(_ => client);
        var config = AiProviderMetadata.CreateDefaultConfig(AiProviderType.OpenAI);
        var reqModel = new AiChatRequest("gpt-4.1-mini", null, [new AiChatMessage("user", "hi")], 0.7);

        var received = new StringBuilder();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var c in provider.StreamChatAsync(reqModel, config, "sk-test", GlobalChatSettings.Default, cts.Token))
            {
                received.Append(c.Text);
                cts.Cancel();
            }
        });

        Assert.Equal("第一段", received.ToString());
    }

    [Fact]
    public void HttpClientPool_ReusesInstanceForSameProxy_AndSeparatesDifferentProxies()
    {
        var s1 = GlobalChatSettings.Default with { HttpProxy = string.Empty };
        var s2 = GlobalChatSettings.Default with { HttpProxy = "   " };
        var s3 = GlobalChatSettings.Default with { HttpProxy = "http://127.0.0.1:7890" };
        var s4 = GlobalChatSettings.Default with { HttpProxy = "http://127.0.0.1:7890" };
        var s5 = GlobalChatSettings.Default with { HttpProxy = "http://127.0.0.1:10808" };

        Assert.Same(AiProviderBase.GetPooledHttpClient(s1), AiProviderBase.GetPooledHttpClient(s2));
        Assert.Same(AiProviderBase.GetPooledHttpClient(s3), AiProviderBase.GetPooledHttpClient(s4));
        Assert.NotSame(AiProviderBase.GetPooledHttpClient(s1), AiProviderBase.GetPooledHttpClient(s3));
        Assert.NotSame(AiProviderBase.GetPooledHttpClient(s3), AiProviderBase.GetPooledHttpClient(s5));
    }

    [Fact]
    public async Task Transient429_BeforeFirstToken_RetriesOnceAndSucceeds()
    {
        var attempts = 0;
        using var client = CreateMockClient((_, _) =>
        {
            attempts++;
            if (attempts == 1)
            {
                var resp429 = new HttpResponseMessage(HttpStatusCode.TooManyRequests)
                {
                    Content = new StringContent("""{"error":{"message":"rate limited"}}""", Encoding.UTF8, "application/json"),
                };
                resp429.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.Zero);
                return resp429;
            }

            return CreateSseResponse("data: {\"choices\":[{\"delta\":{\"content\":\"重试后成功\"}}]}\n\ndata: [DONE]\n\n");
        });

        var provider = new OpenAiCompatibleProvider(_ => client);
        var config = AiProviderMetadata.CreateDefaultConfig(AiProviderType.OpenAI);
        var reqModel = new AiChatRequest("gpt-4.1-mini", null, [new AiChatMessage("user", "hi")], 0.5);

        var chunks = new List<AiStreamChunk>();
        await foreach (var c in provider.StreamChatAsync(reqModel, config, "sk-retry", GlobalChatSettings.Default, CancellationToken.None))
        {
            chunks.Add(c);
        }

        Assert.Equal(2, attempts);
        Assert.Equal("重试后成功", string.Concat(chunks.Where(c => c.Kind == AiChunkKind.Content).Select(c => c.Text)));
    }

    [Fact]
    public async Task OpenAiProvider_SendsIncludeUsage_ParsesUsage_AndFallsBackWhenGatewayRejectsStreamOptions()
    {
        // 1. Standard Chat Completions SSE usage chunk
        var sseWithUsage = """
            data: {"choices":[{"delta":{"content":"回答"}}]}

            data: {"choices":[],"usage":{"prompt_tokens":420,"completion_tokens":88,"prompt_tokens_details":{"cached_tokens":120}}}

            data: [DONE]

            """;

        string? firstBody = null;
        using var usageClient = CreateMockClient((req, ct) =>
        {
            firstBody = req.Content?.ReadAsStringAsync(ct).GetAwaiter().GetResult();
            return CreateSseResponse(sseWithUsage);
        });

        var provider = new OpenAiCompatibleProvider(_ => usageClient);
        var config = AiProviderMetadata.CreateDefaultConfig(AiProviderType.OpenAI);
        var reqModel = new AiChatRequest("gpt-4.1-mini", null, [new AiChatMessage("user", "hi")], 0.5);

        var chunks = new List<AiStreamChunk>();
        await foreach (var c in provider.StreamChatAsync(reqModel, config, "sk-usage", GlobalChatSettings.Default, CancellationToken.None))
        {
            chunks.Add(c);
        }

        Assert.Contains("\"include_usage\":true", firstBody ?? string.Empty, StringComparison.Ordinal);
        var usageChunk = Assert.Single(chunks, c => c.Kind == AiChunkKind.Usage);
        Assert.Equal(420, usageChunk.InputTokens);
        Assert.Equal(88, usageChunk.OutputTokens);
        Assert.Equal(120, usageChunk.CachedTokens);

        // 2. Gateway returning HTTP 400 for stream_options automatically falls back without stream_options
        var bodies = new List<string>();
        using var fallbackClient = CreateMockClient((req, ct) =>
        {
            var body = req.Content?.ReadAsStringAsync(ct).GetAwaiter().GetResult() ?? string.Empty;
            bodies.Add(body);
            if (body.Contains("stream_options", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.BadRequest)
                {
                    Content = new StringContent("""{"error":{"message":"Unknown field stream_options"}}""", Encoding.UTF8, "application/json"),
                };
            }

            return CreateSseResponse("data: {\"choices\":[{\"delta\":{\"content\":\"降级成功\"}}]}\n\ndata: [DONE]\n\n");
        });

        var fallbackProvider = new OpenAiCompatibleProvider(_ => fallbackClient);
        var fallbackChunks = new List<AiStreamChunk>();
        await foreach (var c in fallbackProvider.StreamChatAsync(reqModel, config, "sk-fb", GlobalChatSettings.Default, CancellationToken.None))
        {
            fallbackChunks.Add(c);
        }

        Assert.Equal(2, bodies.Count);
        Assert.Contains("stream_options", bodies[0], StringComparison.Ordinal);
        Assert.DoesNotContain("stream_options", bodies[1], StringComparison.Ordinal);
        Assert.Equal("降级成功", string.Concat(fallbackChunks.Where(c => c.Kind == AiChunkKind.Content).Select(c => c.Text)));

        // 3. Responses API usage extraction from response.completed
        var responsesSse = """
            event: response.output_text.delta
            data: {"type":"response.output_text.delta","delta":"OK"}

            event: response.completed
            data: {"type":"response.completed","response":{"usage":{"input_tokens":310,"output_tokens":45}}}

            """;
        using var respClient = CreateMockClient((_, _) => CreateSseResponse(responsesSse));
        var respProvider = new OpenAiCompatibleProvider(_ => respClient);
        var respConfig = AiProviderMetadata.CreateDefaultConfig(AiProviderType.OpenAI);
        respConfig.BaseUrl = "https://api.openai.com/v1/responses";

        var respChunks = new List<AiStreamChunk>();
        await foreach (var c in respProvider.StreamChatAsync(reqModel, respConfig, "sk-r", GlobalChatSettings.Default, CancellationToken.None))
        {
            respChunks.Add(c);
        }

        var respUsage = Assert.Single(respChunks, c => c.Kind == AiChunkKind.Usage);
        Assert.Equal(310, respUsage.InputTokens);
        Assert.Equal(45, respUsage.OutputTokens);
    }

    [Fact]
    public async Task AnthropicAndGemini_ParseRealTokenUsageFromSse()
    {
        var antSse = """
            event: message_start
            data: {"type":"message_start","message":{"usage":{"input_tokens":512,"cache_read_input_tokens":200}}}

            event: content_block_delta
            data: {"type":"content_block_delta","delta":{"type":"text_delta","text":"Hi"}}

            event: message_delta
            data: {"type":"message_delta","usage":{"output_tokens":64}}

            event: message_stop
            data: {"type":"message_stop"}

            """;
        using var antClient = CreateMockClient((_, _) => CreateSseResponse(antSse));
        var antProvider = new AnthropicProvider(_ => antClient);
        var antChunks = new List<AiStreamChunk>();
        await foreach (var c in antProvider.StreamChatAsync(
            new AiChatRequest("claude-sonnet-4-6", null, [new AiChatMessage("user", "hi")], 0.5),
            AiProviderMetadata.CreateDefaultConfig(AiProviderType.Anthropic),
            "sk-ant",
            GlobalChatSettings.Default,
            CancellationToken.None))
        {
            antChunks.Add(c);
        }

        var antUsages = antChunks.Where(c => c.Kind == AiChunkKind.Usage).ToList();
        Assert.Contains(antUsages, u => u.InputTokens == 512 && u.CachedTokens == 200);
        Assert.Contains(antUsages, u => u.OutputTokens == 64);

        var gemSse = """
            data: {"candidates":[{"content":{"parts":[{"text":"Hello"}]}}],"usageMetadata":{"promptTokenCount":250,"candidatesTokenCount":32,"cachedContentTokenCount":80}}

            """;
        using var gemClient = CreateMockClient((_, _) => CreateSseResponse(gemSse));
        var gemProvider = new GeminiProvider(_ => gemClient);
        var gemChunks = new List<AiStreamChunk>();
        await foreach (var c in gemProvider.StreamChatAsync(
            new AiChatRequest("gemini-2.5-flash", null, [new AiChatMessage("user", "hi")], 0.5),
            AiProviderMetadata.CreateDefaultConfig(AiProviderType.Gemini),
            "AIza-test",
            GlobalChatSettings.Default,
            CancellationToken.None))
        {
            gemChunks.Add(c);
        }

        var gemUsage = Assert.Single(gemChunks, c => c.Kind == AiChunkKind.Usage);
        Assert.Equal(250, gemUsage.InputTokens);
        Assert.Equal(32, gemUsage.OutputTokens);
        Assert.Equal(80, gemUsage.CachedTokens);
    }

    [Fact]
    public async Task CustomProvider_RoutesByProtocol_AndAppliesCustomHeaders()
    {
        string? capturedReferer = null;
        string? capturedTitle = null;
        using var orClient = CreateMockClient((req, _) =>
        {
            capturedReferer = req.Headers.TryGetValues("HTTP-Referer", out var r) ? r.FirstOrDefault() : null;
            capturedTitle = req.Headers.TryGetValues("X-Title", out var t) ? t.FirstOrDefault() : null;
            return CreateSseResponse("data: {\"choices\":[{\"delta\":{\"content\":\"from-openrouter\"}}]}\n\ndata: [DONE]\n\n");
        });

        string? capturedCustomAuth = null;
        using var antClient = CreateMockClient((req, _) =>
        {
            capturedCustomAuth = req.Headers.TryGetValues("X-Gateway-Tenant", out var v) ? v.FirstOrDefault() : null;
            return CreateSseResponse("event: content_block_delta\ndata: {\"type\":\"content_block_delta\",\"delta\":{\"type\":\"text_delta\",\"text\":\"from-custom-anthropic\"}}\n\n");
        });

        var factory = new AiProviderFactory(
        [
            new OpenAiCompatibleProvider(_ => orClient),
            new AnthropicProvider(_ => antClient),
        ]);

        var orConfig = ProviderConfig.CreateFromCustomPreset(ProviderConfig.CustomPresets.First(p => p.PresetId == "openrouter"));
        var resolvedOpenAi = factory.GetProvider(orConfig);
        var chunks1 = new List<AiStreamChunk>();
        await foreach (var c in resolvedOpenAi.StreamChatAsync(
            new AiChatRequest(orConfig.DefaultModel, null, [new AiChatMessage("user", "hi")], 0.5),
            orConfig,
            "sk-or-test",
            GlobalChatSettings.Default,
            CancellationToken.None))
        {
            chunks1.Add(c);
        }

        Assert.Equal("https://github.com/ExtensionQuickAsk", capturedReferer);
        Assert.Equal("ExtensionQuickAsk", capturedTitle);
        Assert.Equal("from-openrouter", string.Concat(chunks1.Select(c => c.Text)));

        var antConfig = ProviderConfig.CreateFromCustomPreset(ProviderConfig.CustomPresets.First(p => p.PresetId == "custom-anthropic"));
        antConfig.CustomHeaders["X-Gateway-Tenant"] = "team-core";
        var resolvedAnt = factory.GetProvider(antConfig);
        var chunks2 = new List<AiStreamChunk>();
        await foreach (var c in resolvedAnt.StreamChatAsync(
            new AiChatRequest(antConfig.DefaultModel, null, [new AiChatMessage("user", "hi")], 0.5),
            antConfig,
            "sk-ant-gw",
            GlobalChatSettings.Default,
            CancellationToken.None))
        {
            chunks2.Add(c);
        }

        Assert.Equal("team-core", capturedCustomAuth);
        Assert.Equal("from-custom-anthropic", string.Concat(chunks2.Select(c => c.Text)));
    }

    [Fact]
    public async Task MermaidPrivacyModes_EnforceOffAndLocalOnlyWithoutNetworkLeak()
    {
        var networkCalled = false;
        using var spyHttp = CreateMockClient((_, _) =>
        {
            networkCalled = true;
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        var fakePng = new byte[128];
        fakePng[0] = 0x89;
        fakePng[1] = 0x50;
        fakePng[2] = 0x4E;
        fakePng[3] = 0x47;

        var tempCacheDir = Path.Combine(Path.GetTempPath(), $"quickask_mmd_priv_{Guid.NewGuid():N}");
        try
        {
            // 1. Mode Off: returns NotRequested and never touches network
            var offRenderer = new ExtensionQuickAsk.Core.Services.MermaidDiagramRenderer(tempCacheDir, _ => spyHttp);
            var offEntry = offRenderer.GetOrQueueRender("graph TD\nA-->B", GlobalChatSettings.Default with { MermaidRenderMode = MermaidRenderMode.Off });
            Assert.Equal(ExtensionQuickAsk.Core.Services.MermaidRenderState.NotRequested, offEntry.State);
            Assert.False(networkCalled);

            // 2. Mode LocalOnly with working local renderer: succeeds offline, never calls HTTP
            var localOkRenderer = new ExtensionQuickAsk.Core.Services.MermaidDiagramRenderer(
                tempCacheDir,
                _ => spyHttp,
                localRenderer: (_, _, _) => Task.FromResult<byte[]?>(fakePng),
                isDarkThemeDetector: () => true);
            var okEntry = await localOkRenderer.RenderAndCacheAsync(
                "graph LR\nSecret --> Internal",
                GlobalChatSettings.Default with { MermaidRenderMode = MermaidRenderMode.LocalOnly },
                CancellationToken.None);
            Assert.Equal(ExtensionQuickAsk.Core.Services.MermaidRenderState.Ready, okEntry.State);
            Assert.True(File.Exists(okEntry.ImageFilePath));
            Assert.False(networkCalled);

            // 3. Mode LocalOnly when local renderer fails: returns Failed and STILL never leaks to HTTP
            var localFailRenderer = new ExtensionQuickAsk.Core.Services.MermaidDiagramRenderer(
                tempCacheDir,
                _ => spyHttp,
                localRenderer: (_, _, _) => Task.FromResult<byte[]?>(null),
                isDarkThemeDetector: () => false);
            var failEntry = await localFailRenderer.RenderAndCacheAsync(
                "graph TD\nPrivate --> DB",
                GlobalChatSettings.Default with { MermaidRenderMode = MermaidRenderMode.LocalOnly },
                CancellationToken.None);
            Assert.Equal(ExtensionQuickAsk.Core.Services.MermaidRenderState.Failed, failEntry.State);
            Assert.False(networkCalled);
        }
        finally
        {
            if (Directory.Exists(tempCacheDir))
            {
                Directory.Delete(tempCacheDir, recursive: true);
            }
        }
    }

    private static HttpClient CreateMockClient(Func<HttpRequestMessage, CancellationToken, HttpResponseMessage> responder) =>
        new(new MockHttpMessageHandler(responder));

    private static HttpResponseMessage CreateSseResponse(string sseText) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(sseText, Encoding.UTF8, "text/event-stream"),
        };

    private sealed class MockHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request, cancellationToken));
    }

    private sealed class SlowChunkStream(string[] chunks, int delayMs) : Stream
    {
        private int _index;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => 0;
        public override long Position { get; set; }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_index >= chunks.Length)
            {
                return 0;
            }

            if (_index > 0)
            {
                await Task.Delay(delayMs, cancellationToken);
            }

            var bytes = Encoding.UTF8.GetBytes(chunks[_index++]);
            bytes.CopyTo(buffer);
            return bytes.Length;
        }
    }
}

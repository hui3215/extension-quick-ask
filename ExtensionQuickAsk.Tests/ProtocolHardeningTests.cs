using System.Net;
using System.Text;
using System.Text.Json;
using ExtensionQuickAsk.Core.Catalog;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Providers;
using ExtensionQuickAsk.Core.Security;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Core.Storage;
using Microsoft.Data.Sqlite;
using Xunit;

namespace ExtensionQuickAsk.Tests;

public sealed class ProtocolHardeningTests
{
    [Fact]
    public async Task StreamingSplitTimeout_ActiveSlowStream_OutlivesConnectAndIdleTimeoutAcrossAllProviders()
    {
        // 9 chunks x 100ms = ~800ms total (> 450ms connect timeout & > 550ms idle timeout),
        // leaving 450ms headroom per chunk so busy CI runners never trigger false idle timeouts.
        // Because each chunk refreshes the idle timer, all providers must complete cleanly.
        var openAiChunks = Enumerable.Range(1, 9)
            .Select(i => $"data: {{\"choices\":[{{\"delta\":{{\"content\":\"O{i}\"}}}}]}}\n\n")
            .Append("data: [DONE]\n\n")
            .ToArray();

        var anthropicChunks = Enumerable.Range(1, 9)
            .Select(i => $"event: content_block_delta\ndata: {{\"type\":\"content_block_delta\",\"delta\":{{\"type\":\"text_delta\",\"text\":\"A{i}\"}}}}\n\n")
            .Append("event: message_stop\ndata: {\"type\":\"message_stop\"}\n\n")
            .ToArray();

        var geminiChunks = Enumerable.Range(1, 9)
            .Select(i => $"data: {{\"candidates\":[{{\"content\":{{\"parts\":[{{\"text\":\"G{i}\"}}]}}}}]}}\n\n")
            .ToArray();

        using var openAiClient = CreateClient((_, _) => CreateStreamResponse(new PacedChunkStream(openAiChunks, delayMs: 100)));
        var openAi = new OpenAiCompatibleProvider(_ => openAiClient)
        {
            ConnectTimeoutOverride = TimeSpan.FromMilliseconds(450),
            StreamIdleTimeoutOverride = TimeSpan.FromMilliseconds(550),
        };

        using var antClient = CreateClient((_, _) => CreateStreamResponse(new PacedChunkStream(anthropicChunks, delayMs: 100)));
        var anthropic = new AnthropicProvider(_ => antClient)
        {
            ConnectTimeoutOverride = TimeSpan.FromMilliseconds(450),
            StreamIdleTimeoutOverride = TimeSpan.FromMilliseconds(550),
        };

        using var gemClient = CreateClient((_, _) => CreateStreamResponse(new PacedChunkStream(geminiChunks, delayMs: 100)));
        var gemini = new GeminiProvider(_ => gemClient)
        {
            ConnectTimeoutOverride = TimeSpan.FromMilliseconds(450),
            StreamIdleTimeoutOverride = TimeSpan.FromMilliseconds(550),
        };

        var oTask = CollectContentAsync(openAi, AiProviderMetadata.CreateDefaultConfig(AiProviderType.OpenAI), "gpt-4.1-mini", "sk-test");
        var aTask = CollectContentAsync(anthropic, AiProviderMetadata.CreateDefaultConfig(AiProviderType.Anthropic), "claude-sonnet-4-6", "sk-ant-test");
        var gTask = CollectContentAsync(gemini, AiProviderMetadata.CreateDefaultConfig(AiProviderType.Gemini), "gemini-2.5-flash", "AIza-test");

        var results = await Task.WhenAll(oTask, aTask, gTask);
        Assert.Equal("O1O2O3O4O5O6O7O8O9", results[0]);
        Assert.Equal("A1A2A3A4A5A6A7A8A9", results[1]);
        Assert.Equal("G1G2G3G4G5G6G7G8G9", results[2]);
    }

    [Fact]
    public async Task StreamingSplitTimeout_SseHeartbeatComments_ResetIdleTimer()
    {
        // 8 delayed intervals x 95ms = ~760ms total (> 450ms connect & > 500ms idle timeout),
        // giving >400ms headroom per interval against CI scheduler jitter.
        var chunksWithHeartbeats = new[]
        {
            ": keep-alive 1\n\n",
            ": keep-alive 2\n\n",
            ": keep-alive 3\n\n",
            ": keep-alive 4\n\n",
            ": keep-alive 5\n\n",
            ": keep-alive 6\n\n",
            ": keep-alive 7\n\n",
            "data: {\"choices\":[{\"delta\":{\"content\":\"心跳保活成功\"}}]}\n\n",
            "data: [DONE]\n\n",
        };

        using var client = CreateClient((_, _) => CreateStreamResponse(new PacedChunkStream(chunksWithHeartbeats, delayMs: 95)));
        var provider = new DeepSeekProvider(_ => client)
        {
            ConnectTimeoutOverride = TimeSpan.FromMilliseconds(450),
            StreamIdleTimeoutOverride = TimeSpan.FromMilliseconds(500),
        };

        var text = await CollectContentAsync(provider, AiProviderMetadata.CreateDefaultConfig(AiProviderType.DeepSeek), "deepseek-reasoner", "sk-ds-test");
        Assert.Equal("心跳保活成功", text);
    }

    [Fact]
    public async Task StreamingSplitTimeout_StalledMidStream_ThrowsIdleTimeoutException_WhileExternalCancelPropagatesImmediately()
    {
        using var _ = AppLocalization.BeginScope(AppLanguage.ZhCn);
        // 1. Mid-stream stall triggers idle timeout with clear AiProviderException
        var stalledChunks = new[]
        {
            "data: {\"choices\":[{\"delta\":{\"content\":\"第一段\"}}]}\n\n",
            "data: {\"choices\":[{\"delta\":{\"content\":\"永远不会到达\"}}]}\n\n",
        };

        using var stallClient = CreateClient((_, _) => CreateStreamResponse(new PacedChunkStream(stalledChunks, delayMs: 3000)));
        var provider = new OpenAiCompatibleProvider(_ => stallClient)
        {
            ConnectTimeoutOverride = TimeSpan.FromSeconds(2),
            StreamIdleTimeoutOverride = TimeSpan.FromMilliseconds(160),
        };

        var received = new StringBuilder();
        var ex = await Assert.ThrowsAsync<AiProviderException>(async () =>
        {
            await foreach (var c in provider.StreamChatAsync(
                new AiChatRequest("gpt-4.1-mini", null, [new AiChatMessage("user", "hi")], 0.5),
                AiProviderMetadata.CreateDefaultConfig(AiProviderType.OpenAI),
                "sk-test",
                GlobalChatSettings.Default,
                CancellationToken.None))
            {
                if (c.Kind == AiChunkKind.Content)
                {
                    received.Append(c.Text);
                }
            }
        });

        Assert.Equal("第一段", received.ToString());
        Assert.Contains("空闲超时", ex.Message, StringComparison.Ordinal);

        // 2. First-byte stall (headers arrive, then zero bytes) triggers connect/TTFB timeout
        using var ttfbClient = CreateClient((_, _) => CreateStreamResponse(new PacedChunkStream(["data: {\"choices\":[{\"delta\":{\"content\":\"late\"}}]}\n\n"], delayMs: 3000, delayBeforeFirstChunk: true)));
        var ttfbProvider = new GeminiProvider(_ => ttfbClient)
        {
            ConnectTimeoutOverride = TimeSpan.FromMilliseconds(150),
            StreamIdleTimeoutOverride = TimeSpan.FromSeconds(5),
        };

        var ttfbEx = await Assert.ThrowsAsync<AiProviderException>(async () =>
        {
            await foreach (var _ in ttfbProvider.StreamChatAsync(
                new AiChatRequest("gemini-2.5-flash", null, [new AiChatMessage("user", "hi")], 0.5),
                AiProviderMetadata.CreateDefaultConfig(AiProviderType.Gemini),
                "AIza-test",
                GlobalChatSettings.Default,
                CancellationToken.None))
            {
            }
        });

        Assert.Contains("请求超时", ttfbEx.Message, StringComparison.Ordinal);

        // 3. External CancellationToken stops stream immediately as OperationCanceledException
        using var cancelCts = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
        using var externalCancelClient = CreateClient((_, _) => CreateStreamResponse(new PacedChunkStream(stalledChunks, delayMs: 5000)));
        var antProvider = new AnthropicProvider(_ => externalCancelClient)
        {
            ConnectTimeoutOverride = TimeSpan.FromSeconds(10),
            StreamIdleTimeoutOverride = TimeSpan.FromSeconds(10),
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var _ in antProvider.StreamChatAsync(
                new AiChatRequest("claude-sonnet-4-6", null, [new AiChatMessage("user", "hi")], 0.5),
                AiProviderMetadata.CreateDefaultConfig(AiProviderType.Anthropic),
                "sk-ant",
                GlobalChatSettings.Default,
                cancelCts.Token))
            {
            }
        });
    }

    [Fact]
    public void LoopbackBypassProxy_BypassesAllLoopbackAddresses_AndProxiesExternalHosts()
    {
        var proxyUri = new Uri("http://127.0.0.1:7890");
        var proxy = AiProviderBase.CreateLoopbackBypassProxy(proxyUri);

        var localUris = new[]
        {
            new Uri("http://localhost:11434/v1/chat/completions"),
            new Uri("http://ollama.localhost:11434/v1"),
            new Uri("http://127.0.0.1:11434/v1/chat/completions"),
            new Uri("http://127.0.2.5:8000/v1/models"),
            new Uri("http://[::1]:11434/v1/chat/completions"),
            new Uri("http://[::ffff:127.0.0.1]:11434/v1"),
            new Uri("http://0.0.0.0:11434/v1"),
        };

        foreach (var local in localUris)
        {
            Assert.True(proxy.IsBypassed(local), $"Expected loopback URI to bypass proxy: {local}");
            Assert.Equal(local, proxy.GetProxy(local));
        }

        var externalUris = new[]
        {
            new Uri("https://api.openai.com/v1/chat/completions"),
            new Uri("https://api.anthropic.com/v1/messages"),
            new Uri("https://generativelanguage.googleapis.com/v1beta/models"),
        };

        foreach (var external in externalUris)
        {
            Assert.False(proxy.IsBypassed(external), $"Expected external URI to use proxy: {external}");
            Assert.Equal(proxyUri, proxy.GetProxy(external));
        }
    }

    [Fact]
    public async Task SanitizeErrorText_RedactsAllSecretFormatsBeforeTruncation_AndPreventsLeakInHttpErrors()
    {
        var raw = "Auth failed: sk-proj-SecretOpenAiKey123456, sk-ant-api03-SecretAnthropicKey9876, " +
                  "AIzaSySecretGoogleApiKey1234567890, Authorization: Bearer eyJhbGciOiJIUzI1NiJ9.payload.sig, " +
                  "https://api.example.com/v1?key=QuerySecretKey999&api_key=ParamSecretKey888, " +
                  "x-api-key: HeaderSecretKey777";

        var sanitized = AiProviderBase.SanitizeErrorText(raw);

        Assert.DoesNotContain("SecretOpenAiKey", sanitized, StringComparison.Ordinal);
        Assert.DoesNotContain("SecretAnthropicKey", sanitized, StringComparison.Ordinal);
        Assert.DoesNotContain("SecretGoogleApiKey", sanitized, StringComparison.Ordinal);
        Assert.DoesNotContain("eyJhbGciOiJIUzI1NiJ9", sanitized, StringComparison.Ordinal);
        Assert.DoesNotContain("QuerySecretKey999", sanitized, StringComparison.Ordinal);
        Assert.DoesNotContain("ParamSecretKey888", sanitized, StringComparison.Ordinal);
        Assert.DoesNotContain("HeaderSecretKey777", sanitized, StringComparison.Ordinal);
        Assert.DoesNotContain("[REDACTED]]", sanitized, StringComparison.Ordinal);
        Assert.Contains("[REDACTED]", sanitized, StringComparison.Ordinal);

        // Secret straddling the 260-char truncation boundary (250 + 32 = 282 > 260) MUST be redacted BEFORE truncation
        var padding = new string('x', 249) + " ";
        var boundaryText = $"{padding}sk-proj-BoundarySecret1234567890";
        var boundarySanitized = AiProviderBase.SanitizeErrorText(boundaryText);
        Assert.DoesNotContain("BoundarySecret", boundarySanitized, StringComparison.Ordinal);
        Assert.DoesNotContain("sk-proj-", boundarySanitized, StringComparison.Ordinal);
        Assert.Contains("[REDACTED]", boundarySanitized, StringComparison.Ordinal);

        // Secret directly adjacent to Chinese characters (no ASCII spaces) must also be redacted
        var chineseAdjacent = AiProviderBase.SanitizeErrorText("您的密钥sk-proj-ChineseAdjacent123456无效");
        Assert.Equal("您的密钥[REDACTED]无效", chineseAdjacent);

        // End-to-end HTTP 401 echoing secret in error JSON
        using var errClient = CreateClient((_, _) => new HttpResponseMessage(HttpStatusCode.Unauthorized)
        {
            Content = new StringContent(
                """{"error":{"message":"Invalid key sk-proj-LeakedFromServer12345678 in header x-api-key: sk-ant-ServerEcho999999"}}""",
                Encoding.UTF8,
                "application/json"),
        });

        var provider = new OpenAiCompatibleProvider(_ => errClient);
        var ex = await Assert.ThrowsAsync<AiProviderException>(async () =>
        {
            await foreach (var _ in provider.StreamChatAsync(
                new AiChatRequest("gpt-4.1-mini", null, [new AiChatMessage("user", "hi")], 0.5),
                AiProviderMetadata.CreateDefaultConfig(AiProviderType.OpenAI),
                "sk-proj-LeakedFromServer12345678",
                GlobalChatSettings.Default,
                CancellationToken.None))
            {
            }
        });

        Assert.Equal(401, ex.StatusCode);
        Assert.DoesNotContain("LeakedFromServer", ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("ServerEcho", ex.Message, StringComparison.Ordinal);
        Assert.Contains("[REDACTED]", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OpenAiResponsesApi_SerializesImageAttachmentsAsInputImageAndInputText_WithAndWithoutTools()
    {
        var capturedBodies = new List<string>();
        using var client = CreateClient((req, ct) =>
        {
            capturedBodies.Add(req.Content!.ReadAsStringAsync(ct).GetAwaiter().GetResult());
            return CreateSseResponse("event: response.output_text.delta\ndata: {\"type\":\"response.output_text.delta\",\"delta\":\"看到两张图\"}\n\n");
        });

        var provider = new OpenAiCompatibleProvider(_ => client);
        var config = AiProviderMetadata.CreateDefaultConfig(AiProviderType.OpenAI);
        config.BaseUrl = "https://api.openai.com/v1/responses";

        var img1 = new ChatAttachment("shot1.png", "image/png", IsImage: true, Base64Data: "iVBORw0KGgo=", SizeBytes: 1024);
        var img2 = new ChatAttachment("shot2.jpg", "image/jpeg", IsImage: true, Base64Data: "/9j/4AAQSkZJ", SizeBytes: 2048);

        // Case 1: Responses API with images and NO tools (previously hit DTO fast path and silently dropped images!)
        var reqNoTools = new AiChatRequest(
            "gpt-5.2",
            "Inspect images carefully.",
            [new AiChatMessage(ChatMessageRole.User, "对比这两张图", [img1, img2])],
            Temperature: null,
            SupportsTemperature: false);

        var text1 = await CollectContentAsync(provider, config, reqNoTools, "sk-resp-img");
        Assert.Equal("看到两张图", text1);

        using (var doc = JsonDocument.Parse(capturedBodies[0]))
        {
            var input = doc.RootElement.GetProperty("input");
            Assert.Equal(JsonValueKind.Array, input.ValueKind);
            var userItem = input[0];
            Assert.Equal("user", userItem.GetProperty("role").GetString());

            var contentArr = userItem.GetProperty("content");
            Assert.Equal(JsonValueKind.Array, contentArr.ValueKind);
            Assert.Equal(3, contentArr.GetArrayLength());

            Assert.Equal("input_text", contentArr[0].GetProperty("type").GetString());
            Assert.Equal("对比这两张图", contentArr[0].GetProperty("text").GetString());

            Assert.Equal("input_image", contentArr[1].GetProperty("type").GetString());
            Assert.Equal(JsonValueKind.String, contentArr[1].GetProperty("image_url").ValueKind);
            Assert.Equal("data:image/png;base64,iVBORw0KGgo=", contentArr[1].GetProperty("image_url").GetString());

            Assert.Equal("input_image", contentArr[2].GetProperty("type").GetString());
            Assert.Equal("data:image/jpeg;base64,/9j/4AAQSkZJ", contentArr[2].GetProperty("image_url").GetString());
        }

        // Case 2: Responses API with images AND tools + tool call history
        var reqWithTools = new AiChatRequest(
            "gpt-5.2",
            "sys",
            [
                new AiChatMessage(ChatMessageRole.User, "看图并搜索", [img1]),
                new AiChatMessage(ChatMessageRole.Assistant, string.Empty, ToolCalls: [new AiToolCall("call_1", "web_search", """{"query":"test"}""")]),
                new AiChatMessage(ChatMessageRole.Tool, """{"ok":true}""", ToolCallId: "call_1", ToolName: "web_search"),
            ],
            Temperature: null,
            Tools: WebSearchAiToolExecutor.ToolDefinitions,
            SupportsTemperature: false);

        await CollectContentAsync(provider, config, reqWithTools, "sk-resp-img");

        using (var doc = JsonDocument.Parse(capturedBodies[1]))
        {
            var input = doc.RootElement.GetProperty("input");
            var userContent = input[0].GetProperty("content");
            Assert.Equal("input_text", userContent[0].GetProperty("type").GetString());
            Assert.Equal("input_image", userContent[1].GetProperty("type").GetString());
            Assert.Equal("data:image/png;base64,iVBORw0KGgo=", userContent[1].GetProperty("image_url").GetString());
            Assert.Equal("function_call", input[1].GetProperty("type").GetString());
            Assert.Equal("function_call_output", input[2].GetProperty("type").GetString());
        }
    }

    [Fact]
    public async Task AnthropicProvider_MergesConsecutiveSameRoleMessagesAcrossImagesAndTools_AndAppliesPromptCachingWithinLimit()
    {
        string? capturedBody = null;
        using var client = CreateClient((req, ct) =>
        {
            capturedBody = req.Content!.ReadAsStringAsync(ct).GetAwaiter().GetResult();
            return CreateSseResponse("event: content_block_delta\ndata: {\"type\":\"content_block_delta\",\"delta\":{\"type\":\"text_delta\",\"text\":\"OK\"}}\n\nevent: message_stop\ndata: {\"type\":\"message_stop\"}\n\n");
        });

        var provider = new AnthropicProvider(_ => client);
        var config = AiProviderMetadata.CreateDefaultConfig(AiProviderType.Anthropic);
        var img1 = new ChatAttachment("a.png", "image/png", IsImage: true, Base64Data: "AAAA", SizeBytes: 4);
        var img2 = new ChatAttachment("b.jpg", "image/jpeg", IsImage: true, Base64Data: "BBBB", SizeBytes: 4);

        var request = new AiChatRequest(
            "claude-sonnet-4-6",
            "System instructions for caching.",
            [
                // Leading assistant must be dropped
                new AiChatMessage(ChatMessageRole.Assistant, "orphan assistant"),
                // Two consecutive user messages (first has image, second is plain text) -> must merge!
                new AiChatMessage(ChatMessageRole.User, "第一条含图提问", [img1]),
                new AiChatMessage(ChatMessageRole.User, "补充文字说明"),
                // Two consecutive assistant messages (text then tool_use) -> must merge!
                new AiChatMessage(ChatMessageRole.Assistant, "先查一下工具"),
                new AiChatMessage(ChatMessageRole.Assistant, string.Empty, ToolCalls: [new AiToolCall("toolu_1", "web_search", """{"query":"q1"}""")]),
                // Two consecutive tool results followed by another user image message -> ALL 3 are Anthropic role "user", must merge in exact order!
                new AiChatMessage(ChatMessageRole.Tool, """{"r":1}""", ToolCallId: "toolu_1", ToolName: "web_search"),
                new AiChatMessage(ChatMessageRole.Tool, """{"r":2}""", ToolCallId: "toolu_2", ToolName: "fetch_webpage"),
                new AiChatMessage(ChatMessageRole.User, "顺便看第二张图", [img2]),
            ],
            Temperature: 0.5,
            Tools: WebSearchAiToolExecutor.ToolDefinitions);

        await CollectContentAsync(provider, config, request, "sk-ant-cache");

        Assert.NotNull(capturedBody);
        using var doc = JsonDocument.Parse(capturedBody!);
        var root = doc.RootElement;

        // 1. System prompt converted to block array with ephemeral cache_control on last block
        var sysArr = root.GetProperty("system");
        Assert.Equal(JsonValueKind.Array, sysArr.ValueKind);
        var lastSys = sysArr[sysArr.GetArrayLength() - 1];
        Assert.Equal("text", lastSys.GetProperty("type").GetString());
        Assert.Equal("System instructions for caching.", lastSys.GetProperty("text").GetString());
        Assert.Equal("ephemeral", lastSys.GetProperty("cache_control").GetProperty("type").GetString());

        // 2. Strictly alternating user / assistant messages with preserved block order
        var msgs = root.GetProperty("messages");
        Assert.Equal(3, msgs.GetArrayLength());
        Assert.Equal("user", msgs[0].GetProperty("role").GetString());
        Assert.Equal("assistant", msgs[1].GetProperty("role").GetString());
        Assert.Equal("user", msgs[2].GetProperty("role").GetString());

        // Merged first user: [image(a.png), text("第一条含图提问"), text("补充文字说明")]
        var u0Blocks = msgs[0].GetProperty("content");
        Assert.Equal(3, u0Blocks.GetArrayLength());
        Assert.Equal("image", u0Blocks[0].GetProperty("type").GetString());
        Assert.Equal("text", u0Blocks[1].GetProperty("type").GetString());
        Assert.Equal("第一条含图提问", u0Blocks[1].GetProperty("text").GetString());
        Assert.Equal("text", u0Blocks[2].GetProperty("type").GetString());
        Assert.Equal("补充文字说明", u0Blocks[2].GetProperty("text").GetString());

        // Merged assistant (last stable historical message before trailing user): [text, tool_use] with cache_control on last block!
        var a1Blocks = msgs[1].GetProperty("content");
        Assert.Equal(2, a1Blocks.GetArrayLength());
        Assert.Equal("text", a1Blocks[0].GetProperty("type").GetString());
        Assert.Equal("tool_use", a1Blocks[1].GetProperty("type").GetString());
        Assert.Equal("ephemeral", a1Blocks[1].GetProperty("cache_control").GetProperty("type").GetString());

        // Merged trailing user: [tool_result(1), tool_result(2), image(b.jpg), text("顺便看第二张图")]
        var u2Blocks = msgs[2].GetProperty("content");
        Assert.Equal(4, u2Blocks.GetArrayLength());
        Assert.Equal("tool_result", u2Blocks[0].GetProperty("type").GetString());
        Assert.Equal("toolu_1", u2Blocks[0].GetProperty("tool_use_id").GetString());
        Assert.Equal("tool_result", u2Blocks[1].GetProperty("type").GetString());
        Assert.Equal("toolu_2", u2Blocks[1].GetProperty("tool_use_id").GetString());
        Assert.Equal("image", u2Blocks[2].GetProperty("type").GetString());
        Assert.Equal("text", u2Blocks[3].GetProperty("type").GetString());
        Assert.False(u2Blocks[3].TryGetProperty("cache_control", out _));

        // 3. Total cache_control breakpoints must never exceed Anthropic's limit of 4
        var breakpointCount = CountPropertyOccurrences(root, "cache_control");
        Assert.InRange(breakpointCount, 2, 4);
    }

    [Fact]
    public async Task AnthropicProvider_EmptySystemOmitted_AndFallsBackWhenGatewayRejectsCacheControl()
    {
        // 1. Empty/whitespace system prompt must omit "system" completely
        string? emptySysBody = null;
        using var emptySysClient = CreateClient((req, ct) =>
        {
            emptySysBody = req.Content!.ReadAsStringAsync(ct).GetAwaiter().GetResult();
            return CreateSseResponse("event: content_block_delta\ndata: {\"type\":\"content_block_delta\",\"delta\":{\"type\":\"text_delta\",\"text\":\"ok\"}}\n\nevent: message_stop\ndata: {\"type\":\"message_stop\"}\n\n");
        });

        var p1 = new AnthropicProvider(_ => emptySysClient);
        await CollectContentAsync(
            p1,
            AiProviderMetadata.CreateDefaultConfig(AiProviderType.Anthropic),
            new AiChatRequest("claude-sonnet-4-6", "   ", [new AiChatMessage("user", "hi")], 0.5),
            "sk-ant");
        using (var doc = JsonDocument.Parse(emptySysBody!))
        {
            Assert.False(doc.RootElement.TryGetProperty("system", out _));
        }

        // 2. Gateway returning HTTP 400 for cache_control/array system automatically falls back to string system without cache_control
        var bodies = new List<string>();
        using var fallbackClient = CreateClient((req, ct) =>
        {
            var body = req.Content!.ReadAsStringAsync(ct).GetAwaiter().GetResult();
            bodies.Add(body);
            if (bodies.Count == 1)
            {
                return new HttpResponseMessage(HttpStatusCode.BadRequest)
                {
                    Content = new StringContent("""{"error":{"message":"Unsupported field cache_control"}}""", Encoding.UTF8, "application/json"),
                };
            }

            return CreateSseResponse("event: content_block_delta\ndata: {\"type\":\"content_block_delta\",\"delta\":{\"type\":\"text_delta\",\"text\":\"降级成功\"}}\n\nevent: message_stop\ndata: {\"type\":\"message_stop\"}\n\n");
        });

        var p2 = new AnthropicProvider(_ => fallbackClient);
        var text = await CollectContentAsync(
            p2,
            AiProviderMetadata.CreateDefaultConfig(AiProviderType.Anthropic),
            new AiChatRequest("claude-sonnet-4-6", "Be concise.", [new AiChatMessage("user", "hi")], 0.5),
            "sk-ant");

        Assert.Equal("降级成功", text);
        Assert.Equal(2, bodies.Count);
        Assert.Contains("cache_control", bodies[0], StringComparison.Ordinal);
        Assert.DoesNotContain("cache_control", bodies[1], StringComparison.Ordinal);
        Assert.Contains("\"system\":\"Be concise.\"", bodies[1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task GeminiProvider_PreservesThoughtSignatureInToolCalling_AndCountsThoughtsTokensWithoutDoubleCounting()
    {
        // 1. Parse thoughtSignature on functionCall part + preceding thought part + thoughtsTokenCount in usageMetadata
        const string round1Sse = """
            data: {"candidates":[{"content":{"role":"model","parts":[{"text":"思考如何搜索","thought":true,"thoughtSignature":"SIG_THOUGHT_01"},{"functionCall":{"name":"web_search","args":{"query":"dotnet 10"}},"thoughtSignature":"SIG_FC_999"}]}}],"usageMetadata":{"promptTokenCount":200,"candidatesTokenCount":50,"thoughtsTokenCount":1200,"cachedContentTokenCount":40,"totalTokenCount":1450}}

            """;

        var capturedBodies = new List<string>();
        var callCount = 0;
        using var client = CreateClient((req, ct) =>
        {
            capturedBodies.Add(req.Content!.ReadAsStringAsync(ct).GetAwaiter().GetResult());
            callCount++;
            if (callCount == 1)
            {
                return CreateSseResponse(round1Sse);
            }

            // Round 2: also test proxy case where candidatesTokenCount already folded thoughtsTokenCount (anti-double-counting)
            const string round2Sse = """
                data: {"candidates":[{"content":{"role":"model","parts":[{"text":"最终回答"}]}}],"usageMetadata":{"promptTokenCount":300,"candidatesTokenCount":900,"thoughtsTokenCount":800,"totalTokenCount":1200}}

                """;
            return CreateSseResponse(round2Sse);
        });

        var provider = new GeminiProvider(_ => client);
        var config = AiProviderMetadata.CreateDefaultConfig(AiProviderType.Gemini);

        var round1Chunks = new List<AiStreamChunk>();
        await foreach (var c in provider.StreamChatAsync(
            new AiChatRequest("gemini-2.5-pro", "sys", [new AiChatMessage("user", "查一下 dotnet 10")], 0.5, Tools: WebSearchAiToolExecutor.ToolDefinitions),
            config,
            "AIza-test",
            GlobalChatSettings.Default,
            CancellationToken.None))
        {
            round1Chunks.Add(c);
        }

        // Verify thoughtsTokenCount included in output tokens (50 + 1200 = 1250, prompt + output = 1450)
        var usage1 = Assert.Single(round1Chunks, c => c.Kind == AiChunkKind.Usage);
        Assert.Equal(200, usage1.InputTokens);
        Assert.Equal(1250, usage1.OutputTokens);
        Assert.Equal(1200, usage1.ThoughtsTokens);
        Assert.Equal(40, usage1.CachedTokens);

        // Verify thoughtSignature captured on ToolCall chunk
        var fcChunk = Assert.Single(round1Chunks, c => c.Kind == AiChunkKind.ToolCall);
        Assert.Equal("web_search", fcChunk.ToolName);
        Assert.Equal("SIG_FC_999", fcChunk.ThoughtSignature);

        // Round 2: echo functionCall with ThoughtSignature back into GeminiProvider
        var round2Req = new AiChatRequest(
            "gemini-2.5-pro",
            "sys",
            [
                new AiChatMessage(ChatMessageRole.User, "查一下 dotnet 10"),
                new AiChatMessage(
                    ChatMessageRole.Assistant,
                    string.Empty,
                    ToolCalls: [new AiToolCall(fcChunk.ToolCallId!, fcChunk.ToolName!, fcChunk.ToolArgumentsJson!, fcChunk.ThoughtSignature)]),
                new AiChatMessage(ChatMessageRole.Tool, """{"ok":true,"result":"info"}""", ToolCallId: fcChunk.ToolCallId, ToolName: fcChunk.ToolName),
            ],
            0.5,
            Tools: WebSearchAiToolExecutor.ToolDefinitions);

        var round2Chunks = new List<AiStreamChunk>();
        await foreach (var c in provider.StreamChatAsync(round2Req, config, "AIza-test", GlobalChatSettings.Default, CancellationToken.None))
        {
            round2Chunks.Add(c);
        }

        using (var doc = JsonDocument.Parse(capturedBodies[1]))
        {
            var contents = doc.RootElement.GetProperty("contents");
            var modelTurn = contents[1];
            Assert.Equal("model", modelTurn.GetProperty("role").GetString());
            var fcPart = modelTurn.GetProperty("parts")[0];
            Assert.Equal("web_search", fcPart.GetProperty("functionCall").GetProperty("name").GetString());
            Assert.Equal("SIG_FC_999", fcPart.GetProperty("thoughtSignature").GetString());
        }

        // Verify anti-double-counting guard (300 + 900 == 1200 total, so do NOT add 800 again!)
        var usage2 = Assert.Single(round2Chunks, c => c.Kind == AiChunkKind.Usage);
        Assert.Equal(300, usage2.InputTokens);
        Assert.Equal(900, usage2.OutputTokens);
        Assert.Equal(800, usage2.ThoughtsTokens);

        // Case 3: thoughtSignature on preceding thought part carries onto functionCall when functionCall lacks its own signature,
        // and thinking-only usageMetadata (candidatesTokenCount omitted, thoughtsTokenCount = 600) still yields OutputTokens = 600
        const string splitSigSse = """
            data: {"candidates":[{"content":{"role":"model","parts":[{"text":"先推理","thought":true,"thoughtSignature":"SIG_FROM_THOUGHT"}]}}],"usageMetadata":{"promptTokenCount":100,"thoughtsTokenCount":600,"totalTokenCount":700}}

            data: {"candidates":[{"content":{"role":"model","parts":[{"functionCall":{"name":"list_todos","args":{}}}]}}]}

            """;

        using var splitClient = CreateClient((_, _) => CreateSseResponse(splitSigSse));
        var splitProvider = new GeminiProvider(_ => splitClient);
        var splitChunks = new List<AiStreamChunk>();
        await foreach (var c in splitProvider.StreamChatAsync(
            new AiChatRequest("gemini-2.5-pro", null, [new AiChatMessage("user", "hi")], 0.5),
            config,
            "AIza-test",
            GlobalChatSettings.Default,
            CancellationToken.None))
        {
            splitChunks.Add(c);
        }

        var splitUsage = Assert.Single(splitChunks, c => c.Kind == AiChunkKind.Usage);
        Assert.Equal(100, splitUsage.InputTokens);
        Assert.Equal(600, splitUsage.OutputTokens);
        Assert.Equal(600, splitUsage.ThoughtsTokens);

        var splitTool = Assert.Single(splitChunks, c => c.Kind == AiChunkKind.ToolCall);
        Assert.Equal("SIG_FROM_THOUGHT", splitTool.ThoughtSignature);
    }

    [Fact]
    public async Task ChatTaskManager_GeminiMultiTurnToolLoop_RoundTripsThoughtSignatureEndToEnd()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"quickask_gem_sig_{Guid.NewGuid():N}.db");
        using var repo = new SqliteChatRepository(dbPath);
        try
        {
            repo.Initialize();
            var protector = new DpapiSecretProtector();
            var gemCfg = repo.GetProviderConfig(AiProviderMetadata.GeminiId);
            gemCfg.EncryptedApiKey = protector.Protect("AIza-e2e-test");
            repo.SaveProviderConfig(gemCfg);

            var capturedBodies = new List<string>();
            using var gemClient = CreateClient((req, ct) =>
            {
                capturedBodies.Add(req.Content!.ReadAsStringAsync(ct).GetAwaiter().GetResult());
                if (capturedBodies.Count == 1)
                {
                    const string r1 = """
                        data: {"candidates":[{"content":{"role":"model","parts":[{"functionCall":{"name":"search_todos","args":{"filter":"all"}},"thoughtSignature":"E2E_SIG_ALPHA"}]}}],"usageMetadata":{"promptTokenCount":120,"candidatesTokenCount":20,"thoughtsTokenCount":400,"totalTokenCount":540}}

                        """;
                    return CreateSseResponse(r1);
                }

                const string r2 = """
                    data: {"candidates":[{"content":{"role":"model","parts":[{"text":"当前暂无待办事项。"}]}}],"usageMetadata":{"promptTokenCount":200,"candidatesTokenCount":30,"thoughtsTokenCount":100,"totalTokenCount":330}}

                    """;
                return CreateSseResponse(r2);
            });

            var factory = new AiProviderFactory([new GeminiProvider(_ => gemClient)]);
            using var mgr = new ChatTaskManager(
                repo,
                protector,
                factory,
                () => GlobalChatSettings.Default with
                {
                    DefaultProviderId = AiProviderMetadata.GeminiId,
                    EnableTodoToolsInChat = true,
                    EnableWebSearchToolsInChat = false,
                    StreamThrottleMs = 50,
                },
                () => true);

            var session = mgr.CreateQuickSessionAndSend("看看我的待办", providerId: AiProviderMetadata.GeminiId, model: "gemini-2.5-pro", useWebSearch: false);
            var deadline = Environment.TickCount64 + 4000;
            while (mgr.IsSessionRunning(session.Id) && Environment.TickCount64 < deadline)
            {
                await Task.Delay(20);
            }

            Assert.False(mgr.IsSessionRunning(session.Id));
            Assert.Equal(2, capturedBodies.Count);
            Assert.Contains("\"thoughtSignature\":\"E2E_SIG_ALPHA\"", capturedBodies[1], StringComparison.Ordinal);

            var report = repo.QueryTokenUsageReport(TokenUsageTimeRange.AllTime);
            // Round 1 output = 20 + 400 = 420; Round 2 output = 30 + 100 = 130; Total output = 550
            Assert.Equal(550, report.Overview.OutputTokens);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            TryDeleteDb(dbPath);
        }
    }

    [Fact]
    public void ContextWindowBuilder_CapsHistoricalImagesToRecentTwoTurns_AndIncludesImageTokensInBudgetAndStats()
    {
        var session = new ChatSession
        {
            Id = "s-img-cap",
            ProviderId = AiProviderMetadata.OpenAiId,
            Model = "gpt-4o",
            SystemPrompt = "You are concise.",
        };

        var loaderCalls = new List<string>();
        IReadOnlyList<ChatAttachment> FakeLoader(string? json)
        {
            loaderCalls.Add(json ?? string.Empty);
            // Return 300KB image (~1200 tokens)
            return [new ChatAttachment($"loaded_{loaderCalls.Count}.png", "image/png", IsImage: true, Base64Data: "AAAA", SizeBytes: 300 * 1024)];
        }

        const string meta300Kb = """[{"fileName":"img.png","mimeType":"image/png","isImage":true,"localFilePath":"C:\\fake\\img.png","sizeBytes":307200}]""";

        var messages = new List<ChatMessage>
        {
            new() { Id = 1, TurnIndex = 1, Role = ChatMessageRole.User, Content = "第1轮带图", AttachmentsJson = meta300Kb, Status = MessageStatus.Complete },
            new() { Id = 2, TurnIndex = 1, Role = ChatMessageRole.Assistant, Content = "第1轮回复", Status = MessageStatus.Complete },
            new() { Id = 3, TurnIndex = 2, Role = ChatMessageRole.User, Content = "第2轮纯文本", Status = MessageStatus.Complete },
            new() { Id = 4, TurnIndex = 2, Role = ChatMessageRole.Assistant, Content = "第2轮回复", Status = MessageStatus.Complete },
            new() { Id = 5, TurnIndex = 3, Role = ChatMessageRole.User, Content = "第3轮带图", AttachmentsJson = meta300Kb, Status = MessageStatus.Complete },
            new() { Id = 6, TurnIndex = 3, Role = ChatMessageRole.Assistant, Content = "第3轮回复", Status = MessageStatus.Complete },
            new() { Id = 7, TurnIndex = 4, Role = ChatMessageRole.User, Content = "第4轮带图", AttachmentsJson = meta300Kb, Status = MessageStatus.Complete },
            new() { Id = 8, TurnIndex = 4, Role = ChatMessageRole.Assistant, Content = "第4轮回复", Status = MessageStatus.Complete },
            new() { Id = 9, TurnIndex = 5, Role = ChatMessageRole.User, Content = "第5轮最新带图", AttachmentsJson = meta300Kb, Status = MessageStatus.Complete },
        };

        var latestImg = new ChatAttachment("latest_hd.png", "image/png", IsImage: true, Base64Data: "BBBB", SizeBytes: 1_500_000); // <= 2MB -> 1400 tokens

        var built = ContextWindowBuilder.BuildRequest(
            session,
            messages,
            GlobalChatSettings.Default,
            latestUserAttachments: [latestImg],
            attachmentLoader: FakeLoader);

        // Recent 2 image turns kept: Turn 5 (live latestImg, 1400 tok) and Turn 4 (loaded via FakeLoader, 1200 tok).
        // Older image turns (Turn 3 and Turn 1) degraded to text placeholder WITHOUT calling FakeLoader!
        Assert.Single(loaderCalls);

        var u1 = built.Request.Messages[0];
        Assert.Null(u1.Attachments);
        Assert.Contains(ContextWindowBuilder.OmittedImagePlaceholder, u1.Content, StringComparison.Ordinal);

        var u2 = built.Request.Messages[2];
        Assert.Null(u2.Attachments);
        Assert.DoesNotContain(ContextWindowBuilder.OmittedImagePlaceholder, u2.Content, StringComparison.Ordinal);

        var u3 = built.Request.Messages[4];
        Assert.Null(u3.Attachments);
        Assert.Contains(ContextWindowBuilder.OmittedImagePlaceholder, u3.Content, StringComparison.Ordinal);

        var u4 = built.Request.Messages[6];
        Assert.NotNull(u4.Attachments);
        Assert.Single(u4.Attachments!);

        var u5 = built.Request.Messages[8];
        Assert.NotNull(u5.Attachments);
        Assert.Single(u5.Attachments!);
        Assert.Equal("latest_hd.png", u5.Attachments![0].FileName);

        // EstimatedTokens must include text tokens + 1200 (Turn 4) + 1400 (Turn 5) = text + 2600
        var expectedTextTokens = ContextWindowBuilder.EstimateTokens(built.Stats.EstimatedChars);
        Assert.Equal(expectedTextTokens + 2600, built.Stats.EstimatedTokens);

        // Tiered image token heuristic check
        Assert.Equal(1000, ContextWindowBuilder.EstimateImageTokens(new ChatAttachment("s.png", "image/png", true, "AA", SizeBytes: 50_000)));
        Assert.Equal(1200, ContextWindowBuilder.EstimateImageTokens(new ChatAttachment("m.png", "image/png", true, "AA", SizeBytes: 300_000)));
        Assert.Equal(1400, ContextWindowBuilder.EstimateImageTokens(new ChatAttachment("l.png", "image/png", true, "AA", SizeBytes: 1_500_000)));
        Assert.Equal(1600, ContextWindowBuilder.EstimateImageTokens(new ChatAttachment("xl.png", "image/png", true, "AA", SizeBytes: 4_000_000)));
        Assert.Equal(0, ContextWindowBuilder.EstimateImageTokens(new ChatAttachment("doc.txt", "text/plain", false, TextContent: "hi", SizeBytes: 500)));

        // ComputeStats also includes persisted image tokens for the recent 2 image turns (2 x 1200 = 2400)
        var stats = ContextWindowBuilder.ComputeStats(session, messages, GlobalChatSettings.Default);
        Assert.Equal(ContextWindowBuilder.EstimateTokens(stats.EstimatedChars) + 2400, stats.EstimatedTokens);

        // Small context window truncation accounts for image tokens so input + maxOutput <= contextWindow
        var tinyBuilt = ContextWindowBuilder.BuildRequest(
            session,
            messages,
            GlobalChatSettings.Default,
            latestUserAttachments: [latestImg],
            attachmentLoader: FakeLoader,
            modelContextWindowTokens: 3200);
        Assert.True(tinyBuilt.Stats.EstimatedTokens + tinyBuilt.Stats.EffectiveMaxOutputTokens <= 3200);
        Assert.True(tinyBuilt.Stats.TruncatedMessageCount > 0);
    }

    [Fact]
    public void ImageOutputSystemHint_IsConciseAndConditionallyInjected()
    {
        // Trimmed significantly from ~285 chars while preserving all format guidance markers
        Assert.True(MarkdownImageProcessor.ImageOutputSystemHint.Length < 160);

        Assert.False(MarkdownImageProcessor.ShouldInjectImageOutputHint("Explain quicksort in Rust", hasActiveWebTools: false));
        Assert.False(MarkdownImageProcessor.ShouldInjectImageOutputHint("帮我重构这段 C# 异步代码", hasActiveWebTools: false));
        Assert.False(MarkdownImageProcessor.ShouldInjectImageOutputHint("How does React render components?", hasActiveWebTools: false));

        Assert.True(MarkdownImageProcessor.ShouldInjectImageOutputHint("Explain quicksort in Rust", hasActiveWebTools: true));
        Assert.True(MarkdownImageProcessor.ShouldInjectImageOutputHint("请给我找一张天安门的照片", hasActiveWebTools: false));
        Assert.True(MarkdownImageProcessor.ShouldInjectImageOutputHint("Generate an SVG diagram of HTTP/3", hasActiveWebTools: false));
        Assert.True(MarkdownImageProcessor.ShouldInjectImageOutputHint("Show me an image of a golden retriever", hasActiveWebTools: false));
    }

    private static int CountPropertyOccurrences(JsonElement element, string propertyName)
    {
        var count = 0;
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in element.EnumerateObject())
            {
                if (string.Equals(prop.Name, propertyName, StringComparison.Ordinal))
                {
                    count++;
                }

                count += CountPropertyOccurrences(prop.Value, propertyName);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                count += CountPropertyOccurrences(item, propertyName);
            }
        }

        return count;
    }

    private static async Task<string> CollectContentAsync(IAiChatProvider provider, ProviderConfig config, string model, string apiKey) =>
        await CollectContentAsync(provider, config, new AiChatRequest(model, null, [new AiChatMessage("user", "hi")], 0.5), apiKey);

    private static async Task<string> CollectContentAsync(IAiChatProvider provider, ProviderConfig config, AiChatRequest request, string apiKey)
    {
        var sb = new StringBuilder();
        await foreach (var c in provider.StreamChatAsync(request, config, apiKey, GlobalChatSettings.Default, CancellationToken.None))
        {
            if (c.Kind == AiChunkKind.Content)
            {
                sb.Append(c.Text);
            }
        }

        return sb.ToString();
    }

    private static HttpClient CreateClient(Func<HttpRequestMessage, CancellationToken, HttpResponseMessage> responder) =>
        new(new StubHandler(responder));

    private static HttpResponseMessage CreateSseResponse(string sseText) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(sseText, Encoding.UTF8, "text/event-stream"),
        };

    private static HttpResponseMessage CreateStreamResponse(Stream stream)
    {
        var content = new StreamContent(stream);
        content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("text/event-stream");
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
    }

    private static void TryDeleteDb(string dbPath)
    {
        foreach (var path in new[] { dbPath, dbPath + "-wal", dbPath + "-shm" })
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch
            {
            }
        }
    }

    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request, cancellationToken));
    }

    private sealed class PacedChunkStream(string[] chunks, int delayMs, bool delayBeforeFirstChunk = false) : Stream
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

            if ((_index > 0 || delayBeforeFirstChunk) && delayMs > 0)
            {
                await Task.Delay(delayMs, cancellationToken);
            }

            var bytes = Encoding.UTF8.GetBytes(chunks[_index++]);
            bytes.CopyTo(buffer);
            return bytes.Length;
        }
    }
}

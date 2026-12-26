using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ExtensionQuickAsk.Core.Localization;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Providers;
using ExtensionQuickAsk.Core.Security;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Core.Storage;
using Microsoft.Data.Sqlite;
using Xunit;

namespace ExtensionQuickAsk.Tests;

public sealed class DsmlAndToolLoopHardeningTests : IDisposable
{
    private const string UserReportedLeakedDsml = """
        <｜｜DSML｜｜ calls>
        <｜｜DSML｜｜ invoke name="fetch_webpage">
        <｜｜DSML｜｜ parameter name="url" string="true">https://artificialanalysis.ai/leaderboards/providers</｜｜DSML｜｜ parameter>
        <｜｜DSML｜｜ parameter name="max_chars" string="false">6000</｜｜DSML｜｜ parameter>
        </｜｜DSML｜｜ invoke>
        <｜｜DSML｜｜ invoke name="web_search">
        <｜｜DSML｜｜ parameter name="query" string="true">"tokens per second" fastest model December 2026 inference speed record</｜｜DSML｜｜ parameter>
        <｜｜DSML｜｜ parameter name="max_results" string="false">6</｜｜DSML｜｜ parameter>
        </｜｜DSML｜｜ invoke>
        </｜｜DSML｜｜ calls>
        """;

    private readonly string _dbPath;
    private readonly SqliteChatRepository _repo;
    private readonly DpapiSecretProtector _protector = new();

    public DsmlAndToolLoopHardeningTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"quickask_dsml_{Guid.NewGuid():N}.db");
        _repo = new SqliteChatRepository(_dbPath);
        _repo.Initialize();
    }

    [Fact]
    public void LeakedToolCallMarkupFilter_InterceptsUserReportedDoublePipeSpacedDsml_EvenSingleCharChunked()
    {
        // Feed the exact user-reported DSML payload 1 character at a time to stress streaming boundary handling
        var filter = new LeakedToolCallMarkupFilter(enabled: true);
        var visible = new StringBuilder();
        foreach (var ch in UserReportedLeakedDsml)
        {
            visible.Append(filter.ProcessChunk(ch.ToString()));
        }

        visible.Append(filter.Flush());

        Assert.Equal(string.Empty, visible.ToString().Trim());
        Assert.True(filter.DetectedLeakedMarkup);
        Assert.Equal(2, filter.ExtractedToolCalls.Count);

        var fetchCall = filter.ExtractedToolCalls[0];
        Assert.Equal("fetch_webpage", fetchCall.Name);
        Assert.InRange(fetchCall.CallId.Length, 5, 40);
        var fetchArgs = JsonNode.Parse(fetchCall.ArgumentsJson)!.AsObject();
        Assert.Equal("https://artificialanalysis.ai/leaderboards/providers", fetchArgs["url"]!.GetValue<string>());
        Assert.Equal(6000, fetchArgs["max_chars"]!.GetValue<int>());

        var searchCall = filter.ExtractedToolCalls[1];
        Assert.Equal("web_search", searchCall.Name);
        var searchArgs = JsonNode.Parse(searchCall.ArgumentsJson)!.AsObject();
        Assert.Equal("\"tokens per second\" fastest model December 2026 inference speed record", searchArgs["query"]!.GetValue<string>());
        Assert.Equal(6, searchArgs["max_results"]!.GetValue<int>());
    }

    [Fact]
    public void LeakedToolCallMarkupFilter_HandlesAllDsmlVariants_OrphanInvoke_ProsePrefix_AndTruncatedTail()
    {
        // 1. Classic single-pipe function_calls + leading prose
        const string singlePipePayload =
            "正在查询最新文档：\n\n" +
            "<｜DSML｜function_calls>\n" +
            "<｜DSML｜invoke name=\"web_search\">\n" +
            "<｜DSML｜parameter name=\"query\" string=\"true\">dotnet 10 AOT</｜DSML｜parameter>\n" +
            "<｜DSML｜parameter name=\"max_results\" string=\"false\">4</｜DSML｜parameter>\n" +
            "</｜DSML｜invoke>\n" +
            "</｜DSML｜function_calls>";

        var f1 = new LeakedToolCallMarkupFilter(enabled: true);
        var out1 = f1.ProcessChunk(singlePipePayload) + f1.Flush();
        Assert.Equal("正在查询最新文档：\n\n", out1);
        Assert.True(f1.DetectedLeakedMarkup);
        var tc1 = Assert.Single(f1.ExtractedToolCalls);
        Assert.Equal("web_search", tc1.Name);
        var args1 = JsonNode.Parse(tc1.ArgumentsJson)!.AsObject();
        Assert.Equal("dotnet 10 AOT", args1["query"]!.GetValue<string>());
        Assert.Equal(4, args1["max_results"]!.GetValue<int>());

        // 2. Orphaned invoke without outer wrapper + ASCII double pipes + self-closing invoke + stray close tag
        const string orphanAndAscii =
            "<||DSML|| invoke name=\"search_todos\">\n" +
            "<||DSML|| parameter name=\"filter\" string=\"true\">open</||DSML|| parameter>\n" +
            "</||DSML|| invoke>\n" +
            "<|DSML|invoke name=\"search_todos\" />\n" +
            "</｜DSML｜tool_calls>";

        var f2 = new LeakedToolCallMarkupFilter(enabled: true);
        var out2 = f2.ProcessChunk(orphanAndAscii) + f2.Flush();
        Assert.DoesNotContain("DSML", out2, StringComparison.OrdinalIgnoreCase);
        Assert.True(f2.DetectedLeakedMarkup);
        Assert.Equal(2, f2.ExtractedToolCalls.Count);
        Assert.Equal("open", JsonNode.Parse(f2.ExtractedToolCalls[0].ArgumentsJson)!.AsObject()["filter"]!.GetValue<string>());
        Assert.Equal("{}", f2.ExtractedToolCalls[1].ArgumentsJson);

        // 3. Stream truncated mid-DSML block before closing wrapper -> complete invoke still parsed, raw tail suppressed
        const string truncated =
            "<｜｜DSML｜｜ calls>\n" +
            "<｜｜DSML｜｜ invoke name=\"fetch_webpage\">\n" +
            "<｜｜DSML｜｜ parameter name=\"url\" string=\"true\">https://example.com</｜｜DSML｜｜ parameter>\n" +
            "</｜｜DSML｜｜ invoke>\n" +
            "<｜｜DSML｜｜ invoke name=\"web_search\">\n<｜｜DSML｜｜ param";

        var f3 = new LeakedToolCallMarkupFilter(enabled: true);
        var out3 = f3.ProcessChunk(truncated) + f3.Flush();
        Assert.Equal(string.Empty, out3);
        Assert.True(f3.DetectedLeakedMarkup);
        var tc3 = Assert.Single(f3.ExtractedToolCalls);
        Assert.Equal("fetch_webpage", tc3.Name);
        Assert.Equal("https://example.com", JsonNode.Parse(tc3.ArgumentsJson)!.AsObject()["url"]!.GetValue<string>());
    }

    [Fact]
    public void LeakedToolCallMarkupFilter_DoesNotCorruptCodeFences_InlineCode_HtmlOrGenerics()
    {
        const string safeMarkdown = """
            常规泛型 `Dictionary<string, List<int>>` 与条件 `a < b && c > d` 以及 HTML <div>hello</div> 和 `<|endoftext|>`。

            行首内联代码：
            `<｜｜DSML｜｜ calls>` 不应被误删。

            围栏代码块（带语言标识）：
            ```xml
            <｜｜DSML｜｜ calls>
            <｜｜DSML｜｜ invoke name="web_search"></｜｜DSML｜｜ invoke>
            </｜｜DSML｜｜ calls>
            ```

            无语言标识围栏代码块：
            ```
            <｜DSML｜function_calls>
            </｜DSML｜function_calls>
            ```

            结束段落。
            """;

        // Stream in tiny 3-char chunks to test fence/inline state across chunk boundaries
        var filter = new LeakedToolCallMarkupFilter(enabled: true);
        var sb = new StringBuilder();
        for (var i = 0; i < safeMarkdown.Length; i += 3)
        {
            var len = Math.Min(3, safeMarkdown.Length - i);
            sb.Append(filter.ProcessChunk(safeMarkdown.Substring(i, len)));
        }

        sb.Append(filter.Flush());

        Assert.Equal(safeMarkdown, sb.ToString());
        Assert.False(filter.DetectedLeakedMarkup);
        Assert.Empty(filter.ExtractedToolCalls);

        // Disabled filter passes even raw DSML verbatim
        var disabled = new LeakedToolCallMarkupFilter(enabled: false);
        Assert.Equal(UserReportedLeakedDsml, disabled.ProcessChunk(UserReportedLeakedDsml) + disabled.Flush());
        Assert.False(disabled.DetectedLeakedMarkup);
    }

    [Fact]
    public async Task OpenAiCompatibleProvider_SerializesToolChoiceNone_ReasoningContentPassback_AndFallsBackOn400()
    {
        // 1. Chat Completions: tool_choice="none" + reasoning_content on assistant tool_calls message
        string? chatBody = null;
        using var chatClient = CreateClient((req, body) =>
        {
            chatBody = body;
            return CreateSseResponse("data: {\"choices\":[{\"delta\":{\"content\":\"总结完成\"}}]}\n\ndata: [DONE]\n\n");
        });

        var provider = new DeepSeekProvider(_ => chatClient);
        var dsConfig = AiProviderMetadata.CreateDefaultConfig(AiProviderType.DeepSeek);
        var reqWithHistory = new AiChatRequest(
            Model: "deepseek-flash",
            SystemPrompt: "sys",
            Messages:
            [
                new AiChatMessage(ChatMessageRole.User, "查最快的大模型"),
                new AiChatMessage(
                    ChatMessageRole.Assistant,
                    string.Empty,
                    ToolCalls: [new AiToolCall("call_1", "web_search", """{"query":"fastest llm"}""")],
                    ReasoningContent: "需要先搜索基准测试结果"),
                new AiChatMessage(ChatMessageRole.Tool, """{"ok":true,"count":1}""", ToolCallId: "call_1", ToolName: "web_search"),
            ],
            Temperature: 0.7,
            Tools: WebSearchAiToolExecutor.ToolDefinitions,
            ToolChoice: AiToolChoiceMode.None);

        var text = await CollectContentAsync(provider, dsConfig, reqWithHistory, "sk-ds");
        Assert.Equal("总结完成", text);

        using (var doc = JsonDocument.Parse(chatBody!))
        {
            var root = doc.RootElement;
            Assert.Equal("none", root.GetProperty("tool_choice").GetString());
            Assert.True(root.GetProperty("tools").GetArrayLength() > 0);
            var assistMsg = root.GetProperty("messages")[2]; // [0]=system, [1]=user, [2]=assistant
            Assert.Equal("需要先搜索基准测试结果", assistMsg.GetProperty("reasoning_content").GetString());
        }

        // 2. Responses API: tool_choice="none"
        string? respBody = null;
        using var respClient = CreateClient((_, body) =>
        {
            respBody = body;
            return CreateSseResponse("event: response.output_text.delta\ndata: {\"type\":\"response.output_text.delta\",\"delta\":\"OK\"}\n\n");
        });
        var oaiProvider = new OpenAiCompatibleProvider(_ => respClient);
        var respCfg = AiProviderMetadata.CreateDefaultConfig(AiProviderType.OpenAI);
        respCfg.BaseUrl = "https://api.openai.com/v1/responses";
        await CollectContentAsync(oaiProvider, respCfg, reqWithHistory with { Model = "gpt-5.4" }, "sk-oai");

        using (var doc = JsonDocument.Parse(respBody!))
        {
            Assert.Equal("none", doc.RootElement.GetProperty("tool_choice").GetString());
            Assert.True(doc.RootElement.GetProperty("tools").GetArrayLength() > 0);
        }

        // 3. Proxy returning HTTP 400 for reasoning_content then tool_choice auto-falls back cleanly while keeping tools
        var fallbackBodies = new List<string>();
        using var fallbackClient = CreateClient((_, body) =>
        {
            fallbackBodies.Add(body);
            if (fallbackBodies.Count == 1)
            {
                return new HttpResponseMessage(HttpStatusCode.BadRequest)
                {
                    Content = new StringContent("""{"error":{"message":"Unknown field reasoning_content on message"}}""", Encoding.UTF8, "application/json"),
                };
            }

            if (fallbackBodies.Count == 2)
            {
                return new HttpResponseMessage(HttpStatusCode.BadRequest)
                {
                    Content = new StringContent("""{"error":{"message":"Unsupported tool_choice value"}}""", Encoding.UTF8, "application/json"),
                };
            }

            return CreateSseResponse("data: {\"choices\":[{\"delta\":{\"content\":\"双降级成功\"}}]}\n\ndata: [DONE]\n\n");
        });

        var fbProvider = new DeepSeekProvider(_ => fallbackClient);
        var fbText = await CollectContentAsync(fbProvider, dsConfig, reqWithHistory, "sk-ds");
        Assert.Equal("双降级成功", fbText);
        Assert.Equal(3, fallbackBodies.Count);
        Assert.Contains("\"reasoning_content\"", fallbackBodies[0], StringComparison.Ordinal);
        Assert.DoesNotContain("\"reasoning_content\"", fallbackBodies[1], StringComparison.Ordinal);
        Assert.Contains("\"tool_choice\":\"none\"", fallbackBodies[1], StringComparison.Ordinal);
        Assert.DoesNotContain("\"tool_choice\"", fallbackBodies[2], StringComparison.Ordinal);
        Assert.Contains("\"tools\"", fallbackBodies[2], StringComparison.Ordinal);
    }

    [Fact]
    public async Task GeminiAndAnthropicProviders_HandleFinalRoundToolChoiceNoneSafely()
    {
        var toolHistoryReq = new AiChatRequest(
            Model: "gemini-2.5-flash",
            SystemPrompt: "sys",
            Messages:
            [
                new AiChatMessage(ChatMessageRole.User, "hi"),
                new AiChatMessage(ChatMessageRole.Assistant, string.Empty, ToolCalls: [new AiToolCall("call_1", "web_search", """{"query":"q"}""")]),
                new AiChatMessage(ChatMessageRole.Tool, """{"ok":true}""", ToolCallId: "call_1", ToolName: "web_search"),
            ],
            Temperature: 0.5,
            Tools: WebSearchAiToolExecutor.ToolDefinitions,
            ToolChoice: AiToolChoiceMode.None);

        // 1. Gemini generateContent emits toolConfig.functionCallingConfig.mode = NONE while keeping tools
        var gemBodies = new List<string>();
        using var gemClient = CreateClient((_, body) =>
        {
            gemBodies.Add(body);
            if (gemBodies.Count == 1)
            {
                return new HttpResponseMessage(HttpStatusCode.BadRequest)
                {
                    Content = new StringContent("""{"error":{"message":"Unsupported field toolConfig"}}""", Encoding.UTF8, "application/json"),
                };
            }

            return CreateSseResponse("data: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"Gemini 降级成功\"}]}}]}\n\n");
        });

        var gemProvider = new GeminiProvider(_ => gemClient);
        var gemCfg = AiProviderMetadata.CreateDefaultConfig(AiProviderType.Gemini);
        var gemText = await CollectContentAsync(gemProvider, gemCfg, toolHistoryReq, "AIza-test");
        Assert.Equal("Gemini 降级成功", gemText);
        Assert.Equal(2, gemBodies.Count);

        using (var doc = JsonDocument.Parse(gemBodies[0]))
        {
            Assert.Equal("NONE", doc.RootElement.GetProperty("toolConfig").GetProperty("functionCallingConfig").GetProperty("mode").GetString());
            Assert.True(doc.RootElement.GetProperty("tools").GetArrayLength() > 0);
        }

        using (var doc = JsonDocument.Parse(gemBodies[1]))
        {
            Assert.False(doc.RootElement.TryGetProperty("toolConfig", out _));
            Assert.True(doc.RootElement.GetProperty("tools").GetArrayLength() > 0);
        }

        // 2. Anthropic keeps tools attached and does NOT emit tool_choice: none (which Anthropic rejects with tool_use history)
        string? antBody = null;
        using var antClient = CreateClient((_, body) =>
        {
            antBody = body;
            return CreateSseResponse("event: content_block_delta\ndata: {\"type\":\"content_block_delta\",\"delta\":{\"type\":\"text_delta\",\"text\":\"Claude 完成\"}}\n\nevent: message_stop\ndata: {\"type\":\"message_stop\"}\n\n");
        });

        var antProvider = new AnthropicProvider(_ => antClient);
        var antCfg = AiProviderMetadata.CreateDefaultConfig(AiProviderType.Anthropic);
        var antText = await CollectContentAsync(antProvider, antCfg, toolHistoryReq with { Model = "claude-sonnet-4-6" }, "sk-ant");
        Assert.Equal("Claude 完成", antText);

        using (var doc = JsonDocument.Parse(antBody!))
        {
            Assert.True(doc.RootElement.GetProperty("tools").GetArrayLength() > 0);
            Assert.False(doc.RootElement.TryGetProperty("tool_choice", out _));
        }
    }

    [Fact]
    public async Task ChatTaskManager_RecoversInBudgetLeakedDsml_AndPreservesReasoningContent()
    {
        using var _ = AppLocalization.BeginScope(AppLanguage.ZhCn);
        var searchService = CreateMockSearchService();
        using var fetchClient = CreateMockFetchClient();

        var provider = new ScriptedFakeProvider((roundIdx, _) =>
        {
            if (roundIdx == 0)
            {
                // DeepSeek leaks DSML directly inside Content chunks alongside Reasoning
                return
                [
                    new AiStreamChunk(AiChunkKind.Reasoning, "先通过搜索核实实时推理速度榜单。"),
                    new AiStreamChunk(AiChunkKind.Content, "<｜｜DSML｜｜ calls>\n<｜｜DSML｜｜ invoke name=\"web_search\">\n"),
                    new AiStreamChunk(AiChunkKind.Content, "<｜｜DSML｜｜ parameter name=\"query\" string=\"true\">fastest LLM tokens per second</｜｜DSML｜｜ parameter>\n"),
                    new AiStreamChunk(AiChunkKind.Content, "<｜｜DSML｜｜ parameter name=\"max_results\" string=\"false\">5</｜｜DSML｜｜ parameter>\n"),
                    new AiStreamChunk(AiChunkKind.Content, "</｜｜DSML｜｜ invoke>\n</｜｜DSML｜｜ calls>"),
                    new AiStreamChunk(AiChunkKind.Usage, string.Empty, InputTokens: 120, OutputTokens: 45),
                ];
            }

            return
            [
                new AiStreamChunk(AiChunkKind.Content, "根据检索结果，Cerebras 与 Groq 处于输出速度第一梯队。"),
                new AiStreamChunk(AiChunkKind.Usage, string.Empty, InputTokens: 260, OutputTokens: 35),
            ];
        });

        using var mgr = CreateManager(provider, searchService, fetchClient);
        var session = mgr.CreateQuickSessionAndSend("目前输出速度最快的大模型有哪些？", providerId: AiProviderMetadata.DeepSeekId, model: "deepseek-flash");
        await WaitUntilAsync(() => !mgr.IsSessionRunning(session.Id), 5000);

        Assert.Equal(2, provider.Requests.Count);

        // Round 2 must include assistant ReasoningContent + executed web_search tool result
        var round2Assistant = provider.Requests[1].Messages.Single(m => m.Role == ChatMessageRole.Assistant);
        Assert.Equal("先通过搜索核实实时推理速度榜单。", round2Assistant.ReasoningContent);
        Assert.NotNull(round2Assistant.ToolCalls);
        Assert.Single(round2Assistant.ToolCalls!);
        Assert.Equal("web_search", round2Assistant.ToolCalls![0].Name);
        Assert.Contains(provider.Requests[1].Messages, m => m.Role == ChatMessageRole.Tool && m.ToolName == "web_search");

        // Final persisted reply must have clean answer, structured execution trace, and ZERO DSML markup
        var msg = _repo.GetLastMessage(session.Id, ChatMessageRole.Assistant)!;
        Assert.Equal(MessageStatus.Complete, msg.Status);
        var trace = ExecutionTraceCodec.Deserialize(msg.ExecutionTraceJson);
        Assert.Contains(trace, n => n.Kind == ExecutionTraceNodeKind.Thinking);
        Assert.Contains(trace, n => n.Kind == ExecutionTraceNodeKind.WebSearch && n.Status == ExecutionTraceStatus.Completed);
        Assert.Contains("Cerebras 与 Groq", msg.Content, StringComparison.Ordinal);
        Assert.DoesNotContain("> **联网搜索**", msg.Content, StringComparison.Ordinal);
        Assert.DoesNotContain("DSML", msg.Content, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("｜｜", msg.Content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ChatTaskManager_AtMaxToolRounds_SendsToolChoiceNoneNotice_AndCompactsBlankLines()
    {
        using var _ = AppLocalization.BeginScope(AppLanguage.ZhCn);
        var searchService = CreateMockSearchService();
        using var fetchClient = CreateMockFetchClient();

        var provider = new ScriptedFakeProvider((roundIdx, _) =>
        {
            if (roundIdx < 5)
            {
                return
                [
                    new AiStreamChunk(
                        AiChunkKind.ToolCall,
                        string.Empty,
                        ToolCallId: $"tc_{roundIdx}",
                        ToolName: WebSearchAiToolExecutor.WebSearchToolName,
                        ToolArgumentsJson: $$"""{"query":"speed benchmark round {{roundIdx}}","max_results":4}"""),
                    new AiStreamChunk(AiChunkKind.Usage, string.Empty, InputTokens: 100 + (roundIdx * 30), OutputTokens: 20),
                ];
            }

            return
            [
                new AiStreamChunk(AiChunkKind.Content, "综合前 5 轮检索，最终结论如下：Cerebras 最高可达 2000+ tok/s。"),
                new AiStreamChunk(AiChunkKind.Usage, string.Empty, InputTokens: 400, OutputTokens: 60),
            ];
        });

        using var mgr = CreateManager(provider, searchService, fetchClient);
        var session = mgr.CreateQuickSessionAndSend("对比所有推理加速芯片速度", providerId: AiProviderMetadata.DeepSeekId, model: "deepseek-flash");
        await WaitUntilAsync(() => !mgr.IsSessionRunning(session.Id), 5000);

        // 5 tool rounds (0..4) + 1 final wrap-up round (5) = 6 requests
        Assert.Equal(6, provider.Requests.Count);

        for (var i = 0; i < 5; i++)
        {
            Assert.NotNull(provider.Requests[i].Tools);
            Assert.Equal(AiToolChoiceMode.Auto, provider.Requests[i].ToolChoice);
        }

        var finalReq = provider.Requests[5];
        Assert.NotNull(finalReq.Tools);
        Assert.Equal(AiToolChoiceMode.None, finalReq.ToolChoice);
        Assert.Contains(CoreStrings.ToolRoundLimitFinalSystemHint, finalReq.SystemPrompt ?? string.Empty, StringComparison.Ordinal);

        // Last tool result entering Round 5 carries the budget-exhausted notice
        var lastToolMsg = finalReq.Messages.Last(m => m.Role == ChatMessageRole.Tool);
        var lastToolJson = JsonNode.Parse(lastToolMsg.Content)!.AsObject();
        Assert.True(lastToolJson.ContainsKey("notice"));
        Assert.Contains("5/5", lastToolJson["notice"]!.GetValue<string>(), StringComparison.Ordinal);

        // Saved message has clean spacing (no triple blank lines between rounds)
        var msg = _repo.GetLastMessage(session.Id, ChatMessageRole.Assistant)!;
        Assert.Equal(MessageStatus.Complete, msg.Status);
        Assert.Contains("Cerebras 最高可达 2000+ tok/s", msg.Content, StringComparison.Ordinal);
        Assert.DoesNotContain("\n\n\n\n", msg.Content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ChatTaskManager_EndToEndUserRepro_FinalRoundLeaksOnlyDsml_TriggersToolFreeSynthesisRecovery()
    {
        using var _ = AppLocalization.BeginScope(AppLanguage.ZhCn);
        var searchService = CreateMockSearchService();
        using var fetchClient = new HttpClient(new StubHandler((req, _) =>
        {
            var host = req.RequestUri!.Host;
            if (string.Equals(host, "console.groq.com", StringComparison.OrdinalIgnoreCase))
            {
                return new HttpResponseMessage(HttpStatusCode.Forbidden);
            }

            if (string.Equals(host, "www.cerebras.ai", StringComparison.OrdinalIgnoreCase))
            {
                return new HttpResponseMessage(HttpStatusCode.GatewayTimeout);
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    "<html><head><title>Artificial Analysis Leaderboard</title></head><body><main><p>Cerebras and Groq lead output speed at 1000-2500 tokens/s.</p></main></body></html>",
                    Encoding.UTF8,
                    "text/html"),
            };
        }));

        var provider = new ScriptedFakeProvider((roundIdx, _) => roundIdx switch
        {
            0 =>
            [
                new AiStreamChunk(AiChunkKind.ToolCall, string.Empty, ToolCallId: "c0_1", ToolName: "web_search", ToolArgumentsJson: """{"query":"fastest LLM tokens per second","max_results":6}"""),
            ],
            1 =>
            [
                new AiStreamChunk(AiChunkKind.ToolCall, string.Empty, ToolCallId: "c1_1", ToolName: "web_search", ToolArgumentsJson: """{"query":"Cerebras Groq inference speed","max_results":6}"""),
            ],
            2 =>
            [
                new AiStreamChunk(AiChunkKind.ToolCall, string.Empty, ToolCallId: "c2_1", ToolName: "fetch_webpage", ToolArgumentsJson: """{"url":"https://artificialanalysis.ai/leaderboards/models","max_chars":6000}"""),
            ],
            3 =>
            [
                new AiStreamChunk(AiChunkKind.ToolCall, string.Empty, ToolCallId: "c3_1", ToolName: "fetch_webpage", ToolArgumentsJson: """{"url":"https://artificialanalysis.ai/","max_chars":8000}"""),
            ],
            4 =>
            [
                new AiStreamChunk(AiChunkKind.ToolCall, string.Empty, ToolCallId: "c4_1", ToolName: "fetch_webpage", ToolArgumentsJson: """{"url":"https://console.groq.com/docs/models","max_chars":6000}"""),
                new AiStreamChunk(AiChunkKind.ToolCall, string.Empty, ToolCallId: "c4_2", ToolName: "fetch_webpage", ToolArgumentsJson: """{"url":"https://www.cerebras.ai/","max_chars":6000}"""),
            ],
            5 =>
            [
                // Round 5 (final wrap-up round): model stubbornly leaks ONLY raw <｜｜DSML｜｜ calls> with zero prose!
                new AiStreamChunk(AiChunkKind.Content, UserReportedLeakedDsml),
                new AiStreamChunk(AiChunkKind.Usage, string.Empty, InputTokens: 500, OutputTokens: 80),
            ],
            _ =>
            [
                // Round 6 (one-shot tool-free synthesis recovery): produces the real final Markdown answer!
                new AiStreamChunk(AiChunkKind.Content, "根据 [Artificial Analysis Leaderboard](https://artificialanalysis.ai/leaderboards/models)，当前输出速度最快的大模型推理服务商为 Cerebras 与 Groq（1000–2500 tok/s）。注：Groq 控制台与 Cerebras 官网本次抓取受限，以上数据基于 Artificial Analysis 榜单汇总。"),
                new AiStreamChunk(AiChunkKind.Usage, string.Empty, InputTokens: 620, OutputTokens: 95),
            ],
        });

        using var mgr = CreateManager(provider, searchService, fetchClient);
        var session = mgr.CreateQuickSessionAndSend("目前输出速度最快的大模型 API 实测排名", providerId: AiProviderMetadata.DeepSeekId, model: "deepseek-flash");
        await WaitUntilAsync(() => !mgr.IsSessionRunning(session.Id), 6000);

        // 5 tool rounds + 1 leaked-DSML wrap-up round + 1 tool-free synthesis recovery round = 7 requests
        Assert.Equal(7, provider.Requests.Count);

        var recoveryReq = provider.Requests[6];
        Assert.Null(recoveryReq.Tools);
        Assert.DoesNotContain(recoveryReq.Messages, m => m.Role == ChatMessageRole.Tool);
        Assert.DoesNotContain(recoveryReq.Messages, m => m.ToolCalls is { Count: > 0 });
        Assert.DoesNotContain("web_search", recoveryReq.SystemPrompt ?? string.Empty, StringComparison.Ordinal);

        // Flattened dossier must include collected Artificial Analysis text and failed fetch info
        var recoveryUserMsg = recoveryReq.Messages.Last(m => m.Role == ChatMessageRole.User);
        Assert.Contains("Cerebras and Groq lead output speed", recoveryUserMsg.Content, StringComparison.Ordinal);
        Assert.Contains("console.groq.com", recoveryUserMsg.Content, StringComparison.Ordinal);

        // Persisted assistant message has structured tool trace + clean synthesized answer and ZERO leaked DSML!
        var msg = _repo.GetLastMessage(session.Id, ChatMessageRole.Assistant)!;
        Assert.Equal(MessageStatus.Complete, msg.Status);
        var trace = ExecutionTraceCodec.Deserialize(msg.ExecutionTraceJson);
        Assert.Contains(trace, n => n.Kind == ExecutionTraceNodeKind.WebSearch);
        Assert.Contains(trace, n => n.Kind == ExecutionTraceNodeKind.WebFetch && string.Equals(n.Host, "console.groq.com", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("1000–2500 tok/s", msg.Content, StringComparison.Ordinal);
        Assert.DoesNotContain("> **联网搜索**", msg.Content, StringComparison.Ordinal);
        Assert.DoesNotContain("DSML", msg.Content, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<｜｜", msg.Content, StringComparison.Ordinal);
        Assert.DoesNotContain("</｜｜", msg.Content, StringComparison.Ordinal);

        var usageReport = _repo.QueryTokenUsageReport(TokenUsageTimeRange.AllTime);
        Assert.Equal(7, usageReport.Overview.TotalRequests);
    }

    private ChatTaskManager CreateManager(
        IAiChatProvider provider,
        WebSearchService searchService,
        HttpClient fetchClient)
    {
        var dsCfg = _repo.GetProviderConfig(AiProviderMetadata.DeepSeekId);
        dsCfg.EncryptedApiKey = _protector.Protect("sk-ds-unit-test");
        _repo.SaveProviderConfig(dsCfg);

        var factory = new AiProviderFactory([provider]);
        return new ChatTaskManager(
            _repo,
            _protector,
            factory,
            () => GlobalChatSettings.Default with
            {
                DefaultProviderId = AiProviderMetadata.DeepSeekId,
                EnableTodoToolsInChat = false,
                EnableWebSearchToolsInChat = true,
                StreamThrottleMs = 50,
            },
            () => true,
            attachmentStorage: null,
            webSearchService: searchService,
            overrideWebFetchClient: fetchClient);
    }

    private static WebSearchService CreateMockSearchService() =>
        new(_ => new HttpClient(new StubHandler((_, _) =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """
                    <rss version="2.0"><channel>
                      <item>
                        <title>Artificial Analysis Output Speed Leaderboard</title>
                        <link>https://artificialanalysis.ai/leaderboards/models</link>
                        <description>Cerebras and Groq lead LLM output speeds above 1000 tok/s.</description>
                      </item>
                    </channel></rss>
                    """,
                    Encoding.UTF8,
                    "application/xml"),
            })));

    private static HttpClient CreateMockFetchClient() =>
        new(new StubHandler((_, _) =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    "<html><head><title>Speed Benchmark</title></head><body><main><p>Cerebras hits 2000+ tok/s.</p></main></body></html>",
                    Encoding.UTF8,
                    "text/html"),
            }));

    private static HttpClient CreateClient(Func<HttpRequestMessage, string, HttpResponseMessage> responder) =>
        new(new StubHandler(responder));

    private static HttpResponseMessage CreateSseResponse(string sseText) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(sseText, Encoding.UTF8, "text/event-stream"),
        };

    private static async Task<string> CollectContentAsync(
        IAiChatProvider provider,
        ProviderConfig config,
        AiChatRequest request,
        string apiKey)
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

    private static async Task WaitUntilAsync(Func<bool> predicate, int timeoutMs)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < deadline)
        {
            if (predicate())
            {
                return;
            }

            await Task.Delay(20);
        }

        Assert.True(predicate(), "Timed out waiting for async condition.");
    }

    public void Dispose()
    {
        _repo.Dispose();
        SqliteConnection.ClearAllPools();
        foreach (var path in new[] { _dbPath, _dbPath + "-wal", _dbPath + "-shm" })
        {
            if (File.Exists(path))
            {
                try
                {
                    File.Delete(path);
                }
                catch
                {
                }
            }
        }
    }

    private sealed class ScriptedFakeProvider(Func<int, AiChatRequest, AiStreamChunk[]> script) : IAiChatProvider
    {
        public List<AiChatRequest> Requests { get; } = [];

        public AiProviderType ProviderType => AiProviderType.DeepSeek;

        public async IAsyncEnumerable<AiStreamChunk> StreamChatAsync(
            AiChatRequest request,
            ProviderConfig config,
            string apiKey,
            GlobalChatSettings globalSettings,
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            var roundIdx = Requests.Count;
            Requests.Add(request);
            await Task.Delay(5, cancellationToken);
            foreach (var chunk in script(roundIdx, request))
            {
                yield return chunk;
            }
        }

        public Task<ConnectionTestResult> TestConnectionAsync(
            ProviderConfig config,
            string apiKey,
            GlobalChatSettings globalSettings,
            CancellationToken cancellationToken,
            string? overrideModel = null) =>
            Task.FromResult(new ConnectionTestResult(true, "OK", 10, 200));

        public Task<ModelFetchResult> FetchModelsAsync(
            ProviderConfig config,
            string apiKey,
            GlobalChatSettings globalSettings,
            CancellationToken cancellationToken) =>
            Task.FromResult(new ModelFetchResult(true, [], "OK"));
    }

    private sealed class StubHandler(Func<HttpRequestMessage, string, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is not null
                ? await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false)
                : string.Empty;
            return responder(request, body);
        }
    }
}

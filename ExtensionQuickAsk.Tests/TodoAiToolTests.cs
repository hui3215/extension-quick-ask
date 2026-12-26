using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json.Nodes;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Providers;
using ExtensionQuickAsk.Core.Security;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Core.Storage;
using Microsoft.Data.Sqlite;
using Xunit;

namespace ExtensionQuickAsk.Tests;

public sealed class TodoAiToolTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteChatRepository _repo;
    private readonly DpapiSecretProtector _protector = new();

    public TodoAiToolTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"quickask_tools_{Guid.NewGuid():N}.db");
        _repo = new SqliteChatRepository(_dbPath);
        _repo.Initialize();
    }

    [Fact]
    public void TodoAiToolExecutor_CreateSearchUpdateComplete_AndAmbiguityGuard_WorkCorrectly()
    {
        var fixedNow = new DateTimeOffset(2026, 12, 13, 9, 0, 0, TimeSpan.FromHours(8));

        // 1. Create Todo
        var createRes = TodoAiToolExecutor.Execute(
            new AiToolCall("c1", TodoAiToolExecutor.CreateTodoToolName, """{"title":"评审新架构方案","priority":"high","category":"工作","due":"明天 14:00"}"""),
            _repo,
            sourceSessionId: "sess_1",
            nowLocal: fixedNow);
        Assert.True(createRes.MutatedTodos);
        Assert.Contains("评审新架构方案", createRes.DisplayNote, StringComparison.Ordinal);

        var createdObj = JsonNode.Parse(createRes.ResultJson)!.AsObject();
        Assert.True(createdObj["ok"]!.GetValue<bool>());
        var createdId = createdObj["todo"]!["id"]!.GetValue<string>();
        var saved = _repo.GetTodo(createdId)!;
        Assert.Equal(TodoPriority.High, saved.Priority);
        Assert.Equal("工作", saved.Category);
        Assert.NotNull(saved.DueAtUtc);
        Assert.Equal(saved.DueAtUtc, saved.RemindAtUtc);
        Assert.Equal("sess_1", saved.SourceSessionId);

        // 2. Search Todos
        var searchRes = TodoAiToolExecutor.Execute(
            new AiToolCall("c2", TodoAiToolExecutor.SearchTodosToolName, """{"query":"架构","filter":"open"}"""),
            _repo,
            nowLocal: fixedNow);
        Assert.False(searchRes.MutatedTodos);
        var searchObj = JsonNode.Parse(searchRes.ResultJson)!.AsObject();
        Assert.Equal(1, searchObj["count"]!.GetValue<int>());
        Assert.Equal(1, searchObj["summary"]!["open"]!.GetValue<int>());

        // 3. Update Todo by query
        var updateRes = TodoAiToolExecutor.Execute(
            new AiToolCall("c3", TodoAiToolExecutor.UpdateTodoToolName, """{"query":"架构","priority":"urgent","status":"in_progress"}"""),
            _repo,
            nowLocal: fixedNow);
        Assert.True(updateRes.MutatedTodos);
        var afterUpdate = _repo.GetTodo(createdId)!;
        Assert.Equal(TodoPriority.Urgent, afterUpdate.Priority);
        Assert.Equal(TodoStatus.InProgress, afterUpdate.Status);

        // 4. Complete Todo by ID
        var completeRes = TodoAiToolExecutor.Execute(
            new AiToolCall("c4", TodoAiToolExecutor.CompleteTodoToolName, $$"""{"todo_id":"{{createdId}}"}"""),
            _repo,
            nowLocal: fixedNow);
        Assert.True(completeRes.MutatedTodos);
        Assert.Equal(TodoStatus.Completed, _repo.GetTodo(createdId)!.Status);

        // 5. Ambiguous complete by query returns candidates without mutating
        _repo.SaveTodo(new TodoItem { Title = "写周报 - 第一部分" });
        _repo.SaveTodo(new TodoItem { Title = "写周报 - 第二部分" });
        var ambRes = TodoAiToolExecutor.Execute(
            new AiToolCall("c5", TodoAiToolExecutor.CompleteTodoToolName, """{"query":"写周报"}"""),
            _repo,
            nowLocal: fixedNow);
        Assert.False(ambRes.MutatedTodos);
        var ambObj = JsonNode.Parse(ambRes.ResultJson)!.AsObject();
        Assert.False(ambObj["ok"]!.GetValue<bool>());
        Assert.True(ambObj["ambiguous"]!.GetValue<bool>());
        Assert.Equal(2, ambObj["candidates"]!.AsArray().Count);
    }

    [Fact]
    public async Task ChatTaskManager_MultiTurnTodoToolLoop_ExecutesToolsAndRecordsAllRounds()
    {
        using var _ = AppLocalization.BeginScope(AppLanguage.ZhCn);
        var provider = new MultiTurnToolFakeProvider();
        var factory = new AiProviderFactory([provider]);
        using var mgr = new ChatTaskManager(
            _repo,
            _protector,
            factory,
            () => GlobalChatSettings.Default with { EnableTodoToolsInChat = true, EnableWebSearchToolsInChat = false, StreamThrottleMs = 50 },
            () => true);

        var todosChangedCount = 0;
        mgr.TodosChanged += () => todosChangedCount++;

        var session = mgr.CreateQuickSessionAndSend("帮我新建一个明天15点发布版本的待办，并查一下现在有几个待办");
        await WaitUntilAsync(() => !mgr.IsSessionRunning(session.Id), 3000);

        // Verify 2 LLM rounds occurred, tools were attached, and tool results passed back on round 2
        Assert.Equal(2, provider.Requests.Count);
        Assert.NotNull(provider.Requests[0].Tools);
        Assert.Equal(4, provider.Requests[0].Tools!.Count);
        Assert.Contains(provider.Requests[1].Messages, m => m.Role == ChatMessageRole.Tool && m.ToolName == TodoAiToolExecutor.CreateTodoToolName);
        Assert.Contains(provider.Requests[1].Messages, m => m.Role == ChatMessageRole.Tool && m.ToolName == TodoAiToolExecutor.SearchTodosToolName);

        // Verify SQLite Todo created & event fired
        Assert.True(todosChangedCount >= 1);
        var todos = _repo.QueryTodos(filterId: "open");
        Assert.Single(todos);
        Assert.Equal("发布版本", todos[0].Title);

        // Verify conversation persists structured Todo tool trace + clean final reply
        var assistantMsg = _repo.GetLastMessage(session.Id, ChatMessageRole.Assistant)!;
        var trace = ExecutionTraceCodec.Deserialize(assistantMsg.ExecutionTraceJson);
        Assert.Contains(trace, n => n.Kind == ExecutionTraceNodeKind.TodoTool && n.ToolName == TodoAiToolExecutor.CreateTodoToolName && n.Status == ExecutionTraceStatus.Completed);
        Assert.Contains(trace, n => n.Kind == ExecutionTraceNodeKind.TodoTool && n.ToolName == TodoAiToolExecutor.SearchTodosToolName && n.Status == ExecutionTraceStatus.Completed);
        Assert.Contains("已为你创建待办", assistantMsg.Content, StringComparison.Ordinal);
        Assert.DoesNotContain("> **Todo 工具**", assistantMsg.Content, StringComparison.Ordinal);

        // Verify both rounds were recorded in TokenUsageRecords
        var report = _repo.QueryTokenUsageReport(TokenUsageTimeRange.AllTime);
        Assert.Equal(2, report.Overview.TotalRequests);
        Assert.Equal(360, report.Overview.TotalTokens);
    }

    [Fact]
    public async Task OpenAiProvider_AssemblesStreamedToolCalls_AndAutoFallsBackOnUnsupportedTools400()
    {
        // 1. Streaming fragmented tool_calls assembly
        const string ssePayload = """
            data: {"choices":[{"delta":{"tool_calls":[{"index":0,"id":"call_abc","type":"function","function":{"name":"create_todo","arguments":"{\"title\":"}}]}}]}

            data: {"choices":[{"delta":{"tool_calls":[{"index":0,"function":{"arguments":"\"修复缓存问题\",\"priority\":\"high\"}"}}]}}]}

            data: [DONE]

            """;

        string? capturedBody = null;
        var provider = new OpenAiCompatibleProvider(_ => new HttpClient(new StubHttpHandler((req, body) =>
        {
            capturedBody = body;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(ssePayload, Encoding.UTF8, "text/event-stream"),
            };
        })));

        var cfg = AiProviderMetadata.CreateDefaultConfig(AiProviderType.OpenAI);
        var reqObj = new AiChatRequest(
            "gpt-4.1-mini",
            "system",
            [new AiChatMessage(ChatMessageRole.User, "建个待办")],
            0.3,
            Tools: TodoAiToolExecutor.ToolDefinitions);

        var chunks = new List<AiStreamChunk>();
        await foreach (var ch in provider.StreamChatAsync(reqObj, cfg, "sk-test", GlobalChatSettings.Default, CancellationToken.None))
        {
            chunks.Add(ch);
        }

        Assert.Contains("\"tools\"", capturedBody!, StringComparison.Ordinal);
        var tc = Assert.Single(chunks, c => c.Kind == AiChunkKind.ToolCall);
        Assert.Equal("call_abc", tc.ToolCallId);
        Assert.Equal("create_todo", tc.ToolName);
        Assert.Equal("{\"title\":\"修复缓存问题\",\"priority\":\"high\"}", tc.ToolArgumentsJson);

        // 2. Auto-fallback when endpoint returns HTTP 400 rejecting tools
        var calls = 0;
        var bodies = new List<string>();
        var fallbackProvider = new OpenAiCompatibleProvider(_ => new HttpClient(new StubHttpHandler((req, body) =>
        {
            calls++;
            bodies.Add(body);
            if (calls == 1)
            {
                return new HttpResponseMessage(HttpStatusCode.BadRequest)
                {
                    Content = new StringContent("""{"error":{"message":"model does not support tools"}}""", Encoding.UTF8, "application/json"),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("data: {\"choices\":[{\"delta\":{\"content\":\"降级成功\"}}]}\n\ndata: [DONE]\n\n", Encoding.UTF8, "text/event-stream"),
            };
        })));

        var fbChunks = new List<AiStreamChunk>();
        await foreach (var ch in fallbackProvider.StreamChatAsync(reqObj, cfg, "sk-test", GlobalChatSettings.Default, CancellationToken.None))
        {
            fbChunks.Add(ch);
        }

        Assert.Equal(2, calls);
        Assert.Contains("\"tools\"", bodies[0], StringComparison.Ordinal);
        Assert.DoesNotContain("\"tools\"", bodies[1], StringComparison.Ordinal);
        Assert.Contains(fbChunks, c => c.Kind == AiChunkKind.Content && c.Text == "降级成功");
    }

    [Fact]
    public async Task AnthropicAndGeminiProviders_SerializeToolsAndParseToolCallEvents()
    {
        // Anthropic streaming tool_use
        const string anthropicSse = """
            event: content_block_start
            data: {"type":"content_block_start","index":0,"content_block":{"type":"tool_use","id":"toolu_01","name":"search_todos","input":{}}}

            event: content_block_delta
            data: {"type":"content_block_delta","index":0,"delta":{"type":"input_json_delta","partial_json":"{\"filter\":\"today_overdue\"}"}}

            event: content_block_stop
            data: {"type":"content_block_stop","index":0}

            event: message_stop
            data: {"type":"message_stop"}

            """;

        string? anthropicReqBody = null;
        var anthropic = new AnthropicProvider(_ => new HttpClient(new StubHttpHandler((req, body) =>
        {
            anthropicReqBody = body;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(anthropicSse, Encoding.UTF8, "text/event-stream"),
            };
        })));

        var anthropicCfg = AiProviderMetadata.CreateDefaultConfig(AiProviderType.Anthropic);
        var toolReq = new AiChatRequest(
            "claude-sonnet-4-6",
            "sys",
            [new AiChatMessage(ChatMessageRole.User, "今天有什么待办")],
            0.3,
            Tools: TodoAiToolExecutor.ToolDefinitions);

        var aChunks = new List<AiStreamChunk>();
        await foreach (var ch in anthropic.StreamChatAsync(toolReq, anthropicCfg, "sk-ant", GlobalChatSettings.Default, CancellationToken.None))
        {
            aChunks.Add(ch);
        }

        Assert.Contains("\"input_schema\"", anthropicReqBody!, StringComparison.Ordinal);
        var aTool = Assert.Single(aChunks, c => c.Kind == AiChunkKind.ToolCall);
        Assert.Equal("toolu_01", aTool.ToolCallId);
        Assert.Equal("search_todos", aTool.ToolName);
        Assert.Equal("{\"filter\":\"today_overdue\"}", aTool.ToolArgumentsJson);

        // Gemini streaming functionCall
        const string geminiSse = """
            data: {"candidates":[{"content":{"role":"model","parts":[{"functionCall":{"name":"complete_todo","args":{"query":"周报"}}}]}}]}

            """;

        string? geminiReqBody = null;
        var gemini = new GeminiProvider(_ => new HttpClient(new StubHttpHandler((req, body) =>
        {
            geminiReqBody = body;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(geminiSse, Encoding.UTF8, "text/event-stream"),
            };
        })));

        var geminiCfg = AiProviderMetadata.CreateDefaultConfig(AiProviderType.Gemini);
        var gChunks = new List<AiStreamChunk>();
        await foreach (var ch in gemini.StreamChatAsync(toolReq with { Model = "gemini-2.5-flash" }, geminiCfg, "AIza-test", GlobalChatSettings.Default, CancellationToken.None))
        {
            gChunks.Add(ch);
        }

        Assert.Contains("\"functionDeclarations\"", geminiReqBody!, StringComparison.Ordinal);
        var gTool = Assert.Single(gChunks, c => c.Kind == AiChunkKind.ToolCall);
        Assert.Equal("complete_todo", gTool.ToolName);
        Assert.Contains("周报", gTool.ToolArgumentsJson!, StringComparison.Ordinal);
    }

    public void Dispose()
    {
        _repo.Dispose();
        SqliteConnection.ClearAllPools();
        if (File.Exists(_dbPath))
        {
            try
            {
                File.Delete(_dbPath);
            }
            catch
            {
            }
        }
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

    private sealed class MultiTurnToolFakeProvider : IAiChatProvider
    {
        public List<AiChatRequest> Requests { get; } = [];

        public AiProviderType ProviderType => AiProviderType.OpenAI;

        public async IAsyncEnumerable<AiStreamChunk> StreamChatAsync(
            AiChatRequest request,
            ProviderConfig config,
            string apiKey,
            GlobalChatSettings globalSettings,
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            Requests.Add(request);
            await Task.Delay(5, cancellationToken);

            if (Requests.Count == 1)
            {
                yield return new AiStreamChunk(
                    AiChunkKind.ToolCall,
                    string.Empty,
                    ToolCallId: "tc_1",
                    ToolName: TodoAiToolExecutor.CreateTodoToolName,
                    ToolArgumentsJson: """{"title":"发布版本","priority":"high","due":"明天 15:00"}""");
                yield return new AiStreamChunk(
                    AiChunkKind.ToolCall,
                    string.Empty,
                    ToolCallId: "tc_2",
                    ToolName: TodoAiToolExecutor.SearchTodosToolName,
                    ToolArgumentsJson: """{"filter":"open"}""");
                yield return new AiStreamChunk(AiChunkKind.Usage, string.Empty, InputTokens: 120, OutputTokens: 40);
            }
            else
            {
                yield return new AiStreamChunk(AiChunkKind.Content, "已为你创建待办「发布版本」，目前共有 1 项未完成待办。");
                yield return new AiStreamChunk(AiChunkKind.Usage, string.Empty, InputTokens: 160, OutputTokens: 40);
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

    private sealed class StubHttpHandler(Func<HttpRequestMessage, string, HttpResponseMessage> responder) : HttpMessageHandler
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

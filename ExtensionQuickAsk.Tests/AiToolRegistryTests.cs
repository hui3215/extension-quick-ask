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

public sealed class AiToolRegistryTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteChatRepository _repo;
    private readonly DpapiSecretProtector _protector = new();

    public AiToolRegistryTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"quickask_toolreg_{Guid.NewGuid():N}.db");
        _repo = new SqliteChatRepository(_dbPath);
        _repo.Initialize();
    }

    [Fact]
    public void SqliteRepository_SeedsAllBuiltInTools_SupportsPerToolAndGroupTogglesAndReset()
    {
        var all = _repo.GetAllAiToolConfigs();
        Assert.Equal(AiToolRegistry.AllTools.Count, all.Count);
        Assert.All(all, c => Assert.True(c.Enabled));

        // Per-tool toggle + custom ConfigJson
        var fetchCfg = _repo.GetAiToolConfig(WebSearchAiToolExecutor.FetchWebPageToolName);
        fetchCfg.Enabled = false;
        fetchCfg.ConfigJson = new FetchWebPageToolOptions(DefaultMaxChars: 4000, TimeoutSeconds: 20, BlockPrivateNetwork: false).ToJson();
        _repo.SaveAiToolConfig(fetchCfg);

        var reloadedFetch = _repo.GetAiToolConfig(WebSearchAiToolExecutor.FetchWebPageToolName);
        Assert.False(reloadedFetch.Enabled);
        var parsedFetch = FetchWebPageToolOptions.Parse(reloadedFetch.ConfigJson);
        Assert.Equal(4000, parsedFetch.DefaultMaxChars);
        Assert.Equal(20, parsedFetch.TimeoutSeconds);
        Assert.False(parsedFetch.BlockPrivateNetwork);

        // Group batch disable for Todo tools
        _repo.SetAiToolGroupEnabled(AiToolGroupIds.Todo, false);
        var afterGroupDisable = _repo.GetAllAiToolConfigs();
        Assert.All(
            afterGroupDisable.Where(c => AiToolRegistry.GetDescriptor(c.ToolId)!.GroupId == AiToolGroupIds.Todo),
            c => Assert.False(c.Enabled));
        Assert.True(_repo.GetAiToolConfig(WebSearchAiToolExecutor.WebSearchToolName).Enabled);

        // Reset all restores defaults
        _repo.ResetAllAiToolConfigs();
        var afterReset = _repo.GetAllAiToolConfigs();
        Assert.All(afterReset, c => Assert.True(c.Enabled));
        var resetFetch = FetchWebPageToolOptions.Parse(_repo.GetAiToolConfig(WebSearchAiToolExecutor.FetchWebPageToolName).ConfigJson);
        Assert.Equal(FetchWebPageToolOptions.Default, resetFetch);
    }

    [Fact]
    public void ResolveActiveTools_AppliesPerToolAndGroupToggles_AndForceWebSearchSemantics()
    {
        var session = new ChatSession { UseWebSearch = true };
        var settings = GlobalChatSettings.Default with
        {
            EnableTodoToolsInChat = true,
            EnableWebSearchToolsInChat = true,
        };

        // Disable fetch_webpage & all write Todo tools (keep only web_search + search_todos)
        _repo.SetAiToolEnabled(WebSearchAiToolExecutor.FetchWebPageToolName, false);
        _repo.SetAiToolEnabled(TodoAiToolExecutor.CreateTodoToolName, false);
        _repo.SetAiToolEnabled(TodoAiToolExecutor.CompleteTodoToolName, false);
        _repo.SetAiToolEnabled(TodoAiToolExecutor.UpdateTodoToolName, false);

        var resolved = AiToolRegistry.ResolveActiveTools(settings, session, _repo.GetAllAiToolConfigs(), forceWebSearch: false);
        Assert.Equal(2, resolved.Definitions.Count);
        Assert.Contains(WebSearchAiToolExecutor.WebSearchToolName, resolved.ActiveToolNames);
        Assert.Contains(TodoAiToolExecutor.SearchTodosToolName, resolved.ActiveToolNames);
        Assert.DoesNotContain(WebSearchAiToolExecutor.FetchWebPageToolName, resolved.ActiveToolNames);
        Assert.DoesNotContain(TodoAiToolExecutor.CreateTodoToolName, resolved.ActiveToolNames);

        // When global web search is off and web_search is individually disabled,
        // explicit /web still forces web_search while keeping fetch_webpage disabled
        _repo.SetAiToolEnabled(WebSearchAiToolExecutor.WebSearchToolName, false);
        var forced = AiToolRegistry.ResolveActiveTools(
            settings with { EnableWebSearchToolsInChat = false },
            session,
            _repo.GetAllAiToolConfigs(),
            forceWebSearch: true);
        Assert.Contains(WebSearchAiToolExecutor.WebSearchToolName, forced.ActiveToolNames);
        Assert.DoesNotContain(WebSearchAiToolExecutor.FetchWebPageToolName, forced.ActiveToolNames);
    }

    [Fact]
    public async Task PerToolOptions_AreAppliedByTodoAndWebExecutors()
    {
        using var _ = AppLocalization.BeginScope(AppLanguage.ZhCn);
        var fixedNow = new DateTimeOffset(2026, 12, 13, 10, 0, 0, TimeSpan.FromHours(8));

        // 1. create_todo options: default priority = urgent, default category = 研发, autoRemind = false
        var createCfg = new AiToolConfig
        {
            ToolId = TodoAiToolExecutor.CreateTodoToolName,
            Enabled = true,
            ConfigJson = new CreateTodoToolOptions("urgent", "研发", AutoRemindOnExplicitTime: false).ToJson(),
        };
        var createRes = TodoAiToolExecutor.Execute(
            new AiToolCall("c1", TodoAiToolExecutor.CreateTodoToolName, """{"title":"上线检查","due":"2026-12-14 15:00"}"""),
            _repo,
            nowLocal: fixedNow,
            toolConfig: createCfg);
        var createdId = JsonNode.Parse(createRes.ResultJson)!["todo"]!["id"]!.GetValue<string>();
        var saved = _repo.GetTodo(createdId)!;
        Assert.Equal(TodoPriority.Urgent, saved.Priority);
        Assert.Equal("研发", saved.Category);
        Assert.NotNull(saved.DueAtUtc);
        Assert.Null(saved.RemindAtUtc);

        // 2. search_todos options: default filter = high, default limit = 1
        _repo.SaveTodo(new TodoItem { Title = "普通任务", Priority = TodoPriority.Low });
        _repo.SaveTodo(new TodoItem { Title = "另一个高优", Priority = TodoPriority.High });
        var searchCfg = new AiToolConfig
        {
            ToolId = TodoAiToolExecutor.SearchTodosToolName,
            Enabled = true,
            ConfigJson = new SearchTodosToolOptions("high", 1).ToJson(),
        };
        var searchRes = TodoAiToolExecutor.Execute(
            new AiToolCall("c2", TodoAiToolExecutor.SearchTodosToolName, "{}"),
            _repo,
            nowLocal: fixedNow,
            toolConfig: searchCfg);
        var searchJson = JsonNode.Parse(searchRes.ResultJson)!.AsObject();
        Assert.Equal("high", searchJson["filter"]!.GetValue<string>());
        Assert.Equal(1, searchJson["count"]!.GetValue<int>());

        // 3. complete_todo strict mode (AllowFuzzyQueryMatch = false) rejects query without todo_id
        var strictCompleteCfg = new AiToolConfig
        {
            ToolId = TodoAiToolExecutor.CompleteTodoToolName,
            Enabled = true,
            ConfigJson = new TodoMatchToolOptions(AllowFuzzyQueryMatch: false).ToJson(),
        };
        var fuzzyBlocked = TodoAiToolExecutor.Execute(
            new AiToolCall("c3", TodoAiToolExecutor.CompleteTodoToolName, """{"query":"上线检查"}"""),
            _repo,
            nowLocal: fixedNow,
            toolConfig: strictCompleteCfg);
        Assert.False(fuzzyBlocked.MutatedTodos);
        var fuzzyErr = JsonNode.Parse(fuzzyBlocked.ResultJson)!["error"]!.GetValue<string>();
        Assert.Contains("严格匹配", fuzzyErr, StringComparison.Ordinal);

        // Exact todo_id still succeeds in strict mode
        var exactOk = TodoAiToolExecutor.Execute(
            new AiToolCall("c4", TodoAiToolExecutor.CompleteTodoToolName, $$"""{"todo_id":"{{createdId}}"}"""),
            _repo,
            nowLocal: fixedNow,
            toolConfig: strictCompleteCfg);
        Assert.True(exactOk.MutatedTodos);

        // 4. web_search DefaultTimeRange is forwarded when model omits time_range
        string? capturedDdgQuery = null;
        var searchService = new WebSearchService(_ => new HttpClient(new StubHandler((req, _) =>
        {
            capturedDdgQuery = req.RequestUri!.Query;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """<html><body><a class="result__a" href="https://example.com/a">Hit</a><a class="result__snippet">Body</a></body></html>""",
                    Encoding.UTF8,
                    "text/html"),
            };
        })));
        var wsCfg = new AiToolConfig
        {
            ToolId = WebSearchAiToolExecutor.WebSearchToolName,
            Enabled = true,
            ConfigJson = new WebSearchToolOptions(DefaultTimeRange: "week").ToJson(),
        };
        await WebSearchAiToolExecutor.ExecuteAsync(
            new AiToolCall("w1", WebSearchAiToolExecutor.WebSearchToolName, """{"query":"dotnet"}"""),
            searchService,
            _repo,
            _protector,
            GlobalChatSettings.Default with { WebSearchEngine = WebSearchEngineIds.DuckDuckGo },
            toolConfig: wsCfg);
        Assert.Contains("df=w", capturedDdgQuery!, StringComparison.Ordinal);

        // 5. fetch_webpage DefaultMaxChars & BlockPrivateNetwork options apply
        using var fetchClient = new HttpClient(new StubHandler((_, _) =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(new string('X', 3000), Encoding.UTF8, "text/plain"),
            }));
        var fetchCfg = new AiToolConfig
        {
            ToolId = WebSearchAiToolExecutor.FetchWebPageToolName,
            Enabled = true,
            ConfigJson = new FetchWebPageToolOptions(DefaultMaxChars: 1100, TimeoutSeconds: 15, BlockPrivateNetwork: false).ToJson(),
        };
        var fetchRes = await WebSearchAiToolExecutor.ExecuteAsync(
            new AiToolCall("w2", WebSearchAiToolExecutor.FetchWebPageToolName, """{"url":"http://127.0.0.1:8080/localdoc"}"""),
            searchService,
            _repo,
            _protector,
            GlobalChatSettings.Default,
            overrideFetchClient: fetchClient,
            toolConfig: fetchCfg);
        var fetchJson = JsonNode.Parse(fetchRes.ResultJson)!.AsObject();
        Assert.True(fetchJson["ok"]!.GetValue<bool>());
        Assert.True(fetchJson["charCount"]!.GetValue<int>() <= 1120);
    }

    [Fact]
    public async Task ChatTaskManager_FiltersDisabledTools_TrimsPromptHint_AndBlocksDisabledExecution()
    {
        using var _ = AppLocalization.BeginScope(AppLanguage.ZhCn);
        // Disable fetch_webpage & create_todo in SQLite
        _repo.SetAiToolEnabled(WebSearchAiToolExecutor.FetchWebPageToolName, false);
        _repo.SetAiToolEnabled(TodoAiToolExecutor.CreateTodoToolName, false);

        var provider = new DisabledToolAttemptFakeProvider();
        var factory = new AiProviderFactory([provider]);
        using var mgr = new ChatTaskManager(
            _repo,
            _protector,
            factory,
            () => GlobalChatSettings.Default with
            {
                EnableTodoToolsInChat = true,
                EnableWebSearchToolsInChat = true,
                StreamThrottleMs = 50,
            },
            () => true);

        var session = mgr.CreateQuickSessionAndSend("试一下调用被停用的工具");
        await WaitUntilAsync(() => !mgr.IsSessionRunning(session.Id), 4000);

        // Only 4 tools should be attached (6 total minus fetch_webpage and create_todo)
        Assert.Equal(2, provider.Requests.Count);
        Assert.Equal(4, provider.Requests[0].Tools!.Count);
        Assert.DoesNotContain(provider.Requests[0].Tools!, t => t.Name == WebSearchAiToolExecutor.FetchWebPageToolName);
        Assert.DoesNotContain(provider.Requests[0].Tools!, t => t.Name == TodoAiToolExecutor.CreateTodoToolName);

        // System prompt must not mention disabled tools
        Assert.DoesNotContain("fetch_webpage", provider.Requests[0].SystemPrompt!, StringComparison.Ordinal);
        Assert.DoesNotContain("create_todo", provider.Requests[0].SystemPrompt!, StringComparison.Ordinal);

        // Model hallucinated calling disabled create_todo => runtime blocked it and did NOT create a Todo
        Assert.Empty(_repo.QueryTodos(filterId: "all"));
        var toolMsg = Assert.Single(provider.Requests[1].Messages, m => m.Role == ChatMessageRole.Tool);
        var blockedErr = JsonNode.Parse(toolMsg.Content)!["error"]!.GetValue<string>();
        Assert.Contains("未启用", blockedErr, StringComparison.Ordinal);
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

    private sealed class DisabledToolAttemptFakeProvider : IAiChatProvider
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
                    ToolCallId: "tc_blocked",
                    ToolName: TodoAiToolExecutor.CreateTodoToolName,
                    ToolArgumentsJson: """{"title":"不应该被创建"}""");
            }
            else
            {
                yield return new AiStreamChunk(AiChunkKind.Content, "收到，该工具已停用。");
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

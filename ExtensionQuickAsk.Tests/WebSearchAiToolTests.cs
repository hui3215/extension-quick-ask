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

public sealed class WebSearchAiToolTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteChatRepository _repo;
    private readonly DpapiSecretProtector _protector = new();

    public WebSearchAiToolTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"quickask_webtool_{Guid.NewGuid():N}.db");
        _repo = new SqliteChatRepository(_dbPath);
        _repo.Initialize();
    }

    [Fact]
    public async Task WebSearchAiToolExecutor_ExecutesWebSearchAndFetchWebPage_AndBlocksSsrf()
    {
        using var _ = AppLocalization.BeginScope(AppLanguage.ZhCn);
        var searchService = new WebSearchService(_ => new HttpClient(new StubHandler((_, _) =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """
                    <rss version="2.0"><channel>
                      <item>
                        <title>C# 14 Release Notes</title>
                        <link>https://learn.microsoft.com/dotnet/csharp/whats-new</link>
                        <description>Field keyword and extension members in C# 14.</description>
                      </item>
                    </channel></rss>
                    """,
                    Encoding.UTF8,
                    "application/xml"),
            })));

        using var fetchClient = new HttpClient(new StubHandler((req, _) =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    "<html><head><title>C# 14 Docs</title></head><body><main><h1>C# 14</h1><p>Extension members and field keyword.</p></main></body></html>",
                    Encoding.UTF8,
                    "text/html"),
            }));

        // 1. web_search
        var searchRes = await WebSearchAiToolExecutor.ExecuteAsync(
            new AiToolCall("ws_1", WebSearchAiToolExecutor.WebSearchToolName, """{"query":"C# 14 new features","max_results":3}"""),
            searchService,
            _repo,
            _protector,
            GlobalChatSettings.Default,
            overrideFetchClient: fetchClient,
            cancellationToken: CancellationToken.None);

        var searchJson = JsonNode.Parse(searchRes.ResultJson)!.AsObject();
        Assert.True(searchJson["ok"]!.GetValue<bool>());
        Assert.Equal(1, searchJson["count"]!.GetValue<int>());
        Assert.Contains("联网搜索", searchRes.DisplayNote, StringComparison.Ordinal);

        // 2. fetch_webpage (public URL)
        var fetchRes = await WebSearchAiToolExecutor.ExecuteAsync(
            new AiToolCall("wf_1", WebSearchAiToolExecutor.FetchWebPageToolName, """{"url":"https://learn.microsoft.com/dotnet/csharp/whats-new","max_chars":4000}"""),
            searchService,
            _repo,
            _protector,
            GlobalChatSettings.Default,
            overrideFetchClient: fetchClient,
            cancellationToken: CancellationToken.None);

        var fetchJson = JsonNode.Parse(fetchRes.ResultJson)!.AsObject();
        Assert.True(fetchJson["ok"]!.GetValue<bool>());
        Assert.Equal("C# 14 Docs", fetchJson["title"]!.GetValue<string>());
        Assert.Contains("Extension members", fetchJson["content"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Contains("网页读取", fetchRes.DisplayNote, StringComparison.Ordinal);

        // 3. fetch_webpage blocks localhost / private network (SSRF protection)
        var ssrfRes = await WebSearchAiToolExecutor.ExecuteAsync(
            new AiToolCall("wf_2", WebSearchAiToolExecutor.FetchWebPageToolName, """{"url":"http://127.0.0.1:8080/admin"}"""),
            searchService,
            _repo,
            _protector,
            GlobalChatSettings.Default,
            overrideFetchClient: fetchClient,
            cancellationToken: CancellationToken.None);

        var ssrfJson = JsonNode.Parse(ssrfRes.ResultJson)!.AsObject();
        Assert.False(ssrfJson["ok"]!.GetValue<bool>());
        Assert.Contains("安全限制", ssrfJson["error"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ChatTaskManager_MultiTurnWebSearchAndFetchLoop_WorksEndToEnd()
    {
        using var _ = AppLocalization.BeginScope(AppLanguage.ZhCn);
        var searchService = new WebSearchService(_ => new HttpClient(new StubHandler((_, _) =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """
                    <rss version="2.0"><channel>
                      <item>
                        <title>.NET 10 Overview</title>
                        <link>https://learn.microsoft.com/dotnet/10</link>
                        <description>Official .NET 10 overview page.</description>
                      </item>
                    </channel></rss>
                    """,
                    Encoding.UTF8,
                    "application/xml"),
            })));

        using var fetchClient = new HttpClient(new StubHandler((_, _) =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    "<html><head><title>.NET 10 Overview</title></head><body><article><p>NativeAOT improvements and JIT speedups.</p></article></body></html>",
                    Encoding.UTF8,
                    "text/html"),
            }));

        var provider = new MultiTurnWebFakeProvider();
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
            () => true,
            attachmentStorage: null,
            webSearchService: searchService,
            overrideWebFetchClient: fetchClient);

        var session = mgr.CreateQuickSessionAndSend("查一下 .NET 10 有哪些亮点");
        await WaitUntilAsync(() => !mgr.IsSessionRunning(session.Id), 5000);

        // Verify 3 rounds: 1) web_search, 2) fetch_webpage, 3) final reply
        Assert.Equal(3, provider.Requests.Count);
        // Combined 4 Todo tools + 2 Web Search tools = 6 tools attached
        Assert.Equal(6, provider.Requests[0].Tools!.Count);
        Assert.Contains(provider.Requests[0].Tools!, t => t.Name == WebSearchAiToolExecutor.WebSearchToolName);
        Assert.Contains(provider.Requests[0].Tools!, t => t.Name == WebSearchAiToolExecutor.FetchWebPageToolName);

        Assert.Contains(provider.Requests[1].Messages, m => m.Role == ChatMessageRole.Tool && m.ToolName == WebSearchAiToolExecutor.WebSearchToolName);
        Assert.Contains(provider.Requests[2].Messages, m => m.Role == ChatMessageRole.Tool && m.ToolName == WebSearchAiToolExecutor.FetchWebPageToolName);

        var assistantMsg = _repo.GetLastMessage(session.Id, ChatMessageRole.Assistant)!;
        var trace = ExecutionTraceCodec.Deserialize(assistantMsg.ExecutionTraceJson);
        Assert.Contains(trace, n => n.Kind == ExecutionTraceNodeKind.WebSearch && n.Status == ExecutionTraceStatus.Completed && n.ResultCount == 1);
        Assert.Contains(trace, n => n.Kind == ExecutionTraceNodeKind.WebFetch && n.Status == ExecutionTraceStatus.Completed && n.Host == "learn.microsoft.com");
        Assert.Contains("NativeAOT", assistantMsg.Content, StringComparison.Ordinal);
        Assert.DoesNotContain("> **联网搜索**", assistantMsg.Content, StringComparison.Ordinal);
        Assert.DoesNotContain("> **网页读取**", assistantMsg.Content, StringComparison.Ordinal);

        var report = _repo.QueryTokenUsageReport(TokenUsageTimeRange.AllTime);
        Assert.Equal(3, report.Overview.TotalRequests);
    }

    [Fact]
    public async Task ChatTaskManager_RespectsSessionToggle_AndForceWebSearchOverride()
    {
        var provider = new CaptureOnlyFakeProvider();
        var factory = new AiProviderFactory([provider]);
        var globalEnabled = true;

        using var mgr = new ChatTaskManager(
            _repo,
            _protector,
            factory,
            () => GlobalChatSettings.Default with
            {
                EnableTodoToolsInChat = false,
                EnableWebSearchToolsInChat = globalEnabled,
                StreamThrottleMs = 50,
            },
            () => true);

        // 1. Disable per-session UseWebSearch => no web tools attached
        var session = mgr.CreateSession();
        mgr.SetSessionUseWebSearch(session.Id, false);
        Assert.False(_repo.GetSession(session.Id)!.UseWebSearch);

        mgr.StartPrompt(session.Id, "普通问答");
        await WaitUntilAsync(() => !mgr.IsSessionRunning(session.Id), 3000);
        Assert.Null(provider.Requests[0].Tools);

        // 2. Global disabled, but explicit /web (forceWebSearch: true) attaches web tools + forced prompt hint
        globalEnabled = false;
        mgr.StartPrompt(session.Id, "最新新闻", forceWebSearch: true);
        await WaitUntilAsync(() => !mgr.IsSessionRunning(session.Id), 3000);

        Assert.NotNull(provider.Requests[1].Tools);
        Assert.Equal(2, provider.Requests[1].Tools!.Count);
        Assert.Contains("/web", provider.Requests[1].SystemPrompt!, StringComparison.Ordinal);
    }

    [Fact]
    public void SqliteRepository_PersistsWebSearchEngineConfigsAndSessionUseWebSearch()
    {
        var all = _repo.GetAllWebSearchEngineConfigs();
        Assert.Equal(WebSearchEngineMetadata.AllEngines.Count, all.Count);

        var tavily = _repo.GetWebSearchEngineConfig(WebSearchEngineIds.Tavily);
        tavily.BaseUrl = "https://proxy.example.com/tavily";
        tavily.EncryptedApiKey = _protector.Protect("tvly-abc-xyz");
        tavily.ApiKeyHint = _protector.CreateDisplayHint("tvly-abc-xyz");
        _repo.SaveWebSearchEngineConfig(tavily);

        var reloaded = _repo.GetWebSearchEngineConfig(WebSearchEngineIds.Tavily);
        Assert.Equal("https://proxy.example.com/tavily", reloaded.BaseUrl);
        Assert.True(reloaded.HasApiKey);
        Assert.Equal("tvly-abc-xyz", _protector.Unprotect(reloaded.EncryptedApiKey!));

        var session = _repo.CreateSession(new ChatSession { Title = "Web Toggle Test", UseWebSearch = false });
        Assert.False(_repo.GetSession(session.Id)!.UseWebSearch);
        _repo.SetSessionUseWebSearch(session.Id, true);
        Assert.True(_repo.GetSession(session.Id)!.UseWebSearch);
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

    private sealed class MultiTurnWebFakeProvider : IAiChatProvider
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
                    ToolCallId: "tc_search",
                    ToolName: WebSearchAiToolExecutor.WebSearchToolName,
                    ToolArgumentsJson: """{"query":".NET 10 overview"}""");
                yield return new AiStreamChunk(AiChunkKind.Usage, string.Empty, InputTokens: 100, OutputTokens: 20);
            }
            else if (Requests.Count == 2)
            {
                yield return new AiStreamChunk(
                    AiChunkKind.ToolCall,
                    string.Empty,
                    ToolCallId: "tc_fetch",
                    ToolName: WebSearchAiToolExecutor.FetchWebPageToolName,
                    ToolArgumentsJson: """{"url":"https://learn.microsoft.com/dotnet/10"}""");
                yield return new AiStreamChunk(AiChunkKind.Usage, string.Empty, InputTokens: 180, OutputTokens: 25);
            }
            else
            {
                yield return new AiStreamChunk(AiChunkKind.Content, "根据 [.NET 10 Overview](https://learn.microsoft.com/dotnet/10)，主要亮点包括 NativeAOT 增强与 JIT 加速。");
                yield return new AiStreamChunk(AiChunkKind.Usage, string.Empty, InputTokens: 240, OutputTokens: 45);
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

    private sealed class CaptureOnlyFakeProvider : IAiChatProvider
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
            yield return new AiStreamChunk(AiChunkKind.Content, "OK");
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

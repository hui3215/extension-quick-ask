using System.Net;
using System.Text;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Security;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Core.Storage;
using Microsoft.Data.Sqlite;
using Xunit;

namespace ExtensionQuickAsk.Tests;

public sealed class WebSearchServiceTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteChatRepository _repo;
    private readonly DpapiSecretProtector _protector = new();

    public WebSearchServiceTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"quickask_websearch_{Guid.NewGuid():N}.db");
        _repo = new SqliteChatRepository(_dbPath);
        _repo.Initialize();
    }

    [Fact]
    public void ParseBingRss_UnwrapsRedirectUrls_DecodesEntities_AndDeduplicates()
    {
        var realTarget = "https://learn.microsoft.com/en-us/dotnet/core/whats-new/dotnet-10";
        var b64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(realTarget))
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
        var bingCkLink = $"https://www.bing.com/ck/a?!&&p=abc&u=a1{b64}&ntb=1";

        var rss = $"""
            <?xml version="1.0" encoding="utf-8"?>
            <rss version="2.0">
              <channel>
                <title>.NET 10 - Bing</title>
                <item>
                  <title>What&apos;s new in .NET 10 &amp; C# 14</title>
                  <link>{WebUtility.HtmlEncode(bingCkLink)}</link>
                  <description>Explore performance &amp; AOT updates in .NET 10.</description>
                  <pubDate>Sun, 13 Dec 2026 08:00:00 GMT</pubDate>
                </item>
                <item>
                  <title>Duplicate Entry</title>
                  <link>{WebUtility.HtmlEncode(realTarget + "/")}</link>
                  <description>Should be deduplicated.</description>
                </item>
                <item>
                  <title>Official Blog</title>
                  <link>https://devblogs.microsoft.com/dotnet/</link>
                  <description>Dotnet engineering blog.</description>
                </item>
              </channel>
            </rss>
            """;

        var items = WebSearchService.ParseBingRss(rss, maxResults: 5);
        Assert.Equal(2, items.Count);
        Assert.Equal("What's new in .NET 10 & C# 14", items[0].Title);
        Assert.Equal(realTarget, items[0].Url);
        Assert.Equal("learn.microsoft.com", items[0].Source);
        Assert.Contains("AOT updates", items[0].Snippet, StringComparison.Ordinal);
        Assert.Equal("https://devblogs.microsoft.com/dotnet/", items[1].Url);
    }

    [Fact]
    public void ParseDuckDuckGoHtml_UnwrapsUddgUrls_WithAnyAttributeOrder()
    {
        const string html = """
            <html><body>
              <div class="result">
                <a class="result__a" href="//duckduckgo.com/l/?uddg=https%3A%2F%2Fdocs.python.org%2F3%2F&amp;rut=123">Python <b>3</b> Docs</a>
                <a class="result__snippet">Official <b>Python</b> documentation &amp; tutorials.</a>
              </div>
              <div class="result">
                <a href="https://example.org/news" class="result__a">Reversed Attr Order</a>
                <div class="result__snippet">Second snippet content.</div>
              </div>
            </body></html>
            """;

        var items = WebSearchService.ParseDuckDuckGoHtml(html, maxResults: 5);
        Assert.Equal(2, items.Count);
        Assert.Equal("https://docs.python.org/3/", items[0].Url);
        Assert.Equal("Python 3 Docs", items[0].Title);
        Assert.Equal("Official Python documentation & tutorials.", items[0].Snippet);
        Assert.Equal("https://example.org/news", items[1].Url);
        Assert.Equal("Reversed Attr Order", items[1].Title);
    }

    [Fact]
    public async Task SearchAuto_FallsBackToDuckDuckGo_WhenBingFails()
    {
        var requestedHosts = new List<string>();
        var service = new WebSearchService(_ => new HttpClient(new StubHandler((req, _) =>
        {
            requestedHosts.Add(req.RequestUri!.Host);
            if (req.RequestUri.Host.Contains("bing.com", StringComparison.OrdinalIgnoreCase))
            {
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            }

            const string ddgHtml = """
                <html><body>
                  <a class="result__a" href="//duckduckgo.com/l/?uddg=https%3A%2F%2Fdotnet.microsoft.com%2F">Microsoft .NET</a>
                  <a class="result__snippet">Free, cross-platform, open source developer platform.</a>
                </body></html>
                """;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(ddgHtml, Encoding.UTF8, "text/html"),
            };
        })));

        var resp = await service.SearchAsync(
            new WebSearchQuery("dotnet", MaxResults: 3),
            _repo,
            _protector,
            GlobalChatSettings.Default with { WebSearchEngine = WebSearchEngineIds.Auto });

        Assert.True(resp.Success);
        Assert.Equal(WebSearchEngineIds.DuckDuckGo, resp.EngineId);
        Assert.Single(resp.Results);
        Assert.Equal("https://dotnet.microsoft.com/", resp.Results[0].Url);
        Assert.Equal(2, requestedHosts.Count);
    }

    [Fact]
    public async Task ApiEngines_SendProperAuthAndParseResults_AndReportMissingKey()
    {
        // 1. Missing API key returns friendly error without making network calls
        var networkCalls = 0;
        var missingKeyService = new WebSearchService(_ => new HttpClient(new StubHandler((_, _) =>
        {
            networkCalls++;
            return new HttpResponseMessage(HttpStatusCode.OK);
        })));

        var missingResp = await missingKeyService.SearchAsync(
            new WebSearchQuery("test"),
            _repo,
            _protector,
            GlobalChatSettings.Default with { WebSearchEngine = WebSearchEngineIds.Tavily });
        Assert.False(missingResp.Success);
        Assert.Contains("Tavily", missingResp.ErrorMessage!, StringComparison.Ordinal);
        Assert.Equal(0, networkCalls);

        // 2. Tavily
        await AssertEngineApiAsync(
            WebSearchEngineIds.Tavily,
            "tvly-secret-123",
            (req, body) =>
            {
                Assert.Equal(HttpMethod.Post, req.Method);
                Assert.Equal("Bearer", req.Headers.Authorization?.Scheme);
                Assert.Contains("tvly-secret-123", body, StringComparison.Ordinal);
                Assert.Contains("\"time_range\":\"week\"", body, StringComparison.Ordinal);
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        """{"answer":"Tavily summary.","results":[{"title":"T1","url":"https://a.test/1","content":"Snippet 1","published_date":"2026-12-10"}]}""",
                        Encoding.UTF8,
                        "application/json"),
                };
            },
            expectedUrl: "https://a.test/1",
            expectedSummary: "Tavily summary.");

        // 3. Brave
        await AssertEngineApiAsync(
            WebSearchEngineIds.Brave,
            "BSA-key-456",
            (req, _) =>
            {
                Assert.Equal(HttpMethod.Get, req.Method);
                Assert.Equal("BSA-key-456", req.Headers.GetValues("X-Subscription-Token").Single());
                Assert.Contains("freshness=pw", req.RequestUri!.Query, StringComparison.Ordinal);
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        """{"web":{"results":[{"title":"Brave <b>Hit</b>","url":"https://b.test/1","description":"Brave desc","age":"2 days ago"}]}}""",
                        Encoding.UTF8,
                        "application/json"),
                };
            },
            expectedUrl: "https://b.test/1",
            expectedSummary: null);

        // 4. Serper
        await AssertEngineApiAsync(
            WebSearchEngineIds.Serper,
            "serper-key-789",
            (req, body) =>
            {
                Assert.Equal("serper-key-789", req.Headers.GetValues("X-API-KEY").Single());
                Assert.Contains("\"tbs\":\"qdr:w\"", body, StringComparison.Ordinal);
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        """{"answerBox":{"answer":"42"},"organic":[{"title":"Google Result","link":"https://g.test/1","snippet":"Google snippet","date":"Dec 12, 2026"}]}""",
                        Encoding.UTF8,
                        "application/json"),
                };
            },
            expectedUrl: "https://g.test/1",
            expectedSummary: "42");

        // 5. Bocha
        await AssertEngineApiAsync(
            WebSearchEngineIds.Bocha,
            "bocha-key-001",
            (req, body) =>
            {
                Assert.Equal("Bearer", req.Headers.Authorization?.Scheme);
                Assert.Equal("bocha-key-001", req.Headers.Authorization?.Parameter);
                Assert.Contains("\"freshness\":\"oneWeek\"", body, StringComparison.Ordinal);
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        """{"code":200,"data":{"webPages":{"value":[{"name":"博查结果","url":"https://cn.test/1","summary":"中文摘要","siteName":"测试站"}]}}}""",
                        Encoding.UTF8,
                        "application/json"),
                };
            },
            expectedUrl: "https://cn.test/1",
            expectedSummary: null);

        // 6. SearXNG (custom base URL, no API key required)
        var searxCfg = _repo.GetWebSearchEngineConfig(WebSearchEngineIds.SearXng);
        searxCfg.BaseUrl = "https://search.myhost.example";
        _repo.SaveWebSearchEngineConfig(searxCfg);

        var searxService = new WebSearchService(_ => new HttpClient(new StubHandler((req, _) =>
        {
            Assert.StartsWith("https://search.myhost.example/search?", req.RequestUri!.AbsoluteUri, StringComparison.Ordinal);
            Assert.Contains("format=json", req.RequestUri.Query, StringComparison.Ordinal);
            Assert.Contains("time_range=week", req.RequestUri.Query, StringComparison.Ordinal);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"results":[{"title":"SearXNG Hit","url":"https://sx.test/1","content":"Private search content","engine":"wikipedia"}]}""",
                    Encoding.UTF8,
                    "application/json"),
            };
        })));

        var searxResp = await searxService.SearchAsync(
            new WebSearchQuery("test", MaxResults: 3, TimeRange: "week"),
            _repo,
            _protector,
            GlobalChatSettings.Default with { WebSearchEngine = WebSearchEngineIds.SearXng });
        Assert.True(searxResp.Success);
        Assert.Single(searxResp.Results);
        Assert.Equal("https://sx.test/1", searxResp.Results[0].Url);
        Assert.Equal("wikipedia", searxResp.Results[0].Source);
    }

    [Fact]
    public async Task TestEngineAsync_ReportsSuccessAndHitCount()
    {
        using var _ = AppLocalization.BeginScope(AppLanguage.ZhCn);
        var service = new WebSearchService(_ => new HttpClient(new StubHandler((_, _) =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """
                    <rss version="2.0"><channel>
                      <item><title>.NET</title><link>https://dotnet.microsoft.com/</link><description>Official site</description></item>
                    </channel></rss>
                    """,
                    Encoding.UTF8,
                    "application/xml"),
            })));

        var testRes = await service.TestEngineAsync(
            WebSearchEngineMetadata.CreateDefaultConfig(WebSearchEngineIds.Bing),
            string.Empty,
            GlobalChatSettings.Default);

        Assert.True(testRes.Success);
        Assert.Contains("命中 1 条", testRes.Message, StringComparison.Ordinal);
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

    private async Task AssertEngineApiAsync(
        string engineId,
        string apiKey,
        Func<HttpRequestMessage, string, HttpResponseMessage> handler,
        string expectedUrl,
        string? expectedSummary)
    {
        var cfg = _repo.GetWebSearchEngineConfig(engineId);
        cfg.EncryptedApiKey = _protector.Protect(apiKey);
        cfg.ApiKeyHint = _protector.CreateDisplayHint(apiKey);
        _repo.SaveWebSearchEngineConfig(cfg);

        var service = new WebSearchService(_ => new HttpClient(new StubHandler(handler)));
        var resp = await service.SearchAsync(
            new WebSearchQuery("hello world", MaxResults: 4, TimeRange: "week"),
            _repo,
            _protector,
            GlobalChatSettings.Default with { WebSearchEngine = engineId });

        Assert.True(resp.Success, resp.ErrorMessage);
        Assert.Equal(engineId, resp.EngineId);
        Assert.Single(resp.Results);
        Assert.Equal(expectedUrl, resp.Results[0].Url);
        if (expectedSummary is not null)
        {
            Assert.Equal(expectedSummary, resp.AnswerSummary);
        }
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

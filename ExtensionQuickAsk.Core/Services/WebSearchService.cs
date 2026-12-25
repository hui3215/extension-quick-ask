using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using ExtensionQuickAsk.Core.Localization;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Providers;
using ExtensionQuickAsk.Core.Security;
using ExtensionQuickAsk.Core.Storage;
using ExtensionQuickAsk.Core.Utilities;

namespace ExtensionQuickAsk.Core.Services;

public sealed record WebSearchQuery(
    string Query,
    int MaxResults = 5,
    string? TimeRange = null);

public sealed record WebSearchResultItem(
    string Title,
    string Url,
    string Snippet,
    string? PublishedDate = null,
    string? Source = null);

public sealed record WebSearchResponse(
    bool Success,
    string Query,
    string EngineId,
    string EngineDisplayName,
    IReadOnlyList<WebSearchResultItem> Results,
    string? AnswerSummary = null,
    string? ErrorMessage = null,
    long ElapsedMs = 0);

public sealed partial class WebSearchService
{
    private const int DefaultTimeoutSeconds = 15;
    private const int MaxSnippetChars = 450;
    private const int MaxSummaryChars = 1200;
    private const string BrowserUserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";

    private readonly Func<GlobalChatSettings, HttpClient>? _httpClientFactory;

    public WebSearchService(Func<GlobalChatSettings, HttpClient>? httpClientFactory = null)
    {
        _httpClientFactory = httpClientFactory;
    }

    public Task<WebSearchResponse> SearchAsync(
        WebSearchQuery request,
        IWebSearchConfigRepository configRepository,
        ISecretProtector secretProtector,
        GlobalChatSettings settings,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(configRepository);
        ArgumentNullException.ThrowIfNull(secretProtector);
        ArgumentNullException.ThrowIfNull(settings);

        var engineId = WebSearchEngineMetadata.NormalizeEngineId(settings.WebSearchEngine);
        var config = configRepository.GetWebSearchEngineConfig(engineId);
        var apiKey = !string.IsNullOrWhiteSpace(config.EncryptedApiKey)
            ? secretProtector.Unprotect(config.EncryptedApiKey)
            : string.Empty;

        return SearchWithConfigAsync(request, config, apiKey, settings, configRepository, cancellationToken);
    }

    public async Task<WebSearchResponse> SearchWithConfigAsync(
        WebSearchQuery request,
        WebSearchEngineConfig config,
        string apiKey,
        GlobalChatSettings settings,
        IWebSearchConfigRepository? configRepository = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(settings);

        var trimmedQuery = request.Query?.Trim() ?? string.Empty;
        var engineId = WebSearchEngineMetadata.NormalizeEngineId(config.EngineId);
        var engineShort = WebSearchEngineMetadata.GetShortName(engineId);
        if (string.IsNullOrWhiteSpace(trimmedQuery))
        {
            return new WebSearchResponse(false, string.Empty, engineId, engineShort, [], ErrorMessage: CoreStrings.WebSearchQueryEmpty);
        }

        var normalizedReq = new WebSearchQuery(
            Query: trimmedQuery,
            MaxResults: Math.Clamp(request.MaxResults <= 0 ? settings.WebSearchMaxResults : request.MaxResults, 1, 10),
            TimeRange: NormalizeTimeRange(request.TimeRange));

        var sw = Stopwatch.StartNew();
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(DefaultTimeoutSeconds));

        try
        {
            var response = engineId switch
            {
                WebSearchEngineIds.Auto => await SearchAutoAsync(normalizedReq, settings, configRepository, timeoutCts.Token).ConfigureAwait(false),
                WebSearchEngineIds.Bing => await SearchBingRssAsync(normalizedReq, config.BaseUrl, settings, timeoutCts.Token).ConfigureAwait(false),
                WebSearchEngineIds.DuckDuckGo => await SearchDuckDuckGoAsync(normalizedReq, config.BaseUrl, settings, timeoutCts.Token).ConfigureAwait(false),
                WebSearchEngineIds.Tavily => await SearchTavilyAsync(normalizedReq, config.BaseUrl, apiKey, settings, timeoutCts.Token).ConfigureAwait(false),
                WebSearchEngineIds.Brave => await SearchBraveAsync(normalizedReq, config.BaseUrl, apiKey, settings, timeoutCts.Token).ConfigureAwait(false),
                WebSearchEngineIds.Serper => await SearchSerperAsync(normalizedReq, config.BaseUrl, apiKey, settings, timeoutCts.Token).ConfigureAwait(false),
                WebSearchEngineIds.Bocha => await SearchBochaAsync(normalizedReq, config.BaseUrl, apiKey, settings, timeoutCts.Token).ConfigureAwait(false),
                WebSearchEngineIds.SearXng => await SearchSearXngAsync(normalizedReq, config.BaseUrl, apiKey, settings, timeoutCts.Token).ConfigureAwait(false),
                _ => await SearchAutoAsync(normalizedReq, settings, configRepository, timeoutCts.Token).ConfigureAwait(false),
            };

            sw.Stop();
            return response with { ElapsedMs = sw.ElapsedMilliseconds };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            sw.Stop();
            DiagnosticLogger.LogWarning("WebSearch", $"Timeout engine={engineId} elapsed={sw.ElapsedMilliseconds}ms");
            return new WebSearchResponse(
                false,
                trimmedQuery,
                engineId,
                engineShort,
                [],
                ErrorMessage: CoreStrings.WebSearchTimeout(engineShort, DefaultTimeoutSeconds),
                ElapsedMs: sw.ElapsedMilliseconds);
        }
        catch (Exception ex)
        {
            sw.Stop();
            DiagnosticLogger.LogError("WebSearch", $"Search failed engine={engineId} elapsed={sw.ElapsedMilliseconds}ms", ex);
            return new WebSearchResponse(
                false,
                trimmedQuery,
                engineId,
                engineShort,
                [],
                ErrorMessage: CoreStrings.WebSearchFailedWithReason(engineShort, SanitizeMessage(ex.Message)),
                ElapsedMs: sw.ElapsedMilliseconds);
        }
    }

    public async Task<ConnectionTestResult> TestEngineAsync(
        WebSearchEngineConfig config,
        string apiKey,
        GlobalChatSettings settings,
        IWebSearchConfigRepository? configRepository = null,
        CancellationToken cancellationToken = default)
    {
        var result = await SearchWithConfigAsync(
            new WebSearchQuery("Microsoft .NET", MaxResults: 3),
            config,
            apiKey,
            settings,
            configRepository,
            cancellationToken).ConfigureAwait(false);

        if (!result.Success)
        {
            return new ConnectionTestResult(false, result.ErrorMessage ?? CoreStrings.WebSearchTestFailedFallback, result.ElapsedMs);
        }

        if (result.Results.Count == 0)
        {
            return new ConnectionTestResult(
                false,
                CoreStrings.WebSearchTestEmpty(result.EngineDisplayName, result.ElapsedMs),
                result.ElapsedMs,
                200);
        }

        return new ConnectionTestResult(
            true,
            CoreStrings.WebSearchTestPassed(result.EngineDisplayName, result.Results.Count, result.ElapsedMs),
            result.ElapsedMs,
            200);
    }

    private HttpClient ResolveHttpClient(GlobalChatSettings settings) =>
        _httpClientFactory is not null ? _httpClientFactory(settings) : AiProviderBase.GetPooledHttpClient(settings);

    private async Task<WebSearchResponse> SearchAutoAsync(
        WebSearchQuery request,
        GlobalChatSettings settings,
        IWebSearchConfigRepository? configRepository,
        CancellationToken ct)
    {
        var bingBase = configRepository?.GetWebSearchEngineConfig(WebSearchEngineIds.Bing).BaseUrl;
        var bingResult = await SearchBingRssAsync(request, bingBase, settings, ct).ConfigureAwait(false);
        if (bingResult.Success && bingResult.Results.Count > 0)
        {
            return bingResult;
        }

        var ddgBase = configRepository?.GetWebSearchEngineConfig(WebSearchEngineIds.DuckDuckGo).BaseUrl;
        var ddgResult = await SearchDuckDuckGoAsync(request, ddgBase, settings, ct).ConfigureAwait(false);
        if (ddgResult.Success && ddgResult.Results.Count > 0)
        {
            return ddgResult;
        }

        var combinedError = !string.IsNullOrWhiteSpace(bingResult.ErrorMessage) && !string.IsNullOrWhiteSpace(ddgResult.ErrorMessage)
            ? CoreStrings.WebSearchAutoBothFailed(bingResult.ErrorMessage, ddgResult.ErrorMessage)
            : ddgResult.ErrorMessage ?? bingResult.ErrorMessage ?? CoreStrings.WebSearchNoResults;

        return new WebSearchResponse(
            false,
            request.Query,
            WebSearchEngineIds.Auto,
            WebSearchEngineMetadata.GetShortName(WebSearchEngineIds.Auto),
            [],
            ErrorMessage: combinedError);
    }

    private async Task<WebSearchResponse> SearchBingRssAsync(
        WebSearchQuery request,
        string? configuredBaseUrl,
        GlobalChatSettings settings,
        CancellationToken ct)
    {
        var baseUrl = ResolveBaseUrl(configuredBaseUrl, WebSearchEngineIds.Bing);
        var sep = baseUrl.Contains('?', StringComparison.Ordinal) ? '&' : '?';
        var effectiveQuery = ApplyFreshnessHintForBing(request.Query, request.TimeRange);
        var url = $"{baseUrl}{sep}q={Uri.EscapeDataString(effectiveQuery)}&format=rss&count={Math.Min(request.MaxResults + 3, 15)}";

        var client = ResolveHttpClient(settings);
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.TryAddWithoutValidation("User-Agent", BrowserUserAgent);
        req.Headers.TryAddWithoutValidation("Accept", "application/rss+xml, application/xml, text/xml;q=0.9, */*;q=0.5");

        using var resp = await client.SendAsync(req, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            return Fail(request.Query, WebSearchEngineIds.Bing, CoreStrings.WebSearchHttpErrorCheckProxy((int)resp.StatusCode));
        }

        var xmlText = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        var parsed = ParseBingRss(xmlText, request.MaxResults);
        return new WebSearchResponse(
            Success: true,
            Query: request.Query,
            EngineId: WebSearchEngineIds.Bing,
            EngineDisplayName: WebSearchEngineMetadata.GetShortName(WebSearchEngineIds.Bing),
            Results: parsed);
    }

    private async Task<WebSearchResponse> SearchDuckDuckGoAsync(
        WebSearchQuery request,
        string? configuredBaseUrl,
        GlobalChatSettings settings,
        CancellationToken ct)
    {
        var baseUrl = ResolveBaseUrl(configuredBaseUrl, WebSearchEngineIds.DuckDuckGo);
        var sep = baseUrl.Contains('?', StringComparison.Ordinal) ? '&' : '?';
        var dfParam = request.TimeRange switch
        {
            "day" => "&df=d",
            "week" => "&df=w",
            "month" => "&df=m",
            "year" => "&df=y",
            _ => string.Empty,
        };
        var url = $"{baseUrl}{sep}q={Uri.EscapeDataString(request.Query)}{dfParam}";

        var client = ResolveHttpClient(settings);
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.TryAddWithoutValidation("User-Agent", BrowserUserAgent);
        req.Headers.TryAddWithoutValidation("Accept", "text/html,application/xhtml+xml;q=0.9,*/*;q=0.8");
        req.Headers.TryAddWithoutValidation("Accept-Language", AppLocalization.IsZh ? "zh-CN,zh;q=0.9,en;q=0.8" : "en-US,en;q=0.9");

        using var resp = await client.SendAsync(req, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false);
        if (resp.StatusCode == HttpStatusCode.Accepted)
        {
            return Fail(request.Query, WebSearchEngineIds.DuckDuckGo, CoreStrings.WebSearchDdgRateLimited);
        }

        if (!resp.IsSuccessStatusCode)
        {
            return Fail(request.Query, WebSearchEngineIds.DuckDuckGo, CoreStrings.WebSearchHttpErrorCheckProxy((int)resp.StatusCode));
        }

        var html = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (html.Contains("anomaly-modal", StringComparison.OrdinalIgnoreCase) ||
            html.Contains("bots use DuckDuckGo", StringComparison.OrdinalIgnoreCase))
        {
            return Fail(request.Query, WebSearchEngineIds.DuckDuckGo, CoreStrings.WebSearchDdgChallenge);
        }

        var parsed = ParseDuckDuckGoHtml(html, request.MaxResults);
        return new WebSearchResponse(
            Success: true,
            Query: request.Query,
            EngineId: WebSearchEngineIds.DuckDuckGo,
            EngineDisplayName: WebSearchEngineMetadata.GetShortName(WebSearchEngineIds.DuckDuckGo),
            Results: parsed);
    }

    private async Task<WebSearchResponse> SearchTavilyAsync(
        WebSearchQuery request,
        string? configuredBaseUrl,
        string apiKey,
        GlobalChatSettings settings,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return MissingKeyError(request.Query, WebSearchEngineIds.Tavily);
        }

        var endpoint = ResolveBaseUrl(configuredBaseUrl, WebSearchEngineIds.Tavily);
        var payload = new JsonObject
        {
            ["api_key"] = apiKey.Trim(),
            ["query"] = request.Query,
            ["max_results"] = request.MaxResults,
            ["search_depth"] = "basic",
            ["include_answer"] = true,
        };
        if (!string.IsNullOrEmpty(request.TimeRange))
        {
            payload["time_range"] = request.TimeRange;
        }

        var client = ResolveHttpClient(settings);
        using var req = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());

        using var resp = await client.SendAsync(req, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false);
        var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            return Fail(request.Query, WebSearchEngineIds.Tavily, FormatApiHttpError((int)resp.StatusCode, body));
        }

        return ParseTavilyJson(request.Query, body, request.MaxResults);
    }

    private async Task<WebSearchResponse> SearchBraveAsync(
        WebSearchQuery request,
        string? configuredBaseUrl,
        string apiKey,
        GlobalChatSettings settings,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return MissingKeyError(request.Query, WebSearchEngineIds.Brave);
        }

        var endpoint = ResolveBaseUrl(configuredBaseUrl, WebSearchEngineIds.Brave);
        var sep = endpoint.Contains('?', StringComparison.Ordinal) ? '&' : '?';
        var freshness = request.TimeRange switch
        {
            "day" => "&freshness=pd",
            "week" => "&freshness=pw",
            "month" => "&freshness=pm",
            "year" => "&freshness=py",
            _ => string.Empty,
        };
        var url = $"{endpoint}{sep}q={Uri.EscapeDataString(request.Query)}&count={request.MaxResults}{freshness}";

        var client = ResolveHttpClient(settings);
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        req.Headers.TryAddWithoutValidation("X-Subscription-Token", apiKey.Trim());

        using var resp = await client.SendAsync(req, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false);
        var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            return Fail(request.Query, WebSearchEngineIds.Brave, FormatApiHttpError((int)resp.StatusCode, body));
        }

        return ParseBraveJson(request.Query, body, request.MaxResults);
    }

    private async Task<WebSearchResponse> SearchSerperAsync(
        WebSearchQuery request,
        string? configuredBaseUrl,
        string apiKey,
        GlobalChatSettings settings,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return MissingKeyError(request.Query, WebSearchEngineIds.Serper);
        }

        var endpoint = ResolveBaseUrl(configuredBaseUrl, WebSearchEngineIds.Serper);
        var payload = new JsonObject
        {
            ["q"] = request.Query,
            ["num"] = request.MaxResults,
        };
        var tbs = request.TimeRange switch
        {
            "day" => "qdr:d",
            "week" => "qdr:w",
            "month" => "qdr:m",
            "year" => "qdr:y",
            _ => null,
        };
        if (tbs is not null)
        {
            payload["tbs"] = tbs;
        }

        var client = ResolveHttpClient(settings);
        using var req = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        req.Headers.TryAddWithoutValidation("X-API-KEY", apiKey.Trim());

        using var resp = await client.SendAsync(req, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false);
        var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            return Fail(request.Query, WebSearchEngineIds.Serper, FormatApiHttpError((int)resp.StatusCode, body));
        }

        return ParseSerperJson(request.Query, body, request.MaxResults);
    }

    private async Task<WebSearchResponse> SearchBochaAsync(
        WebSearchQuery request,
        string? configuredBaseUrl,
        string apiKey,
        GlobalChatSettings settings,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return MissingKeyError(request.Query, WebSearchEngineIds.Bocha);
        }

        var endpoint = ResolveBaseUrl(configuredBaseUrl, WebSearchEngineIds.Bocha);
        var freshness = request.TimeRange switch
        {
            "day" => "oneDay",
            "week" => "oneWeek",
            "month" => "oneMonth",
            "year" => "oneYear",
            _ => "noLimit",
        };
        var payload = new JsonObject
        {
            ["query"] = request.Query,
            ["count"] = request.MaxResults,
            ["summary"] = true,
            ["freshness"] = freshness,
        };

        var client = ResolveHttpClient(settings);
        using var req = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());

        using var resp = await client.SendAsync(req, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false);
        var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            return Fail(request.Query, WebSearchEngineIds.Bocha, FormatApiHttpError((int)resp.StatusCode, body));
        }

        return ParseBochaJson(request.Query, body, request.MaxResults);
    }

    private async Task<WebSearchResponse> SearchSearXngAsync(
        WebSearchQuery request,
        string? configuredBaseUrl,
        string apiKey,
        GlobalChatSettings settings,
        CancellationToken ct)
    {
        var rawBase = configuredBaseUrl?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(rawBase) || !Uri.TryCreate(rawBase, UriKind.Absolute, out _))
        {
            return Fail(request.Query, WebSearchEngineIds.SearXng, CoreStrings.WebSearchMissingSearXngUrl);
        }

        var trimmed = rawBase.TrimEnd('/');
        var searchEndpoint = trimmed.EndsWith("/search", StringComparison.OrdinalIgnoreCase)
            ? trimmed
            : $"{trimmed}/search";
        var timeParam = !string.IsNullOrEmpty(request.TimeRange)
            ? $"&time_range={Uri.EscapeDataString(request.TimeRange)}"
            : string.Empty;
        var url = $"{searchEndpoint}?q={Uri.EscapeDataString(request.Query)}&format=json{timeParam}";

        var client = ResolveHttpClient(settings);
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        req.Headers.TryAddWithoutValidation("User-Agent", BrowserUserAgent);
        if (!string.IsNullOrWhiteSpace(apiKey))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());
        }

        using var resp = await client.SendAsync(req, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false);
        var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            return Fail(request.Query, WebSearchEngineIds.SearXng, FormatApiHttpError((int)resp.StatusCode, body));
        }

        return ParseSearXngJson(request.Query, body, request.MaxResults);
    }

    public static IReadOnlyList<WebSearchResultItem> ParseBingRss(string xmlText, int maxResults)
    {
        if (string.IsNullOrWhiteSpace(xmlText))
        {
            return [];
        }

        XDocument doc;
        try
        {
            var readerSettings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
            };
            using var sr = new StringReader(xmlText);
            using var xr = XmlReader.Create(sr, readerSettings);
            doc = XDocument.Load(xr);
        }
        catch
        {
            return [];
        }

        var items = new List<WebSearchResultItem>();
        foreach (var item in doc.Descendants("item"))
        {
            var title = CleanText(item.Element("title")?.Value);
            var rawLink = item.Element("link")?.Value?.Trim() ?? string.Empty;
            var link = UnwrapBingRedirectUrl(rawLink);
            var description = CleanText(item.Element("description")?.Value);
            var pubDate = CleanText(item.Element("pubDate")?.Value);

            if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(link))
            {
                continue;
            }

            items.Add(new WebSearchResultItem(
                Title: title,
                Url: link,
                Snippet: Truncate(description, MaxSnippetChars),
                PublishedDate: string.IsNullOrWhiteSpace(pubDate) ? null : pubDate,
                Source: TryGetHost(link)));
        }

        return DeduplicateAndLimit(items, maxResults);
    }

    public static IReadOnlyList<WebSearchResultItem> ParseDuckDuckGoHtml(string html, int maxResults)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return [];
        }

        var titleMatches = DdgResultLinkRegex().Matches(html);
        var snippetMatches = DdgResultSnippetRegex().Matches(html);
        var items = new List<WebSearchResultItem>(titleMatches.Count);

        for (var i = 0; i < titleMatches.Count; i++)
        {
            var attrs = titleMatches[i].Groups[1].Value;
            var hrefMatch = HrefAttrRegex().Match(attrs);
            if (!hrefMatch.Success)
            {
                continue;
            }

            var rawHref = WebUtility.HtmlDecode(hrefMatch.Groups[1].Value.Trim());
            var url = UnwrapDuckDuckGoRedirectUrl(rawHref);
            var title = CleanHtmlFragment(titleMatches[i].Groups[2].Value);
            var snippet = i < snippetMatches.Count
                ? CleanHtmlFragment(snippetMatches[i].Groups[1].Value)
                : string.Empty;

            if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(url))
            {
                continue;
            }

            items.Add(new WebSearchResultItem(
                Title: title,
                Url: url,
                Snippet: Truncate(snippet, MaxSnippetChars),
                Source: TryGetHost(url)));
        }

        return DeduplicateAndLimit(items, maxResults);
    }

    public static string UnwrapBingRedirectUrl(string rawUrl)
    {
        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            return string.Empty;
        }

        var decoded = WebUtility.HtmlDecode(rawUrl.Trim());
        if (!Uri.TryCreate(decoded, UriKind.Absolute, out var uri))
        {
            return decoded;
        }

        if (uri.Host.EndsWith("bing.com", StringComparison.OrdinalIgnoreCase) &&
            uri.AbsolutePath.StartsWith("/ck/a", StringComparison.OrdinalIgnoreCase))
        {
            var uParam = ExtractQueryParam(uri.Query, "u");
            if (!string.IsNullOrWhiteSpace(uParam) && uParam.StartsWith("a1", StringComparison.Ordinal))
            {
                var b64 = uParam[2..].Replace('-', '+').Replace('_', '/');
                var mod = b64.Length % 4;
                if (mod == 2)
                {
                    b64 += "==";
                }
                else if (mod == 3)
                {
                    b64 += "=";
                }

                try
                {
                    var realUrl = Encoding.UTF8.GetString(Convert.FromBase64String(b64));
                    if (Uri.TryCreate(realUrl, UriKind.Absolute, out var target) &&
                        target.Scheme is "http" or "https")
                    {
                        return target.AbsoluteUri;
                    }
                }
                catch
                {
                    // Fall back to original link if base64 payload isn't standard
                }
            }
        }

        return uri.AbsoluteUri;
    }

    public static string UnwrapDuckDuckGoRedirectUrl(string rawHref)
    {
        if (string.IsNullOrWhiteSpace(rawHref))
        {
            return string.Empty;
        }

        var normalized = rawHref.StartsWith("//", StringComparison.Ordinal) ? "https:" + rawHref : rawHref;
        if (!Uri.TryCreate(normalized, UriKind.Absolute, out var uri))
        {
            return string.Empty;
        }

        if (uri.Host.EndsWith("duckduckgo.com", StringComparison.OrdinalIgnoreCase) &&
            uri.AbsolutePath.StartsWith("/l/", StringComparison.OrdinalIgnoreCase))
        {
            var uddg = ExtractQueryParam(uri.Query, "uddg");
            if (!string.IsNullOrWhiteSpace(uddg) &&
                Uri.TryCreate(uddg, UriKind.Absolute, out var target) &&
                target.Scheme is "http" or "https")
            {
                return target.AbsoluteUri;
            }
        }

        return uri.Scheme is "http" or "https" ? uri.AbsoluteUri : string.Empty;
    }

    private static WebSearchResponse ParseTavilyJson(string query, string json, int maxResults)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var summary = TryReadString(root, "answer");
        var list = new List<WebSearchResultItem>();

        if (root.TryGetProperty("results", out var results) && results.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in results.EnumerateArray())
            {
                var title = CleanText(TryReadString(item, "title"));
                var url = TryReadString(item, "url")?.Trim() ?? string.Empty;
                var snippet = CleanText(TryReadString(item, "content"));
                var pubDate = TryReadString(item, "published_date");
                if (!string.IsNullOrWhiteSpace(title) && !string.IsNullOrWhiteSpace(url))
                {
                    list.Add(new WebSearchResultItem(title, url, Truncate(snippet, MaxSnippetChars), pubDate, TryGetHost(url)));
                }
            }
        }

        return new WebSearchResponse(
            true,
            query,
            WebSearchEngineIds.Tavily,
            WebSearchEngineMetadata.GetShortName(WebSearchEngineIds.Tavily),
            DeduplicateAndLimit(list, maxResults),
            AnswerSummary: string.IsNullOrWhiteSpace(summary) ? null : Truncate(CleanText(summary), MaxSummaryChars));
    }

    private static WebSearchResponse ParseBraveJson(string query, string json, int maxResults)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var list = new List<WebSearchResultItem>();

        if (root.TryGetProperty("web", out var webObj) &&
            webObj.ValueKind == JsonValueKind.Object &&
            webObj.TryGetProperty("results", out var results) &&
            results.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in results.EnumerateArray())
            {
                var title = CleanHtmlFragment(TryReadString(item, "title"));
                var url = TryReadString(item, "url")?.Trim() ?? string.Empty;
                var snippet = CleanHtmlFragment(TryReadString(item, "description"));
                var pubDate = TryReadString(item, "page_age") ?? TryReadString(item, "age");
                if (!string.IsNullOrWhiteSpace(title) && !string.IsNullOrWhiteSpace(url))
                {
                    list.Add(new WebSearchResultItem(title, url, Truncate(snippet, MaxSnippetChars), pubDate, TryGetHost(url)));
                }
            }
        }

        return new WebSearchResponse(
            true,
            query,
            WebSearchEngineIds.Brave,
            WebSearchEngineMetadata.GetShortName(WebSearchEngineIds.Brave),
            DeduplicateAndLimit(list, maxResults));
    }

    private static WebSearchResponse ParseSerperJson(string query, string json, int maxResults)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        string? summary = null;

        if (root.TryGetProperty("answerBox", out var answerBox) && answerBox.ValueKind == JsonValueKind.Object)
        {
            summary = TryReadString(answerBox, "answer") ?? TryReadString(answerBox, "snippet");
        }

        if (string.IsNullOrWhiteSpace(summary) &&
            root.TryGetProperty("knowledgeGraph", out var kg) &&
            kg.ValueKind == JsonValueKind.Object)
        {
            summary = TryReadString(kg, "description");
        }

        var list = new List<WebSearchResultItem>();
        if (root.TryGetProperty("organic", out var organic) && organic.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in organic.EnumerateArray())
            {
                var title = CleanText(TryReadString(item, "title"));
                var url = TryReadString(item, "link")?.Trim() ?? string.Empty;
                var snippet = CleanText(TryReadString(item, "snippet"));
                var date = TryReadString(item, "date");
                if (!string.IsNullOrWhiteSpace(title) && !string.IsNullOrWhiteSpace(url))
                {
                    list.Add(new WebSearchResultItem(title, url, Truncate(snippet, MaxSnippetChars), date, TryGetHost(url)));
                }
            }
        }

        return new WebSearchResponse(
            true,
            query,
            WebSearchEngineIds.Serper,
            WebSearchEngineMetadata.GetShortName(WebSearchEngineIds.Serper),
            DeduplicateAndLimit(list, maxResults),
            AnswerSummary: string.IsNullOrWhiteSpace(summary) ? null : Truncate(CleanText(summary), MaxSummaryChars));
    }

    private static WebSearchResponse ParseBochaJson(string query, string json, int maxResults)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var list = new List<WebSearchResultItem>();

        var container = root.TryGetProperty("data", out var dataObj) && dataObj.ValueKind == JsonValueKind.Object
            ? dataObj
            : root;

        if (container.TryGetProperty("webPages", out var webPages) &&
            webPages.ValueKind == JsonValueKind.Object &&
            webPages.TryGetProperty("value", out var values) &&
            values.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in values.EnumerateArray())
            {
                var title = CleanText(TryReadString(item, "name"));
                var url = TryReadString(item, "url")?.Trim() ?? string.Empty;
                var snippet = CleanText(TryReadString(item, "summary") ?? TryReadString(item, "snippet"));
                var date = TryReadString(item, "datePublished") ?? TryReadString(item, "dateLastCrawled");
                var source = TryReadString(item, "siteName") ?? TryGetHost(url);
                if (!string.IsNullOrWhiteSpace(title) && !string.IsNullOrWhiteSpace(url))
                {
                    list.Add(new WebSearchResultItem(title, url, Truncate(snippet, MaxSnippetChars), date, source));
                }
            }
        }

        return new WebSearchResponse(
            true,
            query,
            WebSearchEngineIds.Bocha,
            WebSearchEngineMetadata.GetShortName(WebSearchEngineIds.Bocha),
            DeduplicateAndLimit(list, maxResults));
    }

    private static WebSearchResponse ParseSearXngJson(string query, string json, int maxResults)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var list = new List<WebSearchResultItem>();

        if (root.TryGetProperty("results", out var results) && results.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in results.EnumerateArray())
            {
                var title = CleanHtmlFragment(TryReadString(item, "title"));
                var url = TryReadString(item, "url")?.Trim() ?? string.Empty;
                var snippet = CleanHtmlFragment(TryReadString(item, "content"));
                var date = TryReadString(item, "publishedDate");
                var source = TryReadString(item, "engine") ?? TryGetHost(url);
                if (!string.IsNullOrWhiteSpace(title) && !string.IsNullOrWhiteSpace(url))
                {
                    list.Add(new WebSearchResultItem(title, url, Truncate(snippet, MaxSnippetChars), date, source));
                }
            }
        }

        return new WebSearchResponse(
            true,
            query,
            WebSearchEngineIds.SearXng,
            WebSearchEngineMetadata.GetShortName(WebSearchEngineIds.SearXng),
            DeduplicateAndLimit(list, maxResults));
    }

    private static WebSearchResponse MissingKeyError(string query, string engineId)
    {
        var name = WebSearchEngineMetadata.GetShortName(engineId);
        return Fail(query, engineId, CoreStrings.WebSearchMissingApiKey(name));
    }

    private static WebSearchResponse Fail(string query, string engineId, string message) =>
        new(false, query, engineId, WebSearchEngineMetadata.GetShortName(engineId), [], ErrorMessage: message);

    private static string ResolveBaseUrl(string? configured, string engineId) =>
        !string.IsNullOrWhiteSpace(configured) && Uri.TryCreate(configured.Trim(), UriKind.Absolute, out _)
            ? configured.Trim()
            : WebSearchEngineMetadata.GetDescriptor(engineId).DefaultBaseUrl;

    private static string? NormalizeTimeRange(string? timeRange) => timeRange?.Trim().ToLowerInvariant() switch
    {
        "day" or "d" or "24h" or "today" => "day",
        "week" or "w" or "7d" => "week",
        "month" or "m" or "30d" => "month",
        "year" or "y" or "1y" => "year",
        _ => null,
    };

    private static string ApplyFreshnessHintForBing(string query, string? timeRange)
    {
        if (string.IsNullOrEmpty(timeRange))
        {
            return query;
        }

        // Bing RSS doesn't have a guaranteed cross-locale freshness query param; leave query clean to avoid false negatives
        return query;
    }

    private static List<WebSearchResultItem> DeduplicateAndLimit(List<WebSearchResultItem> items, int maxResults)
    {
        var result = new List<WebSearchResultItem>(Math.Min(items.Count, maxResults));
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var item in items)
        {
            var normUrl = item.Url.Trim().TrimEnd('/');
            if (string.IsNullOrEmpty(normUrl) || !seen.Add(normUrl))
            {
                continue;
            }

            result.Add(item);
            if (result.Count >= maxResults)
            {
                break;
            }
        }

        return result;
    }

    private static string? ExtractQueryParam(string queryString, string key)
    {
        if (string.IsNullOrWhiteSpace(queryString))
        {
            return null;
        }

        var trimmed = queryString.TrimStart('?');
        foreach (var pair in trimmed.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var idx = pair.IndexOf('=', StringComparison.Ordinal);
            if (idx <= 0)
            {
                continue;
            }

            if (string.Equals(pair[..idx], key, StringComparison.OrdinalIgnoreCase))
            {
                return Uri.UnescapeDataString(pair[(idx + 1)..].Replace('+', ' '));
            }
        }

        return null;
    }

    private static string? TryReadString(JsonElement obj, string propertyName)
    {
        if (obj.ValueKind == JsonValueKind.Object &&
            obj.TryGetProperty(propertyName, out var prop) &&
            prop.ValueKind == JsonValueKind.String)
        {
            return prop.GetString();
        }

        return null;
    }

    private static string? TryGetHost(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && !string.IsNullOrWhiteSpace(uri.Host)
            ? uri.Host
            : null;

    private static string CleanHtmlFragment(string? html)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return string.Empty;
        }

        var stripped = HtmlTagsRegex().Replace(html, " ");
        return CleanText(WebUtility.HtmlDecode(stripped));
    }

    private static string CleanText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var decoded = WebUtility.HtmlDecode(text);
        return MultiWhitespaceRegex().Replace(decoded, " ").Trim();
    }

    private static string Truncate(string text, int maxChars) =>
        text.Length <= maxChars ? text : text[..maxChars] + "…";

    private static string FormatApiHttpError(int statusCode, string rawBody)
    {
        var detail = ExtractErrorSnippet(rawBody);
        return CoreStrings.WebSearchApiHttpError(statusCode, detail);
    }

    private static string ExtractErrorSnippet(string rawBody)
    {
        if (string.IsNullOrWhiteSpace(rawBody))
        {
            return string.Empty;
        }

        try
        {
            using var doc = JsonDocument.Parse(rawBody);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object)
            {
                if (TryReadString(root, "message") is { Length: > 0 } msg)
                {
                    return SanitizeMessage(msg);
                }

                if (TryReadString(root, "detail") is { Length: > 0 } det)
                {
                    return SanitizeMessage(det);
                }

                if (root.TryGetProperty("error", out var err))
                {
                    if (err.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(err.GetString()))
                    {
                        return SanitizeMessage(err.GetString()!);
                    }

                    if (err.ValueKind == JsonValueKind.Object && TryReadString(err, "message") is { Length: > 0 } errMsg)
                    {
                        return SanitizeMessage(errMsg);
                    }
                }
            }
        }
        catch (JsonException)
        {
        }

        return SanitizeMessage(rawBody);
    }

    private static string SanitizeMessage(string text)
    {
        var compact = MultiWhitespaceRegex().Replace(text ?? string.Empty, " ").Trim();
        return compact.Length <= 200 ? compact : compact[..200] + "…";
    }

    [GeneratedRegex(@"<a\b([^>]*\bresult__a\b[^>]*)>([\s\S]*?)</a>", RegexOptions.Compiled | RegexOptions.IgnoreCase)]
    private static partial Regex DdgResultLinkRegex();

    [GeneratedRegex(@"\bhref\s*=\s*[""']([^""']+)[""']", RegexOptions.Compiled | RegexOptions.IgnoreCase)]
    private static partial Regex HrefAttrRegex();

    [GeneratedRegex(@"<(?:a|div)[^>]*class=[""'][^""']*\bresult__snippet\b[^""']*[""'][^>]*>([\s\S]*?)</(?:a|div)>", RegexOptions.Compiled | RegexOptions.IgnoreCase)]
    private static partial Regex DdgResultSnippetRegex();

    [GeneratedRegex(@"<[^>]+>", RegexOptions.Compiled)]
    private static partial Regex HtmlTagsRegex();

    [GeneratedRegex(@"\s+", RegexOptions.Compiled)]
    private static partial Regex MultiWhitespaceRegex();
}

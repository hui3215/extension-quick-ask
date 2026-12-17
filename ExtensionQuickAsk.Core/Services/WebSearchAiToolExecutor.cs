using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Security;
using ExtensionQuickAsk.Core.Storage;

namespace ExtensionQuickAsk.Core.Services;

public sealed record WebSearchToolExecutionResult(
    string CallId,
    string ToolName,
    string ResultJson,
    string DisplayNote);

public static class WebSearchAiToolExecutor
{
    public const string WebSearchToolName = "web_search";
    public const string FetchWebPageToolName = "fetch_webpage";

    public static readonly IReadOnlyList<AiToolDefinition> ToolDefinitions =
    [
        new(
            Name: WebSearchToolName,
            Description: "通过互联网搜索引擎检索实时资讯、最新技术文档、新闻事件、版本发布或待核实的公开事实。返回标题、URL 与摘要列表。",
            ParametersJsonSchema: """
                {
                  "type": "object",
                  "properties": {
                    "query": { "type": "string", "description": "精准简洁的搜索关键词（建议使用中英文核心词或官方术语，必填）" },
                    "max_results": { "type": "integer", "description": "返回结果条数（1~10，可选，默认使用全局设置）" },
                    "time_range": { "type": "string", "enum": ["any", "day", "week", "month", "year"], "description": "可选时间范围筛选，查询近期或最新动态时使用" }
                  },
                  "required": ["query"]
                }
                """),
        new(
            Name: FetchWebPageToolName,
            Description: "抓取并提取指定 http/https 网页的纯文本正文内容。适合在 web_search 返回结果后需要深入了解某篇文档或文章细节，或用户提供了具体链接时调用。",
            ParametersJsonSchema: """
                {
                  "type": "object",
                  "properties": {
                    "url": { "type": "string", "description": "目标网页的完整 http:// 或 https:// 链接（必填）" },
                    "max_chars": { "type": "integer", "description": "最多提取正文字符数（1000~15000，默认 8000）" }
                  },
                  "required": ["url"]
                }
                """),
    ];

    public static bool IsWebSearchTool(string? toolName)
    {
        var normalized = toolName?.Trim().ToLowerInvariant();
        return string.Equals(normalized, WebSearchToolName, StringComparison.Ordinal) ||
               string.Equals(normalized, FetchWebPageToolName, StringComparison.Ordinal);
    }

    public static string BuildToolSystemHint(
        bool forceWebSearch = false,
        DateTimeOffset? nowLocal = null,
        IReadOnlyCollection<string>? enabledToolNames = null)
    {
        var now = nowLocal ?? DateTimeOffset.Now;
        var weekday = now.DayOfWeek switch
        {
            DayOfWeek.Monday => "周一",
            DayOfWeek.Tuesday => "周二",
            DayOfWeek.Wednesday => "周三",
            DayOfWeek.Thursday => "周四",
            DayOfWeek.Friday => "周五",
            DayOfWeek.Saturday => "周六",
            _ => "周日",
        };

        var hasSearch = enabledToolNames is null || enabledToolNames.Any(n => string.Equals(n, WebSearchToolName, StringComparison.OrdinalIgnoreCase));
        var hasFetch = enabledToolNames is null || enabledToolNames.Any(n => string.Equals(n, FetchWebPageToolName, StringComparison.OrdinalIgnoreCase));

        string directive;
        if (hasSearch && hasFetch)
        {
            directive = forceWebSearch
                ? "用户已显式要求本轮联网查证（/web）。请优先调用 `web_search` 检索最新公开资料；若摘要不足以得出准确结论，可继续调用 `fetch_webpage` 精读关键网页正文。最终回复必须基于检索事实，并在正文中以 Markdown 链接 `[标题](URL)` 标注参考来源。"
                : "当用户询问实时动态、最新软件/框架版本、近期新闻、价格天气、具体官方 API 文档或需要核实的外部公开事实时，请主动调用 `web_search` 检索；如需深入阅读某条结果的正文，可继续调用 `fetch_webpage`。基于检索内容作答时请以 Markdown 链接 `[标题](URL)` 标注参考来源；对于通用概念、算法推演或纯代码重构等已知问题无需调用联网工具。";
        }
        else if (hasSearch)
        {
            directive = forceWebSearch
                ? "用户已显式要求本轮联网查证（/web）。请优先调用 `web_search` 检索最新公开资料，并基于检索事实作答，在正文中以 Markdown 链接 `[标题](URL)` 标注参考来源。"
                : "当用户询问实时动态、最新软件/框架版本、近期新闻、价格天气或需要核实的外部公开事实时，请主动调用 `web_search` 检索，并基于检索内容以 Markdown 链接 `[标题](URL)` 标注参考来源；已知通用问题无需调用工具。";
        }
        else
        {
            directive = "当用户提供具体 http/https 链接并希望阅读、总结或分析该网页内容时，请调用 `fetch_webpage` 提取网页正文后作答，并标注来源链接。";
        }

        return string.Create(
            CultureInfo.InvariantCulture,
            $"【内置联网搜索工具（当前本地时间：{now:yyyy-MM-dd HH:mm} {weekday}）】\n{directive}\n若用户需要查看图片且检索/网页提取结果包含真实图片直链（例如 `[页面图片直链]`），请务必用 `![简短描述](图片直链URL)` 直接展示图片，而非仅输出普通文本链接。");
    }

    public static string FormatRunningStatusText(AiToolCall call)
    {
        ArgumentNullException.ThrowIfNull(call);
        var args = ParseArgs(call.ArgumentsJson);
        var name = call.Name?.Trim().ToLowerInvariant() ?? string.Empty;

        if (string.Equals(name, WebSearchToolName, StringComparison.Ordinal))
        {
            var query = GetStringArg(args, "query")?.Trim();
            if (!string.IsNullOrWhiteSpace(query))
            {
                var shortQuery = query.Length <= 26 ? query : query[..26] + "…";
                return $"正在联网搜索「{shortQuery}」…";
            }

            return "正在执行联网搜索…";
        }

        if (string.Equals(name, FetchWebPageToolName, StringComparison.Ordinal))
        {
            var rawUrl = GetStringArg(args, "url")?.Trim();
            if (!string.IsNullOrWhiteSpace(rawUrl) && Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri))
            {
                return $"正在读取网页 {uri.Host}…";
            }

            return "正在读取网页正文…";
        }

        return $"正在执行工具 {call.Name}…";
    }

    public static async Task<WebSearchToolExecutionResult> ExecuteAsync(
        AiToolCall call,
        WebSearchService searchService,
        IWebSearchConfigRepository configRepository,
        ISecretProtector secretProtector,
        GlobalChatSettings settings,
        HttpClient? overrideFetchClient = null,
        AiToolConfig? toolConfig = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(call);
        ArgumentNullException.ThrowIfNull(searchService);
        ArgumentNullException.ThrowIfNull(configRepository);
        ArgumentNullException.ThrowIfNull(secretProtector);
        ArgumentNullException.ThrowIfNull(settings);

        var args = ParseArgs(call.ArgumentsJson);
        var name = call.Name?.Trim().ToLowerInvariant() ?? string.Empty;

        return name switch
        {
            WebSearchToolName => await ExecuteWebSearchAsync(
                call.CallId,
                args,
                searchService,
                configRepository,
                secretProtector,
                settings,
                WebSearchToolOptions.Parse(toolConfig?.ConfigJson),
                cancellationToken).ConfigureAwait(false),
            FetchWebPageToolName => await ExecuteFetchWebPageAsync(
                call.CallId,
                args,
                settings,
                overrideFetchClient,
                FetchWebPageToolOptions.Parse(toolConfig?.ConfigJson),
                cancellationToken).ConfigureAwait(false),
            _ => new WebSearchToolExecutionResult(
                call.CallId,
                call.Name ?? string.Empty,
                BuildErrorJson($"未知联网工具：{call.Name}"),
                $"> **联网工具** · 忽略未知工具 `{call.Name}`"),
        };
    }

    private static async Task<WebSearchToolExecutionResult> ExecuteWebSearchAsync(
        string callId,
        JsonObject args,
        WebSearchService searchService,
        IWebSearchConfigRepository configRepository,
        ISecretProtector secretProtector,
        GlobalChatSettings settings,
        WebSearchToolOptions options,
        CancellationToken cancellationToken)
    {
        var query = GetStringArg(args, "query")?.Trim();
        if (string.IsNullOrWhiteSpace(query))
        {
            return new WebSearchToolExecutionResult(
                callId,
                WebSearchToolName,
                BuildErrorJson("缺少必填参数 query（搜索关键词不能为空）。"),
                "> **联网搜索** · 调用失败：缺少搜索关键词");
        }

        var requestedCount = GetIntArg(args, "max_results") ?? settings.WebSearchMaxResults;
        var maxResults = Math.Clamp(requestedCount, 1, 10);
        var timeRange = GetStringArg(args, "time_range")?.Trim();
        if (string.IsNullOrWhiteSpace(timeRange))
        {
            timeRange = options.DefaultTimeRange;
        }

        if (string.Equals(timeRange, "any", StringComparison.OrdinalIgnoreCase))
        {
            timeRange = null;
        }

        var response = await searchService.SearchAsync(
            new WebSearchQuery(query, maxResults, timeRange),
            configRepository,
            secretProtector,
            settings,
            cancellationToken).ConfigureAwait(false);

        if (!response.Success)
        {
            var errObj = new JsonObject
            {
                ["ok"] = false,
                ["engine"] = response.EngineDisplayName,
                ["query"] = query,
                ["error"] = response.ErrorMessage ?? "联网搜索失败。",
            };
            var displayErr = $"> **联网搜索**（{response.EngineDisplayName}）· 「{query}」失败：{response.ErrorMessage}";
            return new WebSearchToolExecutionResult(callId, WebSearchToolName, errObj.ToJsonString(), displayErr);
        }

        var resultsArr = new JsonArray();
        for (var i = 0; i < response.Results.Count; i++)
        {
            var r = response.Results[i];
            var itemObj = new JsonObject
            {
                ["rank"] = i + 1,
                ["title"] = r.Title,
                ["url"] = r.Url,
                ["snippet"] = r.Snippet,
            };
            if (!string.IsNullOrWhiteSpace(r.PublishedDate))
            {
                itemObj["publishedDate"] = r.PublishedDate;
            }

            if (!string.IsNullOrWhiteSpace(r.Source))
            {
                itemObj["source"] = r.Source;
            }

            resultsArr.Add((JsonNode)itemObj);
        }

        var payload = new JsonObject
        {
            ["ok"] = true,
            ["engine"] = response.EngineDisplayName,
            ["query"] = query,
            ["count"] = response.Results.Count,
            ["elapsedMs"] = response.ElapsedMs,
            ["results"] = resultsArr,
        };
        if (!string.IsNullOrWhiteSpace(response.AnswerSummary))
        {
            payload["answerSummary"] = response.AnswerSummary;
        }

        var elapsedSuffix = response.ElapsedMs > 0 ? $" · {response.ElapsedMs} ms" : string.Empty;
        var displayNote = response.Results.Count > 0
            ? $"> **联网搜索**（{response.EngineDisplayName}）· 「{query}」命中 {response.Results.Count} 条结果{elapsedSuffix}"
            : $"> **联网搜索**（{response.EngineDisplayName}）· 「{query}」未检索到相关结果{elapsedSuffix}";

        return new WebSearchToolExecutionResult(callId, WebSearchToolName, payload.ToJsonString(), displayNote);
    }

    private static async Task<WebSearchToolExecutionResult> ExecuteFetchWebPageAsync(
        string callId,
        JsonObject args,
        GlobalChatSettings settings,
        HttpClient? overrideFetchClient,
        FetchWebPageToolOptions options,
        CancellationToken cancellationToken)
    {
        var rawUrl = GetStringArg(args, "url")?.Trim();
        if (string.IsNullOrWhiteSpace(rawUrl) ||
            !Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("http" or "https"))
        {
            return new WebSearchToolExecutionResult(
                callId,
                FetchWebPageToolName,
                BuildErrorJson("参数 url 无效，请提供完整的 http:// 或 https:// 网页链接。"),
                $"> **网页读取** · 无效链接 `{rawUrl}`");
        }

        var requestedMax = GetIntArg(args, "max_chars") ?? options.DefaultMaxChars;
        var maxChars = Math.Clamp(Math.Min(requestedMax, options.DefaultMaxChars), 1000, 15_000);
        var fetched = await WebPageContentFetcher.FetchReadableTextAsync(
            uri,
            settings,
            maxExtractedChars: maxChars,
            blockPrivateNetwork: options.BlockPrivateNetwork,
            overrideClient: overrideFetchClient,
            timeoutSeconds: options.TimeoutSeconds,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        if (!fetched.Success)
        {
            var errObj = new JsonObject
            {
                ["ok"] = false,
                ["url"] = fetched.Url,
                ["error"] = fetched.ErrorMessage ?? "网页正文抓取失败。",
            };
            return new WebSearchToolExecutionResult(
                callId,
                FetchWebPageToolName,
                errObj.ToJsonString(),
                $"> **网页读取** · 抓取 `{uri.Host}` 失败：{fetched.ErrorMessage}");
        }

        var title = string.IsNullOrWhiteSpace(fetched.Title) ? uri.Host : fetched.Title;
        var payload = new JsonObject
        {
            ["ok"] = true,
            ["url"] = fetched.Url,
            ["title"] = title,
            ["charCount"] = fetched.Content.Length,
            ["content"] = fetched.Content,
        };

        var safeTitle = EscapeMarkdownLinkLabel(title.Length <= 48 ? title : title[..48] + "…");
        var display = string.Create(
            CultureInfo.InvariantCulture,
            $"> **网页读取** · 已提取 [{safeTitle}]({fetched.Url})（{fetched.Content.Length:N0} 字）");
        return new WebSearchToolExecutionResult(callId, FetchWebPageToolName, payload.ToJsonString(), display);
    }

    private static string EscapeMarkdownLinkLabel(string label) =>
        label.Replace("[", "\\[", StringComparison.Ordinal)
             .Replace("]", "\\]", StringComparison.Ordinal)
             .Replace("\r", " ", StringComparison.Ordinal)
             .Replace("\n", " ", StringComparison.Ordinal);

    private static JsonObject ParseArgs(string? argumentsJson)
    {
        try
        {
            return string.IsNullOrWhiteSpace(argumentsJson)
                ? []
                : (JsonNode.Parse(argumentsJson)?.AsObject() ?? []);
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static string BuildErrorJson(string message) =>
        new JsonObject { ["ok"] = false, ["error"] = message }.ToJsonString();

    private static string? GetStringArg(JsonObject obj, string key)
    {
        if (!obj.TryGetPropertyValue(key, out var node) || node is null)
        {
            return null;
        }

        return node is JsonValue v && v.TryGetValue<string>(out var s) ? s : node.ToString();
    }

    private static int? GetIntArg(JsonObject obj, string key)
    {
        if (!obj.TryGetPropertyValue(key, out var node) || node is null)
        {
            return null;
        }

        if (node is JsonValue v && v.TryGetValue<int>(out var i))
        {
            return i;
        }

        return int.TryParse(node.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : null;
    }
}

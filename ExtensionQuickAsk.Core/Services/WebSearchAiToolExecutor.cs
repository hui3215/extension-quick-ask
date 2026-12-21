using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using ExtensionQuickAsk.Core.Localization;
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

    public static IReadOnlyList<AiToolDefinition> ToolDefinitions =>
    [
        new(
            Name: WebSearchToolName,
            Description: CoreStrings.WebSearchToolDescription,
            ParametersJsonSchema: CoreStrings.WebSearchToolSchema),
        new(
            Name: FetchWebPageToolName,
            Description: CoreStrings.FetchWebPageToolDescription,
            ParametersJsonSchema: CoreStrings.FetchWebPageToolSchema),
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
        var hasSearch = enabledToolNames is null || enabledToolNames.Any(n => string.Equals(n, WebSearchToolName, StringComparison.OrdinalIgnoreCase));
        var hasFetch = enabledToolNames is null || enabledToolNames.Any(n => string.Equals(n, FetchWebPageToolName, StringComparison.OrdinalIgnoreCase));
        return CoreStrings.WebSearchToolSystemHint(now, forceWebSearch, hasSearch, hasFetch);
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
                return CoreStrings.WebSearchRunningQuery(shortQuery);
            }

            return CoreStrings.WebSearchRunningGeneric;
        }

        if (string.Equals(name, FetchWebPageToolName, StringComparison.Ordinal))
        {
            var rawUrl = GetStringArg(args, "url")?.Trim();
            if (!string.IsNullOrWhiteSpace(rawUrl) && Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri))
            {
                return CoreStrings.WebFetchRunningHost(uri.Host);
            }

            return CoreStrings.WebFetchRunningGeneric;
        }

        return CoreStrings.ToolRunningGeneric(call.Name);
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
                BuildErrorJson(CoreStrings.WebToolUnknownJson(call.Name)),
                CoreStrings.WebToolUnknownNote(call.Name)),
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
                BuildErrorJson(CoreStrings.WebSearchMissingQueryJson),
                CoreStrings.WebSearchMissingQueryNote);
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
                ["error"] = response.ErrorMessage ?? CoreStrings.WebSearchGenericFailure,
            };
            var displayErr = CoreStrings.WebSearchFailedNote(response.EngineDisplayName, query, response.ErrorMessage);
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
        var displayNote = CoreStrings.WebSearchSuccessNote(response.EngineDisplayName, query, response.Results.Count, elapsedSuffix);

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
                BuildErrorJson(CoreStrings.WebFetchInvalidUrlJson),
                CoreStrings.WebFetchInvalidUrlNote(rawUrl));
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
                ["error"] = fetched.ErrorMessage ?? CoreStrings.WebFetchGenericFailure,
            };
            return new WebSearchToolExecutionResult(
                callId,
                FetchWebPageToolName,
                errObj.ToJsonString(),
                CoreStrings.WebFetchFailedNote(uri.Host, fetched.ErrorMessage));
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
        var display = CoreStrings.WebFetchSuccessNote(safeTitle, fetched.Url, fetched.Content.Length);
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

using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ExtensionQuickAsk.Core.Localization;
using ExtensionQuickAsk.Core.Serialization;

namespace ExtensionQuickAsk.Core.Models;

public enum ExecutionTraceNodeKind
{
    Thinking = 0,
    WebSearch = 1,
    WebFetch = 2,
    TodoTool = 3,
    OtherTool = 4,
}

public enum ExecutionTraceStatus
{
    Running = 0,
    Completed = 1,
    Timeout = 2,
    Failed = 3,
}

public sealed class ExecutionTraceSearchHit
{
    public string Title { get; set; } = string.Empty;

    public string Url { get; set; } = string.Empty;

    public string? Host { get; set; }

    public string? Snippet { get; set; }
}

public sealed class ExecutionTraceNode
{
    public string Id { get; set; } = string.Empty;

    public ExecutionTraceNodeKind Kind { get; set; }

    public ExecutionTraceStatus Status { get; set; }

    public string? ToolName { get; set; }

    public string? Summary { get; set; }

    public string? DetailText { get; set; }

    public string? EngineId { get; set; }

    public string? EngineName { get; set; }

    public string? Url { get; set; }

    public string? Host { get; set; }

    public string? PageTitle { get; set; }

    public int ResultCount { get; set; }

    public int CharCount { get; set; }

    public int TimeoutSeconds { get; set; }

    public long ElapsedMs { get; set; }

    public string? StatusLabel { get; set; }

    public string? ErrorMessage { get; set; }

    public List<ExecutionTraceSearchHit>? SearchHits { get; set; }

    public ExecutionTraceNode Clone() => new()
    {
        Id = Id,
        Kind = Kind,
        Status = Status,
        ToolName = ToolName,
        Summary = Summary,
        DetailText = DetailText,
        EngineId = EngineId,
        EngineName = EngineName,
        Url = Url,
        Host = Host,
        PageTitle = PageTitle,
        ResultCount = ResultCount,
        CharCount = CharCount,
        TimeoutSeconds = TimeoutSeconds,
        ElapsedMs = ElapsedMs,
        StatusLabel = StatusLabel,
        ErrorMessage = ErrorMessage,
        SearchHits = SearchHits is { Count: > 0 }
            ? SearchHits.Select(static h => new ExecutionTraceSearchHit
            {
                Title = h.Title,
                Url = h.Url,
                Host = h.Host,
                Snippet = h.Snippet,
            }).ToList()
            : null,
    };
}

public enum ExecutionTraceDisplayRowKind
{
    Thinking = 0,
    WebSearch = 1,
    WebFetch = 2,
    GroupedWebFetchFailure = 3,
    TodoTool = 4,
    OtherTool = 5,
}

public sealed record ExecutionTraceDisplayRow(
    string RowId,
    ExecutionTraceDisplayRowKind Kind,
    ExecutionTraceStatus Status,
    ExecutionTraceNode PrimaryNode,
    IReadOnlyList<ExecutionTraceNode> GroupedNodes);

public sealed record ExecutionTraceHeaderSummary(
    string TitleText,
    string ElapsedText,
    bool IsRunning,
    bool HasErrorOrTimeout,
    bool IsThinkingOnly,
    int ThinkingCount,
    int SearchCount,
    int WebpageCount,
    int TodoCount,
    int OtherToolCount);

public static class ExecutionTraceCodec
{
    public static string? Serialize(IReadOnlyList<ExecutionTraceNode>? nodes)
    {
        if (nodes is null || nodes.Count == 0)
        {
            return null;
        }

        var list = nodes is List<ExecutionTraceNode> concrete ? concrete : [.. nodes];
        return JsonSerializer.Serialize(list, CoreJsonContext.Default.ListExecutionTraceNode);
    }

    public static List<ExecutionTraceNode> Deserialize(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize(json, CoreJsonContext.Default.ListExecutionTraceNode) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}

public static partial class ExecutionTraceHelper
{
    private static readonly HashSet<string> CommonSecondLevelSuffixes = new(StringComparer.OrdinalIgnoreCase)
    {
        "co", "com", "org", "net", "edu", "gov", "ac", "mil",
    };

    private static readonly HashSet<string> IgnoredLeadingSubdomains = new(StringComparer.OrdinalIgnoreCase)
    {
        "www", "m", "mobile", "en", "zh", "de", "fr", "ja", "es", "ru",
        "docs", "doc", "api", "blog", "news", "science", "upload", "commons",
        "cdn", "static", "media", "images", "img", "assets", "support", "help",
        "developer", "developers", "learn", "archive", "web",
    };

    public static IReadOnlyList<ExecutionTraceDisplayRow> BuildDisplayRows(IReadOnlyList<ExecutionTraceNode>? nodes)
    {
        if (nodes is null || nodes.Count == 0)
        {
            return [];
        }

        var rows = new List<ExecutionTraceDisplayRow>(nodes.Count);
        var i = 0;
        while (i < nodes.Count)
        {
            var node = nodes[i];
            if (IsFailedWebFetch(node))
            {
                var start = i;
                while (i < nodes.Count && IsFailedWebFetch(nodes[i]))
                {
                    i++;
                }

                var runLen = i - start;
                if (runLen >= 2)
                {
                    var group = new List<ExecutionTraceNode>(runLen);
                    var allTimeout = true;
                    for (var k = start; k < i; k++)
                    {
                        group.Add(nodes[k]);
                        if (nodes[k].Status != ExecutionTraceStatus.Timeout)
                        {
                            allTimeout = false;
                        }
                    }

                    rows.Add(new ExecutionTraceDisplayRow(
                        RowId: $"grp_{group[0].Id}_{runLen}",
                        Kind: ExecutionTraceDisplayRowKind.GroupedWebFetchFailure,
                        Status: allTimeout ? ExecutionTraceStatus.Timeout : ExecutionTraceStatus.Failed,
                        PrimaryNode: group[0],
                        GroupedNodes: group));
                    continue;
                }

                i = start;
            }

            var kind = node.Kind switch
            {
                ExecutionTraceNodeKind.Thinking => ExecutionTraceDisplayRowKind.Thinking,
                ExecutionTraceNodeKind.WebSearch => ExecutionTraceDisplayRowKind.WebSearch,
                ExecutionTraceNodeKind.WebFetch => ExecutionTraceDisplayRowKind.WebFetch,
                ExecutionTraceNodeKind.TodoTool => ExecutionTraceDisplayRowKind.TodoTool,
                _ => ExecutionTraceDisplayRowKind.OtherTool,
            };

            rows.Add(new ExecutionTraceDisplayRow(
                RowId: string.IsNullOrWhiteSpace(node.Id) ? $"row_{i}" : node.Id,
                Kind: kind,
                Status: node.Status,
                PrimaryNode: node,
                GroupedNodes: [node]));
            i++;
        }

        return rows;
    }

    public static ExecutionTraceHeaderSummary BuildHeaderSummary(
        IReadOnlyList<ExecutionTraceNode>? nodes,
        bool isRunning,
        MessageStatus messageStatus,
        long totalElapsedMs)
    {
        var list = nodes ?? [];
        var thinkingCount = 0;
        var searchCount = 0;
        var webpageCount = 0;
        var todoCount = 0;
        var otherToolCount = 0;
        var anyNodeRunning = false;
        var hasErrorOrTimeout = false;
        long sumNodeElapsedMs = 0;

        for (var i = 0; i < list.Count; i++)
        {
            var n = list[i];
            if (n.ElapsedMs > 0)
            {
                sumNodeElapsedMs += n.ElapsedMs;
            }

            if (n.Status == ExecutionTraceStatus.Running)
            {
                anyNodeRunning = true;
            }
            else if (n.Status is ExecutionTraceStatus.Timeout or ExecutionTraceStatus.Failed)
            {
                hasErrorOrTimeout = true;
            }

            switch (n.Kind)
            {
                case ExecutionTraceNodeKind.Thinking:
                    thinkingCount++;
                    break;
                case ExecutionTraceNodeKind.WebSearch:
                    searchCount++;
                    break;
                case ExecutionTraceNodeKind.WebFetch:
                    webpageCount++;
                    break;
                case ExecutionTraceNodeKind.TodoTool:
                    todoCount++;
                    break;
                default:
                    otherToolCount++;
                    break;
            }
        }

        var effectiveRunning = isRunning || anyNodeRunning || messageStatus == MessageStatus.Streaming;
        var hasThinking = thinkingCount > 0;
        var hasWeb = searchCount > 0 || webpageCount > 0;
        var hasTools = todoCount > 0 || otherToolCount > 0;
        var isThinkingOnly = hasThinking && !hasWeb && !hasTools;

        var prefix = CoreStrings.TraceHeaderPrefix(
            effectiveRunning,
            messageStatus,
            hasThinking,
            hasWeb,
            hasTools);

        var parts = new List<string>(5) { prefix };
        if (thinkingCount > 0)
        {
            parts.Add(CoreStrings.TraceCountThinking(thinkingCount));
        }

        if (searchCount > 0)
        {
            parts.Add(CoreStrings.TraceCountSearch(searchCount));
        }

        if (webpageCount > 0)
        {
            parts.Add(CoreStrings.TraceCountWebpage(webpageCount));
        }

        if (todoCount > 0)
        {
            parts.Add(CoreStrings.TraceCountTodo(todoCount));
        }

        if (otherToolCount > 0)
        {
            parts.Add(CoreStrings.TraceCountOtherTool(otherToolCount));
        }

        var effectiveElapsedMs = totalElapsedMs > 0 ? totalElapsedMs : sumNodeElapsedMs;
        var elapsedText = FormatDurationSeconds(effectiveElapsedMs);

        return new ExecutionTraceHeaderSummary(
            TitleText: string.Join(" · ", parts),
            ElapsedText: elapsedText,
            IsRunning: effectiveRunning,
            HasErrorOrTimeout: hasErrorOrTimeout,
            IsThinkingOnly: isThinkingOnly,
            ThinkingCount: thinkingCount,
            SearchCount: searchCount,
            WebpageCount: webpageCount,
            TodoCount: todoCount,
            OtherToolCount: otherToolCount);
    }

    public static string FormatDurationSeconds(long elapsedMs)
    {
        if (elapsedMs <= 0)
        {
            return string.Empty;
        }

        var sec = Math.Max(0.1, elapsedMs / 1000.0);
        return string.Create(CultureInfo.InvariantCulture, $"{sec:F1}s");
    }

    /// <summary>
    /// Resolves the canonical web search platform brand ID (<c>bing</c>, <c>duckduckgo</c>,
    /// <c>tavily</c>, <c>brave</c>, <c>serper</c>, <c>bocha</c>, <c>searxng</c>) from an
    /// explicit engine ID or display name; returns <c>null</c> when no platform logo matches
    /// so the UI falls back to the default magnifier icon.
    /// </summary>
    public static string? ResolveSearchEngineBrandId(string? engineId, string? engineName)
    {
        var id = engineId?.Trim().ToLowerInvariant();
        switch (id)
        {
            case WebSearchEngineIds.Bing:
            case WebSearchEngineIds.DuckDuckGo:
            case WebSearchEngineIds.Tavily:
            case WebSearchEngineIds.Brave:
            case WebSearchEngineIds.Serper:
            case WebSearchEngineIds.Bocha:
            case WebSearchEngineIds.SearXng:
                return id;
        }

        if (string.IsNullOrWhiteSpace(engineName))
        {
            return null;
        }

        var name = engineName.Trim().ToLowerInvariant();
        if (name.Contains("bing", StringComparison.Ordinal))
        {
            return WebSearchEngineIds.Bing;
        }

        if (name.Contains("duckduckgo", StringComparison.Ordinal) || name.Contains("ddg", StringComparison.Ordinal))
        {
            return WebSearchEngineIds.DuckDuckGo;
        }

        if (name.Contains("tavily", StringComparison.Ordinal))
        {
            return WebSearchEngineIds.Tavily;
        }

        if (name.Contains("brave", StringComparison.Ordinal))
        {
            return WebSearchEngineIds.Brave;
        }

        if (name.Contains("serper", StringComparison.Ordinal) || name.Contains("google", StringComparison.Ordinal))
        {
            return WebSearchEngineIds.Serper;
        }

        var bochaShort = CoreStrings.WebSearchEngineShortName(WebSearchEngineIds.Bocha).ToLowerInvariant();
        if (name.Contains("bocha", StringComparison.Ordinal) ||
            (!string.IsNullOrEmpty(bochaShort) && name.Contains(bochaShort, StringComparison.Ordinal)))
        {
            return WebSearchEngineIds.Bocha;
        }

        if (name.Contains("searx", StringComparison.Ordinal))
        {
            return WebSearchEngineIds.SearXng;
        }

        return null;
    }

    /// <summary>
    /// Locates the active streaming assistant message by <paramref name="activeMessageId"/> even after
    /// <see cref="ChatMessageRole.Tool"/> rows have been persisted with higher SQLite IDs for the same turn,
    /// and returns the immutable historical prefix messages excluding active-turn tool records.
    /// </summary>
    public static bool TrySplitStreamingMessages(
        IReadOnlyList<ChatMessage>? recentMessages,
        long activeMessageId,
        out ChatMessage activeMessage,
        out List<ChatMessage> stableMessages)
    {
        activeMessage = null!;
        stableMessages = [];
        if (recentMessages is null || recentMessages.Count == 0 || activeMessageId <= 0)
        {
            return false;
        }

        var activeIdx = -1;
        for (var i = recentMessages.Count - 1; i >= 0; i--)
        {
            if (recentMessages[i].Id == activeMessageId)
            {
                activeIdx = i;
                break;
            }
        }

        if (activeIdx < 0)
        {
            return false;
        }

        activeMessage = recentMessages[activeIdx];
        if (activeIdx == 0)
        {
            return true;
        }

        stableMessages = new List<ChatMessage>(activeIdx);
        for (var i = 0; i < activeIdx; i++)
        {
            var msg = recentMessages[i];
            if (string.Equals(msg.Role, ChatMessageRole.Tool, StringComparison.Ordinal) &&
                msg.TurnIndex == activeMessage.TurnIndex)
            {
                continue;
            }

            stableMessages.Add(msg);
        }

        return true;
    }

    /// <summary>
    /// Returns true once a streaming thinking trace has accumulated enough text (a natural line/sentence
    /// boundary or a clean phrase) to extract and lock a stable row headline without per-token churn.
    /// </summary>
    public static bool IsThinkingHeadlineReady(string? reasoningText)
    {
        if (string.IsNullOrWhiteSpace(reasoningText))
        {
            return false;
        }

        var cleaned = CleanHeadlineCandidate(reasoningText.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n'));
        if (cleaned.Length < 10)
        {
            return false;
        }

        if (reasoningText.Contains('\n', StringComparison.Ordinal))
        {
            return true;
        }

        if (FindFirstSentenceBreak(cleaned) >= 10)
        {
            return true;
        }

        return cleaned.Length >= 36;
    }

    public static string ExtractThinkingHeadline(string? reasoningText, bool isRunning)
    {
        if (string.IsNullOrWhiteSpace(reasoningText))
        {
            return isRunning ? CoreStrings.TraceThinkingRunningFallback : CoreStrings.TraceThinkingDoneFallback;
        }

        var normalized = reasoningText.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        var lines = normalized.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        string? best = null;

        for (var i = 0; i < lines.Length && i < 8; i++)
        {
            var cleaned = CleanHeadlineCandidate(lines[i]);
            if (cleaned.Length >= 4)
            {
                best = cleaned;
                break;
            }
        }

        if (string.IsNullOrWhiteSpace(best))
        {
            best = CleanHeadlineCandidate(normalized);
        }

        if (string.IsNullOrWhiteSpace(best))
        {
            return isRunning ? CoreStrings.TraceThinkingRunningFallback : CoreStrings.TraceThinkingDoneFallback;
        }

        // Trim at first natural sentence break if still substantive
        var sentenceEnd = FindFirstSentenceBreak(best);
        if (sentenceEnd >= 8 && sentenceEnd < best.Length)
        {
            best = best[..sentenceEnd].TrimEnd('。', '.', '!', '！', '?', '？', ';', '；', ':', '：', ',', '，');
        }

        return TruncateVisualWidth(best, maxUnits: 44);
    }

    public static string NormalizeHost(string? rawUrlOrHost)
    {
        if (string.IsNullOrWhiteSpace(rawUrlOrHost))
        {
            return string.Empty;
        }

        var trimmed = rawUrlOrHost.Trim();
        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) && !string.IsNullOrWhiteSpace(uri.Host))
        {
            trimmed = uri.Host;
        }
        else if (Uri.TryCreate("https://" + trimmed, UriKind.Absolute, out var synthetic) && !string.IsNullOrWhiteSpace(synthetic.Host))
        {
            trimmed = synthetic.Host;
        }

        if (trimmed.StartsWith("www.", StringComparison.OrdinalIgnoreCase) && trimmed.Length > 4)
        {
            trimmed = trimmed[4..];
        }

        return trimmed.ToLowerInvariant();
    }

    /// <summary>
    /// Extracts the clean primary brand token for grouped host summaries such as
    /// <c>upload.wikimedia.org</c> -&gt; <c>wikimedia</c> and <c>en.wikipedia.org</c> -&gt; <c>wikipedia</c>.
    /// </summary>
    public static string ExtractShortHostBrand(string? rawHost)
    {
        var host = NormalizeHost(rawHost);
        if (string.IsNullOrWhiteSpace(host))
        {
            return string.Empty;
        }

        var parts = host.Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length <= 1)
        {
            return host;
        }

        var idx = parts.Length - 2;
        if (parts.Length >= 3 && parts[^1].Length == 2 && CommonSecondLevelSuffixes.Contains(parts[^2]))
        {
            idx = parts.Length - 3;
        }

        return idx >= 0 && idx < parts.Length ? parts[idx] : parts[0];
    }

    /// <summary>
    /// Extracts the uppercase monogram letter for the 16x16 domain square icon:
    /// <c>eso.org</c> -&gt; <c>'E'</c>, <c>science.nasa.gov</c> -&gt; <c>'N'</c>.
    /// </summary>
    public static char ExtractMonogramLetter(string? rawHost)
    {
        var host = NormalizeHost(rawHost);
        if (string.IsNullOrWhiteSpace(host))
        {
            return '?';
        }

        var parts = host.Split('.', StringSplitOptions.RemoveEmptyEntries);
        string candidate;
        if (parts.Length >= 3 && IgnoredLeadingSubdomains.Contains(parts[0]))
        {
            candidate = ExtractShortHostBrand(host);
        }
        else if (parts.Length >= 2)
        {
            candidate = parts[0];
        }
        else
        {
            candidate = host;
        }

        for (var i = 0; i < candidate.Length; i++)
        {
            if (char.IsLetterOrDigit(candidate[i]))
            {
                return char.ToUpperInvariant(candidate[i]);
            }
        }

        return '?';
    }

    public static string FormatGroupedHostsLabel(IReadOnlyList<ExecutionTraceNode> groupedNodes)
    {
        var brands = new List<string>(3);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < groupedNodes.Count; i++)
        {
            var host = NormalizeHost(!string.IsNullOrWhiteSpace(groupedNodes[i].Host)
                ? groupedNodes[i].Host
                : groupedNodes[i].Url);
            var brand = ExtractShortHostBrand(host);
            if (string.IsNullOrWhiteSpace(brand))
            {
                brand = host;
            }

            if (!string.IsNullOrWhiteSpace(brand) && seen.Add(brand))
            {
                brands.Add(brand);
                if (brands.Count == 3)
                {
                    break;
                }
            }
        }

        if (brands.Count == 0)
        {
            return string.Empty;
        }

        var extra = seen.Count > brands.Count ? "…" : string.Empty;
        return $"({string.Join(" / ", brands)}{extra})";
    }

    public static int ResolveGroupedTimeoutSeconds(IReadOnlyList<ExecutionTraceNode> groupedNodes)
    {
        var maxSec = 0;
        for (var i = 0; i < groupedNodes.Count; i++)
        {
            if (groupedNodes[i].TimeoutSeconds > maxSec)
            {
                maxSec = groupedNodes[i].TimeoutSeconds;
            }
        }

        if (maxSec > 0)
        {
            return maxSec;
        }

        // Fall back to rounded average elapsed seconds if timeout seconds wasn't explicitly set
        long maxMs = 0;
        for (var i = 0; i < groupedNodes.Count; i++)
        {
            if (groupedNodes[i].ElapsedMs > maxMs)
            {
                maxMs = groupedNodes[i].ElapsedMs;
            }
        }

        return maxMs >= 1000 ? (int)Math.Round(maxMs / 1000.0) : 0;
    }

    /// <summary>
    /// Resolves structured trace nodes for a finalized <see cref="ChatMessage"/>.
    /// Uses persisted <see cref="ChatMessage.ExecutionTraceJson"/> when present; otherwise
    /// falls back cleanly to <see cref="ChatMessage.ReasoningContent"/> and legacy tool quote notes
    /// embedded in older database rows, returning clean body content free of duplicate tool quotes.
    /// </summary>
    public static List<ExecutionTraceNode> ResolveForMessage(ChatMessage msg, out string cleanBodyContent)
    {
        ArgumentNullException.ThrowIfNull(msg);
        cleanBodyContent = msg.Content ?? string.Empty;

        var nodes = ExecutionTraceCodec.Deserialize(msg.ExecutionTraceJson);
        if (nodes.Count > 0)
        {
            // Normalize any stale Running nodes on a completed/paused/errored message
            if (msg.Status != MessageStatus.Streaming)
            {
                for (var i = 0; i < nodes.Count; i++)
                {
                    if (nodes[i].Status == ExecutionTraceStatus.Running)
                    {
                        nodes[i].Status = msg.Status == MessageStatus.Error
                            ? ExecutionTraceStatus.Failed
                            : ExecutionTraceStatus.Completed;
                    }
                }
            }

            return nodes;
        }

        // Legacy compatibility path for pre-upgrade database messages
        var synthesized = new List<ExecutionTraceNode>();
        if (!string.IsNullOrWhiteSpace(msg.ReasoningContent))
        {
            var trimmedReasoning = msg.ReasoningContent.Trim();
            synthesized.Add(new ExecutionTraceNode
            {
                Id = $"legacy_t_{msg.Id}",
                Kind = ExecutionTraceNodeKind.Thinking,
                Status = ExecutionTraceStatus.Completed,
                Summary = ExtractThinkingHeadline(trimmedReasoning, isRunning: false),
                DetailText = trimmedReasoning,
                ElapsedMs = msg.ElapsedMs,
            });
        }

        if (!string.IsNullOrWhiteSpace(cleanBodyContent))
        {
            var (legacyTools, stripped) = TryExtractLegacyToolNotes(cleanBodyContent, msg.Id);
            if (legacyTools.Count > 0)
            {
                synthesized.AddRange(legacyTools);
                cleanBodyContent = stripped;
            }
        }

        return synthesized;
    }

    public static string FormatExportMarkdownSummary(IReadOnlyList<ExecutionTraceNode>? nodes)
    {
        if (nodes is null || nodes.Count == 0)
        {
            return string.Empty;
        }

        var sb = new StringBuilder(256);
        for (var i = 0; i < nodes.Count; i++)
        {
            var n = nodes[i];
            if (n.Kind == ExecutionTraceNodeKind.Thinking)
            {
                continue; // ReasoningContent is already exported separately
            }

            if (n.Kind == ExecutionTraceNodeKind.WebSearch)
            {
                var engine = string.IsNullOrWhiteSpace(n.EngineName) ? "Web" : n.EngineName;
                var sec = n.ElapsedMs > 0 ? $" · {FormatDurationSeconds(n.ElapsedMs)}" : string.Empty;
                sb.Append("> **").Append(CoreStrings.ToolShortName("web_search")).Append("** (").Append(engine).Append(") · ")
                  .Append(n.Summary ?? string.Empty);
                if (n.Status == ExecutionTraceStatus.Completed)
                {
                    sb.Append(" · ").Append(CoreStrings.TraceSearchHitsCount(n.ResultCount)).Append(sec);
                }
                else if (!string.IsNullOrWhiteSpace(n.ErrorMessage))
                {
                    sb.Append(" · ").Append(n.ErrorMessage);
                }

                sb.Append("\n\n");
            }
            else if (n.Kind == ExecutionTraceNodeKind.WebFetch)
            {
                var host = NormalizeHost(!string.IsNullOrWhiteSpace(n.Host) ? n.Host : n.Url);
                sb.Append("> **").Append(CoreStrings.ToolShortName("fetch_webpage")).Append("** · ");
                if (n.Status == ExecutionTraceStatus.Completed && !string.IsNullOrWhiteSpace(n.Url))
                {
                    var label = string.IsNullOrWhiteSpace(n.PageTitle) ? host : n.PageTitle;
                    sb.Append('[').Append(label).Append("](").Append(n.Url).Append(')');
                }
                else
                {
                    sb.Append('`').Append(host).Append('`');
                    if (!string.IsNullOrWhiteSpace(n.ErrorMessage))
                    {
                        sb.Append(" · ").Append(n.ErrorMessage);
                    }
                }

                sb.Append("\n\n");
            }
            else
            {
                sb.Append("> **").Append(n.ToolName ?? CoreStrings.TodoToolTag).Append("** · ")
                  .Append(n.Summary ?? n.StatusLabel ?? string.Empty).Append("\n\n");
            }
        }

        return sb.ToString();
    }

    private static bool IsFailedWebFetch(ExecutionTraceNode node) =>
        node.Kind == ExecutionTraceNodeKind.WebFetch &&
        node.Status is ExecutionTraceStatus.Timeout or ExecutionTraceStatus.Failed;

    private static string CleanHeadlineCandidate(string rawLine)
    {
        var s = rawLine.Trim();
        if (s.Length == 0)
        {
            return string.Empty;
        }

        // Strip common Markdown lead markers: headings, bullets, blockquotes, numbered lists
        s = LeadingMarkdownRegex().Replace(s, string.Empty).Trim();
        s = s.Replace("**", string.Empty, StringComparison.Ordinal)
             .Replace("__", string.Empty, StringComparison.Ordinal)
             .Replace("`", string.Empty, StringComparison.Ordinal);

        // Collapse internal whitespace
        s = MultiWhitespaceRegex().Replace(s, " ").Trim();
        return s;
    }

    private static int FindFirstSentenceBreak(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c is '。' or '！' or '？' or '；')
            {
                return i;
            }

            if (c is '.' or '!' or '?' or ';' && (i + 1 >= text.Length || char.IsWhiteSpace(text[i + 1])))
            {
                return i;
            }
        }

        return -1;
    }

    public static string TruncateVisualWidth(string text, int maxUnits)
    {
        if (string.IsNullOrEmpty(text) || maxUnits <= 2)
        {
            return text ?? string.Empty;
        }

        var units = 0;
        var cutIdx = -1;
        for (var i = 0; i < text.Length; i++)
        {
            var w = text[i] > 0x7F ? 2 : 1;
            if (units + w > maxUnits)
            {
                cutIdx = i;
                break;
            }

            units += w;
        }

        if (cutIdx < 0)
        {
            return text;
        }

        return text[..Math.Max(1, cutIdx)].TrimEnd() + "…";
    }

    private static (List<ExecutionTraceNode> Nodes, string StrippedContent) TryExtractLegacyToolNotes(string content, long messageId)
    {
        var normalized = content.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        var lines = normalized.Split('\n');
        var nodes = new List<ExecutionTraceNode>();
        var keptLines = new List<string>(lines.Length);
        var idx = 0;

        for (var i = 0; i < lines.Length; i++)
        {
            var trimmed = lines[i].Trim();
            if (TryParseLegacyToolLine(trimmed, messageId, idx, out var parsedNode))
            {
                nodes.Add(parsedNode);
                idx++;
                continue;
            }

            keptLines.Add(lines[i]);
        }

        if (nodes.Count == 0)
        {
            return (nodes, content);
        }

        var stripped = string.Join('\n', keptLines).TrimStart('\n');
        return (nodes, stripped);
    }

    private static bool TryParseLegacyToolLine(string trimmedLine, long messageId, int index, out ExecutionTraceNode node)
    {
        node = default!;
        if (!trimmedLine.StartsWith("> **", StringComparison.Ordinal))
        {
            return false;
        }

        if (CoreStrings.TryMatchLegacySearchHeader(trimmedLine, out var engine, out var rest))
        {
            var queryMatch = LegacyQuotedTextRegex().Match(rest);
            var query = queryMatch.Success ? queryMatch.Groups[1].Value.Trim() : rest;
            var count = CoreStrings.ExtractLegacySearchResultCount(rest);
            var msMatch = LegacyMsRegex().Match(rest);
            var elapsedMs = msMatch.Success && long.TryParse(msMatch.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedMs)
                ? parsedMs
                : 0;
            var failed = CoreStrings.ContainsLegacyFailureKeyword(rest);

            node = new ExecutionTraceNode
            {
                Id = $"legacy_ws_{messageId}_{index}",
                Kind = ExecutionTraceNodeKind.WebSearch,
                Status = failed ? ExecutionTraceStatus.Failed : ExecutionTraceStatus.Completed,
                ToolName = "web_search",
                EngineName = engine,
                Summary = query,
                ResultCount = count,
                ElapsedMs = elapsedMs,
                ErrorMessage = failed ? rest : null,
            };
            return true;
        }

        if (CoreStrings.TryMatchLegacyFetchHeader(trimmedLine, out var fetchRest))
        {
            var linkMatch = LegacyMarkdownLinkRegex().Match(fetchRest);
            if (linkMatch.Success)
            {
                var title = linkMatch.Groups[1].Value.Trim();
                var url = linkMatch.Groups[2].Value.Trim();
                var host = NormalizeHost(url);
                node = new ExecutionTraceNode
                {
                    Id = $"legacy_wf_{messageId}_{index}",
                    Kind = ExecutionTraceNodeKind.WebFetch,
                    Status = ExecutionTraceStatus.Completed,
                    ToolName = "fetch_webpage",
                    Url = url,
                    Host = host,
                    PageTitle = title,
                    Summary = host,
                };
                return true;
            }

            var hostMatch = LegacyBacktickHostRegex().Match(fetchRest);
            var failedHost = hostMatch.Success ? NormalizeHost(hostMatch.Groups[1].Value) : string.Empty;
            var isTimeout = CoreStrings.ContainsLegacyTimeoutKeyword(fetchRest);
            var timeoutSec = CoreStrings.ExtractLegacyTimeoutSeconds(fetchRest);

            node = new ExecutionTraceNode
            {
                Id = $"legacy_wf_{messageId}_{index}",
                Kind = ExecutionTraceNodeKind.WebFetch,
                Status = isTimeout ? ExecutionTraceStatus.Timeout : ExecutionTraceStatus.Failed,
                ToolName = "fetch_webpage",
                Host = failedHost,
                Summary = string.IsNullOrWhiteSpace(failedHost) ? fetchRest : failedHost,
                TimeoutSeconds = timeoutSec,
                ErrorMessage = fetchRest,
            };
            return true;
        }

        if (CoreStrings.TryMatchLegacyTodoHeader(trimmedLine, out var todoRest))
        {
            var clean = todoRest.Replace("**", string.Empty, StringComparison.Ordinal);
            var failed = CoreStrings.ContainsLegacyFailureKeyword(clean);
            node = new ExecutionTraceNode
            {
                Id = $"legacy_td_{messageId}_{index}",
                Kind = ExecutionTraceNodeKind.TodoTool,
                Status = failed ? ExecutionTraceStatus.Failed : ExecutionTraceStatus.Completed,
                ToolName = "todo",
                Summary = clean,
                DetailText = clean,
            };
            return true;
        }

        return false;
    }

    [GeneratedRegex(@"^(?:#{1,6}\s+|>\s*|[-*+]\s+|\d+[.)\u3001]\s+)+", RegexOptions.Compiled)]
    private static partial Regex LeadingMarkdownRegex();

    [GeneratedRegex(@"\s+", RegexOptions.Compiled)]
    private static partial Regex MultiWhitespaceRegex();

    [GeneratedRegex(@"[\u300C""]([^\u300D""]+)[\u300D""]", RegexOptions.Compiled)]
    private static partial Regex LegacyQuotedTextRegex();

    [GeneratedRegex(@"(\d+)\s*ms", RegexOptions.Compiled | RegexOptions.IgnoreCase)]
    private static partial Regex LegacyMsRegex();

    [GeneratedRegex(@"\[([^\]]+)\]\((https?://[^)\s]+)\)", RegexOptions.Compiled)]
    private static partial Regex LegacyMarkdownLinkRegex();

    [GeneratedRegex(@"`([^`]+)`", RegexOptions.Compiled)]
    private static partial Regex LegacyBacktickHostRegex();
}

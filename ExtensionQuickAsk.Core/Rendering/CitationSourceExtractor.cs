using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ExtensionQuickAsk.Core.Localization;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Security;

namespace ExtensionQuickAsk.Core.Rendering;

public sealed record CitationSource(
    int Index,
    string Title,
    string Url,
    string Host,
    string? SourceLabel = null,
    bool IsWebFetch = false);

/// <summary>
/// Extracts deduplicated, whitelist-validated citation sources from a turn's <c>tool</c> messages
/// (<c>web_search</c> results numbered 1..N first, followed by <c>fetch_webpage</c> results)
/// and provides Markdown fallback formatting (Spec 12.4).
/// </summary>
public static partial class CitationSourceExtractor
{
    public static IReadOnlyList<CitationSource> ExtractForTurn(
        IReadOnlyList<ChatMessage> messages,
        int turnIndex)
    {
        if (messages is null || messages.Count == 0)
        {
            return [];
        }

        var searchSources = new List<(string Title, string Url, string Host, string? SourceLabel)>();
        var fetchSources = new List<(string Title, string Url, string Host, string? SourceLabel)>();
        var seenUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < messages.Count; i++)
        {
            var msg = messages[i];
            if (msg.TurnIndex != turnIndex ||
                !string.Equals(msg.Role, ChatMessageRole.Tool, StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrWhiteSpace(msg.Content))
            {
                continue;
            }

            ExtractFromToolJson(msg.Content, searchSources, fetchSources, seenUrls);
        }

        return NumberSources(searchSources, fetchSources);
    }

    public static IReadOnlyList<CitationSource> ExtractFromRawToolPayloads(IEnumerable<string> toolJsonPayloads)
    {
        var searchSources = new List<(string Title, string Url, string Host, string? SourceLabel)>();
        var fetchSources = new List<(string Title, string Url, string Host, string? SourceLabel)>();
        var seenUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var json in toolJsonPayloads)
        {
            if (!string.IsNullOrWhiteSpace(json))
            {
                ExtractFromToolJson(json, searchSources, fetchSources, seenUrls);
            }
        }

        return NumberSources(searchSources, fetchSources);
    }

    public static string BuildFallbackMarkdownList(IReadOnlyList<CitationSource> sources)
    {
        if (sources is null || sources.Count == 0)
        {
            return string.Empty;
        }

        var sb = new StringBuilder(sources.Count * 96);
        sb.AppendLine();
        sb.AppendLine(CoreStrings.CitationFallbackMarkdownHeading(sources.Count));
        sb.AppendLine();
        foreach (var src in sources)
        {
            var safeTitle = EscapeMarkdownText(src.Title);
            sb.Append(CultureInfo.InvariantCulture, $"{src.Index}. [{safeTitle}]({src.Url}) · `{src.Host}`\n");
        }

        return sb.ToString();
    }

    public static CitationSource? FindByUrl(IReadOnlyList<CitationSource> sources, string? url)
    {
        if (sources is null || sources.Count == 0 || string.IsNullOrWhiteSpace(url))
        {
            return null;
        }

        var trimmed = url.Trim().TrimEnd('/');
        for (var i = 0; i < sources.Count; i++)
        {
            if (string.Equals(sources[i].Url.TrimEnd('/'), trimmed, StringComparison.OrdinalIgnoreCase))
            {
                return sources[i];
            }
        }

        return null;
    }

    /// <summary>
    /// Splits a plain text span into literal segments and inline citation references matching
    /// <c>[1]</c>, <c>[1][2]</c>, <c>【3】</c>, or <c>[^2]</c> when the index resolves within <paramref name="sources"/>.
    /// Out-of-range markers remain untouched as plain text.
    /// </summary>
    public static IReadOnlyList<(string? LiteralText, CitationSource? Citation)> SplitInlineCitations(
        string text,
        IReadOnlyList<CitationSource>? sources)
    {
        if (string.IsNullOrEmpty(text) || sources is null || sources.Count == 0)
        {
            return [(text, null)];
        }

        if (!text.Contains('[', StringComparison.Ordinal) && !text.Contains('【', StringComparison.Ordinal))
        {
            return [(text, null)];
        }

        var matches = InlineCitationRegex().Matches(text);
        if (matches.Count == 0)
        {
            return [(text, null)];
        }

        var result = new List<(string? LiteralText, CitationSource? Citation)>(matches.Count * 2 + 1);
        var pos = 0;

        foreach (Match m in matches)
        {
            var numStr = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
            if (!int.TryParse(numStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out var idx) ||
                idx < 1 ||
                idx > sources.Count)
            {
                continue;
            }

            if (m.Index > pos)
            {
                result.Add((text[pos..m.Index], null));
            }

            result.Add((null, sources[idx - 1]));
            pos = m.Index + m.Length;
        }

        if (pos == 0)
        {
            return [(text, null)];
        }

        if (pos < text.Length)
        {
            result.Add((text[pos..], null));
        }

        return result;
    }

    private static void ExtractFromToolJson(
        string json,
        List<(string Title, string Url, string Host, string? SourceLabel)> searchSources,
        List<(string Title, string Url, string Host, string? SourceLabel)> fetchSources,
        HashSet<string> seenUrls)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            if (root.TryGetProperty("ok", out var okProp) && okProp.ValueKind == JsonValueKind.False)
            {
                return;
            }

            // 1. web_search payload: { ok: true, results: [ { title, url, source } ] }
            if (root.TryGetProperty("results", out var resultsProp) && resultsProp.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in resultsProp.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    var rawUrl = GetOptionalString(item, "url");
                    var rawTitle = GetOptionalString(item, "title");
                    var rawSource = GetOptionalString(item, "source");
                    TryAddSource(rawUrl, rawTitle, rawSource, searchSources, seenUrls);
                }

                return;
            }

            // 2. fetch_webpage payload: { ok: true, url: "...", title: "..." }
            var fetchedUrl = GetOptionalString(root, "url");
            if (!string.IsNullOrWhiteSpace(fetchedUrl))
            {
                var fetchedTitle = GetOptionalString(root, "title");
                TryAddSource(fetchedUrl, fetchedTitle, null, fetchSources, seenUrls);
            }
        }
        catch (JsonException)
        {
        }
    }

    private static void TryAddSource(
        string? rawUrl,
        string? rawTitle,
        string? sourceLabel,
        List<(string Title, string Url, string Host, string? SourceLabel)> bucket,
        HashSet<string> seenUrls)
    {
        // Enforce mandatory link whitelist (Spec 12.2)
        var validation = SafeLinkPolicy.ValidateLink(rawUrl);
        if (!validation.IsAllowed || string.IsNullOrWhiteSpace(validation.NormalizedUrl))
        {
            return;
        }

        if (!Uri.TryCreate(validation.NormalizedUrl, UriKind.Absolute, out var uri) ||
            (uri.Scheme is not ("http" or "https")) ||
            string.IsNullOrWhiteSpace(uri.Host))
        {
            return;
        }

        if (!seenUrls.Add(validation.NormalizedUrl))
        {
            return;
        }

        var host = NormalizeDisplayHost(uri.Host);
        var title = string.IsNullOrWhiteSpace(rawTitle) ? host : rawTitle.Trim();
        bucket.Add((title, validation.NormalizedUrl, host, sourceLabel?.Trim()));
    }

    private static List<CitationSource> NumberSources(
        List<(string Title, string Url, string Host, string? SourceLabel)> searchSources,
        List<(string Title, string Url, string Host, string? SourceLabel)> fetchSources)
    {
        var list = new List<CitationSource>(searchSources.Count + fetchSources.Count);
        var idx = 1;
        foreach (var s in searchSources)
        {
            list.Add(new CitationSource(idx++, s.Title, s.Url, s.Host, s.SourceLabel, IsWebFetch: false));
        }

        foreach (var f in fetchSources)
        {
            list.Add(new CitationSource(idx++, f.Title, f.Url, f.Host, f.SourceLabel, IsWebFetch: true));
        }

        return list;
    }

    private static string NormalizeDisplayHost(string host) =>
        host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) && host.Length > 4
            ? host[4..]
            : host;

    private static string? GetOptionalString(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString()
            : null;

    private static string EscapeMarkdownText(string text) =>
        text.Replace("[", "\\[", StringComparison.Ordinal)
            .Replace("]", "\\]", StringComparison.Ordinal)
            .Replace('\r', ' ')
            .Replace('\n', ' ');

    [GeneratedRegex(@"(?:\[\^?(\d{1,2})\]|【(\d{1,2})】)", RegexOptions.CultureInvariant)]
    private static partial Regex InlineCitationRegex();
}

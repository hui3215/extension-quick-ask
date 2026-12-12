using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Providers;

namespace ExtensionQuickAsk.Core.Services;

public sealed record WebPageFetchResult(
    bool Success,
    string Url,
    string Title,
    string Content,
    string? ErrorMessage = null);

public static partial class WebPageContentFetcher
{
    private const int MaxDownloadBytes = 1_500_000;
    private const int MaxExtractedChars = 12_000;

    public static bool TryExtractSingleHttpUrl(string? text, out Uri? uri)
    {
        uri = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var trimmed = text.Trim();
        if (trimmed.Contains('\n', StringComparison.Ordinal) ||
            trimmed.Contains('\r', StringComparison.Ordinal) ||
            trimmed.Contains(' ', StringComparison.Ordinal) ||
            trimmed.Length > 2048)
        {
            return false;
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var parsed))
        {
            return false;
        }

        if (parsed.Scheme is not ("http" or "https") || string.IsNullOrWhiteSpace(parsed.Host))
        {
            return false;
        }

        uri = parsed;
        return true;
    }

    public static async Task<WebPageFetchResult> FetchReadableTextAsync(
        Uri url,
        GlobalChatSettings settings,
        HttpClient? overrideClient = null,
        CancellationToken cancellationToken = default)
    {
        if (url.Scheme is not ("http" or "https"))
        {
            return new WebPageFetchResult(false, url.AbsoluteUri, string.Empty, string.Empty, "仅支持抓取 http/https 网页链接。");
        }

        var client = overrideClient ?? AiProviderBase.GetPooledHttpClient(settings);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(10));

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) ExtensionQuickAsk/0.1");
            req.Headers.TryAddWithoutValidation("Accept", "text/html,text/plain,application/xhtml+xml,application/json;q=0.8,*/*;q=0.5");

            using var resp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                return new WebPageFetchResult(false, url.AbsoluteUri, string.Empty, string.Empty, $"网页返回 HTTP {(int)resp.StatusCode}。");
            }

            await using var stream = await resp.Content.ReadAsStreamAsync(cts.Token).ConfigureAwait(false);
            var rawText = await ReadLimitedUtf8Async(stream, MaxDownloadBytes, cts.Token).ConfigureAwait(false);
            var mediaType = resp.Content.Headers.ContentType?.MediaType ?? string.Empty;

            if (mediaType.Contains("html", StringComparison.OrdinalIgnoreCase) || rawText.Contains("<html", StringComparison.OrdinalIgnoreCase) || rawText.Contains("<body", StringComparison.OrdinalIgnoreCase))
            {
                var (title, extracted) = ExtractFromHtml(rawText);
                if (string.IsNullOrWhiteSpace(extracted))
                {
                    return new WebPageFetchResult(false, url.AbsoluteUri, title, string.Empty, "未能从该网页提取到有效正文（可能是纯前端动态渲染页面）。");
                }

                return new WebPageFetchResult(true, url.AbsoluteUri, title, Truncate(extracted, MaxExtractedChars));
            }

            var plain = NormalizeWhitespace(rawText);
            return string.IsNullOrWhiteSpace(plain)
                ? new WebPageFetchResult(false, url.AbsoluteUri, url.Host, string.Empty, "目标页面正文为空。")
                : new WebPageFetchResult(true, url.AbsoluteUri, url.Host, Truncate(plain, MaxExtractedChars));
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new WebPageFetchResult(false, url.AbsoluteUri, string.Empty, string.Empty, "抓取网页超时（10 秒）。");
        }
        catch (Exception ex)
        {
            return new WebPageFetchResult(false, url.AbsoluteUri, string.Empty, string.Empty, $"抓取网页失败：{ex.Message}");
        }
    }

    public static (string Title, string Content) ExtractFromHtml(string html)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return (string.Empty, string.Empty);
        }

        var title = string.Empty;
        var titleMatch = HtmlTitleRegex().Match(html);
        if (titleMatch.Success)
        {
            title = NormalizeWhitespace(WebUtility.HtmlDecode(titleMatch.Groups[1].Value));
        }

        var cleaned = ScriptStyleNavBlockRegex().Replace(html, " ");
        cleaned = BlockTagRegex().Replace(cleaned, "\n");
        cleaned = AllHtmlTagsRegex().Replace(cleaned, " ");
        cleaned = WebUtility.HtmlDecode(cleaned);
        var normalized = NormalizeWhitespace(cleaned);

        return (title, normalized);
    }

    private static async Task<string> ReadLimitedUtf8Async(Stream stream, int maxBytes, CancellationToken ct)
    {
        using var ms = new MemoryStream();
        var buffer = new byte[8192];
        var remaining = maxBytes;
        while (remaining > 0)
        {
            var toRead = Math.Min(buffer.Length, remaining);
            var read = await stream.ReadAsync(buffer.AsMemory(0, toRead), ct).ConfigureAwait(false);
            if (read <= 0)
            {
                break;
            }

            ms.Write(buffer, 0, read);
            remaining -= read;
        }

        return Encoding.UTF8.GetString(ms.ToArray());
    }

    private static string NormalizeWhitespace(string input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return string.Empty;
        }

        var lines = input.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Split('\n');

        var sb = new StringBuilder(Math.Min(input.Length, MaxExtractedChars + 256));
        var blankStreak = 0;
        foreach (var rawLine in lines)
        {
            var line = MultiSpaceRegex().Replace(rawLine, " ").Trim();
            if (string.IsNullOrEmpty(line))
            {
                blankStreak++;
                if (blankStreak == 1 && sb.Length > 0)
                {
                    sb.Append('\n');
                }

                continue;
            }

            blankStreak = 0;
            sb.Append(line).Append('\n');
        }

        return sb.ToString().Trim();
    }

    private static string Truncate(string text, int maxChars) =>
        text.Length <= maxChars ? text : text[..maxChars] + "\n\n[正文已截断]";

    [GeneratedRegex(@"<title[^>]*>([\s\S]*?)</title>", RegexOptions.Compiled | RegexOptions.IgnoreCase)]
    private static partial Regex HtmlTitleRegex();

    [GeneratedRegex(@"<(script|style|noscript|svg|nav|footer|iframe)[^>]*>[\s\S]*?</\1>", RegexOptions.Compiled | RegexOptions.IgnoreCase)]
    private static partial Regex ScriptStyleNavBlockRegex();

    [GeneratedRegex(@"</?(p|div|br|li|tr|h[1-6]|article|section|header|blockquote|pre)[^>]*>", RegexOptions.Compiled | RegexOptions.IgnoreCase)]
    private static partial Regex BlockTagRegex();

    [GeneratedRegex(@"<[^>]+>", RegexOptions.Compiled)]
    private static partial Regex AllHtmlTagsRegex();

    [GeneratedRegex(@"[ \t]{2,}", RegexOptions.Compiled)]
    private static partial Regex MultiSpaceRegex();
}

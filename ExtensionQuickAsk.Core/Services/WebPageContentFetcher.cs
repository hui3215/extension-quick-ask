using System.Net;
using System.Net.Sockets;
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

    public static bool IsPrivateOrLocalUri(Uri? uri)
    {
        if (uri is null || uri.Scheme is not ("http" or "https") || string.IsNullOrWhiteSpace(uri.Host))
        {
            return true;
        }

        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            return true;
        }

        var host = uri.DnsSafeHost.Trim().Trim('[', ']').TrimEnd('.').ToLowerInvariant();
        if (string.IsNullOrEmpty(host) ||
            string.Equals(host, "localhost", StringComparison.Ordinal) ||
            host.EndsWith(".localhost", StringComparison.Ordinal) ||
            host.EndsWith(".local", StringComparison.Ordinal) ||
            host.EndsWith(".internal", StringComparison.Ordinal) ||
            host.EndsWith(".home.arpa", StringComparison.Ordinal))
        {
            return true;
        }

        if (IPAddress.TryParse(host, out var ip))
        {
            return IsPrivateOrLocalIp(ip);
        }

        return false;
    }

    public static bool IsPrivateOrLocalIp(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (IPAddress.IsLoopback(address))
        {
            return true;
        }

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = address.GetAddressBytes();
            return b[0] == 0 ||                                      // 0.0.0.0/8
                   b[0] == 10 ||                                     // 10.0.0.0/8
                   (b[0] == 100 && b[1] >= 64 && b[1] <= 127) ||     // 100.64.0.0/10 (CGNAT)
                   b[0] == 127 ||                                    // 127.0.0.0/8
                   (b[0] == 169 && b[1] == 254) ||                   // 169.254.0.0/16 (Link-local / Cloud metadata)
                   (b[0] == 172 && b[1] >= 16 && b[1] <= 31) ||      // 172.16.0.0/12
                   (b[0] == 192 && b[1] == 168) ||                   // 192.168.0.0/16
                   b[0] >= 224;                                      // Multicast & Reserved
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (address.IsIPv6LinkLocal ||
                address.IsIPv6SiteLocal ||
                address.IsIPv6Multicast ||
                address.Equals(IPAddress.IPv6Any) ||
                address.Equals(IPAddress.IPv6None))
            {
                return true;
            }

            var b = address.GetAddressBytes();
            return (b[0] & 0xFE) == 0xFC; // fc00::/7 Unique Local Address
        }

        return true;
    }

    public static Task<WebPageFetchResult> FetchReadableTextAsync(
        Uri url,
        GlobalChatSettings settings,
        HttpClient? overrideClient = null,
        CancellationToken cancellationToken = default) =>
        FetchReadableTextAsync(
            url,
            settings,
            MaxExtractedChars,
            blockPrivateNetwork: false,
            overrideClient: overrideClient,
            cancellationToken: cancellationToken);

    public static async Task<WebPageFetchResult> FetchReadableTextAsync(
        Uri url,
        GlobalChatSettings settings,
        int maxExtractedChars,
        bool blockPrivateNetwork,
        HttpClient? overrideClient = null,
        int timeoutSeconds = 12,
        CancellationToken cancellationToken = default)
    {
        if (url.Scheme is not ("http" or "https"))
        {
            return new WebPageFetchResult(false, url.AbsoluteUri, string.Empty, string.Empty, "仅支持抓取 http/https 网页链接。");
        }

        var effectiveMaxChars = Math.Clamp(maxExtractedChars, 1000, 15_000);
        if (blockPrivateNetwork)
        {
            if (IsPrivateOrLocalUri(url))
            {
                return new WebPageFetchResult(false, url.AbsoluteUri, string.Empty, string.Empty, "安全限制：AI 工具禁止访问本机或内网/保留网段地址。");
            }

            if (overrideClient is null &&
                string.IsNullOrWhiteSpace(settings.HttpProxy) &&
                !IPAddress.TryParse(url.DnsSafeHost.Trim('[', ']'), out _))
            {
                try
                {
                    using var dnsCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    dnsCts.CancelAfter(TimeSpan.FromSeconds(4));
                    var resolvedIps = await Dns.GetHostAddressesAsync(url.DnsSafeHost, dnsCts.Token).ConfigureAwait(false);
                    if (resolvedIps.Any(IsPrivateOrLocalIp))
                    {
                        return new WebPageFetchResult(false, url.AbsoluteUri, string.Empty, string.Empty, "安全限制：目标域名解析到本机或内网地址，已拒绝抓取。");
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch
                {
                    // Let HttpClient handle or report connectivity/DNS errors cleanly
                }
            }
        }

        var effectiveTimeoutSeconds = Math.Clamp(timeoutSeconds, 5, 30);
        var client = overrideClient ?? AiProviderBase.GetPooledHttpClient(settings);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(effectiveTimeoutSeconds));

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) ExtensionQuickAsk/0.1");
            req.Headers.TryAddWithoutValidation("Accept", "text/html,text/plain,application/xhtml+xml,application/json;q=0.8,*/*;q=0.5");

            using var resp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
            var finalUri = resp.RequestMessage?.RequestUri ?? url;
            if (blockPrivateNetwork && IsPrivateOrLocalUri(finalUri))
            {
                return new WebPageFetchResult(false, url.AbsoluteUri, string.Empty, string.Empty, "安全限制：目标链接重定向到了本机或内网地址，已拦截。");
            }

            if (!resp.IsSuccessStatusCode)
            {
                return new WebPageFetchResult(false, finalUri.AbsoluteUri, string.Empty, string.Empty, $"网页返回 HTTP {(int)resp.StatusCode}。");
            }

            await using var stream = await resp.Content.ReadAsStreamAsync(cts.Token).ConfigureAwait(false);
            var rawText = await ReadLimitedUtf8Async(stream, MaxDownloadBytes, cts.Token).ConfigureAwait(false);
            var mediaType = resp.Content.Headers.ContentType?.MediaType ?? string.Empty;

            if (mediaType.Contains("html", StringComparison.OrdinalIgnoreCase) || rawText.Contains("<html", StringComparison.OrdinalIgnoreCase) || rawText.Contains("<body", StringComparison.OrdinalIgnoreCase))
            {
                var (title, extracted) = ExtractFromHtml(rawText);
                var imageBlock = FormatExtractedImageBlock(ExtractImageUrlsFromHtml(rawText, finalUri));
                if (string.IsNullOrWhiteSpace(extracted) && string.IsNullOrWhiteSpace(imageBlock))
                {
                    return new WebPageFetchResult(false, finalUri.AbsoluteUri, title, string.Empty, "未能从该网页提取到有效正文（可能是纯前端动态渲染页面）。");
                }

                if (string.IsNullOrWhiteSpace(imageBlock))
                {
                    return new WebPageFetchResult(true, finalUri.AbsoluteUri, title, Truncate(extracted, effectiveMaxChars));
                }

                var textBudget = Math.Max(400, effectiveMaxChars - imageBlock.Length - 2);
                var combined = string.IsNullOrWhiteSpace(extracted)
                    ? imageBlock
                    : $"{Truncate(extracted, textBudget)}\n\n{imageBlock}";
                return new WebPageFetchResult(true, finalUri.AbsoluteUri, title, combined);
            }

            var plain = NormalizeWhitespace(rawText);
            return string.IsNullOrWhiteSpace(plain)
                ? new WebPageFetchResult(false, finalUri.AbsoluteUri, finalUri.Host, string.Empty, "目标页面正文为空。")
                : new WebPageFetchResult(true, finalUri.AbsoluteUri, finalUri.Host, Truncate(plain, effectiveMaxChars));
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new WebPageFetchResult(false, url.AbsoluteUri, string.Empty, string.Empty, $"抓取网页超时（{effectiveTimeoutSeconds} 秒）。");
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

    public static IReadOnlyList<(string Alt, string Url)> ExtractImageUrlsFromHtml(string html, Uri? baseUri, int maxImages = 6)
    {
        if (string.IsNullOrWhiteSpace(html) || maxImages <= 0)
        {
            return [];
        }

        var results = new List<(string Alt, string Url)>(maxImages);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void TryAddCandidate(string? rawUrl, string? rawAlt)
        {
            if (results.Count >= maxImages || string.IsNullOrWhiteSpace(rawUrl))
            {
                return;
            }

            var decodedUrl = WebUtility.HtmlDecode(rawUrl).Trim();
            if (decodedUrl.Length == 0 ||
                decodedUrl.StartsWith("data:", StringComparison.OrdinalIgnoreCase) ||
                decodedUrl.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            Uri? resolved;
            if (Uri.TryCreate(decodedUrl, UriKind.Absolute, out var abs))
            {
                resolved = abs;
            }
            else if (baseUri is not null && Uri.TryCreate(baseUri, decodedUrl, out var rel))
            {
                resolved = rel;
            }
            else
            {
                return;
            }

            if (resolved.Scheme is not ("http" or "https"))
            {
                return;
            }

            var path = resolved.AbsolutePath;
            if (path.EndsWith(".ico", StringComparison.OrdinalIgnoreCase) ||
                path.Contains("favicon", StringComparison.OrdinalIgnoreCase) ||
                path.Contains("/pixel", StringComparison.OrdinalIgnoreCase) ||
                path.Contains("doubleclick", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (!seen.Add(resolved.AbsoluteUri))
            {
                return;
            }

            var alt = string.IsNullOrWhiteSpace(rawAlt)
                ? string.Empty
                : NormalizeWhitespace(WebUtility.HtmlDecode(rawAlt)).Replace("\n", " ", StringComparison.Ordinal);
            if (alt.Length > 80)
            {
                alt = alt[..79] + "…";
            }

            results.Add((alt, resolved.AbsoluteUri));
        }

        // 1. Prioritize Open Graph / Twitter primary image metadata
        foreach (Match meta in HtmlMetaTagRegex().Matches(html))
        {
            if (results.Count >= maxImages)
            {
                break;
            }

            var tag = meta.Value;
            var prop = ExtractHtmlAttribute(tag, "property") ?? ExtractHtmlAttribute(tag, "name");
            if (prop is not null &&
                (prop.Equals("og:image", StringComparison.OrdinalIgnoreCase) ||
                 prop.Equals("og:image:secure_url", StringComparison.OrdinalIgnoreCase) ||
                 prop.Equals("twitter:image", StringComparison.OrdinalIgnoreCase)))
            {
                TryAddCandidate(ExtractHtmlAttribute(tag, "content"), "主图");
            }
        }

        // 2. Extract content <img> URLs after removing script/style/nav/footer chrome
        var contentHtml = ScriptStyleNavBlockRegex().Replace(html, " ");
        foreach (Match img in HtmlImgTagRegex().Matches(contentHtml))
        {
            if (results.Count >= maxImages)
            {
                break;
            }

            var tag = img.Value;
            var src = ExtractHtmlAttribute(tag, "src") ?? ExtractHtmlAttribute(tag, "data-src");
            var alt = ExtractHtmlAttribute(tag, "alt") ?? ExtractHtmlAttribute(tag, "title");
            TryAddCandidate(src, alt);
        }

        return results;
    }

    private static string FormatExtractedImageBlock(IReadOnlyList<(string Alt, string Url)> images)
    {
        if (images.Count == 0)
        {
            return string.Empty;
        }

        var sb = new StringBuilder(256);
        sb.Append("[页面图片直链]");
        foreach (var (alt, url) in images)
        {
            sb.Append('\n').Append("- ");
            if (!string.IsNullOrWhiteSpace(alt))
            {
                sb.Append(alt).Append(": ");
            }

            sb.Append(url);
        }

        return sb.ToString();
    }

    private static string? ExtractHtmlAttribute(string tag, string attrName)
    {
        foreach (Match m in HtmlAttributeRegex().Matches(tag))
        {
            if (string.Equals(m.Groups[1].Value, attrName, StringComparison.OrdinalIgnoreCase))
            {
                var val = m.Groups[2].Success ? m.Groups[2].Value
                    : m.Groups[3].Success ? m.Groups[3].Value
                    : m.Groups[4].Value;
                if (!string.IsNullOrWhiteSpace(val))
                {
                    return val;
                }
            }
        }

        return null;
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

    [GeneratedRegex(@"<meta\b[^>]*>", RegexOptions.Compiled | RegexOptions.IgnoreCase)]
    private static partial Regex HtmlMetaTagRegex();

    [GeneratedRegex(@"<img\b[^>]*>", RegexOptions.Compiled | RegexOptions.IgnoreCase)]
    private static partial Regex HtmlImgTagRegex();

    [GeneratedRegex(@"([a-zA-Z0-9_-]+)\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s>""']+))", RegexOptions.Compiled)]
    private static partial Regex HtmlAttributeRegex();
}

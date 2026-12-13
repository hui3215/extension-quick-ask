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
                if (string.IsNullOrWhiteSpace(extracted))
                {
                    return new WebPageFetchResult(false, finalUri.AbsoluteUri, title, string.Empty, "未能从该网页提取到有效正文（可能是纯前端动态渲染页面）。");
                }

                return new WebPageFetchResult(true, finalUri.AbsoluteUri, title, Truncate(extracted, effectiveMaxChars));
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

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using ExtensionQuickAsk.Core.Localization;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Utilities;

namespace ExtensionQuickAsk.Core.Services;

public sealed record WebPageFetchResult(
    bool Success,
    string Url,
    string Title,
    string Content,
    string? ErrorMessage = null,
    bool IsTimeout = false,
    int TimeoutSeconds = 0,
    long ElapsedMs = 0);

public static partial class WebPageContentFetcher
{
    private const int MaxDownloadBytes = 1_500_000;
    private const int MaxExtractedChars = 12_000;
    private const int MaxRedirects = NetworkSafetyHelper.DefaultMaxRedirects;
    private const string FetchUserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) ExtensionQuickAsk/0.4";

    private static readonly ConcurrentDictionary<string, HttpClient> PooledClients = new(StringComparer.OrdinalIgnoreCase);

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

    public static bool IsPrivateOrLocalUri(Uri? uri) => NetworkSafetyHelper.IsPrivateOrLocalUri(uri);

    public static bool IsPrivateOrLocalIp(IPAddress address) => NetworkSafetyHelper.IsPrivateOrLocalIp(address);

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
            timeoutSeconds: 12,
            dnsResolver: null,
            cancellationToken: cancellationToken);

    public static Task<WebPageFetchResult> FetchReadableTextAsync(
        Uri url,
        GlobalChatSettings settings,
        int maxExtractedChars,
        bool blockPrivateNetwork,
        HttpClient? overrideClient = null,
        int timeoutSeconds = 12,
        CancellationToken cancellationToken = default) =>
        FetchReadableTextAsync(
            url,
            settings,
            maxExtractedChars,
            blockPrivateNetwork,
            overrideClient,
            timeoutSeconds,
            dnsResolver: null,
            cancellationToken);

    public static async Task<WebPageFetchResult> FetchReadableTextAsync(
        Uri url,
        GlobalChatSettings settings,
        int maxExtractedChars,
        bool blockPrivateNetwork,
        HttpClient? overrideClient,
        int timeoutSeconds,
        Func<string, CancellationToken, Task<IPAddress[]>>? dnsResolver,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(url);
        settings ??= GlobalChatSettings.Default;

        if (!url.IsAbsoluteUri || url.Scheme is not ("http" or "https"))
        {
            return new WebPageFetchResult(false, url.ToString(), string.Empty, string.Empty, CoreStrings.WebFetchHttpOnly);
        }

        var effectiveMaxChars = Math.Clamp(maxExtractedChars, 1000, 15_000);
        if (blockPrivateNetwork && IsPrivateOrLocalUri(url))
        {
            return new WebPageFetchResult(false, url.AbsoluteUri, string.Empty, string.Empty, CoreStrings.WebFetchPrivateBlocked);
        }

        var effectiveTimeoutSeconds = Math.Clamp(timeoutSeconds, 5, 30);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(effectiveTimeoutSeconds));
        var sw = Stopwatch.StartNew();

        var hasExplicitDns = dnsResolver is not null;
        var hasProxy = !string.IsNullOrWhiteSpace(settings.HttpProxy);
        var skipDnsLookup = !hasExplicitDns && (overrideClient is not null || hasProxy);

        try
        {
            var client = overrideClient ?? GetOrCreateHttpClient(settings);

            using var resp = await NetworkSafetyHelper.SendWithSafeRedirectsAsync(
                client,
                url,
                CreateFetchRequest,
                validatePrivateNetwork: blockPrivateNetwork,
                maxRedirects: MaxRedirects,
                dnsResolver: dnsResolver,
                skipDnsLookup: skipDnsLookup,
                failClosedOnDnsError: hasExplicitDns,
                completionOption: HttpCompletionOption.ResponseHeadersRead,
                cancellationToken: cts.Token).ConfigureAwait(false);

            var finalUri = resp.RequestMessage?.RequestUri ?? url;
            if (!resp.IsSuccessStatusCode)
            {
                return new WebPageFetchResult(
                    false,
                    finalUri.AbsoluteUri,
                    string.Empty,
                    string.Empty,
                    CoreStrings.WebFetchHttpStatus((int)resp.StatusCode),
                    ElapsedMs: sw.ElapsedMilliseconds);
            }

            await using var stream = await resp.Content.ReadAsStreamAsync(cts.Token).ConfigureAwait(false);
            var charset = resp.Content.Headers.ContentType?.CharSet;
            var rawText = await ReadLimitedTextAsync(stream, charset, MaxDownloadBytes, cts.Token).ConfigureAwait(false);
            var mediaType = resp.Content.Headers.ContentType?.MediaType ?? string.Empty;

            if (mediaType.Contains("html", StringComparison.OrdinalIgnoreCase) || rawText.Contains("<html", StringComparison.OrdinalIgnoreCase) || rawText.Contains("<body", StringComparison.OrdinalIgnoreCase))
            {
                var (title, extracted) = ExtractFromHtml(rawText);
                var imageBlock = FormatExtractedImageBlock(ExtractImageUrlsFromHtml(rawText, finalUri));
                if (string.IsNullOrWhiteSpace(extracted) && string.IsNullOrWhiteSpace(imageBlock))
                {
                    return new WebPageFetchResult(false, finalUri.AbsoluteUri, title, string.Empty, CoreStrings.WebFetchNoReadableText, ElapsedMs: sw.ElapsedMilliseconds);
                }

                if (string.IsNullOrWhiteSpace(imageBlock))
                {
                    return new WebPageFetchResult(true, finalUri.AbsoluteUri, title, Truncate(extracted, effectiveMaxChars), ElapsedMs: sw.ElapsedMilliseconds);
                }

                var textBudget = Math.Max(400, effectiveMaxChars - imageBlock.Length - 2);
                var combined = string.IsNullOrWhiteSpace(extracted)
                    ? imageBlock
                    : $"{Truncate(extracted, textBudget)}\n\n{imageBlock}";
                return new WebPageFetchResult(true, finalUri.AbsoluteUri, title, combined, ElapsedMs: sw.ElapsedMilliseconds);
            }

            var plain = NormalizeWhitespace(rawText);
            return string.IsNullOrWhiteSpace(plain)
                ? new WebPageFetchResult(false, finalUri.AbsoluteUri, finalUri.Host, string.Empty, CoreStrings.WebFetchEmptyBody, ElapsedMs: sw.ElapsedMilliseconds)
                : new WebPageFetchResult(true, finalUri.AbsoluteUri, finalUri.Host, Truncate(plain, effectiveMaxChars), ElapsedMs: sw.ElapsedMilliseconds);
        }
        catch (NetworkSafetyException ex)
        {
            return new WebPageFetchResult(false, url.AbsoluteUri, string.Empty, string.Empty, ex.Message, ElapsedMs: sw.ElapsedMilliseconds);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new WebPageFetchResult(
                false,
                url.AbsoluteUri,
                string.Empty,
                string.Empty,
                CoreStrings.WebFetchTimeout(effectiveTimeoutSeconds),
                IsTimeout: true,
                TimeoutSeconds: effectiveTimeoutSeconds,
                ElapsedMs: sw.ElapsedMilliseconds);
        }
        catch (Exception ex)
        {
            return new WebPageFetchResult(false, url.AbsoluteUri, string.Empty, string.Empty, CoreStrings.WebFetchFailed(SecretRedactor.Redact(ex.Message)), ElapsedMs: sw.ElapsedMilliseconds);
        }
    }

    private static HttpRequestMessage CreateFetchRequest(Uri targetUri)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, targetUri);
        req.Headers.TryAddWithoutValidation("User-Agent", FetchUserAgent);
        req.Headers.TryAddWithoutValidation("Accept", "text/html,text/plain,application/xhtml+xml,application/json;q=0.8,*/*;q=0.5");
        return req;
    }

    private static HttpClient GetOrCreateHttpClient(GlobalChatSettings settings)
    {
        var proxyKey = settings.HttpProxy?.Trim() ?? string.Empty;
        if (!string.IsNullOrEmpty(proxyKey) && !Uri.TryCreate(proxyKey, UriKind.Absolute, out _))
        {
            throw new InvalidOperationException(CoreStrings.InvalidGlobalProxyFormat(settings.HttpProxy ?? string.Empty));
        }

        return PooledClients.GetOrAdd(proxyKey, static key =>
        {
            var handler = NetworkSafetyHelper.CreateSafeHttpHandler(
                proxyUrl: key,
                allowAutoRedirect: false,
                pooledConnectionLifetime: TimeSpan.FromMinutes(3),
                connectTimeout: TimeSpan.FromSeconds(15));
            return new HttpClient(handler, disposeHandler: true)
            {
                Timeout = Timeout.InfiniteTimeSpan,
            };
        });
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
                TryAddCandidate(ExtractHtmlAttribute(tag, "content"), CoreStrings.WebFetchPrimaryImageAlt);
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
        sb.Append(CoreStrings.WebFetchPageImagesHeader);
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

    private static async Task<string> ReadLimitedTextAsync(
        Stream stream,
        string? contentTypeCharSet,
        int maxBytes,
        CancellationToken ct)
    {
        var rawBytes = await ReadLimitedBytesAsync(stream, maxBytes, ct).ConfigureAwait(false);
        if (rawBytes.Length == 0)
        {
            return string.Empty;
        }

        var (encoding, bomLength) = ResolveResponseEncoding(contentTypeCharSet, rawBytes);
        var decoded = encoding.GetString(rawBytes, bomLength, rawBytes.Length - bomLength);
        return decoded.TrimStart('\uFEFF');
    }

    private static async Task<byte[]> ReadLimitedBytesAsync(Stream stream, int maxBytes, CancellationToken ct)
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

        return ms.ToArray();
    }

    internal static (Encoding Encoding, int BomLength) ResolveResponseEncoding(string? contentTypeCharSet, byte[] rawBytes)
    {
        // 1. Respect explicit Byte Order Mark (BOM) when present
        if (rawBytes.Length >= 4 &&
            rawBytes[0] == 0xFF && rawBytes[1] == 0xFE && rawBytes[2] == 0x00 && rawBytes[3] == 0x00)
        {
            return (Encoding.UTF32, 4);
        }

        if (rawBytes.Length >= 4 &&
            rawBytes[0] == 0x00 && rawBytes[1] == 0x00 && rawBytes[2] == 0xFE && rawBytes[3] == 0xFF)
        {
            return (new UTF32Encoding(bigEndian: true, byteOrderMark: true), 4);
        }

        if (rawBytes.Length >= 3 &&
            rawBytes[0] == 0xEF && rawBytes[1] == 0xBB && rawBytes[2] == 0xBF)
        {
            return (Encoding.UTF8, 3);
        }

        if (rawBytes.Length >= 2 && rawBytes[0] == 0xFF && rawBytes[1] == 0xFE)
        {
            return (Encoding.Unicode, 2);
        }

        if (rawBytes.Length >= 2 && rawBytes[0] == 0xFE && rawBytes[1] == 0xFF)
        {
            return (Encoding.BigEndianUnicode, 2);
        }

        // 2. Respect HTTP Content-Type charset header
        if (TryResolveEncoding(contentTypeCharSet, out var headerEncoding))
        {
            return (headerEncoding, 0);
        }

        // 3. Fallback to HTML <meta charset="..."> sniff in leading bytes
        var sniffLen = Math.Min(rawBytes.Length, 2048);
        var asciiHead = Encoding.ASCII.GetString(rawBytes, 0, sniffLen);
        var metaCharsetMatch = HtmlMetaCharsetRegex().Match(asciiHead);
        if (metaCharsetMatch.Success && TryResolveEncoding(metaCharsetMatch.Groups[1].Value, out var metaEncoding))
        {
            return (metaEncoding, 0);
        }

        // 4. Safe UTF-8 fallback
        return (Encoding.UTF8, 0);
    }

    private static bool TryResolveEncoding(string? rawCharset, [NotNullWhen(true)] out Encoding? encoding)
    {
        encoding = null;
        if (string.IsNullOrWhiteSpace(rawCharset))
        {
            return false;
        }

        var normalized = rawCharset.Trim().Trim('"', '\'').Trim();
        if (string.IsNullOrEmpty(normalized))
        {
            return false;
        }

        var mapped = normalized.ToLowerInvariant() switch
        {
            "utf8" => "utf-8",
            "utf16" or "utf-16le" or "ucs-2" => "utf-16",
            "utf32" or "utf-32le" => "utf-32",
            "latin1" or "latin-1" or "iso_8859-1" => "iso-8859-1",
            "ascii" => "us-ascii",
            _ => normalized,
        };

        try
        {
            encoding = Encoding.GetEncoding(mapped);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (NotSupportedException)
        {
            return false;
        }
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
        text.Length <= maxChars ? text : text[..maxChars] + "\n\n" + CoreStrings.WebFetchContentTruncated;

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

    [GeneratedRegex(@"<meta\b[^>]*\bcharset\s*=\s*[""']?\s*([a-zA-Z0-9._-]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HtmlMetaCharsetRegex();
}

using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace ExtensionQuickAsk.Core.Utilities;

public sealed record RemoteUriValidationResult(bool IsSafe, string? Reason = null)
{
    public static RemoteUriValidationResult Safe { get; } = new(true);

    public static RemoteUriValidationResult Blocked(string reason) => new(false, reason);
}

public sealed class NetworkSafetyException : Exception
{
    public NetworkSafetyException()
    {
    }

    public NetworkSafetyException(string message)
        : base(message)
    {
    }

    public NetworkSafetyException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// Centralized SSRF validation, safe manual HTTP redirect traversal, and proxy handler helpers.
/// Fully compatible with Native AOT and trimming (no runtime reflection).
/// </summary>
public static class NetworkSafetyHelper
{
    public const int DefaultMaxRedirects = 5;
    private static readonly TimeSpan DefaultDnsTimeout = TimeSpan.FromSeconds(4);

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
            return b[0] == 0 ||                                      // 0.0.0.0/8 (Current network / unspecified)
                   b[0] == 10 ||                                     // 10.0.0.0/8 (RFC 1918 private)
                   (b[0] == 100 && b[1] >= 64 && b[1] <= 127) ||     // 100.64.0.0/10 (RFC 6598 CGNAT)
                   b[0] == 127 ||                                    // 127.0.0.0/8 (Loopback)
                   (b[0] == 169 && b[1] == 254) ||                   // 169.254.0.0/16 (Link-local / cloud metadata)
                   (b[0] == 172 && b[1] >= 16 && b[1] <= 31) ||      // 172.16.0.0/12 (RFC 1918 private)
                   (b[0] == 192 && b[1] == 0 && b[2] == 0) ||        // 192.0.0.0/24 (IETF protocol assignments)
                   (b[0] == 192 && b[1] == 168) ||                   // 192.168.0.0/16 (RFC 1918 private)
                   b[0] >= 224;                                      // 224.0.0.0/4 multicast & 240.0.0.0/4 reserved/broadcast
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

            // fc00::/7 Unique Local Address (ULA)
            if ((b[0] & 0xFE) == 0xFC)
            {
                return true;
            }

            // fe80::/10 Link-Local & fec0::/10 deprecated Site-Local
            if (b[0] == 0xFE && ((b[1] & 0xC0) == 0x80 || (b[1] & 0xC0) == 0xC0))
            {
                return true;
            }

            // 100::/64 Discard-Only (RFC 6666)
            if (b[0] == 0x01 && b[1] == 0x00 &&
                b[2] == 0x00 && b[3] == 0x00 &&
                b[4] == 0x00 && b[5] == 0x00 &&
                b[6] == 0x00 && b[7] == 0x00)
            {
                return true;
            }

            // ::/96 deprecated IPv4-compatible space
            if (AreBytesZero(b, 0, 12))
            {
                return true;
            }

            // ::ffff:0:0:0/96 IPv4-translated addresses
            if (AreBytesZero(b, 0, 8) && b[8] == 0xFF && b[9] == 0xFF && b[10] == 0x00 && b[11] == 0x00)
            {
                return IsPrivateOrLocalIp(new IPAddress(b.AsSpan(12, 4)));
            }

            // 64:ff9b::/96 NAT64 well-known prefix (RFC 6052)
            if (b[0] == 0x00 && b[1] == 0x64 && b[2] == 0xFF && b[3] == 0x9B && AreBytesZero(b, 4, 8))
            {
                return IsPrivateOrLocalIp(new IPAddress(b.AsSpan(12, 4)));
            }

            // 2002::/16 6to4 prefix (embedded IPv4 in bytes 2..5)
            if (b[0] == 0x20 && b[1] == 0x02)
            {
                return IsPrivateOrLocalIp(new IPAddress(b.AsSpan(2, 4)));
            }

            return false;
        }

        return true;
    }

    public static bool IsPrivateOrLocalUri(Uri? uri)
    {
        if (uri is null || !uri.IsAbsoluteUri)
        {
            return true;
        }

        if (uri.Scheme is not ("http" or "https") || string.IsNullOrWhiteSpace(uri.Host))
        {
            return true;
        }

        if (!string.IsNullOrEmpty(uri.UserInfo) || uri.IsLoopback)
        {
            return true;
        }

        var host = NormalizeHost(uri);
        if (string.IsNullOrEmpty(host) || IsKnownLocalOrInternalHostName(host))
        {
            return true;
        }

        if (TryParseIpLiteral(host, out var ip))
        {
            return IsPrivateOrLocalIp(ip);
        }

        // Reject single-label non-IP hostnames (e.g. intranet/metadata/docker service names)
        if (!host.Contains('.', StringComparison.Ordinal))
        {
            return true;
        }

        return false;
    }

    public static Task<RemoteUriValidationResult> ValidateSafeRemoteUriAsync(
        Uri? uri,
        CancellationToken cancellationToken = default) =>
        ValidateSafeRemoteUriAsync(
            uri,
            dnsResolver: null,
            skipDnsLookup: false,
            failClosedOnDnsError: true,
            dnsTimeout: null,
            cancellationToken: cancellationToken);

    public static async Task<RemoteUriValidationResult> ValidateSafeRemoteUriAsync(
        Uri? uri,
        Func<string, CancellationToken, Task<IPAddress[]>>? dnsResolver,
        bool skipDnsLookup = false,
        bool failClosedOnDnsError = true,
        TimeSpan? dnsTimeout = null,
        CancellationToken cancellationToken = default)
    {
        if (uri is null || !uri.IsAbsoluteUri)
        {
            return RemoteUriValidationResult.Blocked("安全限制：目标链接格式无效。");
        }

        if (uri.Scheme is not ("http" or "https"))
        {
            return RemoteUriValidationResult.Blocked("安全限制：仅允许访问 http/https 链接。");
        }

        if (IsPrivateOrLocalUri(uri))
        {
            return RemoteUriValidationResult.Blocked("安全限制：禁止访问本机或内网/保留网段地址。");
        }

        var host = NormalizeHost(uri);
        if (TryParseIpLiteral(host, out var literalIp))
        {
            return IsPrivateOrLocalIp(literalIp)
                ? RemoteUriValidationResult.Blocked("安全限制：禁止访问本机或内网/保留网段地址。")
                : RemoteUriValidationResult.Safe;
        }

        if (skipDnsLookup)
        {
            return RemoteUriValidationResult.Safe;
        }

        try
        {
            using var dnsCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            dnsCts.CancelAfter(dnsTimeout ?? DefaultDnsTimeout);

            var resolvedIps = dnsResolver is not null
                ? await dnsResolver(host, dnsCts.Token).ConfigureAwait(false)
                : await Dns.GetHostAddressesAsync(host, dnsCts.Token).ConfigureAwait(false);

            if (resolvedIps is null || resolvedIps.Length == 0)
            {
                return failClosedOnDnsError
                    ? RemoteUriValidationResult.Blocked("安全限制：目标域名未解析到有效公网地址，已拒绝访问。")
                    : RemoteUriValidationResult.Safe;
            }

            if (resolvedIps.Any(IsPrivateOrLocalIp))
            {
                return RemoteUriValidationResult.Blocked("安全限制：目标域名解析到本机或内网地址，已拒绝访问。");
            }

            return RemoteUriValidationResult.Safe;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return failClosedOnDnsError
                ? RemoteUriValidationResult.Blocked("安全限制：目标域名解析超时，已拒绝访问。")
                : RemoteUriValidationResult.Safe;
        }
        catch (SocketException)
        {
            return failClosedOnDnsError
                ? RemoteUriValidationResult.Blocked("安全限制：无法解析目标域名，已拒绝访问。")
                : RemoteUriValidationResult.Safe;
        }
        catch (ArgumentException)
        {
            return RemoteUriValidationResult.Blocked("安全限制：目标主机名格式无效。");
        }
    }

    public static bool IsRedirectStatusCode(HttpStatusCode statusCode) => statusCode is
        HttpStatusCode.MovedPermanently or      // 301
        HttpStatusCode.Found or                 // 302
        HttpStatusCode.SeeOther or              // 303
        HttpStatusCode.TemporaryRedirect or     // 307
        HttpStatusCode.PermanentRedirect;       // 308

    /// <summary>
    /// Sends an HTTP request using an <see cref="HttpClient"/> configured with
    /// <c>AllowAutoRedirect = false</c>, manually following 301/302/303/307/308 redirects
    /// and validating every hop (URI + DNS) before dispatching any packet.
    /// </summary>
    public static async Task<HttpResponseMessage> SendWithSafeRedirectsAsync(
        HttpClient client,
        Uri initialUri,
        Func<Uri, HttpRequestMessage> requestFactory,
        bool validatePrivateNetwork = true,
        int maxRedirects = DefaultMaxRedirects,
        Func<string, CancellationToken, Task<IPAddress[]>>? dnsResolver = null,
        bool skipDnsLookup = false,
        bool failClosedOnDnsError = true,
        HttpCompletionOption completionOption = HttpCompletionOption.ResponseHeadersRead,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(initialUri);
        ArgumentNullException.ThrowIfNull(requestFactory);

        var effectiveMaxRedirects = Math.Clamp(maxRedirects, 0, 10);
        var currentUri = initialUri;
        var forceGetMethod = false;
        var crossedOrigin = false;

        for (var hop = 0; ; hop++)
        {
            if (!currentUri.IsAbsoluteUri || currentUri.Scheme is not ("http" or "https"))
            {
                throw new NetworkSafetyException(hop == 0
                    ? "安全限制：仅允许访问 http/https 链接。"
                    : "安全限制：重定向目标仅允许 http/https 协议，已拦截。");
            }

            if (validatePrivateNetwork)
            {
                var validation = await ValidateSafeRemoteUriAsync(
                    currentUri,
                    dnsResolver,
                    skipDnsLookup: skipDnsLookup,
                    failClosedOnDnsError: failClosedOnDnsError,
                    dnsTimeout: null,
                    cancellationToken: cancellationToken).ConfigureAwait(false);
                if (!validation.IsSafe)
                {
                    var message = hop == 0
                        ? validation.Reason ?? "安全限制：禁止访问本机或内网/保留网段地址。"
                        : "安全限制：目标链接重定向到了本机或内网地址，已拦截。";
                    throw new NetworkSafetyException(message);
                }
            }

            using var request = requestFactory(currentUri);
            if (forceGetMethod && request.Method != HttpMethod.Get && request.Method != HttpMethod.Head)
            {
                request.Method = HttpMethod.Get;
                request.Content?.Dispose();
                request.Content = null;
            }

            if (crossedOrigin)
            {
                request.Headers.Authorization = null;
                request.Headers.Remove("Proxy-Authorization");
                request.Headers.Remove("Cookie");
            }

            var response = await client.SendAsync(request, completionOption, cancellationToken).ConfigureAwait(false);
            if (!IsRedirectStatusCode(response.StatusCode) || response.Headers.Location is null)
            {
                try
                {
                    // Defense in depth: if an injected client unexpectedly followed a redirect automatically,
                    // validate the resulting URI before exposing response data.
                    var finalUri = response.RequestMessage?.RequestUri;
                    if (validatePrivateNetwork &&
                        finalUri is not null &&
                        !finalUri.Equals(currentUri))
                    {
                        var finalValidation = await ValidateSafeRemoteUriAsync(
                            finalUri,
                            dnsResolver,
                            skipDnsLookup: skipDnsLookup,
                            failClosedOnDnsError: failClosedOnDnsError,
                            dnsTimeout: null,
                            cancellationToken: cancellationToken).ConfigureAwait(false);
                        if (!finalValidation.IsSafe)
                        {
                            throw new NetworkSafetyException("安全限制：目标链接重定向到了本机或内网地址，已拦截。");
                        }
                    }

                    response.RequestMessage ??= new HttpRequestMessage(request.Method, currentUri);
                    return response;
                }
                catch
                {
                    response.Dispose();
                    throw;
                }
            }

            var statusCode = response.StatusCode;
            var location = response.Headers.Location;
            response.Dispose();

            if (hop >= effectiveMaxRedirects)
            {
                throw new NetworkSafetyException(string.Create(
                    CultureInfo.InvariantCulture,
                    $"安全限制：重定向次数超过上限（{effectiveMaxRedirects} 次），已中止请求。"));
            }

            if (!Uri.TryCreate(currentUri, location, out var nextUri) || !nextUri.IsAbsoluteUri)
            {
                throw new NetworkSafetyException("安全限制：重定向目标地址无效，已拦截。");
            }

            if (statusCode == HttpStatusCode.SeeOther ||
                statusCode is HttpStatusCode.MovedPermanently or HttpStatusCode.Found)
            {
                forceGetMethod = true;
            }

            if (!IsSameOrigin(currentUri, nextUri))
            {
                crossedOrigin = true;
            }

            currentUri = nextUri;
        }
    }

    public static SocketsHttpHandler CreateSafeHttpHandler(
        string? proxyUrl = null,
        bool allowAutoRedirect = false,
        TimeSpan? pooledConnectionLifetime = null,
        TimeSpan? connectTimeout = null)
    {
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
            AllowAutoRedirect = allowAutoRedirect,
            PooledConnectionLifetime = pooledConnectionLifetime ?? TimeSpan.FromMinutes(3),
            PooledConnectionIdleTimeout = TimeSpan.FromMinutes(2),
            ConnectTimeout = connectTimeout ?? TimeSpan.FromSeconds(15),
        };

        var trimmedProxy = proxyUrl?.Trim();
        if (!string.IsNullOrWhiteSpace(trimmedProxy) && Uri.TryCreate(trimmedProxy, UriKind.Absolute, out var proxyUri))
        {
            handler.Proxy = new LocalBypassWebProxy(proxyUri);
            handler.UseProxy = true;
        }

        return handler;
    }

    internal static string NormalizeHost(Uri uri)
    {
        var raw = uri.DnsSafeHost;
        if (string.IsNullOrWhiteSpace(raw))
        {
            raw = uri.Host;
        }

        return raw.Trim().Trim('[', ']').TrimEnd('.').ToLowerInvariant();
    }

    internal static bool TryParseIpLiteral(string host, out IPAddress address)
    {
        address = IPAddress.None;
        if (string.IsNullOrWhiteSpace(host))
        {
            return false;
        }

        var candidate = host;
        var zoneIdx = candidate.IndexOf('%', StringComparison.Ordinal);
        if (zoneIdx >= 0)
        {
            candidate = candidate[..zoneIdx];
        }

        return IPAddress.TryParse(candidate, out address!);
    }

    private static bool IsKnownLocalOrInternalHostName(string host) =>
        string.Equals(host, "localhost", StringComparison.Ordinal) ||
        string.Equals(host, "ip6-localhost", StringComparison.Ordinal) ||
        string.Equals(host, "ip6-loopback", StringComparison.Ordinal) ||
        host.EndsWith(".localhost", StringComparison.Ordinal) ||
        host.EndsWith(".local", StringComparison.Ordinal) ||
        host.EndsWith(".localdomain", StringComparison.Ordinal) ||
        host.EndsWith(".internal", StringComparison.Ordinal) ||
        host.EndsWith(".home.arpa", StringComparison.Ordinal);

    private static bool IsSameOrigin(Uri a, Uri b) =>
        string.Equals(a.Scheme, b.Scheme, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(a.Host, b.Host, StringComparison.OrdinalIgnoreCase) &&
        a.Port == b.Port;

    private static bool AreBytesZero(byte[] bytes, int offset, int count)
    {
        for (var i = offset; i < offset + count; i++)
        {
            if (bytes[i] != 0)
            {
                return false;
            }
        }

        return true;
    }
}

/// <summary>
/// Wraps a user-configured HTTP/SOCKS proxy URI and forces direct connection
/// (<see cref="IsBypassed"/> = <c>true</c>) for all local loopback addresses
/// (<c>localhost</c>, <c>127.*</c>, <c>[::1]</c>, <c>0.0.0.0</c>, and <see cref="Uri.IsLoopback"/>),
/// preventing .NET's <see cref="SocketsHttpHandler"/> from routing local services such as Ollama
/// through an external proxy.
/// </summary>
public sealed class LocalBypassWebProxy : IWebProxy
{
    private readonly WebProxy _innerProxy;

    public LocalBypassWebProxy(Uri proxyUri)
    {
        ArgumentNullException.ThrowIfNull(proxyUri);
        if (!proxyUri.IsAbsoluteUri)
        {
            throw new ArgumentException("Proxy URI must be absolute.", nameof(proxyUri));
        }

        ProxyUri = proxyUri;
        _innerProxy = new WebProxy(proxyUri)
        {
            BypassProxyOnLocal = true,
        };

        if (!string.IsNullOrEmpty(proxyUri.UserInfo))
        {
            var sep = proxyUri.UserInfo.IndexOf(':', StringComparison.Ordinal);
            if (sep >= 0)
            {
                var user = Uri.UnescapeDataString(proxyUri.UserInfo[..sep]);
                var pass = Uri.UnescapeDataString(proxyUri.UserInfo[(sep + 1)..]);
                _innerProxy.Credentials = new NetworkCredential(user, pass);
            }
            else
            {
                var user = Uri.UnescapeDataString(proxyUri.UserInfo);
                _innerProxy.Credentials = new NetworkCredential(user, string.Empty);
            }
        }
    }

    public LocalBypassWebProxy(string proxyUrl)
        : this(ParseProxyUri(proxyUrl))
    {
    }

    public Uri ProxyUri { get; }

    public ICredentials? Credentials
    {
        get => _innerProxy.Credentials;
        set => _innerProxy.Credentials = value;
    }

    public Uri? GetProxy(Uri destination)
    {
        ArgumentNullException.ThrowIfNull(destination);
        return IsBypassed(destination) ? destination : _innerProxy.GetProxy(destination);
    }

    public bool IsBypassed(Uri host)
    {
        if (host is null)
        {
            return true;
        }

        if (IsLocalBypassDestination(host))
        {
            return true;
        }

        return _innerProxy.IsBypassed(host);
    }

    public static bool IsLocalBypassDestination(Uri? uri)
    {
        if (uri is null || !uri.IsAbsoluteUri)
        {
            return false;
        }

        if (uri.IsLoopback)
        {
            return true;
        }

        var host = NetworkSafetyHelper.NormalizeHost(uri);
        if (string.IsNullOrEmpty(host))
        {
            return false;
        }

        if (string.Equals(host, "localhost", StringComparison.Ordinal) ||
            host.EndsWith(".localhost", StringComparison.Ordinal) ||
            string.Equals(host, "ip6-localhost", StringComparison.Ordinal) ||
            string.Equals(host, "ip6-loopback", StringComparison.Ordinal) ||
            string.Equals(host, "0.0.0.0", StringComparison.Ordinal) ||
            string.Equals(host, "::", StringComparison.Ordinal) ||
            string.Equals(host, "::1", StringComparison.Ordinal))
        {
            return true;
        }

        if (NetworkSafetyHelper.TryParseIpLiteral(host, out var ip))
        {
            if (ip.IsIPv4MappedToIPv6)
            {
                ip = ip.MapToIPv4();
            }

            if (IPAddress.IsLoopback(ip) ||
                ip.Equals(IPAddress.Any) ||
                ip.Equals(IPAddress.IPv6Any))
            {
                return true;
            }

            if (ip.AddressFamily == AddressFamily.InterNetwork)
            {
                var bytes = ip.GetAddressBytes();
                if (bytes[0] == 127 || bytes[0] == 0)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static Uri ParseProxyUri(string proxyUrl)
    {
        if (string.IsNullOrWhiteSpace(proxyUrl) || !Uri.TryCreate(proxyUrl.Trim(), UriKind.Absolute, out var uri))
        {
            throw new ArgumentException($"Invalid proxy URL: {proxyUrl}", nameof(proxyUrl));
        }

        return uri;
    }
}

/// <summary>
/// Source-generated regex redactor that masks API keys, bearer tokens, and secret header/query values
/// before error text or diagnostics are logged or displayed.
/// </summary>
public static partial class SecretRedactor
{
    public const string RedactedPlaceholder = "[REDACTED]";

    public static string Redact(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var redacted = KeyValueSecretRegex().Replace(text, "$1" + RedactedPlaceholder);
        redacted = QueryKeySecretRegex().Replace(redacted, "$1" + RedactedPlaceholder);
        redacted = BearerTokenRegex().Replace(redacted, "$1" + RedactedPlaceholder);
        redacted = KnownPrefixSecretRegex().Replace(redacted, RedactedPlaceholder);
        return redacted;
    }

    [GeneratedRegex(
        @"((?<![A-Za-z0-9_-])(?:(?:x-(?:goog-)?)?api[_-]?key|authorization|(?:access[_-]?|refresh[_-]?|id[_-]?|auth[_-]?|session[_-]?)?token|(?:client[_-]?|api[_-]?|app[_-]?)?secret(?:[_-]?key)?)(?![A-Za-z0-9_-])[""']?\s*[:=]\s*[""']?(?>(?:(?:Bearer|Basic)\s+[""']?)?))(?!\[REDACTED\])[^\s""'&,;}{)\]]+",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        500)]
    private static partial Regex KeyValueSecretRegex();

    [GeneratedRegex(
        @"((?:[?&]|(?<![A-Za-z0-9_-]))(?:(?:x-(?:goog-)?)?api[_-]?key|key|token|access[_-]?token|auth[_-]?token|secret(?:[_-]?key)?)\s*=\s*[""']?)(?!\[REDACTED\])[^\s#""'&,;}{)\]]+",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        500)]
    private static partial Regex QueryKeySecretRegex();

    [GeneratedRegex(
        @"(?<![A-Za-z0-9_-])(Bearer\s+)(?!\[REDACTED\])[A-Za-z0-9._~+/=-]{8,}",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        500)]
    private static partial Regex BearerTokenRegex();

    [GeneratedRegex(
        @"(?<![A-Za-z0-9_-])(?:sk-ant-[A-Za-z0-9_-]{8,}|sk-[A-Za-z0-9_-]{8,}|AIza[0-9A-Za-z_-]{16,}|(?:ghp|gho|ghu|ghs|ghr)_[A-Za-z0-9]{20,}|github_pat_[A-Za-z0-9_]{20,}|AKIA[0-9A-Z]{16}(?![A-Za-z0-9_-])|xox[baprs]-[A-Za-z0-9-]{10,})",
        RegexOptions.CultureInvariant,
        500)]
    private static partial Regex KnownPrefixSecretRegex();
}

using System.Net;
using System.Net.Sockets;
using System.Text;
using ExtensionQuickAsk.Core.Providers;
using ExtensionQuickAsk.Core.Utilities;
using Xunit;

namespace ExtensionQuickAsk.Tests;

public sealed class NetworkSafetyHelperTests
{
    [Theory]
    // IPv4 private / local / reserved ranges
    [InlineData("127.0.0.1", true)]
    [InlineData("127.255.255.254", true)]
    [InlineData("10.0.0.1", true)]
    [InlineData("10.255.255.254", true)]
    [InlineData("172.16.0.1", true)]
    [InlineData("172.24.10.5", true)]
    [InlineData("172.31.255.254", true)]
    [InlineData("192.168.0.1", true)]
    [InlineData("192.168.255.254", true)]
    [InlineData("169.254.169.254", true)]
    [InlineData("169.254.0.1", true)]
    [InlineData("100.64.0.1", true)]
    [InlineData("100.127.255.254", true)]
    [InlineData("0.0.0.0", true)]
    [InlineData("0.1.2.3", true)]
    [InlineData("224.0.0.1", true)]
    [InlineData("255.255.255.255", true)]
    // IPv6 private / local / ULA / link-local / multicast
    [InlineData("::1", true)]
    [InlineData("::", true)]
    [InlineData("fc00::1", true)]
    [InlineData("fd12:3456:789a::1", true)]
    [InlineData("fe80::1", true)]
    [InlineData("febf::1234", true)]
    [InlineData("ff02::1", true)]
    // IPv4-mapped IPv6 & transition addresses embedding private IPv4
    [InlineData("::ffff:127.0.0.1", true)]
    [InlineData("::ffff:10.0.0.1", true)]
    [InlineData("::ffff:172.16.0.1", true)]
    [InlineData("::ffff:192.168.1.1", true)]
    [InlineData("::ffff:169.254.169.254", true)]
    [InlineData("::ffff:100.64.0.1", true)]
    [InlineData("::ffff:0.0.0.0", true)]
    [InlineData("64:ff9b::127.0.0.1", true)]
    [InlineData("2002:7f00:0001::1", true)]
    // Public IPv4 / IPv6 / IPv4-mapped public IPv4
    [InlineData("8.8.8.8", false)]
    [InlineData("1.1.1.1", false)]
    [InlineData("93.184.216.34", false)]
    [InlineData("172.15.255.255", false)]
    [InlineData("172.32.0.1", false)]
    [InlineData("100.63.255.255", false)]
    [InlineData("100.128.0.1", false)]
    [InlineData("2606:2800:220:1:248:1893:25c8:1946", false)]
    [InlineData("2001:4860:4860::8888", false)]
    [InlineData("::ffff:93.184.216.34", false)]
    public void IsPrivateOrLocalIp_ClassifiesIpv4Ipv6AndMappedAddressesAccurately(string ipText, bool expectedPrivate)
    {
        var ip = IPAddress.Parse(ipText);
        Assert.Equal(expectedPrivate, NetworkSafetyHelper.IsPrivateOrLocalIp(ip));
    }

    [Theory]
    [InlineData("http://localhost:8080/secret", true)]
    [InlineData("http://api.localhost/v1", true)]
    [InlineData("http://printer.local/status", true)]
    [InlineData("http://metadata.google.internal/computeMetadata/v1/", true)]
    [InlineData("http://router.home.arpa/", true)]
    [InlineData("http://intranet/admin", true)]
    [InlineData("http://user:pass@example.com/resource", true)]
    [InlineData("http://[::ffff:127.0.0.1]/admin", true)]
    [InlineData("http://[fd00::1]/metrics", true)]
    [InlineData("file:///C:/Windows/win.ini", true)]
    [InlineData("ftp://example.com/file.bin", true)]
    [InlineData("https://example.com/article", false)]
    [InlineData("https://93.184.216.34/page", false)]
    public void IsPrivateOrLocalUri_BlocksSchemesCredentialsLocalHostsAndPrivateLiterals(string url, bool expectedPrivate)
    {
        Assert.Equal(expectedPrivate, NetworkSafetyHelper.IsPrivateOrLocalUri(new Uri(url)));
    }

    [Fact]
    public async Task ValidateSafeRemoteUriAsync_BlocksHostsResolvingToPrivateIp_AndAllowsPublicIp()
    {
        using var _ = AppLocalization.BeginScope(AppLanguage.ZhCn);
        var rebindResult = await NetworkSafetyHelper.ValidateSafeRemoteUriAsync(
            new Uri("https://rebind.evil.test/data"),
            dnsResolver: (_, _) => Task.FromResult(new[] { IPAddress.Parse("93.184.216.34"), IPAddress.Parse("10.0.0.5") }),
            cancellationToken: CancellationToken.None);

        Assert.False(rebindResult.IsSafe);
        Assert.Contains("内网", rebindResult.Reason, StringComparison.Ordinal);

        var mappedLoopbackResult = await NetworkSafetyHelper.ValidateSafeRemoteUriAsync(
            new Uri("https://mapped.evil.test/data"),
            dnsResolver: (_, _) => Task.FromResult(new[] { IPAddress.Parse("::ffff:127.0.0.1") }),
            cancellationToken: CancellationToken.None);

        Assert.False(mappedLoopbackResult.IsSafe);

        var emptyDnsResult = await NetworkSafetyHelper.ValidateSafeRemoteUriAsync(
            new Uri("https://empty.evil.test/data"),
            dnsResolver: (_, _) => Task.FromResult(Array.Empty<IPAddress>()),
            cancellationToken: CancellationToken.None);

        Assert.False(emptyDnsResult.IsSafe);

        var failedDnsResult = await NetworkSafetyHelper.ValidateSafeRemoteUriAsync(
            new Uri("https://broken.evil.test/data"),
            dnsResolver: (_, _) => Task.FromException<IPAddress[]>(new SocketException((int)SocketError.HostNotFound)),
            cancellationToken: CancellationToken.None);

        Assert.False(failedDnsResult.IsSafe);

        var publicResult = await NetworkSafetyHelper.ValidateSafeRemoteUriAsync(
            new Uri("https://public.example.com/page"),
            dnsResolver: (_, _) => Task.FromResult(new[] { IPAddress.Parse("93.184.216.34") }),
            cancellationToken: CancellationToken.None);

        Assert.True(publicResult.IsSafe);
    }

    [Fact]
    public async Task SendWithSafeRedirectsAsync_Blocks302RedirectToLoopbackBeforeDispatchingSecondHop()
    {
        using var _ = AppLocalization.BeginScope(AppLanguage.ZhCn);
        var requestedUris = new List<string>();
        using var client = new HttpClient(new StubHandler(req =>
        {
            requestedUris.Add(req.RequestUri!.AbsoluteUri);
            var redirect = new HttpResponseMessage(HttpStatusCode.Found);
            redirect.Headers.Location = new Uri("http://127.0.0.1:8080/internal-secret");
            return redirect;
        }));

        var ex = await Assert.ThrowsAsync<NetworkSafetyException>(() =>
            NetworkSafetyHelper.SendWithSafeRedirectsAsync(
                client,
                new Uri("https://public.example.com/start"),
                uri => new HttpRequestMessage(HttpMethod.Get, uri),
                validatePrivateNetwork: true,
                maxRedirects: 5,
                dnsResolver: (_, _) => Task.FromResult(new[] { IPAddress.Parse("93.184.216.34") }),
                cancellationToken: CancellationToken.None));

        Assert.Contains("重定向", ex.Message, StringComparison.Ordinal);
        Assert.Single(requestedUris);
        Assert.Equal("https://public.example.com/start", requestedUris[0]);
    }

    [Fact]
    public async Task SendWithSafeRedirectsAsync_BlocksRedirectTargetWhoseDnsResolvesToPrivateIpBeforeDispatch()
    {
        var requestedUris = new List<string>();
        using var client = new HttpClient(new StubHandler(req =>
        {
            requestedUris.Add(req.RequestUri!.AbsoluteUri);
            var redirect = new HttpResponseMessage(HttpStatusCode.TemporaryRedirect);
            redirect.Headers.Location = new Uri("https://private-hop.example.net/secret");
            return redirect;
        }));

        Task<IPAddress[]> DnsLookup(string host, CancellationToken _) =>
            host.Equals("public.example.com", StringComparison.OrdinalIgnoreCase)
                ? Task.FromResult(new[] { IPAddress.Parse("93.184.216.34") })
                : Task.FromResult(new[] { IPAddress.Parse("169.254.169.254") });

        await Assert.ThrowsAsync<NetworkSafetyException>(() =>
            NetworkSafetyHelper.SendWithSafeRedirectsAsync(
                client,
                new Uri("https://public.example.com/start"),
                uri => new HttpRequestMessage(HttpMethod.Get, uri),
                validatePrivateNetwork: true,
                maxRedirects: 5,
                dnsResolver: DnsLookup,
                cancellationToken: CancellationToken.None));

        Assert.Single(requestedUris);
        Assert.Equal("https://public.example.com/start", requestedUris[0]);
    }

    [Fact]
    public async Task SendWithSafeRedirectsAsync_FollowsPublicRedirectsStripsCrossOriginAuthAndEnforcesHopLimit()
    {
        string? secondHopAuth = "not-checked";
        using var client = new HttpClient(new StubHandler(req =>
        {
            if (req.RequestUri!.AbsoluteUri == "https://a.example.com/start")
            {
                var r1 = new HttpResponseMessage(HttpStatusCode.MovedPermanently);
                r1.Headers.Location = new Uri("/relative-hop", UriKind.Relative);
                return r1;
            }

            if (req.RequestUri!.AbsoluteUri == "https://a.example.com/relative-hop")
            {
                var r2 = new HttpResponseMessage(HttpStatusCode.Found);
                r2.Headers.Location = new Uri("https://b.example.com/final");
                return r2;
            }

            secondHopAuth = req.Headers.Authorization?.ToString();
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("reached", Encoding.UTF8, "text/plain"),
            };
        }));

        using var response = await NetworkSafetyHelper.SendWithSafeRedirectsAsync(
            client,
            new Uri("https://a.example.com/start"),
            uri =>
            {
                var req = new HttpRequestMessage(HttpMethod.Get, uri);
                req.Headers.TryAddWithoutValidation("Authorization", "Bearer top-secret-value");
                return req;
            },
            validatePrivateNetwork: true,
            maxRedirects: 5,
            dnsResolver: (_, _) => Task.FromResult(new[] { IPAddress.Parse("93.184.216.34") }),
            cancellationToken: CancellationToken.None);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("https://b.example.com/final", response.RequestMessage?.RequestUri?.AbsoluteUri);
        Assert.Null(secondHopAuth);

        // Exceeding maxRedirects throws NetworkSafetyException
        var hops = 0;
        using var loopClient = new HttpClient(new StubHandler(_ =>
        {
            hops++;
            var r = new HttpResponseMessage(HttpStatusCode.Found);
            r.Headers.Location = new Uri($"https://a.example.com/hop/{hops}");
            return r;
        }));

        var loopEx = await Assert.ThrowsAsync<NetworkSafetyException>(() =>
            NetworkSafetyHelper.SendWithSafeRedirectsAsync(
                loopClient,
                new Uri("https://a.example.com/hop/0"),
                uri => new HttpRequestMessage(HttpMethod.Get, uri),
                validatePrivateNetwork: true,
                maxRedirects: 3,
                dnsResolver: (_, _) => Task.FromResult(new[] { IPAddress.Parse("93.184.216.34") }),
                cancellationToken: CancellationToken.None));

        Assert.Contains("3", loopEx.Message, StringComparison.Ordinal);
        Assert.Equal(4, hops); // initial + 3 redirects; 4th redirect is blocked before sending
    }

    [Fact]
    public void CreateSafeHttpHandler_DisablesAutoRedirectAndUsesLocalBypassWebProxy()
    {
        using var handler = NetworkSafetyHelper.CreateSafeHttpHandler("http://127.0.0.1:7890");
        Assert.False(handler.AllowAutoRedirect);
        Assert.True(handler.UseProxy);
        Assert.IsType<LocalBypassWebProxy>(handler.Proxy);
    }

    [Theory]
    [InlineData("http://localhost:11434/api/tags", true)]
    [InlineData("http://sub.localhost:8080/v1", true)]
    [InlineData("http://127.0.0.1:11434/v1/chat/completions", true)]
    [InlineData("http://127.0.0.2:8080/health", true)]
    [InlineData("http://[::1]:11434/api/tags", true)]
    [InlineData("http://0.0.0.0:11434/v1", true)]
    [InlineData("http://[::ffff:127.0.0.1]:11434/v1", true)]
    [InlineData("https://api.openai.com/v1/chat/completions", false)]
    [InlineData("https://generativelanguage.googleapis.com/v1beta/models", false)]
    [InlineData("https://93.184.216.34/image.png", false)]
    public void LocalBypassWebProxy_BypassesLoopbackAndProxiesExternalHosts(string targetUrl, bool expectedBypassed)
    {
        var proxyUri = new Uri("http://127.0.0.1:7890");
        var proxy = new LocalBypassWebProxy(proxyUri);
        var destination = new Uri(targetUrl);

        Assert.Equal(expectedBypassed, proxy.IsBypassed(destination));
        Assert.Equal(expectedBypassed ? destination : proxyUri, proxy.GetProxy(destination));
    }

    [Fact]
    public void LocalBypassWebProxy_ParsesEmbeddedProxyCredentials()
    {
        var proxy = new LocalBypassWebProxy("http://alice:p%40ss@proxy.example.com:8080");
        var cred = Assert.IsType<NetworkCredential>(proxy.Credentials);
        Assert.Equal("alice", cred.UserName);
        Assert.Equal("p@ss", cred.Password);
    }

    [Fact]
    public void SecretRedactor_RedactsCommonKeysTokensAndHeaders_WithoutCorruptingBenignText()
    {
        const string input =
            "OpenAI sk-proj-AbCdEf1234567890 failed; Anthropic sk-ant-api03-ZxYvWu9876543210; " +
            "Gemini https://generativelanguage.googleapis.com/v1beta/models?key=AIzaSyA1234567890abcdef12345&alt=sse; " +
            "Header Authorization: Bearer eyJhbGciOiJIUzI1NiJ9.payload.sig; " +
            "x-api-key: raw_key_value_99; " +
            "{\"api_key\": \"json_secret_123\", \"secret\": \"top_secret_456\", \"token\": \"tok_7890\"}; " +
            "Standalone Bearer abcdef1234567890; " +
            "Benign task-12345678901234 max_tokens: 4096 prompt_tokens=128.";

        var redacted = SecretRedactor.Redact(input);

        Assert.DoesNotContain("sk-proj-AbCdEf1234567890", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("sk-ant-api03-ZxYvWu9876543210", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("AIzaSyA1234567890abcdef12345", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("eyJhbGciOiJIUzI1NiJ9.payload.sig", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("raw_key_value_99", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("json_secret_123", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("top_secret_456", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("tok_7890", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("abcdef1234567890", redacted, StringComparison.Ordinal);

        Assert.Contains("[REDACTED]", redacted, StringComparison.Ordinal);
        Assert.Contains("task-12345678901234", redacted, StringComparison.Ordinal);
        Assert.Contains("max_tokens: 4096", redacted, StringComparison.Ordinal);
        Assert.Contains("prompt_tokens=128", redacted, StringComparison.Ordinal);

        // Idempotent
        Assert.Equal(redacted, SecretRedactor.Redact(redacted));
        Assert.Equal(string.Empty, SecretRedactor.Redact(null));
        Assert.Equal(string.Empty, SecretRedactor.Redact(string.Empty));
    }

    [Fact]
    public void UnifiedSeam_ProxyAndSecretRedactor_HandleGoogleHeadersChineseAdjacencyAndBenignTerms()
    {
        // Unified loopback bypass proxy between AiProviderBase and NetworkSafetyHelper
        var proxy = AiProviderBase.CreateLoopbackBypassProxy(new Uri("http://127.0.0.1:7890"));
        Assert.IsType<LocalBypassWebProxy>(proxy);
        Assert.True(AiProviderBase.IsLoopbackUri(new Uri("http://[::ffff:127.0.0.1]:11434/v1")));
        Assert.False(AiProviderBase.IsLoopbackUri(new Uri("https://api.openai.com/v1")));

        // Unified SecretRedactor handles x-goog-api-key, Chinese adjacent without spaces, standalone key=,
        // and preserves benign words like max_tokens, prompt_tokens, task-..., primary_key, and short "Bearer token"
        Assert.Equal("您的密钥[REDACTED]无效", SecretRedactor.Redact("您的密钥sk-proj-ChineseAdjacent123456无效"));
        Assert.Equal("您的密钥[REDACTED]无效", AiProviderBase.SanitizeErrorText("您的密钥sk-proj-ChineseAdjacent123456无效"));
        Assert.Equal("令牌Bearer [REDACTED]失效", SecretRedactor.Redact("令牌Bearer abcdef1234567890失效"));

        const string mixed =
            "请求头x-goog-api-key: GemHeaderSecret98765; " +
            "params key=StandaloneKey777 secret_key=SecKey888; " +
            "benign max_tokens: 4096 prompt_tokens=128 task-12345678901234 primary_key=42 Bearer token";
        var redacted = SecretRedactor.Redact(mixed);

        Assert.DoesNotContain("GemHeaderSecret98765", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("StandaloneKey777", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("SecKey888", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("[REDACTED]]", redacted, StringComparison.Ordinal);
        Assert.Contains("max_tokens: 4096", redacted, StringComparison.Ordinal);
        Assert.Contains("prompt_tokens=128", redacted, StringComparison.Ordinal);
        Assert.Contains("task-12345678901234", redacted, StringComparison.Ordinal);
        Assert.Contains("primary_key=42", redacted, StringComparison.Ordinal);
        Assert.Contains("Bearer token", redacted, StringComparison.Ordinal);
        Assert.Equal(redacted, SecretRedactor.Redact(redacted));
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }
}

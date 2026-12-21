using System.Net;
using System.Net.Http.Headers;
using System.Text;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Services;
using Xunit;

namespace ExtensionQuickAsk.Tests;

public sealed class WebPageContentFetcherTests
{
    [Theory]
    [InlineData("https://learn.microsoft.com/en-us/dotnet/", true)]
    [InlineData("  http://localhost:8080/docs?id=1  ", true)]
    [InlineData("ftp://example.com/file.zip", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("https://example.com\nsecond line", false)]
    [InlineData("not a url at all", false)]
    [InlineData("", false)]
    public void TryExtractSingleHttpUrl_ValidatesInputsAccurately(string input, bool expected)
    {
        var ok = WebPageContentFetcher.TryExtractSingleHttpUrl(input, out var uri);
        Assert.Equal(expected, ok);
        if (expected)
        {
            Assert.NotNull(uri);
        }
        else
        {
            Assert.Null(uri);
        }
    }

    [Fact]
    public void ExtractFromHtml_StripsScriptsStylesNav_AndDecodesHtmlEntities()
    {
        const string html = """
            <!doctype html>
            <html>
              <head>
                <title>Fluent &amp; Keyboard Guide</title>
                <style>.nav { color: red; }</style>
                <script>console.log("ignore-me");</script>
              </head>
              <body>
                <nav>Home | Docs | Pricing</nav>
                <main>
                  <h1>Fast Workflow</h1>
                  <p>Press Ctrl+Enter to send &lt;immediately&gt;.</p>
                </main>
                <footer>Copyright 2026</footer>
              </body>
            </html>
            """;

        var (title, content) = WebPageContentFetcher.ExtractFromHtml(html);

        Assert.Equal("Fluent & Keyboard Guide", title);
        Assert.Contains("Fast Workflow", content, StringComparison.Ordinal);
        Assert.Contains("Press Ctrl+Enter to send <immediately>.", content, StringComparison.Ordinal);
        Assert.DoesNotContain("ignore-me", content, StringComparison.Ordinal);
        Assert.DoesNotContain(".nav", content, StringComparison.Ordinal);
        Assert.DoesNotContain("Pricing", content, StringComparison.Ordinal);
        Assert.DoesNotContain("Copyright 2026", content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FetchReadableTextAsync_HandlesHtmlPlainTextAndHttpErrors()
    {
        using var htmlClient = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(
                "<html><head><title>Doc Title</title></head><body><article><p>Hello from docs.</p></article></body></html>",
                Encoding.UTF8,
                "text/html"),
        }));

        var htmlRes = await WebPageContentFetcher.FetchReadableTextAsync(
            new Uri("https://docs.example.com/guide"),
            GlobalChatSettings.Default,
            htmlClient,
            CancellationToken.None);

        Assert.True(htmlRes.Success);
        Assert.Equal("Doc Title", htmlRes.Title);
        Assert.Contains("Hello from docs.", htmlRes.Content, StringComparison.Ordinal);

        using var plainClient = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("# Readme\n\nPlain markdown body.", Encoding.UTF8, "text/plain"),
        }));

        var plainRes = await WebPageContentFetcher.FetchReadableTextAsync(
            new Uri("https://raw.example.com/README.md"),
            GlobalChatSettings.Default,
            plainClient,
            CancellationToken.None);

        Assert.True(plainRes.Success);
        Assert.Contains("Plain markdown body.", plainRes.Content, StringComparison.Ordinal);

        using var notFoundClient = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound)));
        var errRes = await WebPageContentFetcher.FetchReadableTextAsync(
            new Uri("https://docs.example.com/missing"),
            GlobalChatSettings.Default,
            notFoundClient,
            CancellationToken.None);

        Assert.False(errRes.Success);
        Assert.Contains("404", errRes.ErrorMessage ?? string.Empty, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("http://localhost:8080/secret", true)]
    [InlineData("http://127.0.0.1/admin", true)]
    [InlineData("http://10.0.0.1/internal", true)]
    [InlineData("http://172.16.0.5/status", true)]
    [InlineData("http://192.168.1.1/", true)]
    [InlineData("http://169.254.169.254/latest/meta-data/", true)]
    [InlineData("http://[::1]:5000/", true)]
    [InlineData("http://service.local/api", true)]
    [InlineData("https://learn.microsoft.com/en-us/dotnet/", false)]
    public void IsPrivateOrLocalUri_DetectsSsrfTargets(string url, bool expectedPrivate)
    {
        Assert.Equal(expectedPrivate, WebPageContentFetcher.IsPrivateOrLocalUri(new Uri(url)));
    }

    [Fact]
    public async Task FetchReadableTextAsync_BlocksPrivateNetworkAndRespectsMaxChars()
    {
        using var _ = AppLocalization.BeginScope(AppLanguage.ZhCn);
        var called = false;
        using var stub = new HttpClient(new StubHandler(_ =>
        {
            called = true;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(new string('A', 5000), Encoding.UTF8, "text/plain"),
            };
        }));

        var blocked = await WebPageContentFetcher.FetchReadableTextAsync(
            new Uri("http://169.254.169.254/latest/meta-data/"),
            GlobalChatSettings.Default,
            maxExtractedChars: 8000,
            blockPrivateNetwork: true,
            overrideClient: stub);

        Assert.False(blocked.Success);
        Assert.False(called);

        var truncated = await WebPageContentFetcher.FetchReadableTextAsync(
            new Uri("https://docs.example.com/long.txt"),
            GlobalChatSettings.Default,
            maxExtractedChars: 1200,
            blockPrivateNetwork: true,
            overrideClient: stub);

        Assert.True(truncated.Success);
        Assert.True(called);
        Assert.Contains("[正文已截断]", truncated.Content, StringComparison.Ordinal);
        Assert.True(truncated.Content.Length <= 1220);
    }

    [Fact]
    public async Task FetchReadableTextAsync_ExtractsOgImageAndRelativeImgUrls()
    {
        using var _ = AppLocalization.BeginScope(AppLanguage.ZhCn);
        const string html = """
            <html>
              <head>
                <title>ESO Milky Way</title>
                <meta property="og:image" content="https://cdn.eso.org/images/screen/eso1339g.jpg" />
              </head>
              <body>
                <nav><img src="/favicon.ico" alt="icon" /></nav>
                <main>
                  <p>Artist's impression of the Milky Way.</p>
                  <img src="/images/large/milkyway.jpg" alt="Milky Way Gallery" />
                  <img src="data:image/png;base64,AAAA" alt="inline" />
                </main>
              </body>
            </html>
            """;

        using var client = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(html, Encoding.UTF8, "text/html"),
        }));

        var res = await WebPageContentFetcher.FetchReadableTextAsync(
            new Uri("https://www.eso.org/public/images/eso1339g/"),
            GlobalChatSettings.Default,
            client,
            CancellationToken.None);

        Assert.True(res.Success);
        Assert.Contains("[页面图片直链]", res.Content, StringComparison.Ordinal);
        Assert.Contains("https://cdn.eso.org/images/screen/eso1339g.jpg", res.Content, StringComparison.Ordinal);
        Assert.Contains("https://www.eso.org/images/large/milkyway.jpg", res.Content, StringComparison.Ordinal);
        Assert.DoesNotContain("favicon.ico", res.Content, StringComparison.Ordinal);
        Assert.DoesNotContain("data:image", res.Content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FetchReadableTextAsync_BlocksRedirectToLoopbackBeforeDispatchingSecondRequest()
    {
        using var _ = AppLocalization.BeginScope(AppLanguage.ZhCn);
        var requestedUris = new List<string>();
        using var client = new HttpClient(new StubHandler(req =>
        {
            requestedUris.Add(req.RequestUri!.AbsoluteUri);
            var redirect = new HttpResponseMessage(HttpStatusCode.Found);
            redirect.Headers.Location = new Uri("http://127.0.0.1:9000/secret");
            return redirect;
        }));

        var res = await WebPageContentFetcher.FetchReadableTextAsync(
            new Uri("https://public.example.com/article"),
            GlobalChatSettings.Default,
            maxExtractedChars: 4000,
            blockPrivateNetwork: true,
            overrideClient: client,
            timeoutSeconds: 10,
            dnsResolver: (_, _) => Task.FromResult(new[] { IPAddress.Parse("93.184.216.34") }),
            cancellationToken: CancellationToken.None);

        Assert.False(res.Success);
        Assert.Contains("重定向", res.ErrorMessage ?? string.Empty, StringComparison.Ordinal);
        Assert.Single(requestedUris);
        Assert.Equal("https://public.example.com/article", requestedUris[0]);
    }

    [Fact]
    public async Task FetchReadableTextAsync_BlocksDnsResolvingToPrivateIpBeforeRequest_AndFollowsValidPublicRedirectWithUpdatedUserAgent()
    {
        using var _ = AppLocalization.BeginScope(AppLanguage.ZhCn);
        var dnsBlockedSent = false;
        using var blockedClient = new HttpClient(new StubHandler(_ =>
        {
            dnsBlockedSent = true;
            return new HttpResponseMessage(HttpStatusCode.OK);
        }));

        var dnsBlocked = await WebPageContentFetcher.FetchReadableTextAsync(
            new Uri("https://rebind.example.test/secret"),
            GlobalChatSettings.Default,
            maxExtractedChars: 4000,
            blockPrivateNetwork: true,
            overrideClient: blockedClient,
            timeoutSeconds: 10,
            dnsResolver: (_, _) => Task.FromResult(new[] { IPAddress.Parse("192.168.1.10") }),
            cancellationToken: CancellationToken.None);

        Assert.False(dnsBlocked.Success);
        Assert.False(dnsBlockedSent);
        Assert.Contains("内网", dnsBlocked.ErrorMessage ?? string.Empty, StringComparison.Ordinal);

        string? capturedUserAgent = null;
        using var redirectClient = new HttpClient(new StubHandler(req =>
        {
            capturedUserAgent = req.Headers.UserAgent.ToString();
            if (req.RequestUri!.AbsoluteUri == "https://docs.example.com/old")
            {
                var r = new HttpResponseMessage(HttpStatusCode.MovedPermanently);
                r.Headers.Location = new Uri("https://docs.example.com/new");
                return r;
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("<html><head><title>New Guide</title></head><body><p>Updated page.</p></body></html>", Encoding.UTF8, "text/html"),
            };
        }));

        var followed = await WebPageContentFetcher.FetchReadableTextAsync(
            new Uri("https://docs.example.com/old"),
            GlobalChatSettings.Default,
            maxExtractedChars: 4000,
            blockPrivateNetwork: true,
            overrideClient: redirectClient,
            timeoutSeconds: 10,
            dnsResolver: (_, _) => Task.FromResult(new[] { IPAddress.Parse("93.184.216.34") }),
            cancellationToken: CancellationToken.None);

        Assert.True(followed.Success);
        Assert.Equal("https://docs.example.com/new", followed.Url);
        Assert.Equal("New Guide", followed.Title);
        Assert.Contains("Updated page.", followed.Content, StringComparison.Ordinal);
        Assert.Contains("ExtensionQuickAsk/0.4", capturedUserAgent ?? string.Empty, StringComparison.Ordinal);
        Assert.DoesNotContain("ExtensionQuickAsk/0.1", capturedUserAgent ?? string.Empty, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FetchReadableTextAsync_RespectsContentTypeCharset_AndFallsBackSafelyToUtf8()
    {
        const string latinHtml = "<html><head><title>Café</title></head><body><p>Résumé naïve</p></body></html>";
        var latinBytes = Encoding.Latin1.GetBytes(latinHtml);

        using var latinClient = new HttpClient(new StubHandler(_ =>
        {
            var resp = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(latinBytes),
            };
            resp.Content.Headers.ContentType = new MediaTypeHeaderValue("text/html") { CharSet = "iso-8859-1" };
            return resp;
        }));

        var latinRes = await WebPageContentFetcher.FetchReadableTextAsync(
            new Uri("https://latin.example.com/menu"),
            GlobalChatSettings.Default,
            latinClient,
            CancellationToken.None);

        Assert.True(latinRes.Success);
        Assert.Equal("Café", latinRes.Title);
        Assert.Contains("Résumé naïve", latinRes.Content, StringComparison.Ordinal);

        var utf8FallbackBytes = Encoding.UTF8.GetBytes("<html><head><title>中文标题</title></head><body><p>安全回退测试</p></body></html>");
        using var unknownCharsetClient = new HttpClient(new StubHandler(_ =>
        {
            var resp = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(utf8FallbackBytes),
            };
            resp.Content.Headers.ContentType = new MediaTypeHeaderValue("text/html") { CharSet = "x-unsupported-charset-999" };
            return resp;
        }));

        var fallbackRes = await WebPageContentFetcher.FetchReadableTextAsync(
            new Uri("https://fallback.example.com/page"),
            GlobalChatSettings.Default,
            unknownCharsetClient,
            CancellationToken.None);

        Assert.True(fallbackRes.Success);
        Assert.Equal("中文标题", fallbackRes.Title);
        Assert.Contains("安全回退测试", fallbackRes.Content, StringComparison.Ordinal);
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }
}

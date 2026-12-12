using System.Net;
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

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }
}

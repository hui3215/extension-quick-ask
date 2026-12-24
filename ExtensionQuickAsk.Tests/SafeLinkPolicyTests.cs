using ExtensionQuickAsk.Core.Security;
using Xunit;

namespace ExtensionQuickAsk.Tests;

public sealed class SafeLinkPolicyTests
{
    [Theory]
    [InlineData("https://learn.microsoft.com/windows/powertoys/", SafeLinkDecision.Allowed, "https://learn.microsoft.com/windows/powertoys/")]
    [InlineData("http://example.com/docs?q=1", SafeLinkDecision.Allowed, "http://example.com/docs?q=1")]
    [InlineData("www.example.com/guide", SafeLinkDecision.Rewritten, "https://www.example.com/guide")]
    [InlineData("mailto:support@example.com", SafeLinkDecision.Allowed, "mailto:support@example.com")]
    [InlineData("mailto:support@example.com?subject=Hi&body=secret&attachment=c:/a.txt", SafeLinkDecision.Rewritten, "mailto:support@example.com")]
    public void ValidateLink_AllowsOnlyHttpHttpsAndCleanMailto(string input, SafeLinkDecision expectedDecision, string expectedNormalized)
    {
        var result = SafeLinkPolicy.ValidateLink(input);
        Assert.True(result.IsAllowed);
        Assert.Equal(expectedDecision, result.Decision);
        Assert.Equal(expectedNormalized, result.NormalizedUrl);
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("JaVaScRiPt:alert(2)")]
    [InlineData("java%73cript:alert(3)")]
    [InlineData("&#106;avascript:alert(4)")]
    [InlineData("&#x6a;avascript:alert(5)")]
    [InlineData("\u0458avascript:alert(6)")]
    [InlineData("vbscript:msgbox(1)")]
    [InlineData("data:text/html,<script>alert(1)</script>")]
    [InlineData("file:///C:/Windows/System32/cmd.exe")]
    [InlineData("ms-settings:windowsupdate")]
    [InlineData("shell:Desktop")]
    [InlineData("/relative/path")]
    [InlineData("./local/file")]
    [InlineData("../escape")]
    [InlineData("//evil.example.com/phish")]
    [InlineData("#anchor-only")]
    [InlineData("https://example.com/has space")]
    [InlineData("https://example.com/\u202Ertl")]
    [InlineData("https://example.com/\u0007bell")]
    [InlineData("mailto:")]
    [InlineData("mailto:not-an-email")]
    [InlineData("")]
    public void ValidateLink_BlocksDangerousMalformedAndBypassUrls(string input)
    {
        var result = SafeLinkPolicy.ValidateLink(input);
        Assert.False(result.IsAllowed);
        Assert.Equal(SafeLinkDecision.Blocked, result.Decision);
        Assert.Null(result.NormalizedUrl);
        Assert.False(string.IsNullOrWhiteSpace(result.BlockReason));
    }

    [Fact]
    public void ValidateLink_BlocksOversizedUrls()
    {
        var oversized = "https://example.com/" + new string('a', SafeLinkPolicy.MaxUrlLength + 10);
        var result = SafeLinkPolicy.ValidateLink(oversized);
        Assert.False(result.IsAllowed);
        Assert.Equal(SafeLinkDecision.Blocked, result.Decision);
    }

    [Fact]
    public void SanitizeMarkdownLinks_DowngradesUnsafeLinks_StripsMailtoQuery_AndPreservesCodeAndImages()
    {
        const string markdown = """
            Valid: [Docs](https://learn.microsoft.com/en-us/dotnet/) and [Wiki](https://en.wikipedia.org/wiki/C_(programming_language)).
            Mail: [Email](mailto:hi@example.com?body=leak).
            Bad inline: [Click](javascript:alert(1)) and [Run](file:///C:/Windows/System32/cmd.exe).
            Bad encoded: [Bypass](java%73cript:alert(2)).
            Bad angle: <javascript:void(0)> and <file:///C:/Windows/win.ini>.
            Bare bad: file:///C:/secret.txt
            Local cached image must stay: ![Mermaid](file:///C:/Users/Test/MermaidCache/abc.png?--x-cmdpal-fit=fit&--x-cmdpal-maxwidth=680)
            Inline code stays: `javascript:alert(0)` and `file:///C:/code.txt`.

            ```text
            javascript:alert("inside fence")
            [not a link](file:///C:/fence.exe)
            ```

            [badref]: javascript:alert(9)
            """;

        var result = SafeLinkPolicy.SanitizeMarkdownLinks(markdown);
        var output = result.SanitizedMarkdown;

        // Safe links preserved
        Assert.Contains("[Docs](https://learn.microsoft.com/en-us/dotnet/)", output, StringComparison.Ordinal);
        Assert.Contains("[Wiki](https://en.wikipedia.org/wiki/C_(programming_language))", output, StringComparison.Ordinal);

        // mailto query stripped
        Assert.Contains("[Email](mailto:hi@example.com)", output, StringComparison.Ordinal);
        Assert.DoesNotContain("body=leak", output, StringComparison.Ordinal);

        // Dangerous links downgraded to non-clickable text + inline code target
        Assert.Contains("Click (`javascript:alert(1)`)", output, StringComparison.Ordinal);
        Assert.Contains("Run (`file:///C:/Windows/System32/cmd.exe`)", output, StringComparison.Ordinal);
        Assert.Contains("Bypass (`java%73cript:alert(2)`)", output, StringComparison.Ordinal);
        Assert.DoesNotContain("[Click](", output, StringComparison.Ordinal);
        Assert.DoesNotContain("<javascript:void(0)>", output, StringComparison.Ordinal);
        Assert.DoesNotContain("<file:///C:/Windows/win.ini>", output, StringComparison.Ordinal);
        Assert.DoesNotContain("[badref]:", output, StringComparison.Ordinal);

        // Local cached image syntax untouched!
        Assert.Contains("![Mermaid](file:///C:/Users/Test/MermaidCache/abc.png?--x-cmdpal-fit=fit&--x-cmdpal-maxwidth=680)", output, StringComparison.Ordinal);

        // Code spans and fenced code blocks untouched!
        Assert.Contains("`javascript:alert(0)`", output, StringComparison.Ordinal);
        Assert.Contains("javascript:alert(\"inside fence\")", output, StringComparison.Ordinal);
        Assert.Contains("[not a link](file:///C:/fence.exe)", output, StringComparison.Ordinal);

        Assert.True(result.BlockedCount >= 7);
        Assert.Equal(1, result.RewrittenCount);
    }
}

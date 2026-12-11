using ExtensionQuickAsk.Core.Security;
using Xunit;

namespace ExtensionQuickAsk.Tests;

public sealed class DpapiSecretProtectorTests
{
    private readonly DpapiSecretProtector _protector = new();

    [Fact]
    public void ProtectAndUnprotect_RoundTripsSecret_AndNeverContainsPlaintext()
    {
        const string secret = "sk-proj-test-99887766554433221100abcdef";
        var cipher = _protector.Protect(secret);

        Assert.False(string.IsNullOrWhiteSpace(cipher));
        Assert.DoesNotContain(secret, cipher, StringComparison.Ordinal);
        Assert.Equal(secret, _protector.Unprotect(cipher));
    }

    [Fact]
    public void CreateDisplayHint_MasksMiddleAndNeverExposesFullKey()
    {
        const string openAiKey = "sk-1234567890abcdef";
        var hint = _protector.CreateDisplayHint(openAiKey);

        Assert.StartsWith("sk-", hint, StringComparison.Ordinal);
        Assert.EndsWith("cdef", hint, StringComparison.Ordinal);
        Assert.Contains("••••", hint, StringComparison.Ordinal);
        Assert.DoesNotContain("1234567890", hint, StringComparison.Ordinal);

        const string claudeKey = "sk-ant-api03-secret-tail99";
        var claudeHint = _protector.CreateDisplayHint(claudeKey);
        Assert.StartsWith("sk-ant-", claudeHint, StringComparison.Ordinal);
        Assert.EndsWith("il99", claudeHint, StringComparison.Ordinal);
    }

    [Fact]
    public void Unprotect_InvalidCiphertext_ReturnsEmptyGracefully()
    {
        Assert.Equal(string.Empty, _protector.Unprotect("not-valid-base64!!!"));
        Assert.Equal(string.Empty, _protector.Unprotect(string.Empty));
    }
}

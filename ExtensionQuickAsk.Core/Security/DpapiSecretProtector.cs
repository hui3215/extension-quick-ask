using System.Security.Cryptography;
using System.Text;

namespace ExtensionQuickAsk.Core.Security;

public sealed class DpapiSecretProtector : ISecretProtector
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("ExtensionQuickAsk.AiChat.Dpapi.v1");

    public string Protect(string plaintext)
    {
        if (string.IsNullOrWhiteSpace(plaintext))
        {
            return string.Empty;
        }

        var plainBytes = Encoding.UTF8.GetBytes(plaintext.Trim());
        var protectedBytes = ProtectedData.Protect(plainBytes, Entropy, DataProtectionScope.CurrentUser);
        return Convert.ToBase64String(protectedBytes);
    }

    public string Unprotect(string ciphertext)
    {
        if (string.IsNullOrWhiteSpace(ciphertext))
        {
            return string.Empty;
        }

        try
        {
            var protectedBytes = Convert.FromBase64String(ciphertext);
            var plainBytes = ProtectedData.Unprotect(protectedBytes, Entropy, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(plainBytes);
        }
        catch (FormatException)
        {
            return string.Empty;
        }
        catch (CryptographicException)
        {
            return string.Empty;
        }
    }

    public string CreateDisplayHint(string plaintext)
    {
        if (string.IsNullOrWhiteSpace(plaintext))
        {
            return string.Empty;
        }

        var trimmed = plaintext.Trim();
        if (trimmed.Length <= 6)
        {
            return "••••••";
        }

        var prefixLen = trimmed.StartsWith("sk-ant-", StringComparison.OrdinalIgnoreCase) ? 7
            : trimmed.StartsWith("sk-", StringComparison.OrdinalIgnoreCase) ? 3
            : trimmed.StartsWith("AIza", StringComparison.Ordinal) ? 4
            : 2;

        if (trimmed.Length <= prefixLen + 4)
        {
            return $"{trimmed[..Math.Min(2, trimmed.Length)]}••••";
        }

        return $"{trimmed[..prefixLen]}••••{trimmed[^4..]}";
    }
}

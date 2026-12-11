using System.Text.Json.Serialization;

namespace ExtensionQuickAsk.Core.Security;

public interface ISecretProtector
{
    string Protect(string plaintext);

    string Unprotect(string ciphertext);

    string CreateDisplayHint(string plaintext);
}

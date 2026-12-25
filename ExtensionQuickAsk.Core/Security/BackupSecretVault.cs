using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ExtensionQuickAsk.Core.Localization;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Serialization;

namespace ExtensionQuickAsk.Core.Security;

public sealed class BackupPassphraseException : Exception
{
    public BackupPassphraseException(string message)
        : base(message)
    {
    }

    public BackupPassphraseException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// Portable password-based authenticated encryption (PBKDF2-SHA256 + AES-256-GCM)
/// for cross-machine backup and restore of API keys without exposing plaintext secrets.
/// </summary>
public static class BackupSecretVault
{
    private const int KeyBytesLength = 32;
    private const int SaltBytesLength = 16;
    private const int NonceBytesLength = 12;
    private const int TagBytesLength = 16;
    private const int MinIterations = 100_000;
    private const int MaxIterations = 2_000_000;

    private static readonly byte[] AssociatedData = Encoding.UTF8.GetBytes("ExtensionQuickAsk.BackupSecrets.v1");

    public static BackupSecretsEnvelope Encrypt(BackupSecretsPayload payload, string passphrase)
    {
        ArgumentNullException.ThrowIfNull(payload);
        if (string.IsNullOrEmpty(passphrase))
        {
            throw new BackupPassphraseException(CoreStrings.BackupPassphraseRequired);
        }

        var plaintextBytes = Encoding.UTF8.GetBytes(
            JsonSerializer.Serialize(payload, MaintenanceJsonContext.Default.BackupSecretsPayload));
        var salt = RandomNumberGenerator.GetBytes(SaltBytesLength);
        var nonce = RandomNumberGenerator.GetBytes(NonceBytesLength);
        var key = DeriveKey(passphrase, salt, BackupSecretsEnvelope.CurrentIterations);
        var ciphertext = new byte[plaintextBytes.Length];
        var tag = new byte[TagBytesLength];

        try
        {
            using var aes = new AesGcm(key, TagBytesLength);
            aes.Encrypt(nonce, plaintextBytes, ciphertext, tag, AssociatedData);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(plaintextBytes);
        }

        return new BackupSecretsEnvelope
        {
            Algorithm = BackupSecretsEnvelope.CurrentAlgorithm,
            Iterations = BackupSecretsEnvelope.CurrentIterations,
            SaltBase64 = Convert.ToBase64String(salt),
            NonceBase64 = Convert.ToBase64String(nonce),
            CiphertextBase64 = Convert.ToBase64String(ciphertext),
            TagBase64 = Convert.ToBase64String(tag),
        };
    }

    public static BackupSecretsPayload Decrypt(BackupSecretsEnvelope envelope, string passphrase)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (string.IsNullOrEmpty(passphrase))
        {
            throw new BackupPassphraseException(CoreStrings.BackupPassphraseRequired);
        }

        if (!string.Equals(envelope.Algorithm, BackupSecretsEnvelope.CurrentAlgorithm, StringComparison.Ordinal))
        {
            throw new InvalidDataException(CoreStrings.BackupUnsupportedCryptoAlgorithm(envelope.Algorithm));
        }

        if (envelope.Iterations is < MinIterations or > MaxIterations)
        {
            throw new InvalidDataException(CoreStrings.BackupInvalidCryptoParams);
        }

        byte[] salt;
        byte[] nonce;
        byte[] ciphertext;
        byte[] tag;
        try
        {
            salt = Convert.FromBase64String(envelope.SaltBase64);
            nonce = Convert.FromBase64String(envelope.NonceBase64);
            ciphertext = Convert.FromBase64String(envelope.CiphertextBase64);
            tag = Convert.FromBase64String(envelope.TagBase64);
        }
        catch (FormatException ex)
        {
            throw new InvalidDataException(CoreStrings.BackupCorruptedSecretPayload, ex);
        }

        if (salt.Length < SaltBytesLength || nonce.Length != NonceBytesLength || tag.Length != TagBytesLength)
        {
            throw new InvalidDataException(CoreStrings.BackupInvalidCryptoParams);
        }

        var key = DeriveKey(passphrase, salt, envelope.Iterations);
        var plaintext = new byte[ciphertext.Length];

        try
        {
            using var aes = new AesGcm(key, TagBytesLength);
            aes.Decrypt(nonce, ciphertext, tag, plaintext, AssociatedData);
            var json = Encoding.UTF8.GetString(plaintext);
            return JsonSerializer.Deserialize(json, MaintenanceJsonContext.Default.BackupSecretsPayload)
                ?? new BackupSecretsPayload();
        }
        catch (AuthenticationTagMismatchException ex)
        {
            throw new BackupPassphraseException(CoreStrings.BackupPassphraseIncorrect, ex);
        }
        catch (CryptographicException ex)
        {
            throw new BackupPassphraseException(CoreStrings.BackupPassphraseIncorrect, ex);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException(CoreStrings.BackupCorruptedSecretPayload, ex);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    private static byte[] DeriveKey(string passphrase, byte[] salt, int iterations)
    {
        var passwordBytes = Encoding.UTF8.GetBytes(passphrase);
        try
        {
            return Rfc2898DeriveBytes.Pbkdf2(passwordBytes, salt, iterations, HashAlgorithmName.SHA256, KeyBytesLength);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(passwordBytes);
        }
    }
}

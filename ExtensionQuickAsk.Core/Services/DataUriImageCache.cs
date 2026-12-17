using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace ExtensionQuickAsk.Core.Services;

/// <summary>
/// Purely local content-addressed cache that materializes inline <c>data:image/...</c> URIs
/// to disk files so PowerToys Command Palette can render and scale them safely via <c>file:///</c>
/// without blocking the UI thread or corrupting Base64 payloads with query hints.
/// </summary>
public sealed class DataUriImageCache
{
    public const int MaxDecodedBytes = 16 * 1024 * 1024;
    private const int MaxEncodedPayloadChars = 24 * 1024 * 1024;

    private readonly string _cacheDirectory;
    private readonly int _maxCachedFiles;
    private readonly long _maxCacheBytes;
    private readonly ConcurrentDictionary<string, string?> _entries = new(StringComparer.Ordinal);
    private readonly Lock _pruneLock = new();
    private int _writesSincePrune;

    public DataUriImageCache(
        string? cacheDirectory = null,
        int maxCachedFiles = 200,
        long maxCacheBytes = 100L * 1024 * 1024)
    {
        _cacheDirectory = string.IsNullOrWhiteSpace(cacheDirectory)
            ? Path.Combine(Path.GetTempPath(), "ExtensionQuickAsk_ImageCache")
            : cacheDirectory;
        _maxCachedFiles = Math.Max(10, maxCachedFiles);
        _maxCacheBytes = Math.Max(1024 * 1024, maxCacheBytes);
        Directory.CreateDirectory(_cacheDirectory);
    }

    public string CacheDirectory => _cacheDirectory;

    public string? MaterializeDataUri(string? dataUri)
    {
        if (string.IsNullOrWhiteSpace(dataUri))
        {
            return null;
        }

        var trimmed = dataUri.Trim();
        if (!trimmed.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var commaIndex = trimmed.IndexOf(',');
        if (commaIndex <= 5 || commaIndex >= trimmed.Length - 1)
        {
            return null;
        }

        var header = trimmed[5..commaIndex];
        var payloadSpan = trimmed.AsSpan(commaIndex + 1);
        if (payloadSpan.Length == 0 || payloadSpan.Length > MaxEncodedPayloadChars)
        {
            return null;
        }

        if (!TryParseHeader(header, out var ext, out var isBase64))
        {
            return null;
        }

        var cacheKey = ComputeCacheKey(trimmed, ext);
        if (_entries.TryGetValue(cacheKey, out var cached))
        {
            if (cached is null)
            {
                return null;
            }

            if (File.Exists(cached))
            {
                return cached;
            }

            _entries.TryRemove(cacheKey, out _);
        }

        var targetPath = Path.Combine(_cacheDirectory, $"{cacheKey}{ext}");
        if (File.Exists(targetPath))
        {
            try
            {
                if (new FileInfo(targetPath).Length > 0)
                {
                    _entries[cacheKey] = targetPath;
                    return targetPath;
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        var decoded = DecodePayload(payloadSpan, ext, isBase64);
        if (decoded is null || decoded.Length == 0 || decoded.Length > MaxDecodedBytes || !IsValidImagePayload(decoded, ext))
        {
            _entries[cacheKey] = null;
            return null;
        }

        try
        {
            Directory.CreateDirectory(_cacheDirectory);
            var tempPath = $"{targetPath}.{Guid.NewGuid():N}.tmp";
            File.WriteAllBytes(tempPath, decoded);
            File.Move(tempPath, targetPath, overwrite: true);

            _entries[cacheKey] = targetPath;
            if (Interlocked.Increment(ref _writesSincePrune) % 16 == 0)
            {
                PruneCacheIfNeeded();
            }

            return targetPath;
        }
        catch (IOException)
        {
            return File.Exists(targetPath) ? targetPath : null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    public void ClearCache()
    {
        _entries.Clear();
        lock (_pruneLock)
        {
            if (!Directory.Exists(_cacheDirectory))
            {
                return;
            }

            foreach (var file in Directory.EnumerateFiles(_cacheDirectory, "data_*"))
            {
                TryDeleteFile(file);
            }
        }
    }

    private void PruneCacheIfNeeded()
    {
        lock (_pruneLock)
        {
            if (!Directory.Exists(_cacheDirectory))
            {
                return;
            }

            List<FileInfo> files;
            try
            {
                files = Directory.EnumerateFiles(_cacheDirectory, "data_*")
                    .Where(static p => !p.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
                    .Select(static p => new FileInfo(p))
                    .Where(static fi => fi.Exists)
                    .OrderByDescending(static fi => fi.LastWriteTimeUtc)
                    .ToList();
            }
            catch (IOException)
            {
                return;
            }
            catch (UnauthorizedAccessException)
            {
                return;
            }

            long totalBytes = 0;
            for (var i = 0; i < files.Count; i++)
            {
                var fi = files[i];
                totalBytes += fi.Length;
                if (i >= _maxCachedFiles || totalBytes > _maxCacheBytes)
                {
                    var key = Path.GetFileNameWithoutExtension(fi.Name);
                    _entries.TryRemove(key, out _);
                    TryDeleteFile(fi.FullName);
                }
            }
        }
    }

    private static bool TryParseHeader(string header, out string extension, out bool isBase64)
    {
        extension = string.Empty;
        isBase64 = false;

        var parts = header.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0)
        {
            return false;
        }

        extension = parts[0].ToLowerInvariant() switch
        {
            "image/png" => ".png",
            "image/jpeg" or "image/jpg" => ".jpg",
            "image/webp" => ".webp",
            "image/gif" => ".gif",
            "image/bmp" or "image/x-ms-bmp" => ".bmp",
            "image/svg+xml" => ".svg",
            "image/x-icon" or "image/vnd.microsoft.icon" => ".ico",
            _ => string.Empty,
        };

        if (string.IsNullOrEmpty(extension))
        {
            return false;
        }

        for (var i = 1; i < parts.Length; i++)
        {
            if (string.Equals(parts[i], "base64", StringComparison.OrdinalIgnoreCase))
            {
                isBase64 = true;
                break;
            }
        }

        return true;
    }

    private static byte[]? DecodePayload(ReadOnlySpan<char> payload, string extension, bool isBase64)
    {
        if (isBase64)
        {
            var hasWhitespace = false;
            for (var i = 0; i < payload.Length; i++)
            {
                if (char.IsWhiteSpace(payload[i]))
                {
                    hasWhitespace = true;
                    break;
                }
            }

            try
            {
                if (!hasWhitespace)
                {
                    return Convert.FromBase64String(payload.ToString());
                }

                var sb = new StringBuilder(payload.Length);
                for (var i = 0; i < payload.Length; i++)
                {
                    if (!char.IsWhiteSpace(payload[i]))
                    {
                        sb.Append(payload[i]);
                    }
                }

                return sb.Length > 0 ? Convert.FromBase64String(sb.ToString()) : null;
            }
            catch (FormatException)
            {
                return null;
            }
        }

        if (string.Equals(extension, ".svg", StringComparison.Ordinal))
        {
            try
            {
                var unescaped = Uri.UnescapeDataString(payload.ToString());
                return Encoding.UTF8.GetBytes(unescaped);
            }
            catch (UriFormatException)
            {
                return null;
            }
        }

        return null;
    }

    private static bool IsValidImagePayload(byte[] bytes, string extension)
    {
        return extension switch
        {
            ".png" => bytes.Length >= 8 &&
                      bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47 &&
                      bytes[4] == 0x0D && bytes[5] == 0x0A && bytes[6] == 0x1A && bytes[7] == 0x0A,
            ".jpg" => bytes.Length >= 3 &&
                      bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF,
            ".gif" => bytes.Length >= 6 &&
                      bytes[0] == (byte)'G' && bytes[1] == (byte)'I' && bytes[2] == (byte)'F' &&
                      bytes[3] == (byte)'8' && (bytes[4] == (byte)'7' || bytes[4] == (byte)'9') && bytes[5] == (byte)'a',
            ".bmp" => bytes.Length >= 2 &&
                      bytes[0] == (byte)'B' && bytes[1] == (byte)'M',
            ".webp" => bytes.Length >= 12 &&
                       bytes[0] == (byte)'R' && bytes[1] == (byte)'I' && bytes[2] == (byte)'F' && bytes[3] == (byte)'F' &&
                       bytes[8] == (byte)'W' && bytes[9] == (byte)'E' && bytes[10] == (byte)'B' && bytes[11] == (byte)'P',
            ".ico" => bytes.Length >= 4 &&
                      bytes[0] == 0x00 && bytes[1] == 0x00 && (bytes[2] == 0x01 || bytes[2] == 0x02) && bytes[3] == 0x00,
            ".svg" => IsValidSvgPayload(bytes),
            _ => false,
        };
    }

    private static bool IsValidSvgPayload(byte[] bytes)
    {
        var text = Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
        return text.Contains("<svg", StringComparison.OrdinalIgnoreCase);
    }

    private static string ComputeCacheKey(string dataUri, string extension)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(dataUri));
        var shortHex = Convert.ToHexString(hash)[..24].ToLowerInvariant();
        return $"data_{shortHex}_{extension.TrimStart('.')}";
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

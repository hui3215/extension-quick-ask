using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using ExtensionQuickAsk.Core.Models;

namespace ExtensionQuickAsk.Core.Services;

public enum MermaidRenderState
{
    NotRequested = 0,
    Rendering = 1,
    Ready = 2,
    Failed = 3,
}

public sealed record MermaidCacheEntry(
    MermaidRenderState State,
    string? ImageFilePath,
    string? ErrorMessage);

public sealed class MermaidDiagramRenderer
{
    private readonly string _cacheDirectory;
    private readonly Func<GlobalChatSettings, HttpClient>? _httpClientFactory;
    private readonly ConcurrentDictionary<string, MermaidCacheEntry> _entries = new(StringComparer.Ordinal);

    public MermaidDiagramRenderer(
        string? cacheDirectory = null,
        Func<GlobalChatSettings, HttpClient>? httpClientFactory = null)
    {
        _cacheDirectory = string.IsNullOrWhiteSpace(cacheDirectory)
            ? Path.Combine(Path.GetTempPath(), "ExtensionQuickAsk_MermaidCache")
            : cacheDirectory;
        _httpClientFactory = httpClientFactory;
        Directory.CreateDirectory(_cacheDirectory);
    }

    public event Action? DiagramRendered;

    public string CacheDirectory => _cacheDirectory;

    public MermaidCacheEntry GetOrQueueRender(string mermaidCode, GlobalChatSettings settings)
    {
        var normalized = NormalizeMermaid(mermaidCode);
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return new MermaidCacheEntry(MermaidRenderState.Failed, null, "Mermaid 内容为空");
        }

        var hash = ComputeHash(normalized);
        var cachedPath = Path.Combine(_cacheDirectory, $"{hash}.png");

        if (File.Exists(cachedPath) && new FileInfo(cachedPath).Length > 100)
        {
            var ready = new MermaidCacheEntry(MermaidRenderState.Ready, cachedPath, null);
            _entries[hash] = ready;
            return ready;
        }

        if (_entries.TryGetValue(hash, out var existing) &&
            existing.State is MermaidRenderState.Rendering or MermaidRenderState.Ready or MermaidRenderState.Failed)
        {
            return existing;
        }

        var rendering = new MermaidCacheEntry(MermaidRenderState.Rendering, null, null);
        if (_entries.TryAdd(hash, rendering))
        {
            _ = Task.Run(() => RenderAndCacheAsync(hash, normalized, cachedPath, settings));
        }

        return _entries.GetValueOrDefault(hash, rendering);
    }

    public async Task<MermaidCacheEntry> RenderAndCacheAsync(
        string mermaidCode,
        GlobalChatSettings settings,
        CancellationToken cancellationToken = default)
    {
        var normalized = NormalizeMermaid(mermaidCode);
        var hash = ComputeHash(normalized);
        var cachedPath = Path.Combine(_cacheDirectory, $"{hash}.png");
        return await RenderAndCacheAsync(hash, normalized, cachedPath, settings, cancellationToken).ConfigureAwait(false);
    }

    private async Task<MermaidCacheEntry> RenderAndCacheAsync(
        string hash,
        string mermaidCode,
        string targetPath,
        GlobalChatSettings settings,
        CancellationToken cancellationToken = default)
    {
        try
        {
            if (File.Exists(targetPath) && new FileInfo(targetPath).Length > 100)
            {
                var hit = new MermaidCacheEntry(MermaidRenderState.Ready, targetPath, null);
                _entries[hash] = hit;
                return hit;
            }

            var pngBytes = await TryRenderViaKrokiAsync(mermaidCode, settings, cancellationToken).ConfigureAwait(false)
                ?? await TryRenderViaMermaidInkAsync(mermaidCode, settings, cancellationToken).ConfigureAwait(false);

            if (pngBytes is { Length: > 100 } && IsPngHeader(pngBytes))
            {
                Directory.CreateDirectory(_cacheDirectory);
                var tempFile = targetPath + ".tmp";
                await File.WriteAllBytesAsync(tempFile, pngBytes, cancellationToken).ConfigureAwait(false);
                File.Move(tempFile, targetPath, overwrite: true);

                var ready = new MermaidCacheEntry(MermaidRenderState.Ready, targetPath, null);
                _entries[hash] = ready;
                DiagramRendered?.Invoke();
                return ready;
            }

            var failed = new MermaidCacheEntry(MermaidRenderState.Failed, null, "未能生成有效的 Mermaid PNG 图像");
            _entries[hash] = failed;
            DiagramRendered?.Invoke();
            return failed;
        }
        catch (Exception ex)
        {
            var failed = new MermaidCacheEntry(MermaidRenderState.Failed, null, ex.Message);
            _entries[hash] = failed;
            DiagramRendered?.Invoke();
            return failed;
        }
    }

    private async Task<byte[]?> TryRenderViaKrokiAsync(string mermaidCode, GlobalChatSettings settings, CancellationToken cancellationToken)
    {
        var client = CreateClient(settings, out var shouldDispose);
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromSeconds(12));

            using var req = new HttpRequestMessage(HttpMethod.Post, "https://kroki.io/mermaid/png")
            {
                Content = new ByteArrayContent(Encoding.UTF8.GetBytes(mermaidCode)),
            };
            req.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("text/plain")
            {
                CharSet = "utf-8",
            };

            using var resp = await client.SendAsync(req, cts.Token).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                return null;
            }

            return await resp.Content.ReadAsByteArrayAsync(cts.Token).ConfigureAwait(false);
        }
        catch
        {
            return null;
        }
        finally
        {
            if (shouldDispose)
            {
                client.Dispose();
            }
        }
    }

    private async Task<byte[]?> TryRenderViaMermaidInkAsync(string mermaidCode, GlobalChatSettings settings, CancellationToken cancellationToken)
    {
        var client = CreateClient(settings, out var shouldDispose);
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromSeconds(12));

            var encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(mermaidCode))
                .Replace('+', '-')
                .Replace('/', '_')
                .TrimEnd('=');

            var url = $"https://mermaid.ink/img/{encoded}?type=png&theme=dark";
            using var resp = await client.GetAsync(url, cts.Token).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                return null;
            }

            return await resp.Content.ReadAsByteArrayAsync(cts.Token).ConfigureAwait(false);
        }
        catch
        {
            return null;
        }
        finally
        {
            if (shouldDispose)
            {
                client.Dispose();
            }
        }
    }

    private HttpClient CreateClient(GlobalChatSettings settings, out bool shouldDispose)
    {
        if (_httpClientFactory is not null)
        {
            shouldDispose = false;
            return _httpClientFactory(settings);
        }

        shouldDispose = true;
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
            ConnectTimeout = TimeSpan.FromSeconds(8),
        };
        if (!string.IsNullOrWhiteSpace(settings.HttpProxy) &&
            Uri.TryCreate(settings.HttpProxy.Trim(), UriKind.Absolute, out var proxyUri))
        {
            handler.Proxy = new WebProxy(proxyUri);
            handler.UseProxy = true;
        }

        return new HttpClient(handler, disposeHandler: true);
    }

    private static string NormalizeMermaid(string code) =>
        code.Replace("\r\n", "\n", StringComparison.Ordinal).Trim();

    private static string ComputeHash(string text)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(text));
        return Convert.ToHexString(bytes)[..24].ToLowerInvariant();
    }

    private static bool IsPngHeader(byte[] bytes) =>
        bytes.Length >= 8 &&
        bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47;
}

using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Providers;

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
    private readonly Func<string, bool, CancellationToken, Task<byte[]?>>? _localRenderer;
    private readonly Func<bool> _isDarkThemeDetector;
    private readonly ConcurrentDictionary<string, MermaidCacheEntry> _entries = new(StringComparer.Ordinal);

    public MermaidDiagramRenderer(
        string? cacheDirectory = null,
        Func<GlobalChatSettings, HttpClient>? httpClientFactory = null,
        Func<string, bool, CancellationToken, Task<byte[]?>>? localRenderer = null,
        Func<bool>? isDarkThemeDetector = null)
    {
        _cacheDirectory = string.IsNullOrWhiteSpace(cacheDirectory)
            ? Path.Combine(Path.GetTempPath(), "ExtensionQuickAsk_MermaidCache")
            : cacheDirectory;
        _httpClientFactory = httpClientFactory;
        _localRenderer = localRenderer;
        _isDarkThemeDetector = isDarkThemeDetector ?? (() => true);
        Directory.CreateDirectory(_cacheDirectory);
    }

    public event Action? DiagramRendered;

    public string CacheDirectory => _cacheDirectory;

    public MermaidCacheEntry GetOrQueueRender(string mermaidCode, GlobalChatSettings settings)
    {
        if (settings.MermaidRenderMode == MermaidRenderMode.Off)
        {
            return new MermaidCacheEntry(MermaidRenderState.NotRequested, null, null);
        }

        var normalized = NormalizeMermaid(mermaidCode);
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return new MermaidCacheEntry(MermaidRenderState.Failed, null, "Mermaid 内容为空");
        }

        var isDark = _isDarkThemeDetector();
        var cacheKey = ComputeCacheKey(normalized, isDark, settings.MermaidRenderMode);
        var cachedPath = Path.Combine(_cacheDirectory, $"{cacheKey}.png");

        if (File.Exists(cachedPath) && new FileInfo(cachedPath).Length > 100)
        {
            var ready = new MermaidCacheEntry(MermaidRenderState.Ready, cachedPath, null);
            _entries[cacheKey] = ready;
            return ready;
        }

        if (_entries.TryGetValue(cacheKey, out var existing) &&
            existing.State is MermaidRenderState.Rendering or MermaidRenderState.Ready or MermaidRenderState.Failed)
        {
            return existing;
        }

        var rendering = new MermaidCacheEntry(MermaidRenderState.Rendering, null, null);
        if (_entries.TryAdd(cacheKey, rendering))
        {
            _ = Task.Run(() => RenderAndCacheAsync(cacheKey, normalized, cachedPath, isDark, settings));
        }

        return _entries.GetValueOrDefault(cacheKey, rendering);
    }

    public async Task<MermaidCacheEntry> RenderAndCacheAsync(
        string mermaidCode,
        GlobalChatSettings settings,
        CancellationToken cancellationToken = default)
    {
        if (settings.MermaidRenderMode == MermaidRenderMode.Off)
        {
            return new MermaidCacheEntry(MermaidRenderState.NotRequested, null, null);
        }

        var normalized = NormalizeMermaid(mermaidCode);
        var isDark = _isDarkThemeDetector();
        var cacheKey = ComputeCacheKey(normalized, isDark, settings.MermaidRenderMode);
        var cachedPath = Path.Combine(_cacheDirectory, $"{cacheKey}.png");
        return await RenderAndCacheAsync(cacheKey, normalized, cachedPath, isDark, settings, cancellationToken).ConfigureAwait(false);
    }

    private async Task<MermaidCacheEntry> RenderAndCacheAsync(
        string cacheKey,
        string mermaidCode,
        string targetPath,
        bool isDark,
        GlobalChatSettings settings,
        CancellationToken cancellationToken = default)
    {
        try
        {
            if (File.Exists(targetPath) && new FileInfo(targetPath).Length > 100)
            {
                var hit = new MermaidCacheEntry(MermaidRenderState.Ready, targetPath, null);
                _entries[cacheKey] = hit;
                return hit;
            }

            byte[]? pngBytes = null;
            var mode = settings.MermaidRenderMode;

            if (mode is MermaidRenderMode.LocalOnly or MermaidRenderMode.LocalWithOnlineFallback &&
                _localRenderer is not null)
            {
                try
                {
                    pngBytes = await _localRenderer(mermaidCode, isDark, cancellationToken).ConfigureAwait(false);
                }
                catch
                {
                    pngBytes = null;
                }
            }

            if (pngBytes is null && mode is MermaidRenderMode.LocalWithOnlineFallback or MermaidRenderMode.OnlineOnly)
            {
                pngBytes = await TryRenderViaKrokiAsync(mermaidCode, settings, cancellationToken).ConfigureAwait(false)
                    ?? await TryRenderViaMermaidInkAsync(mermaidCode, isDark, settings, cancellationToken).ConfigureAwait(false);
            }

            if (pngBytes is { Length: > 100 } && IsPngHeader(pngBytes))
            {
                Directory.CreateDirectory(_cacheDirectory);
                var tempFile = targetPath + ".tmp";
                await File.WriteAllBytesAsync(tempFile, pngBytes, cancellationToken).ConfigureAwait(false);
                File.Move(tempFile, targetPath, overwrite: true);

                var ready = new MermaidCacheEntry(MermaidRenderState.Ready, targetPath, null);
                _entries[cacheKey] = ready;
                DiagramRendered?.Invoke();
                return ready;
            }

            var errMsg = mode == MermaidRenderMode.LocalOnly
                ? "离线渲染未返回有效图像（已严格拦截外网请求）"
                : "未能生成有效的 Mermaid PNG 图像";
            var failed = new MermaidCacheEntry(MermaidRenderState.Failed, null, errMsg);
            _entries[cacheKey] = failed;
            DiagramRendered?.Invoke();
            return failed;
        }
        catch (Exception ex)
        {
            var failed = new MermaidCacheEntry(MermaidRenderState.Failed, null, ex.Message);
            _entries[cacheKey] = failed;
            DiagramRendered?.Invoke();
            return failed;
        }
    }

    private async Task<byte[]?> TryRenderViaKrokiAsync(string mermaidCode, GlobalChatSettings settings, CancellationToken cancellationToken)
    {
        var client = GetHttpClient(settings);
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
    }

    private async Task<byte[]?> TryRenderViaMermaidInkAsync(
        string mermaidCode,
        bool isDark,
        GlobalChatSettings settings,
        CancellationToken cancellationToken)
    {
        var client = GetHttpClient(settings);
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromSeconds(12));

            var encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(mermaidCode))
                .Replace('+', '-')
                .Replace('/', '_')
                .TrimEnd('=');

            var themeParam = isDark ? "dark" : "default";
            var url = $"https://mermaid.ink/img/{encoded}?type=png&theme={themeParam}";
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
    }

    private HttpClient GetHttpClient(GlobalChatSettings settings) =>
        _httpClientFactory is not null
            ? _httpClientFactory(settings)
            : AiProviderBase.GetPooledHttpClient(settings);

    private static string NormalizeMermaid(string code) =>
        code.Replace("\r\n", "\n", StringComparison.Ordinal).Trim();

    private static string ComputeCacheKey(string text, bool isDark, MermaidRenderMode mode)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(text));
        var hash = Convert.ToHexString(bytes)[..24].ToLowerInvariant();
        var theme = isDark ? "dark" : "light";
        var scope = mode == MermaidRenderMode.OnlineOnly ? "net" : "loc";
        return $"{hash}_{theme}_{scope}";
    }

    private static bool IsPngHeader(byte[] bytes) =>
        bytes.Length >= 8 &&
        bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47;
}

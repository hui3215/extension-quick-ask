using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using ExtensionQuickAsk.Core.Localization;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Providers;
using ExtensionQuickAsk.Core.Rendering.Mermaid;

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
    string? ErrorMessage,
    string? LoadingPlaceholderFilePath = null);

public sealed class MermaidDiagramRenderer
{
    private const long FailedEntryRetryTtlMs = 30_000;

    private readonly string _cacheDirectory;
    private readonly Func<GlobalChatSettings, HttpClient>? _httpClientFactory;
    private readonly Func<string, bool, CancellationToken, Task<byte[]?>>? _localRenderer;
    private readonly NativeMermaidEngine? _nativeEngine;
    private readonly Func<bool> _isDarkThemeDetector;
    private readonly int _maxCachedFiles;
    private readonly long _maxCacheBytes;
    private readonly int _maxMemoryEntries;
    private readonly int _diskPruneInterval;
    private readonly ConcurrentDictionary<string, CacheSlot> _entries = new(StringComparer.Ordinal);
    private readonly Lock _pruneLock = new();
    private readonly Lock _placeholderLock = new();
    private long _accessSequence;
    private int _writesSincePrune;

    public MermaidDiagramRenderer(
        string? cacheDirectory = null,
        Func<GlobalChatSettings, HttpClient>? httpClientFactory = null,
        Func<string, bool, CancellationToken, Task<byte[]?>>? localRenderer = null,
        Func<bool>? isDarkThemeDetector = null,
        int maxCachedFiles = 200,
        long maxCacheBytes = 50L * 1024 * 1024,
        int maxMemoryEntries = 256,
        NativeMermaidEngine? nativeEngine = null)
    {
        _cacheDirectory = string.IsNullOrWhiteSpace(cacheDirectory)
            ? Path.Combine(Path.GetTempPath(), "ExtensionQuickAsk_MermaidCache")
            : cacheDirectory;
        _httpClientFactory = httpClientFactory;
        _localRenderer = localRenderer;
        _nativeEngine = nativeEngine;
        _isDarkThemeDetector = isDarkThemeDetector ?? (() => true);
        _maxCachedFiles = Math.Max(1, maxCachedFiles);
        _maxCacheBytes = Math.Max(1024, maxCacheBytes);
        _maxMemoryEntries = Math.Max(1, maxMemoryEntries);
        _diskPruneInterval = Math.Clamp(_maxCachedFiles / 8, 1, 16);
        Directory.CreateDirectory(_cacheDirectory);
    }

    public event Action? DiagramRendered;

    public string CacheDirectory => _cacheDirectory;

    public int MemoryEntryCount => _entries.Count;

    public MermaidCacheEntry GetOrQueueRender(string mermaidCode, GlobalChatSettings settings)
    {
        if (settings.MermaidRenderMode == MermaidRenderMode.Off)
        {
            return new MermaidCacheEntry(MermaidRenderState.NotRequested, null, null);
        }

        var normalized = NormalizeMermaid(mermaidCode);
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return new MermaidCacheEntry(MermaidRenderState.Failed, null, CoreStrings.MermaidEmptyContent);
        }

        var isDark = _isDarkThemeDetector();
        var cacheKey = ComputeCacheKey(normalized, isDark, settings);
        var cachedPath = Path.Combine(_cacheDirectory, $"{cacheKey}.png");

        if (IsValidCachedFile(cachedPath))
        {
            var ready = new MermaidCacheEntry(MermaidRenderState.Ready, cachedPath, null);
            SetMemoryEntry(cacheKey, ready);
            return ready;
        }

        if (_entries.TryGetValue(cacheKey, out var existingSlot))
        {
            var existing = existingSlot.Entry;
            if (existing.State == MermaidRenderState.Rendering)
            {
                var spinnerPath = GetOrCreateLoadingSpinnerPath(isDark);
                return string.Equals(existing.LoadingPlaceholderFilePath, spinnerPath, StringComparison.OrdinalIgnoreCase)
                    ? existing
                    : existing with { LoadingPlaceholderFilePath = spinnerPath };
            }

            if (existing.State == MermaidRenderState.Ready)
            {
                if (!string.IsNullOrWhiteSpace(existing.ImageFilePath) && IsValidCachedFile(existing.ImageFilePath))
                {
                    TouchMemoryEntry(cacheKey, existingSlot);
                    return existing;
                }

                // Cached file was pruned or deleted from disk; remove stale entry so we re-render
                _entries.TryRemove(cacheKey, out _);
            }
            else if (existing.State == MermaidRenderState.Failed)
            {
                if (Environment.TickCount64 - existingSlot.CreatedAtTickMs < FailedEntryRetryTtlMs)
                {
                    return existing;
                }

                // Allow retry after failure TTL expires (e.g., once WebView2 recovers from transient failure)
                _entries.TryRemove(cacheKey, out _);
            }
        }

        var rendering = new MermaidCacheEntry(
            MermaidRenderState.Rendering,
            null,
            null,
            GetOrCreateLoadingSpinnerPath(isDark));
        var renderingSlot = CreateSlot(rendering);
        if (_entries.TryAdd(cacheKey, renderingSlot))
        {
            PruneMemoryEntriesIfNeeded();
            _ = Task.Run(() => RenderAndCacheAsync(cacheKey, normalized, cachedPath, isDark, settings));
        }

        if (_entries.TryGetValue(cacheKey, out var current))
        {
            return current.Entry.State == MermaidRenderState.Rendering &&
                   string.IsNullOrWhiteSpace(current.Entry.LoadingPlaceholderFilePath)
                ? current.Entry with { LoadingPlaceholderFilePath = rendering.LoadingPlaceholderFilePath }
                : current.Entry;
        }

        return rendering;
    }

    public string? GetOrCreateLoadingSpinnerPath(bool? isDarkOverride = null)
    {
        var isDark = isDarkOverride ?? _isDarkThemeDetector();
        var themeToken = isDark ? "d" : "l";
        var size = ImagePlaceholderRenderer.DefaultMermaidSpinnerSize;
        var placeholderDir = Path.Combine(_cacheDirectory, "Placeholders");
        var targetPath = Path.Combine(placeholderDir, $"ph_mermaid_load_{size}_{themeToken}_v2.gif");

        if (File.Exists(targetPath))
        {
            return targetPath;
        }

        lock (_placeholderLock)
        {
            return ImagePlaceholderRenderer.EnsureLoadingSpinnerFile(targetPath, size, isDark)
                ? targetPath
                : null;
        }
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
        var cacheKey = ComputeCacheKey(normalized, isDark, settings);
        var cachedPath = Path.Combine(_cacheDirectory, $"{cacheKey}.png");
        return await RenderAndCacheAsync(cacheKey, normalized, cachedPath, isDark, settings, cancellationToken).ConfigureAwait(false);
    }

    public void PruneCacheNow()
    {
        PruneDiskCacheIfNeeded(protectPath: null);
        PruneMemoryEntriesIfNeeded();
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

            try
            {
                foreach (var file in Directory.EnumerateFiles(_cacheDirectory, "*.png"))
                {
                    TryDeleteFile(file);
                }

                foreach (var tmp in Directory.EnumerateFiles(_cacheDirectory, "*.tmp"))
                {
                    TryDeleteFile(tmp);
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
            if (IsValidCachedFile(targetPath))
            {
                var hit = new MermaidCacheEntry(MermaidRenderState.Ready, targetPath, null);
                SetMemoryEntry(cacheKey, hit);
                return hit;
            }

            byte[]? pngBytes = null;
            var mode = settings.MermaidRenderMode;
            string? nativeError = null;
            string? detectedType = null;

            if (mode is MermaidRenderMode.LocalOnly or MermaidRenderMode.LocalWithOnlineFallback)
            {
                if (_nativeEngine is not null && settings.EnableNativeMermaidEngine)
                {
                    try
                    {
                        var nativeResult = await _nativeEngine.RenderAsync(
                            mermaidCode,
                            isDark,
                            enableLenientMode: settings.EnableMermaidLenientMode,
                            dpiScale: 2.0f,
                            accentOverride: null,
                            cancellationToken).ConfigureAwait(false);
                        detectedType = nativeResult.DiagramType;
                        if (nativeResult.Success && nativeResult.PngBytes is not null)
                        {
                            pngBytes = nativeResult.PngBytes;
                        }
                        else
                        {
                            nativeError = nativeResult.ErrorMessage;
                        }
                    }
                    catch
                    {
                        pngBytes = null;
                    }
                }
                else if (_localRenderer is not null)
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
            }

            if (pngBytes is null && mode is MermaidRenderMode.LocalWithOnlineFallback or MermaidRenderMode.OnlineOnly)
            {
                if (mode == MermaidRenderMode.LocalWithOnlineFallback)
                {
                    _nativeEngine?.Telemetry?.RecordOnlineFallback(detectedType ?? "unknown");
                }

                pngBytes = await TryRenderViaKrokiAsync(mermaidCode, settings, cancellationToken).ConfigureAwait(false)
                    ?? await TryRenderViaMermaidInkAsync(mermaidCode, isDark, settings, cancellationToken).ConfigureAwait(false);
            }

            if (pngBytes is { Length: > 100 } && IsPngHeader(pngBytes))
            {
                Directory.CreateDirectory(_cacheDirectory);
                var tempFile = $"{targetPath}.{Guid.NewGuid():N}.tmp";
                try
                {
                    await File.WriteAllBytesAsync(tempFile, pngBytes, cancellationToken).ConfigureAwait(false);
                    File.Move(tempFile, targetPath, overwrite: true);
                }
                catch
                {
                    TryDeleteFile(tempFile);
                    throw;
                }

                var ready = new MermaidCacheEntry(MermaidRenderState.Ready, targetPath, null);
                SetMemoryEntry(cacheKey, ready);

                if (Interlocked.Increment(ref _writesSincePrune) % _diskPruneInterval == 0)
                {
                    PruneDiskCacheIfNeeded(protectPath: targetPath);
                }

                DiagramRendered?.Invoke();
                return ready;
            }

            var errMsg = !string.IsNullOrWhiteSpace(nativeError)
                ? nativeError
                : (mode == MermaidRenderMode.LocalOnly
                    ? CoreStrings.MermaidOfflineNoImage
                    : CoreStrings.MermaidInvalidPng);
            var failed = new MermaidCacheEntry(MermaidRenderState.Failed, null, errMsg);
            SetMemoryEntry(cacheKey, failed);
            DiagramRendered?.Invoke();
            return failed;
        }
        catch (Exception ex)
        {
            var failed = new MermaidCacheEntry(MermaidRenderState.Failed, null, ex.Message);
            SetMemoryEntry(cacheKey, failed);
            DiagramRendered?.Invoke();
            return failed;
        }
    }

    private CacheSlot CreateSlot(MermaidCacheEntry entry) =>
        new(entry, Interlocked.Increment(ref _accessSequence), Environment.TickCount64);

    private void SetMemoryEntry(string cacheKey, MermaidCacheEntry entry)
    {
        _entries[cacheKey] = CreateSlot(entry);
        PruneMemoryEntriesIfNeeded();
    }

    private void TouchMemoryEntry(string cacheKey, CacheSlot existing)
    {
        _entries[cacheKey] = existing with { LastAccessSeq = Interlocked.Increment(ref _accessSequence) };
    }

    private void PruneMemoryEntriesIfNeeded()
    {
        if (_entries.Count <= _maxMemoryEntries)
        {
            return;
        }

        lock (_pruneLock)
        {
            if (_entries.Count <= _maxMemoryEntries)
            {
                return;
            }

            var excess = _entries.Count - _maxMemoryEntries;
            var candidates = _entries
                .Where(static kv => kv.Value.Entry.State != MermaidRenderState.Rendering)
                .OrderBy(static kv => kv.Value.LastAccessSeq)
                .Take(excess)
                .Select(static kv => kv.Key)
                .ToList();

            foreach (var key in candidates)
            {
                _entries.TryRemove(key, out _);
            }
        }
    }

    private void PruneDiskCacheIfNeeded(string? protectPath)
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
                files = Directory.EnumerateFiles(_cacheDirectory, "*.png")
                    .Where(static p => !p.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
                    .Select(static p => new FileInfo(p))
                    .Where(static fi => fi.Exists)
                    .OrderByDescending(fi => !string.IsNullOrEmpty(protectPath) &&
                                             string.Equals(fi.FullName, protectPath, StringComparison.OrdinalIgnoreCase) ? 1 : 0)
                    .ThenByDescending(fi => GetEntryAccessSeq(fi.Name))
                    .ThenByDescending(static fi => fi.LastWriteTimeUtc)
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
                var fileLen = fi.Length;
                var isProtected = !string.IsNullOrEmpty(protectPath) &&
                                  string.Equals(fi.FullName, protectPath, StringComparison.OrdinalIgnoreCase);

                if (!isProtected && (i >= _maxCachedFiles || totalBytes + fileLen > _maxCacheBytes))
                {
                    var key = Path.GetFileNameWithoutExtension(fi.Name);
                    if (_entries.TryGetValue(key, out var slot) && slot.Entry.State == MermaidRenderState.Ready)
                    {
                        _entries.TryRemove(key, out _);
                    }

                    TryDeleteFile(fi.FullName);
                }
                else
                {
                    totalBytes += fileLen;
                }
            }
        }
    }

    private long GetEntryAccessSeq(string fileName)
    {
        var key = Path.GetFileNameWithoutExtension(fileName);
        return _entries.TryGetValue(key, out var slot) ? slot.LastAccessSeq : 0;
    }

    private static bool IsValidCachedFile(string path)
    {
        if (!File.Exists(path))
        {
            return false;
        }

        try
        {
            return new FileInfo(path).Length > 100;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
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

    private string ComputeCacheKey(string text, bool isDark, GlobalChatSettings settings)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(text));
        var hash = Convert.ToHexString(bytes)[..24].ToLowerInvariant();
        var themeSig = _nativeEngine is not null && settings.EnableNativeMermaidEngine
            ? MermaidFluentTheme.Resolve(isDark).ComputeThemeSignature()
            : (isDark ? "dark" : "light");
        var scope = settings.MermaidRenderMode == MermaidRenderMode.OnlineOnly ? "net" : "loc";
        var engineVer = _nativeEngine is not null && settings.EnableNativeMermaidEngine
            ? NativeMermaidEngine.EngineVersion
            : "ext";
        var lenientTag = settings.EnableMermaidLenientMode ? MermaidLenientRepairer.RuleSetVersion : "strict";
        return $"{hash}_{engineVer}_{themeSig}_{lenientTag}_{scope}";
    }

    private static bool IsPngHeader(byte[] bytes) =>
        bytes.Length >= 8 &&
        bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47;

    private sealed record CacheSlot(
        MermaidCacheEntry Entry,
        long LastAccessSeq,
        long CreatedAtTickMs);
}

using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using ExtensionQuickAsk.Core.Localization;
using ExtensionQuickAsk.Core.Utilities;

namespace ExtensionQuickAsk.Core.Services;

public enum RemoteImageLoadState
{
    NotRequested = 0,
    Loading = 1,
    Ready = 2,
    Failed = 3,
}

public sealed record RemoteImageRequest(
    string CleanUrl,
    string AltText,
    int? WidthHint,
    int? HeightHint,
    bool IsCompactContext,
    bool IsTinyOrBadge = false);

public sealed record RemoteImageResolution(
    RemoteImageLoadState State,
    string? LocalFilePath,
    string? PlaceholderFilePath,
    int PlaceholderLogicalWidth,
    int PlaceholderLogicalHeight,
    string? ErrorMessage);

public sealed record RemoteImagePathMetadata(
    string CleanRemoteUrl,
    RemoteImageLoadState State,
    string? CachedImagePath,
    string? ErrorMessage);

/// <summary>
/// Asynchronous background preloader and bounded SHA-256 disk cache for remote Markdown
/// <c>http(s)://</c> images. Emits Fluent 2 loading/error placeholder PNGs immediately so
/// slow remote images reserve stable space in Command Palette's <c>MarkdownContent</c>
/// and swap smoothly to cached local files once downloaded.
/// </summary>
public sealed class RemoteImageCacheService : IDisposable
{
    public const int MaxImageBytes = 16 * 1024 * 1024;
    private const int MaxConcurrentDownloads = 4;
    private const int DefaultTimeoutSeconds = 25;
    private const int MaxPlaceholderFiles = 160;
    private const int MaxRedirects = NetworkSafetyHelper.DefaultMaxRedirects;
    private static string RemoteLoadingDisabledMessage => CoreStrings.RemoteImageDisabled;
    private static string PrivateNetworkBlockedMessage => CoreStrings.RemoteImagePrivateBlocked;
    private const string ImageUserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36 ExtensionQuickAsk/0.4";

    private static readonly string[] CachedImageExtensions =
    [
        ".png", ".jpg", ".webp", ".gif", ".bmp", ".ico", ".svg", ".avif",
    ];

    private readonly string _remoteDirectory;
    private readonly string _placeholderDirectory;
    private readonly Func<bool> _isDarkThemeDetector;
    private readonly Func<string?>? _proxyUrlProvider;
    private readonly Func<bool>? _isRemoteLoadingEnabled;
    private readonly Func<string, CancellationToken, Task<IPAddress[]>>? _dnsResolver;
    private readonly HttpMessageHandler? _overrideHandler;
    private readonly int _maxCachedFiles;
    private readonly long _maxCacheBytes;
    private readonly int _timeoutSeconds;
    private readonly int _notifyDebounceMs;

    private readonly ConcurrentDictionary<string, RemoteCacheEntry> _entries = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, RemoteImagePathMetadata> _pathMetadata = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _downloadGate = new(MaxConcurrentDownloads, MaxConcurrentDownloads);
    private readonly CancellationTokenSource _disposeCts = new();
    private readonly Lock _httpLock = new();
    private readonly Lock _placeholderLock = new();
    private readonly Lock _pruneLock = new();
    private readonly Lock _notifyLock = new();

    private HttpClient? _sharedClient;
    private string? _sharedClientProxyKey;
    private int _writesSincePrune;
    private int _placeholderWritesSincePrune;
    private int _notifyPending;
    private volatile bool _allowRemoteImageLoading = true;
    private bool _disposed;

    public RemoteImageCacheService(
        string? cacheDirectory = null,
        Func<bool>? isDarkThemeDetector = null,
        Func<string?>? proxyUrlProvider = null,
        HttpMessageHandler? overrideHandler = null,
        int maxCachedFiles = 200,
        long maxCacheBytes = 150L * 1024 * 1024,
        int timeoutSeconds = DefaultTimeoutSeconds,
        int notifyDebounceMs = 120,
        Func<bool>? isRemoteLoadingEnabled = null,
        Func<string, CancellationToken, Task<IPAddress[]>>? dnsResolver = null)
    {
        var root = string.IsNullOrWhiteSpace(cacheDirectory)
            ? Path.Combine(Path.GetTempPath(), "ExtensionQuickAsk_ImageCache")
            : cacheDirectory;
        _remoteDirectory = Path.Combine(root, "Remote");
        _placeholderDirectory = Path.Combine(root, "Placeholders");
        _isDarkThemeDetector = isDarkThemeDetector ?? (() => true);
        _proxyUrlProvider = proxyUrlProvider;
        _isRemoteLoadingEnabled = isRemoteLoadingEnabled;
        _dnsResolver = dnsResolver;
        _overrideHandler = overrideHandler;
        _maxCachedFiles = Math.Max(16, maxCachedFiles);
        _maxCacheBytes = Math.Max(4L * 1024 * 1024, maxCacheBytes);
        _timeoutSeconds = Math.Clamp(timeoutSeconds, 2, 120);
        _notifyDebounceMs = Math.Clamp(notifyDebounceMs, 0, 2000);

        Directory.CreateDirectory(_remoteDirectory);
        Directory.CreateDirectory(_placeholderDirectory);
    }

    public event Action? ImageUpdated;

    public string CacheDirectory => _remoteDirectory;

    public string PlaceholderDirectory => _placeholderDirectory;

    /// <summary>
    /// Controls whether remote image downloads are permitted. When <c>false</c> (or when the
    /// constructor's <c>isRemoteLoadingEnabled</c> delegate returns <c>false</c>), remote fetches
    /// are skipped without issuing any network requests and a local placeholder is returned.
    /// </summary>
    public bool AllowRemoteImageLoading
    {
        get => _allowRemoteImageLoading;
        set => _allowRemoteImageLoading = value;
    }

    private bool IsRemoteLoadingAllowed() =>
        _allowRemoteImageLoading && (_isRemoteLoadingEnabled?.Invoke() ?? true);

    public RemoteImageResolution ResolveOrQueue(RemoteImageRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var cleanUrl = request.CleanUrl?.Trim() ?? string.Empty;
        if (!TryValidateRemoteHttpUri(cleanUrl, out var uri))
        {
            return new RemoteImageResolution(RemoteImageLoadState.NotRequested, null, null, 0, 0, null);
        }

        var urlHash = ComputeShortHash(cleanUrl, 24);
        var host = uri!.Host;
        var (errW, errH) = ImagePlaceholderRenderer.ResolveDimensions(
            request.WidthHint,
            request.HeightHint,
            request.IsCompactContext,
            cleanUrl);
        var spinnerSize = ImagePlaceholderRenderer.ResolveLoadingSpinnerSize(
            request.WidthHint,
            request.HeightHint,
            request.IsCompactContext,
            cleanUrl);

        if (!IsRemoteLoadingAllowed())
        {
            return BuildSkippedResolution(cleanUrl, urlHash, host, errW, errH, request.AltText, RemoteLoadingDisabledMessage);
        }

        if (NetworkSafetyHelper.IsPrivateOrLocalUri(uri))
        {
            return BuildSkippedResolution(cleanUrl, urlHash, host, errW, errH, request.AltText, PrivateNetworkBlockedMessage);
        }

        if (request.IsTinyOrBadge)
        {
            return new RemoteImageResolution(RemoteImageLoadState.NotRequested, null, null, 0, 0, null);
        }

        if (_entries.TryGetValue(cleanUrl, out var existing))
        {
            if (existing.State == RemoteImageLoadState.Ready &&
                !string.IsNullOrWhiteSpace(existing.LocalFilePath) &&
                File.Exists(existing.LocalFilePath))
            {
                RegisterPathMetadata(
                    existing.LocalFilePath,
                    new RemoteImagePathMetadata(cleanUrl, RemoteImageLoadState.Ready, existing.LocalFilePath, null));
                return new RemoteImageResolution(
                    RemoteImageLoadState.Ready,
                    existing.LocalFilePath,
                    null,
                    0,
                    0,
                    null);
            }

            if (existing.State == RemoteImageLoadState.Failed)
            {
                var errPath = GetOrCreatePlaceholderPath(
                    urlHash,
                    isError: true,
                    errW,
                    errH,
                    request.AltText,
                    host,
                    existing.ErrorMessage);
                if (!string.IsNullOrWhiteSpace(errPath))
                {
                    RegisterPathMetadata(
                        errPath,
                        new RemoteImagePathMetadata(cleanUrl, RemoteImageLoadState.Failed, null, existing.ErrorMessage));
                }

                return new RemoteImageResolution(
                    RemoteImageLoadState.Failed,
                    null,
                    errPath,
                    errW,
                    errH,
                    existing.ErrorMessage);
            }

            if (existing.State == RemoteImageLoadState.Loading)
            {
                var loadPath = GetOrCreatePlaceholderPath(
                    urlHash,
                    isError: false,
                    spinnerSize,
                    spinnerSize,
                    request.AltText,
                    host,
                    errorMessage: null);
                if (!string.IsNullOrWhiteSpace(loadPath))
                {
                    RegisterPathMetadata(
                        loadPath,
                        new RemoteImagePathMetadata(cleanUrl, RemoteImageLoadState.Loading, null, null));
                }

                return new RemoteImageResolution(
                    RemoteImageLoadState.Loading,
                    null,
                    loadPath,
                    spinnerSize,
                    spinnerSize,
                    null);
            }

            // Cached file was deleted from disk; remove stale entry so we re-fetch
            _entries.TryRemove(cleanUrl, out _);
        }

        // Check persistent disk cache across restarts (0ms hit)
        var diskHit = TryFindCachedFileOnDisk(urlHash);
        if (!string.IsNullOrWhiteSpace(diskHit))
        {
            var ready = new RemoteCacheEntry(RemoteImageLoadState.Ready, diskHit, null, Generation: 1);
            _entries[cleanUrl] = ready;
            RegisterPathMetadata(diskHit, new RemoteImagePathMetadata(cleanUrl, RemoteImageLoadState.Ready, diskHit, null));
            return new RemoteImageResolution(RemoteImageLoadState.Ready, diskHit, null, 0, 0, null);
        }

        // Start a single background download for this URL
        var loading = new RemoteCacheEntry(RemoteImageLoadState.Loading, null, null, Generation: 1);
        if (_entries.TryAdd(cleanUrl, loading) && !_disposed)
        {
            _ = Task.Run(() => DownloadAndCacheAsync(cleanUrl, urlHash, generation: 1));
        }

        var placeholderPath = GetOrCreatePlaceholderPath(
            urlHash,
            isError: false,
            spinnerSize,
            spinnerSize,
            request.AltText,
            host,
            errorMessage: null);
        if (!string.IsNullOrWhiteSpace(placeholderPath))
        {
            RegisterPathMetadata(
                placeholderPath,
                new RemoteImagePathMetadata(cleanUrl, RemoteImageLoadState.Loading, null, null));
        }

        return new RemoteImageResolution(
            RemoteImageLoadState.Loading,
            null,
            placeholderPath,
            spinnerSize,
            spinnerSize,
            null);
    }

    public bool Retry(string? cleanUrl)
    {
        if (_disposed || !IsRemoteLoadingAllowed() || string.IsNullOrWhiteSpace(cleanUrl))
        {
            return false;
        }

        var trimmed = cleanUrl.Trim();
        if (!TryValidateRemoteHttpUri(trimmed, out var uri) || NetworkSafetyHelper.IsPrivateOrLocalUri(uri))
        {
            return false;
        }

        var nextGen = _entries.TryGetValue(trimmed, out var prev) ? prev.Generation + 1 : 1;
        var urlHash = ComputeShortHash(trimmed, 24);
        _entries[trimmed] = new RemoteCacheEntry(RemoteImageLoadState.Loading, null, null, nextGen);

        _ = Task.Run(() => DownloadAndCacheAsync(trimmed, urlHash, nextGen));
        TriggerImageUpdated(immediate: true);
        return true;
    }

    public bool TryGetPathMetadata(string? localPath, out RemoteImagePathMetadata? metadata)
    {
        metadata = null;
        if (string.IsNullOrWhiteSpace(localPath))
        {
            return false;
        }

        if (_pathMetadata.TryGetValue(localPath, out metadata))
        {
            return true;
        }

        try
        {
            var full = Path.GetFullPath(localPath);
            if (_pathMetadata.TryGetValue(full, out metadata))
            {
                return true;
            }
        }
        catch (ArgumentException)
        {
        }
        catch (NotSupportedException)
        {
        }
        catch (PathTooLongException)
        {
        }

        return false;
    }

    public void ClearCache()
    {
        _entries.Clear();
        _pathMetadata.Clear();

        lock (_pruneLock)
        {
            DeleteDirectoryFiles(_remoteDirectory, "rem_*");
            DeleteDirectoryFiles(_placeholderDirectory, "ph_*");
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            _disposeCts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        lock (_httpLock)
        {
            _sharedClient?.Dispose();
            _sharedClient = null;
        }

        _disposeCts.Dispose();
        _downloadGate.Dispose();
    }

    private async Task DownloadAndCacheAsync(string cleanUrl, string urlHash, int generation)
    {
        var acquired = false;
        try
        {
            await _downloadGate.WaitAsync(_disposeCts.Token).ConfigureAwait(false);
            acquired = true;

            if (!IsCurrentGeneration(cleanUrl, generation))
            {
                return;
            }

            if (!IsRemoteLoadingAllowed())
            {
                _entries.TryRemove(cleanUrl, out _);
                return;
            }

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(_disposeCts.Token);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(_timeoutSeconds));

            var targetUri = new Uri(cleanUrl);
            var client = GetOrCreateHttpClient();
            var hasExplicitDns = _dnsResolver is not null;
            var hasProxy = _overrideHandler is null && !string.IsNullOrWhiteSpace(_proxyUrlProvider?.Invoke());
            var skipDnsLookup = !hasExplicitDns && (_overrideHandler is not null || hasProxy);

            using var resp = await NetworkSafetyHelper.SendWithSafeRedirectsAsync(
                client,
                targetUri,
                CreateImageRequest,
                validatePrivateNetwork: true,
                maxRedirects: MaxRedirects,
                dnsResolver: _dnsResolver,
                skipDnsLookup: skipDnsLookup,
                failClosedOnDnsError: hasExplicitDns,
                completionOption: HttpCompletionOption.ResponseHeadersRead,
                cancellationToken: timeoutCts.Token).ConfigureAwait(false);

            if (!resp.IsSuccessStatusCode)
            {
                MarkFailedIfCurrent(cleanUrl, generation, FormatHttpError(resp.StatusCode));
                return;
            }

            if (resp.Content.Headers.ContentLength is long contentLen && contentLen > MaxImageBytes)
            {
                MarkFailedIfCurrent(cleanUrl, generation, CoreStrings.RemoteImageTooLarge);
                return;
            }

            var bytes = await ReadBoundedBytesAsync(resp.Content, MaxImageBytes, timeoutCts.Token).ConfigureAwait(false);
            if (bytes is null)
            {
                MarkFailedIfCurrent(cleanUrl, generation, CoreStrings.RemoteImageTooLarge);
                return;
            }

            if (bytes.Length == 0)
            {
                MarkFailedIfCurrent(cleanUrl, generation, CoreStrings.RemoteImageEmpty);
                return;
            }

            var mediaType = resp.Content.Headers.ContentType?.MediaType;
            if (!TryDetectImageFormat(bytes, mediaType, out var extension, out var formatError))
            {
                MarkFailedIfCurrent(cleanUrl, generation, formatError ?? CoreStrings.RemoteImageUnrecognizedFormat);
                return;
            }

            Directory.CreateDirectory(_remoteDirectory);
            var targetPath = Path.Combine(_remoteDirectory, $"rem_{urlHash}{extension}");
            var tempPath = $"{targetPath}.{Guid.NewGuid():N}.tmp";
            try
            {
                await File.WriteAllBytesAsync(tempPath, bytes, timeoutCts.Token).ConfigureAwait(false);
                File.Move(tempPath, targetPath, overwrite: true);
            }
            catch
            {
                TryDeleteFile(tempPath);
                throw;
            }

            if (!IsCurrentGeneration(cleanUrl, generation))
            {
                return;
            }

            _entries[cleanUrl] = new RemoteCacheEntry(RemoteImageLoadState.Ready, targetPath, null, generation);
            RegisterPathMetadata(targetPath, new RemoteImagePathMetadata(cleanUrl, RemoteImageLoadState.Ready, targetPath, null));

            if (Interlocked.Increment(ref _writesSincePrune) % 16 == 0)
            {
                PruneRemoteCacheIfNeeded();
            }

            TriggerImageUpdated(immediate: false);
        }
        catch (NetworkSafetyException ex)
        {
            MarkFailedIfCurrent(cleanUrl, generation, ex.Message);
        }
        catch (OperationCanceledException) when (_disposed)
        {
            // Shutting down cleanly
        }
        catch (OperationCanceledException)
        {
            MarkFailedIfCurrent(cleanUrl, generation, CoreStrings.RemoteImageTimeout);
        }
        catch (HttpRequestException ex)
        {
            var msg = ex.StatusCode.HasValue
                ? FormatHttpError(ex.StatusCode.Value)
                : CoreStrings.RemoteImageNetworkFailed;
            MarkFailedIfCurrent(cleanUrl, generation, msg);
        }
        catch (Exception)
        {
            MarkFailedIfCurrent(cleanUrl, generation, CoreStrings.RemoteImageSaveFailed);
        }
        finally
        {
            if (acquired)
            {
                try
                {
                    _downloadGate.Release();
                }
                catch (ObjectDisposedException)
                {
                }
            }
        }
    }

    private void MarkFailedIfCurrent(string cleanUrl, int generation, string errorMessage)
    {
        if (!IsCurrentGeneration(cleanUrl, generation))
        {
            return;
        }

        _entries[cleanUrl] = new RemoteCacheEntry(RemoteImageLoadState.Failed, null, errorMessage, generation);
        TriggerImageUpdated(immediate: false);
    }

    private bool IsCurrentGeneration(string cleanUrl, int generation) =>
        !_disposed &&
        _entries.TryGetValue(cleanUrl, out var current) &&
        current.Generation == generation;

    private void TriggerImageUpdated(bool immediate)
    {
        if (_disposed)
        {
            return;
        }

        if (immediate || _notifyDebounceMs <= 0)
        {
            ImageUpdated?.Invoke();
            return;
        }

        if (Interlocked.CompareExchange(ref _notifyPending, 1, 0) != 0)
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(_notifyDebounceMs, _disposeCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                Interlocked.Exchange(ref _notifyPending, 0);
                return;
            }

            Interlocked.Exchange(ref _notifyPending, 0);
            if (!_disposed)
            {
                lock (_notifyLock)
                {
                    ImageUpdated?.Invoke();
                }
            }
        });
    }

    private HttpClient GetOrCreateHttpClient()
    {
        if (_overrideHandler is not null)
        {
            lock (_httpLock)
            {
                _sharedClient ??= new HttpClient(_overrideHandler, disposeHandler: false)
                {
                    Timeout = Timeout.InfiniteTimeSpan,
                };
                return _sharedClient;
            }
        }

        var proxyUrl = _proxyUrlProvider?.Invoke()?.Trim() ?? string.Empty;
        lock (_httpLock)
        {
            if (_sharedClient is not null && string.Equals(_sharedClientProxyKey, proxyUrl, StringComparison.Ordinal))
            {
                return _sharedClient;
            }

            var handler = NetworkSafetyHelper.CreateSafeHttpHandler(
                proxyUrl: proxyUrl,
                allowAutoRedirect: false,
                pooledConnectionLifetime: TimeSpan.FromMinutes(3),
                connectTimeout: TimeSpan.FromSeconds(15));

            var nextClient = new HttpClient(handler, disposeHandler: true)
            {
                Timeout = Timeout.InfiniteTimeSpan,
            };

            // Keep previous client alive briefly for any concurrent in-flight requests rather than aborting them
            _sharedClient = nextClient;
            _sharedClientProxyKey = proxyUrl;
            return _sharedClient;
        }
    }

    private RemoteImageResolution BuildSkippedResolution(
        string cleanUrl,
        string urlHash,
        string host,
        int phW,
        int phH,
        string altText,
        string reason)
    {
        var placeholderPath = GetOrCreatePlaceholderPath(
            urlHash,
            isError: true,
            phW,
            phH,
            altText,
            host,
            reason);
        if (!string.IsNullOrWhiteSpace(placeholderPath))
        {
            RegisterPathMetadata(
                placeholderPath,
                new RemoteImagePathMetadata(cleanUrl, RemoteImageLoadState.Failed, null, reason));
        }

        return new RemoteImageResolution(
            RemoteImageLoadState.Failed,
            null,
            placeholderPath,
            phW,
            phH,
            reason);
    }

    private static HttpRequestMessage CreateImageRequest(Uri targetUri)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, targetUri);
        req.Headers.TryAddWithoutValidation("User-Agent", ImageUserAgent);
        req.Headers.TryAddWithoutValidation(
            "Accept",
            "image/avif,image/webp,image/png,image/jpeg,image/gif,image/svg+xml,image/*;q=0.8,*/*;q=0.5");
        return req;
    }

    private string? GetOrCreatePlaceholderPath(
        string urlHash,
        bool isError,
        int logicalWidth,
        int logicalHeight,
        string? altText,
        string? host,
        string? errorMessage)
    {
        var isDark = _isDarkThemeDetector();
        var themeToken = isDark ? "d" : "l";

        if (!isError)
        {
            var spinnerSize = Math.Clamp(Math.Min(logicalWidth, logicalHeight), 48, 256);
            var spinnerFileName = string.Create(
                CultureInfo.InvariantCulture,
                $"ph_load_{urlHash[..12]}_{spinnerSize}x{spinnerSize}_{themeToken}_v2.gif");
            var spinnerTargetPath = Path.Combine(_placeholderDirectory, spinnerFileName);

            if (File.Exists(spinnerTargetPath))
            {
                return spinnerTargetPath;
            }

            lock (_placeholderLock)
            {
                if (File.Exists(spinnerTargetPath))
                {
                    return spinnerTargetPath;
                }

                if (ImagePlaceholderRenderer.EnsureLoadingSpinnerFile(spinnerTargetPath, spinnerSize, isDark))
                {
                    if (Interlocked.Increment(ref _placeholderWritesSincePrune) % 24 == 0)
                    {
                        PrunePlaceholdersIfNeeded();
                    }

                    return spinnerTargetPath;
                }

                return File.Exists(spinnerTargetPath) ? spinnerTargetPath : null;
            }
        }

        var captionSeed = $"{AppLocalization.CurrentLanguageTag}|{altText?.Trim() ?? string.Empty}|{host ?? string.Empty}|{errorMessage?.Trim() ?? string.Empty}";
        var captionHash = ComputeShortHash(captionSeed, 8);
        var fileName = string.Create(
            CultureInfo.InvariantCulture,
            $"ph_err_{urlHash[..12]}_{logicalWidth}x{logicalHeight}_{themeToken}_{captionHash}.png");
        var targetPath = Path.Combine(_placeholderDirectory, fileName);

        if (File.Exists(targetPath))
        {
            return targetPath;
        }

        lock (_placeholderLock)
        {
            if (File.Exists(targetPath))
            {
                return targetPath;
            }

            try
            {
                var pngBytes = ImagePlaceholderRenderer.RenderPng(
                    logicalWidth,
                    logicalHeight,
                    isDark,
                    isError: true,
                    altText,
                    host,
                    errorMessage);

                Directory.CreateDirectory(_placeholderDirectory);
                var tmp = $"{targetPath}.{Guid.NewGuid():N}.tmp";
                File.WriteAllBytes(tmp, pngBytes);
                File.Move(tmp, targetPath, overwrite: true);

                if (Interlocked.Increment(ref _placeholderWritesSincePrune) % 24 == 0)
                {
                    PrunePlaceholdersIfNeeded();
                }

                return targetPath;
            }
            catch
            {
                return File.Exists(targetPath) ? targetPath : null;
            }
        }
    }

    private string? TryFindCachedFileOnDisk(string urlHash)
    {
        var prefix = $"rem_{urlHash}";
        foreach (var ext in CachedImageExtensions)
        {
            var candidate = Path.Combine(_remoteDirectory, prefix + ext);
            if (!File.Exists(candidate))
            {
                continue;
            }

            try
            {
                if (new FileInfo(candidate).Length > 0)
                {
                    return candidate;
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        return null;
    }

    private void RegisterPathMetadata(string path, RemoteImagePathMetadata metadata)
    {
        _pathMetadata[path] = metadata;
        try
        {
            var full = Path.GetFullPath(path);
            if (!string.Equals(full, path, StringComparison.OrdinalIgnoreCase))
            {
                _pathMetadata[full] = metadata;
            }
        }
        catch (ArgumentException)
        {
        }
        catch (NotSupportedException)
        {
        }
        catch (PathTooLongException)
        {
        }
    }

    private void PruneRemoteCacheIfNeeded()
    {
        lock (_pruneLock)
        {
            if (!Directory.Exists(_remoteDirectory))
            {
                return;
            }

            List<FileInfo> files;
            try
            {
                files = Directory.EnumerateFiles(_remoteDirectory, "rem_*")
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
                    _pathMetadata.TryRemove(fi.FullName, out _);
                    TryDeleteFile(fi.FullName);
                }
            }
        }
    }

    private void PrunePlaceholdersIfNeeded()
    {
        lock (_pruneLock)
        {
            if (!Directory.Exists(_placeholderDirectory))
            {
                return;
            }

            List<FileInfo> files;
            try
            {
                files = Directory.EnumerateFiles(_placeholderDirectory, "ph_*")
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

            for (var i = MaxPlaceholderFiles; i < files.Count; i++)
            {
                _pathMetadata.TryRemove(files[i].FullName, out _);
                TryDeleteFile(files[i].FullName);
            }
        }
    }

    private static async Task<byte[]?> ReadBoundedBytesAsync(HttpContent content, int maxBytes, CancellationToken ct)
    {
        await using var stream = await content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var ms = new MemoryStream();
        var buffer = new byte[16 * 1024];
        var total = 0;

        while (true)
        {
            var read = await stream.ReadAsync(buffer, ct).ConfigureAwait(false);
            if (read <= 0)
            {
                break;
            }

            total += read;
            if (total > maxBytes)
            {
                return null;
            }

            ms.Write(buffer, 0, read);
        }

        return ms.ToArray();
    }

    private static bool TryDetectImageFormat(
        byte[] bytes,
        string? contentType,
        out string extension,
        out string? errorReason)
    {
        extension = string.Empty;
        errorReason = null;

        // 1. PNG
        if (bytes.Length >= 8 &&
            bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47 &&
            bytes[4] == 0x0D && bytes[5] == 0x0A && bytes[6] == 0x1A && bytes[7] == 0x0A)
        {
            extension = ".png";
            return true;
        }

        // 2. JPEG
        if (bytes.Length >= 3 &&
            bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
        {
            extension = ".jpg";
            return true;
        }

        // 3. GIF
        if (bytes.Length >= 6 &&
            bytes[0] == (byte)'G' && bytes[1] == (byte)'I' && bytes[2] == (byte)'F' &&
            bytes[3] == (byte)'8' && (bytes[4] == (byte)'7' || bytes[4] == (byte)'9') && bytes[5] == (byte)'a')
        {
            extension = ".gif";
            return true;
        }

        // 4. WebP (RIFF....WEBP)
        if (bytes.Length >= 12 &&
            bytes[0] == (byte)'R' && bytes[1] == (byte)'I' && bytes[2] == (byte)'F' && bytes[3] == (byte)'F' &&
            bytes[8] == (byte)'W' && bytes[9] == (byte)'E' && bytes[10] == (byte)'B' && bytes[11] == (byte)'P')
        {
            extension = ".webp";
            return true;
        }

        // 5. BMP
        if (bytes.Length >= 2 && bytes[0] == (byte)'B' && bytes[1] == (byte)'M')
        {
            extension = ".bmp";
            return true;
        }

        // 6. ICO / CUR
        if (bytes.Length >= 4 &&
            bytes[0] == 0x00 && bytes[1] == 0x00 && (bytes[2] == 0x01 || bytes[2] == 0x02) && bytes[3] == 0x00)
        {
            extension = ".ico";
            return true;
        }

        // 7. AVIF (ISO BMFF ftypavif / ftypavis)
        if (bytes.Length >= 12 &&
            bytes[4] == (byte)'f' && bytes[5] == (byte)'t' && bytes[6] == (byte)'y' && bytes[7] == (byte)'p' &&
            bytes[8] == (byte)'a' && bytes[9] == (byte)'v' && bytes[10] == (byte)'i' &&
            (bytes[11] == (byte)'f' || bytes[11] == (byte)'s'))
        {
            extension = ".avif";
            return true;
        }

        // 8. TIFF (commonly unsupported by inline Markdown renderers; provide clear hint)
        if (bytes.Length >= 4 &&
            ((bytes[0] == 0x49 && bytes[1] == 0x49 && bytes[2] == 0x2A && bytes[3] == 0x00) ||
             (bytes[0] == 0x4D && bytes[1] == 0x4D && bytes[2] == 0x00 && bytes[3] == 0x2A)))
        {
            errorReason = CoreStrings.RemoteImageUnsupportedTiff;
            return false;
        }

        // 9. SVG (check leading text safely without decoding huge binary blobs)
        var inspectLen = Math.Min(bytes.Length, 2048);
        var headText = Encoding.UTF8.GetString(bytes, 0, inspectLen).TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
        if (headText.StartsWith("<!DOCTYPE html", StringComparison.OrdinalIgnoreCase) ||
            headText.StartsWith("<html", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(contentType, "text/html", StringComparison.OrdinalIgnoreCase))
        {
            errorReason = CoreStrings.RemoteImageHtmlNotImage;
            return false;
        }

        if ((headText.StartsWith("<svg", StringComparison.OrdinalIgnoreCase) ||
             (headText.StartsWith("<?xml", StringComparison.OrdinalIgnoreCase) &&
              headText.Contains("<svg", StringComparison.OrdinalIgnoreCase))) &&
            !headText.Contains("<html", StringComparison.OrdinalIgnoreCase))
        {
            extension = ".svg";
            return true;
        }

        errorReason = CoreStrings.RemoteImageUnrecognizedFormat;
        return false;
    }

    private static string FormatHttpError(HttpStatusCode statusCode) =>
        CoreStrings.RemoteImageHttpError(statusCode);

    private static bool TryValidateRemoteHttpUri(string url, out Uri? uri)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out uri) &&
            (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            return true;
        }

        uri = null;
        return false;
    }

    private static string ComputeShortHash(string input, int hexLength)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexString(hash)[..hexLength].ToLowerInvariant();
    }

    private static void DeleteDirectoryFiles(string dir, string pattern)
    {
        if (!Directory.Exists(dir))
        {
            return;
        }

        try
        {
            foreach (var file in Directory.EnumerateFiles(dir, pattern))
            {
                TryDeleteFile(file);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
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

    private sealed record RemoteCacheEntry(
        RemoteImageLoadState State,
        string? LocalFilePath,
        string? ErrorMessage,
        int Generation);
}

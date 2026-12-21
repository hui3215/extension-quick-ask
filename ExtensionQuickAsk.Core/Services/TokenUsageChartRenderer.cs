using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using ExtensionQuickAsk.Core.Charts;
using ExtensionQuickAsk.Core.Localization;

namespace ExtensionQuickAsk.Core.Services;

public enum ChartRenderState
{
    NotRequested = 0,
    Rendering = 1,
    Ready = 2,
    Failed = 3,
}

public sealed record ChartCacheEntry(
    ChartRenderState State,
    string? ImageFilePath,
    string? ErrorMessage);

/// <summary>
/// Zero-WebView, in-process synchronous PNG cache renderer powered by <see cref="EChartCanvasControl"/>.
/// </summary>
public sealed class TokenUsageChartRenderer
{
    private const int MaxCachedFiles = 64;

    private readonly string _cacheDirectory;
    private readonly Func<bool> _isDarkThemeDetector;
    private readonly EChartCanvasControl _chartControl;
    private readonly ConcurrentDictionary<string, ChartCacheEntry> _entries = new(StringComparer.Ordinal);
    private readonly Lock _fileLock = new();

    public TokenUsageChartRenderer(
        string? cacheDirectory = null,
        Func<bool>? isDarkThemeDetector = null,
        EChartCanvasControl? chartControl = null)
    {
        _cacheDirectory = string.IsNullOrWhiteSpace(cacheDirectory)
            ? Path.Combine(Path.GetTempPath(), "ExtensionQuickAsk_ChartCache")
            : cacheDirectory;
        _isDarkThemeDetector = isDarkThemeDetector ?? (() => true);
        _chartControl = chartControl ?? new EChartCanvasControl();
        Directory.CreateDirectory(_cacheDirectory);
    }

    public string CacheDirectory => _cacheDirectory;

    public bool IsDarkTheme => _isDarkThemeDetector();

    public ChartCacheEntry RenderOrGetCached(
        string fingerprint,
        EChartOption option,
        int logicalWidth = 820,
        float dpiScale = 2.0f)
    {
        ArgumentNullException.ThrowIfNull(option);

        var isDark = _isDarkThemeDetector();
        var cacheKey = ComputeCacheKey(fingerprint, logicalWidth, dpiScale, isDark);
        var cachedPath = Path.Combine(_cacheDirectory, $"chart_canvas_{cacheKey}.png");

        if (_entries.TryGetValue(cacheKey, out var existing) &&
            existing.State == ChartRenderState.Ready &&
            !string.IsNullOrWhiteSpace(existing.ImageFilePath) &&
            File.Exists(existing.ImageFilePath))
        {
            return existing;
        }

        if (File.Exists(cachedPath) && new FileInfo(cachedPath).Length > 100)
        {
            var hit = new ChartCacheEntry(ChartRenderState.Ready, cachedPath, null);
            _entries[cacheKey] = hit;
            return hit;
        }

        try
        {
            var theme = EChartTheme.Resolve(isDark);
            var rendered = _chartControl.RenderToPng(option, theme, logicalWidth, dpiScale);
            if (rendered.PngBytes.Length > 100 && IsPngHeader(rendered.PngBytes))
            {
                lock (_fileLock)
                {
                    Directory.CreateDirectory(_cacheDirectory);
                    var tmp = cachedPath + ".tmp";
                    File.WriteAllBytes(tmp, rendered.PngBytes);
                    File.Move(tmp, cachedPath, overwrite: true);
                    PruneOldCacheFilesIfNeeded();
                }

                var ready = new ChartCacheEntry(ChartRenderState.Ready, cachedPath, null);
                _entries[cacheKey] = ready;
                return ready;
            }

            return new ChartCacheEntry(ChartRenderState.Failed, null, CoreStrings.ChartRenderInvalidPng);
        }
        catch (Exception ex)
        {
            return new ChartCacheEntry(ChartRenderState.Failed, null, ex.Message);
        }
    }

    public void ClearCache()
    {
        _entries.Clear();
    }

    private void PruneOldCacheFilesIfNeeded()
    {
        try
        {
            var files = new DirectoryInfo(_cacheDirectory).GetFiles("chart_*.png");
            if (files.Length <= MaxCachedFiles)
            {
                return;
            }

            foreach (var old in files.OrderByDescending(f => f.LastWriteTimeUtc).Skip(MaxCachedFiles))
            {
                try
                {
                    old.Delete();
                }
                catch
                {
                }
            }
        }
        catch
        {
        }
    }

    private static string ComputeCacheKey(string fingerprint, int width, float dpiScale, bool isDark)
    {
        var input = string.Create(
            CultureInfo.InvariantCulture,
            $"canvas_v1|{AppLocalization.CurrentLanguageTag}|{width}|{dpiScale:0.##}|{(isDark ? "d" : "l")}|{fingerprint}");
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexString(bytes)[..24].ToLowerInvariant();
    }

    private static bool IsPngHeader(byte[] bytes) =>
        bytes.Length >= 8 &&
        bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47;
}

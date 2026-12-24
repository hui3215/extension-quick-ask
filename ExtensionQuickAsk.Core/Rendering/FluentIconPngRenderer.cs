using System.Collections.Concurrent;
using ExtensionQuickAsk.Core.Charts;

namespace ExtensionQuickAsk.Core.Rendering;

/// <summary>
/// Renders and disk-caches crisp 2x HiDPI Fluent 2 monochrome glyph PNGs (Copy, Bulb, Chevron, Globe)
/// using <see cref="NativeDirect2DCanvas.DrawIconGlyph"/> for Adaptive Card <c>iconUrl</c> buttons
/// across Light and Dark themes (Spec §3.4, §4, §12.3, §12.4).
/// </summary>
public sealed class FluentIconPngRenderer
{
    private static readonly Dictionary<string, char> BuiltInGlyphs = new(StringComparer.OrdinalIgnoreCase)
    {
        ["copy"] = '\uE8C8',
        ["bulb"] = '\uE82F',
        ["chevron_down"] = '\uE70D',
        ["chevron_up"] = '\uE70E',
        ["globe"] = '\uE774',
    };

    private readonly string _cacheDirectory;
    private readonly Func<bool> _isDarkThemeDetector;
    private readonly ConcurrentDictionary<string, string> _uriCache = new(StringComparer.OrdinalIgnoreCase);

    public FluentIconPngRenderer(string cacheDirectory, Func<bool>? isDarkThemeDetector = null)
    {
        _cacheDirectory = cacheDirectory;
        _isDarkThemeDetector = isDarkThemeDetector ?? (() => true);
        Directory.CreateDirectory(_cacheDirectory);
    }

    public string? GetOrRenderIconUri(string iconName, int logicalSize = 16, float dpiScale = 2.0f)
    {
        if (string.IsNullOrWhiteSpace(iconName) || !BuiltInGlyphs.TryGetValue(iconName.Trim(), out var glyph))
        {
            return null;
        }

        var isDark = _isDarkThemeDetector();
        var themeTag = isDark ? "dark" : "light";
        var key = $"{iconName.Trim().ToLowerInvariant()}_{themeTag}_{logicalSize}";

        if (_uriCache.TryGetValue(key, out var cachedUri))
        {
            var localPath = new Uri(cachedUri).LocalPath;
            if (File.Exists(localPath))
            {
                return cachedUri;
            }
        }

        var filePath = Path.Combine(_cacheDirectory, $"fluent_icon_{key}.png");
        if (!File.Exists(filePath) || new FileInfo(filePath).Length < 40)
        {
            try
            {
                var fg = isDark ? ChartColor.FromHex("#D6DAE2") : ChartColor.FromHex("#42464D");
                using var canvas = DiagramCanvasFactory.CreateDiagramCanvas(logicalSize, logicalSize, dpiScale);
                canvas.Clear(ChartColor.Transparent);
                canvas.DrawIconGlyph(
                    glyph,
                    new ChartRect(0f, 0f, logicalSize, logicalSize),
                    fg,
                    fontSize: logicalSize * 0.85f);
                var png = canvas.EncodePng();
                Directory.CreateDirectory(_cacheDirectory);
                var tmp = $"{filePath}.{Guid.NewGuid():N}.tmp";
                File.WriteAllBytes(tmp, png);
                File.Move(tmp, filePath, overwrite: true);
            }
            catch
            {
                return null;
            }
        }

        var uri = new Uri(filePath, UriKind.Absolute).AbsoluteUri;
        _uriCache[key] = uri;
        return uri;
    }
}

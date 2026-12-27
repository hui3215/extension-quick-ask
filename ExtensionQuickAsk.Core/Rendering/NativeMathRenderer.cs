using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using CSharpMath.Rendering.BackEnd;
using CSharpMath.Rendering.FrontEnd;
using ExtensionQuickAsk.Core.Charts;
using Typography.OpenFont;
using IoPath = System.IO.Path;

namespace ExtensionQuickAsk.Core.Rendering;

public sealed record MathRenderResult(
    bool Success,
    bool UsedErrorFallback,
    byte[]? PngBytes,
    string? CachedFilePath,
    int LogicalWidth,
    int LogicalHeight,
    double ElapsedMs,
    string? ErrorMessage = null);

/// <summary>
/// M4 native LaTeX math typesetter powered by <c>CSharpMath.Rendering</c> drawing pure vector paths
/// onto <see cref="IDiagramCanvas"/> (Direct2D + DirectWrite + WIC) with zero SkiaSharp dependency
/// (Spec §6 &amp; §11.5 #27–#30).
/// </summary>
public sealed partial class NativeMathRenderer
{
    public const string EngineVersion = "m2";
    public const float DefaultDisplayFontSize = 18f;
    public const float DefaultInlineFontSize = 14f;
    public const int MaxLogicalWidth = 680;
    public const int MaxLogicalHeight = 640;

    private static readonly object CjkFontInitLock = new();
    private static readonly Lock CSharpMathTypesetLock = new();
    private static bool s_cjkFontInitialized;
    private static readonly List<Typeface> s_cjkFallbackTypefaces = [];

    private readonly string _cacheDirectory;
    private readonly Func<bool> _isDarkThemeDetector;
    private readonly ConcurrentDictionary<string, MathRenderResult> _memoryCache = new(StringComparer.Ordinal);
    private readonly Lock _fileLock = new();

    public NativeMathRenderer(
        string? cacheDirectory = null,
        Func<bool>? isDarkThemeDetector = null)
    {
        _cacheDirectory = string.IsNullOrWhiteSpace(cacheDirectory)
            ? IoPath.Combine(IoPath.GetTempPath(), "ExtensionQuickAsk_MathCache")
            : cacheDirectory;
        _isDarkThemeDetector = isDarkThemeDetector ?? (() => true);
        Directory.CreateDirectory(_cacheDirectory);
    }

    public string CacheDirectory => _cacheDirectory;

    public MathRenderResult RenderOrGetCached(
        string latex,
        bool isDisplayMode = true,
        float? fontSize = null,
        float dpiScale = 2.0f,
        bool? isDarkOverride = null)
    {
        var sw = Stopwatch.StartNew();
        var cleaned = (latex ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(cleaned))
        {
            return new MathRenderResult(false, false, null, null, 0, 0, sw.Elapsed.TotalMilliseconds, "Empty LaTeX");
        }

        var isDark = isDarkOverride ?? _isDarkThemeDetector();
        var effectiveFontSize = fontSize ?? (isDisplayMode ? DefaultDisplayFontSize : DefaultInlineFontSize);
        var cacheKey = ComputeCacheKey(cleaned, isDisplayMode, effectiveFontSize, dpiScale, isDark);
        var cachedPath = IoPath.Combine(_cacheDirectory, $"math_{cacheKey}.png");

        if (_memoryCache.TryGetValue(cacheKey, out var cached) &&
            cached.CachedFilePath is not null &&
            File.Exists(cached.CachedFilePath))
        {
            return cached with { ElapsedMs = sw.Elapsed.TotalMilliseconds };
        }

        if (File.Exists(cachedPath) && new FileInfo(cachedPath).Length > 80)
        {
            var diskHit = new MathRenderResult(
                Success: true,
                UsedErrorFallback: false,
                PngBytes: null,
                CachedFilePath: cachedPath,
                LogicalWidth: 0,
                LogicalHeight: 0,
                ElapsedMs: sw.Elapsed.TotalMilliseconds);
            _memoryCache[cacheKey] = diskHit;
            return diskHit;
        }

        var rendered = RenderToPng(cleaned, isDisplayMode, effectiveFontSize, dpiScale, isDark);
        if (rendered.PngBytes is { Length: > 80 })
        {
            lock (_fileLock)
            {
                Directory.CreateDirectory(_cacheDirectory);
                var tmp = $"{cachedPath}.{Guid.NewGuid():N}.tmp";
                File.WriteAllBytes(tmp, rendered.PngBytes);
                File.Move(tmp, cachedPath, overwrite: true);
            }

            var stored = rendered with { CachedFilePath = cachedPath, ElapsedMs = sw.Elapsed.TotalMilliseconds };
            _memoryCache[cacheKey] = stored;
            return stored;
        }

        return rendered with { ElapsedMs = sw.Elapsed.TotalMilliseconds };
    }

    public static MathRenderResult RenderToPng(
        string latex,
        bool isDisplayMode = true,
        float fontSize = DefaultDisplayFontSize,
        float dpiScale = 2.0f,
        bool isDark = true)
    {
        var sw = Stopwatch.StartNew();
        EnsureCjkFallbackFontsLoaded();

        var preprocessed = PreprocessKaTeXAliases(latex);
        var textColor = isDark ? ChartColor.FromHex("#F3F3F3") : ChartColor.FromHex("#1A1A1A");
        var errorColor = isDark ? ChartColor.FromHex("#FF99A4") : ChartColor.FromHex("#C42B1C");

        var painter = new Direct2DMathPainter
        {
            LaTeX = preprocessed,
            FontSize = Math.Clamp(fontSize, 10f, 36f),
            TextColor = textColor,
            ErrorColor = errorColor,
            DisplayErrorInline = false,
            LineStyle = isDisplayMode ? CSharpMath.Atom.LineStyle.Display : CSharpMath.Atom.LineStyle.Text,
        };

        var parseError = painter.ErrorMessage;
        if (!string.IsNullOrWhiteSpace(parseError))
        {
            // Spec §11.5 #28: KaTeX throwOnError: false — render graceful error-annotated formula PNG via DirectWrite
            return RenderErrorFallbackPng(latex, parseError, fontSize, dpiScale, isDark, textColor, errorColor, sw);
        }

        RectangleF measured;
        byte[] pngBytes;
        int logicalW;
        int logicalH;
        lock (CSharpMathTypesetLock)
        {
            // Typography.OpenFont.Tables.Cmap caches glyph lookups in an unsynchronized Dictionary<int, ushort>
            // on shared static Typeface instances, so concurrent Measure/Draw calls must be serialized.
            measured = painter.Measure();
            if (measured.Width <= 0.1f || measured.Height <= 0.1f)
            {
                return RenderErrorFallbackPng(latex, "Empty math layout", fontSize, dpiScale, isDark, textColor, errorColor, sw);
            }

            const float padX = 16f;
            const float padY = 12f;
            var rawW = measured.Width + (padX * 2f);
            var rawH = measured.Height + (padY * 2f);

            var scale = 1.0f;
            if (rawW > MaxLogicalWidth)
            {
                scale = Math.Min(scale, MaxLogicalWidth / rawW);
            }

            if (rawH > MaxLogicalHeight)
            {
                scale = Math.Min(scale, MaxLogicalHeight / rawH);
            }

            logicalW = Math.Max(32, (int)Math.Ceiling(rawW * scale));
            logicalH = Math.Max(28, (int)Math.Ceiling(rawH * scale));

            using var canvas = DiagramCanvasFactory.CreateDiagramCanvas(logicalW, logicalH, dpiScale);
            canvas.Clear(ChartColor.Transparent);

            canvas.Save();
            if (scale < 0.999f)
            {
                canvas.Scale(scale, scale);
            }

            // CSharpMath Measure() returns RectangleF where X/Y is top-left relative to baseline origin (0,0)
            // Draw(canvas, x, y) places the baseline origin at (x, y)
            var drawX = padX - measured.X;
            var drawY = padY - measured.Y;
            painter.Draw(canvas, drawX, drawY);
            canvas.Restore();

            pngBytes = canvas.EncodePng();
        }

        return new MathRenderResult(
            Success: true,
            UsedErrorFallback: false,
            PngBytes: pngBytes,
            CachedFilePath: null,
            LogicalWidth: logicalW,
            LogicalHeight: logicalH,
            ElapsedMs: sw.Elapsed.TotalMilliseconds);
    }

    public void ClearCache()
    {
        _memoryCache.Clear();
        lock (_fileLock)
        {
            if (!Directory.Exists(_cacheDirectory))
            {
                return;
            }

            try
            {
                foreach (var file in Directory.EnumerateFiles(_cacheDirectory, "math_*.png"))
                {
                    try
                    {
                        File.Delete(file);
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
    }

    /// <summary>
    /// Normalizes common KaTeX/LLM macros so CSharpMath 0.5.1 parses them with ≥ 95% coverage (Spec §11.5 #29).
    /// </summary>
    internal static string PreprocessKaTeXAliases(string latex)
    {
        var s = latex.Trim();

        // \operatorname{Foo} -> \mathrm{Foo}
        s = OperatorNameRegex().Replace(s, @"\mathrm{$1}");

        // \boldsymbol{X} -> \mathbf{X}
        s = BoldSymbolRegex().Replace(s, @"\mathbf{$1}");

        // \mathbb{R} -> \mathbf{R} if single char or preserve supported blackboard bold
        // Note: CSharpMath supports \mathbb{...}, keep it intact!

        // \iff -> \Longleftrightarrow, \implies -> \Longrightarrow
        s = s.Replace(@"\iff", @"\Longleftrightarrow", StringComparison.Ordinal)
             .Replace(@"\implies", @"\Longrightarrow", StringComparison.Ordinal)
             .Replace(@"\dots", @"\ldots", StringComparison.Ordinal)
             .Replace(@"\tfrac", @"\frac", StringComparison.Ordinal)
             .Replace(@"\dfrac", @"\frac", StringComparison.Ordinal)
             .Replace(@"\lvert", "|", StringComparison.Ordinal)
             .Replace(@"\rvert", "|", StringComparison.Ordinal)
             .Replace(@"\lVert", @"\|", StringComparison.Ordinal)
             .Replace(@"\rVert", @"\|", StringComparison.Ordinal);

        // \begin{aligned}...\end{aligned} -> \begin{align*}...\end{align*} (CSharpMath uses align / eqalign)
        s = s.Replace(@"\begin{aligned}", @"\begin{eqalign}", StringComparison.Ordinal)
             .Replace(@"\end{aligned}", @"\end{eqalign}", StringComparison.Ordinal);

        // \begin{cases}...\end{cases} -> \left\{\begin{matrix}...\end{matrix}\right. if CSharpMath lacks cases
        if (s.Contains(@"\begin{cases}", StringComparison.Ordinal))
        {
            s = CasesEnvRegex().Replace(s, m =>
            {
                var body = m.Groups[1].Value;
                return @"\left\{\begin{matrix}" + body + @"\end{matrix}\right.";
            });
        }

        // \underbrace{expr}_{sub} -> {{\underline{expr}} \atop \scriptstyle{sub}} (natively supported in CSharpMath)
        if (s.Contains(@"\underbrace", StringComparison.Ordinal))
        {
            s = RewriteUnderOverBrace(s, @"\underbrace", isUnder: true);
        }

        if (s.Contains(@"\overbrace", StringComparison.Ordinal))
        {
            s = RewriteUnderOverBrace(s, @"\overbrace", isUnder: false);
        }

        return s;
    }

    private static string RewriteUnderOverBrace(string input, string cmd, bool isUnder)
    {
        var idx = input.IndexOf(cmd, StringComparison.Ordinal);
        if (idx < 0)
        {
            return input;
        }

        var sb = new StringBuilder(input.Length + 48);
        var pos = 0;
        var scriptChar = isUnder ? '_' : '^';
        while (idx >= 0)
        {
            sb.Append(input, pos, idx - pos);
            var braceStart = input.IndexOf('{', idx + cmd.Length);
            if (braceStart < 0)
            {
                sb.Append(input, idx, input.Length - idx);
                return sb.ToString();
            }

            var braceEnd = FindMatchingBrace(input, braceStart);
            if (braceEnd < 0)
            {
                sb.Append(input, idx, input.Length - idx);
                return sb.ToString();
            }

            var inner = input[(braceStart + 1)..braceEnd];
            var nextPos = braceEnd + 1;
            var scan = nextPos;
            while (scan < input.Length && char.IsWhiteSpace(input[scan]))
            {
                scan++;
            }

            string? label = null;
            if (scan < input.Length && input[scan] == scriptChar)
            {
                var afterScript = scan + 1;
                while (afterScript < input.Length && char.IsWhiteSpace(input[afterScript]))
                {
                    afterScript++;
                }

                if (afterScript < input.Length && input[afterScript] == '{')
                {
                    var labelEnd = FindMatchingBrace(input, afterScript);
                    if (labelEnd > afterScript)
                    {
                        label = input[(afterScript + 1)..labelEnd];
                        nextPos = labelEnd + 1;
                    }
                }
                else if (afterScript < input.Length)
                {
                    label = input[afterScript].ToString();
                    nextPos = afterScript + 1;
                }
            }

            var barCmd = isUnder ? @"\underline" : @"\overline";
            if (!string.IsNullOrWhiteSpace(label))
            {
                if (isUnder)
                {
                    sb.Append("{{").Append(barCmd).Append('{').Append(inner).Append(@"}} \atop \scriptstyle{").Append(label).Append("}}");
                }
                else
                {
                    sb.Append(@"{\scriptstyle{").Append(label).Append(@"} \atop {").Append(barCmd).Append('{').Append(inner).Append("}}}");
                }
            }
            else
            {
                sb.Append(barCmd).Append('{').Append(inner).Append('}');
            }

            pos = nextPos;
            idx = input.IndexOf(cmd, pos, StringComparison.Ordinal);
        }

        sb.Append(input, pos, input.Length - pos);
        return sb.ToString();
    }

    private static int FindMatchingBrace(string s, int openIdx)
    {
        var depth = 0;
        for (var i = openIdx; i < s.Length; i++)
        {
            if (s[i] == '\\' && i + 1 < s.Length)
            {
                i++;
                continue;
            }

            if (s[i] == '{')
            {
                depth++;
            }
            else if (s[i] == '}')
            {
                depth--;
                if (depth == 0)
                {
                    return i;
                }
            }
        }

        return -1;
    }

    private static MathRenderResult RenderErrorFallbackPng(
        string rawLatex,
        string errorMsg,
        float fontSize,
        float dpiScale,
        bool isDark,
        ChartColor textColor,
        ChartColor errorColor,
        Stopwatch sw)
    {
        var displayFont = new ChartFont("Consolas", Math.Clamp(fontSize * 0.78f, 11f, 16f));
        var hintFont = new ChartFont("Segoe UI", 10.5f, Italic: true);
        var layoutOpts = new DiagramTextLayoutOptions(MaxWidth: MaxLogicalWidth - 32f, WordWrap: true);

        ChartSize bodySize;
        ChartSize errSize;
        using (var probe = DiagramCanvasFactory.CreateDiagramCanvas(MaxLogicalWidth, 64f, 1.0f))
        {
            bodySize = probe.MeasureTextLayout(rawLatex, displayFont, layoutOpts);
            errSize = probe.MeasureTextLayout(errorMsg, hintFont, layoutOpts);
        }

        var w = Math.Clamp((int)Math.Ceiling(Math.Max(bodySize.Width, errSize.Width) + 32f), 160, MaxLogicalWidth);
        var h = Math.Clamp((int)Math.Ceiling(bodySize.Height + errSize.Height + 34f), 56, MaxLogicalHeight);

        using var canvas = DiagramCanvasFactory.CreateDiagramCanvas(w, h, dpiScale);
        canvas.Clear(ChartColor.Transparent);

        var cardBg = isDark ? ChartColor.FromHex("#2A2224") : ChartColor.FromHex("#FFF5F5");
        var border = errorColor.WithOpacity(0.55f);
        canvas.FillRoundedRect(new ChartRect(1, 1, w - 2, h - 2), ChartCornerRadius.Uniform(6f), cardBg);
        canvas.StrokeRoundedRect(new ChartRect(1, 1, w - 2, h - 2), ChartCornerRadius.Uniform(6f), new ChartStrokeStyle(border, 1f));

        canvas.DrawTextLayout(rawLatex, new ChartRect(14, 10, w - 28, bodySize.Height + 6), displayFont, textColor, layoutOpts);
        canvas.DrawTextLayout(errorMsg, new ChartRect(14, 16 + bodySize.Height, w - 28, errSize.Height + 4), hintFont, errorColor, layoutOpts);

        return new MathRenderResult(
            Success: true,
            UsedErrorFallback: true,
            PngBytes: canvas.EncodePng(),
            CachedFilePath: null,
            LogicalWidth: w,
            LogicalHeight: h,
            ElapsedMs: sw.Elapsed.TotalMilliseconds,
            ErrorMessage: errorMsg);
    }

    private static void EnsureCjkFallbackFontsLoaded()
    {
        if (s_cjkFontInitialized)
        {
            return;
        }

        lock (CjkFontInitLock)
        {
            if (s_cjkFontInitialized)
            {
                return;
            }

            s_cjkFontInitialized = true;
            var fontsDir = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
            if (string.IsNullOrWhiteSpace(fontsDir) || !Directory.Exists(fontsDir))
            {
                return;
            }

            // Load Windows CJK TrueType font so CSharpMath resolves \text{中文} glyphs natively with exact metrics (Spec §11.5 #27)
            string[] candidates =
            [
                IoPath.Combine(fontsDir, "msyh.ttc"),
                IoPath.Combine(fontsDir, "simhei.ttf"),
                IoPath.Combine(fontsDir, "simsun.ttc"),
                IoPath.Combine(fontsDir, "segoeui.ttf"),
            ];

            var reader = new OpenFontReader();
            foreach (var path in candidates)
            {
                if (!File.Exists(path))
                {
                    continue;
                }

                try
                {
                    using var fs = File.OpenRead(path);
                    var tf = reader.Read(fs);
                    if (tf is not null)
                    {
                        // Register as SUPPLEMENT (after Latin Modern Math) so ASCII math, numbers,
                        // and OpenType MATH tall delimiters stay in Latin Modern Math while CJK falls back cleanly!
                        Fonts.GlobalTypefaces.AddSupplement(tf);
                        s_cjkFallbackTypefaces.Add(tf);
                        break;
                    }
                }
                catch
                {
                }
            }
        }
    }

    private static string ComputeCacheKey(string latex, bool isDisplay, float fontSize, float dpiScale, bool isDark)
    {
        var raw = $"{EngineVersion}|{(isDisplay ? "D" : "I")}|{fontSize:F1}|{dpiScale:F1}|{(isDark ? "dark" : "light")}|{latex}";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
        return Convert.ToHexString(hash)[..24].ToLowerInvariant();
    }

    [GeneratedRegex(@"\\operatorname\*?\{([^{}]+)\}", RegexOptions.CultureInvariant)]
    private static partial Regex OperatorNameRegex();

    [GeneratedRegex(@"\\boldsymbol\{([^{}]+)\}", RegexOptions.CultureInvariant)]
    private static partial Regex BoldSymbolRegex();

    [GeneratedRegex(@"\\begin\{cases\}([\s\S]*?)\\end\{cases\}", RegexOptions.CultureInvariant)]
    private static partial Regex CasesEnvRegex();

    /// <summary>
    /// Bridges CSharpMath's <see cref="MathPainter{TCanvas, TColor}"/> directly onto <see cref="IDiagramCanvas"/>
    /// (Direct2D + DirectWrite + WIC) with zero SkiaSharp dependency.
    /// </summary>
    private sealed class Direct2DMathPainter : MathPainter<IDiagramCanvas, ChartColor>
    {
        public override Color WrapColor(ChartColor color) => Color.FromArgb(color.A, color.R, color.G, color.B);

        public override ChartColor UnwrapColor(Color color) => new(color.A, color.R, color.G, color.B);

        public override ICanvas WrapCanvas(IDiagramCanvas canvas) => new Direct2DMathCanvasAdapter(canvas);
    }

    private sealed class Direct2DMathCanvasAdapter(IDiagramCanvas target) : ICanvas
    {
        public float Width => target.LogicalWidth;

        public float Height => target.LogicalHeight;

        public Color DefaultColor { get; set; } = Color.White;

        public Color? CurrentColor { get; set; }

        public PaintStyle CurrentStyle { get; set; } = PaintStyle.Fill;

        private ChartColor ResolveColor(Color? overrideColor = null)
        {
            var c = overrideColor ?? CurrentColor ?? DefaultColor;
            return new ChartColor(c.A, c.R, c.G, c.B);
        }

        public CSharpMath.Rendering.FrontEnd.Path StartNewPath() => new Direct2DMathPath(target, this);

        public void DrawLine(float x1, float y1, float x2, float y2, float lineThickness)
        {
            // CSharpMath implements \atop as a zero-thickness fraction rule; skip when thickness <= 0
            if (lineThickness <= 0f)
            {
                return;
            }

            target.DrawLine(
                new ChartPoint(x1, y1),
                new ChartPoint(x2, y2),
                new ChartStrokeStyle(ResolveColor(), Math.Max(0.5f, lineThickness)));
        }

        public void StrokeRect(float left, float top, float width, float height) =>
            target.StrokeRoundedRect(
                new ChartRect(left, top, width, height),
                ChartCornerRadius.Zero,
                new ChartStrokeStyle(ResolveColor(), 1f));

        public void FillRect(float left, float top, float width, float height) =>
            target.FillRoundedRect(
                new ChartRect(left, top, width, height),
                ChartCornerRadius.Zero,
                ResolveColor());

        public void Save() => target.Save();

        public void Translate(float dx, float dy) => target.Translate(dx, dy);

        public void Scale(float sx, float sy) => target.Scale(sx, sy);

        public void Restore() => target.Restore();

        internal void CommitPath(DiagramPath path, Color? foreground)
        {
            if (path.IsEmpty)
            {
                return;
            }

            var color = ResolveColor(foreground);
            if (CurrentStyle == PaintStyle.Stroke)
            {
                target.StrokePath(path, new DiagramStrokeStyle(color, 1f));
            }
            else
            {
                target.FillPath(path, color);
            }
        }
    }

    private sealed class Direct2DMathPath(IDiagramCanvas target, Direct2DMathCanvasAdapter adapter)
        : CSharpMath.Rendering.FrontEnd.Path
    {
        private readonly DiagramPath _path = new();
        private bool _disposed;

        public override Color? Foreground { get; set; }

        public override void MoveTo(float x0, float y0) => _path.MoveTo(x0, y0);

        public override void LineTo(float x1, float y1) => _path.LineTo(x1, y1);

        public override void Curve3(float x1, float y1, float x2, float y2) => _path.QuadTo(x1, y1, x2, y2);

        public override void Curve4(float x1, float y1, float x2, float y2, float x3, float y3) =>
            _path.CubicTo(x1, y1, x2, y2, x3, y3);

        public override void CloseContour() => _path.Close();

        public override void Dispose()
        {
            if (!_disposed)
            {
                _disposed = true;
                _ = target;
                adapter.CommitPath(_path, Foreground);
            }
        }
    }
}

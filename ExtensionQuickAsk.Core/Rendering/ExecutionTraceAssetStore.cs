using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using ExtensionQuickAsk.Core.Charts;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Services;

namespace ExtensionQuickAsk.Core.Rendering;

public enum TraceDotColor
{
    Purple = 0,
    Cyan = 1,
    Amber = 2,
    Emerald = 3,
    Blue = 4,
    Red = 5,
}

public enum TracePillVariant
{
    Amber = 0,
    Emerald = 1,
    Blue = 2,
    Purple = 3,
    Red = 4,
}

public enum TraceSpineIconKind
{
    Thinking = 0,
    WebSearch = 1,
    WarningTimeout = 2,
    Error = 3,
    WebFetchDone = 4,
    WebFetchRunning = 5,
    TodoCheck = 6,
    TodoList = 7,
    TodoEdit = 8,
    GenericTool = 9,
}

public enum TraceInlineBadgeVariant
{
    Purple = 0,
    Cyan = 1,
    Emerald = 2,
    Amber = 3,
    Slate = 4,
}

public sealed record TraceInlineBadge(
    string Text,
    TraceInlineBadgeVariant Variant);

public sealed record TracePillAsset(
    string Uri,
    int WidthDip,
    int HeightDip);

public sealed record TraceTextRun(
    string Text,
    ChartColor Color,
    bool Bold = false,
    bool Monospace = false,
    float FontSize = 12.0f);

public sealed record ExecutionTracePalette(
    bool IsDark,
    string HeaderHeightStrutUri,
    string RowHeightStrutUri,
    string HeaderSpinnerGifUri,
    string HeaderDoneCheckUri,
    string HeaderDoneCheckEnterGifUri,
    string HeaderDoneSparkleUri,
    string HeaderWarningUri,
    string HeaderErrorUri,
    string HeaderChevronUpUri,
    string HeaderChevronDownUri,
    string RowChevronUpUri,
    string RowChevronDownUri,
    string SparkleIconUri,
    string SparkleActiveGifUri,
    string SearchIconUri,
    string SearchIconEnterGifUri,
    string ClockIconUri,
    string ClockIconEnterGifUri,
    string ErrorIconUri,
    string ErrorIconEnterGifUri,
    string TodoDoneIconUri,
    string TodoDoneIconEnterGifUri,
    string TodoSearchIconUri,
    string TodoSearchIconEnterGifUri,
    string TodoEditIconUri,
    string TodoEditIconEnterGifUri,
    string ToolGenericIconUri,
    string ToolGenericIconEnterGifUri);

/// <summary>
/// Generates and disk-caches crisp transparent HiDPI micro-PNGs, unified timeline spine icon
/// sprites, official rasterized web search engine brand logos, inline semantic pill badges,
/// compact turn badges/footer action chips, looping active indicators, and smooth play-once
/// entrance/completion GIF89a animations calibrated for Command Palette's Adaptive Card 1.5 surface.
/// </summary>
public sealed class ExecutionTraceAssetStore
{
    public const int RailColumnWidthDip = 16;
    public const int RailRowHeightDip = 28;
    public const int HeaderHitHeightDip = 24;
    public const int HeaderLabelHeightDip = 18;
    public const int RowHitHeightDip = 26;
    public const int StaticPillHeightDip = 20;
    public const int RunningPillHeightDip = 20;
    public const int LabelHeightDip = 20;

    private const string AssetVersion = "trace_v5";
    private const int MaxCachedLabelFiles = 550;
    private const int LabelPruneTargetFiles = 400;

    private static readonly Lazy<ExecutionTraceAssetStore> SharedDefault = new(
        () => new ExecutionTraceAssetStore(
            Path.Combine(Path.GetTempPath(), "ExtensionQuickAsk_TraceAssets"),
            AppContext.BaseDirectory));

    private static readonly uint[] CrcTable = BuildCrcTable();

    private readonly string _rootDirectory;
    private readonly string _labelsDirectory;
    private readonly string _assetsBaseDirectory;
    private readonly ConcurrentDictionary<string, string> _uriCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, TracePillAsset> _pillCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock _writeLock = new();
    private int _labelWritesSincePrune;

    public ExecutionTraceAssetStore(string cacheDirectory, string? assetsBaseDirectory = null)
    {
        var baseDir = string.IsNullOrWhiteSpace(cacheDirectory)
            ? Path.Combine(Path.GetTempPath(), "ExtensionQuickAsk_TraceAssets")
            : cacheDirectory;
        _rootDirectory = Path.Combine(baseDir, AssetVersion);
        _labelsDirectory = Path.Combine(_rootDirectory, "labels");
        _assetsBaseDirectory = string.IsNullOrWhiteSpace(assetsBaseDirectory)
            ? AppContext.BaseDirectory
            : assetsBaseDirectory;
        Directory.CreateDirectory(_rootDirectory);
    }

    public static ExecutionTraceAssetStore Default => SharedDefault.Value;

    public string RootDirectory => _rootDirectory;

    public ExecutionTracePalette GetPalette(bool isDark)
    {
        var t = isDark ? "d" : "l";

        return new ExecutionTracePalette(
            IsDark: isDark,
            HeaderHeightStrutUri: GetOrCreatePng("strut_1x24", () => RenderTransparentPng(1, HeaderHitHeightDip)),
            RowHeightStrutUri: GetOrCreatePng("strut_1x26", () => RenderTransparentPng(1, RowHitHeightDip)),
            HeaderSpinnerGifUri: GetOrCreateGif($"hdr_spin_{t}", () => RenderHeaderSpinnerGif(isDark)),
            HeaderDoneCheckUri: GetOrCreatePng($"hdr_ok_{t}", () => RenderHeaderStatusIcon(isDark, HeaderIconKind.DoneCheck)),
            HeaderDoneCheckEnterGifUri: GetOrCreateGif($"hdr_ok_enter_{t}", () => RenderIconEntranceGif(RenderHeaderStatusIcon(isDark, HeaderIconKind.DoneCheck), isDark)),
            HeaderDoneSparkleUri: GetOrCreatePng($"hdr_sp_{t}", () => RenderHeaderStatusIcon(isDark, HeaderIconKind.DoneSparkle)),
            HeaderWarningUri: GetOrCreatePng($"hdr_warn_{t}", () => RenderHeaderStatusIcon(isDark, HeaderIconKind.Warning)),
            HeaderErrorUri: GetOrCreatePng($"hdr_err_{t}", () => RenderHeaderStatusIcon(isDark, HeaderIconKind.Error)),
            HeaderChevronUpUri: GetOrCreatePng($"hchev_u_{t}", () => RenderChevron(isDark, isHeader: true, isUp: true)),
            HeaderChevronDownUri: GetOrCreatePng($"hchev_d_{t}", () => RenderChevron(isDark, isHeader: true, isUp: false)),
            RowChevronUpUri: GetOrCreatePng($"rchev_u_{t}", () => RenderChevron(isDark, isHeader: false, isUp: true)),
            RowChevronDownUri: GetOrCreatePng($"rchev_d_{t}", () => RenderChevron(isDark, isHeader: false, isUp: false)),
            SparkleIconUri: GetOrCreatePng($"ico_sp_{t}", () => RenderSparkleIcon(isDark)),
            SparkleActiveGifUri: GetOrCreateGif($"ico_sp_anim_{t}", () => RenderSparkleActiveGif(isDark)),
            SearchIconUri: GetOrCreatePng($"ico_srch_{t}", () => RenderSearchIcon(isDark)),
            SearchIconEnterGifUri: GetOrCreateGif($"ico_srch_enter_{t}", () => RenderIconEntranceGif(RenderSearchIcon(isDark), isDark)),
            ClockIconUri: GetOrCreatePng($"ico_clk_{t}", () => RenderClockIcon(isDark)),
            ClockIconEnterGifUri: GetOrCreateGif($"ico_clk_enter_{t}", () => RenderIconEntranceGif(RenderClockIcon(isDark), isDark)),
            ErrorIconUri: GetOrCreatePng($"ico_err_{t}", () => RenderErrorIcon(isDark)),
            ErrorIconEnterGifUri: GetOrCreateGif($"ico_err_enter_{t}", () => RenderIconEntranceGif(RenderErrorIcon(isDark), isDark)),
            TodoDoneIconUri: GetOrCreatePng($"ico_todo_ok_{t}", () => RenderTodoIcon(isDark, TodoIconKind.Check)),
            TodoDoneIconEnterGifUri: GetOrCreateGif($"ico_todo_ok_enter_{t}", () => RenderIconEntranceGif(RenderTodoIcon(isDark, TodoIconKind.Check), isDark)),
            TodoSearchIconUri: GetOrCreatePng($"ico_todo_q_{t}", () => RenderTodoIcon(isDark, TodoIconKind.List)),
            TodoSearchIconEnterGifUri: GetOrCreateGif($"ico_todo_q_enter_{t}", () => RenderIconEntranceGif(RenderTodoIcon(isDark, TodoIconKind.List), isDark)),
            TodoEditIconUri: GetOrCreatePng($"ico_todo_ed_{t}", () => RenderTodoIcon(isDark, TodoIconKind.Edit)),
            TodoEditIconEnterGifUri: GetOrCreateGif($"ico_todo_ed_enter_{t}", () => RenderIconEntranceGif(RenderTodoIcon(isDark, TodoIconKind.Edit), isDark)),
            ToolGenericIconUri: GetOrCreatePng($"ico_tool_{t}", () => RenderTodoIcon(isDark, TodoIconKind.Wrench)),
            ToolGenericIconEnterGifUri: GetOrCreateGif($"ico_tool_enter_{t}", () => RenderIconEntranceGif(RenderTodoIcon(isDark, TodoIconKind.Wrench), isDark)));
    }

    /// <summary>
    /// Resolves the official rasterized brand logo for the web search platform (Bing, DuckDuckGo,
    /// Tavily, Brave, Serper/Google, Bocha, SearXNG). Falls back cleanly to the default magnifier
    /// icon when the platform is unknown, unresolved, or the SVG asset is unavailable.
    /// </summary>
    public string GetSearchEngineIconUri(
        string? engineId,
        string? engineName,
        bool isDark,
        bool animateEntrance = false)
    {
        var brandId = ExecutionTraceHelper.ResolveSearchEngineBrandId(engineId, engineName);
        if (!string.IsNullOrEmpty(brandId))
        {
            var relSvg = GetSearchEngineRelativeSvgPath(brandId, isDark);
            if (!string.IsNullOrEmpty(relSvg))
            {
                var fullSvgPath = Path.Combine(_assetsBaseDirectory, relSvg);
                if (File.Exists(fullSvgPath))
                {
                    var t = isDark ? "d" : "l";
                    var pngName = $"ico_eng_{brandId}_{t}";
                    var pngUri = TryGetOrCreatePng(pngName, () =>
                    {
                        try
                        {
                            var svgBytes = File.ReadAllBytes(fullSvgPath);
                            return BrandIconPngRenderer.RasterizeSvgBytesToPng(svgBytes, pixelSize: 48);
                        }
                        catch
                        {
                            return null;
                        }
                    });

                    if (pngUri is not null)
                    {
                        if (!animateEntrance)
                        {
                            return pngUri;
                        }

                        var localPng = new Uri(pngUri).LocalPath;
                        return GetOrCreateGif(
                            $"ico_eng_{brandId}_enter_{t}",
                            () => RenderIconEntranceGif(File.ReadAllBytes(localPng), isDark));
                    }
                }
            }
        }

        var pal = GetPalette(isDark);
        return animateEntrance ? pal.SearchIconEnterGifUri : pal.SearchIconUri;
    }

    public string GetTimelineDotUri(
        TraceDotColor color,
        bool hasTopRail,
        bool hasBottomRail,
        bool isActivePulse,
        bool isDark,
        bool animateEntrance = false,
        bool animateCompletion = false)
    {
        var t = isDark ? "d" : "l";
        var railTag = $"{(hasTopRail ? '1' : '0')}{(hasBottomRail ? '1' : '0')}";
        var colorTag = color.ToString().ToLowerInvariant();

        if (isActivePulse)
        {
            return GetOrCreateGif(
                $"dot_anim_{colorTag}_{railTag}_{t}",
                () => RenderAnimatedTimelineDotGif(color, hasTopRail, hasBottomRail, isDark));
        }

        if (animateEntrance)
        {
            return GetOrCreateGif(
                $"dot_enter_{colorTag}_{railTag}_{t}",
                () => RenderTimelineDotEntranceGif(color, hasTopRail, hasBottomRail, isDark, drawRail: true));
        }

        if (animateCompletion)
        {
            return GetOrCreateGif(
                $"dot_done_{colorTag}_{railTag}_{t}",
                () => RenderTimelineDotEntranceGif(color, hasTopRail, hasBottomRail, isDark, drawRail: false));
        }

        return GetOrCreatePng(
            $"dot_{colorTag}_{railTag}_{t}",
            () => RenderStaticTimelineDotPng(color, hasTopRail, hasBottomRail, isDark));
    }

    public string GetDomainMonogramUri(char letter, string? hostSeed, bool isDark, bool animateEntrance = false)
    {
        var upper = char.IsLetterOrDigit(letter) ? char.ToUpperInvariant(letter) : '?';
        var paletteIdx = ResolveMonogramPaletteIndex(upper, hostSeed);
        var t = isDark ? "d" : "l";
        var safeChar = upper == '?' ? "q" : upper.ToString().ToLowerInvariant();
        var staticUri = GetOrCreatePng(
            $"mono_{safeChar}_p{paletteIdx}_{t}",
            () => RenderDomainMonogramPng(upper, paletteIdx, isDark));

        if (!animateEntrance)
        {
            return staticUri;
        }

        return GetOrCreateGif(
            $"mono_{safeChar}_p{paletteIdx}_enter_{t}",
            () => RenderIconEntranceGif(File.ReadAllBytes(new Uri(staticUri).LocalPath), isDark));
    }

    public TracePillAsset GetStaticPill(string label, TracePillVariant variant, bool isDark, bool animateEntrance = false)
    {
        var cleanLabel = string.IsNullOrWhiteSpace(label) ? "OK" : label.Trim();
        var t = isDark ? "d" : "l";
        var v = variant.ToString().ToLowerInvariant();
        var animTag = animateEntrance ? "a" : "s";
        var cacheKey = $"sp_{animTag}_{v}_{t}_{cleanLabel}";

        if (_pillCache.TryGetValue(cacheKey, out var cached) && File.Exists(new Uri(cached.Uri).LocalPath))
        {
            return cached;
        }

        var widthDip = MeasurePillWidthDip(cleanLabel, includeSpinner: false);
        var hash = ShortHash($"sp_{v}_{t}_{cleanLabel}");
        var uri = animateEntrance
            ? GetOrCreateGif(
                $"pill_enter_{v}_{t}_{hash}",
                () => RenderPillEntranceGif(cleanLabel, variant, isDark, widthDip, StaticPillHeightDip))
            : GetOrCreatePng(
                $"pill_{v}_{t}_{hash}",
                () => RenderStaticPillPng(cleanLabel, variant, isDark, widthDip, StaticPillHeightDip));

        var asset = new TracePillAsset(uri, widthDip, StaticPillHeightDip);
        _pillCache[cacheKey] = asset;
        return asset;
    }

    public TracePillAsset GetRunningPill(string label, TracePillVariant variant, bool isDark)
    {
        var cleanLabel = string.IsNullOrWhiteSpace(label) ? "..." : label.Trim();
        var t = isDark ? "d" : "l";
        var v = variant.ToString().ToLowerInvariant();
        var cacheKey = $"rp_{v}_{t}_{cleanLabel}";

        if (_pillCache.TryGetValue(cacheKey, out var cached) && File.Exists(new Uri(cached.Uri).LocalPath))
        {
            return cached;
        }

        var widthDip = MeasurePillWidthDip(cleanLabel, includeSpinner: true);
        var hash = ShortHash(cacheKey);
        var uri = GetOrCreateGif(
            $"pill_anim_{v}_{t}_{hash}",
            () => RenderAnimatedRunningPillGif(cleanLabel, variant, isDark, widthDip, RunningPillHeightDip));

        var asset = new TracePillAsset(uri, widthDip, RunningPillHeightDip);
        _pillCache[cacheKey] = asset;
        return asset;
    }

    /// <summary>
    /// Renders a unified 16x28 DIP left-spine icon sprite (vertical 1px top/bottom rail with crisp
    /// cutout around a centered 14x14 DIP semantic icon or official web search engine brand logo),
    /// supporting looping active states and play-once 50fps entrance/completion animations.
    /// </summary>
    public string GetSpineIconUri(
        TraceSpineIconKind kind,
        bool hasTopRail,
        bool hasBottomRail,
        bool isDark,
        string? searchEngineId = null,
        string? searchEngineName = null,
        bool isActivePulse = false,
        bool animateEntrance = false,
        bool animateCompletion = false)
    {
        var t = isDark ? "d" : "l";
        var railTag = $"{(hasTopRail ? '1' : '0')}{(hasBottomRail ? '1' : '0')}";

        if (kind == TraceSpineIconKind.Thinking && isActivePulse)
        {
            return GetOrCreateGif(
                $"spn_think_anim_{railTag}_{t}",
                () => RenderSpineSparkleActiveGif(hasTopRail, hasBottomRail, isDark));
        }

        if (kind == TraceSpineIconKind.WebFetchRunning || (kind == TraceSpineIconKind.WebFetchDone && isActivePulse))
        {
            return GetOrCreateGif(
                $"spn_web_run_{railTag}_{t}",
                () => RenderAnimatedTimelineDotGif(TraceDotColor.Blue, hasTopRail, hasBottomRail, isDark));
        }

        if (kind == TraceSpineIconKind.WebSearch)
        {
            var brandId = ExecutionTraceHelper.ResolveSearchEngineBrandId(searchEngineId, searchEngineName);
            if (!string.IsNullOrEmpty(brandId))
            {
                var relSvg = GetSearchEngineRelativeSvgPath(brandId, isDark);
                if (!string.IsNullOrEmpty(relSvg))
                {
                    var fullSvgPath = Path.Combine(_assetsBaseDirectory, relSvg);
                    if (File.Exists(fullSvgPath))
                    {
                        var staticSpine = TryGetOrCreatePng($"spn_eng_{brandId}_{railTag}_{t}", () =>
                        {
                            try
                            {
                                var svgBytes = File.ReadAllBytes(fullSvgPath);
                                var iconPng = BrandIconPngRenderer.RasterizeSvgBytesToPng(svgBytes, pixelSize: 42);
                                return iconPng is { Length: > 40 }
                                    ? CompositeIconOnSpinePng(iconPng, hasTopRail, hasBottomRail, isDark)
                                    : null;
                            }
                            catch
                            {
                                return null;
                            }
                        });

                        if (staticSpine is not null)
                        {
                            if (!animateEntrance && !animateCompletion)
                            {
                                return staticSpine;
                            }

                            var animTag = animateEntrance ? "enter" : "done";
                            return GetOrCreateGif(
                                $"spn_eng_{brandId}_{animTag}_{railTag}_{t}",
                                () =>
                                {
                                    var svgBytes = File.ReadAllBytes(fullSvgPath);
                                    var iconPng = BrandIconPngRenderer.RasterizeSvgBytesToPng(svgBytes, pixelSize: 42)
                                        ?? RenderSearchIcon(isDark);
                                    return RenderSpineIconAnimatedGif(
                                        iconPng,
                                        hasTopRail,
                                        hasBottomRail,
                                        GetDotRgb(TraceDotColor.Cyan, isDark),
                                        isDark,
                                        isCompletionRipple: !animateEntrance);
                                });
                        }
                    }
                }
            }
        }

        var (keyPrefix, dotColor) = kind switch
        {
            TraceSpineIconKind.Thinking => ("spn_think", TraceDotColor.Purple),
            TraceSpineIconKind.WebSearch => ("spn_srch", TraceDotColor.Cyan),
            TraceSpineIconKind.WarningTimeout => ("spn_warn", TraceDotColor.Amber),
            TraceSpineIconKind.Error => ("spn_err", TraceDotColor.Red),
            TraceSpineIconKind.WebFetchDone => ("spn_web", TraceDotColor.Emerald),
            TraceSpineIconKind.TodoCheck => ("spn_tdok", TraceDotColor.Emerald),
            TraceSpineIconKind.TodoList => ("spn_tdls", TraceDotColor.Blue),
            TraceSpineIconKind.TodoEdit => ("spn_tded", TraceDotColor.Purple),
            _ => ("spn_tool", TraceDotColor.Emerald),
        };

        byte[] RenderRawIcon() => kind switch
        {
            TraceSpineIconKind.Thinking => RenderSparkleIcon(isDark),
            TraceSpineIconKind.WebSearch => RenderSearchIcon(isDark),
            TraceSpineIconKind.WarningTimeout => RenderWarningCircleIcon(isDark),
            TraceSpineIconKind.Error => RenderErrorIcon(isDark),
            TraceSpineIconKind.WebFetchDone => RenderGlobeIcon(isDark),
            TraceSpineIconKind.TodoCheck => RenderTodoIcon(isDark, TodoIconKind.Check),
            TraceSpineIconKind.TodoList => RenderTodoIcon(isDark, TodoIconKind.List),
            TraceSpineIconKind.TodoEdit => RenderTodoIcon(isDark, TodoIconKind.Edit),
            _ => RenderTodoIcon(isDark, TodoIconKind.Wrench),
        };

        if (animateEntrance)
        {
            return GetOrCreateGif(
                $"{keyPrefix}_enter_{railTag}_{t}",
                () => RenderSpineIconAnimatedGif(
                    RenderRawIcon(),
                    hasTopRail,
                    hasBottomRail,
                    GetDotRgb(dotColor, isDark),
                    isDark,
                    isCompletionRipple: false));
        }

        if (animateCompletion)
        {
            return GetOrCreateGif(
                $"{keyPrefix}_done_{railTag}_{t}",
                () => RenderSpineIconAnimatedGif(
                    RenderRawIcon(),
                    hasTopRail,
                    hasBottomRail,
                    GetDotRgb(dotColor, isDark),
                    isDark,
                    isCompletionRipple: true));
        }

        return GetOrCreatePng(
            $"{keyPrefix}_{railTag}_{t}",
            () => CompositeIconOnSpinePng(RenderRawIcon(), hasTopRail, hasBottomRail, isDark));
    }

    /// <summary>
    /// Renders a compact rounded turn-index pill badge (<c>#1</c>, <c>#2</c>, ...) at 3x HiDPI
    /// for the compact User Prompt Bar.
    /// </summary>
    public TracePillAsset GetTurnIndexBadge(int turnIndex, bool isDark)
    {
        var label = $"#{Math.Max(1, turnIndex)}";
        var t = isDark ? "d" : "l";
        var cacheKey = $"turnidx_{t}_{label}";
        if (_pillCache.TryGetValue(cacheKey, out var cached) && File.Exists(new Uri(cached.Uri).LocalPath))
        {
            return cached;
        }

        const int heightDip = 20;
        var widthDip = MeasureTurnIndexBadgeWidthDip(label);
        var uri = GetOrCreatePng(
            $"turnidx_{Math.Max(1, turnIndex)}_{t}",
            () => RenderTurnIndexBadgePng(label, isDark, widthDip, heightDip));
        var asset = new TracePillAsset(uri, widthDip, heightDip);
        _pillCache[cacheKey] = asset;
        return asset;
    }

    /// <summary>
    /// Renders a single-line multi-run transparent 3x HiDPI DirectWrite label PNG (with an optional
    /// crisp rounded inline semantic pill badge on the left) so clickable header &amp; timeline rows
    /// pass 100% of pointer hover and click events straight through to the parent
    /// <c>Container.selectAction</c> without WinUI 3 <c>RichTextBlock</c> click-swallowing or
    /// forced <c>Hyperlink</c> underlines.
    /// </summary>
    public TracePillAsset GetTextLineAsset(
        IReadOnlyList<TraceTextRun> runs,
        bool isDark,
        int maxWidthDip = 480,
        int heightDip = LabelHeightDip,
        TraceInlineBadge? leadingBadge = null)
    {
        ArgumentNullException.ThrowIfNull(runs);
        var safeMaxW = Math.Clamp(maxWidthDip, 32, 720);
        var safeH = Math.Clamp(heightDip, 16, 36);

        var keySb = new StringBuilder(144);
        keySb.Append(isDark ? 'd' : 'l').Append('|').Append(safeMaxW).Append('|').Append(safeH);
        if (leadingBadge is not null && !string.IsNullOrWhiteSpace(leadingBadge.Text))
        {
            keySb.Append("|B:").Append((int)leadingBadge.Variant).Append(':').Append(leadingBadge.Text);
        }

        for (var i = 0; i < runs.Count; i++)
        {
            var r = runs[i];
            keySb.Append('|')
                .Append(r.Color.R).Append(',').Append(r.Color.G).Append(',').Append(r.Color.B).Append(',').Append(r.Color.A)
                .Append(r.Bold ? 'B' : 'n')
                .Append(r.Monospace ? 'M' : 'u')
                .Append((int)MathF.Round(r.FontSize * 10f))
                .Append(':')
                .Append(r.Text);
        }

        var cacheKey = keySb.ToString();
        if (_pillCache.TryGetValue(cacheKey, out var cached) && File.Exists(new Uri(cached.Uri).LocalPath))
        {
            return cached;
        }

        var badgeWidthDip = 0f;
        const float badgeGapDip = 7.0f;
        var hasBadge = leadingBadge is not null && !string.IsNullOrWhiteSpace(leadingBadge.Text);
        if (hasBadge)
        {
            badgeWidthDip = MeasureInlineBadgeWidthDip(leadingBadge!.Text);
        }

        var reservedPrefix = hasBadge ? badgeWidthDip + badgeGapDip : 0f;
        var textMaxWidth = Math.Max(20, safeMaxW - (int)MathF.Ceiling(reservedPrefix));
        var (fittedRuns, textWidthDip) = FitTextLineRuns(runs, textMaxWidth);
        var totalWidthDip = Math.Clamp((int)MathF.Ceiling(reservedPrefix) + textWidthDip, 16, safeMaxW);
        var hash = ShortHash(cacheKey);
        var t = isDark ? "d" : "l";
        var filePath = Path.Combine(_labelsDirectory, $"lbl_{t}_{totalWidthDip}x{safeH}_{hash}.png");

        if (!File.Exists(filePath) || new FileInfo(filePath).Length < 40)
        {
            lock (_writeLock)
            {
                if (!File.Exists(filePath) || new FileInfo(filePath).Length < 40)
                {
                    Directory.CreateDirectory(_labelsDirectory);
                    var bytes = RenderTextLinePng(
                        fittedRuns,
                        totalWidthDip,
                        safeH,
                        isDark,
                        hasBadge ? leadingBadge : null,
                        badgeWidthDip,
                        badgeGapDip);
                    var tmp = $"{filePath}.{Guid.NewGuid():N}.tmp";
                    File.WriteAllBytes(tmp, bytes);
                    File.Move(tmp, filePath, overwrite: true);

                    if (++_labelWritesSincePrune >= 50)
                    {
                        _labelWritesSincePrune = 0;
                        PruneOldLabelFilesLocked();
                    }
                }
            }
        }

        var asset = new TracePillAsset(new Uri(filePath, UriKind.Absolute).AbsoluteUri, totalWidthDip, safeH);
        _pillCache[cacheKey] = asset;
        return asset;
    }

    private void PruneOldLabelFilesLocked()
    {
        try
        {
            if (!Directory.Exists(_labelsDirectory))
            {
                return;
            }

            var files = new DirectoryInfo(_labelsDirectory).GetFiles("lbl_*.png");
            if (files.Length <= MaxCachedLabelFiles)
            {
                return;
            }

            Array.Sort(files, static (a, b) => a.LastWriteTimeUtc.CompareTo(b.LastWriteTimeUtc));
            var toDelete = files.Length - LabelPruneTargetFiles;
            for (var i = 0; i < toDelete; i++)
            {
                try
                {
                    files[i].Delete();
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

    private static (List<(TraceTextRun Run, ChartFont Font, float Width)> Fitted, int TotalWidthDip) FitTextLineRuns(
        IReadOnlyList<TraceTextRun> runs,
        int maxWidthDip)
    {
        var result = new List<(TraceTextRun Run, ChartFont Font, float Width)>(runs.Count);
        const float horizontalPad = 2f;
        var budget = Math.Max(16f, maxWidthDip - horizontalPad);
        var used = 0f;

        using var measurer = DiagramCanvasFactory.CreateDiagramCanvas(maxWidthDip + 64, 32, dpiScale: 1.0f);
        for (var i = 0; i < runs.Count; i++)
        {
            var run = runs[i];
            if (string.IsNullOrEmpty(run.Text))
            {
                continue;
            }

            var font = CreateRunFont(run);
            var remaining = budget - used;
            if (remaining <= 6f)
            {
                break;
            }

            var w = measurer.MeasureText(run.Text, font).Width;
            if (w <= remaining)
            {
                result.Add((run, font, w));
                used += w;
                continue;
            }

            // Binary-search largest clean prefix + "…" that fits within remaining DIP budget
            var ellipsisW = measurer.MeasureText("…", font).Width;
            var target = remaining - ellipsisW;
            if (target <= 4f)
            {
                if (result.Count == 0)
                {
                    result.Add((run with { Text = "…" }, font, ellipsisW));
                    used += ellipsisW;
                }

                break;
            }

            var lo = 0;
            var hi = run.Text.Length;
            while (lo < hi)
            {
                var mid = (lo + hi + 1) / 2;
                var candidate = run.Text[..mid];
                if (measurer.MeasureText(candidate, font).Width <= target)
                {
                    lo = mid;
                }
                else
                {
                    hi = mid - 1;
                }
            }

            var trimmed = lo > 0 ? run.Text[..lo].TrimEnd() + "…" : "…";
            var trimmedW = measurer.MeasureText(trimmed, font).Width;
            result.Add((run with { Text = trimmed }, font, trimmedW));
            used += trimmedW;
            break;
        }

        var totalWidthDip = Math.Clamp((int)Math.Ceiling(used + horizontalPad), 16, maxWidthDip);
        return (result, totalWidthDip);
    }

    private static byte[] RenderTextLinePng(
        List<(TraceTextRun Run, ChartFont Font, float Width)> fittedRuns,
        int widthDip,
        int heightDip,
        bool isDark,
        TraceInlineBadge? leadingBadge,
        float badgeWidthDip,
        float badgeGapDip)
    {
        using var canvas = DiagramCanvasFactory.CreateDiagramCanvas(widthDip, heightDip, dpiScale: 3.0f);
        canvas.Clear(ChartColor.Transparent);

        var curX = 0.5f;
        var midY = heightDip * 0.5f;

        if (leadingBadge is not null && badgeWidthDip > 0f)
        {
            var (fill, border, text) = GetInlineBadgeColors(leadingBadge.Variant, isDark);
            const float badgeH = 17.4f;
            var badgeY = (heightDip - badgeH) * 0.5f;
            var badgeRect = new ChartRect(curX, badgeY, badgeWidthDip, badgeH);
            var radius = ChartCornerRadius.Uniform(4.0f);
            canvas.FillRoundedRect(badgeRect, radius, fill);
            canvas.StrokeRoundedRect(badgeRect, radius, new ChartStrokeStyle(border, 0.95f));

            var badgeFont = new ChartFont(NativeDirect2DCanvas.ResolvedUiFontFamily, Size: 10.6f, Bold: false);
            canvas.DrawText(
                leadingBadge.Text.Trim(),
                curX + (badgeWidthDip * 0.5f),
                midY + 0.1f,
                badgeFont,
                text,
                ChartTextAlign.Center,
                ChartVerticalAlign.Middle);

            curX += badgeWidthDip + badgeGapDip;
        }

        for (var i = 0; i < fittedRuns.Count; i++)
        {
            var (run, font, width) = fittedRuns[i];
            canvas.DrawText(
                run.Text,
                curX,
                midY,
                font,
                run.Color,
                ChartTextAlign.Left,
                ChartVerticalAlign.Middle);
            curX += width;
        }

        return canvas.EncodePng();
    }

    private static float MeasureInlineBadgeWidthDip(string text)
    {
        var clean = text.Trim();
        try
        {
            using var canvas = DiagramCanvasFactory.CreateDiagramCanvas(180, 24, dpiScale: 1.0f);
            var font = new ChartFont(NativeDirect2DCanvas.ResolvedUiFontFamily, Size: 10.6f, Bold: false);
            var w = canvas.MeasureText(clean, font).Width;
            return Math.Clamp(MathF.Ceiling(w + 11.5f), 32f, 128f);
        }
        catch
        {
            return Math.Clamp((clean.Length * 9f) + 12f, 32f, 128f);
        }
    }

    private static (ChartColor Fill, ChartColor Border, ChartColor Text) GetInlineBadgeColors(
        TraceInlineBadgeVariant variant,
        bool isDark) => (variant, isDark) switch
    {
        (TraceInlineBadgeVariant.Purple, true) => (
            ChartColor.FromHex("#2B2340"),
            ChartColor.FromHex("#4E3E7A"),
            ChartColor.FromHex("#C4B5FD")),
        (TraceInlineBadgeVariant.Purple, false) => (
            ChartColor.FromHex("#F3EEFF"),
            ChartColor.FromHex("#D6C6FA"),
            ChartColor.FromHex("#6D28D9")),
        (TraceInlineBadgeVariant.Cyan, true) => (
            ChartColor.FromHex("#192D3E"),
            ChartColor.FromHex("#285675"),
            ChartColor.FromHex("#67C8F5")),
        (TraceInlineBadgeVariant.Cyan, false) => (
            ChartColor.FromHex("#ECFAFF"),
            ChartColor.FromHex("#9DDDF8"),
            ChartColor.FromHex("#0369A1")),
        (TraceInlineBadgeVariant.Emerald, true) => (
            ChartColor.FromHex("#1A332D"),
            ChartColor.FromHex("#24604F"),
            ChartColor.FromHex("#34D399")),
        (TraceInlineBadgeVariant.Emerald, false) => (
            ChartColor.FromHex("#ECFDF5"),
            ChartColor.FromHex("#A7F3D0"),
            ChartColor.FromHex("#059669")),
        (TraceInlineBadgeVariant.Amber, true) => (
            ChartColor.FromHex("#382C1B"),
            ChartColor.FromHex("#6E501E"),
            ChartColor.FromHex("#F0B93A")),
        (TraceInlineBadgeVariant.Amber, false) => (
            ChartColor.FromHex("#FEF7E6"),
            ChartColor.FromHex("#E8C56E"),
            ChartColor.FromHex("#9A6700")),
        (_, true) => (
            ChartColor.FromHex("#282A33"),
            ChartColor.FromHex("#434756"),
            ChartColor.FromHex("#CBD5E1")),
        _ => (
            ChartColor.FromHex("#F1F5F9"),
            ChartColor.FromHex("#CBD5E1"),
            ChartColor.FromHex("#475569")),
    };

    private static int MeasureTurnIndexBadgeWidthDip(string label)
    {
        try
        {
            using var canvas = DiagramCanvasFactory.CreateDiagramCanvas(96, 24, dpiScale: 1.0f);
            var font = new ChartFont("Consolas", Size: 11.0f, Bold: true);
            return Math.Clamp((int)MathF.Ceiling(canvas.MeasureText(label, font).Width + 12f), 26, 48);
        }
        catch
        {
            return Math.Clamp((label.Length * 7) + 12, 26, 48);
        }
    }

    private static byte[] RenderTurnIndexBadgePng(string label, bool isDark, int widthDip, int heightDip)
    {
        using var canvas = DiagramCanvasFactory.CreateDiagramCanvas(widthDip, heightDip, dpiScale: 3.0f);
        canvas.Clear(ChartColor.Transparent);

        var fill = ChartColor.FromHex(isDark ? "#2A2A32" : "#ECECF1");
        var border = ChartColor.FromHex(isDark ? "#3F3F49" : "#D4D4DC");
        var text = ChartColor.FromHex(isDark ? "#9E9EAA" : "#52525B");

        var rect = new ChartRect(0.6f, 0.8f, widthDip - 1.2f, heightDip - 1.6f);
        var radius = ChartCornerRadius.Uniform(4.5f);
        canvas.FillRoundedRect(rect, radius, fill);
        canvas.StrokeRoundedRect(rect, radius, new ChartStrokeStyle(border, 1.0f));

        var font = new ChartFont("Consolas", Size: 10.8f, Bold: true);
        canvas.DrawText(
            label,
            x: widthDip * 0.5f,
            y: (heightDip * 0.5f) + 0.2f,
            font,
            text,
            ChartTextAlign.Center,
            ChartVerticalAlign.Middle);

        return canvas.EncodePng();
    }

    private static ChartFont CreateRunFont(TraceTextRun run) =>
        new(
            Family: run.Monospace ? "Consolas" : NativeDirect2DCanvas.ResolvedUiFontFamily,
            Size: run.FontSize,
            Bold: run.Bold);

    public static string? GetSearchEngineRelativeSvgPath(string brandId, bool isDark) => brandId switch
    {
        WebSearchEngineIds.Bing => @"Assets\Icons\Brands\search-bing.svg",
        WebSearchEngineIds.DuckDuckGo => @"Assets\Icons\Brands\search-duckduckgo.svg",
        WebSearchEngineIds.Tavily => @"Assets\Icons\Brands\search-tavily.svg",
        WebSearchEngineIds.Brave => @"Assets\Icons\Brands\search-brave.svg",
        WebSearchEngineIds.Serper => @"Assets\Icons\Brands\google.svg",
        WebSearchEngineIds.Bocha => @"Assets\Icons\Brands\search-bocha.svg",
        WebSearchEngineIds.SearXng => isDark
            ? @"Assets\Icons\Brands\search-searxng-dark.svg"
            : @"Assets\Icons\Brands\search-searxng-light.svg",
        _ => null,
    };

    private string GetOrCreatePng(string name, Func<byte[]> generator) =>
        GetOrCreateAsset(name, ".png", generator);

    private string? TryGetOrCreatePng(string name, Func<byte[]?> generator)
    {
        var key = name + ".png";
        if (_uriCache.TryGetValue(key, out var cached))
        {
            var localPath = new Uri(cached).LocalPath;
            if (File.Exists(localPath))
            {
                return cached;
            }
        }

        var filePath = Path.Combine(_rootDirectory, key);
        if (!File.Exists(filePath) || new FileInfo(filePath).Length < 40)
        {
            lock (_writeLock)
            {
                if (!File.Exists(filePath) || new FileInfo(filePath).Length < 40)
                {
                    var bytes = generator();
                    if (bytes is null || bytes.Length < 40)
                    {
                        return null;
                    }

                    Directory.CreateDirectory(_rootDirectory);
                    var tmp = $"{filePath}.{Guid.NewGuid():N}.tmp";
                    File.WriteAllBytes(tmp, bytes);
                    File.Move(tmp, filePath, overwrite: true);
                }
            }
        }

        var uri = new Uri(filePath, UriKind.Absolute).AbsoluteUri;
        _uriCache[key] = uri;
        return uri;
    }

    private string GetOrCreateGif(string name, Func<byte[]> generator) =>
        GetOrCreateAsset(name, ".gif", generator);

    private string GetOrCreateAsset(string name, string extension, Func<byte[]> generator)
    {
        var key = name + extension;
        if (_uriCache.TryGetValue(key, out var cached))
        {
            var localPath = new Uri(cached).LocalPath;
            if (File.Exists(localPath))
            {
                return cached;
            }
        }

        var filePath = Path.Combine(_rootDirectory, key);
        if (!File.Exists(filePath) || new FileInfo(filePath).Length < 40)
        {
            lock (_writeLock)
            {
                if (!File.Exists(filePath) || new FileInfo(filePath).Length < 40)
                {
                    Directory.CreateDirectory(_rootDirectory);
                    var bytes = generator();
                    var tmp = $"{filePath}.{Guid.NewGuid():N}.tmp";
                    File.WriteAllBytes(tmp, bytes);
                    File.Move(tmp, filePath, overwrite: true);
                }
            }
        }

        var uri = new Uri(filePath, UriKind.Absolute).AbsoluteUri;
        _uriCache[key] = uri;
        return uri;
    }

    /// <summary>
    /// Anti-aliasing edge matte matching Command Palette's native Adaptive Card <c>default</c>
    /// bordered container surface (<c>#1F1F20</c> dark, <c>#FAFAFC</c> light). Exterior pixels of
    /// all GIFs remain 100% transparent (<c>index 0</c>) so no solid box ever appears on any surface.
    /// </summary>
    private static (float R, float G, float B) GetEmphasisMatteRgb(bool isDark) =>
        isDark ? (31f, 31f, 32f) : (250f, 250f, 252f);

    private static (float R, float G, float B) GetRailRgb(bool isDark) =>
        isDark ? (68f, 68f, 74f) : (210f, 210f, 218f);

    private static (float R, float G, float B) GetDotRgb(TraceDotColor color, bool isDark) => (color, isDark) switch
    {
        (TraceDotColor.Purple, true) => (155f, 132f, 232f),  // #9B84E8
        (TraceDotColor.Purple, false) => (124f, 58f, 237f),  // #7C3AED
        (TraceDotColor.Cyan, true) => (56f, 178f, 230f),     // #38B2E6
        (TraceDotColor.Cyan, false) => (2f, 132f, 199f),     // #0284C7
        (TraceDotColor.Amber, true) => (184f, 130f, 34f),    // #B88222
        (TraceDotColor.Amber, false) => (217f, 119f, 6f),    // #D97706
        (TraceDotColor.Emerald, true) => (52f, 199f, 146f),  // #34C792
        (TraceDotColor.Emerald, false) => (5f, 150f, 105f),  // #059669
        (TraceDotColor.Blue, true) => (96f, 165f, 250f),     // #60A5FA
        (TraceDotColor.Blue, false) => (59f, 130f, 246f),    // #3B82F6
        (TraceDotColor.Red, true) => (239f, 68f, 68f),       // #EF4444
        _ => (220f, 38f, 38f),
    };

    private static (ChartColor Fill, ChartColor Border, ChartColor Text, (float R, float G, float B) SpinnerRgb) GetPillColors(
        TracePillVariant variant,
        bool isDark) => (variant, isDark) switch
    {
        (TracePillVariant.Amber, true) => (
            ChartColor.FromHex("#382D1C"),
            ChartColor.FromHex("#6E501E"),
            ChartColor.FromHex("#F0B93A"),
            (240f, 185f, 58f)),
        (TracePillVariant.Amber, false) => (
            ChartColor.FromHex("#FEF7E6"),
            ChartColor.FromHex("#E8C56E"),
            ChartColor.FromHex("#9A6700"),
            (180f, 83f, 9f)),
        (TracePillVariant.Emerald, true) => (
            ChartColor.FromHex("#1C342E"),
            ChartColor.FromHex("#225E4C"),
            ChartColor.FromHex("#34D399"),
            (52f, 211f, 153f)),
        (TracePillVariant.Emerald, false) => (
            ChartColor.FromHex("#ECFDF5"),
            ChartColor.FromHex("#A7F3D0"),
            ChartColor.FromHex("#059669"),
            (5f, 150f, 105f)),
        (TracePillVariant.Blue, true) => (
            ChartColor.FromHex("#202F48"),
            ChartColor.FromHex("#2E5088"),
            ChartColor.FromHex("#93C5FD"),
            (96f, 165f, 250f)),
        (TracePillVariant.Blue, false) => (
            ChartColor.FromHex("#EFF6FF"),
            ChartColor.FromHex("#BFDBFE"),
            ChartColor.FromHex("#2563EB"),
            (37f, 99f, 235f)),
        (TracePillVariant.Purple, true) => (
            ChartColor.FromHex("#2D2545"),
            ChartColor.FromHex("#57448E"),
            ChartColor.FromHex("#C4B5FD"),
            (167f, 139f, 250f)),
        (TracePillVariant.Purple, false) => (
            ChartColor.FromHex("#F5F3FF"),
            ChartColor.FromHex("#DDD6FE"),
            ChartColor.FromHex("#7C3AED"),
            (124f, 58f, 237f)),
        (TracePillVariant.Red, true) => (
            ChartColor.FromHex("#3D1F24"),
            ChartColor.FromHex("#7F2F39"),
            ChartColor.FromHex("#F87171"),
            (248f, 113f, 113f)),
        _ => (
            ChartColor.FromHex("#FEF2F2"),
            ChartColor.FromHex("#FECACA"),
            ChartColor.FromHex("#DC2626"),
            (220f, 38f, 38f)),
    };

    private static int MeasurePillWidthDip(string label, bool includeSpinner)
    {
        try
        {
            using var canvas = DiagramCanvasFactory.CreateDiagramCanvas(240, 32, dpiScale: 1.0f);
            var font = new ChartFont(NativeDirect2DCanvas.ResolvedUiFontFamily, Size: 11.2f, Bold: false);
            var measured = canvas.MeasureText(label, font);
            var pad = includeSpinner ? 27.5f : 16f;
            var raw = (int)Math.Ceiling(measured.Width + pad);
            return Math.Clamp(raw, includeSpinner ? 66 : 44, 156);
        }
        catch
        {
            var units = 0;
            for (var i = 0; i < label.Length; i++)
            {
                units += label[i] > 0x7F ? 12 : 7;
            }

            return Math.Clamp(units + (includeSpinner ? 28 : 16), includeSpinner ? 66 : 44, 156);
        }
    }

    private enum HeaderIconKind
    {
        DoneCheck,
        DoneSparkle,
        Warning,
        Error,
    }

    private enum TodoIconKind
    {
        Check,
        List,
        Edit,
        Wrench,
    }

    /// <summary>
    /// Emits a tiny pure-transparent RGBA PNG of exact pixel dimensions (used as zero-ink vertical
    /// struts inside clickable containers so WinUI 3 hover backgrounds fill the full 32px/34px row height).
    /// </summary>
    private static byte[] RenderTransparentPng(int width, int height) =>
        EncodeRgbaPng(new byte[width * height * 4], width, height);

    /// <summary>
    /// Smooth 2x HiDPI (32x32px = 16x16 DIP) rotating gradient-arc spinner GIF89a with transparent
    /// exterior (<c>index 0</c>) and edge matting calibrated to CmdPal's <c>emphasis</c> container.
    /// </summary>
    private static byte[] RenderHeaderSpinnerGif(bool isDark)
    {
        const int size = 32; // 16 DIP @ 2x
        const int frames = 30;
        const ushort delayCs = 4; // 40ms -> 25fps, 1.2s per rotation
        const float center = 16f;
        const float radius = 12.2f;
        const float halfStroke = 1.55f;
        const float arcSweep = 1.35f * MathF.PI;

        var (bgR, bgG, bgB) = GetEmphasisMatteRgb(isDark);
        var (trkR, trkG, trkB) = isDark ? (74f, 82f, 96f) : (205f, 213f, 225f);
        var (arc0R, arc0G, arc0B) = isDark ? (96f, 165f, 250f) : (37f, 99f, 235f);
        var (arc1R, arc1G, arc1B) = isDark ? (56f, 189f, 248f) : (2f, 132f, 199f);

        var palette = new byte[256 * 3];
        SetPalette(palette, 0, bgR, bgG, bgB);

        const int trackStart = 1;
        const int trackSteps = 32;
        for (var i = 0; i < trackSteps; i++)
        {
            var a = (i + 1) / (float)trackSteps;
            SetPalette(palette, trackStart + i, Lerp(bgR, trkR, a), Lerp(bgG, trkG, a), Lerp(bgB, trkB, a));
        }

        const int arcStart = trackStart + trackSteps; // 33
        const int hueBuckets = 12;
        const int alphaSteps = 18; // 33 + 216 = 249 <= 255
        for (var h = 0; h < hueBuckets; h++)
        {
            var ht = h / (float)(hueBuckets - 1);
            var hr = Lerp(arc0R, arc1R, ht);
            var hg = Lerp(arc0G, arc1G, ht);
            var hb = Lerp(arc0B, arc1B, ht);
            for (var s = 0; s < alphaSteps; s++)
            {
                var a = (s + 1) / (float)alphaSteps;
                var idx = arcStart + (h * alphaSteps) + s;
                SetPalette(palette, idx, Lerp(bgR, hr, a), Lerp(bgG, hg, a), Lerp(bgB, hb, a));
            }
        }

        using var encoder = new AnimatedGifEncoder(size, size, palette, transparentIndex: 0, loopCount: 0, enableLoop: true);
        var pixels = new byte[size * size];

        var arcEndX = radius * MathF.Cos(arcSweep);
        var arcEndY = radius * MathF.Sin(arcSweep);

        for (var f = 0; f < frames; f++)
        {
            var rot = (f / (float)frames) * 2f * MathF.PI;
            var cosR = MathF.Cos(rot);
            var sinR = MathF.Sin(rot);

            Array.Clear(pixels);

            for (var py = 0; py < size; py++)
            {
                var dy = (py + 0.5f) - center;
                var row = py * size;
                for (var px = 0; px < size; px++)
                {
                    var dx = (px + 0.5f) - center;
                    var dist = MathF.Sqrt((dx * dx) + (dy * dy));
                    if (dist < radius - halfStroke - 1.5f || dist > radius + halfStroke + 1.5f)
                    {
                        continue;
                    }

                    var trackCov = Math.Clamp(0.5f - (MathF.Abs(dist - radius) - halfStroke), 0f, 1f);

                    var lx = (dx * cosR) + (dy * sinR);
                    var ly = (-dx * sinR) + (dy * cosR);
                    var theta = MathF.Atan2(ly, lx);
                    if (theta < 0f)
                    {
                        theta += 2f * MathF.PI;
                    }

                    float distToArc;
                    if (theta <= arcSweep)
                    {
                        distToArc = MathF.Abs(dist - radius);
                    }
                    else
                    {
                        var d0 = ((lx - radius) * (lx - radius)) + (ly * ly);
                        var d1 = ((lx - arcEndX) * (lx - arcEndX)) + ((ly - arcEndY) * (ly - arcEndY));
                        distToArc = MathF.Sqrt(MathF.Min(d0, d1));
                    }

                    var arcCov = Math.Clamp(0.5f - (distToArc - halfStroke), 0f, 1f);
                    var headFactor = theta <= arcSweep
                        ? Math.Clamp(0.18f + (0.82f * (theta / arcSweep)), 0.18f, 1f)
                        : (distToArc <= halfStroke + 1.2f && ((lx - arcEndX) * (lx - arcEndX)) + ((ly - arcEndY) * (ly - arcEndY)) < ((lx - radius) * (lx - radius)) + (ly * ly)
                            ? 1f
                            : 0.18f);
                    var effectiveArc = arcCov * headFactor;

                    if (effectiveArc >= 0.06f)
                    {
                        var ht = Math.Clamp(theta / arcSweep, 0f, 1f);
                        var hIdx = Math.Clamp((int)MathF.Round(ht * (hueBuckets - 1)), 0, hueBuckets - 1);
                        var aIdx = Math.Clamp((int)MathF.Round((effectiveArc * alphaSteps) - 1f), 0, alphaSteps - 1);
                        pixels[row + px] = (byte)(arcStart + (hIdx * alphaSteps) + aIdx);
                    }
                    else if (trackCov >= 0.08f)
                    {
                        var tIdx = Math.Clamp((int)MathF.Round((trackCov * trackSteps) - 1f), 0, trackSteps - 1);
                        pixels[row + px] = (byte)(trackStart + tIdx);
                    }
                }
            }

            encoder.AddFrame(0, 0, size, size, pixels, delayCs);
        }

        return encoder.Finish();
    }

    private static byte[] RenderHeaderStatusIcon(bool isDark, HeaderIconKind kind)
    {
        using var canvas = DiagramCanvasFactory.CreateDiagramCanvas(16, 16, dpiScale: 3.0f);
        canvas.Clear(ChartColor.Transparent);

        switch (kind)
        {
            case HeaderIconKind.DoneCheck:
            {
                // Sleek minimalist emerald checkmark aligned dead-center over the vertical spine
                var strokeCol = ChartColor.FromHex(isDark ? "#34D399" : "#059669");
                canvas.DrawCheckmark(new ChartRect(3.4f, 4.0f, 9.2f, 8.2f), strokeCol, 1.85f);
                break;
            }

            case HeaderIconKind.DoneSparkle:
                DrawDualSparkles(canvas, isDark, brightnessBoost: 0f);
                break;

            case HeaderIconKind.Warning:
            {
                var strokeCol = ChartColor.FromHex(isDark ? "#F0B93A" : "#B45309");
                var fillCol = ChartColor.FromHex(isDark ? "#382D1C" : "#FEF7E6");
                canvas.DrawCircle(new ChartPoint(8f, 8f), 6.5f, fillCol, new ChartStrokeStyle(strokeCol, 1.3f));
                var stroke = new DiagramStrokeStyle(strokeCol, 1.45f, StartCap: DiagramLineCap.Round, EndCap: DiagramLineCap.Round);
                canvas.StrokePath(new DiagramPath().MoveTo(8f, 4.8f).LineTo(8f, 8.6f), stroke);
                canvas.DrawCircle(new ChartPoint(8f, 11.1f), 0.9f, strokeCol);
                break;
            }

            case HeaderIconKind.Error:
            {
                var strokeCol = ChartColor.FromHex(isDark ? "#F87171" : "#DC2626");
                var fillCol = ChartColor.FromHex(isDark ? "#3D1F24" : "#FEF2F2");
                canvas.DrawCircle(new ChartPoint(8f, 8f), 6.5f, fillCol, new ChartStrokeStyle(strokeCol, 1.3f));
                var stroke = new DiagramStrokeStyle(strokeCol, 1.45f, StartCap: DiagramLineCap.Round, EndCap: DiagramLineCap.Round);
                canvas.StrokePath(new DiagramPath().MoveTo(5.5f, 5.5f).LineTo(10.5f, 10.5f), stroke);
                canvas.StrokePath(new DiagramPath().MoveTo(10.5f, 5.5f).LineTo(5.5f, 10.5f), stroke);
                break;
            }
        }

        return canvas.EncodePng();
    }

    private static byte[] RenderChevron(bool isDark, bool isHeader, bool isUp)
    {
        // NativeDirect2DCanvas enforces a 16 DIP minimum logical canvas, so draw dead-center at (8, 8)
        const float canvasSize = 16f;
        using var canvas = DiagramCanvasFactory.CreateDiagramCanvas(canvasSize, canvasSize, dpiScale: 3.0f);
        canvas.Clear(ChartColor.Transparent);

        var color = isHeader
            ? ChartColor.FromHex(isDark ? "#8E8E98" : "#71717A")
            : ChartColor.FromHex(isDark ? "#6E6E78" : "#9CA3AF");
        var stroke = new DiagramStrokeStyle(
            color,
            Width: isHeader ? 1.8f : 1.75f,
            StartCap: DiagramLineCap.Round,
            EndCap: DiagramLineCap.Round,
            LineJoin: DiagramLineJoin.Round);

        const float mid = canvasSize * 0.5f;
        var dx = isHeader ? 4.4f : 4.2f;
        var dy = isHeader ? 2.3f : 2.2f;

        var path = isUp
            ? new DiagramPath().MoveTo(mid - dx, mid + dy).LineTo(mid, mid - dy).LineTo(mid + dx, mid + dy)
            : new DiagramPath().MoveTo(mid - dx, mid - dy).LineTo(mid, mid + dy).LineTo(mid + dx, mid - dy);

        canvas.StrokePath(path, stroke);
        return canvas.EncodePng();
    }

    private static byte[] RenderStaticTimelineDotPng(TraceDotColor color, bool hasTopRail, bool hasBottomRail, bool isDark)
    {
        using var canvas = DiagramCanvasFactory.CreateDiagramCanvas(RailColumnWidthDip, RailRowHeightDip, dpiScale: 3.0f);
        canvas.Clear(ChartColor.Transparent);

        const float cx = RailColumnWidthDip * 0.5f; // 8.0 DIP
        const float cy = RailRowHeightDip * 0.5f;   // 17.0 DIP
        var (rr, rg, rb) = GetRailRgb(isDark);
        var railColor = new ChartColor(255, (byte)rr, (byte)rg, (byte)rb);
        var (dr, dg, db) = GetDotRgb(color, isDark);
        var dotColor = new ChartColor(255, (byte)dr, (byte)dg, (byte)db);

        if (hasTopRail)
        {
            canvas.DrawLine(new ChartPoint(cx, 0f), new ChartPoint(cx, cy), new ChartStrokeStyle(railColor, 1.1f));
        }

        if (hasBottomRail)
        {
            canvas.DrawLine(new ChartPoint(cx, cy), new ChartPoint(cx, RailRowHeightDip), new ChartStrokeStyle(railColor, 1.1f));
        }

        canvas.DrawCircle(new ChartPoint(cx, cy), 3.3f, dotColor, stroke: null);
        return canvas.EncodePng();
    }

    /// <summary>
    /// Renders a smooth play-once (no <c>NETSCAPE2.0</c> loop) timeline dot entrance / completion
    /// animation (16x34 DIP @ 2x = 32x68px, 16 frames @ 20ms = 320ms):
    /// draws the vertical rail smoothly downward, pops the semantic dot with elastic ease-out,
    /// expands a translucent arrival/completion ripple ring, and holds cleanly on the final crisp dot.
    /// </summary>
    private static byte[] RenderTimelineDotEntranceGif(
        TraceDotColor color,
        bool hasTopRail,
        bool hasBottomRail,
        bool isDark,
        bool drawRail)
    {
        const int w = RailColumnWidthDip * 2; // 32px
        const int h = RailRowHeightDip * 2;   // 68px
        const int frames = 16;
        const ushort delayCs = 2; // 20ms -> 50fps, 320ms smooth entrance
        const float cx = w * 0.5f; // 16px
        const float cy = h * 0.5f; // 34px
        const float targetDotRadius = 6.6f; // 3.3 DIP @ 2x

        var (bgR, bgG, bgB) = GetEmphasisMatteRgb(isDark);
        var (railR, railG, railB) = GetRailRgb(isDark);
        var (dotR, dotG, dotB) = GetDotRgb(color, isDark);

        // Palette: 0=transparent, 1=rail, 2..121=dot/ripple over bg, 122..241=dot/ripple over rail
        var palette = new byte[256 * 3];
        SetPalette(palette, 0, bgR, bgG, bgB);
        SetPalette(palette, 1, railR, railG, railB);

        const int rampLen = 120;
        const int bgRampStart = 2;
        const int railRampStart = bgRampStart + rampLen;
        for (var i = 0; i < rampLen; i++)
        {
            var a = (i + 1) / (float)rampLen;
            SetPalette(palette, bgRampStart + i, Lerp(bgR, dotR, a), Lerp(bgG, dotG, a), Lerp(bgB, dotB, a));
            SetPalette(palette, railRampStart + i, Lerp(railR, dotR, a), Lerp(railG, dotG, a), Lerp(railB, dotB, a));
        }

        using var encoder = new AnimatedGifEncoder(w, h, palette, transparentIndex: 0, loopCount: 0, enableLoop: false);
        var pixels = new byte[w * h];

        for (var f = 0; f < frames; f++)
        {
            var u = f / (float)(frames - 1);
            var isFinal = f == frames - 1;

            // Rail draws down over first 40% when drawRail==true; full rail immediately when completion ripple
            var railProg = !drawRail || isFinal ? 1f : EaseOutCubic(Math.Clamp(u / 0.42f, 0f, 1f));
            var topRailMaxY = hasTopRail ? cy * railProg : -1f;
            var botRailMaxY = hasBottomRail ? cy + ((h - cy) * (drawRail ? EaseOutCubic(Math.Clamp((u - 0.35f) / 0.55f, 0f, 1f)) : 1f)) : -1f;

            // Elastic pop-in scale for dot (0 -> 1.20 -> 1.00) on entrance, gentle pulse (1.0 -> 1.14 -> 1.0) on completion
            float dotScale;
            if (isFinal)
            {
                dotScale = 1.0f;
            }
            else if (drawRail)
            {
                var du = Math.Clamp((u - 0.14f) / 0.62f, 0f, 1f);
                dotScale = EaseOutBack(du, overshoot: 1.5f);
            }
            else
            {
                dotScale = 1.0f + (0.14f * MathF.Sin(Math.Clamp(u / 0.65f, 0f, 1f) * MathF.PI));
            }

            var curDotR = MathF.Max(0.1f, targetDotRadius * dotScale);

            // Expanding translucent arrival / completion ripple ring (fades to 0 by final frame)
            var rippleU = drawRail ? Math.Clamp((u - 0.22f) / 0.78f, 0f, 1f) : u;
            var rippleR = targetDotRadius + (8.2f * EaseOutCubic(rippleU));
            var rippleStrength = isFinal || rippleU <= 0f ? 0f : 0.58f * (1f - rippleU) * (1f - rippleU);

            Array.Clear(pixels);

            for (var py = 0; py < h; py++)
            {
                var y = py + 0.5f;
                var dy = y - cy;
                var row = py * w;
                var onRailY = (hasTopRail && y <= topRailMaxY) || (hasBottomRail && y >= cy && y <= botRailMaxY);

                for (var px = 0; px < w; px++)
                {
                    var x = px + 0.5f;
                    var isRailX = onRailY && MathF.Abs(x - cx) <= 1.1f;
                    var dx = x - cx;
                    var dist = MathF.Sqrt((dx * dx) + (dy * dy));

                    var coreCov = dotScale > 0.02f ? Math.Clamp(curDotR - dist + 0.5f, 0f, 1f) : 0f;
                    var ringCov = 0f;
                    if (rippleStrength > 0.02f)
                    {
                        var ringDist = MathF.Abs(dist - rippleR);
                        if (ringDist < 2.4f)
                        {
                            ringCov = rippleStrength * Math.Clamp(1f - (ringDist / 2.2f), 0f, 1f);
                        }
                    }

                    var alpha = Math.Clamp(coreCov + (ringCov * (1f - coreCov)), 0f, 1f);
                    if (alpha < 0.04f)
                    {
                        if (isRailX)
                        {
                            pixels[row + px] = 1;
                        }

                        continue;
                    }

                    var rampIdx = Math.Clamp((int)MathF.Round((alpha * rampLen) - 1f), 0, rampLen - 1);
                    pixels[row + px] = (byte)((isRailX ? railRampStart : bgRampStart) + rampIdx);
                }
            }

            encoder.AddFrame(0, 0, w, h, pixels, delayCs);
        }

        return encoder.Finish();
    }

    /// <summary>
    /// Renders a pulsing glowing timeline dot (16x34 DIP @ 2x = 32x68px GIF89a, 24 frames @ 50ms)
    /// with transparent exterior (<c>index 0</c>) and unbroken top/bottom 1px vertical rail.
    /// </summary>
    private static byte[] RenderAnimatedTimelineDotGif(TraceDotColor color, bool hasTopRail, bool hasBottomRail, bool isDark)
    {
        const int w = RailColumnWidthDip * 2; // 32px
        const int h = RailRowHeightDip * 2;   // 68px
        const int frames = 24;
        const ushort delayCs = 5; // 50ms -> 20fps, 1.2s smooth breath
        const float cx = w * 0.5f; // 16px
        const float cy = h * 0.5f; // 34px
        const float dotRadius = 6.6f; // 3.3 DIP @ 2x

        var (bgR, bgG, bgB) = GetEmphasisMatteRgb(isDark);
        var (railR, railG, railB) = GetRailRgb(isDark);
        var (dotR, dotG, dotB) = GetDotRgb(color, isDark);

        var palette = new byte[256 * 3];
        SetPalette(palette, 0, bgR, bgG, bgB);
        SetPalette(palette, 1, railR, railG, railB);

        const int rampLen = 120;
        const int bgRampStart = 2;
        const int railRampStart = bgRampStart + rampLen;
        for (var i = 0; i < rampLen; i++)
        {
            var a = (i + 1) / (float)rampLen;
            SetPalette(palette, bgRampStart + i, Lerp(bgR, dotR, a), Lerp(bgG, dotG, a), Lerp(bgB, dotB, a));
            SetPalette(palette, railRampStart + i, Lerp(railR, dotR, a), Lerp(railG, dotG, a), Lerp(railB, dotB, a));
        }

        using var encoder = new AnimatedGifEncoder(w, h, palette, transparentIndex: 0, loopCount: 0, enableLoop: true);
        var pixels = new byte[w * h];

        for (var f = 0; f < frames; f++)
        {
            var phase = (f / (float)frames) * 2f * MathF.PI;
            var breath = 0.5f - (0.5f * MathF.Cos(phase));
            var haloOuter = 10.5f + (3.5f * breath);
            var haloStrength = 0.24f + (0.28f * breath);

            Array.Clear(pixels);

            for (var py = 0; py < h; py++)
            {
                var y = py + 0.5f;
                var dy = y - cy;
                var row = py * w;
                var onRailY = (hasTopRail && y <= cy) || (hasBottomRail && y >= cy);

                for (var px = 0; px < w; px++)
                {
                    var x = px + 0.5f;
                    var isRailX = onRailY && MathF.Abs(x - cx) <= 1.1f;
                    var dx = x - cx;
                    var dist = MathF.Sqrt((dx * dx) + (dy * dy));

                    if (dist > haloOuter + 0.8f)
                    {
                        if (isRailX)
                        {
                            pixels[row + px] = 1;
                        }

                        continue;
                    }

                    var coreCov = Math.Clamp(dotRadius - dist + 0.5f, 0f, 1f);
                    float haloCov = 0f;
                    if (dist < haloOuter)
                    {
                        var norm = Math.Clamp((dist - dotRadius) / Math.Max(1f, haloOuter - dotRadius), 0f, 1f);
                        haloCov = haloStrength * (1f - (norm * norm));
                    }

                    var alpha = Math.Clamp(coreCov + (haloCov * (1f - coreCov)), 0f, 1f);
                    if (alpha < 0.04f)
                    {
                        if (isRailX)
                        {
                            pixels[row + px] = 1;
                        }

                        continue;
                    }

                    var rampIdx = Math.Clamp((int)MathF.Round((alpha * rampLen) - 1f), 0, rampLen - 1);
                    pixels[row + px] = (byte)((isRailX ? railRampStart : bgRampStart) + rampIdx);
                }
            }

            encoder.AddFrame(0, 0, w, h, pixels, delayCs);
        }

        return encoder.Finish();
    }

    /// <summary>
    /// Universal play-once (no <c>NETSCAPE2.0</c> loop) entrance GIF89a synthesizer for ANY 16x16 DIP
    /// icon (official search platform SVGs, domain monograms, clock, sparkle, checkmark, todo icons):
    /// smoothly slides upward (+5px -> 0) with elastic pop-scale (0.64 -> 1.07 -> 1.00) and alpha fade-in
    /// across 14 frames @ 20ms (280ms, 50fps), settling cleanly on the crisp final icon frame.
    /// </summary>
    private static byte[] RenderIconEntranceGif(byte[] sourcePngBytes, bool isDark)
    {
        const int outSize = 32; // 16 DIP @ 2x
        const int frames = 14;
        const ushort delayCs = 2; // 20ms -> 50fps, 280ms smooth glide-in

        var (srcW, srcH, srcRgba) = DecodeRgbaPng(sourcePngBytes);
        var (matteR, matteG, matteB) = GetEmphasisMatteRgb(isDark);

        // Pre-render all 14 transformed RGBA frames and collect top 255 colors across frames
        var frameRgbas = new byte[frames][];
        var colorCounts = new Dictionary<int, int>(512);
        var center = outSize * 0.5f;
        var srcCenterX = srcW * 0.5f;
        var srcCenterY = srcH * 0.5f;
        var baseScaleX = srcW / (float)outSize;
        var baseScaleY = srcH / (float)outSize;

        for (var f = 0; f < frames; f++)
        {
            var u = f / (float)(frames - 1);
            var isFinal = f == frames - 1;
            var eased = isFinal ? 1f : EaseOutCubic(u);
            var scale = isFinal ? 1f : Lerp(0.64f, 1.0f, EaseOutBack(u, overshoot: 1.35f));
            var yOffset = isFinal ? 0f : (1f - eased) * 5.2f;
            var opacity = isFinal ? 1f : Math.Clamp(u / 0.65f, 0f, 1f);

            var buf = new byte[outSize * outSize * 4];
            for (var py = 0; py < outSize; py++)
            {
                for (var px = 0; px < outSize; px++)
                {
                    var sx = (((px + 0.5f) - center) / scale * baseScaleX) + srcCenterX - 0.5f;
                    var sy = (((py + 0.5f) - center - yOffset) / scale * baseScaleY) + srcCenterY - 0.5f;
                    SampleBilinearRgba(srcRgba, srcW, srcH, sx, sy, out var r, out var g, out var b, out var a);
                    var effA = a * opacity;
                    var off = ((py * outSize) + px) * 4;
                    if (effA < 0.09f)
                    {
                        buf[off + 3] = 0;
                        continue;
                    }

                    // Matte semi-transparent edges cleanly onto CmdPal's emphasis background
                    var cr = Math.Clamp((int)MathF.Round(Lerp(matteR, r, effA)), 0, 255);
                    var cg = Math.Clamp((int)MathF.Round(Lerp(matteG, g, effA)), 0, 255);
                    var cb = Math.Clamp((int)MathF.Round(Lerp(matteB, b, effA)), 0, 255);
                    buf[off] = (byte)cr;
                    buf[off + 1] = (byte)cg;
                    buf[off + 2] = (byte)cb;
                    buf[off + 3] = 255;

                    // Quantize to 6-bit-per-channel histogram buckets on intermediate frames, exact on final frame
                    var qKey = isFinal
                        ? ((cr << 16) | (cg << 8) | cb)
                        : (((cr & 0xFC) << 16) | ((cg & 0xFC) << 8) | (cb & 0xFC));
                    colorCounts.TryGetValue(qKey, out var cnt);
                    colorCounts[qKey] = cnt + (isFinal ? 6 : 1); // prioritize final frame fidelity!
                }
            }

            frameRgbas[f] = buf;
        }

        var palette = new byte[256 * 3];
        SetPalette(palette, 0, matteR, matteG, matteB);

        var topColors = colorCounts
            .OrderByDescending(static kv => kv.Value)
            .Take(255)
            .Select(static kv => kv.Key)
            .ToArray();

        var exactMap = new Dictionary<int, byte>(topColors.Length * 2);
        var usedSlots = Math.Min(topColors.Length, 255);
        for (var i = 0; i < usedSlots; i++)
        {
            var rgb = topColors[i];
            var idx = (byte)(i + 1);
            SetPalette(palette, idx, (rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);
            exactMap[rgb] = idx;
        }

        using var encoder = new AnimatedGifEncoder(outSize, outSize, palette, transparentIndex: 0, loopCount: 0, enableLoop: false);
        var indexed = new byte[outSize * outSize];

        for (var f = 0; f < frames; f++)
        {
            var buf = frameRgbas[f];
            for (var p = 0; p < indexed.Length; p++)
            {
                var off = p * 4;
                if (buf[off + 3] == 0)
                {
                    indexed[p] = 0;
                    continue;
                }

                var r = buf[off];
                var g = buf[off + 1];
                var b = buf[off + 2];
                var key = (r << 16) | (g << 8) | b;
                if (!exactMap.TryGetValue(key, out var idx))
                {
                    idx = usedSlots > 0 ? FindNearestPaletteIndex(palette, 1, usedSlots, r, g, b) : (byte)0;
                    exactMap[key] = idx;
                }

                indexed[p] = idx;
            }

            encoder.AddFrame(0, 0, outSize, outSize, indexed, delayCs);
        }

        return encoder.Finish();
    }

    /// <summary>
    /// Renders a smooth play-once (no <c>NETSCAPE2.0</c> loop) completion status pill entrance GIF89a
    /// (e.g. [已读取], [超时 12s]) with right-to-left glide-in, opacity fade-in, and a subtle diagonal
    /// Fluent highlight sheen sweep before settling onto the crisp static pill.
    /// </summary>
    private static byte[] RenderPillEntranceGif(
        string label,
        TracePillVariant variant,
        bool isDark,
        int widthDip,
        int heightDip)
    {
        const int scale = 2;
        const int frames = 14;
        const ushort delayCs = 2; // 20ms -> 50fps, 280ms smooth arrival

        var (fill, border, text, _) = GetPillColors(variant, isDark);
        var (matteR, matteG, matteB) = GetEmphasisMatteRgb(isDark);

        byte[] basePng;
        using (var canvas = DiagramCanvasFactory.CreateDiagramCanvas(widthDip, heightDip, dpiScale: scale))
        {
            canvas.Clear(ChartColor.Transparent);
            var rect = new ChartRect(0.6f, 0.6f, widthDip - 1.2f, heightDip - 1.2f);
            var radius = ChartCornerRadius.Uniform(5.0f);
            canvas.FillRoundedRect(rect, radius, fill);
            canvas.StrokeRoundedRect(rect, radius, new ChartStrokeStyle(border, 1.0f));

            var font = new ChartFont(NativeDirect2DCanvas.ResolvedUiFontFamily, Size: 11.0f, Bold: false);
            canvas.DrawText(
                label,
                x: widthDip * 0.5f,
                y: heightDip * 0.5f,
                font,
                text,
                ChartTextAlign.Center,
                ChartVerticalAlign.Middle);

            basePng = canvas.EncodePng();
        }

        var (w, h, srcRgba) = DecodeRgbaPng(basePng);
        var frameRgbas = new byte[frames][];
        var colorCounts = new Dictionary<int, int>(512);
        var sheenTargetR = isDark ? 255f : 255f;
        var sheenTargetG = isDark ? 255f : 255f;
        var sheenTargetB = isDark ? 255f : 255f;

        for (var f = 0; f < frames; f++)
        {
            var u = f / (float)(frames - 1);
            var isFinal = f == frames - 1;
            var eased = isFinal ? 1f : EaseOutCubic(u);
            var xOffset = isFinal ? 0f : (1f - eased) * 7.0f;
            var opacity = isFinal ? 1f : Math.Clamp(u / 0.55f, 0f, 1f);
            var sheenU = Math.Clamp((u - 0.25f) / 0.65f, -0.5f, 1.5f);
            var sheenCenter = Lerp(-h, w + h, sheenU);

            var buf = new byte[w * h * 4];
            for (var py = 0; py < h; py++)
            {
                for (var px = 0; px < w; px++)
                {
                    var sx = px - xOffset;
                    SampleBilinearRgba(srcRgba, w, h, sx, py, out var r, out var g, out var b, out var a);
                    var effA = a * opacity;
                    var off = ((py * w) + px) * 4;
                    if (effA < 0.10f)
                    {
                        buf[off + 3] = 0;
                        continue;
                    }

                    // Subtle diagonal Fluent sheen sweep on frames 4..12
                    if (!isFinal && sheenU >= 0f && sheenU <= 1f && a > 0.85f)
                    {
                        var diagDist = MathF.Abs((px - (py * 0.45f)) - sheenCenter);
                        if (diagDist < 14f)
                        {
                            var sheen = (1f - (diagDist / 14f)) * (isDark ? 0.16f : 0.28f);
                            r = Lerp(r, sheenTargetR, sheen);
                            g = Lerp(g, sheenTargetG, sheen);
                            b = Lerp(b, sheenTargetB, sheen);
                        }
                    }

                    var cr = Math.Clamp((int)MathF.Round(Lerp(matteR, r, effA)), 0, 255);
                    var cg = Math.Clamp((int)MathF.Round(Lerp(matteG, g, effA)), 0, 255);
                    var cb = Math.Clamp((int)MathF.Round(Lerp(matteB, b, effA)), 0, 255);
                    buf[off] = (byte)cr;
                    buf[off + 1] = (byte)cg;
                    buf[off + 2] = (byte)cb;
                    buf[off + 3] = 255;

                    var qKey = isFinal
                        ? ((cr << 16) | (cg << 8) | cb)
                        : (((cr & 0xFC) << 16) | ((cg & 0xFC) << 8) | (cb & 0xFC));
                    colorCounts.TryGetValue(qKey, out var cnt);
                    colorCounts[qKey] = cnt + (isFinal ? 8 : 1);
                }
            }

            frameRgbas[f] = buf;
        }

        var palette = new byte[256 * 3];
        SetPalette(palette, 0, matteR, matteG, matteB);

        var topColors = colorCounts
            .OrderByDescending(static kv => kv.Value)
            .Take(255)
            .Select(static kv => kv.Key)
            .ToArray();

        var exactMap = new Dictionary<int, byte>(topColors.Length * 2);
        var usedSlots = Math.Min(topColors.Length, 255);
        for (var i = 0; i < usedSlots; i++)
        {
            var rgb = topColors[i];
            var idx = (byte)(i + 1);
            SetPalette(palette, idx, (rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);
            exactMap[rgb] = idx;
        }

        using var encoder = new AnimatedGifEncoder(w, h, palette, transparentIndex: 0, loopCount: 0, enableLoop: false);
        var indexed = new byte[w * h];

        for (var f = 0; f < frames; f++)
        {
            var buf = frameRgbas[f];
            for (var p = 0; p < indexed.Length; p++)
            {
                var off = p * 4;
                if (buf[off + 3] == 0)
                {
                    indexed[p] = 0;
                    continue;
                }

                var r = buf[off];
                var g = buf[off + 1];
                var b = buf[off + 2];
                var key = (r << 16) | (g << 8) | b;
                if (!exactMap.TryGetValue(key, out var idx))
                {
                    idx = usedSlots > 0 ? FindNearestPaletteIndex(palette, 1, usedSlots, r, g, b) : (byte)0;
                    exactMap[key] = idx;
                }

                indexed[p] = idx;
            }

            encoder.AddFrame(0, 0, w, h, indexed, delayCs);
        }

        return encoder.Finish();
    }

    private static byte[] RenderSparkleIcon(bool isDark)
    {
        using var canvas = DiagramCanvasFactory.CreateDiagramCanvas(16, 16, dpiScale: 3.0f);
        canvas.Clear(ChartColor.Transparent);
        DrawDualSparkles(canvas, isDark, brightnessBoost: 0f);
        return canvas.EncodePng();
    }

    private static byte[] RenderSparkleActiveGif(bool isDark)
    {
        const int size = 32; // 16 DIP @ 2x
        const int frames = 24;
        const ushort delayCs = 5;

        var (bgR, bgG, bgB) = GetEmphasisMatteRgb(isDark);
        var (p0R, p0G, p0B) = isDark ? (155f, 132f, 232f) : (124f, 58f, 237f);
        var (p1R, p1G, p1B) = isDark ? (221f, 214f, 254f) : (167f, 139f, 250f);

        var palette = new byte[256 * 3];
        SetPalette(palette, 0, bgR, bgG, bgB);

        const int rampLen = 120;
        const int primaryStart = 1;
        const int brightStart = primaryStart + rampLen;
        for (var i = 0; i < rampLen; i++)
        {
            var a = (i + 1) / (float)rampLen;
            SetPalette(palette, primaryStart + i, Lerp(bgR, p0R, a), Lerp(bgG, p0G, a), Lerp(bgB, p0B, a));
            SetPalette(palette, brightStart + i, Lerp(bgR, p1R, a), Lerp(bgG, p1G, a), Lerp(bgB, p1B, a));
        }

        using var encoder = new AnimatedGifEncoder(size, size, palette, transparentIndex: 0, loopCount: 0, enableLoop: true);
        var pixels = new byte[size * size];

        for (var f = 0; f < frames; f++)
        {
            var phase = (f / (float)frames) * 2f * MathF.PI;
            var s1 = 0.86f + (0.14f * MathF.Sin(phase));
            var s2 = 0.80f + (0.20f * MathF.Sin(phase + MathF.PI));

            Array.Clear(pixels);
            for (var py = 0; py < size; py++)
            {
                var y = py + 0.5f;
                var row = py * size;
                for (var px = 0; px < size; px++)
                {
                    var x = px + 0.5f;
                    var c1 = FourPointStarCoverage(x, y, cx: 13.5f, cy: 17.5f, radius: 10.2f * s1, pinch: 0.25f);
                    var c2 = FourPointStarCoverage(x, y, cx: 24.5f, cy: 8.5f, radius: 5.4f * s2, pinch: 0.26f);
                    var c3 = FourPointStarCoverage(x, y, cx: 24.0f, cy: 24.0f, radius: 3.6f * s1, pinch: 0.28f);

                    var cov = MathF.Max(c1, MathF.Max(c2, c3));
                    if (cov < 0.06f)
                    {
                        continue;
                    }

                    var useBright = (c2 >= c1 && s2 > 0.9f) || (c1 > 0.55f && s1 > 0.92f);
                    var idx = Math.Clamp((int)MathF.Round((cov * rampLen) - 1f), 0, rampLen - 1);
                    pixels[row + px] = (byte)((useBright ? brightStart : primaryStart) + idx);
                }
            }

            encoder.AddFrame(0, 0, size, size, pixels, delayCs);
        }

        return encoder.Finish();
    }

    private static float FourPointStarCoverage(float x, float y, float cx, float cy, float radius, float pinch)
    {
        var ax = MathF.Abs(x - cx) / Math.Max(0.5f, radius);
        var ay = MathF.Abs(y - cy) / Math.Max(0.5f, radius);
        if (ax > 1.2f || ay > 1.2f)
        {
            return 0f;
        }

        var p = 0.50f + (pinch * 0.25f);
        var val = MathF.Pow(MathF.Pow(ax, p) + MathF.Pow(ay, p), 1f / p);
        var distPx = (val - 1f) * radius * 0.7f;
        return Math.Clamp(0.5f - distPx, 0f, 1f);
    }

    private static void DrawDualSparkles(IDiagramCanvas canvas, bool isDark, float brightnessBoost)
    {
        var primary = ChartColor.FromHex(isDark ? "#B096F8" : "#7C3AED");
        var secondary = ChartColor.FromHex(isDark ? "#967EE0" : "#8B5CF6");
        if (brightnessBoost > 0f)
        {
            primary = ChartColor.FromHex(isDark ? "#C4B5FD" : "#6D28D9");
        }

        var stroke1 = new DiagramStrokeStyle(primary, 1.35f, StartCap: DiagramLineCap.Round, EndCap: DiagramLineCap.Round, LineJoin: DiagramLineJoin.Round);
        canvas.StrokePath(BuildFourPointSparklePath(cx: 6.6f, cy: 8.6f, r: 4.5f, inset: 1.25f), stroke1);
        canvas.FillPath(BuildFourPointSparklePath(cx: 12.2f, cy: 4.3f, r: 2.3f, inset: 0.65f), primary);
        canvas.FillPath(BuildFourPointSparklePath(cx: 12.2f, cy: 12.1f, r: 1.6f, inset: 0.48f), secondary);
    }

    private static DiagramPath BuildFourPointSparklePath(float cx, float cy, float r, float inset) =>
        new DiagramPath()
            .MoveTo(cx, cy - r)
            .QuadTo(cx + inset * 0.4f, cy - inset * 0.4f, cx + r, cy)
            .QuadTo(cx + inset * 0.4f, cy + inset * 0.4f, cx, cy + r)
            .QuadTo(cx - inset * 0.4f, cy + inset * 0.4f, cx - r, cy)
            .QuadTo(cx - inset * 0.4f, cy - inset * 0.4f, cx, cy - r)
            .Close();

    private static byte[] RenderSearchIcon(bool isDark)
    {
        using var canvas = DiagramCanvasFactory.CreateDiagramCanvas(16, 16, dpiScale: 3.0f);
        canvas.Clear(ChartColor.Transparent);

        var col = ChartColor.FromHex(isDark ? "#38BDF8" : "#0284C7");
        canvas.DrawCircle(new ChartPoint(7.0f, 7.0f), 4.6f, fill: null, new ChartStrokeStyle(col, 1.45f));
        var handle = new DiagramPath().MoveTo(10.4f, 10.4f).LineTo(13.8f, 13.8f);
        canvas.StrokePath(handle, new DiagramStrokeStyle(col, 1.55f, StartCap: DiagramLineCap.Round, EndCap: DiagramLineCap.Round));
        return canvas.EncodePng();
    }

    private static byte[] RenderWarningCircleIcon(bool isDark)
    {
        using var canvas = DiagramCanvasFactory.CreateDiagramCanvas(16, 16, dpiScale: 3.0f);
        canvas.Clear(ChartColor.Transparent);

        var col = ChartColor.FromHex(isDark ? "#E6B33D" : "#B45309");
        canvas.DrawCircle(new ChartPoint(8.0f, 8.0f), 5.8f, fill: null, new ChartStrokeStyle(col, 1.35f));
        var line = new DiagramPath().MoveTo(8.0f, 4.8f).LineTo(8.0f, 8.6f);
        canvas.StrokePath(line, new DiagramStrokeStyle(col, 1.45f, StartCap: DiagramLineCap.Round, EndCap: DiagramLineCap.Round));
        canvas.DrawCircle(new ChartPoint(8.0f, 11.1f), 0.85f, col);
        return canvas.EncodePng();
    }

    private static byte[] RenderGlobeIcon(bool isDark)
    {
        using var canvas = DiagramCanvasFactory.CreateDiagramCanvas(16, 16, dpiScale: 3.0f);
        canvas.Clear(ChartColor.Transparent);

        var col = ChartColor.FromHex(isDark ? "#34D399" : "#059669");
        const float cx = 8.0f;
        const float cy = 8.0f;
        const float r = 5.8f;

        canvas.DrawCircle(new ChartPoint(cx, cy), r, fill: null, new ChartStrokeStyle(col, 1.25f));

        // Vertical meridian ellipse + subtle equator & latitude arcs
        var thinStroke = new DiagramStrokeStyle(col, 1.05f, StartCap: DiagramLineCap.Round, EndCap: DiagramLineCap.Round);
        var leftMeridian = new DiagramPath()
            .MoveTo(cx, cy - r)
            .QuadTo(cx - 3.6f, cy, cx, cy + r);
        var rightMeridian = new DiagramPath()
            .MoveTo(cx, cy - r)
            .QuadTo(cx + 3.6f, cy, cx, cy + r);
        canvas.StrokePath(leftMeridian, thinStroke);
        canvas.StrokePath(rightMeridian, thinStroke);
        canvas.DrawLine(new ChartPoint(cx - r + 0.4f, cy), new ChartPoint(cx + r - 0.4f, cy), new ChartStrokeStyle(col, 1.05f));

        var upperLat = new DiagramPath()
            .MoveTo(cx - 4.7f, cy - 2.7f)
            .QuadTo(cx, cy - 1.7f, cx + 4.7f, cy - 2.7f);
        var lowerLat = new DiagramPath()
            .MoveTo(cx - 4.7f, cy + 2.7f)
            .QuadTo(cx, cy + 1.7f, cx + 4.7f, cy + 2.7f);
        canvas.StrokePath(upperLat, thinStroke);
        canvas.StrokePath(lowerLat, thinStroke);

        return canvas.EncodePng();
    }

    /// <summary>
    /// Composites any 16x16 / 42x42 icon PNG centered inside a 16x28 DIP @ 3x (48x84 px) unified
    /// timeline spine sprite with crisp 1px top/bottom vertical rails and a clean 1.5px cutout gap.
    /// </summary>
    private static byte[] CompositeIconOnSpinePng(
        byte[] iconPngBytes,
        bool hasTopRail,
        bool hasBottomRail,
        bool isDark)
    {
        const int w = RailColumnWidthDip * 3; // 48px
        const int h = RailRowHeightDip * 3;   // 84px
        const int iconBox = 42;               // 14 DIP @ 3x -> leaves 1.5px cutout above/below icon
        const int iconX0 = (w - iconBox) / 2; // 3px
        const int iconY0 = (h - iconBox) / 2; // 21px
        const int topRailEndY = 17;           // y = 0..5.7 DIP
        const int botRailStartY = 67;         // y = 22.3..28.0 DIP

        var rgba = new byte[w * h * 4];
        var (rr, rg, rb) = GetRailRgb(isDark);
        var railR = (byte)rr;
        var railG = (byte)rg;
        var railB = (byte)rb;

        // Draw crisp 1px (3 physical px @ 3x) vertical spine segments
        for (var py = 0; py < h; py++)
        {
            var drawRail = (hasTopRail && py < topRailEndY) || (hasBottomRail && py >= botRailStartY);
            if (!drawRail)
            {
                continue;
            }

            for (var px = 23; px <= 24; px++)
            {
                var off = ((py * w) + px) * 4;
                rgba[off] = railR;
                rgba[off + 1] = railG;
                rgba[off + 2] = railB;
                rgba[off + 3] = 255;
            }
        }

        // Bilinearly composite the icon cleanly centered at (iconX0, iconY0)
        var (srcW, srcH, srcRgba) = DecodeRgbaPng(iconPngBytes);
        var scaleX = srcW / (float)iconBox;
        var scaleY = srcH / (float)iconBox;
        for (var iy = 0; iy < iconBox; iy++)
        {
            var py = iconY0 + iy;
            var sy = ((iy + 0.5f) * scaleY) - 0.5f;
            for (var ix = 0; ix < iconBox; ix++)
            {
                var px = iconX0 + ix;
                var sx = ((ix + 0.5f) * scaleX) - 0.5f;
                SampleBilinearRgba(srcRgba, srcW, srcH, sx, sy, out var r, out var g, out var b, out var a);
                if (a <= 0.004f)
                {
                    continue;
                }

                var off = ((py * w) + px) * 4;
                rgba[off] = (byte)Math.Clamp((int)MathF.Round(r), 0, 255);
                rgba[off + 1] = (byte)Math.Clamp((int)MathF.Round(g), 0, 255);
                rgba[off + 2] = (byte)Math.Clamp((int)MathF.Round(b), 0, 255);
                rgba[off + 3] = (byte)Math.Clamp((int)MathF.Round(a * 255f), 0, 255);
            }
        }

        return EncodeRgbaPng(rgba, w, h);
    }

    /// <summary>
    /// Renders a smooth looping twinkling purple sparkles icon directly on the 16x28 DIP @ 2x
    /// (32x56 px) unified timeline spine while an AI thinking block is actively running.
    /// </summary>
    private static byte[] RenderSpineSparkleActiveGif(bool hasTopRail, bool hasBottomRail, bool isDark)
    {
        const int w = RailColumnWidthDip * 2; // 32px
        const int h = RailRowHeightDip * 2;   // 56px
        const int frames = 24;
        const ushort delayCs = 5;
        const float cx = w * 0.5f;
        const float cy = h * 0.5f;

        var (bgR, bgG, bgB) = GetEmphasisMatteRgb(isDark);
        var (railR, railG, railB) = GetRailRgb(isDark);
        var (p0R, p0G, p0B) = isDark ? (155f, 132f, 232f) : (124f, 58f, 237f);
        var (p1R, p1G, p1B) = isDark ? (221f, 214f, 254f) : (167f, 139f, 250f);

        var palette = new byte[256 * 3];
        SetPalette(palette, 0, bgR, bgG, bgB);
        SetPalette(palette, 1, railR, railG, railB);

        const int rampLen = 120;
        const int primaryStart = 2;
        const int brightStart = primaryStart + rampLen;
        for (var i = 0; i < rampLen; i++)
        {
            var a = (i + 1) / (float)rampLen;
            SetPalette(palette, primaryStart + i, Lerp(bgR, p0R, a), Lerp(bgG, p0G, a), Lerp(bgB, p0B, a));
            SetPalette(palette, brightStart + i, Lerp(bgR, p1R, a), Lerp(bgG, p1G, a), Lerp(bgB, p1B, a));
        }

        using var encoder = new AnimatedGifEncoder(w, h, palette, transparentIndex: 0, loopCount: 0, enableLoop: true);
        var pixels = new byte[w * h];

        for (var f = 0; f < frames; f++)
        {
            var phase = (f / (float)frames) * 2f * MathF.PI;
            var s1 = 0.86f + (0.14f * MathF.Sin(phase));
            var s2 = 0.80f + (0.20f * MathF.Sin(phase + MathF.PI));

            Array.Clear(pixels);
            for (var py = 0; py < h; py++)
            {
                var y = py + 0.5f;
                var row = py * w;
                var onRailY = (hasTopRail && py < 11) || (hasBottomRail && py >= 45);
                for (var px = 0; px < w; px++)
                {
                    if (onRailY && (px == 15 || px == 16))
                    {
                        pixels[row + px] = 1;
                    }

                    var x = px + 0.5f;
                    var c1 = FourPointStarCoverage(x, y, cx: cx - 2.2f, cy: cy + 1.2f, radius: 9.2f * s1, pinch: 0.25f);
                    var c2 = FourPointStarCoverage(x, y, cx: cx + 7.5f, cy: cy - 6.8f, radius: 4.8f * s2, pinch: 0.26f);
                    var c3 = FourPointStarCoverage(x, y, cx: cx + 7.2f, cy: cy + 7.0f, radius: 3.2f * s1, pinch: 0.28f);

                    var cov = MathF.Max(c1, MathF.Max(c2, c3));
                    if (cov < 0.06f)
                    {
                        continue;
                    }

                    var useBright = (c2 >= c1 && s2 > 0.9f) || (c1 > 0.55f && s1 > 0.92f);
                    var idx = Math.Clamp((int)MathF.Round((cov * rampLen) - 1f), 0, rampLen - 1);
                    pixels[row + px] = (byte)((useBright ? brightStart : primaryStart) + idx);
                }
            }

            encoder.AddFrame(0, 0, w, h, pixels, delayCs);
        }

        return encoder.Finish();
    }

    /// <summary>
    /// Universal play-once (no <c>NETSCAPE2.0</c> loop) 16x28 DIP @ 2x (32x56 px, 14 frames @ 20ms = 280ms)
    /// unified spine entrance or completion-ripple animation for ANY icon (official search SVG logos,
    /// globe, warning circle, sparkles, todo icons).
    /// </summary>
    private static byte[] RenderSpineIconAnimatedGif(
        byte[] iconPngBytes,
        bool hasTopRail,
        bool hasBottomRail,
        (float R, float G, float B) rippleRgb,
        bool isDark,
        bool isCompletionRipple)
    {
        const int w = RailColumnWidthDip * 2; // 32px
        const int h = RailRowHeightDip * 2;   // 56px
        const int iconBox = 28;               // 14 DIP @ 2x
        const int frames = 14;
        const ushort delayCs = 2; // 20ms -> 50fps, 280ms
        const float cx = w * 0.5f; // 16px
        const float cy = h * 0.5f; // 28px
        const int topRailEndY = 11;
        const int botRailStartY = 45;

        var (srcW, srcH, srcRgba) = DecodeRgbaPng(iconPngBytes);
        var (matteR, matteG, matteB) = GetEmphasisMatteRgb(isDark);
        var (railR, railG, railB) = GetRailRgb(isDark);

        var frameRgbas = new byte[frames][];
        var colorCounts = new Dictionary<int, int>(512);
        var srcCenterX = srcW * 0.5f;
        var srcCenterY = srcH * 0.5f;
        var baseScaleX = srcW / (float)iconBox;
        var baseScaleY = srcH / (float)iconBox;

        for (var f = 0; f < frames; f++)
        {
            var u = f / (float)(frames - 1);
            var isFinal = f == frames - 1;
            var eased = isFinal ? 1f : EaseOutCubic(u);

            var topLimitY = hasTopRail ? (isCompletionRipple || isFinal ? topRailEndY : topRailEndY * EaseOutCubic(Math.Clamp(u / 0.45f, 0f, 1f))) : -1f;
            var botLimitY = hasBottomRail ? (isCompletionRipple || isFinal ? h : botRailStartY + ((h - botRailStartY) * EaseOutCubic(Math.Clamp((u - 0.30f) / 0.55f, 0f, 1f)))) : -1f;

            var iconScale = isFinal
                ? 1f
                : (isCompletionRipple
                    ? 1f + (0.10f * MathF.Sin(Math.Clamp(u / 0.65f, 0f, 1f) * MathF.PI))
                    : Lerp(0.62f, 1.0f, EaseOutBack(u, overshoot: 1.35f)));
            var yOffset = isFinal || isCompletionRipple ? 0f : (1f - eased) * 4.5f;
            var opacity = isFinal || isCompletionRipple ? 1f : Math.Clamp(u / 0.60f, 0f, 1f);

            var rippleU = isCompletionRipple ? u : Math.Clamp((u - 0.25f) / 0.75f, 0f, 1f);
            var rippleR = 9.0f + (6.8f * EaseOutCubic(rippleU));
            var rippleStrength = isFinal || rippleU <= 0f ? 0f : (isCompletionRipple ? 0.55f : 0.35f) * (1f - rippleU) * (1f - rippleU);

            var buf = new byte[w * h * 4];
            for (var py = 0; py < h; py++)
            {
                var y = py + 0.5f;
                var dy = y - cy;
                var onRailY = (hasTopRail && py < topRailEndY && y <= topLimitY) ||
                              (hasBottomRail && py >= botRailStartY && y <= botLimitY);

                for (var px = 0; px < w; px++)
                {
                    var x = px + 0.5f;
                    var dx = x - cx;
                    var off = ((py * w) + px) * 4;

                    // Base layer: optional vertical rail pixel
                    var hasBase = onRailY && (px == 15 || px == 16);
                    var br = hasBase ? railR : matteR;
                    var bg = hasBase ? railG : matteG;
                    var bb = hasBase ? railB : matteB;
                    var hasInk = hasBase;

                    // Expanding subtle arrival/completion ripple ring behind icon
                    if (rippleStrength > 0.02f)
                    {
                        var dist = MathF.Sqrt((dx * dx) + (dy * dy));
                        var ringDist = MathF.Abs(dist - rippleR);
                        if (ringDist < 2.2f)
                        {
                            var ringCov = rippleStrength * Math.Clamp(1f - (ringDist / 2.2f), 0f, 1f);
                            if (ringCov > 0.05f)
                            {
                                br = Lerp(br, rippleRgb.R, ringCov);
                                bg = Lerp(bg, rippleRgb.G, ringCov);
                                bb = Lerp(bb, rippleRgb.B, ringCov);
                                hasInk = true;
                            }
                        }
                    }

                    // Centered animated 14x14 DIP icon sample
                    var sx = ((x - cx) / iconScale * baseScaleX) + srcCenterX - 0.5f;
                    var sy = ((y - cy - yOffset) / iconScale * baseScaleY) + srcCenterY - 0.5f;
                    SampleBilinearRgba(srcRgba, srcW, srcH, sx, sy, out var ir, out var ig, out var ib, out var ia);
                    var effA = ia * opacity;

                    if (effA >= 0.09f)
                    {
                        br = Lerp(br, ir, effA);
                        bg = Lerp(bg, ig, effA);
                        bb = Lerp(bb, ib, effA);
                        hasInk = true;
                    }

                    if (!hasInk)
                    {
                        buf[off + 3] = 0;
                        continue;
                    }

                    var cr = Math.Clamp((int)MathF.Round(br), 0, 255);
                    var cg = Math.Clamp((int)MathF.Round(bg), 0, 255);
                    var cb = Math.Clamp((int)MathF.Round(bb), 0, 255);
                    buf[off] = (byte)cr;
                    buf[off + 1] = (byte)cg;
                    buf[off + 2] = (byte)cb;
                    buf[off + 3] = 255;

                    var qKey = isFinal
                        ? ((cr << 16) | (cg << 8) | cb)
                        : (((cr & 0xFC) << 16) | ((cg & 0xFC) << 8) | (cb & 0xFC));
                    colorCounts.TryGetValue(qKey, out var cnt);
                    colorCounts[qKey] = cnt + (isFinal ? 8 : 1);
                }
            }

            frameRgbas[f] = buf;
        }

        var palette = new byte[256 * 3];
        SetPalette(palette, 0, matteR, matteG, matteB);

        var topColors = colorCounts
            .OrderByDescending(static kv => kv.Value)
            .Take(255)
            .Select(static kv => kv.Key)
            .ToArray();

        var exactMap = new Dictionary<int, byte>(topColors.Length * 2);
        var usedSlots = Math.Min(topColors.Length, 255);
        for (var i = 0; i < usedSlots; i++)
        {
            var rgb = topColors[i];
            var idx = (byte)(i + 1);
            SetPalette(palette, idx, (rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);
            exactMap[rgb] = idx;
        }

        using var encoder = new AnimatedGifEncoder(w, h, palette, transparentIndex: 0, loopCount: 0, enableLoop: false);
        var indexed = new byte[w * h];

        for (var f = 0; f < frames; f++)
        {
            var buf = frameRgbas[f];
            for (var p = 0; p < indexed.Length; p++)
            {
                var off = p * 4;
                if (buf[off + 3] == 0)
                {
                    indexed[p] = 0;
                    continue;
                }

                var r = buf[off];
                var g = buf[off + 1];
                var b = buf[off + 2];
                var key = (r << 16) | (g << 8) | b;
                if (!exactMap.TryGetValue(key, out var idx))
                {
                    idx = usedSlots > 0 ? FindNearestPaletteIndex(palette, 1, usedSlots, r, g, b) : (byte)0;
                    exactMap[key] = idx;
                }

                indexed[p] = idx;
            }

            encoder.AddFrame(0, 0, w, h, indexed, delayCs);
        }

        return encoder.Finish();
    }

    private static byte[] RenderClockIcon(bool isDark)
    {
        using var canvas = DiagramCanvasFactory.CreateDiagramCanvas(16, 16, dpiScale: 3.0f);
        canvas.Clear(ChartColor.Transparent);

        var col = ChartColor.FromHex(isDark ? "#E2AC30" : "#B45309");
        canvas.DrawCircle(new ChartPoint(8.0f, 8.0f), 5.8f, fill: null, new ChartStrokeStyle(col, 1.35f));
        var hands = new DiagramPath().MoveTo(8.0f, 4.7f).LineTo(8.0f, 8.1f).LineTo(10.5f, 9.6f);
        canvas.StrokePath(hands, new DiagramStrokeStyle(col, 1.35f, StartCap: DiagramLineCap.Round, EndCap: DiagramLineCap.Round, LineJoin: DiagramLineJoin.Round));
        return canvas.EncodePng();
    }

    private static byte[] RenderErrorIcon(bool isDark)
    {
        using var canvas = DiagramCanvasFactory.CreateDiagramCanvas(16, 16, dpiScale: 3.0f);
        canvas.Clear(ChartColor.Transparent);

        var col = ChartColor.FromHex(isDark ? "#F87171" : "#DC2626");
        canvas.DrawCircle(new ChartPoint(8.0f, 8.0f), 5.8f, fill: null, new ChartStrokeStyle(col, 1.35f));
        var line = new DiagramPath().MoveTo(8.0f, 4.9f).LineTo(8.0f, 8.6f);
        canvas.StrokePath(line, new DiagramStrokeStyle(col, 1.45f, StartCap: DiagramLineCap.Round, EndCap: DiagramLineCap.Round));
        canvas.DrawCircle(new ChartPoint(8.0f, 11.1f), 0.85f, col);
        return canvas.EncodePng();
    }

    private static byte[] RenderTodoIcon(bool isDark, TodoIconKind kind)
    {
        using var canvas = DiagramCanvasFactory.CreateDiagramCanvas(16, 16, dpiScale: 3.0f);
        canvas.Clear(ChartColor.Transparent);

        var col = kind switch
        {
            TodoIconKind.Check => ChartColor.FromHex(isDark ? "#34D399" : "#059669"),
            TodoIconKind.List => ChartColor.FromHex(isDark ? "#60A5FA" : "#2563EB"),
            TodoIconKind.Edit => ChartColor.FromHex(isDark ? "#A78BFA" : "#7C3AED"),
            _ => ChartColor.FromHex(isDark ? "#94A3B8" : "#475569"),
        };

        var stroke = new DiagramStrokeStyle(col, 1.35f, StartCap: DiagramLineCap.Round, EndCap: DiagramLineCap.Round, LineJoin: DiagramLineJoin.Round);
        switch (kind)
        {
            case TodoIconKind.Check:
                canvas.StrokeRoundedRect(new ChartRect(2.3f, 2.3f, 11.4f, 11.4f), ChartCornerRadius.Uniform(3.0f), new ChartStrokeStyle(col, 1.35f));
                canvas.DrawCheckmark(new ChartRect(4.5f, 4.8f, 7.0f, 6.4f), col, 1.5f);
                break;

            case TodoIconKind.List:
                canvas.DrawCircle(new ChartPoint(3.4f, 4.4f), 0.9f, col);
                canvas.DrawCircle(new ChartPoint(3.4f, 8.0f), 0.9f, col);
                canvas.DrawCircle(new ChartPoint(3.4f, 11.6f), 0.9f, col);
                canvas.StrokePath(new DiagramPath().MoveTo(6.0f, 4.4f).LineTo(13.2f, 4.4f), stroke);
                canvas.StrokePath(new DiagramPath().MoveTo(6.0f, 8.0f).LineTo(13.2f, 8.0f), stroke);
                canvas.StrokePath(new DiagramPath().MoveTo(6.0f, 11.6f).LineTo(11.4f, 11.6f), stroke);
                break;

            case TodoIconKind.Edit:
                canvas.StrokePath(new DiagramPath().MoveTo(3.2f, 12.8f).LineTo(5.8f, 12.1f).LineTo(12.8f, 5.1f).LineTo(10.9f, 3.2f).LineTo(3.9f, 10.2f).Close(), stroke);
                break;

            default:
                canvas.StrokeRoundedRect(new ChartRect(2.6f, 2.6f, 10.8f, 10.8f), ChartCornerRadius.Uniform(3.0f), new ChartStrokeStyle(col, 1.35f));
                canvas.StrokePath(new DiagramPath().MoveTo(5.6f, 8.0f).LineTo(10.4f, 8.0f), stroke);
                canvas.StrokePath(new DiagramPath().MoveTo(8.0f, 5.6f).LineTo(8.0f, 10.4f), stroke);
                break;
        }

        return canvas.EncodePng();
    }

    private static int ResolveMonogramPaletteIndex(char upperLetter, string? hostSeed)
    {
        if (upperLetter == 'E')
        {
            return 0;
        }

        if (upperLetter == 'N')
        {
            return 1;
        }

        var seed = string.IsNullOrWhiteSpace(hostSeed) ? upperLetter.ToString() : hostSeed.ToLowerInvariant();
        unchecked
        {
            var h = 17;
            for (var i = 0; i < seed.Length; i++)
            {
                h = (h * 31) + seed[i];
            }

            return (h & 0x7FFFFFFF) % 8;
        }
    }

    private static byte[] RenderDomainMonogramPng(char upperLetter, int paletteIdx, bool isDark)
    {
        var (fillHex, borderHex, fgHex) = (paletteIdx, isDark) switch
        {
            (0, true) => ("#33345C", "#525696", "#C7D2FE"),
            (0, false) => ("#EEF2FF", "#C7D2FE", "#4338CA"),
            (1, true) => ("#22355E", "#385C96", "#93C5FD"),
            (1, false) => ("#EFF6FF", "#BFDBFE", "#1D4ED8"),
            (2, true) => ("#1C3B36", "#2D6A5F", "#6EE7B7"),
            (2, false) => ("#ECFDF5", "#A7F3D0", "#047857"),
            (3, true) => ("#382854", "#604690", "#D8B4FE"),
            (3, false) => ("#F5F3FF", "#DDD6FE", "#6D28D9"),
            (4, true) => ("#3E2F1E", "#72552C", "#FCD34D"),
            (4, false) => ("#FFFBEB", "#FDE68A", "#B45309"),
            (5, true) => ("#1D3B4C", "#306884", "#7DD3FC"),
            (5, false) => ("#F0F9FF", "#BAE6FD", "#0369A1"),
            (6, true) => ("#422636", "#783F5D", "#F9A8D4"),
            (6, false) => ("#FDF2F8", "#FBCFE8", "#BE185D"),
            (_, true) => ("#323644", "#545B70", "#CBD5E1"),
            _ => ("#F1F5F9", "#CBD5E1", "#334155"),
        };

        using var canvas = DiagramCanvasFactory.CreateDiagramCanvas(16, 16, dpiScale: 3.0f);
        canvas.Clear(ChartColor.Transparent);

        var rect = new ChartRect(0.6f, 0.6f, 14.8f, 14.8f);
        var radius = ChartCornerRadius.Uniform(3.6f);
        canvas.FillRoundedRect(rect, radius, ChartColor.FromHex(fillHex));
        canvas.StrokeRoundedRect(rect, radius, new ChartStrokeStyle(ChartColor.FromHex(borderHex), 1.0f));

        var font = new ChartFont(NativeDirect2DCanvas.ResolvedUiFontFamily, Size: 9.8f, Bold: true);
        canvas.DrawText(
            upperLetter.ToString(),
            x: 8.0f,
            y: 8.1f,
            font,
            ChartColor.FromHex(fgHex),
            ChartTextAlign.Center,
            ChartVerticalAlign.Middle);

        return canvas.EncodePng();
    }

    private static byte[] RenderStaticPillPng(
        string label,
        TracePillVariant variant,
        bool isDark,
        int widthDip,
        int heightDip)
    {
        var (fill, border, text, _) = GetPillColors(variant, isDark);
        using var canvas = DiagramCanvasFactory.CreateDiagramCanvas(widthDip, heightDip, dpiScale: 3.0f);
        canvas.Clear(ChartColor.Transparent);

        var rect = new ChartRect(0.6f, 0.6f, widthDip - 1.2f, heightDip - 1.2f);
        var radius = ChartCornerRadius.Uniform(5.0f);
        canvas.FillRoundedRect(rect, radius, fill);
        canvas.StrokeRoundedRect(rect, radius, new ChartStrokeStyle(border, 1.0f));

        var font = new ChartFont(NativeDirect2DCanvas.ResolvedUiFontFamily, Size: 11.0f, Bold: false);
        canvas.DrawText(
            label,
            x: widthDip * 0.5f,
            y: heightDip * 0.5f,
            font,
            text,
            ChartTextAlign.Center,
            ChartVerticalAlign.Middle);

        return canvas.EncodePng();
    }

    private static byte[] RenderAnimatedRunningPillGif(
        string label,
        TracePillVariant variant,
        bool isDark,
        int widthDip,
        int heightDip)
    {
        const int scale = 2;
        var w = widthDip * scale;
        var h = heightDip * scale;
        const int frames = 30;
        const ushort delayCs = 4;

        var (fill, border, text, spinnerRgb) = GetPillColors(variant, isDark);
        var (matteR, matteG, matteB) = GetEmphasisMatteRgb(isDark);

        byte[] basePng;
        using (var canvas = DiagramCanvasFactory.CreateDiagramCanvas(widthDip, heightDip, dpiScale: scale))
        {
            canvas.Clear(ChartColor.Transparent);
            var rect = new ChartRect(0.6f, 0.6f, widthDip - 1.2f, heightDip - 1.2f);
            var radius = ChartCornerRadius.Uniform(5.0f);
            canvas.FillRoundedRect(rect, radius, fill);
            canvas.StrokeRoundedRect(rect, radius, new ChartStrokeStyle(border, 1.0f));

            var font = new ChartFont(NativeDirect2DCanvas.ResolvedUiFontFamily, Size: 11.0f, Bold: false);
            canvas.DrawText(
                label,
                x: 22.0f,
                y: heightDip * 0.5f,
                font,
                text,
                ChartTextAlign.Left,
                ChartVerticalAlign.Middle);

            basePng = canvas.EncodePng();
        }

        var (baseW, baseH, baseRgba) = DecodeRgbaPng(basePng);
        if (baseW != w || baseH != h || baseRgba.Length != w * h * 4)
        {
            w = baseW;
            h = baseH;
        }

        var palette = new byte[256 * 3];
        SetPalette(palette, 0, matteR, matteG, matteB);

        const int trackStart = 192;
        const int trackSteps = 16;
        const int arcStart = trackStart + trackSteps;
        const int arcSteps = 48;

        var fillR = (float)fill.R;
        var fillG = (float)fill.G;
        var fillB = (float)fill.B;
        var trkR = isDark ? Lerp(fillR, 148f, 0.30f) : Lerp(fillR, 100f, 0.25f);
        var trkG = isDark ? Lerp(fillG, 163f, 0.30f) : Lerp(fillG, 116f, 0.25f);
        var trkB = isDark ? Lerp(fillB, 184f, 0.30f) : Lerp(fillB, 139f, 0.25f);

        for (var i = 0; i < trackSteps; i++)
        {
            var a = (i + 1) / (float)trackSteps;
            SetPalette(palette, trackStart + i, Lerp(fillR, trkR, a), Lerp(fillG, trkG, a), Lerp(fillB, trkB, a));
        }

        for (var i = 0; i < arcSteps; i++)
        {
            var a = (i + 1) / (float)arcSteps;
            SetPalette(palette, arcStart + i, Lerp(fillR, spinnerRgb.R, a), Lerp(fillG, spinnerRgb.G, a), Lerp(fillB, spinnerRgb.B, a));
        }

        var pixelCount = w * h;
        var compositedRgb = new int[pixelCount];
        var colorCounts = new Dictionary<int, int>(256);

        for (var p = 0; p < pixelCount; p++)
        {
            var off = p * 4;
            var alpha = baseRgba[off + 3];
            if (alpha < 28)
            {
                compositedRgb[p] = -1;
                continue;
            }

            int r = baseRgba[off];
            int g = baseRgba[off + 1];
            int b = baseRgba[off + 2];
            if (alpha < 255)
            {
                var af = alpha / 255f;
                r = Math.Clamp((int)MathF.Round(Lerp(matteR, r, af)), 0, 255);
                g = Math.Clamp((int)MathF.Round(Lerp(matteG, g, af)), 0, 255);
                b = Math.Clamp((int)MathF.Round(Lerp(matteB, b, af)), 0, 255);
            }

            var rgbKey = (r << 16) | (g << 8) | b;
            compositedRgb[p] = rgbKey;
            colorCounts.TryGetValue(rgbKey, out var c);
            colorCounts[rgbKey] = c + 1;
        }

        var topColors = colorCounts
            .OrderByDescending(static kv => kv.Value)
            .Take(trackStart - 1)
            .Select(static kv => kv.Key)
            .ToArray();

        var exactMap = new Dictionary<int, byte>(topColors.Length);
        var usedBaseSlots = Math.Min(topColors.Length, trackStart - 1);
        for (var i = 0; i < usedBaseSlots; i++)
        {
            var rgb = topColors[i];
            var idx = (byte)(i + 1);
            SetPalette(palette, idx, (rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);
            exactMap[rgb] = idx;
        }

        var baseIndexed = new byte[pixelCount];
        for (var p = 0; p < pixelCount; p++)
        {
            var rgbKey = compositedRgb[p];
            if (rgbKey < 0)
            {
                baseIndexed[p] = 0;
                continue;
            }

            if (!exactMap.TryGetValue(rgbKey, out var idx))
            {
                idx = FindNearestPaletteIndex(
                    palette,
                    1,
                    usedBaseSlots,
                    (rgbKey >> 16) & 0xFF,
                    (rgbKey >> 8) & 0xFF,
                    rgbKey & 0xFF);
                exactMap[rgbKey] = idx;
            }

            baseIndexed[p] = idx;
        }

        var spinCx = 12.5f * scale;
        var spinCy = h * 0.5f;
        const float spinR = 8.2f;
        const float halfStroke = 1.45f;
        const float arcSweep = 1.35f * MathF.PI;
        var arcEndX = spinR * MathF.Cos(arcSweep);
        var arcEndY = spinR * MathF.Sin(arcSweep);

        var minPx = Math.Max(0, (int)MathF.Floor(spinCx - spinR - halfStroke - 2f));
        var maxPx = Math.Min(w, (int)MathF.Ceiling(spinCx + spinR + halfStroke + 2f));
        var minPy = Math.Max(0, (int)MathF.Floor(spinCy - spinR - halfStroke - 2f));
        var maxPy = Math.Min(h, (int)MathF.Ceiling(spinCy + spinR + halfStroke + 2f));

        using var encoder = new AnimatedGifEncoder(w, h, palette, transparentIndex: 0, loopCount: 0, enableLoop: true);
        var framePixels = new byte[pixelCount];

        for (var f = 0; f < frames; f++)
        {
            Array.Copy(baseIndexed, framePixels, pixelCount);

            var rot = (f / (float)frames) * 2f * MathF.PI;
            var cosR = MathF.Cos(rot);
            var sinR = MathF.Sin(rot);

            for (var py = minPy; py < maxPy; py++)
            {
                var dy = (py + 0.5f) - spinCy;
                var row = py * w;
                for (var px = minPx; px < maxPx; px++)
                {
                    var dx = (px + 0.5f) - spinCx;
                    var dist = MathF.Sqrt((dx * dx) + (dy * dy));
                    if (dist < spinR - halfStroke - 1.5f || dist > spinR + halfStroke + 1.5f)
                    {
                        continue;
                    }

                    var trackCov = Math.Clamp(0.5f - (MathF.Abs(dist - spinR) - halfStroke), 0f, 1f);

                    var lx = (dx * cosR) + (dy * sinR);
                    var ly = (-dx * sinR) + (dy * cosR);
                    var theta = MathF.Atan2(ly, lx);
                    if (theta < 0f)
                    {
                        theta += 2f * MathF.PI;
                    }

                    float distToArc;
                    if (theta <= arcSweep)
                    {
                        distToArc = MathF.Abs(dist - spinR);
                    }
                    else
                    {
                        var d0 = ((lx - spinR) * (lx - spinR)) + (ly * ly);
                        var d1 = ((lx - arcEndX) * (lx - arcEndX)) + ((ly - arcEndY) * (ly - arcEndY));
                        distToArc = MathF.Sqrt(MathF.Min(d0, d1));
                    }

                    var arcCov = Math.Clamp(0.5f - (distToArc - halfStroke), 0f, 1f);
                    var headFactor = theta <= arcSweep
                        ? Math.Clamp(0.22f + (0.78f * (theta / arcSweep)), 0.22f, 1f)
                        : (distToArc <= halfStroke + 1.2f && ((lx - arcEndX) * (lx - arcEndX)) + ((ly - arcEndY) * (ly - arcEndY)) < ((lx - spinR) * (lx - spinR)) + (ly * ly)
                            ? 1f
                            : 0.22f);
                    var effArc = arcCov * headFactor;

                    if (effArc >= 0.04f)
                    {
                        var aIdx = Math.Clamp((int)MathF.Round((effArc * arcSteps) - 1f), 0, arcSteps - 1);
                        framePixels[row + px] = (byte)(arcStart + aIdx);
                    }
                    else if (trackCov >= 0.04f)
                    {
                        var tIdx = Math.Clamp((int)MathF.Round((trackCov * trackSteps) - 1f), 0, trackSteps - 1);
                        framePixels[row + px] = (byte)(trackStart + tIdx);
                    }
                }
            }

            encoder.AddFrame(0, 0, w, h, framePixels, delayCs);
        }

        return encoder.Finish();
    }

    private static void SampleBilinearRgba(
        byte[] rgba,
        int w,
        int h,
        float x,
        float y,
        out float r,
        out float g,
        out float b,
        out float a)
    {
        if (x < -1f || y < -1f || x >= w || y >= h)
        {
            r = g = b = a = 0f;
            return;
        }

        var x0 = (int)MathF.Floor(x);
        var y0 = (int)MathF.Floor(y);
        var fx = x - x0;
        var fy = y - y0;

        float pr = 0f, pg = 0f, pb = 0f, pa = 0f;
        AccumulateSample(rgba, w, h, x0, y0, (1f - fx) * (1f - fy), ref pr, ref pg, ref pb, ref pa);
        AccumulateSample(rgba, w, h, x0 + 1, y0, fx * (1f - fy), ref pr, ref pg, ref pb, ref pa);
        AccumulateSample(rgba, w, h, x0, y0 + 1, (1f - fx) * fy, ref pr, ref pg, ref pb, ref pa);
        AccumulateSample(rgba, w, h, x0 + 1, y0 + 1, fx * fy, ref pr, ref pg, ref pb, ref pa);

        a = Math.Clamp(pa, 0f, 1f);
        if (a > 0.001f)
        {
            r = Math.Clamp(pr / a, 0f, 255f);
            g = Math.Clamp(pg / a, 0f, 255f);
            b = Math.Clamp(pb / a, 0f, 255f);
        }
        else
        {
            r = g = b = 0f;
        }

        static void AccumulateSample(
            byte[] data,
            int width,
            int height,
            int sx,
            int sy,
            float weight,
            ref float accR,
            ref float accG,
            ref float accB,
            ref float accA)
        {
            if (sx < 0 || sy < 0 || sx >= width || sy >= height)
            {
                return;
            }

            var off = ((sy * width) + sx) * 4;
            var sa = data[off + 3] / 255f;
            var wA = weight * sa;
            accR += data[off] * wA;
            accG += data[off + 1] * wA;
            accB += data[off + 2] * wA;
            accA += wA;
        }
    }

    private static float EaseOutCubic(float t)
    {
        var inv = 1f - Math.Clamp(t, 0f, 1f);
        return 1f - (inv * inv * inv);
    }

    private static float EaseOutBack(float t, float overshoot = 1.5f)
    {
        var c = Math.Clamp(t, 0f, 1f) - 1f;
        return 1f + ((overshoot + 1f) * c * c * c) + (overshoot * c * c);
    }

    private static byte FindNearestPaletteIndex(byte[] palette, int start, int count, int r, int g, int b)
    {
        var bestIdx = start;
        var bestDist = int.MaxValue;
        var end = start + count;
        for (var i = start; i < end; i++)
        {
            var off = i * 3;
            var dr = r - palette[off];
            var dg = g - palette[off + 1];
            var db = b - palette[off + 2];
            var d = (dr * dr) + (dg * dg) + (db * db);
            if (d < bestDist)
            {
                bestDist = d;
                bestIdx = i;
                if (d == 0)
                {
                    break;
                }
            }
        }

        return (byte)bestIdx;
    }

    private static (int Width, int Height, byte[] Rgba) DecodeRgbaPng(byte[] pngBytes)
    {
        if (pngBytes.Length < 33 || pngBytes[0] != 0x89 || pngBytes[1] != 0x50 || pngBytes[2] != 0x4E || pngBytes[3] != 0x47)
        {
            throw new InvalidDataException("Invalid PNG header.");
        }

        var pos = 8;
        var width = 0;
        var height = 0;
        byte bitDepth = 8;
        byte colorType = 6;
        using var idatCompressed = new MemoryStream();

        while (pos + 12 <= pngBytes.Length)
        {
            var len = BinaryPrimitives.ReadInt32BigEndian(pngBytes.AsSpan(pos, 4));
            var type = Encoding.ASCII.GetString(pngBytes, pos + 4, 4);
            var dataStart = pos + 8;
            if (len < 0 || dataStart + len + 4 > pngBytes.Length)
            {
                break;
            }

            if (type == "IHDR" && len >= 13)
            {
                width = BinaryPrimitives.ReadInt32BigEndian(pngBytes.AsSpan(dataStart, 4));
                height = BinaryPrimitives.ReadInt32BigEndian(pngBytes.AsSpan(dataStart + 4, 4));
                bitDepth = pngBytes[dataStart + 8];
                colorType = pngBytes[dataStart + 9];
            }
            else if (type == "IDAT" && len > 0)
            {
                idatCompressed.Write(pngBytes, dataStart, len);
            }
            else if (type == "IEND")
            {
                break;
            }

            pos = dataStart + len + 4;
        }

        if (width <= 0 || height <= 0 || bitDepth != 8 || (colorType != 6 && colorType != 2))
        {
            throw new NotSupportedException($"Unsupported PNG format ({width}x{height}, depth={bitDepth}, type={colorType}).");
        }

        var bpp = colorType == 6 ? 4 : 3;
        var stride = width * bpp;
        var rawLen = (stride + 1) * height;
        var raw = new byte[rawLen];

        idatCompressed.Position = 0;
        using (var zlib = new ZLibStream(idatCompressed, CompressionMode.Decompress))
        {
            var readTotal = 0;
            while (readTotal < rawLen)
            {
                var n = zlib.Read(raw, readTotal, rawLen - readTotal);
                if (n <= 0)
                {
                    break;
                }

                readTotal += n;
            }
        }

        var recon = new byte[height * stride];
        for (var y = 0; y < height; y++)
        {
            var srcRow = y * (stride + 1);
            var filter = raw[srcRow];
            var dstRow = y * stride;
            var prevRow = (y - 1) * stride;

            for (var x = 0; x < stride; x++)
            {
                var cur = raw[srcRow + 1 + x];
                var a = x >= bpp ? recon[dstRow + x - bpp] : 0;
                var b = y > 0 ? recon[prevRow + x] : 0;
                var c = (x >= bpp && y > 0) ? recon[prevRow + x - bpp] : 0;

                recon[dstRow + x] = filter switch
                {
                    0 => cur,
                    1 => unchecked((byte)(cur + a)),
                    2 => unchecked((byte)(cur + b)),
                    3 => unchecked((byte)(cur + ((a + b) >> 1))),
                    4 => unchecked((byte)(cur + PaethPredictor(a, b, c))),
                    _ => cur,
                };
            }
        }

        if (bpp == 4)
        {
            return (width, height, recon);
        }

        var rgba = new byte[width * height * 4];
        for (var i = 0; i < width * height; i++)
        {
            rgba[i * 4] = recon[i * 3];
            rgba[(i * 4) + 1] = recon[(i * 3) + 1];
            rgba[(i * 4) + 2] = recon[(i * 3) + 2];
            rgba[(i * 4) + 3] = 255;
        }

        return (width, height, rgba);
    }

    private static int PaethPredictor(int a, int b, int c)
    {
        var p = a + b - c;
        var pa = Math.Abs(p - a);
        var pb = Math.Abs(p - b);
        var pc = Math.Abs(p - c);
        if (pa <= pb && pa <= pc)
        {
            return a;
        }

        return pb <= pc ? b : c;
    }

    private static string ShortHash(string text)
    {
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(Encoding.UTF8.GetBytes(text), hash);
        return Convert.ToHexString(hash[..6]).ToLowerInvariant();
    }

    private static float Lerp(float a, float b, float t) => a + ((b - a) * Math.Clamp(t, 0f, 1f));

    private static void SetPalette(byte[] palette, int index, float r, float g, float b)
    {
        var off = index * 3;
        palette[off] = (byte)Math.Clamp((int)MathF.Round(r), 0, 255);
        palette[off + 1] = (byte)Math.Clamp((int)MathF.Round(g), 0, 255);
        palette[off + 2] = (byte)Math.Clamp((int)MathF.Round(b), 0, 255);
    }

    private static byte[] EncodeRgbaPng(byte[] rgba, int width, int height)
    {
        using var ms = new MemoryStream(128);
        ms.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);

        Span<byte> ihdr = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr[0..4], width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr[4..8], height);
        ihdr[8] = 8;
        ihdr[9] = 6;
        ihdr[10] = 0;
        ihdr[11] = 0;
        ihdr[12] = 0;
        WritePngChunk(ms, "IHDR", ihdr);

        using var idatMs = new MemoryStream();
        using (var zlib = new ZLibStream(idatMs, CompressionLevel.Optimal, leaveOpen: true))
        {
            var stride = width * 4;
            for (var y = 0; y < height; y++)
            {
                zlib.WriteByte(0);
                zlib.Write(rgba, y * stride, stride);
            }
        }

        WritePngChunk(ms, "IDAT", idatMs.ToArray());
        WritePngChunk(ms, "IEND", []);
        return ms.ToArray();
    }

    private static void WritePngChunk(Stream stream, string type, ReadOnlySpan<byte> data)
    {
        Span<byte> lenBytes = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(lenBytes, data.Length);
        stream.Write(lenBytes);

        Span<byte> typeBytes = stackalloc byte[4];
        Encoding.ASCII.GetBytes(type, typeBytes);
        stream.Write(typeBytes);
        if (!data.IsEmpty)
        {
            stream.Write(data);
        }

        var crc = 0xFFFFFFFFu;
        crc = UpdateCrc(crc, typeBytes);
        crc = UpdateCrc(crc, data);
        crc ^= 0xFFFFFFFFu;

        Span<byte> crcBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crcBytes, crc);
        stream.Write(crcBytes);
    }

    private static uint UpdateCrc(uint crc, ReadOnlySpan<byte> bytes)
    {
        for (var i = 0; i < bytes.Length; i++)
        {
            crc = CrcTable[(crc ^ bytes[i]) & 0xFF] ^ (crc >> 8);
        }

        return crc;
    }

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? (0xEDB88320u ^ (c >> 1)) : (c >> 1);
            }

            table[n] = c;
        }

        return table;
    }
}

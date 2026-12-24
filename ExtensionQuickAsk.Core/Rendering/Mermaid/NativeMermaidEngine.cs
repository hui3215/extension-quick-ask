using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using ExtensionQuickAsk.Core.Charts;
using ExtensionQuickAsk.Core.Localization;

namespace ExtensionQuickAsk.Core.Rendering.Mermaid;

public sealed record NativeMermaidRenderResult(
    bool Success,
    byte[]? PngBytes,
    string DiagramType,
    MermaidDiagramFamily Family,
    bool WasLenientRepaired,
    LenientRepairResult? RepairResult,
    SanitizedMermaidConfig Config,
    string AccessibleAltText,
    double ElapsedMs,
    int LogicalWidth = 0,
    int LogicalHeight = 0,
    int NodeCount = 0,
    int EdgeCount = 0,
    string? ErrorMessage = null,
    int? ErrorLine = null,
    byte[]? ErrorCardPngBytes = null);

/// <summary>
/// Unified 100% native Direct2D + DirectWrite + WIC Mermaid rendering orchestrator (Spec §5 &amp; §12).
/// Supports all 35 official Mermaid 13.0.0 diagram plugins across Families A–H (+ ZenUML) with
/// zero WebView, strict-first + deterministic lenient repair (L1–L11/L99), Fluent 2 theming,
/// accessibility alt-text synthesis, bounded-concurrency LIFO scheduling, and local telemetry.
/// </summary>
public sealed class NativeMermaidEngine : IDisposable
{
    public const string EngineVersion = "native-d2d-v1";
    public const int MaxTextSize = SanitizedMermaidConfig.HardMaxTextSize;

    private readonly DiagramRenderScheduler _scheduler;
    private readonly RenderTelemetryService? _telemetry;

    public NativeMermaidEngine(
        RenderTelemetryService? telemetry = null,
        int maxConcurrency = 2)
    {
        _telemetry = telemetry;
        _scheduler = new DiagramRenderScheduler(maxConcurrency);
    }

    public RenderTelemetryService? Telemetry => _telemetry;

    public NativeMermaidRenderResult Render(
        string source,
        bool isDark,
        bool enableLenientMode = true,
        float dpiScale = 2.0f,
        ChartColor? accentOverride = null,
        CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        cancellationToken.ThrowIfCancellationRequested();

        if (string.IsNullOrWhiteSpace(source))
        {
            sw.Stop();
            var emptyErr = CoreStrings.MermaidEmptyContent;
            var errCard = RenderErrorCard(emptyErr, 1, MermaidFluentTheme.Resolve(isDark, accentOverride), dpiScale);
            _telemetry?.RecordNativeRender("unknown", success: false, wasLenientRepaired: false, sw.Elapsed.TotalMilliseconds);
            return new NativeMermaidRenderResult(
                Success: false,
                PngBytes: null,
                DiagramType: "unknown",
                Family: MermaidDiagramFamily.Info,
                WasLenientRepaired: false,
                RepairResult: null,
                Config: SanitizedMermaidConfig.Empty,
                AccessibleAltText: emptyErr,
                ElapsedMs: sw.Elapsed.TotalMilliseconds,
                ErrorMessage: emptyErr,
                ErrorLine: 1,
                ErrorCardPngBytes: errCard);
        }

        if (source.Length > MaxTextSize)
        {
            sw.Stop();
            var limitErr = CoreStrings.MermaidTextTooLarge(source.Length, MaxTextSize);
            var errCard = RenderErrorCard(limitErr, 1, MermaidFluentTheme.Resolve(isDark, accentOverride), dpiScale);
            _telemetry?.RecordNativeRender("oversized", success: false, wasLenientRepaired: false, sw.Elapsed.TotalMilliseconds);
            return new NativeMermaidRenderResult(
                Success: false,
                PngBytes: null,
                DiagramType: "oversized",
                Family: MermaidDiagramFamily.Info,
                WasLenientRepaired: false,
                RepairResult: null,
                Config: SanitizedMermaidConfig.Empty,
                AccessibleAltText: limitErr,
                ElapsedMs: sw.Elapsed.TotalMilliseconds,
                ErrorMessage: limitErr,
                ErrorLine: 1,
                ErrorCardPngBytes: errCard);
        }

        // Strict attempt first: valid Mermaid diagrams never touch lenient repair and stay byte-identical
        if (TryRenderStrict(source, isDark, dpiScale, accentOverride, cancellationToken, out var strictOut, out var strictDetection, out var strictError, out var strictErrLine) &&
            strictOut is not null &&
            strictDetection is not null)
        {
            sw.Stop();
            var alt = BuildAccessibleAltText(strictDetection, strictOut);
            _telemetry?.RecordNativeRender(strictDetection.CanonicalType, success: true, wasLenientRepaired: false, sw.Elapsed.TotalMilliseconds);
            return new NativeMermaidRenderResult(
                Success: true,
                PngBytes: strictOut.PngBytes,
                DiagramType: strictDetection.CanonicalType,
                Family: strictDetection.Family,
                WasLenientRepaired: false,
                RepairResult: null,
                Config: strictDetection.Config,
                AccessibleAltText: alt,
                ElapsedMs: sw.Elapsed.TotalMilliseconds,
                LogicalWidth: strictOut.LogicalWidth,
                LogicalHeight: strictOut.LogicalHeight,
                NodeCount: strictOut.NodeCount,
                EdgeCount: strictOut.EdgeCount);
        }

        // Lenient repair loop (up to MaxRepairRounds rounds) when strict parse fails
        if (enableLenientMode)
        {
            var working = source;
            var allEdits = new List<LenientRepairEdit>();
            var lastErrLine = strictErrLine;
            var lastError = strictError;

            for (var round = 0; round < MermaidLenientRepairer.MaxRepairRounds; round++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var repaired = MermaidLenientRepairer.Repair(working, lastErrLine);
                if (!repaired.WasRepaired || string.Equals(repaired.RepairedSource, working, StringComparison.Ordinal))
                {
                    break;
                }

                allEdits.AddRange(repaired.Edits);
                working = repaired.RepairedSource;

                if (TryRenderStrict(working, isDark, dpiScale, accentOverride, cancellationToken, out var repairedOut, out var repairedDet, out lastError, out lastErrLine) &&
                    repairedOut is not null &&
                    repairedDet is not null)
                {
                    sw.Stop();
                    var combinedRepair = new LenientRepairResult(working, allEdits);
                    var alt = BuildAccessibleAltText(repairedDet, repairedOut);
                    _telemetry?.RecordNativeRender(repairedDet.CanonicalType, success: true, wasLenientRepaired: true, sw.Elapsed.TotalMilliseconds);
                    return new NativeMermaidRenderResult(
                        Success: true,
                        PngBytes: repairedOut.PngBytes,
                        DiagramType: repairedDet.CanonicalType,
                        Family: repairedDet.Family,
                        WasLenientRepaired: true,
                        RepairResult: combinedRepair,
                        Config: repairedDet.Config,
                        AccessibleAltText: alt,
                        ElapsedMs: sw.Elapsed.TotalMilliseconds,
                        LogicalWidth: repairedOut.LogicalWidth,
                        LogicalHeight: repairedOut.LogicalHeight,
                        NodeCount: repairedOut.NodeCount,
                        EdgeCount: repairedOut.EdgeCount);
                }
            }

            strictError = lastError ?? strictError;
            strictErrLine = lastErrLine ?? strictErrLine;
        }

        sw.Stop();
        var fallbackType = strictDetection?.CanonicalType ?? "unknown";
        var fallbackFamily = strictDetection?.Family ?? MermaidDiagramFamily.Info;
        var finalError = strictError ?? CoreStrings.MermaidUnsupportedOrInvalidHeader;
        var theme = MermaidFluentTheme.Resolve(isDark, accentOverride, strictDetection?.Config.ThemeVariables);
        var errorCardPng = RenderErrorCard(finalError, strictErrLine, theme, dpiScale);
        _telemetry?.RecordNativeRender(fallbackType, success: false, wasLenientRepaired: false, sw.Elapsed.TotalMilliseconds);

        return new NativeMermaidRenderResult(
            Success: false,
            PngBytes: null,
            DiagramType: fallbackType,
            Family: fallbackFamily,
            WasLenientRepaired: false,
            RepairResult: null,
            Config: strictDetection?.Config ?? SanitizedMermaidConfig.Empty,
            AccessibleAltText: $"{CoreStrings.MermaidRenderErrorTitle}: {finalError}",
            ElapsedMs: sw.Elapsed.TotalMilliseconds,
            ErrorMessage: finalError,
            ErrorLine: strictErrLine,
            ErrorCardPngBytes: errorCardPng);
    }

    public Task<NativeMermaidRenderResult> RenderAsync(
        string source,
        bool isDark,
        bool enableLenientMode = true,
        float dpiScale = 2.0f,
        ChartColor? accentOverride = null,
        CancellationToken cancellationToken = default)
    {
        return _scheduler.EnqueueAsync(
            ct => Task.FromResult(Render(source, isDark, enableLenientMode, dpiScale, accentOverride, ct)),
            cancellationToken);
    }

    public async Task<byte[]?> RenderPngAsync(
        string source,
        bool isDark,
        bool enableLenientMode,
        CancellationToken cancellationToken = default)
    {
        var result = await RenderAsync(source, isDark, enableLenientMode, dpiScale: 2.0f, accentOverride: null, cancellationToken).ConfigureAwait(false);
        return result.Success ? result.PngBytes : null;
    }

    public static byte[] RenderErrorCard(
        string message,
        int? lineNumber,
        MermaidFluentTheme theme,
        float dpiScale = 2.0f)
    {
        const int w = 520;
        const int h = 112;
        using var canvas = DiagramCanvasFactory.CreateDiagramCanvas(w, h, dpiScale);
        canvas.Clear(theme.CanvasBackground);

        var card = new ChartRect(12f, 12f, w - 24f, h - 24f);
        canvas.FillRoundedRect(card, ChartCornerRadius.Uniform(8f), theme.ErrorFill);
        canvas.StrokeRoundedRect(card, ChartCornerRadius.Uniform(8f), new ChartStrokeStyle(theme.ErrorStroke, 1.4f));
        canvas.FillRoundedRect(new ChartRect(card.Left, card.Top, 4f, card.Height), ChartCornerRadius.Uniform(2f), theme.ErrorStroke);

        var heading = lineNumber is int ln
            ? string.Create(CultureInfo.InvariantCulture, $"{CoreStrings.MermaidRenderErrorTitle} (Line {ln})")
            : CoreStrings.MermaidRenderErrorTitle;
        canvas.DrawText(heading, card.Left + 16f, card.Top + 14f, new ChartFont("Segoe UI", 12.5f, Bold: true), theme.ErrorText, ChartTextAlign.Left, ChartVerticalAlign.Top);

        var bodyRect = new ChartRect(card.Left + 16f, card.Top + 38f, card.Width - 28f, card.Height - 46f);
        canvas.DrawTextLayout(
            message,
            bodyRect,
            new ChartFont("Segoe UI", 11.5f, Bold: false),
            theme.TextPrimary,
            new DiagramTextLayoutOptions(MaxWidth: bodyRect.Width, WordWrap: true, HorizontalAlign: ChartTextAlign.Left, VerticalAlign: ChartVerticalAlign.Top));

        return canvas.EncodePng();
    }

    public void Dispose() => _scheduler.Dispose();

    private static bool TryRenderStrict(
        string source,
        bool isDark,
        float dpiScale,
        ChartColor? accentOverride,
        CancellationToken ct,
        out MermaidDiagramCanvasOutput? output,
        out MermaidDetectionResult? detection,
        out string? errorMessage,
        out int? errorLine)
    {
        output = null;
        errorMessage = null;
        errorLine = null;
        ct.ThrowIfCancellationRequested();

        detection = MermaidDetector.Detect(source);
        if (detection is null)
        {
            errorMessage = CoreStrings.MermaidUnsupportedOrInvalidHeader;
            errorLine = 1;
            return false;
        }

        try
        {
            var theme = MermaidFluentTheme.Resolve(isDark, accentOverride, detection.Config.ThemeVariables);
            output = detection.Family switch
            {
                MermaidDiagramFamily.HierarchicalDagre or MermaidDiagramFamily.ElkLayered =>
                    HierarchicalFamilyRenderer.Render(HierarchicalFamilyRenderer.Parse(detection), theme, detection.Config, dpiScale),
                MermaidDiagramFamily.ForceDirected =>
                    ForceDirectedFamilyRenderer.ParseAndRender(detection, theme, dpiScale),
                MermaidDiagramFamily.SequenceAndGrid or MermaidDiagramFamily.ZenUml =>
                    SequenceAndGridFamilyRenderer.ParseAndRender(detection, theme, dpiScale),
                MermaidDiagramFamily.Charts =>
                    ChartsFamilyRenderer.ParseAndRender(detection, theme, dpiScale),
                MermaidDiagramFamily.Timeline or MermaidDiagramFamily.Info =>
                    TimelineAndTreeFamilyRenderer.ParseAndRender(detection, theme, dpiScale),
                _ => throw new MermaidParseException(1, $"Unsupported diagram family '{detection.Family}'."),
            };

            return output.PngBytes is { Length: > 100 };
        }
        catch (MermaidParseException mpe)
        {
            errorMessage = mpe.Message;
            errorLine = mpe.LineNumber;
            return false;
        }
        catch (JsonException je)
        {
            errorMessage = je.Message;
            errorLine = (int?)je.LineNumber ?? 1;
            return false;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            errorMessage = ex.Message;
            errorLine = 1;
            return false;
        }
    }

    private static string BuildAccessibleAltText(MermaidDetectionResult detection, MermaidDiagramCanvasOutput output)
    {
        if (!string.IsNullOrWhiteSpace(detection.AccTitle) && !string.IsNullOrWhiteSpace(detection.AccDescr))
        {
            return $"{detection.AccTitle}: {detection.AccDescr}";
        }

        if (!string.IsNullOrWhiteSpace(detection.AccTitle))
        {
            return detection.AccTitle!;
        }

        if (!string.IsNullOrWhiteSpace(detection.AccDescr))
        {
            return detection.AccDescr!;
        }

        if (!string.IsNullOrWhiteSpace(detection.Config.Title))
        {
            return string.Create(
                CultureInfo.InvariantCulture,
                $"{detection.Config.Title} ({detection.CanonicalType}: {output.NodeCount} nodes, {output.EdgeCount} edges)");
        }

        return string.Create(
            CultureInfo.InvariantCulture,
            $"{detection.CanonicalType}: {output.NodeCount} nodes, {output.EdgeCount} edges");
    }
}

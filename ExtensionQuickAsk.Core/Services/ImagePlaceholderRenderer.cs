using System.Collections.Concurrent;
using System.Globalization;
using ExtensionQuickAsk.Core.Charts;
using ExtensionQuickAsk.Core.Localization;

namespace ExtensionQuickAsk.Core.Services;

/// <summary>
/// Renders animated SVG-style loading spinner GIFs (synthesized directly from the canonical SVG
/// specification so rotation and pulse animations play natively in WinUI 3 <c>BitmapImage</c>)
/// and Fluent 2 error placeholder PNG cards for slow or failed images inside PowerToys Command Palette.
/// </summary>
public static class ImagePlaceholderRenderer
{
    public const int DefaultBlockWidth = 560;
    public const int DefaultBlockHeight = 240;
    public const int DefaultCompactWidth = 220;
    public const int DefaultCompactHeight = 130;

    public const int DefaultSpinnerBlockSize = 160;
    public const int DefaultSpinnerCompactSize = 96;
    public const int DefaultMermaidSpinnerSize = 120;

    public const int SpinnerFrameCount = 120;
    public const ushort SpinnerFrameDelayCentiseconds = 5; // 50ms -> 20fps, 120 frames = 6.0s = LCM(1.5s, 1.2s)

    private const int MinWidth = 140;
    private const int MaxWidth = 560;
    private const int MinHeight = 96;
    private const int MaxHeight = 320;
    private const int MinSpinnerSize = 64;
    private const int MaxSpinnerSize = 256;

    private const int TrackPaletteStart = 1;
    private const int TrackPaletteCount = 16;
    private const int DotPaletteStart = TrackPaletteStart + TrackPaletteCount; // 17
    private const int DotPaletteCount = 32;
    private const int ArcPaletteStart = DotPaletteStart + DotPaletteCount; // 49
    private const int ArcHueBuckets = 23;
    private const int ArcAlphaSteps = 9; // 49 + 23 * 9 = 256

    private static readonly ConcurrentDictionary<(int Size, bool IsDark), byte[]> SpinnerGifCache = new();

    /// <summary>
    /// Canonical SVG loading spinner design (160x160 rotating gradient arc + pulsing center dot).
    /// </summary>
    public const string LoadingSpinnerSvg = """
        <svg xmlns="http://www.w3.org/2000/svg"
             viewBox="0 0 160 160" width="160" height="160">
          <defs>
            <linearGradient id="g" x1="0" y1="0" x2="1" y2="1">
              <stop offset="0%" stop-color="#60A5FA"/>
              <stop offset="55%" stop-color="#818CF8"/>
              <stop offset="100%" stop-color="#22D3EE"/>
            </linearGradient>
          </defs>

          <circle cx="80" cy="80" r="53"
                  fill="none" stroke="#64748B"
                  stroke-width="5" opacity=".25"/>

          <circle cx="80" cy="80" r="53"
                  fill="none" stroke="url(#g)"
                  stroke-width="5" stroke-linecap="round"
                  stroke-dasharray="90 243">
            <animateTransform attributeName="transform"
              type="rotate" from="0 80 80"
              to="360 80 80" dur="1.5s"
              repeatCount="indefinite"/>
          </circle>

          <circle cx="80" cy="80" r="7" fill="#60A5FA">
            <animate attributeName="r"
              values="5;9;5" dur="1.2s"
              repeatCount="indefinite"/>
            <animate attributeName="opacity"
              values=".6;1;.6" dur="1.2s"
              repeatCount="indefinite"/>
          </circle>
        </svg>
        """;

    public static string RenderLoadingSvg() => LoadingSpinnerSvg;

    public static int ResolveLoadingSpinnerSize(
        int? widthHint,
        int? heightHint,
        bool isCompactContext,
        string? remoteUrl = null)
    {
        var defaultCap = isCompactContext ? DefaultSpinnerCompactSize : DefaultSpinnerBlockSize;
        var inferredWidth = widthHint;
        if (!inferredWidth.HasValue && !string.IsNullOrWhiteSpace(remoteUrl))
        {
            inferredWidth = TryReadUrlWidthHint(remoteUrl);
        }

        int? explicitMin = (inferredWidth, heightHint) switch
        {
            (int w, int h) => Math.Min(w, h),
            (int w, null) => w,
            (null, int h) => h,
            _ => null,
        };

        var target = explicitMin.HasValue
            ? Math.Clamp(explicitMin.Value, MinSpinnerSize, defaultCap)
            : defaultCap;

        // Snap to 8px buckets for higher memory & disk cache reuse
        return Math.Clamp((int)Math.Round(target / 8.0) * 8, MinSpinnerSize, defaultCap);
    }

    /// <summary>
    /// Renders (and memoizes) a seamless transparent GIF89a animation faithfully reproducing
    /// <see cref="LoadingSpinnerSvg"/> (1.5s rotating gradient arc + 1.2s pulsing center dot,
    /// 6.0s exact LCM loop at 20 fps) with theme-calibrated edge matting for crisp WinUI 3 display.
    /// </summary>
    public static byte[] RenderLoadingSpinnerGif(int logicalSize = DefaultSpinnerBlockSize, bool isDark = true)
    {
        var size = Math.Clamp(logicalSize, 48, MaxSpinnerSize);
        return SpinnerGifCache.GetOrAdd((size, isDark), static key => BuildSpinnerGifBytes(key.Size, key.IsDark));
    }

    public static bool EnsureLoadingSpinnerFile(string targetPath, int logicalSize, bool isDark)
    {
        if (string.IsNullOrWhiteSpace(targetPath))
        {
            return false;
        }

        if (File.Exists(targetPath))
        {
            try
            {
                if (new FileInfo(targetPath).Length > 64)
                {
                    return true;
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        try
        {
            var dir = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var bytes = RenderLoadingSpinnerGif(logicalSize, isDark);
            var tmp = $"{targetPath}.{Guid.NewGuid():N}.tmp";
            try
            {
                File.WriteAllBytes(tmp, bytes);
                File.Move(tmp, targetPath, overwrite: true);
                return true;
            }
            catch
            {
                try
                {
                    if (File.Exists(tmp))
                    {
                        File.Delete(tmp);
                    }
                }
                catch
                {
                }

                throw;
            }
        }
        catch
        {
            return File.Exists(targetPath);
        }
    }

    private static byte[] BuildSpinnerGifBytes(int size, bool isDark)
    {
        var (bgR, bgG, bgB) = isDark ? (32f, 32f, 32f) : (243f, 243f, 243f);
        var palette = BuildSpinnerPalette(bgR, bgG, bgB);

        const float svgViewport = 160f;
        const float center = 80f;
        const float ringRadius = 53f;
        const float halfStroke = 2.5f;
        const float arcSweepRad = 90f / ringRadius; // dasharray="90 243" on r=53 (circumference 333.01)
        const float trackOpacity = 0.25f;

        const float trackR = 100f; // #64748B
        const float trackG = 116f;
        const float trackB = 139f;

        var scaleToSvg = svgViewport / size;
        var pxStep = scaleToSvg;
        var invPxStep = 1f / pxStep;

        // Compute tight active ring bounding box to skip exterior transparent math while keeping every GIF
        // frame full size x size so WinRT BitmapDecoder always reports exact logical dimensions.
        var minPixel = Math.Max(0, (int)Math.Floor((center - (ringRadius + halfStroke + 2.5f)) * size / svgViewport));
        var maxPixel = Math.Min(size, (int)Math.Ceiling((center + (ringRadius + halfStroke + 2.5f)) * size / svgViewport));

        var arcEndX = ringRadius * MathF.Cos(arcSweepRad);
        var arcEndY = ringRadius * MathF.Sin(arcSweepRad);
        var outerRingSkip = ringRadius + halfStroke + pxStep;
        var innerRingSkip = ringRadius - halfStroke - pxStep;
        var maxDotSkip = 9f + pxStep;

        using var encoder = new AnimatedGifEncoder(size, size, palette, transparentIndex: 0, loopCount: 0);
        var framePixels = new byte[size * size];

        for (var frame = 0; frame < SpinnerFrameCount; frame++)
        {
            var t = frame * (SpinnerFrameDelayCentiseconds * 0.01f); // seconds

            // Arc rotation: 0 -> 360 deg in 1.5s clockwise
            var rotRad = (t / 1.5f) * (2f * MathF.PI);
            var cosRot = MathF.Cos(rotRad);
            var sinRot = MathF.Sin(rotRad);

            // Center dot pulse: r 5->9->5 and opacity 0.6->1.0->0.6 in 1.2s
            var pulsePhase = (t % 1.2f) / 1.2f;
            var tri = pulsePhase < 0.5f ? (pulsePhase * 2f) : ((1f - pulsePhase) * 2f);
            var dotRadius = 5f + (4f * tri);
            var dotOpacity = 0.6f + (0.4f * tri);

            Array.Clear(framePixels);

            for (var py = minPixel; py < maxPixel; py++)
            {
                var sy = (py + 0.5f) * scaleToSvg;
                var dy = sy - center;
                var dySq = dy * dy;
                var rowOffset = py * size;

                for (var px = minPixel; px < maxPixel; px++)
                {
                    var sx = (px + 0.5f) * scaleToSvg;
                    var dx = sx - center;
                    var distSq = (dx * dx) + dySq;

                    // Fast reject transparent exterior and transparent interior annulus
                    if (distSq > outerRingSkip * outerRingSkip)
                    {
                        continue;
                    }

                    if (distSq < innerRingSkip * innerRingSkip && distSq > maxDotSkip * maxDotSkip)
                    {
                        continue;
                    }

                    var dist = MathF.Sqrt(distSq);

                    // 1. Center pulsing dot (inside inner ring)
                    if (dist <= maxDotSkip)
                    {
                        var covDot = Math.Clamp(0.5f - ((dist - dotRadius) * invPxStep), 0f, 1f);
                        var alphaDot = covDot * dotOpacity;
                        if (alphaDot >= 0.03f)
                        {
                            var idx = DotPaletteStart + Math.Clamp((int)MathF.Round((alphaDot * DotPaletteCount) - 1f), 0, DotPaletteCount - 1);
                            framePixels[rowOffset + px] = (byte)idx;
                        }

                        continue;
                    }

                    // 2. Track circle (r=53, stroke-width=5, opacity=0.25)
                    var dTrack = MathF.Abs(dist - ringRadius) - halfStroke;
                    var covTrack = Math.Clamp(0.5f - (dTrack * invPxStep), 0f, 1f);
                    var alphaTrack = covTrack * trackOpacity;

                    // 3. Rotating gradient arc (r=53, stroke-width=5, round caps, dasharray="90 243")
                    // Transform screen offset into the unrotated circle's local frame
                    var lx = (dx * cosRot) + (dy * sinRot);
                    var ly = (-dx * sinRot) + (dy * cosRot);
                    var theta = MathF.Atan2(ly, lx);
                    if (theta < 0f)
                    {
                        theta += 2f * MathF.PI;
                    }

                    float distToArcCenterline;
                    if (theta <= arcSweepRad)
                    {
                        distToArcCenterline = MathF.Abs(dist - ringRadius);
                    }
                    else
                    {
                        var dStartSq = ((lx - ringRadius) * (lx - ringRadius)) + (ly * ly);
                        var dEndSq = ((lx - arcEndX) * (lx - arcEndX)) + ((ly - arcEndY) * (ly - arcEndY));
                        distToArcCenterline = MathF.Sqrt(MathF.Min(dStartSq, dEndSq));
                    }

                    var covArc = Math.Clamp(0.5f - ((distToArcCenterline - halfStroke) * invPxStep), 0f, 1f);

                    if (covArc <= 0.001f)
                    {
                        if (alphaTrack >= 0.02f)
                        {
                            var trackNorm = alphaTrack / trackOpacity;
                            var idx = TrackPaletteStart + Math.Clamp((int)MathF.Round((trackNorm * TrackPaletteCount) - 1f), 0, TrackPaletteCount - 1);
                            framePixels[rowOffset + px] = (byte)idx;
                        }

                        continue;
                    }

                    // Evaluate linearGradient g (x1=0,y1=0 -> x2=1,y2=1 on objectBoundingBox [-53,+53])
                    var u = (lx + ringRadius) / (2f * ringRadius);
                    var v = (ly + ringRadius) / (2f * ringRadius);
                    var gradT = Math.Clamp((u + v) * 0.5f, 0f, 1f);
                    var (arcR, arcG, arcB) = SampleSpinnerGradient(gradT);

                    // Composite arc over track over theme backdrop
                    var baseR = (trackR * alphaTrack) + (bgR * (1f - alphaTrack));
                    var baseG = (trackG * alphaTrack) + (bgG * (1f - alphaTrack));
                    var baseB = (trackB * alphaTrack) + (bgB * (1f - alphaTrack));

                    var outA = covArc + (alphaTrack * (1f - covArc));
                    if (outA < 0.03f)
                    {
                        continue;
                    }

                    var compR = (arcR * covArc) + (baseR * (1f - covArc));
                    var compG = (arcG * covArc) + (baseG * (1f - covArc));
                    var compB = (arcB * covArc) + (baseB * (1f - covArc));

                    var hueIdx = Math.Clamp((int)MathF.Round(gradT * (ArcHueBuckets - 1)), 0, ArcHueBuckets - 1);
                    framePixels[rowOffset + px] = MatchArcPaletteIndex(palette, compR, compG, compB, hueIdx);
                }
            }

            encoder.AddFrame(0, 0, size, size, framePixels, SpinnerFrameDelayCentiseconds);
        }

        return encoder.Finish();
    }

    private static byte[] BuildSpinnerPalette(float bgR, float bgG, float bgB)
    {
        var palette = new byte[256 * 3];

        // Index 0: transparent key color
        SetPaletteEntry(palette, 0, bgR, bgG, bgB);

        // Indices 1..16: #64748B track ramp (0..25% opacity over theme backdrop)
        for (var i = 0; i < TrackPaletteCount; i++)
        {
            var a = ((i + 1) / (float)TrackPaletteCount) * 0.25f;
            SetPaletteEntry(
                palette,
                TrackPaletteStart + i,
                (100f * a) + (bgR * (1f - a)),
                (116f * a) + (bgG * (1f - a)),
                (139f * a) + (bgB * (1f - a)));
        }

        // Indices 17..48: #60A5FA center pulsing dot ramp (0..100% opacity over theme backdrop)
        for (var i = 0; i < DotPaletteCount; i++)
        {
            var a = (i + 1) / (float)DotPaletteCount;
            SetPaletteEntry(
                palette,
                DotPaletteStart + i,
                (96f * a) + (bgR * (1f - a)),
                (165f * a) + (bgG * (1f - a)),
                (250f * a) + (bgB * (1f - a)));
        }

        // Indices 49..255: 23 gradient hues x 9 alpha matte steps
        for (var h = 0; h < ArcHueBuckets; h++)
        {
            var gradT = h / (float)(ArcHueBuckets - 1);
            var (gr, gg, gb) = SampleSpinnerGradient(gradT);
            for (var s = 0; s < ArcAlphaSteps; s++)
            {
                var a = (s + 1) / (float)ArcAlphaSteps;
                var idx = ArcPaletteStart + (h * ArcAlphaSteps) + s;
                SetPaletteEntry(
                    palette,
                    idx,
                    (gr * a) + (bgR * (1f - a)),
                    (gg * a) + (bgG * (1f - a)),
                    (gb * a) + (bgB * (1f - a)));
            }
        }

        return palette;
    }

    private static (float R, float G, float B) SampleSpinnerGradient(float t)
    {
        // 0%: #60A5FA (96, 165, 250) -> 55%: #818CF8 (129, 140, 248) -> 100%: #22D3EE (34, 211, 238)
        if (t <= 0.55f)
        {
            var k = t / 0.55f;
            return (
                96f + ((129f - 96f) * k),
                165f + ((140f - 165f) * k),
                250f + ((248f - 250f) * k));
        }
        else
        {
            var k = (t - 0.55f) / 0.45f;
            return (
                129f + ((34f - 129f) * k),
                140f + ((211f - 140f) * k),
                248f + ((238f - 248f) * k));
        }
    }

    private static byte MatchArcPaletteIndex(byte[] palette, float r, float g, float b, int hueIdx)
    {
        var bestIdx = ArcPaletteStart + (hueIdx * ArcAlphaSteps) + (ArcAlphaSteps - 1);
        var bestDist = float.MaxValue;

        var baseIdx = ArcPaletteStart + (hueIdx * ArcAlphaSteps);
        for (var s = 0; s < ArcAlphaSteps; s++)
        {
            var idx = baseIdx + s;
            var off = idx * 3;
            var dr = r - palette[off];
            var dg = g - palette[off + 1];
            var db = b - palette[off + 2];
            var d = (dr * dr) + (dg * dg) + (db * db);
            if (d < bestDist)
            {
                bestDist = d;
                bestIdx = idx;
            }
        }

        // Also check track ramp entries so low-coverage arc caps blend seamlessly into the track ring
        for (var i = 0; i < TrackPaletteCount; i++)
        {
            var idx = TrackPaletteStart + i;
            var off = idx * 3;
            var dr = r - palette[off];
            var dg = g - palette[off + 1];
            var db = b - palette[off + 2];
            var d = (dr * dr) + (dg * dg) + (db * db);
            if (d < bestDist)
            {
                bestDist = d;
                bestIdx = idx;
            }
        }

        return (byte)bestIdx;
    }

    private static void SetPaletteEntry(byte[] palette, int index, float r, float g, float b)
    {
        var off = index * 3;
        palette[off] = (byte)Math.Clamp((int)MathF.Round(r), 0, 255);
        palette[off + 1] = (byte)Math.Clamp((int)MathF.Round(g), 0, 255);
        palette[off + 2] = (byte)Math.Clamp((int)MathF.Round(b), 0, 255);
    }

    public static (int LogicalWidth, int LogicalHeight) ResolveDimensions(
        int? widthHint,
        int? heightHint,
        bool isCompactContext,
        string? remoteUrl = null)
    {
        var inferredWidth = widthHint;
        if (!inferredWidth.HasValue && !string.IsNullOrWhiteSpace(remoteUrl))
        {
            inferredWidth = TryReadUrlWidthHint(remoteUrl);
        }

        int width;
        int height;

        if (inferredWidth.HasValue && heightHint.HasValue)
        {
            width = Math.Clamp(inferredWidth.Value, MinWidth, MaxWidth);
            height = Math.Clamp(heightHint.Value, MinHeight, MaxHeight);
        }
        else if (inferredWidth.HasValue)
        {
            width = Math.Clamp(inferredWidth.Value, MinWidth, MaxWidth);
            var aspectRatio = isCompactContext ? 0.58 : 0.52;
            height = Math.Clamp((int)Math.Round(width * aspectRatio), MinHeight, DefaultBlockHeight);
        }
        else if (heightHint.HasValue)
        {
            height = Math.Clamp(heightHint.Value, MinHeight, MaxHeight);
            width = Math.Clamp((int)Math.Round(height * 1.75), MinWidth, MaxWidth);
        }
        else if (isCompactContext)
        {
            width = DefaultCompactWidth;
            height = DefaultCompactHeight;
        }
        else
        {
            width = DefaultBlockWidth;
            height = DefaultBlockHeight;
        }

        // Snap to 10px buckets for tidy proportions and higher cache reuse
        width = Math.Clamp((int)Math.Round(width / 10.0) * 10, MinWidth, MaxWidth);
        height = Math.Clamp((int)Math.Round(height / 10.0) * 10, MinHeight, MaxHeight);
        return (width, height);
    }

    public static byte[] RenderPng(
        int logicalWidth,
        int logicalHeight,
        bool isDark,
        bool isError,
        string? altText = null,
        string? host = null,
        string? errorMessage = null,
        float dpiScale = 2.0f)
    {
        var w = Math.Clamp(logicalWidth, MinWidth, 800);
        var h = Math.Clamp(logicalHeight, MinHeight, 480);
        var isCompact = w < 280 || h < 155;

        using var canvas = DiagramCanvasFactory.CreateChartCanvas(w, h, dpiScale);
        var palette = ResolvePalette(isDark, isError);

        var cardRect = new ChartRect(1f, 1f, w - 2f, h - 2f);
        var cornerRadius = ChartCornerRadius.Uniform(isCompact ? 8f : 10f);

        // Card gradient surface
        canvas.FillRoundedRectGradient(
            cardRect,
            cornerRadius,
            new ChartLinearGradient(
                new ChartPoint(cardRect.Left, cardRect.Top),
                new ChartPoint(cardRect.Right, cardRect.Bottom),
                palette.SurfaceTop,
                palette.SurfaceBottom));

        // Subtle inner skeleton shimmer band (only in loading state)
        if (!isError)
        {
            canvas.Save();
            canvas.SetClipRoundedRect(cardRect, cornerRadius);
            var shimmerW = Math.Max(48f, w * 0.42f);
            var shimmerRect = new ChartRect((w - shimmerW) / 2f, 0f, shimmerW, h);
            canvas.FillRoundedRectGradient(
                shimmerRect,
                ChartCornerRadius.Zero,
                new ChartLinearGradient(
                    new ChartPoint(shimmerRect.Left, 0f),
                    new ChartPoint(shimmerRect.Right, h * 0.45f),
                    palette.ShimmerStart,
                    palette.ShimmerEnd));
            canvas.Restore();
        }

        // Crisp 1px border (dashed for loading skeleton, solid for error)
        canvas.StrokeRoundedRect(
            cardRect,
            cornerRadius,
            new ChartStrokeStyle(
                palette.Border,
                Width: 1.2f,
                DashPattern: isError ? null : [5f, 4f],
                RoundCaps: true));

        // Vertical layout metrics
        var iconSize = isCompact ? 26f : 38f;
        var titleFontSize = isCompact ? 11.5f : 13.5f;
        var subFontSize = isCompact ? 9.5f : 11f;
        var showSubtitle = h >= 115;
        var showProgressBar = !isError && h >= 120;

        var primaryText = CoreStrings.ImagePlaceholderPrimary(isError, isCompact);
        var secondaryText = BuildSecondaryCaption(isError, altText, host, errorMessage, isCompact);

        var totalBlockHeight = iconSize + 10f + titleFontSize + (showSubtitle ? (6f + subFontSize) : 0f) + (showProgressBar ? 14f : 0f);
        var cursorY = Math.Max(14f, (h - totalBlockHeight) / 2f);
        var centerX = w / 2f;

        // Draw centered Fluent 2 image glyph
        var iconRect = new ChartRect(centerX - (iconSize / 2f), cursorY, iconSize, iconSize * 0.82f);
        DrawImageGlyph(canvas, iconRect, palette, isError, isCompact);
        cursorY = iconRect.Bottom + (isCompact ? 8f : 12f);

        // Primary status label
        var titleFont = ChartFont.Semibold(titleFontSize);
        var maxTextWidth = Math.Max(60f, w - (isCompact ? 20f : 40f));
        var fittedTitle = EllipsizeText(canvas, primaryText, titleFont, maxTextWidth);
        canvas.DrawText(
            fittedTitle,
            centerX,
            cursorY,
            titleFont,
            palette.TitleText,
            ChartTextAlign.Center,
            ChartVerticalAlign.Top);
        cursorY += titleFontSize + (isCompact ? 5f : 7f);

        // Secondary context label (alt text / domain / error reason)
        if (showSubtitle && !string.IsNullOrWhiteSpace(secondaryText))
        {
            var subFont = ChartFont.Regular(subFontSize);
            var fittedSub = EllipsizeText(canvas, secondaryText, subFont, maxTextWidth);
            canvas.DrawText(
                fittedSub,
                centerX,
                cursorY,
                subFont,
                palette.SubtitleText,
                ChartTextAlign.Center,
                ChartVerticalAlign.Top);
            cursorY += subFontSize + (isCompact ? 7f : 10f);
        }

        // Sleek Windows 11 Fluent indeterminate progress bar pill
        if (showProgressBar)
        {
            var barWidth = Math.Clamp(w * 0.34f, 64f, 168f);
            var barHeight = isCompact ? 3f : 4f;
            var barRect = new ChartRect(centerX - (barWidth / 2f), cursorY, barWidth, barHeight);
            var pillRadius = ChartCornerRadius.Uniform(barHeight / 2f);

            canvas.FillRoundedRect(barRect, pillRadius, palette.ProgressTrack);

            var activeWidth = barWidth * 0.44f;
            var activeRect = new ChartRect(barRect.Left + (barWidth * 0.28f), barRect.Top, activeWidth, barHeight);
            canvas.FillRoundedRect(activeRect, pillRadius, palette.Accent);
        }

        return canvas.EncodePng();
    }

    private static void DrawImageGlyph(
        IChartCanvas canvas,
        ChartRect iconRect,
        PlaceholderPalette palette,
        bool isError,
        bool isCompact)
    {
        var strokeWidth = isCompact ? 1.5f : 1.9f;
        var frameRadius = ChartCornerRadius.Uniform(isCompact ? 4f : 5.5f);

        // Soft tinted badge behind glyph
        canvas.FillRoundedRect(iconRect, frameRadius, palette.IconBackdrop);
        canvas.StrokeRoundedRect(iconRect, frameRadius, new ChartStrokeStyle(palette.IconStroke, strokeWidth, RoundCaps: true));

        // Sun circle (top-left inside frame)
        var sunRadius = Math.Max(2f, iconRect.Width * 0.095f);
        var sunCenter = new ChartPoint(
            iconRect.Left + (iconRect.Width * 0.30f),
            iconRect.Top + (iconRect.Height * 0.33f));
        canvas.DrawCircle(sunCenter, sunRadius, palette.IconStroke);

        // Mountain polyline
        var leftFoot = new ChartPoint(iconRect.Left + (iconRect.Width * 0.16f), iconRect.Bottom - (iconRect.Height * 0.20f));
        var peak1 = new ChartPoint(iconRect.Left + (iconRect.Width * 0.44f), iconRect.Top + (iconRect.Height * 0.47f));
        var valley = new ChartPoint(iconRect.Left + (iconRect.Width * 0.60f), iconRect.Bottom - (iconRect.Height * 0.34f));
        var peak2 = new ChartPoint(iconRect.Left + (iconRect.Width * 0.72f), iconRect.Top + (iconRect.Height * 0.56f));
        var rightFoot = new ChartPoint(iconRect.Right - (iconRect.Width * 0.14f), iconRect.Bottom - (iconRect.Height * 0.20f));

        canvas.DrawPolyline(
            [leftFoot, peak1, valley, peak2, rightFoot],
            new ChartStrokeStyle(palette.IconStroke, strokeWidth, RoundCaps: true));

        if (isError)
        {
            // Diagonal broken-image strike line
            var pad = isCompact ? 2f : 3f;
            canvas.DrawLine(
                new ChartPoint(iconRect.Left - pad, iconRect.Bottom + pad),
                new ChartPoint(iconRect.Right + pad, iconRect.Top - pad),
                new ChartStrokeStyle(palette.Accent, strokeWidth + 0.4f, RoundCaps: true));
        }
    }

    private static string BuildSecondaryCaption(
        bool isError,
        string? altText,
        string? host,
        string? errorMessage,
        bool isCompact)
    {
        if (isError)
        {
            var reason = errorMessage?.Trim();
            if (!string.IsNullOrWhiteSpace(reason))
            {
                return reason;
            }

            return CoreStrings.ImagePlaceholderErrorFallback(isCompact);
        }

        var cleanAlt = altText?.Trim();
        if (CoreStrings.IsGenericImageAlt(cleanAlt))
        {
            cleanAlt = null;
        }

        var cleanHost = host?.Trim();
        if (isCompact)
        {
            return !string.IsNullOrWhiteSpace(cleanAlt)
                ? cleanAlt
                : (!string.IsNullOrWhiteSpace(cleanHost) ? cleanHost : string.Empty);
        }

        if (!string.IsNullOrWhiteSpace(cleanAlt) && !string.IsNullOrWhiteSpace(cleanHost))
        {
            return $"{cleanAlt} · {cleanHost}";
        }

        if (!string.IsNullOrWhiteSpace(cleanAlt))
        {
            return cleanAlt;
        }

        if (!string.IsNullOrWhiteSpace(cleanHost))
        {
            return CoreStrings.ImagePlaceholderHostLoading(cleanHost);
        }

        return CoreStrings.ImagePlaceholderLoadingAutoShow;
    }

    private static string EllipsizeText(IChartCanvas canvas, string text, ChartFont font, float maxWidth)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        if (canvas.MeasureText(text, font).Width <= maxWidth)
        {
            return text;
        }

        const string ellipsis = "…";
        var low = 1;
        var high = text.Length - 1;
        var best = ellipsis;

        while (low <= high)
        {
            var mid = (low + high) / 2;
            var candidate = text[..mid].TrimEnd() + ellipsis;
            if (canvas.MeasureText(candidate, font).Width <= maxWidth)
            {
                best = candidate;
                low = mid + 1;
            }
            else
            {
                high = mid - 1;
            }
        }

        return best;
    }

    private static int? TryReadUrlWidthHint(string url)
    {
        var queryIdx = url.IndexOf('?');
        if (queryIdx < 0 || queryIdx + 1 >= url.Length)
        {
            return null;
        }

        var hashIdx = url.IndexOf('#', queryIdx + 1);
        var query = hashIdx >= 0 ? url[(queryIdx + 1)..hashIdx] : url[(queryIdx + 1)..];

        foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = pair.IndexOf('=');
            if (eq <= 0 || eq + 1 >= pair.Length)
            {
                continue;
            }

            var key = pair.AsSpan(0, eq);
            if (key.Equals("width", StringComparison.OrdinalIgnoreCase) ||
                key.Equals("w", StringComparison.OrdinalIgnoreCase) ||
                key.Equals("--x-cmdpal-width", StringComparison.OrdinalIgnoreCase) ||
                key.Equals("--x-cmdpal-maxwidth", StringComparison.OrdinalIgnoreCase))
            {
                var rawVal = pair[(eq + 1)..].Trim();
                if (rawVal.EndsWith("px", StringComparison.OrdinalIgnoreCase))
                {
                    rawVal = rawVal[..^2].Trim();
                }

                if (int.TryParse(rawVal, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) &&
                    parsed >= 80 && parsed <= 1600)
                {
                    return parsed;
                }
            }
        }

        return null;
    }

    private static PlaceholderPalette ResolvePalette(bool isDark, bool isError)
    {
        if (isDark)
        {
            return isError
                ? new PlaceholderPalette(
                    SurfaceTop: ChartColor.FromHex("#2B2124"),
                    SurfaceBottom: ChartColor.FromHex("#211A1D"),
                    ShimmerStart: ChartColor.Transparent,
                    ShimmerEnd: ChartColor.Transparent,
                    Border: ChartColor.FromHex("#723B40"),
                    IconBackdrop: ChartColor.FromHex("#3A2529"),
                    IconStroke: ChartColor.FromHex("#E68A8E"),
                    TitleText: ChartColor.FromHex("#F5D5D7"),
                    SubtitleText: ChartColor.FromHex("#C29A9E"),
                    ProgressTrack: ChartColor.FromHex("#3D2B2F"),
                    Accent: ChartColor.FromHex("#F1707A"))
                : new PlaceholderPalette(
                    SurfaceTop: ChartColor.FromHex("#272B33"),
                    SurfaceBottom: ChartColor.FromHex("#1F232A"),
                    ShimmerStart: ChartColor.FromHex("#00FFFFFF"),
                    ShimmerEnd: ChartColor.FromHex("#10FFFFFF"),
                    Border: ChartColor.FromHex("#3C4350"),
                    IconBackdrop: ChartColor.FromHex("#2F3540"),
                    IconStroke: ChartColor.FromHex("#8A96A8"),
                    TitleText: ChartColor.FromHex("#E4E8F0"),
                    SubtitleText: ChartColor.FromHex("#9AA4B4"),
                    ProgressTrack: ChartColor.FromHex("#353C48"),
                    Accent: ChartColor.FromHex("#4CC2FF"));
        }

        return isError
            ? new PlaceholderPalette(
                SurfaceTop: ChartColor.FromHex("#FDF3F4"),
                SurfaceBottom: ChartColor.FromHex("#F7E8EA"),
                ShimmerStart: ChartColor.Transparent,
                ShimmerEnd: ChartColor.Transparent,
                Border: ChartColor.FromHex("#E0B3B7"),
                IconBackdrop: ChartColor.FromHex("#F5DDE0"),
                IconStroke: ChartColor.FromHex("#B43B42"),
                TitleText: ChartColor.FromHex("#5C1C21"),
                SubtitleText: ChartColor.FromHex("#8A4E53"),
                ProgressTrack: ChartColor.FromHex("#ECD5D8"),
                Accent: ChartColor.FromHex("#C42B1C"))
            : new PlaceholderPalette(
                SurfaceTop: ChartColor.FromHex("#F4F6FA"),
                SurfaceBottom: ChartColor.FromHex("#EBF0F6"),
                ShimmerStart: ChartColor.FromHex("#00FFFFFF"),
                ShimmerEnd: ChartColor.FromHex("#55FFFFFF"),
                Border: ChartColor.FromHex("#D0D8E4"),
                IconBackdrop: ChartColor.FromHex("#E3E9F2"),
                IconStroke: ChartColor.FromHex("#6B778C"),
                TitleText: ChartColor.FromHex("#242B35"),
                SubtitleText: ChartColor.FromHex("#5C687A"),
                ProgressTrack: ChartColor.FromHex("#D8E0EC"),
                Accent: ChartColor.FromHex("#0078D4"));
    }

    private readonly record struct PlaceholderPalette(
        ChartColor SurfaceTop,
        ChartColor SurfaceBottom,
        ChartColor ShimmerStart,
        ChartColor ShimmerEnd,
        ChartColor Border,
        ChartColor IconBackdrop,
        ChartColor IconStroke,
        ChartColor TitleText,
        ChartColor SubtitleText,
        ChartColor ProgressTrack,
        ChartColor Accent);
}

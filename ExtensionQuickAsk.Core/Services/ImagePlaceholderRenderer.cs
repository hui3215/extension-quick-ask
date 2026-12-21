using System.Globalization;
using ExtensionQuickAsk.Core.Charts;
using ExtensionQuickAsk.Core.Localization;

namespace ExtensionQuickAsk.Core.Services;

/// <summary>
/// Renders crisp Fluent 2 skeleton loading and error placeholder PNG images in-process
/// via <see cref="NativeGdiPlusChartCanvas"/> so slow or failed remote images reserve
/// stable layout space inside PowerToys Command Palette's <c>MarkdownContent</c>.
/// </summary>
public static class ImagePlaceholderRenderer
{
    public const int DefaultBlockWidth = 560;
    public const int DefaultBlockHeight = 240;
    public const int DefaultCompactWidth = 220;
    public const int DefaultCompactHeight = 130;

    private const int MinWidth = 140;
    private const int MaxWidth = 560;
    private const int MinHeight = 96;
    private const int MaxHeight = 320;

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

        using var canvas = new NativeGdiPlusChartCanvas(w, h, dpiScale);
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
        NativeGdiPlusChartCanvas canvas,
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

    private static string EllipsizeText(NativeGdiPlusChartCanvas canvas, string text, ChartFont font, float maxWidth)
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

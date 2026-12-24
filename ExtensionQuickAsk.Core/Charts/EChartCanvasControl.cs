using System.Globalization;
using ExtensionQuickAsk.Core.Localization;

namespace ExtensionQuickAsk.Core.Charts;

public sealed record RenderedChartBitmap(
    byte[] PngBytes,
    int LogicalWidth,
    int LogicalHeight);

/// <summary>
/// Reusable ECharts-inspired Canvas chart control supporting Calendar Heatmap,
/// Grouped Multi-Series Stacked Bars, Smooth Area Line, Horizontal Ranked Bars,
/// and Donut Pie charts with automatic text-metric layout and 2x HiDPI output.
/// </summary>
public sealed class EChartCanvasControl
{
    private const float PadX = 22f;
    private const float PadTop = 18f;
    private const float LegendRowHeight = 25f;
    private const float CheckboxSize = 14f;

    private static readonly float[] SplitDashPattern = [3f, 4f];

    private readonly Func<float, float, float, IChartCanvas> _canvasFactory;

    public EChartCanvasControl(Func<float, float, float, IChartCanvas>? canvasFactory = null)
    {
        _canvasFactory = canvasFactory ?? (static (w, h, dpi) => DiagramCanvasFactory.CreateChartCanvas(w, h, dpi));
    }

    public RenderedChartBitmap RenderToPng(
        EChartOption option,
        EChartTheme theme,
        int logicalWidth = 820,
        float dpiScale = 2.0f)
    {
        ArgumentNullException.ThrowIfNull(option);
        ArgumentNullException.ThrowIfNull(theme);

        var width = Math.Max(320, logicalWidth);
        int computedHeight;
        using (var measureCanvas = _canvasFactory(width, 64f, 1.0f))
        {
            computedHeight = (int)Math.Ceiling(ComputeRequiredHeight(option, measureCanvas, width));
        }

        using var canvas = _canvasFactory(width, computedHeight, dpiScale);
        Draw(canvas, option, theme);
        return new RenderedChartBitmap(canvas.EncodePng(), width, computedHeight);
    }

    public static float ComputeRequiredHeight(EChartOption option, IChartCanvas canvas, float logicalWidth)
    {
        ArgumentNullException.ThrowIfNull(option);
        ArgumentNullException.ThrowIfNull(canvas);

        var cursorY = PadTop;
        var innerW = Math.Max(120f, logicalWidth - (PadX * 2f));

        if (option.Title is { Text: { Length: > 0 } })
        {
            cursorY += 24f;
            if (!string.IsNullOrWhiteSpace(option.Title.Subtext))
            {
                cursorY += 16f;
            }

            cursorY += 8f;
        }

        if (option.Legend is not null)
        {
            var rows = LayoutLegendRows(option.Legend, canvas, innerW);
            cursorY += (Math.Max(1, rows.Count) * LegendRowHeight) + 12f;
        }

        var grid = option.Grid ?? new EChartGrid();
        switch (option.Series)
        {
            case CalendarHeatmapSeries heat:
            {
                var pitch = innerW / Math.Max(1, heat.NumColumns);
                var cellSize = Math.Max(6f, pitch - heat.CellGap);
                var gridH = (heat.NumRows * cellSize) + (Math.Max(0, heat.NumRows - 1) * heat.CellGap);
                cursorY += gridH + 28f; // month labels
                if (option.VisualMap is not null)
                {
                    cursorY += 28f;
                }

                cursorY += 8f;
                break;
            }

            case GroupedStackedBarSeries:
            case LineAreaSeries:
            {
                var topScaleExtra = grid.ShowTopScaleHint || option.Title?.RightAnnotation is not null ? 16f : 4f;
                cursorY += topScaleExtra + grid.PlotHeight + 34f; // plot + X axis labels
                if (!string.IsNullOrWhiteSpace(option.FooterRightText))
                {
                    cursorY += 16f;
                }

                cursorY += 8f;
                break;
            }

            case HorizontalBarSeries hBar:
            {
                var rows = Math.Max(1, hBar.Rows.Count);
                cursorY += (rows * hBar.RowHeight) + 16f;
                break;
            }

            case DonutPieSeries donut:
            {
                var diameter = (donut.OuterRadius + (donut.StrokeWidth / 2f)) * 2f;
                var legendH = Math.Max(1, donut.Slices.Count) * 28f;
                cursorY += Math.Max(diameter + 24f, legendH + 24f) + 12f;
                break;
            }

            default:
                cursorY += grid.PlotHeight + 40f;
                break;
        }

        return Math.Max(120f, cursorY);
    }

    public static void Draw(IChartCanvas canvas, EChartOption option, EChartTheme theme)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(option);
        ArgumentNullException.ThrowIfNull(theme);

        var width = canvas.LogicalWidth;
        var height = canvas.LogicalHeight;
        var innerW = Math.Max(120f, width - (PadX * 2f));

        // 1. Transparent canvas with Fluent 2 rounded card frame
        canvas.Clear(ChartColor.Transparent);
        var cardRect = new ChartRect(0.5f, 0.5f, width - 1f, height - 1f);
        var cardRadius = ChartCornerRadius.Uniform(option.CardCornerRadius);
        canvas.FillRoundedRect(cardRect, cardRadius, theme.CardBackground);
        canvas.StrokeRoundedRect(cardRect, cardRadius, new ChartStrokeStyle(theme.CardBorder, 1f));

        var cursorY = PadTop;

        // 2. Title & Right Annotation
        if (option.Title is not null && !string.IsNullOrWhiteSpace(option.Title.Text))
        {
            canvas.DrawText(
                option.Title.Text,
                PadX,
                cursorY,
                ChartFont.Semibold(14.5f),
                theme.TextPrimary,
                ChartTextAlign.Left,
                ChartVerticalAlign.Top);

            if (!string.IsNullOrWhiteSpace(option.Title.RightAnnotation))
            {
                canvas.DrawText(
                    option.Title.RightAnnotation,
                    width - PadX,
                    cursorY + 2f,
                    ChartFont.Regular(11f),
                    theme.TextMuted,
                    ChartTextAlign.Right,
                    ChartVerticalAlign.Top);
            }

            cursorY += 24f;
            if (!string.IsNullOrWhiteSpace(option.Title.Subtext))
            {
                canvas.DrawText(
                    option.Title.Subtext,
                    PadX,
                    cursorY,
                    ChartFont.Regular(11.5f),
                    theme.TextSecondary,
                    ChartTextAlign.Left,
                    ChartVerticalAlign.Top);
                cursorY += 16f;
            }

            cursorY += 8f;
        }

        // 3. ECharts-style wrapping legend (with vector colored checkboxes or color swatches)
        if (option.Legend is not null)
        {
            cursorY = DrawLegend(canvas, option.Legend, theme, PadX, cursorY, innerW);
            cursorY += 12f;
        }

        // 4. Series Rendering
        switch (option.Series)
        {
            case CalendarHeatmapSeries heat:
                DrawCalendarHeatmap(canvas, heat, option.VisualMap, theme, PadX, cursorY, innerW);
                break;

            case GroupedStackedBarSeries grouped:
                DrawGroupedStackedBars(canvas, grouped, option, theme, PadX, cursorY, innerW);
                break;

            case LineAreaSeries line:
                DrawLineAreaSeries(canvas, line, option, theme, PadX, cursorY, innerW);
                break;

            case HorizontalBarSeries hBar:
                DrawHorizontalBars(canvas, hBar, option.EmptyStateText, theme, PadX, cursorY, innerW);
                break;

            case DonutPieSeries donut:
                DrawDonutPie(canvas, donut, option.EmptyStateText, theme, PadX, cursorY, innerW, height - cursorY - 12f);
                break;
        }

        // 5. Optional subtle footer note
        if (!string.IsNullOrWhiteSpace(option.FooterRightText))
        {
            canvas.DrawText(
                option.FooterRightText,
                width - PadX,
                height - 9f,
                ChartFont.Regular(10f),
                theme.TextMuted,
                ChartTextAlign.Right,
                ChartVerticalAlign.Bottom);
        }
    }

    public static double ComputeNiceCeiling(double maxValue, int splitNumber = 4)
    {
        var splits = Math.Max(1, splitNumber);
        if (maxValue <= splits)
        {
            return Math.Max(10.0, splits * 2.0);
        }

        // Compute an ECharts-style clean tick step so every split tick is a crisp human number
        var rawStep = maxValue / splits;
        var magnitude = Math.Pow(10.0, Math.Floor(Math.Log10(rawStep)));
        var normalized = rawStep / magnitude;
        var niceStep = normalized switch
        {
            <= 1.0 => 1.0,
            <= 1.2 => 1.2,
            <= 1.5 => 1.5,
            <= 2.0 => 2.0,
            <= 2.5 => 2.5,
            <= 3.0 => 3.0,
            <= 4.0 => 4.0,
            <= 5.0 => 5.0,
            <= 6.0 => 6.0,
            <= 8.0 => 8.0,
            _ => 10.0,
        };
        var step = niceStep * magnitude;
        return Math.Max(maxValue, Math.Ceiling(step * splits));
    }

    private static float DrawLegend(
        IChartCanvas canvas,
        EChartLegend legend,
        EChartTheme theme,
        float startX,
        float startY,
        float maxRowWidth)
    {
        var rows = LayoutLegendRows(legend, canvas, maxRowWidth);
        var labelFont = ChartFont.Regular(12.2f);
        var valueFont = ChartFont.Semibold(12.2f);
        var y = startY;

        for (var r = 0; r < rows.Count; r++)
        {
            var cursorX = startX;
            var centerY = y + (LegendRowHeight / 2f) - 1f;

            foreach (var item in rows[r])
            {
                if (item.IsSummary)
                {
                    if (!string.IsNullOrEmpty(item.PrefixText))
                    {
                        canvas.DrawText(item.PrefixText, cursorX, centerY, labelFont, theme.TextSecondary, ChartTextAlign.Left, ChartVerticalAlign.Middle);
                        cursorX += canvas.MeasureText(item.PrefixText, labelFont).Width;
                    }

                    if (!string.IsNullOrEmpty(item.ValueText))
                    {
                        canvas.DrawText(item.ValueText, cursorX, centerY, valueFont, theme.TextPrimary, ChartTextAlign.Left, ChartVerticalAlign.Middle);
                        cursorX += canvas.MeasureText(item.ValueText, valueFont).Width;
                    }

                    if (!string.IsNullOrEmpty(item.SuffixText))
                    {
                        canvas.DrawText(item.SuffixText, cursorX, centerY, labelFont, theme.TextSecondary, ChartTextAlign.Left, ChartVerticalAlign.Middle);
                        cursorX += canvas.MeasureText(item.SuffixText, labelFont).Width;
                    }

                    cursorX += item.TrailingGap;
                }
                else
                {
                    var boxRect = new ChartRect(cursorX, centerY - (CheckboxSize / 2f), CheckboxSize, CheckboxSize);
                    if (item.ShowCheckbox)
                    {
                        if (item.IsChecked)
                        {
                            canvas.FillRoundedRect(boxRect, ChartCornerRadius.Uniform(3.5f), item.Color);
                            canvas.DrawCheckmark(boxRect, ChartColor.White, 1.8f);
                        }
                        else
                        {
                            var inset = new ChartRect(boxRect.X + 0.7f, boxRect.Y + 0.7f, boxRect.Width - 1.4f, boxRect.Height - 1.4f);
                            canvas.StrokeRoundedRect(inset, ChartCornerRadius.Uniform(3.2f), new ChartStrokeStyle(theme.UncheckedBorder, 1.4f));
                        }
                    }
                    else
                    {
                        var dotRect = new ChartRect(cursorX + 2f, centerY - 5f, 10f, 10f);
                        canvas.FillRoundedRect(dotRect, ChartCornerRadius.Uniform(3f), item.Color);
                    }

                    cursorX += CheckboxSize + 7f;

                    var secColor = item.IsChecked ? theme.TextSecondary : theme.TextSecondary.WithOpacity(0.62f);
                    var priColor = item.IsChecked ? theme.TextPrimary : theme.TextPrimary.WithOpacity(0.68f);

                    if (!string.IsNullOrEmpty(item.PrefixText))
                    {
                        canvas.DrawText(item.PrefixText, cursorX, centerY, labelFont, secColor, ChartTextAlign.Left, ChartVerticalAlign.Middle);
                        cursorX += canvas.MeasureText(item.PrefixText, labelFont).Width;
                    }

                    if (!string.IsNullOrEmpty(item.ValueText))
                    {
                        canvas.DrawText(item.ValueText, cursorX, centerY, valueFont, priColor, ChartTextAlign.Left, ChartVerticalAlign.Middle);
                        cursorX += canvas.MeasureText(item.ValueText, valueFont).Width;
                    }

                    if (!string.IsNullOrEmpty(item.SuffixText))
                    {
                        canvas.DrawText(item.SuffixText, cursorX, centerY, labelFont, secColor, ChartTextAlign.Left, ChartVerticalAlign.Middle);
                        cursorX += canvas.MeasureText(item.SuffixText, labelFont).Width;
                    }

                    cursorX += item.TrailingGap;
                }
            }

            y += LegendRowHeight;
        }

        return y;
    }

    private static List<List<MeasuredLegendToken>> LayoutLegendRows(
        EChartLegend legend,
        IChartCanvas canvas,
        float maxRowWidth)
    {
        var labelFont = ChartFont.Regular(12.2f);
        var valueFont = ChartFont.Semibold(12.2f);
        var tokens = new List<MeasuredLegendToken>(legend.Items.Count + 1);

        if (!string.IsNullOrEmpty(legend.SummaryPrefix) || !string.IsNullOrEmpty(legend.SummaryValue))
        {
            var p = legend.SummaryPrefix ?? string.Empty;
            var v = legend.SummaryValue ?? string.Empty;
            var s = legend.SummarySuffix ?? string.Empty;
            var w = canvas.MeasureText(p, labelFont).Width +
                    canvas.MeasureText(v, valueFont).Width +
                    canvas.MeasureText(s, labelFont).Width + 24f;
            tokens.Add(new MeasuredLegendToken(true, true, false, p, v, s, ChartColor.Transparent, w, 24f));
        }

        foreach (var item in legend.Items)
        {
            var p = string.IsNullOrEmpty(item.ValueText) ? item.Label : $"{item.Label}: ";
            var v = item.ValueText;
            var s = item.ValueSuffix;
            var w = CheckboxSize + 7f +
                    canvas.MeasureText(p, labelFont).Width +
                    canvas.MeasureText(v, valueFont).Width +
                    canvas.MeasureText(s, labelFont).Width + 20f;
            tokens.Add(new MeasuredLegendToken(false, item.IsChecked, item.ShowCheckbox, p, v, s, item.Color, w, 20f));
        }

        var rows = new List<List<MeasuredLegendToken>>();
        var current = new List<MeasuredLegendToken>();
        var currentW = 0f;

        foreach (var token in tokens)
        {
            if (current.Count > 0 && currentW + token.TotalWidth - token.TrailingGap > maxRowWidth)
            {
                rows.Add(current);
                current = [];
                currentW = 0f;
            }

            current.Add(token);
            currentW += token.TotalWidth;
        }

        if (current.Count > 0)
        {
            rows.Add(current);
        }

        return rows;
    }

    private static void DrawCalendarHeatmap(
        IChartCanvas canvas,
        CalendarHeatmapSeries series,
        EChartVisualMap? visualMap,
        EChartTheme theme,
        float startX,
        float startY,
        float innerW)
    {
        var numCols = Math.Max(1, series.NumColumns);
        var pitch = innerW / numCols;
        var cellSize = Math.Max(6f, pitch - series.CellGap);
        var radius = ChartCornerRadius.Uniform(series.CellCornerRadius);
        var levels = visualMap?.Levels is { Count: > 0 } customLevels ? customLevels : theme.HeatmapLevels;

        foreach (var cell in series.Entries)
        {
            var x = startX + (cell.Column * pitch);
            var y = startY + (cell.Row * (cellSize + series.CellGap));
            var color = levels[Math.Clamp(cell.Level, 0, levels.Count - 1)];
            canvas.FillRoundedRect(new ChartRect(x, y, cellSize, cellSize), radius, color);
        }

        var gridBottom = startY + (series.NumRows * cellSize) + (Math.Max(0, series.NumRows - 1) * series.CellGap);
        var monthY = gridBottom + 10f;
        var monthFont = ChartFont.Regular(11f);
        foreach (var tick in series.MonthTicks)
        {
            var tx = startX + (tick.Column * pitch) + (cellSize / 2f);
            canvas.DrawText(tick.Label, tx, monthY, monthFont, theme.TextSecondary, ChartTextAlign.Left, ChartVerticalAlign.Top);
        }

        if (visualMap is not null)
        {
            var footerY = monthY + 28f;
            var footerFont = ChartFont.Regular(10.5f);
            if (!string.IsNullOrWhiteSpace(visualMap.FooterLeftText))
            {
                canvas.DrawText(visualMap.FooterLeftText, startX, footerY, footerFont, theme.TextMuted, ChartTextAlign.Left, ChartVerticalAlign.Middle);
            }

            var rightX = startX + innerW;
            var maxLabelW = canvas.MeasureText(visualMap.MaxLabel, footerFont).Width;
            canvas.DrawText(visualMap.MaxLabel, rightX, footerY, footerFont, theme.TextMuted, ChartTextAlign.Right, ChartVerticalAlign.Middle);

            const float swatchSize = 10f;
            const float swatchGap = 3f;
            var swatchRight = rightX - maxLabelW - 7f;
            var swatchTotalW = (levels.Count * swatchSize) + (Math.Max(0, levels.Count - 1) * swatchGap);
            var swatchStartX = swatchRight - swatchTotalW;

            for (var lv = 0; lv < levels.Count; lv++)
            {
                var sx = swatchStartX + (lv * (swatchSize + swatchGap));
                canvas.FillRoundedRect(new ChartRect(sx, footerY - (swatchSize / 2f), swatchSize, swatchSize), ChartCornerRadius.Uniform(2f), levels[lv]);
            }

            canvas.DrawText(visualMap.MinLabel, swatchStartX - 7f, footerY, footerFont, theme.TextMuted, ChartTextAlign.Right, ChartVerticalAlign.Middle);
        }
    }

    private static void DrawGroupedStackedBars(
        IChartCanvas canvas,
        GroupedStackedBarSeries series,
        EChartOption option,
        EChartTheme theme,
        float startX,
        float startY,
        float innerW)
    {
        var grid = option.Grid ?? new EChartGrid();
        var hasTopHint = grid.ShowTopScaleHint || !string.IsNullOrWhiteSpace(option.Title?.RightAnnotation);
        var plotTop = startY + (hasTopHint ? 16f : 4f);
        var plotH = grid.PlotHeight;
        var plotBottom = plotTop + plotH;

        var yAxisPadLeft = grid.ShowYAxisLabels ? 46f : 0f;
        var plotLeft = startX + yAxisPadLeft;
        var plotRight = startX + innerW;
        var plotW = Math.Max(80f, plotRight - plotLeft);

        double rawMax = 0;
        var hasAnyBar = false;
        foreach (var group in series.Groups)
        {
            foreach (var bar in group.Bars)
            {
                var total = bar.TotalValue;
                if (total > 0)
                {
                    hasAnyBar = true;
                    if (total > rawMax)
                    {
                        rawMax = total;
                    }
                }
            }
        }

        var yCeiling = ComputeNiceCeiling(Math.Max(10.0, rawMax), grid.SplitNumber);
        DrawGridAndYAxis(canvas, grid, theme, plotLeft, plotRight, plotTop, plotBottom, yCeiling, option.FormatYValue, option.Title?.RightAnnotation);

        if (!hasAnyBar && !string.IsNullOrWhiteSpace(option.EmptyStateText))
        {
            canvas.DrawText(
                option.EmptyStateText,
                plotLeft + (plotW / 2f),
                plotTop + (plotH / 2f),
                ChartFont.Regular(13f),
                theme.TextSecondary,
                ChartTextAlign.Center,
                ChartVerticalAlign.Middle);
            DrawXAxisLabels(canvas, option.XAxis, theme, plotLeft, plotW, plotBottom + 10f);
            return;
        }

        var groupCount = Math.Max(1, series.Groups.Count);
        var maxBars = Math.Max(1, series.MaxBarsPerGroup);
        var slotW = plotW / groupCount;
        var groupFraction = groupCount <= 10 ? 0.72f : 0.80f;
        var maxGroupW = slotW * groupFraction;
        var barW = Math.Clamp(
            (maxGroupW - ((maxBars - 1) * series.BarGap)) / maxBars,
            series.MinBarWidth,
            series.MaxBarWidth);
        var cornerR = Math.Min(series.CornerRadius, barW * 0.38f);
        var topLabelFont = ChartFont.Regular(10f);

        for (var gIdx = 0; gIdx < series.Groups.Count; gIdx++)
        {
            var group = series.Groups[gIdx];
            var slotCenterX = plotLeft + (gIdx * slotW) + (slotW / 2f);

            var activeBars = new List<BarColumnItem>(group.Bars.Count);
            if (series.CenterActiveBars)
            {
                foreach (var b in group.Bars)
                {
                    if (b.TotalValue > 0)
                    {
                        activeBars.Add(b);
                    }
                }
            }
            else
            {
                activeBars.AddRange(group.Bars);
            }

            if (activeBars.Count == 0)
            {
                if (series.DrawZeroBaselineTicks)
                {
                    var zx = slotCenterX - (barW / 2f);
                    canvas.FillRoundedRect(new ChartRect(zx, plotBottom - 2f, barW, 2f), ChartCornerRadius.Uniform(1f), theme.TrackBackground);
                }

                continue;
            }

            var actualGroupW = (activeBars.Count * barW) + ((activeBars.Count - 1) * series.BarGap);
            var groupStartX = slotCenterX - (actualGroupW / 2f);

            for (var bIdx = 0; bIdx < activeBars.Count; bIdx++)
            {
                var bar = activeBars[bIdx];
                var totalVal = bar.TotalValue;
                var x = groupStartX + (bIdx * (barW + series.BarGap));

                if (totalVal <= 0)
                {
                    if (series.DrawZeroBaselineTicks)
                    {
                        canvas.FillRoundedRect(new ChartRect(x, plotBottom - 2f, barW, 2f), ChartCornerRadius.Uniform(1f), theme.TrackBackground);
                    }

                    continue;
                }

                var totalH = Math.Max(3.5f, (float)((totalVal / yCeiling) * plotH));
                var topY = plotBottom - totalH;
                var barRect = new ChartRect(x, topY, barW, totalH);

                // Clip entire stacked column to ECharts rounded-top rectangle [r, r, 0, 0]
                canvas.Save();
                canvas.SetClipRoundedRect(barRect, ChartCornerRadius.TopOnly(cornerR));

                var cursorBottom = plotBottom;
                for (var sIdx = 0; sIdx < bar.Segments.Count; sIdx++)
                {
                    var seg = bar.Segments[sIdx];
                    if (seg.Value <= 0)
                    {
                        continue;
                    }

                    var segH = (float)((seg.Value / totalVal) * totalH);
                    if (segH < 0.4f)
                    {
                        continue;
                    }

                    var segTop = sIdx == bar.Segments.Count - 1 ? topY : Math.Max(topY, cursorBottom - segH);
                    var drawH = Math.Max(0.8f, cursorBottom - segTop + 0.6f);
                    canvas.FillRoundedRect(new ChartRect(x, segTop, barW, drawH), ChartCornerRadius.Zero, seg.Color);
                    cursorBottom = segTop;
                }

                canvas.Restore();

                if (!string.IsNullOrWhiteSpace(bar.TopLabel))
                {
                    canvas.DrawText(
                        bar.TopLabel,
                        x + (barW / 2f),
                        Math.Max(plotTop - 12f, topY - 4f),
                        topLabelFont,
                        theme.TextSecondary,
                        ChartTextAlign.Center,
                        ChartVerticalAlign.Bottom);
                }
            }
        }

        DrawXAxisLabels(canvas, option.XAxis, theme, plotLeft, plotW, plotBottom + 10f);
    }

    private static void DrawLineAreaSeries(
        IChartCanvas canvas,
        LineAreaSeries series,
        EChartOption option,
        EChartTheme theme,
        float startX,
        float startY,
        float innerW)
    {
        var grid = option.Grid ?? new EChartGrid();
        var hasTopHint = grid.ShowTopScaleHint || !string.IsNullOrWhiteSpace(option.Title?.RightAnnotation);
        var plotTop = startY + (hasTopHint ? 16f : 4f);
        var plotH = grid.PlotHeight;
        var plotBottom = plotTop + plotH;

        var yAxisPadLeft = grid.ShowYAxisLabels ? 48f : 0f;
        var plotLeft = startX + yAxisPadLeft;
        var plotRight = startX + innerW;
        var plotW = Math.Max(80f, plotRight - plotLeft);

        double maxVal = 0;
        for (var i = 0; i < series.Values.Count; i++)
        {
            if (series.Values[i] > maxVal)
            {
                maxVal = series.Values[i];
            }
        }

        var yCeiling = ComputeNiceCeiling(Math.Max(10.0, maxVal), grid.SplitNumber);
        DrawGridAndYAxis(canvas, grid, theme, plotLeft, plotRight, plotTop, plotBottom, yCeiling, option.FormatYValue, option.Title?.RightAnnotation);

        if (maxVal <= 0 || series.Values.Count == 0)
        {
            if (!string.IsNullOrWhiteSpace(option.EmptyStateText))
            {
                canvas.DrawText(
                    option.EmptyStateText,
                    plotLeft + (plotW / 2f),
                    plotTop + (plotH / 2f),
                    ChartFont.Regular(13f),
                    theme.TextSecondary,
                    ChartTextAlign.Center,
                    ChartVerticalAlign.Middle);
            }

            DrawXAxisLabels(canvas, option.XAxis, theme, plotLeft, plotW, plotBottom + 10f);
            return;
        }

        var count = series.Values.Count;
        var denom = Math.Max(1, count - 1);
        var pts = new List<ChartPoint>(count);
        for (var i = 0; i < count; i++)
        {
            var x = plotLeft + ((float)i / denom * plotW);
            var y = plotBottom - (float)((Math.Max(0.0, series.Values[i]) / yCeiling) * plotH);
            pts.Add(new ChartPoint(x, y));
        }

        if (series.ShowAreaGradient && pts.Count >= 2)
        {
            var grad = new ChartLinearGradient(
                new ChartPoint(plotLeft, plotTop),
                new ChartPoint(plotLeft, plotBottom),
                series.LineColor.WithOpacity(series.AreaTopOpacity),
                series.LineColor.WithOpacity(series.AreaBottomOpacity));
            canvas.FillAreaGradient(pts, plotBottom, grad, smooth: series.Smooth);
        }

        if (pts.Count >= 2)
        {
            canvas.DrawPolyline(pts, new ChartStrokeStyle(series.LineColor, series.LineWidth, RoundCaps: true), smooth: series.Smooth);
        }

        if (series.ShowEndMarker && pts.Count > 0)
        {
            var last = pts[^1];
            canvas.DrawCircle(last, 7.5f, series.LineColor.WithOpacity(0.24f));
            canvas.DrawCircle(last, 4.2f, series.LineColor, new ChartStrokeStyle(theme.CardBackground, 1.8f));
            if (!string.IsNullOrWhiteSpace(series.EndMarkerLabel))
            {
                var nearTop = (last.Y - plotTop) < 28f;
                canvas.DrawText(
                    series.EndMarkerLabel,
                    nearTop ? last.X - 14f : last.X - 8f,
                    nearTop ? last.Y : last.Y - 12f,
                    ChartFont.Semibold(11f),
                    theme.TextPrimary,
                    ChartTextAlign.Right,
                    nearTop ? ChartVerticalAlign.Middle : ChartVerticalAlign.Bottom);
            }
        }

        DrawXAxisLabels(canvas, option.XAxis, theme, plotLeft, plotW, plotBottom + 10f);
    }

    private static void DrawHorizontalBars(
        IChartCanvas canvas,
        HorizontalBarSeries series,
        string? emptyStateText,
        EChartTheme theme,
        float startX,
        float startY,
        float innerW)
    {
        if (series.Rows.Count == 0)
        {
            canvas.DrawText(
                emptyStateText ?? CoreStrings.ChartNoDataFallback,
                startX + (innerW / 2f),
                startY + 40f,
                ChartFont.Regular(13f),
                theme.TextSecondary,
                ChartTextAlign.Center,
                ChartVerticalAlign.Middle);
            return;
        }

        double maxRow = 1.0;
        foreach (var row in series.Rows)
        {
            double rowSum = 0;
            foreach (var seg in row.Segments)
            {
                rowSum += Math.Max(0.0, seg.Value);
            }

            if (rowSum > maxRow)
            {
                maxRow = rowSum;
            }
        }

        var barStartX = startX + series.LabelColumnWidth;
        var barMaxW = Math.Max(80f, innerW - series.LabelColumnWidth - series.ValueColumnWidth - 12f);
        var labelFont = ChartFont.Regular(12f);
        var valueFont = ChartFont.Regular(11.5f);
        var radius = ChartCornerRadius.Uniform(5f);

        for (var i = 0; i < series.Rows.Count; i++)
        {
            var row = series.Rows[i];
            var rowY = startY + (i * series.RowHeight);
            var barY = rowY + ((series.RowHeight - series.BarHeight) / 2f);
            var centerY = rowY + (series.RowHeight / 2f);

            canvas.DrawText(row.Label, startX, centerY, labelFont, theme.TextPrimary, ChartTextAlign.Left, ChartVerticalAlign.Middle);
            canvas.FillRoundedRect(new ChartRect(barStartX, barY, barMaxW, series.BarHeight), radius, theme.TrackBackground);

            double rowSum = 0;
            foreach (var seg in row.Segments)
            {
                rowSum += Math.Max(0.0, seg.Value);
            }

            if (rowSum > 0)
            {
                var totalW = Math.Max(4f, (float)((rowSum / maxRow) * barMaxW));
                canvas.Save();
                canvas.SetClipRoundedRect(new ChartRect(barStartX, barY, totalW, series.BarHeight), radius);

                var cursorX = barStartX;
                foreach (var seg in row.Segments)
                {
                    if (seg.Value <= 0)
                    {
                        continue;
                    }

                    var segW = (float)((seg.Value / rowSum) * totalW);
                    if (segW < 0.3f)
                    {
                        continue;
                    }

                    canvas.FillRoundedRect(new ChartRect(cursorX, barY, segW + 0.6f, series.BarHeight), ChartCornerRadius.Zero, seg.Color);
                    cursorX += segW;
                }

                canvas.Restore();
            }

            canvas.DrawText(row.RightValueText, startX + innerW, centerY, valueFont, theme.TextSecondary, ChartTextAlign.Right, ChartVerticalAlign.Middle);
        }
    }

    private static void DrawDonutPie(
        IChartCanvas canvas,
        DonutPieSeries series,
        string? emptyStateText,
        EChartTheme theme,
        float startX,
        float startY,
        float innerW,
        float availableH)
    {
        double total = 0;
        foreach (var s in series.Slices)
        {
            total += Math.Max(0.0, s.Value);
        }

        if (series.Slices.Count == 0 || total <= 0)
        {
            canvas.DrawText(
                emptyStateText ?? CoreStrings.ChartEmptyNoDistribution,
                startX + (innerW / 2f),
                startY + (availableH / 2f),
                ChartFont.Regular(13f),
                theme.TextSecondary,
                ChartTextAlign.Center,
                ChartVerticalAlign.Middle);
            return;
        }

        var center = new ChartPoint(startX + series.OuterRadius + 42f, startY + (availableH / 2f));
        canvas.DrawCircle(center, series.OuterRadius, fill: null, new ChartStrokeStyle(theme.TrackBackground, series.StrokeWidth));

        var startAngle = -90f;
        var pad = series.Slices.Count > 1 ? series.PadAngleDeg : 0f;
        foreach (var slice in series.Slices)
        {
            if (slice.Value <= 0)
            {
                continue;
            }

            var sweep = (float)((slice.Value / total) * 360.0);
            var drawSweep = Math.Max(1.0f, sweep - pad);
            canvas.DrawArc(center, series.OuterRadius, startAngle, drawSweep, new ChartStrokeStyle(slice.Color, series.StrokeWidth));
            startAngle += sweep;
        }

        canvas.DrawText(series.CenterPrimaryText, center.X, center.Y - 4f, ChartFont.Semibold(17f), theme.TextPrimary, ChartTextAlign.Center, ChartVerticalAlign.Bottom);
        canvas.DrawText(series.CenterSecondaryText, center.X, center.Y + 4f, ChartFont.Regular(11f), theme.TextSecondary, ChartTextAlign.Center, ChartVerticalAlign.Top);

        var legendX = center.X + series.OuterRadius + (series.StrokeWidth / 2f) + 46f;
        var legendBlockH = series.Slices.Count * 28f;
        var legendY = center.Y - (legendBlockH / 2f) + 14f;
        var labelFont = ChartFont.Regular(12.2f);
        var valFont = ChartFont.Regular(12f);

        for (var i = 0; i < series.Slices.Count; i++)
        {
            var s = series.Slices[i];
            var y = legendY + (i * 28f);
            canvas.FillRoundedRect(new ChartRect(legendX, y - 5f, 10f, 10f), ChartCornerRadius.Uniform(3f), s.Color);
            canvas.DrawText(s.Label, legendX + 18f, y, labelFont, theme.TextPrimary, ChartTextAlign.Left, ChartVerticalAlign.Middle);
            canvas.DrawText(s.RightValueText, startX + innerW, y, valFont, theme.TextSecondary, ChartTextAlign.Right, ChartVerticalAlign.Middle);
        }
    }

    private static void DrawGridAndYAxis(
        IChartCanvas canvas,
        EChartGrid grid,
        EChartTheme theme,
        float plotLeft,
        float plotRight,
        float plotTop,
        float plotBottom,
        double yCeiling,
        Func<double, string>? formatYValue,
        string? rightAnnotation)
    {
        var steps = Math.Max(1, grid.SplitNumber);
        var plotH = plotBottom - plotTop;
        var tickFont = ChartFont.Regular(10.5f);

        for (var i = 0; i <= steps; i++)
        {
            var ratio = (double)i / steps;
            var y = plotBottom - (float)(ratio * plotH);
            var isBaseline = i == 0;

            if ((isBaseline && grid.ShowBaseline) || (!isBaseline && grid.ShowSplitLines))
            {
                var stroke = isBaseline
                    ? new ChartStrokeStyle(theme.AxisLine, 1f)
                    : new ChartStrokeStyle(theme.SplitLine, 1f, SplitDashPattern);
                canvas.DrawLine(new ChartPoint(plotLeft, y), new ChartPoint(plotRight, y), stroke);
            }

            if (grid.ShowYAxisLabels && formatYValue is not null)
            {
                var tickVal = yCeiling * ratio;
                canvas.DrawText(
                    formatYValue(tickVal),
                    plotLeft - 8f,
                    y,
                    tickFont,
                    theme.TextMuted,
                    ChartTextAlign.Right,
                    ChartVerticalAlign.Middle);
            }
        }

        if (!string.IsNullOrWhiteSpace(rightAnnotation))
        {
            canvas.DrawText(
                rightAnnotation,
                plotRight,
                plotTop - 6f,
                tickFont,
                theme.TextMuted,
                ChartTextAlign.Right,
                ChartVerticalAlign.Bottom);
        }
        else if (grid.ShowTopScaleHint && formatYValue is not null)
        {
            var scaleText = CoreStrings.ChartPeakScaleLabel(formatYValue(yCeiling));
            canvas.DrawText(
                scaleText,
                plotRight,
                plotTop - 6f,
                tickFont,
                theme.TextMuted,
                ChartTextAlign.Right,
                ChartVerticalAlign.Bottom);
        }
    }

    private static void DrawXAxisLabels(
        IChartCanvas canvas,
        EChartAxis? axis,
        EChartTheme theme,
        float plotLeft,
        float plotW,
        float labelY)
    {
        if (axis is null || axis.Labels.Count == 0)
        {
            return;
        }

        var count = axis.Labels.Count;
        var slotW = plotW / count;
        var step = Math.Max(1, axis.LabelStep);
        var font = ChartFont.Regular(11.2f);

        for (var i = 0; i < count; i++)
        {
            var label = axis.Labels[i];
            if (string.IsNullOrEmpty(label))
            {
                continue;
            }

            var isLast = i == count - 1;
            if (i % step != 0 && !isLast)
            {
                continue;
            }

            if (axis.SkipPenultimateCollision && !isLast && (count - 1 - i) <= 2)
            {
                continue;
            }

            var cx = plotLeft + (i * slotW) + (slotW / 2f);
            canvas.DrawText(label, cx, labelY, font, theme.TextSecondary, ChartTextAlign.Center, ChartVerticalAlign.Top);
        }
    }

    private sealed record MeasuredLegendToken(
        bool IsSummary,
        bool IsChecked,
        bool ShowCheckbox,
        string PrefixText,
        string ValueText,
        string SuffixText,
        ChartColor Color,
        float TotalWidth,
        float TrailingGap);
}

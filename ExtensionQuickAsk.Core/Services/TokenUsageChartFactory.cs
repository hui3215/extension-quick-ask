using System.Globalization;
using System.Text;
using ExtensionQuickAsk.Core.Charts;
using ExtensionQuickAsk.Core.Localization;
using ExtensionQuickAsk.Core.Models;

namespace ExtensionQuickAsk.Core.Services;

public static class TokenUsageChartFactory
{
    public static (EChartOption Option, string Fingerprint) CreateActivityChart(
        TokenActivityHeatmap heatmap,
        TokenActivityMode mode,
        bool isDarkTheme)
    {
        ArgumentNullException.ThrowIfNull(heatmap);

        var theme = EChartTheme.Resolve(isDarkTheme);
        var fp = BuildHeatmapFingerprint(heatmap, mode);

        return mode switch
        {
            TokenActivityMode.Weekly => (CreateWeeklyBarOption(heatmap, theme), fp),
            TokenActivityMode.Cumulative => (CreateCumulativeAreaOption(heatmap, theme), fp),
            _ => (CreateDailyHeatmapOption(heatmap, theme), fp),
        };
    }

    public static (EChartOption Option, string Fingerprint) CreateModelTrendChart(
        TokenUsageDashboardData data,
        IReadOnlySet<string>? excludedModels,
        bool isDarkTheme)
    {
        ArgumentNullException.ThrowIfNull(data);

        var theme = EChartTheme.Resolve(isDarkTheme);
        var excluded = excludedModels ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var checkedModels = data.ModelSeries
            .Where(m => !excluded.Contains(m.Model))
            .ToList();
        var selectedTotal = checkedModels.Sum(m => m.TotalTokens);

        // ECharts-style header legend with colored vector checkboxes matching Screenshot 2
        var legendItems = new List<EChartLegendItem>(data.ModelSeries.Count);
        foreach (var model in data.ModelSeries)
        {
            var triad = theme.ModelTriads[model.ColorIndex % theme.ModelTriads.Count];
            legendItems.Add(new EChartLegendItem(
                Label: model.DisplayName,
                ValueText: TokenUsageReportFormatter.FormatLocalizedTokens(model.TotalTokens),
                ValueSuffix: " Tokens",
                Color: triad.Swatch,
                IsChecked: !excluded.Contains(model.Model),
                ShowCheckbox: true));
        }

        var legend = new EChartLegend(
            SummaryPrefix: CoreStrings.ChartSummaryTotalPrefix,
            SummaryValue: TokenUsageReportFormatter.FormatLocalizedTokens(selectedTotal),
            SummarySuffix: " Tokens",
            Items: legendItems);

        // Per-day side-by-side grouped 3-shade stacked vertical bars
        var dayCount = data.TrendDays.Count;
        var groups = new List<BarCategoryGroup>(dayCount);
        var xLabels = new List<string>(dayCount);

        foreach (var day in data.TrendDays)
        {
            xLabels.Add(CoreStrings.FormatMonthDay(day.Month, day.Day));
            var dayBars = new List<BarColumnItem>(checkedModels.Count);

            foreach (var model in checkedModels)
            {
                if (!model.DailyPoints.TryGetValue(day, out var pt) || pt.TotalTokens <= 0)
                {
                    continue;
                }

                var triad = theme.ModelTriads[model.ColorIndex % theme.ModelTriads.Count];
                var safeCached = Math.Min(Math.Max(0, pt.CachedTokens), Math.Max(0, pt.InputTokens));
                var uncachedIn = Math.Max(0, pt.InputTokens - safeCached);
                var output = Math.Max(0, pt.OutputTokens);

                var segments = new List<BarStackSegment>(3);
                if (safeCached + uncachedIn + output > 0)
                {
                    if (safeCached > 0)
                    {
                        segments.Add(new BarStackSegment(safeCached, triad.Base));
                    }

                    if (uncachedIn > 0)
                    {
                        segments.Add(new BarStackSegment(uncachedIn, triad.Mid));
                    }

                    if (output > 0)
                    {
                        segments.Add(new BarStackSegment(output, triad.Top));
                    }
                }
                else
                {
                    segments.Add(new BarStackSegment(pt.TotalTokens, triad.Mid));
                }

                dayBars.Add(new BarColumnItem(segments));
            }

            groups.Add(new BarCategoryGroup(dayBars));
        }

        var emptyText = data.ModelSeries.Count == 0
            ? CoreStrings.ChartEmptyNoModelUsage
            : checkedModels.Count == 0
                ? CoreStrings.ChartEmptyAllModelsUnchecked
                : CoreStrings.ChartEmptyNoModelUsage;

        var series = new GroupedStackedBarSeries(
            Groups: groups,
            MaxBarsPerGroup: Math.Max(1, checkedModels.Count),
            CenterActiveBars: true,
            BarGap: dayCount <= 10 ? 4.0f : 1.5f,
            MinBarWidth: dayCount <= 10 ? 9.0f : 2.5f,
            MaxBarWidth: dayCount <= 10 ? 28.0f : 12.0f,
            CornerRadius: 4.0f,
            DrawZeroBaselineTicks: false);

        var option = new EChartOption(
            Series: series,
            Legend: legend,
            Grid: new EChartGrid(
                PlotHeight: 204f,
                ShowSplitLines: true,
                SplitNumber: 4,
                ShowBaseline: true,
                ShowYAxisLabels: false,
                ShowTopScaleHint: true),
            XAxis: new EChartAxis(
                Labels: xLabels,
                LabelStep: dayCount <= 10 ? 1 : 5,
                SkipPenultimateCollision: dayCount > 10),
            FormatYValue: static v => TokenUsageReportFormatter.FormatLocalizedTokens((long)Math.Round(v)),
            FooterRightText: CoreStrings.ChartBarShadeFooter,
            EmptyStateText: emptyText);

        var fp = BuildModelTrendFingerprint(data, excluded);
        return (option, fp);
    }

    public static EChartOption CreateModelRankingHorizontalBarOption(
        IReadOnlyList<ModelTokenUsage> models,
        long grandTotalTokens,
        string rangeLabel,
        bool isDarkTheme)
    {
        ArgumentNullException.ThrowIfNull(models);

        var theme = EChartTheme.Resolve(isDarkTheme);
        var topModels = models.Take(8).ToList();
        var rows = new List<HorizontalBarRow>(topModels.Count);
        var inputColor = theme.ModelTriads[0].Mid;
        var cachedColor = theme.ModelTriads[1].Mid;
        var outputColor = theme.ModelTriads[4].Mid;

        foreach (var m in topModels)
        {
            var safeCached = Math.Min(Math.Max(0, m.CachedTokens), Math.Max(0, m.InputTokens));
            var uncachedIn = Math.Max(0, m.InputTokens - safeCached);
            var segments = new List<BarStackSegment>(3);
            if (uncachedIn > 0)
            {
                segments.Add(new BarStackSegment(uncachedIn, inputColor));
            }

            if (safeCached > 0)
            {
                segments.Add(new BarStackSegment(safeCached, cachedColor));
            }

            if (m.OutputTokens > 0)
            {
                segments.Add(new BarStackSegment(m.OutputTokens, outputColor));
            }

            var share = grandTotalTokens > 0 ? Math.Round((double)m.TotalTokens / grandTotalTokens * 100, 1) : 0.0;
            var rightText = string.Create(CultureInfo.InvariantCulture, $"{TokenUsageReportFormatter.FormatLocalizedTokens(m.TotalTokens)} ({share:0.#}%)");
            rows.Add(new HorizontalBarRow(TruncateLabel(m.Model, 22), segments, rightText));
        }

        return new EChartOption(
            Series: new HorizontalBarSeries(rows),
            Title: new EChartTitle(Text: CoreStrings.ChartModelRankingTitle(rangeLabel)),
            Legend: new EChartLegend(
                SummaryPrefix: null,
                SummaryValue: null,
                SummarySuffix: null,
                Items:
                [
                    new EChartLegendItem(CoreStrings.ChartLegendInput, string.Empty, string.Empty, inputColor, ShowCheckbox: false),
                    new EChartLegendItem(CoreStrings.ChartLegendCached, string.Empty, string.Empty, cachedColor, ShowCheckbox: false),
                    new EChartLegendItem(CoreStrings.ChartLegendOutput, string.Empty, string.Empty, outputColor, ShowCheckbox: false),
                ]),
            EmptyStateText: CoreStrings.ChartEmptyNoRanking);
    }

    public static EChartOption CreateDistributionDonutOption(
        string title,
        IReadOnlyList<(string Label, long Value)> slices,
        long grandTotal,
        bool isDarkTheme)
    {
        ArgumentNullException.ThrowIfNull(slices);

        var theme = EChartTheme.Resolve(isDarkTheme);
        var positive = slices.Where(s => s.Value > 0).OrderByDescending(s => s.Value).ToList();
        var collapsed = new List<(string Label, long Value)>(6);
        if (positive.Count <= 6)
        {
            collapsed.AddRange(positive);
        }
        else
        {
            collapsed.AddRange(positive.Take(5));
            collapsed.Add((CoreStrings.TokenOtherSliceLabel, positive.Skip(5).Sum(x => x.Value)));
        }

        var sum = Math.Max(1L, collapsed.Sum(x => x.Value));
        var items = new List<DonutSliceItem>(collapsed.Count);
        for (var i = 0; i < collapsed.Count; i++)
        {
            var (label, val) = collapsed[i];
            var pct = Math.Round((double)val / sum * 100, 1);
            items.Add(new DonutSliceItem(
                Label: TruncateLabel(label, 20),
                Value: val,
                Color: theme.SeriesPalette[i % theme.SeriesPalette.Count],
                RightValueText: string.Create(CultureInfo.InvariantCulture, $"{TokenUsageReportFormatter.FormatLocalizedTokens(val)} · {pct:0.#}%")));
        }

        return new EChartOption(
            Series: new DonutPieSeries(
                Slices: items,
                CenterPrimaryText: TokenUsageReportFormatter.FormatLocalizedTokens(grandTotal),
                CenterSecondaryText: "Tokens"),
            Title: new EChartTitle(Text: title),
            EmptyStateText: CoreStrings.ChartEmptyNoDistribution);
    }

    private static EChartOption CreateDailyHeatmapOption(TokenActivityHeatmap heatmap, EChartTheme theme)
    {
        var totalCells = heatmap.Cells.Count;
        var numCols = Math.Max(1, (totalCells + 6) / 7);
        var entries = new List<CalendarHeatmapEntry>(totalCells);
        var monthTicks = new List<CalendarMonthTick>(13);

        var lastLabeledMonth = -1;
        var lastLabeledCol = -10;

        for (var i = 0; i < totalCells; i++)
        {
            var cell = heatmap.Cells[i];
            var col = i / 7;
            var row = i % 7;
            entries.Add(new CalendarHeatmapEntry(col, row, cell.IntensityLevel, cell.TotalTokens));

            if ((col == 0 && row == 0 && cell.Date.Day <= 12) || cell.Date.Day == 1)
            {
                if (cell.Date.Month != lastLabeledMonth && (col - lastLabeledCol) >= 3)
                {
                    monthTicks.Add(new CalendarMonthTick(col, CoreStrings.FormatMonthShort(cell.Date.Month)));
                    lastLabeledMonth = cell.Date.Month;
                    lastLabeledCol = col;
                }
            }
        }

        var summaryLeft = heatmap.TotalTokensInYear > 0
            ? CoreStrings.ChartHeatmapSummary(
                TokenUsageReportFormatter.FormatLocalizedTokens(heatmap.TotalTokensInYear, spaceBeforeUnit: true),
                TokenUsageReportFormatter.FormatLocalizedTokens(heatmap.MaxDayTokens, spaceBeforeUnit: true))
            : CoreStrings.ChartHeatmapEmpty;

        return new EChartOption(
            Series: new CalendarHeatmapSeries(
                NumColumns: numCols,
                NumRows: 7,
                Entries: entries,
                MonthTicks: monthTicks,
                CellGap: 3.0f,
                CellCornerRadius: 2.5f),
            VisualMap: new EChartVisualMap(
                MinLabel: CoreStrings.ChartHeatmapMin,
                MaxLabel: CoreStrings.ChartHeatmapMax,
                Levels: theme.HeatmapLevels,
                FooterLeftText: summaryLeft));
    }

    private static EChartOption CreateWeeklyBarOption(TokenActivityHeatmap heatmap, EChartTheme theme)
    {
        var totalCells = heatmap.Cells.Count;
        var numWeeks = Math.Max(1, (totalCells + 6) / 7);
        var weeklyTotals = new long[numWeeks];
        var weekStarts = new DateOnly[numWeeks];

        for (var i = 0; i < totalCells; i++)
        {
            var w = i / 7;
            if (i % 7 == 0)
            {
                weekStarts[w] = heatmap.Cells[i].Date;
            }

            weeklyTotals[w] += heatmap.Cells[i].TotalTokens;
        }

        var maxWeek = weeklyTotals.Length > 0 ? weeklyTotals.Max() : 0L;
        var groups = new List<BarCategoryGroup>(numWeeks);
        var xLabels = new List<string>(numWeeks);
        var lastLabeledMonth = -1;
        var lastLabeledCol = -10;

        for (var w = 0; w < numWeeks; w++)
        {
            var val = weeklyTotals[w];
            if (val > 0)
            {
                var ratio = maxWeek > 0 ? Math.Sqrt((double)val / maxWeek) : 0.0;
                var lv = ratio switch
                {
                    <= 0.30 => 1,
                    <= 0.55 => 2,
                    <= 0.80 => 3,
                    _ => 4,
                };
                groups.Add(new BarCategoryGroup([new BarColumnItem([new BarStackSegment(val, theme.HeatmapLevels[lv])])]));
            }
            else
            {
                groups.Add(new BarCategoryGroup([]));
            }

            var wd = weekStarts[w];
            if (((w == 0 && wd.Day <= 12) || wd.Day <= 7) && wd.Month != lastLabeledMonth && (w - lastLabeledCol) >= 3)
            {
                xLabels.Add(CoreStrings.FormatMonthShort(wd.Month));
                lastLabeledMonth = wd.Month;
                lastLabeledCol = w;
            }
            else
            {
                xLabels.Add(string.Empty);
            }
        }

        var annotation = maxWeek > 0
            ? CoreStrings.ChartWeeklyPeak(TokenUsageReportFormatter.FormatLocalizedTokens(maxWeek, spaceBeforeUnit: true))
            : CoreStrings.ChartWeeklyEmptyAnnotation;

        return new EChartOption(
            Series: new GroupedStackedBarSeries(
                Groups: groups,
                MaxBarsPerGroup: 1,
                CenterActiveBars: true,
                BarGap: 2.0f,
                MinBarWidth: 4.0f,
                MaxBarWidth: 12.0f,
                CornerRadius: 3.0f,
                DrawZeroBaselineTicks: true),
            Title: new EChartTitle(RightAnnotation: annotation),
            Grid: new EChartGrid(
                PlotHeight: 132f,
                ShowSplitLines: true,
                SplitNumber: 3,
                ShowBaseline: true,
                ShowYAxisLabels: true,
                ShowTopScaleHint: true),
            XAxis: new EChartAxis(Labels: xLabels, LabelStep: 1),
            FormatYValue: static v => TokenUsageReportFormatter.FormatLocalizedTokens((long)Math.Round(v)),
            EmptyStateText: CoreStrings.ChartWeeklyEmptyState);
    }

    private static EChartOption CreateCumulativeAreaOption(TokenActivityHeatmap heatmap, EChartTheme theme)
    {
        var totalCells = heatmap.Cells.Count;
        var numWeeks = Math.Max(1, (totalCells + 6) / 7);
        var values = new List<double>(numWeeks);
        var xLabels = new List<string>(numWeeks);
        long running = 0;
        var lastLabeledMonth = -1;
        var lastLabeledCol = -10;

        for (var w = 0; w < numWeeks; w++)
        {
            var startIdx = w * 7;
            var wd = startIdx < totalCells ? heatmap.Cells[startIdx].Date : heatmap.EndDate;
            for (var d = 0; d < 7 && (startIdx + d) < totalCells; d++)
            {
                running += heatmap.Cells[startIdx + d].TotalTokens;
            }

            values.Add(running);

            if (((w == 0 && wd.Day <= 12) || wd.Day <= 7) && wd.Month != lastLabeledMonth && (w - lastLabeledCol) >= 3)
            {
                xLabels.Add(CoreStrings.FormatMonthShort(wd.Month));
                lastLabeledMonth = wd.Month;
                lastLabeledCol = w;
            }
            else
            {
                xLabels.Add(string.Empty);
            }
        }

        var annotation = running > 0
            ? CoreStrings.ChartCumulativeTotal(TokenUsageReportFormatter.FormatLocalizedTokens(running, spaceBeforeUnit: true))
            : CoreStrings.ChartCumulativeEmptyAnnotation;

        return new EChartOption(
            Series: new LineAreaSeries(
                Values: values,
                LineColor: theme.AccentLine,
                LineWidth: 2.3f,
                Smooth: true,
                ShowAreaGradient: true,
                AreaTopOpacity: theme.IsDark ? 0.34f : 0.24f,
                AreaBottomOpacity: 0.02f,
                ShowEndMarker: true,
                EndMarkerLabel: running > 0 ? TokenUsageReportFormatter.FormatLocalizedTokens(running) : null),
            Title: new EChartTitle(RightAnnotation: annotation),
            Grid: new EChartGrid(
                PlotHeight: 132f,
                ShowSplitLines: true,
                SplitNumber: 3,
                ShowBaseline: true,
                ShowYAxisLabels: true,
                ShowTopScaleHint: true),
            XAxis: new EChartAxis(Labels: xLabels, LabelStep: 1),
            FormatYValue: static v => TokenUsageReportFormatter.FormatLocalizedTokens((long)Math.Round(v)),
            EmptyStateText: CoreStrings.ChartCumulativeEmptyState);
    }

    private static string BuildHeatmapFingerprint(TokenActivityHeatmap heatmap, TokenActivityMode mode)
    {
        var sb = new StringBuilder(512);
        sb.Append("act|").Append((int)mode).Append('|')
            .Append(heatmap.StartDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append('|')
            .Append(heatmap.EndDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append('|')
            .Append(heatmap.TotalTokensInYear).Append('|')
            .Append(heatmap.MaxDayTokens);
        for (var i = 0; i < heatmap.Cells.Count; i++)
        {
            var c = heatmap.Cells[i];
            if (c.TotalTokens > 0)
            {
                sb.Append(';').Append(i).Append(':').Append(c.TotalTokens).Append(':').Append(c.IntensityLevel);
            }
        }

        return sb.ToString();
    }

    private static string BuildModelTrendFingerprint(TokenUsageDashboardData data, IReadOnlySet<string> excluded)
    {
        var sb = new StringBuilder(512);
        sb.Append("trend|").Append((int)data.TrendWindow).Append('|')
            .Append(data.ReferenceToday.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        foreach (var m in data.ModelSeries)
        {
            sb.Append('|').Append(m.Model).Append(':').Append(excluded.Contains(m.Model) ? '0' : '1')
                .Append(':').Append(m.TotalTokens);
            foreach (var d in data.TrendDays)
            {
                if (m.DailyPoints.TryGetValue(d, out var pt) && pt.TotalTokens > 0)
                {
                    sb.Append(',').Append(d.DayNumber).Append('=').Append(pt.InputTokens)
                        .Append('/').Append(pt.CachedTokens).Append('/').Append(pt.OutputTokens);
                }
            }
        }

        return sb.ToString();
    }

    private static string TruncateLabel(string text, int maxLen)
    {
        var trimmed = text?.Trim() ?? string.Empty;
        return trimmed.Length <= maxLen ? trimmed : trimmed[..(maxLen - 1)] + "…";
    }
}

namespace ExtensionQuickAsk.Core.Charts;

public sealed record EChartTitle(
    string? Text = null,
    string? Subtext = null,
    string? RightAnnotation = null);

public sealed record EChartLegendItem(
    string Label,
    string ValueText,
    string ValueSuffix,
    ChartColor Color,
    bool IsChecked = true,
    bool ShowCheckbox = true);

public sealed record EChartLegend(
    string? SummaryPrefix,
    string? SummaryValue,
    string? SummarySuffix,
    IReadOnlyList<EChartLegendItem> Items);

public sealed record EChartGrid(
    float PlotHeight = 204f,
    bool ShowSplitLines = true,
    int SplitNumber = 4,
    bool ShowBaseline = true,
    bool ShowYAxisLabels = false,
    bool ShowTopScaleHint = true);

public sealed record EChartAxis(
    IReadOnlyList<string> Labels,
    int LabelStep = 1,
    bool SkipPenultimateCollision = false);

public sealed record EChartVisualMap(
    string MinLabel,
    string MaxLabel,
    IReadOnlyList<ChartColor> Levels,
    string? FooterLeftText = null);

public abstract record EChartSeries;

public sealed record CalendarHeatmapEntry(
    int Column,
    int Row,
    int Level,
    long Value);

public sealed record CalendarMonthTick(
    int Column,
    string Label);

public sealed record CalendarHeatmapSeries(
    int NumColumns,
    int NumRows,
    IReadOnlyList<CalendarHeatmapEntry> Entries,
    IReadOnlyList<CalendarMonthTick> MonthTicks,
    float CellGap = 3.0f,
    float CellCornerRadius = 2.5f) : EChartSeries;

public sealed record BarStackSegment(
    double Value,
    ChartColor Color);

public sealed record BarColumnItem(
    IReadOnlyList<BarStackSegment> Segments,
    string? TopLabel = null)
{
    public double TotalValue
    {
        get
        {
            double sum = 0;
            for (var i = 0; i < Segments.Count; i++)
            {
                if (Segments[i].Value > 0)
                {
                    sum += Segments[i].Value;
                }
            }

            return sum;
        }
    }
}

public sealed record BarCategoryGroup(
    IReadOnlyList<BarColumnItem> Bars);

public sealed record GroupedStackedBarSeries(
    IReadOnlyList<BarCategoryGroup> Groups,
    int MaxBarsPerGroup = 1,
    bool CenterActiveBars = true,
    float BarGap = 4.0f,
    float MinBarWidth = 6.0f,
    float MaxBarWidth = 28.0f,
    float CornerRadius = 4.0f,
    bool DrawZeroBaselineTicks = false) : EChartSeries;

public sealed record LineAreaSeries(
    IReadOnlyList<double> Values,
    ChartColor LineColor,
    float LineWidth = 2.2f,
    bool Smooth = true,
    bool ShowAreaGradient = true,
    float AreaTopOpacity = 0.30f,
    float AreaBottomOpacity = 0.02f,
    bool ShowEndMarker = true,
    string? EndMarkerLabel = null) : EChartSeries;

public sealed record HorizontalBarRow(
    string Label,
    IReadOnlyList<BarStackSegment> Segments,
    string RightValueText);

public sealed record HorizontalBarSeries(
    IReadOnlyList<HorizontalBarRow> Rows,
    float RowHeight = 36f,
    float BarHeight = 16f,
    float LabelColumnWidth = 176f,
    float ValueColumnWidth = 128f) : EChartSeries;

public sealed record DonutSliceItem(
    string Label,
    double Value,
    ChartColor Color,
    string RightValueText);

public sealed record DonutPieSeries(
    IReadOnlyList<DonutSliceItem> Slices,
    string CenterPrimaryText,
    string CenterSecondaryText,
    float OuterRadius = 74f,
    float StrokeWidth = 24f,
    float PadAngleDeg = 2.2f) : EChartSeries;

public sealed record EChartOption(
    EChartSeries Series,
    EChartTitle? Title = null,
    EChartLegend? Legend = null,
    EChartGrid? Grid = null,
    EChartAxis? XAxis = null,
    Func<double, string>? FormatYValue = null,
    EChartVisualMap? VisualMap = null,
    string? FooterRightText = null,
    string? EmptyStateText = null,
    float CardCornerRadius = 10f);

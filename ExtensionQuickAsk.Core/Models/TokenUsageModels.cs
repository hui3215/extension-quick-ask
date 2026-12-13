namespace ExtensionQuickAsk.Core.Models;

public static class TokenUsageSources
{
    public const string Chat = "chat";
    public const string Continuation = "continuation";
    public const string Regenerate = "regenerate";
    public const string ContextSummary = "context_summary";
    public const string MemoryExtract = "memory_extract";
    public const string TodoExtract = "todo_extract";

    public static string Normalize(string? source) => source?.Trim().ToLowerInvariant() switch
    {
        Chat => Chat,
        Continuation => Continuation,
        Regenerate => Regenerate,
        ContextSummary => ContextSummary,
        MemoryExtract => MemoryExtract,
        TodoExtract => TodoExtract,
        _ => Chat,
    };

    public static string GetDisplayName(string? source) => Normalize(source) switch
    {
        Chat => "日常对话",
        Continuation => "断点续传",
        Regenerate => "重新生成",
        ContextSummary => "上下文摘要压缩",
        MemoryExtract => "长期记忆提炼",
        TodoExtract => "待办事项提取",
        _ => "日常对话",
    };
}

public enum TokenUsageTimeRange
{
    Today = 0,
    Last7Days = 1,
    Last30Days = 2,
    ThisMonth = 3,
    AllTime = 4,
}

public enum TokenActivityMode
{
    Daily = 0,
    Weekly = 1,
    Cumulative = 2,
}

public enum TokenTrendWindow
{
    Last7Days = 0,
    Last30Days = 1,
}

public sealed class TokenUsageRecord
{
    public long Id { get; set; }

    public long CreatedAtUtc { get; set; }

    public string LocalDate { get; set; } = string.Empty;

    public string ProviderId { get; set; } = string.Empty;

    public string ProviderDisplayName { get; set; } = string.Empty;

    public string Model { get; set; } = string.Empty;

    public string? SessionId { get; set; }

    public string? SessionTitle { get; set; }

    public long? MessageId { get; set; }

    public string UsageSource { get; set; } = TokenUsageSources.Chat;

    public int InputTokens { get; set; }

    public int OutputTokens { get; set; }

    public int CachedTokens { get; set; }

    public int TotalTokens { get; set; }

    public bool IsEstimated { get; set; }

    public long ElapsedMs { get; set; }

    public double? EstimatedCostUsd { get; set; }
}

public sealed record TokenUsageOverview(
    int TotalRequests,
    long InputTokens,
    long OutputTokens,
    long CachedTokens,
    long TotalTokens,
    int EstimatedRequests,
    long TotalElapsedMs,
    double EstimatedCostUsd,
    bool HasCostEstimate)
{
    public double CacheHitRate =>
        InputTokens <= 0 ? 0.0 : Math.Min(1.0, (double)CachedTokens / InputTokens);

    public long AverageElapsedMs =>
        TotalRequests <= 0 ? 0 : TotalElapsedMs / TotalRequests;

    public double EstimatedRatio =>
        TotalRequests <= 0 ? 0.0 : (double)EstimatedRequests / TotalRequests;
}

public sealed record ModelTokenUsage(
    string ProviderId,
    string ProviderDisplayName,
    string Model,
    int Requests,
    long InputTokens,
    long OutputTokens,
    long CachedTokens,
    long TotalTokens,
    double EstimatedCostUsd,
    bool HasCostEstimate)
{
    public double CacheHitRate =>
        InputTokens <= 0 ? 0.0 : Math.Min(1.0, (double)CachedTokens / InputTokens);
}

public sealed record ProviderTokenUsage(
    string ProviderId,
    string ProviderDisplayName,
    int Requests,
    long InputTokens,
    long OutputTokens,
    long CachedTokens,
    long TotalTokens,
    double EstimatedCostUsd,
    bool HasCostEstimate,
    IReadOnlyList<ModelTokenUsage> Models)
{
    public double CacheHitRate =>
        InputTokens <= 0 ? 0.0 : Math.Min(1.0, (double)CachedTokens / InputTokens);
}

public sealed record SourceTokenUsage(
    string UsageSource,
    int Requests,
    long InputTokens,
    long OutputTokens,
    long CachedTokens,
    long TotalTokens,
    double EstimatedCostUsd,
    bool HasCostEstimate);

public sealed record DailyTokenUsage(
    string LocalDate,
    int Requests,
    long InputTokens,
    long OutputTokens,
    long CachedTokens,
    long TotalTokens,
    double EstimatedCostUsd,
    bool HasCostEstimate = false,
    string? TopModel = null)
{
    public double CacheHitRate =>
        InputTokens <= 0 ? 0.0 : Math.Min(1.0, (double)CachedTokens / InputTokens);
}

public sealed record TokenUsageQuickSummary(
    long TodayTokens,
    long MonthTokens,
    int TodayRequests,
    int MonthRequests);

public sealed record TokenUsageReport(
    TokenUsageTimeRange TimeRange,
    string? SearchQuery,
    TokenUsageOverview Overview,
    IReadOnlyList<DailyTokenUsage> ByDate,
    IReadOnlyList<ProviderTokenUsage> ByProvider,
    IReadOnlyList<ModelTokenUsage> ByModel,
    IReadOnlyList<SourceTokenUsage> BySource,
    IReadOnlyList<DailyTokenUsage> DailyTrend);

public sealed record TokenActivityOverview(
    long TotalTokens,
    int TotalRequests,
    long PeakDayTokens,
    string? PeakDayDate,
    long TotalElapsedMs,
    int CurrentStreakDays,
    int LongestStreakDays,
    int ActiveDaysCount);

public sealed record HeatmapDayCell(
    DateOnly Date,
    long TotalTokens,
    int Requests,
    int IntensityLevel);

public sealed record TokenActivityHeatmap(
    DateOnly StartDate,
    DateOnly EndDate,
    IReadOnlyList<HeatmapDayCell> Cells,
    long MaxDayTokens,
    long TotalTokensInYear);

public sealed record TokenTrendKpiSnapshot(
    int WindowDays,
    double CacheHitRate,
    long TotalTokens,
    long DailyAverageTokens,
    double PrevCacheHitRate,
    long PrevTotalTokens,
    long PrevDailyAverageTokens,
    double? CacheHitRateDeltaPct,
    double? TotalTokensDeltaPct,
    double? DailyAvgDeltaPct,
    bool HasPreviousPeriodData);

public sealed record ModelDailyPoint(
    DateOnly Date,
    long InputTokens,
    long CachedTokens,
    long OutputTokens,
    long TotalTokens);

public sealed record ModelTrendSeries(
    string Model,
    string DisplayName,
    string ProviderId,
    long TotalTokens,
    long InputTokens,
    long CachedTokens,
    long OutputTokens,
    int Requests,
    int ColorIndex,
    IReadOnlyDictionary<DateOnly, ModelDailyPoint> DailyPoints);

public sealed record TokenUsageDashboardData(
    DateOnly ReferenceToday,
    TokenActivityOverview ActivityOverview,
    TokenActivityHeatmap Heatmap,
    TokenTrendWindow TrendWindow,
    TokenTrendKpiSnapshot TrendKpi,
    IReadOnlyList<DateOnly> TrendDays,
    IReadOnlyList<ModelTrendSeries> ModelSeries);

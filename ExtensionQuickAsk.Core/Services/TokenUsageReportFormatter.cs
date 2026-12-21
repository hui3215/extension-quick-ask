using System.Globalization;
using System.Text;
using ExtensionQuickAsk.Core.Localization;
using ExtensionQuickAsk.Core.Models;

namespace ExtensionQuickAsk.Core.Services;

public static class TokenUsageReportFormatter
{
    public static string FormatCompactTokens(long tokens)
    {
        if (tokens < 0)
        {
            tokens = 0;
        }

        if (tokens >= 1_000_000_000)
        {
            return $"{(tokens / 1_000_000_000.0).ToString("0.##", CultureInfo.InvariantCulture)}B";
        }

        if (tokens >= 1_000_000)
        {
            return $"{(tokens / 1_000_000.0).ToString("0.##", CultureInfo.InvariantCulture)}M";
        }

        if (tokens >= 1_000)
        {
            return $"{(tokens / 1_000.0).ToString("0.#", CultureInfo.InvariantCulture)}K";
        }

        return tokens.ToString(CultureInfo.InvariantCulture);
    }

    public static string FormatChineseTokens(long tokens, bool spaceBeforeUnit = false)
    {
        if (tokens < 0)
        {
            tokens = 0;
        }

        if (tokens >= 100_000_000)
        {
            var val = (tokens / 100_000_000.0).ToString("0.#", CultureInfo.InvariantCulture);
            return spaceBeforeUnit ? $"{val} 亿" : $"{val}亿";
        }

        if (tokens >= 10_000)
        {
            var val = (tokens / 10_000.0).ToString("0.#", CultureInfo.InvariantCulture);
            return spaceBeforeUnit ? $"{val} 万" : $"{val}万";
        }

        return tokens.ToString("N0", CultureInfo.InvariantCulture);
    }

    public static string FormatChineseDuration(long totalElapsedMs)
    {
        if (totalElapsedMs <= 0)
        {
            return "0 分钟";
        }

        if (totalElapsedMs < 1000)
        {
            return "< 1 秒";
        }

        var span = TimeSpan.FromMilliseconds(totalElapsedMs);
        var totalDays = (int)span.TotalDays;
        if (totalDays > 0)
        {
            if (span.Hours == 0 && span.Minutes == 0)
            {
                return string.Create(CultureInfo.InvariantCulture, $"{totalDays} 天");
            }

            if (span.Minutes == 0)
            {
                return string.Create(CultureInfo.InvariantCulture, $"{totalDays}天 {span.Hours}小时");
            }

            return string.Create(CultureInfo.InvariantCulture, $"{totalDays}天 {span.Hours}时 {span.Minutes}分");
        }

        if (span.Hours > 0)
        {
            return span.Minutes > 0
                ? string.Create(CultureInfo.InvariantCulture, $"{span.Hours}小时 {span.Minutes}分")
                : string.Create(CultureInfo.InvariantCulture, $"{span.Hours} 小时");
        }

        if (span.Minutes > 0)
        {
            return span.Seconds > 0
                ? string.Create(CultureInfo.InvariantCulture, $"{span.Minutes}分 {span.Seconds}秒")
                : string.Create(CultureInfo.InvariantCulture, $"{span.Minutes} 分钟");
        }

        return string.Create(CultureInfo.InvariantCulture, $"{span.Seconds} 秒");
    }

    public static string FormatLocalizedTokens(long tokens, bool spaceBeforeUnit = false) =>
        AppLocalization.IsZh
            ? FormatChineseTokens(tokens, spaceBeforeUnit)
            : FormatCompactTokens(tokens);

    public static string FormatLocalizedDuration(long totalElapsedMs) =>
        CoreStrings.FormatLocalizedDuration(totalElapsedMs);

    public static (string Text, int Direction) FormatDeltaPercent(
        double? deltaPct,
        bool hasPreviousPeriodData,
        long currentValue = 0)
    {
        if (!deltaPct.HasValue)
        {
            return currentValue > 0 ? (CoreStrings.TokenDeltaNew, 1) : ("--", 0);
        }

        if (!hasPreviousPeriodData && currentValue <= 0)
        {
            return ("--", 0);
        }

        var rounded = Math.Round(deltaPct.Value, 0, MidpointRounding.AwayFromZero);
        if (Math.Abs(rounded) < 0.5)
        {
            return ("+0%", 1);
        }

        if (rounded > 0)
        {
            return (string.Create(CultureInfo.InvariantCulture, $"+{rounded:0}%"), 1);
        }

        return (string.Create(CultureInfo.InvariantCulture, $"{rounded:0}%"), -1);
    }

    public static string FormatUsd(double? usd)
    {
        if (!usd.HasValue)
        {
            return "—";
        }

        var val = Math.Max(0.0, usd.Value);
        if (val == 0.0)
        {
            return "$0.00";
        }

        if (val < 0.01)
        {
            return "$" + val.ToString("0.0000", CultureInfo.InvariantCulture);
        }

        if (val < 1.0)
        {
            return "$" + val.ToString("0.000", CultureInfo.InvariantCulture);
        }

        return "$" + val.ToString("0.00", CultureInfo.InvariantCulture);
    }

    public static string GetTimeRangeDisplayName(TokenUsageTimeRange range) =>
        CoreStrings.TokenTimeRangeDisplayName(range);

    public static TokenUsageTimeRange ParseFilterId(string? filterId) => filterId?.Trim().ToLowerInvariant() switch
    {
        "today" => TokenUsageTimeRange.Today,
        "7d" => TokenUsageTimeRange.Last7Days,
        "30d" => TokenUsageTimeRange.Last30Days,
        "month" => TokenUsageTimeRange.ThisMonth,
        "all" => TokenUsageTimeRange.AllTime,
        _ => TokenUsageTimeRange.Last7Days,
    };

    public static string BuildDailySummaryTableMarkdown(IReadOnlyList<DailyTokenUsage> daily, bool showCost)
    {
        var nonZero = daily.Where(d => d.TotalTokens > 0 || d.Requests > 0).ToList();
        if (nonZero.Count == 0)
        {
            return CoreStrings.TokenNoDailyUsage;
        }

        var sb = new StringBuilder(1024);
        sb.AppendLine(CoreStrings.TokenDailyTableHeader(showCost));
        sb.AppendLine(showCost
            ? "| :--- | ---: | ---: | ---: | ---: | ---: | ---: |"
            : "| :--- | ---: | ---: | ---: | ---: | ---: |");

        foreach (var day in nonZero)
        {
            var shortDate = day.LocalDate.Length >= 10 ? day.LocalDate[5..] : day.LocalDate;
            if (showCost)
            {
                sb.AppendLine(CultureInfo.InvariantCulture,
                    $"| `{shortDate}` | {FormatCompactTokens(day.InputTokens)} | {FormatCompactTokens(day.OutputTokens)} | {FormatCompactTokens(day.CachedTokens)} | **{FormatCompactTokens(day.TotalTokens)}** | {day.Requests} | {(day.HasCostEstimate ? FormatUsd(day.EstimatedCostUsd) : "—")} |");
            }
            else
            {
                sb.AppendLine(CultureInfo.InvariantCulture,
                    $"| `{shortDate}` | {FormatCompactTokens(day.InputTokens)} | {FormatCompactTokens(day.OutputTokens)} | {FormatCompactTokens(day.CachedTokens)} | **{FormatCompactTokens(day.TotalTokens)}** | {day.Requests} |");
            }
        }

        return sb.ToString().TrimEnd();
    }

    public static string BuildMarkdownReport(TokenUsageReport report, bool showCost)
    {
        var sb = new StringBuilder(2048);
        var rangeName = GetTimeRangeDisplayName(report.TimeRange);
        var ov = report.Overview;

        sb.AppendLine(CoreStrings.TokenReportTitle(rangeName));
        sb.AppendLine();
        sb.AppendLine(CoreStrings.TokenReportGeneratedAt(DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)));
        if (!string.IsNullOrWhiteSpace(report.SearchQuery))
        {
            sb.AppendLine(CoreStrings.TokenReportFilter(report.SearchQuery));
        }

        sb.AppendLine(CoreStrings.TokenReportTotalLine(ov.TotalTokens, FormatCompactTokens(ov.TotalTokens)));
        sb.AppendLine(CoreStrings.TokenReportBreakdownLine(ov.InputTokens, ov.OutputTokens, ov.CachedTokens, Math.Round(ov.CacheHitRate * 100, 1)));
        sb.AppendLine(CoreStrings.TokenReportRequestsLine(ov.TotalRequests, ov.AverageElapsedMs / 1000.0));
        if (ov.EstimatedRequests > 0)
        {
            sb.AppendLine(CoreStrings.TokenReportEstimatedLine(ov.EstimatedRequests, ov.TotalRequests, Math.Round(ov.EstimatedRatio * 100, 1)));
        }

        if (showCost && ov.HasCostEstimate)
        {
            sb.AppendLine(CoreStrings.TokenReportCostLine(FormatUsd(ov.EstimatedCostUsd)));
        }

        if (report.ByDate.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine(CoreStrings.TokenSectionByDate);
            sb.AppendLine();
            sb.AppendLine(BuildDailySummaryTableMarkdown(report.ByDate, showCost));
        }

        if (report.ByModel.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine(CoreStrings.TokenSectionByModel);
            sb.AppendLine();
            sb.AppendLine(CoreStrings.TokenModelTableHeader(showCost));
            sb.AppendLine(showCost
                ? "| :--- | :--- | ---: | ---: | ---: | ---: | ---: | ---: |"
                : "| :--- | :--- | ---: | ---: | ---: | ---: | ---: |");
            foreach (var m in report.ByModel)
            {
                var share = ov.TotalTokens > 0 ? Math.Round((double)m.TotalTokens / ov.TotalTokens * 100, 1) : 0.0;
                if (showCost)
                {
                    sb.AppendLine(CultureInfo.InvariantCulture, $"| `{EscapePipe(m.Model)}` | {EscapePipe(m.ProviderDisplayName)} | {FormatCompactTokens(m.InputTokens)} | {FormatCompactTokens(m.OutputTokens)} | {FormatCompactTokens(m.CachedTokens)} | {FormatCompactTokens(m.TotalTokens)} | {share:0.#}% | {(m.HasCostEstimate ? FormatUsd(m.EstimatedCostUsd) : "—")} |");
                }
                else
                {
                    sb.AppendLine(CultureInfo.InvariantCulture, $"| `{EscapePipe(m.Model)}` | {EscapePipe(m.ProviderDisplayName)} | {FormatCompactTokens(m.InputTokens)} | {FormatCompactTokens(m.OutputTokens)} | {FormatCompactTokens(m.CachedTokens)} | {FormatCompactTokens(m.TotalTokens)} | {share:0.#}% |");
                }
            }
        }

        if (report.ByProvider.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine(CoreStrings.TokenSectionByProvider);
            sb.AppendLine();
            sb.AppendLine(CoreStrings.TokenProviderTableHeader(showCost));
            sb.AppendLine(showCost
                ? "| :--- | ---: | ---: | ---: | ---: | ---: |"
                : "| :--- | ---: | ---: | ---: | ---: |");
            foreach (var p in report.ByProvider)
            {
                var share = ov.TotalTokens > 0 ? Math.Round((double)p.TotalTokens / ov.TotalTokens * 100, 1) : 0.0;
                var cachePct = Math.Round(p.CacheHitRate * 100, 1);
                if (showCost)
                {
                    sb.AppendLine(CultureInfo.InvariantCulture, $"| {EscapePipe(p.ProviderDisplayName)} | {FormatCompactTokens(p.TotalTokens)} | {share:0.#}% | {cachePct:0.#}% | {p.Requests} | {(p.HasCostEstimate ? FormatUsd(p.EstimatedCostUsd) : "—")} |");
                }
                else
                {
                    sb.AppendLine(CultureInfo.InvariantCulture, $"| {EscapePipe(p.ProviderDisplayName)} | {FormatCompactTokens(p.TotalTokens)} | {share:0.#}% | {cachePct:0.#}% | {p.Requests} |");
                }
            }
        }

        if (report.BySource.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine(CoreStrings.TokenSectionBySource);
            sb.AppendLine();
            sb.AppendLine(CoreStrings.TokenSourceTableHeader);
            sb.AppendLine("| :--- | ---: | ---: | ---: |");
            foreach (var s in report.BySource)
            {
                var share = ov.TotalTokens > 0 ? Math.Round((double)s.TotalTokens / ov.TotalTokens * 100, 1) : 0.0;
                sb.AppendLine(CultureInfo.InvariantCulture, $"| {TokenUsageSources.GetDisplayName(s.UsageSource)} | {s.Requests} | {FormatCompactTokens(s.TotalTokens)} | {share:0.#}% |");
            }
        }

        return sb.ToString().TrimEnd();
    }

    public static string BuildDashboardMarkdownReport(
        TokenUsageDashboardData dashboard,
        TokenUsageReport report,
        bool showCost)
    {
        var act = dashboard.ActivityOverview;
        var trend = dashboard.TrendKpi;
        var windowLabel = CoreStrings.TokenTrendWindowLabel(dashboard.TrendWindow);

        var sb = new StringBuilder(2048);
        sb.AppendLine(CoreStrings.TokenReportTitle(windowLabel));
        sb.AppendLine();
        sb.AppendLine(CoreStrings.TokenSectionActivityOverview);
        sb.AppendLine();
        sb.AppendLine(CoreStrings.TokenActivityTableHeader);
        sb.AppendLine("| :---: | :---: | :---: | :---: | :---: |");
        var peakSuffix = string.IsNullOrWhiteSpace(act.PeakDayDate)
            ? string.Empty
            : (AppLocalization.IsZh ? $"（{act.PeakDayDate}）" : $" ({act.PeakDayDate})");
        sb.AppendLine(CultureInfo.InvariantCulture,
            $"| **{FormatLocalizedTokens(act.TotalTokens, spaceBeforeUnit: true)}** | **{FormatLocalizedTokens(act.PeakDayTokens, spaceBeforeUnit: true)}**{peakSuffix} | **{FormatLocalizedDuration(act.TotalElapsedMs)}** | **{CoreStrings.TokenDaysCount(act.CurrentStreakDays)}** | **{CoreStrings.TokenDaysCount(act.LongestStreakDays)}** |");
        sb.AppendLine();

        var (cacheDelta, _) = FormatDeltaPercent(trend.CacheHitRateDeltaPct, trend.HasPreviousPeriodData, trend.TotalTokens);
        var (totalDelta, _) = FormatDeltaPercent(trend.TotalTokensDeltaPct, trend.HasPreviousPeriodData, trend.TotalTokens);
        var (avgDelta, _) = FormatDeltaPercent(trend.DailyAvgDeltaPct, trend.HasPreviousPeriodData, trend.DailyAverageTokens);

        sb.AppendLine(CoreStrings.TokenSectionUsageTrend(windowLabel));
        sb.AppendLine();
        sb.AppendLine(CoreStrings.TokenTrendCacheLine(Math.Round(trend.CacheHitRate * 100, 1), cacheDelta));
        sb.AppendLine(CoreStrings.TokenTrendTotalLine(FormatLocalizedTokens(trend.TotalTokens), trend.TotalTokens, totalDelta));
        sb.AppendLine(CoreStrings.TokenTrendAvgLine(FormatLocalizedTokens(trend.DailyAverageTokens), trend.DailyAverageTokens, avgDelta));
        sb.AppendLine();
        sb.AppendLine("---");
        sb.AppendLine();
        sb.AppendLine(BuildMarkdownReport(report, showCost));
        return sb.ToString().TrimEnd();
    }

    public static string BuildCsvExport(IReadOnlyList<TokenUsageRecord> records)
    {
        var sb = new StringBuilder(Math.Max(256, records.Count * 96));
        sb.AppendLine("Id,CreatedAtLocal,LocalDate,ProviderId,ProviderDisplayName,Model,UsageSource,InputTokens,OutputTokens,CachedTokens,TotalTokens,IsEstimated,ElapsedMs,EstimatedCostUsd");

        foreach (var r in records)
        {
            var localTime = DateTimeOffset.FromUnixTimeMilliseconds(r.CreatedAtUtc)
                .ToLocalTime()
                .ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            var cost = r.EstimatedCostUsd.HasValue
                ? r.EstimatedCostUsd.Value.ToString("0.######", CultureInfo.InvariantCulture)
                : string.Empty;

            sb.Append(r.Id.ToString(CultureInfo.InvariantCulture)).Append(',')
              .Append(CsvEscape(localTime)).Append(',')
              .Append(CsvEscape(r.LocalDate)).Append(',')
              .Append(CsvEscape(r.ProviderId)).Append(',')
              .Append(CsvEscape(r.ProviderDisplayName)).Append(',')
              .Append(CsvEscape(r.Model)).Append(',')
              .Append(CsvEscape(r.UsageSource)).Append(',')
              .Append(r.InputTokens.ToString(CultureInfo.InvariantCulture)).Append(',')
              .Append(r.OutputTokens.ToString(CultureInfo.InvariantCulture)).Append(',')
              .Append(r.CachedTokens.ToString(CultureInfo.InvariantCulture)).Append(',')
              .Append(r.TotalTokens.ToString(CultureInfo.InvariantCulture)).Append(',')
              .Append(r.IsEstimated ? "1" : "0").Append(',')
              .Append(r.ElapsedMs.ToString(CultureInfo.InvariantCulture)).Append(',')
              .Append(cost)
              .AppendLine();
        }

        return sb.ToString();
    }

    private static string EscapePipe(string? text) =>
        string.IsNullOrEmpty(text)
            ? string.Empty
            : text.Replace("|", "\\|", StringComparison.Ordinal).Replace("\r", " ", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal);

    private static string CsvEscape(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        if (value.Contains(',', StringComparison.Ordinal) ||
            value.Contains('"', StringComparison.Ordinal) ||
            value.Contains('\n', StringComparison.Ordinal) ||
            value.Contains('\r', StringComparison.Ordinal))
        {
            return "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
        }

        return value;
    }
}

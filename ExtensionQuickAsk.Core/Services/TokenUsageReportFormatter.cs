using System.Globalization;
using System.Text;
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

    public static (string Text, int Direction) FormatDeltaPercent(
        double? deltaPct,
        bool hasPreviousPeriodData,
        long currentValue = 0)
    {
        if (!deltaPct.HasValue)
        {
            return currentValue > 0 ? ("新增", 1) : ("--", 0);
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

    public static string GetTimeRangeDisplayName(TokenUsageTimeRange range) => range switch
    {
        TokenUsageTimeRange.Today => "今日",
        TokenUsageTimeRange.Last7Days => "近 7 天",
        TokenUsageTimeRange.Last30Days => "近 30 天",
        TokenUsageTimeRange.ThisMonth => "本月",
        TokenUsageTimeRange.AllTime => "全部累计",
        _ => "近 7 天",
    };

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
            return "*所选周期内暂无按日用量数据。*";
        }

        var sb = new StringBuilder(1024);
        sb.AppendLine(showCost
            ? "| 日期 | 输入 | 输出 | 缓存命中 | 总 Token | 请求 | 参考费 |"
            : "| 日期 | 输入 | 输出 | 缓存命中 | 总 Token | 请求 |");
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

        sb.AppendLine(CultureInfo.InvariantCulture, $"# AI Token 全插件用量统计报告（{rangeName}）");
        sb.AppendLine();
        sb.AppendLine(CultureInfo.InvariantCulture, $"- **统计时间**：{DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)}");
        if (!string.IsNullOrWhiteSpace(report.SearchQuery))
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"- **筛选条件**：`{report.SearchQuery}`");
        }

        sb.AppendLine(CultureInfo.InvariantCulture, $"- **全插件总 Token**：{ov.TotalTokens:N0}（{FormatCompactTokens(ov.TotalTokens)}）");
        sb.AppendLine(CultureInfo.InvariantCulture, $"- **输入 / 输出 / 缓存**：{ov.InputTokens:N0} / {ov.OutputTokens:N0} / {ov.CachedTokens:N0}（缓存命中率 {Math.Round(ov.CacheHitRate * 100, 1):0.#}%）");
        sb.AppendLine(CultureInfo.InvariantCulture, $"- **总请求次数**：{ov.TotalRequests} 次（平均耗时 {(ov.AverageElapsedMs / 1000.0).ToString("F1", CultureInfo.InvariantCulture)}s）");
        if (ov.EstimatedRequests > 0)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"- **估算占比**：{ov.EstimatedRequests}/{ov.TotalRequests} 次（{Math.Round(ov.EstimatedRatio * 100, 1):0.#}% 含本地估算）");
        }

        if (showCost && ov.HasCostEstimate)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"- **参考费用估算**：{FormatUsd(ov.EstimatedCostUsd)}（本地单价估算，仅供参考）");
        }

        if (report.ByDate.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("## 按日期统计");
            sb.AppendLine();
            sb.AppendLine(BuildDailySummaryTableMarkdown(report.ByDate, showCost));
        }

        if (report.ByModel.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("## 按模型统计");
            sb.AppendLine();
            sb.AppendLine(showCost
                ? "| 模型 | 服务商 | 输入 | 输出 | 缓存 | 总计 | 占比 | 参考费 |"
                : "| 模型 | 服务商 | 输入 | 输出 | 缓存 | 总计 | 占比 |");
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
            sb.AppendLine("## 按服务商统计");
            sb.AppendLine();
            sb.AppendLine(showCost
                ? "| 服务商 | 总 Token | 占比 | 缓存命中 | 请求 | 参考费 |"
                : "| 服务商 | 总 Token | 占比 | 缓存命中 | 请求 |");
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
            sb.AppendLine("## 按调用场景统计");
            sb.AppendLine();
            sb.AppendLine("| 场景 | 请求 | 总 Token | 占比 |");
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
        var windowLabel = dashboard.TrendWindow == TokenTrendWindow.Last30Days ? "近 30 日" : "近 7 日";

        var sb = new StringBuilder(2048);
        sb.AppendLine(CultureInfo.InvariantCulture, $"# AI Token 全插件用量统计报告（{windowLabel}）");
        sb.AppendLine();
        sb.AppendLine("## 活跃度总览（全部累计）");
        sb.AppendLine();
        sb.AppendLine("| 累计 Token 数 | 峰值 Token 数 | 累计使用时长 | 当前连续天数 | 最长连续天数 |");
        sb.AppendLine("| :---: | :---: | :---: | :---: | :---: |");
        var peakSuffix = string.IsNullOrWhiteSpace(act.PeakDayDate) ? string.Empty : $"（{act.PeakDayDate}）";
        sb.AppendLine(CultureInfo.InvariantCulture,
            $"| **{FormatChineseTokens(act.TotalTokens, spaceBeforeUnit: true)}** | **{FormatChineseTokens(act.PeakDayTokens, spaceBeforeUnit: true)}**{peakSuffix} | **{FormatChineseDuration(act.TotalElapsedMs)}** | **{act.CurrentStreakDays} 天** | **{act.LongestStreakDays} 天** |");
        sb.AppendLine();

        var (cacheDelta, _) = FormatDeltaPercent(trend.CacheHitRateDeltaPct, trend.HasPreviousPeriodData, trend.TotalTokens);
        var (totalDelta, _) = FormatDeltaPercent(trend.TotalTokensDeltaPct, trend.HasPreviousPeriodData, trend.TotalTokens);
        var (avgDelta, _) = FormatDeltaPercent(trend.DailyAvgDeltaPct, trend.HasPreviousPeriodData, trend.DailyAverageTokens);

        sb.AppendLine(CultureInfo.InvariantCulture, $"## 用量趋势（{windowLabel}）");
        sb.AppendLine();
        sb.AppendLine(CultureInfo.InvariantCulture,
            $"- **Cache 命中率**：{Math.Round(trend.CacheHitRate * 100, 1):0.#}%（环比 {cacheDelta}）");
        sb.AppendLine(CultureInfo.InvariantCulture,
            $"- **Token 总数**：{FormatChineseTokens(trend.TotalTokens)}（{trend.TotalTokens:N0}，环比 {totalDelta}）");
        sb.AppendLine(CultureInfo.InvariantCulture,
            $"- **日均 Token**：{FormatChineseTokens(trend.DailyAverageTokens)}（{trend.DailyAverageTokens:N0}，环比 {avgDelta}）");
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

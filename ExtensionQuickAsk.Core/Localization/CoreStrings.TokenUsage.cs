using System.Globalization;
using ExtensionQuickAsk.Core.Models;

namespace ExtensionQuickAsk.Core.Localization;

public static partial class CoreStrings
{
    public static string TokenUsageSourceDisplayName(string normalizedSource) => normalizedSource switch
    {
        TokenUsageSources.Chat => AppLocalization.T("日常对话", "Chat"),
        TokenUsageSources.Continuation => AppLocalization.T("断点续传", "Continuation"),
        TokenUsageSources.Regenerate => AppLocalization.T("重新生成", "Regenerate"),
        TokenUsageSources.ContextSummary => AppLocalization.T("上下文摘要压缩", "Context Summary"),
        TokenUsageSources.MemoryExtract => AppLocalization.T("长期记忆提炼", "Memory Extraction"),
        TokenUsageSources.TodoExtract => AppLocalization.T("待办事项提取", "Todo Extraction"),
        _ => AppLocalization.T("日常对话", "Chat"),
    };

    public static string TokenTimeRangeDisplayName(TokenUsageTimeRange range) => range switch
    {
        TokenUsageTimeRange.Today => AppLocalization.T("今日", "Today"),
        TokenUsageTimeRange.Last7Days => AppLocalization.T("近 7 天", "Last 7 Days"),
        TokenUsageTimeRange.Last30Days => AppLocalization.T("近 30 天", "Last 30 Days"),
        TokenUsageTimeRange.ThisMonth => AppLocalization.T("本月", "This Month"),
        TokenUsageTimeRange.AllTime => AppLocalization.T("全部累计", "All Time"),
        _ => AppLocalization.T("近 7 天", "Last 7 Days"),
    };

    public static string TokenTrendWindowLabel(TokenTrendWindow window) => window == TokenTrendWindow.Last30Days
        ? AppLocalization.T("近 30 日", "Last 30 Days")
        : AppLocalization.T("近 7 日", "Last 7 Days");

    public static string TokenOtherModelsLabel => AppLocalization.T("其他模型", "Other Models");
    public static string TokenOtherSliceLabel => AppLocalization.T("其他", "Other");
    public static string TokenDeltaNew => AppLocalization.T("新增", "New");
    public static string TokenDurationZero => AppLocalization.T("0 分钟", "0m");
    public static string TokenDurationUnderOneSecond => AppLocalization.T("< 1 秒", "< 1s");

    public static string FormatLocalizedDuration(long totalElapsedMs)
    {
        if (AppLocalization.IsZh)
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

        if (totalElapsedMs <= 0)
        {
            return "0m";
        }

        if (totalElapsedMs < 1000)
        {
            return "< 1s";
        }

        var enSpan = TimeSpan.FromMilliseconds(totalElapsedMs);
        var enDays = (int)enSpan.TotalDays;
        if (enDays > 0)
        {
            if (enSpan.Hours == 0 && enSpan.Minutes == 0)
            {
                return string.Create(CultureInfo.InvariantCulture, $"{enDays}d");
            }

            if (enSpan.Minutes == 0)
            {
                return string.Create(CultureInfo.InvariantCulture, $"{enDays}d {enSpan.Hours}h");
            }

            return string.Create(CultureInfo.InvariantCulture, $"{enDays}d {enSpan.Hours}h {enSpan.Minutes}m");
        }

        if (enSpan.Hours > 0)
        {
            return enSpan.Minutes > 0
                ? string.Create(CultureInfo.InvariantCulture, $"{enSpan.Hours}h {enSpan.Minutes}m")
                : string.Create(CultureInfo.InvariantCulture, $"{enSpan.Hours}h");
        }

        if (enSpan.Minutes > 0)
        {
            return enSpan.Seconds > 0
                ? string.Create(CultureInfo.InvariantCulture, $"{enSpan.Minutes}m {enSpan.Seconds}s")
                : string.Create(CultureInfo.InvariantCulture, $"{enSpan.Minutes}m");
        }

        return string.Create(CultureInfo.InvariantCulture, $"{enSpan.Seconds}s");
    }

    public static string TokenDaysCount(int days) => AppLocalization.IsZh
        ? string.Create(CultureInfo.InvariantCulture, $"{days} 天")
        : string.Create(CultureInfo.InvariantCulture, $"{days}d");

    // TokenUsageReportFormatter
    public static string TokenNoDailyUsage => AppLocalization.T(
        "*所选周期内暂无按日用量数据。*",
        "*No daily usage data for the selected period.*");
    public static string TokenDailyTableHeader(bool showCost) => AppLocalization.IsZh
        ? (showCost ? "| 日期 | 输入 | 输出 | 缓存命中 | 总 Token | 请求 | 参考费 |" : "| 日期 | 输入 | 输出 | 缓存命中 | 总 Token | 请求 |")
        : (showCost ? "| Date | Input | Output | Cached | Total Tokens | Reqs | Est. Cost |" : "| Date | Input | Output | Cached | Total Tokens | Reqs |");
    public static string TokenReportTitle(string rangeName) => AppLocalization.IsZh
        ? $"# AI Token 全插件用量统计报告（{rangeName}）"
        : $"# AI Token Usage Report ({rangeName})";
    public static string TokenReportGeneratedAt(string timestamp) => AppLocalization.IsZh
        ? $"- **统计时间**：{timestamp}"
        : $"- **Generated At**: {timestamp}";
    public static string TokenReportFilter(string query) => AppLocalization.IsZh
        ? $"- **筛选条件**：`{query}`"
        : $"- **Filter**: `{query}`";
    public static string TokenReportTotalLine(long total, string compact) => AppLocalization.IsZh
        ? string.Create(CultureInfo.InvariantCulture, $"- **全插件总 Token**：{total:N0}（{compact}）")
        : string.Create(CultureInfo.InvariantCulture, $"- **Total Tokens**: {total:N0} ({compact})");
    public static string TokenReportBreakdownLine(long input, long output, long cached, double cachePct) => AppLocalization.IsZh
        ? string.Create(CultureInfo.InvariantCulture, $"- **输入 / 输出 / 缓存**：{input:N0} / {output:N0} / {cached:N0}（缓存命中率 {cachePct:0.#}%）")
        : string.Create(CultureInfo.InvariantCulture, $"- **Input / Output / Cached**: {input:N0} / {output:N0} / {cached:N0} (Cache Hit {cachePct:0.#}%)");
    public static string TokenReportRequestsLine(int reqs, double avgSec) => AppLocalization.IsZh
        ? string.Create(CultureInfo.InvariantCulture, $"- **总请求次数**：{reqs} 次（平均耗时 {avgSec:F1}s）")
        : string.Create(CultureInfo.InvariantCulture, $"- **Total Requests**: {reqs} (Avg {avgSec:F1}s)");
    public static string TokenReportEstimatedLine(int estReqs, int totalReqs, double ratioPct) => AppLocalization.IsZh
        ? string.Create(CultureInfo.InvariantCulture, $"- **估算占比**：{estReqs}/{totalReqs} 次（{ratioPct:0.#}% 含本地估算）")
        : string.Create(CultureInfo.InvariantCulture, $"- **Estimated Share**: {estReqs}/{totalReqs} ({ratioPct:0.#}% locally estimated)");
    public static string TokenReportCostLine(string usd) => AppLocalization.IsZh
        ? $"- **参考费用估算**：{usd}（本地单价估算，仅供参考）"
        : $"- **Estimated Cost**: {usd} (local price-table estimate, for reference only)";
    public static string TokenSectionByDate => AppLocalization.T("## 按日期统计", "## By Date");
    public static string TokenSectionByModel => AppLocalization.T("## 按模型统计", "## By Model");
    public static string TokenModelTableHeader(bool showCost) => AppLocalization.IsZh
        ? (showCost ? "| 模型 | 服务商 | 输入 | 输出 | 缓存 | 总计 | 占比 | 参考费 |" : "| 模型 | 服务商 | 输入 | 输出 | 缓存 | 总计 | 占比 |")
        : (showCost ? "| Model | Provider | Input | Output | Cached | Total | Share | Est. Cost |" : "| Model | Provider | Input | Output | Cached | Total | Share |");
    public static string TokenSectionByProvider => AppLocalization.T("## 按服务商统计", "## By Provider");
    public static string TokenProviderTableHeader(bool showCost) => AppLocalization.IsZh
        ? (showCost ? "| 服务商 | 总 Token | 占比 | 缓存命中 | 请求 | 参考费 |" : "| 服务商 | 总 Token | 占比 | 缓存命中 | 请求 |")
        : (showCost ? "| Provider | Total Tokens | Share | Cache Hit | Reqs | Est. Cost |" : "| Provider | Total Tokens | Share | Cache Hit | Reqs |");
    public static string TokenSectionBySource => AppLocalization.T("## 按调用场景统计", "## By Scenario");
    public static string TokenSourceTableHeader => AppLocalization.T(
        "| 场景 | 请求 | 总 Token | 占比 |",
        "| Scenario | Requests | Total Tokens | Share |");
    public static string TokenSectionActivityOverview => AppLocalization.T("## 活跃度总览（全部累计）", "## Activity Overview (All Time)");
    public static string TokenActivityTableHeader => AppLocalization.T(
        "| 累计 Token 数 | 峰值 Token 数 | 累计使用时长 | 当前连续天数 | 最长连续天数 |",
        "| Total Tokens | Peak Day Tokens | Total Duration | Current Streak | Longest Streak |");
    public static string TokenSectionUsageTrend(string windowLabel) => AppLocalization.IsZh
        ? $"## 用量趋势（{windowLabel}）"
        : $"## Usage Trend ({windowLabel})";
    public static string TokenTrendCacheLine(double pct, string delta) => AppLocalization.IsZh
        ? string.Create(CultureInfo.InvariantCulture, $"- **Cache 命中率**：{pct:0.#}%（环比 {delta}）")
        : string.Create(CultureInfo.InvariantCulture, $"- **Cache Hit Rate**: {pct:0.#}% (vs prev {delta})");
    public static string TokenTrendTotalLine(string formatted, long raw, string delta) => AppLocalization.IsZh
        ? string.Create(CultureInfo.InvariantCulture, $"- **Token 总数**：{formatted}（{raw:N0}，环比 {delta}）")
        : string.Create(CultureInfo.InvariantCulture, $"- **Total Tokens**: {formatted} ({raw:N0}, vs prev {delta})");
    public static string TokenTrendAvgLine(string formatted, long raw, string delta) => AppLocalization.IsZh
        ? string.Create(CultureInfo.InvariantCulture, $"- **日均 Token**：{formatted}（{raw:N0}，环比 {delta}）")
        : string.Create(CultureInfo.InvariantCulture, $"- **Daily Avg Tokens**: {formatted} ({raw:N0}, vs prev {delta})");

    // TokenUsageChartFactory & EChartCanvasControl & Renderer
    public static string ChartSummaryTotalPrefix => AppLocalization.T("消耗总量: ", "Total: ");
    public static string ChartEmptyNoModelUsage => AppLocalization.T("当前统计周期内暂无模型 Token 消耗记录", "No model token usage recorded in this period");
    public static string ChartEmptyAllModelsUnchecked => AppLocalization.T("已取消勾选所有模型，点击下方模型按钮重新启用", "All models hidden — click a model button below to re-enable");
    public static string ChartBarShadeFooter => AppLocalization.T("柱体色阶：深色缓存 · 中色输入 · 浅色输出", "Bar shades: Dark Cached · Mid Input · Light Output");
    public static string ChartModelRankingTitle(string rangeLabel) => AppLocalization.IsZh
        ? $"按模型 Token 消耗排行（{rangeLabel}）"
        : $"Top Models by Token Usage ({rangeLabel})";
    public static string ChartLegendInput => AppLocalization.T("输入", "Input");
    public static string ChartLegendCached => AppLocalization.T("缓存命中", "Cached");
    public static string ChartLegendOutput => AppLocalization.T("输出", "Output");
    public static string ChartEmptyNoRanking => AppLocalization.T("当前周期暂无模型消耗记录", "No model usage data in this period");
    public static string ChartEmptyNoDistribution => AppLocalization.T("暂无分布数据", "No distribution data");
    public static string ChartNoDataFallback => AppLocalization.T("暂无数据", "No data");
    public static string ChartHeatmapSummary(string totalFormatted, string peakFormatted) => AppLocalization.IsZh
        ? $"近一年累计 {totalFormatted} Tokens · 单日峰值 {peakFormatted}"
        : $"Past year total {totalFormatted} Tokens · Peak day {peakFormatted}";
    public static string ChartHeatmapEmpty => AppLocalization.T("近一年暂无 Token 活动记录", "No token activity in the past year");
    public static string ChartHeatmapMin => AppLocalization.T("少", "Less");
    public static string ChartHeatmapMax => AppLocalization.T("多", "More");
    public static string ChartWeeklyPeak(string maxFormatted) => AppLocalization.IsZh
        ? $"周峰值 {maxFormatted} Tokens"
        : $"Weekly peak {maxFormatted} Tokens";
    public static string ChartWeeklyEmptyAnnotation => AppLocalization.T("近 52 周暂无活动数据", "No activity in the past 52 weeks");
    public static string ChartWeeklyEmptyState => AppLocalization.T("近 52 周暂无 Token 消耗记录", "No token usage recorded in the past 52 weeks");
    public static string ChartCumulativeTotal(string runningFormatted) => AppLocalization.IsZh
        ? $"近一年累计总量 {runningFormatted} Tokens"
        : $"Past year cumulative {runningFormatted} Tokens";
    public static string ChartCumulativeEmptyAnnotation => AppLocalization.T("近一年暂无累计增长数据", "No cumulative data in the past year");
    public static string ChartCumulativeEmptyState => AppLocalization.T("近一年暂无累计 Token 增长记录", "No cumulative token growth in the past year");
    public static string ChartRenderInvalidPng => AppLocalization.T("Canvas 图表未生成有效的 PNG 字节流", "Canvas chart failed to encode a valid PNG image.");

    // TokenUsageDashboardCardBuilder
    public static string CardActivityTitle => AppLocalization.T("活跃度", "Activity");
    public static string CardTokenActivityHeader => AppLocalization.T("Token 活动", "Token Activity");
    public static string CardKpiTotalTokens => AppLocalization.T("累计 Token 数", "Total Tokens");
    public static string CardKpiPeakTokens => AppLocalization.T("峰值 Token 数", "Peak Day");
    public static string CardKpiPeakTokensWithDate(string shortDate) => AppLocalization.IsZh
        ? $"峰值 Token 数 ({shortDate})"
        : $"Peak Day ({shortDate})";
    public static string CardKpiTotalDuration => AppLocalization.T("累计使用时长", "Total Time");
    public static string CardKpiCurrentStreak => AppLocalization.T("当前连续天数", "Current Streak");
    public static string CardKpiLongestStreak => AppLocalization.T("最长连续天数", "Longest Streak");
    public static string CardKpiAllTimeCost => AppLocalization.T("估算总费用", "Est. Total Cost");
    public static string CardModeDaily => AppLocalization.T("每日", "Daily");
    public static string CardModeWeekly => AppLocalization.T("每周", "Weekly");
    public static string CardModeCumulative => AppLocalization.T("累计", "Cumulative");
    public static string CardUsageTrendTitle => AppLocalization.T("用量趋势", "Usage Trend");
    public static string CardWindow7Days => AppLocalization.T("近 7 日", "Last 7 Days");
    public static string CardWindow30Days => AppLocalization.T("近 30 日", "Last 30 Days");
    public static string CardKpiCacheHitRate => AppLocalization.T("Cache 命中率", "Cache Hit Rate");
    public static string CardKpiWindowTokens => AppLocalization.T("Token 总数", "Total Tokens");
    public static string CardKpiDailyAvg => AppLocalization.T("日均 Token", "Daily Avg");
    public static string CardKpiPeriodCost(bool is30Days) => is30Days
        ? AppLocalization.T("近 30 日估算", "30-Day Est.")
        : AppLocalization.T("近 7 日估算", "7-Day Est.");
    public static string CardCostUsdRef => AppLocalization.T("USD 参考", "USD est.");
    public static string CardCostNoPricing => AppLocalization.T("暂无单价", "No pricing");
    public static string CardSelectAllModels => AppLocalization.T("全部显示", "Show All");
    public static string CardEmptyTitle => AppLocalization.T("暂无全插件 Token 用量记录", "No AI Token Usage Recorded Yet");
    public static string CardEmptyBody => AppLocalization.T(
        "发起对话、上下文压缩、记忆提炼或待办提取后，所有模型的 Token 消耗与缓存命中数据将自动按日归集到独立账本（删除历史会话不会丢失统计）。",
        "After chatting, compressing context, extracting memories, or extracting todos, token usage and cache hit rates across all models are logged daily to an independent ledger (deleting chat sessions preserves stats).");
    public static string ChartPeakScaleLabel(string formattedCeiling) => AppLocalization.IsZh
        ? $"峰值刻度 {formattedCeiling}"
        : $"Peak {formattedCeiling}";
}

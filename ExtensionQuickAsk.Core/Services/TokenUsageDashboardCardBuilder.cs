using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using ExtensionQuickAsk.Core.Catalog;
using ExtensionQuickAsk.Core.Localization;
using ExtensionQuickAsk.Core.Models;

namespace ExtensionQuickAsk.Core.Services;

public static class TokenUsageDashboardCardBuilder
{
    private static readonly JsonWriterOptions RelaxedWriterOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static double? EstimateReportCostUsd(
        TokenUsageReport? report,
        IReadOnlyDictionary<string, ProviderConfig>? providersById = null,
        IModelCatalogService? catalogService = null)
    {
        if (report is null || report.Overview.TotalRequests <= 0)
        {
            return null;
        }

        if (report.ByModel.Count == 0)
        {
            return report.Overview.HasCostEstimate
                ? Math.Round(Math.Max(0.0, report.Overview.EstimatedCostUsd), 6)
                : null;
        }

        var totalUsd = 0.0;
        var hasAnyEstimate = false;

        foreach (var modelUsage in report.ByModel)
        {
            if (modelUsage.HasCostEstimate)
            {
                totalUsd += Math.Max(0.0, modelUsage.EstimatedCostUsd);
                hasAnyEstimate = true;
                continue;
            }

            ProviderConfig? provider = null;
            if (providersById is not null && !string.IsNullOrWhiteSpace(modelUsage.ProviderId))
            {
                providersById.TryGetValue(modelUsage.ProviderId, out provider);
            }

            var dynamicEstimate = EstimateModelTokensCostUsd(
                provider,
                modelUsage.Model,
                modelUsage.InputTokens,
                modelUsage.OutputTokens,
                modelUsage.CachedTokens,
                catalogService);

            if (dynamicEstimate.HasValue)
            {
                totalUsd += dynamicEstimate.Value;
                hasAnyEstimate = true;
            }
        }

        return hasAnyEstimate ? Math.Round(totalUsd, 6) : null;
    }

    public static double? EstimateSeriesCostUsd(
        IReadOnlyList<ModelTrendSeries>? series,
        IReadOnlyDictionary<string, ProviderConfig>? providersById = null,
        IModelCatalogService? catalogService = null)
    {
        if (series is null || series.Count == 0)
        {
            return null;
        }

        var totalUsd = 0.0;
        var hasAnyEstimate = false;

        foreach (var item in series)
        {
            if (string.Equals(item.Model, "__other__", StringComparison.Ordinal))
            {
                continue;
            }

            ProviderConfig? provider = null;
            if (providersById is not null && !string.IsNullOrWhiteSpace(item.ProviderId))
            {
                providersById.TryGetValue(item.ProviderId, out provider);
            }

            var est = EstimateModelTokensCostUsd(
                provider,
                item.Model,
                item.InputTokens,
                item.OutputTokens,
                item.CachedTokens,
                catalogService);

            if (est.HasValue)
            {
                totalUsd += est.Value;
                hasAnyEstimate = true;
            }
        }

        return hasAnyEstimate ? Math.Round(totalUsd, 6) : null;
    }

    private static double? EstimateModelTokensCostUsd(
        ProviderConfig? provider,
        string? modelId,
        long inputTokens,
        long outputTokens,
        long cachedTokens,
        IModelCatalogService? catalogService)
    {
        var safeInput = Math.Max(0L, inputTokens);
        var safeOutput = Math.Max(0L, outputTokens);
        var safeCached = Math.Max(0L, cachedTokens);

        if (safeInput <= int.MaxValue && safeOutput <= int.MaxValue && safeCached <= int.MaxValue)
        {
            return ModelPricingCatalog.EstimateCostUsd(
                provider,
                modelId,
                (int)safeInput,
                (int)safeOutput,
                (int)safeCached,
                catalogService);
        }

        var pricing = ModelPricingCatalog.TryResolvePricing(provider, modelId, catalogService);
        if (pricing is null)
        {
            return null;
        }

        var cachedRate = pricing.CachedInputPricePerMillionUsd ?? pricing.InputPricePerMillionUsd;
        var isAnthropic = provider is not null &&
                          string.Equals(ProviderProtocols.Normalize(provider.Protocol, provider.ProviderId), ProviderProtocols.Anthropic, StringComparison.Ordinal);

        double cost;
        if (isAnthropic)
        {
            cost = ((safeInput * pricing.InputPricePerMillionUsd)
                    + (safeCached * cachedRate)
                    + (safeOutput * pricing.OutputPricePerMillionUsd)) / 1_000_000.0;
        }
        else
        {
            var effectiveCached = Math.Min(safeCached, safeInput);
            var uncachedInput = safeInput - effectiveCached;
            cost = ((uncachedInput * pricing.InputPricePerMillionUsd)
                    + (effectiveCached * cachedRate)
                    + (safeOutput * pricing.OutputPricePerMillionUsd)) / 1_000_000.0;
        }

        return Math.Round(cost, 6);
    }

    public static string BuildActivityHeaderCardJson(
        TokenActivityOverview overview,
        TokenActivityMode activeMode,
        bool showEstimatedCost = false,
        double? allTimeEstimatedCostUsd = null)
    {
        ArgumentNullException.ThrowIfNull(overview);

        var buffer = new ArrayBufferWriter<byte>(2048);
        using (var w = new Utf8JsonWriter(buffer, RelaxedWriterOptions))
        {
            w.WriteStartObject();
            w.WriteString("$schema", "http://adaptivecards.io/schemas/adaptive-card.json");
            w.WriteString("type", "AdaptiveCard");
            w.WriteString("version", "1.5");
            w.WriteStartArray("body");

            // Section 1 title
            w.WriteStartObject();
            w.WriteString("type", "TextBlock");
            w.WriteString("text", CoreStrings.CardActivityTitle);
            w.WriteString("size", "medium");
            w.WriteString("weight", "bolder");
            w.WriteBoolean("wrap", false);
            w.WriteEndObject();

            // 5-column KPI card with vertical dividers matching Screenshot 1
            w.WriteStartObject();
            w.WriteString("type", "Container");
            w.WriteString("style", "emphasis");
            w.WriteBoolean("roundedCorners", true);
            w.WriteBoolean("showBorder", true);
            w.WriteString("spacing", "small");
            w.WriteStartArray("items");

            w.WriteStartObject();
            w.WriteString("type", "ColumnSet");
            w.WriteStartArray("columns");

            var peakLabel = !string.IsNullOrWhiteSpace(overview.PeakDayDate) && overview.PeakDayDate.Length >= 10
                ? CoreStrings.CardKpiPeakTokensWithDate(FormatShortMonthDay(overview.PeakDayDate))
                : CoreStrings.CardKpiPeakTokens;

            WriteActivityKpiColumn(
                w,
                TokenUsageReportFormatter.FormatLocalizedTokens(overview.TotalTokens, spaceBeforeUnit: true),
                CoreStrings.CardKpiTotalTokens,
                separator: false);
            WriteActivityKpiColumn(
                w,
                TokenUsageReportFormatter.FormatLocalizedTokens(overview.PeakDayTokens, spaceBeforeUnit: true),
                peakLabel,
                separator: true);
            WriteActivityKpiColumn(
                w,
                TokenUsageReportFormatter.FormatLocalizedDuration(overview.TotalElapsedMs),
                CoreStrings.CardKpiTotalDuration,
                separator: true);
            WriteActivityKpiColumn(
                w,
                CoreStrings.TokenDaysCount(overview.CurrentStreakDays),
                CoreStrings.CardKpiCurrentStreak,
                separator: true);
            WriteActivityKpiColumn(
                w,
                CoreStrings.TokenDaysCount(overview.LongestStreakDays),
                CoreStrings.CardKpiLongestStreak,
                separator: true);

            if (showEstimatedCost)
            {
                WriteActivityKpiColumn(
                    w,
                    TokenUsageReportFormatter.FormatUsd(allTimeEstimatedCostUsd),
                    CoreStrings.CardKpiAllTimeCost,
                    separator: true);
            }

            w.WriteEndArray(); // columns
            w.WriteEndObject(); // ColumnSet
            w.WriteEndArray(); // Container.items
            w.WriteEndObject(); // Container

            // Section 2 header bar
            w.WriteStartObject();
            w.WriteString("type", "ColumnSet");
            w.WriteString("spacing", "medium");
            w.WriteStartArray("columns");

            w.WriteStartObject();
            w.WriteString("type", "Column");
            w.WriteString("width", "stretch");
            w.WriteString("verticalContentAlignment", "center");
            w.WriteStartArray("items");
            w.WriteStartObject();
            w.WriteString("type", "TextBlock");
            w.WriteString("text", CoreStrings.CardTokenActivityHeader);
            w.WriteString("size", "medium");
            w.WriteString("weight", "bolder");
            w.WriteBoolean("wrap", false);
            w.WriteEndObject();
            w.WriteEndArray();
            w.WriteEndObject();

            w.WriteStartObject();
            w.WriteString("type", "Column");
            w.WriteString("width", "auto");
            w.WriteString("verticalContentAlignment", "center");
            w.WriteStartArray("items");
            w.WriteStartObject();
            w.WriteString("type", "ActionSet");
            w.WriteStartArray("actions");

            WriteSubmitAction(w, CoreStrings.CardModeDaily, activeMode == TokenActivityMode.Daily, "activityMode", "daily");
            WriteSubmitAction(w, CoreStrings.CardModeWeekly, activeMode == TokenActivityMode.Weekly, "activityMode", "weekly");
            WriteSubmitAction(w, CoreStrings.CardModeCumulative, activeMode == TokenActivityMode.Cumulative, "activityMode", "cumulative");

            w.WriteEndArray(); // actions
            w.WriteEndObject(); // ActionSet
            w.WriteEndArray();
            w.WriteEndObject();

            w.WriteEndArray(); // columns
            w.WriteEndObject(); // ColumnSet

            w.WriteEndArray(); // body
            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    public static string BuildTrendKpiCardJson(
        TokenTrendWindow activeWindow,
        TokenTrendKpiSnapshot kpi,
        bool showEstimatedCost = false,
        double? windowEstimatedCostUsd = null)
    {
        ArgumentNullException.ThrowIfNull(kpi);

        var buffer = new ArrayBufferWriter<byte>(2048);
        using (var w = new Utf8JsonWriter(buffer, RelaxedWriterOptions))
        {
            w.WriteStartObject();
            w.WriteString("$schema", "http://adaptivecards.io/schemas/adaptive-card.json");
            w.WriteString("type", "AdaptiveCard");
            w.WriteString("version", "1.5");
            w.WriteStartArray("body");

            // Section 3 header bar: "用量趋势" (left) + [近 7 日] [近 30 日] (right)
            w.WriteStartObject();
            w.WriteString("type", "ColumnSet");
            w.WriteStartArray("columns");

            w.WriteStartObject();
            w.WriteString("type", "Column");
            w.WriteString("width", "stretch");
            w.WriteString("verticalContentAlignment", "center");
            w.WriteStartArray("items");
            w.WriteStartObject();
            w.WriteString("type", "TextBlock");
            w.WriteString("text", CoreStrings.CardUsageTrendTitle);
            w.WriteString("size", "medium");
            w.WriteString("weight", "bolder");
            w.WriteBoolean("wrap", false);
            w.WriteEndObject();
            w.WriteEndArray();
            w.WriteEndObject();

            w.WriteStartObject();
            w.WriteString("type", "Column");
            w.WriteString("width", "auto");
            w.WriteString("verticalContentAlignment", "center");
            w.WriteStartArray("items");
            w.WriteStartObject();
            w.WriteString("type", "ActionSet");
            w.WriteStartArray("actions");

            WriteSubmitAction(w, CoreStrings.CardWindow7Days, activeWindow == TokenTrendWindow.Last7Days, "trendWindow", "7d");
            WriteSubmitAction(w, CoreStrings.CardWindow30Days, activeWindow == TokenTrendWindow.Last30Days, "trendWindow", "30d");

            w.WriteEndArray(); // actions
            w.WriteEndObject(); // ActionSet
            w.WriteEndArray();
            w.WriteEndObject();

            w.WriteEndArray(); // columns
            w.WriteEndObject(); // ColumnSet

            // 3 equal-width rounded KPI cards with semantic green/red period-over-period delta
            var cacheValue = string.Create(CultureInfo.InvariantCulture, $"{Math.Round(kpi.CacheHitRate * 100, 1):0.#}%");
            var (cacheDeltaText, cacheDeltaDir) = TokenUsageReportFormatter.FormatDeltaPercent(
                kpi.CacheHitRateDeltaPct,
                kpi.HasPreviousPeriodData,
                kpi.TotalTokens);

            var totalValue = TokenUsageReportFormatter.FormatLocalizedTokens(kpi.TotalTokens);
            var (totalDeltaText, totalDeltaDir) = TokenUsageReportFormatter.FormatDeltaPercent(
                kpi.TotalTokensDeltaPct,
                kpi.HasPreviousPeriodData,
                kpi.TotalTokens);

            var avgValue = TokenUsageReportFormatter.FormatLocalizedTokens(kpi.DailyAverageTokens);
            var (avgDeltaText, avgDeltaDir) = TokenUsageReportFormatter.FormatDeltaPercent(
                kpi.DailyAvgDeltaPct,
                kpi.HasPreviousPeriodData,
                kpi.DailyAverageTokens);

            w.WriteStartObject();
            w.WriteString("type", "ColumnSet");
            w.WriteString("spacing", "small");
            w.WriteStartArray("columns");

            WriteTrendKpiCardColumn(w, cacheValue, CoreStrings.CardKpiCacheHitRate, cacheDeltaText, cacheDeltaDir);
            WriteTrendKpiCardColumn(w, totalValue, CoreStrings.CardKpiWindowTokens, totalDeltaText, totalDeltaDir);
            WriteTrendKpiCardColumn(w, avgValue, CoreStrings.CardKpiDailyAvg, avgDeltaText, avgDeltaDir);

            if (showEstimatedCost)
            {
                var costLabel = CoreStrings.CardKpiPeriodCost(activeWindow == TokenTrendWindow.Last30Days);
                var costValue = TokenUsageReportFormatter.FormatUsd(windowEstimatedCostUsd);
                var costNote = windowEstimatedCostUsd.HasValue ? CoreStrings.CardCostUsdRef : CoreStrings.CardCostNoPricing;
                WriteTrendKpiCardColumn(w, costValue, costLabel, costNote, deltaDirection: 0);
            }

            w.WriteEndArray(); // columns
            w.WriteEndObject(); // ColumnSet

            w.WriteEndArray(); // body
            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    public static string BuildModelToggleCardJson(
        IReadOnlyList<ModelTrendSeries> models,
        IReadOnlySet<string>? excludedModels)
    {
        ArgumentNullException.ThrowIfNull(models);

        var excluded = excludedModels ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var buffer = new ArrayBufferWriter<byte>(2048);
        using (var w = new Utf8JsonWriter(buffer, RelaxedWriterOptions))
        {
            w.WriteStartObject();
            w.WriteString("$schema", "http://adaptivecards.io/schemas/adaptive-card.json");
            w.WriteString("type", "AdaptiveCard");
            w.WriteString("version", "1.5");
            w.WriteStartArray("body");

            // Chunk into rows of 4 buttons so Adaptive Card never clips horizontally
            const int perRow = 4;
            var totalButtons = models.Count + (excluded.Count > 0 ? 1 : 0);
            var rowCount = (totalButtons + perRow - 1) / perRow;

            for (var r = 0; r < rowCount; r++)
            {
                w.WriteStartObject();
                w.WriteString("type", "ActionSet");
                w.WriteString("spacing", r == 0 ? "none" : "small");
                w.WriteStartArray("actions");

                var start = r * perRow;
                var end = Math.Min(totalButtons, start + perRow);
                for (var idx = start; idx < end; idx++)
                {
                    if (idx < models.Count)
                    {
                        var m = models[idx];
                        var isChecked = !excluded.Contains(m.Model);
                        var title = isChecked ? $"✓ {m.DisplayName}" : $"○ {m.DisplayName}";
                        WriteSubmitAction(w, title, isChecked, "toggleModel", m.Model);
                    }
                    else
                    {
                        WriteSubmitAction(w, CoreStrings.CardSelectAllModels, isActive: false, "selectAllModels", "all");
                    }
                }

                w.WriteEndArray();
                w.WriteEndObject();
            }

            w.WriteEndArray(); // body
            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    public static string BuildEmptyStateCardJson()
    {
        var buffer = new ArrayBufferWriter<byte>(1536);
        using (var w = new Utf8JsonWriter(buffer, RelaxedWriterOptions))
        {
            w.WriteStartObject();
            w.WriteString("$schema", "http://adaptivecards.io/schemas/adaptive-card.json");
            w.WriteString("type", "AdaptiveCard");
            w.WriteString("version", "1.5");
            w.WriteStartArray("body");

            w.WriteStartObject();
            w.WriteString("type", "TextBlock");
            w.WriteString("text", CoreStrings.CardActivityTitle);
            w.WriteString("size", "medium");
            w.WriteString("weight", "bolder");
            w.WriteEndObject();

            w.WriteStartObject();
            w.WriteString("type", "Container");
            w.WriteString("style", "emphasis");
            w.WriteBoolean("roundedCorners", true);
            w.WriteBoolean("showBorder", true);
            w.WriteString("spacing", "small");
            w.WriteStartArray("items");
            w.WriteStartObject();
            w.WriteString("type", "ColumnSet");
            w.WriteStartArray("columns");
            WriteActivityKpiColumn(w, "0", CoreStrings.CardKpiTotalTokens, separator: false);
            WriteActivityKpiColumn(w, "0", CoreStrings.CardKpiPeakTokens, separator: true);
            WriteActivityKpiColumn(w, CoreStrings.TokenDurationZero, CoreStrings.CardKpiTotalDuration, separator: true);
            WriteActivityKpiColumn(w, CoreStrings.TokenDaysCount(0), CoreStrings.CardKpiCurrentStreak, separator: true);
            WriteActivityKpiColumn(w, CoreStrings.TokenDaysCount(0), CoreStrings.CardKpiLongestStreak, separator: true);
            w.WriteEndArray();
            w.WriteEndObject();
            w.WriteEndArray();
            w.WriteEndObject();

            w.WriteStartObject();
            w.WriteString("type", "Container");
            w.WriteString("style", "emphasis");
            w.WriteBoolean("roundedCorners", true);
            w.WriteBoolean("showBorder", true);
            w.WriteString("spacing", "medium");
            w.WriteStartArray("items");
            w.WriteStartObject();
            w.WriteString("type", "TextBlock");
            w.WriteString("text", CoreStrings.CardEmptyTitle);
            w.WriteString("size", "medium");
            w.WriteString("weight", "bolder");
            w.WriteEndObject();
            w.WriteStartObject();
            w.WriteString("type", "TextBlock");
            w.WriteString("text", CoreStrings.CardEmptyBody);
            w.WriteBoolean("isSubtle", true);
            w.WriteBoolean("wrap", true);
            w.WriteString("spacing", "small");
            w.WriteEndObject();
            w.WriteEndArray();
            w.WriteEndObject();

            w.WriteEndArray(); // body
            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    private static void WriteActivityKpiColumn(Utf8JsonWriter w, string value, string label, bool separator)
    {
        w.WriteStartObject();
        w.WriteString("type", "Column");
        w.WriteString("width", "stretch");
        w.WriteString("verticalContentAlignment", "center");
        if (separator)
        {
            w.WriteBoolean("separator", true);
        }

        w.WriteStartArray("items");

        w.WriteStartObject();
        w.WriteString("type", "TextBlock");
        w.WriteString("text", value);
        w.WriteString("size", "large");
        w.WriteString("weight", "bolder");
        w.WriteString("horizontalAlignment", "center");
        w.WriteBoolean("wrap", false);
        w.WriteEndObject();

        w.WriteStartObject();
        w.WriteString("type", "TextBlock");
        w.WriteString("text", label);
        w.WriteString("size", "small");
        w.WriteBoolean("isSubtle", true);
        w.WriteString("horizontalAlignment", "center");
        w.WriteString("spacing", "small");
        w.WriteBoolean("wrap", false);
        w.WriteEndObject();

        w.WriteEndArray();
        w.WriteEndObject();
    }

    private static void WriteTrendKpiCardColumn(
        Utf8JsonWriter w,
        string mainValue,
        string label,
        string deltaText,
        int deltaDirection)
    {
        w.WriteStartObject();
        w.WriteString("type", "Column");
        w.WriteString("width", "stretch");
        w.WriteStartArray("items");

        w.WriteStartObject();
        w.WriteString("type", "Container");
        w.WriteString("style", "emphasis");
        w.WriteBoolean("roundedCorners", true);
        w.WriteBoolean("showBorder", true);
        w.WriteStartArray("items");

        w.WriteStartObject();
        w.WriteString("type", "TextBlock");
        w.WriteString("text", mainValue);
        w.WriteString("size", "large");
        w.WriteString("weight", "bolder");
        w.WriteBoolean("wrap", false);
        w.WriteEndObject();

        w.WriteStartObject();
        w.WriteString("type", "RichTextBlock");
        w.WriteString("spacing", "small");
        w.WriteStartArray("inlines");

        w.WriteStartObject();
        w.WriteString("type", "TextRun");
        w.WriteString("text", label + "  ");
        w.WriteString("size", "small");
        w.WriteBoolean("isSubtle", true);
        w.WriteEndObject();

        w.WriteStartObject();
        w.WriteString("type", "TextRun");
        w.WriteString("text", deltaText);
        w.WriteString("size", "small");
        w.WriteString("weight", "bolder");
        if (deltaDirection > 0)
        {
            w.WriteString("color", "good");
        }
        else if (deltaDirection < 0)
        {
            w.WriteString("color", "attention");
        }
        else
        {
            w.WriteBoolean("isSubtle", true);
        }

        w.WriteEndObject();

        w.WriteEndArray(); // inlines
        w.WriteEndObject(); // RichTextBlock

        w.WriteEndArray(); // Container.items
        w.WriteEndObject(); // Container

        w.WriteEndArray(); // Column.items
        w.WriteEndObject(); // Column
    }

    private static void WriteSubmitAction(
        Utf8JsonWriter w,
        string title,
        bool isActive,
        string actionName,
        string value)
    {
        w.WriteStartObject();
        w.WriteString("type", "Action.Submit");
        w.WriteString("title", title);
        if (isActive)
        {
            w.WriteString("style", "positive");
        }

        w.WriteStartObject("data");
        w.WriteString("action", actionName);
        w.WriteString("value", value);
        w.WriteEndObject();
        w.WriteEndObject();
    }

    private static string FormatShortMonthDay(string yyyyMmDd)
    {
        if (DateOnly.TryParseExact(yyyyMmDd, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
        {
            return string.Create(CultureInfo.InvariantCulture, $"{d.Month}/{d.Day}");
        }

        return yyyyMmDd;
    }
}

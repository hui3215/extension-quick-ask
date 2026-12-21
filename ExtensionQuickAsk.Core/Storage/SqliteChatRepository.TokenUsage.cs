using System.Globalization;
using ExtensionQuickAsk.Core.Localization;
using ExtensionQuickAsk.Core.Models;
using Microsoft.Data.Sqlite;

namespace ExtensionQuickAsk.Core.Storage;

public sealed partial class SqliteChatRepository
{
    public void RecordTokenUsage(TokenUsageRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        EnsureInitialized();

        var createdUtc = record.CreatedAtUtc > 0
            ? record.CreatedAtUtc
            : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var localDate = !string.IsNullOrWhiteSpace(record.LocalDate)
            ? record.LocalDate.Trim()
            : DateTimeOffset.FromUnixTimeMilliseconds(createdUtc)
                .ToLocalTime()
                .ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        var safeInput = Math.Max(0, record.InputTokens);
        var safeOutput = Math.Max(0, record.OutputTokens);
        var safeCached = Math.Max(0, record.CachedTokens);
        var totalTokens = record.TotalTokens > 0 ? record.TotalTokens : (safeInput + safeOutput);

        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO TokenUsageRecords
                    (CreatedAtUtc, LocalDate, ProviderId, ProviderDisplayName, Model, SessionId, SessionTitle, MessageId,
                     UsageSource, InputTokens, OutputTokens, CachedTokens, TotalTokens, IsEstimated, ElapsedMs, EstimatedCostUsd)
                VALUES
                    ($created, $localDate, $providerId, $providerName, $model, $sessionId, $sessionTitle, $msgId,
                     $source, $inTok, $outTok, $cacheTok, $totalTok, $isEst, $elapsed, $cost);
                SELECT last_insert_rowid();
                """;
            cmd.Parameters.AddWithValue("$created", createdUtc);
            cmd.Parameters.AddWithValue("$localDate", localDate);
            cmd.Parameters.AddWithValue("$providerId", record.ProviderId?.Trim() ?? string.Empty);
            cmd.Parameters.AddWithValue("$providerName", string.IsNullOrWhiteSpace(record.ProviderDisplayName)
                ? (record.ProviderId ?? string.Empty)
                : record.ProviderDisplayName.Trim());
            cmd.Parameters.AddWithValue("$model", record.Model?.Trim() ?? string.Empty);
            cmd.Parameters.AddWithValue("$sessionId", string.IsNullOrWhiteSpace(record.SessionId) ? DBNull.Value : record.SessionId.Trim());
            cmd.Parameters.AddWithValue("$sessionTitle", string.IsNullOrWhiteSpace(record.SessionTitle) ? DBNull.Value : record.SessionTitle.Trim());
            cmd.Parameters.AddWithValue("$msgId", record.MessageId.HasValue ? record.MessageId.Value : DBNull.Value);
            cmd.Parameters.AddWithValue("$source", TokenUsageSources.Normalize(record.UsageSource));
            cmd.Parameters.AddWithValue("$inTok", safeInput);
            cmd.Parameters.AddWithValue("$outTok", safeOutput);
            cmd.Parameters.AddWithValue("$cacheTok", safeCached);
            cmd.Parameters.AddWithValue("$totalTok", totalTokens);
            cmd.Parameters.AddWithValue("$isEst", record.IsEstimated ? 1 : 0);
            cmd.Parameters.AddWithValue("$elapsed", Math.Max(0, record.ElapsedMs));
            cmd.Parameters.AddWithValue("$cost", record.EstimatedCostUsd.HasValue ? record.EstimatedCostUsd.Value : DBNull.Value);

            record.Id = Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
            record.CreatedAtUtc = createdUtc;
            record.LocalDate = localDate;
            record.TotalTokens = totalTokens;
        }
    }

    public TokenUsageQuickSummary GetQuickTokenSummary()
    {
        EnsureInitialized();
        var nowLocal = DateTimeOffset.Now;
        var todayStr = nowLocal.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var monthStartStr = new DateTime(nowLocal.Year, nowLocal.Month, 1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT
                COALESCE(SUM(CASE WHEN LocalDate = $today THEN TotalTokens ELSE 0 END), 0),
                COALESCE(SUM(TotalTokens), 0),
                COALESCE(SUM(CASE WHEN LocalDate = $today THEN 1 ELSE 0 END), 0),
                COUNT(*)
            FROM TokenUsageRecords
            WHERE LocalDate >= $monthStart;
            """;
        cmd.Parameters.AddWithValue("$today", todayStr);
        cmd.Parameters.AddWithValue("$monthStart", monthStartStr);

        using var reader = cmd.ExecuteReader();
        if (reader.Read())
        {
            return new TokenUsageQuickSummary(
                TodayTokens: reader.GetInt64(0),
                MonthTokens: reader.GetInt64(1),
                TodayRequests: reader.GetInt32(2),
                MonthRequests: reader.GetInt32(3));
        }

        return new TokenUsageQuickSummary(0, 0, 0, 0);
    }

    public TokenUsageReport QueryTokenUsageReport(
        TokenUsageTimeRange range,
        string? searchQuery = null,
        int trendDays = 14)
    {
        EnsureInitialized();
        var trimmedQuery = searchQuery?.Trim();
        var startDate = ResolveStartLocalDate(range);

        using var conn = OpenConnection();

        // 1. Overview
        TokenUsageOverview overview;
        using (var cmd = conn.CreateCommand())
        {
            var whereSql = BuildTokenUsageWhereClause(cmd, startDate, trimmedQuery);
            cmd.CommandText = $"""
                SELECT
                    COUNT(*),
                    COALESCE(SUM(InputTokens), 0),
                    COALESCE(SUM(OutputTokens), 0),
                    COALESCE(SUM(CachedTokens), 0),
                    COALESCE(SUM(TotalTokens), 0),
                    COALESCE(SUM(CASE WHEN IsEstimated != 0 THEN 1 ELSE 0 END), 0),
                    COALESCE(SUM(ElapsedMs), 0),
                    COALESCE(SUM(EstimatedCostUsd), 0.0),
                    COALESCE(SUM(CASE WHEN EstimatedCostUsd IS NOT NULL THEN 1 ELSE 0 END), 0)
                FROM TokenUsageRecords
                {whereSql};
                """;
            using var reader = cmd.ExecuteReader();
            if (reader.Read())
            {
                overview = new TokenUsageOverview(
                    TotalRequests: reader.GetInt32(0),
                    InputTokens: reader.GetInt64(1),
                    OutputTokens: reader.GetInt64(2),
                    CachedTokens: reader.GetInt64(3),
                    TotalTokens: reader.GetInt64(4),
                    EstimatedRequests: reader.GetInt32(5),
                    TotalElapsedMs: reader.GetInt64(6),
                    EstimatedCostUsd: reader.GetDouble(7),
                    HasCostEstimate: reader.GetInt32(8) > 0);
            }
            else
            {
                overview = new TokenUsageOverview(0, 0, 0, 0, 0, 0, 0, 0.0, false);
            }
        }

        // 2. By Model (also rolled up into ByProvider)
        var byModel = new List<ModelTokenUsage>();
        using (var cmd = conn.CreateCommand())
        {
            var whereSql = BuildTokenUsageWhereClause(cmd, startDate, trimmedQuery);
            cmd.CommandText = $"""
                SELECT
                    ProviderId,
                    MAX(ProviderDisplayName),
                    Model,
                    COUNT(*),
                    COALESCE(SUM(InputTokens), 0),
                    COALESCE(SUM(OutputTokens), 0),
                    COALESCE(SUM(CachedTokens), 0),
                    COALESCE(SUM(TotalTokens), 0),
                    COALESCE(SUM(EstimatedCostUsd), 0.0),
                    COALESCE(SUM(CASE WHEN EstimatedCostUsd IS NOT NULL THEN 1 ELSE 0 END), 0)
                FROM TokenUsageRecords
                {whereSql}
                GROUP BY ProviderId, Model
                ORDER BY SUM(TotalTokens) DESC, COUNT(*) DESC;
                """;
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                byModel.Add(new ModelTokenUsage(
                    ProviderId: reader.GetString(0),
                    ProviderDisplayName: reader.GetString(1),
                    Model: reader.GetString(2),
                    Requests: reader.GetInt32(3),
                    InputTokens: reader.GetInt64(4),
                    OutputTokens: reader.GetInt64(5),
                    CachedTokens: reader.GetInt64(6),
                    TotalTokens: reader.GetInt64(7),
                    EstimatedCostUsd: reader.GetDouble(8),
                    HasCostEstimate: reader.GetInt32(9) > 0));
            }
        }

        var byProvider = byModel
            .GroupBy(m => m.ProviderId, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var models = g.OrderByDescending(x => x.TotalTokens).ToList();
                return new ProviderTokenUsage(
                    ProviderId: models[0].ProviderId,
                    ProviderDisplayName: models[0].ProviderDisplayName,
                    Requests: models.Sum(x => x.Requests),
                    InputTokens: models.Sum(x => x.InputTokens),
                    OutputTokens: models.Sum(x => x.OutputTokens),
                    CachedTokens: models.Sum(x => x.CachedTokens),
                    TotalTokens: models.Sum(x => x.TotalTokens),
                    EstimatedCostUsd: models.Sum(x => x.EstimatedCostUsd),
                    HasCostEstimate: models.Any(x => x.HasCostEstimate),
                    Models: models);
            })
            .OrderByDescending(p => p.TotalTokens)
            .ToList();

        // 3. By UsageSource
        var bySource = new List<SourceTokenUsage>();
        using (var cmd = conn.CreateCommand())
        {
            var whereSql = BuildTokenUsageWhereClause(cmd, startDate, trimmedQuery);
            cmd.CommandText = $"""
                SELECT
                    UsageSource,
                    COUNT(*),
                    COALESCE(SUM(InputTokens), 0),
                    COALESCE(SUM(OutputTokens), 0),
                    COALESCE(SUM(CachedTokens), 0),
                    COALESCE(SUM(TotalTokens), 0),
                    COALESCE(SUM(EstimatedCostUsd), 0.0),
                    COALESCE(SUM(CASE WHEN EstimatedCostUsd IS NOT NULL THEN 1 ELSE 0 END), 0)
                FROM TokenUsageRecords
                {whereSql}
                GROUP BY UsageSource
                ORDER BY SUM(TotalTokens) DESC, COUNT(*) DESC;
                """;
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                bySource.Add(new SourceTokenUsage(
                    UsageSource: reader.GetString(0),
                    Requests: reader.GetInt32(1),
                    InputTokens: reader.GetInt64(2),
                    OutputTokens: reader.GetInt64(3),
                    CachedTokens: reader.GetInt64(4),
                    TotalTokens: reader.GetInt64(5),
                    EstimatedCostUsd: reader.GetDouble(6),
                    HasCostEstimate: reader.GetInt32(7) > 0));
            }
        }

        // 4. By Date (all active days in selected time window, newest first, with top model per day)
        var topModelByDate = new Dictionary<string, string>(StringComparer.Ordinal);
        using (var cmd = conn.CreateCommand())
        {
            var whereSql = BuildTokenUsageWhereClause(cmd, startDate, trimmedQuery);
            cmd.CommandText = $"""
                SELECT LocalDate, Model, COALESCE(SUM(TotalTokens), 0) AS DayModelTotal
                FROM TokenUsageRecords
                {whereSql}
                GROUP BY LocalDate, Model
                ORDER BY LocalDate DESC, DayModelTotal DESC;
                """;
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var d = reader.GetString(0);
                var m = reader.GetString(1);
                if (!topModelByDate.ContainsKey(d))
                {
                    topModelByDate[d] = m;
                }
            }
        }

        var byDate = new List<DailyTokenUsage>();
        using (var cmd = conn.CreateCommand())
        {
            var whereSql = BuildTokenUsageWhereClause(cmd, startDate, trimmedQuery);
            cmd.CommandText = $"""
                SELECT
                    LocalDate,
                    COUNT(*),
                    COALESCE(SUM(InputTokens), 0),
                    COALESCE(SUM(OutputTokens), 0),
                    COALESCE(SUM(CachedTokens), 0),
                    COALESCE(SUM(TotalTokens), 0),
                    COALESCE(SUM(EstimatedCostUsd), 0.0),
                    COALESCE(SUM(CASE WHEN EstimatedCostUsd IS NOT NULL THEN 1 ELSE 0 END), 0)
                FROM TokenUsageRecords
                {whereSql}
                GROUP BY LocalDate
                ORDER BY LocalDate DESC;
                """;
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var date = reader.GetString(0);
                topModelByDate.TryGetValue(date, out var topModel);
                byDate.Add(new DailyTokenUsage(
                    LocalDate: date,
                    Requests: reader.GetInt32(1),
                    InputTokens: reader.GetInt64(2),
                    OutputTokens: reader.GetInt64(3),
                    CachedTokens: reader.GetInt64(4),
                    TotalTokens: reader.GetInt64(5),
                    EstimatedCostUsd: reader.GetDouble(6),
                    HasCostEstimate: reader.GetInt32(7) > 0,
                    TopModel: topModel));
            }
        }

        // 5. Daily Trend (contiguous days for the stacked bar chart: 7 days for Today/Last7Days, up to 14 days for wider windows)
        var effectiveTrendDays = range is TokenUsageTimeRange.Today or TokenUsageTimeRange.Last7Days
            ? Math.Min(7, Math.Max(1, trendDays))
            : Math.Clamp(trendDays, 7, 30);
        var trendStartDate = DateTimeOffset.Now.Date.AddDays(-(effectiveTrendDays - 1))
            .ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        var dailyMap = new Dictionary<string, DailyTokenUsage>(StringComparer.Ordinal);
        using (var cmd = conn.CreateCommand())
        {
            var whereSql = BuildTokenUsageWhereClause(cmd, trendStartDate, trimmedQuery);
            cmd.CommandText = $"""
                SELECT
                    LocalDate,
                    COUNT(*),
                    COALESCE(SUM(InputTokens), 0),
                    COALESCE(SUM(OutputTokens), 0),
                    COALESCE(SUM(CachedTokens), 0),
                    COALESCE(SUM(TotalTokens), 0),
                    COALESCE(SUM(EstimatedCostUsd), 0.0),
                    COALESCE(SUM(CASE WHEN EstimatedCostUsd IS NOT NULL THEN 1 ELSE 0 END), 0)
                FROM TokenUsageRecords
                {whereSql}
                GROUP BY LocalDate
                ORDER BY LocalDate ASC;
                """;
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var date = reader.GetString(0);
                topModelByDate.TryGetValue(date, out var topModel);
                dailyMap[date] = new DailyTokenUsage(
                    LocalDate: date,
                    Requests: reader.GetInt32(1),
                    InputTokens: reader.GetInt64(2),
                    OutputTokens: reader.GetInt64(3),
                    CachedTokens: reader.GetInt64(4),
                    TotalTokens: reader.GetInt64(5),
                    EstimatedCostUsd: reader.GetDouble(6),
                    HasCostEstimate: reader.GetInt32(7) > 0,
                    TopModel: topModel);
            }
        }

        var dailyTrend = new List<DailyTokenUsage>(effectiveTrendDays);
        if (dailyMap.Count > 0)
        {
            var startDay = DateTimeOffset.Now.Date.AddDays(-(effectiveTrendDays - 1));
            for (var i = 0; i < effectiveTrendDays; i++)
            {
                var d = startDay.AddDays(i).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                dailyTrend.Add(dailyMap.TryGetValue(d, out var entry)
                    ? entry
                    : new DailyTokenUsage(d, 0, 0, 0, 0, 0, 0.0));
            }
        }

        return new TokenUsageReport(
            TimeRange: range,
            SearchQuery: trimmedQuery,
            Overview: overview,
            ByDate: byDate,
            ByProvider: byProvider,
            ByModel: byModel,
            BySource: bySource,
            DailyTrend: dailyTrend);
    }

    public TokenUsageDashboardData QueryTokenUsageDashboard(
        TokenTrendWindow trendWindow = TokenTrendWindow.Last7Days,
        DateOnly? referenceToday = null)
    {
        EnsureInitialized();
        var today = referenceToday ?? DateOnly.FromDateTime(DateTime.Now);
        var windowDays = trendWindow == TokenTrendWindow.Last30Days ? 30 : 7;

        using var conn = OpenConnection();

        // 1. All-time totals (TotalTokens, TotalRequests, TotalElapsedMs)
        long allTotalTokens = 0;
        var allTotalRequests = 0;
        long allTotalElapsedMs = 0;
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT
                    COALESCE(SUM(TotalTokens), 0),
                    COUNT(*),
                    COALESCE(SUM(ElapsedMs), 0)
                FROM TokenUsageRecords;
                """;
            using var reader = cmd.ExecuteReader();
            if (reader.Read())
            {
                allTotalTokens = reader.GetInt64(0);
                allTotalRequests = reader.GetInt32(1);
                allTotalElapsedMs = reader.GetInt64(2);
            }
        }

        // 2. All-time daily totals for peak day, streaks, and 52-week heatmap
        var dailyTotals = new Dictionary<DateOnly, (long Tokens, int Requests)>();
        long peakDayTokens = 0;
        string? peakDayDate = null;
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT
                    LocalDate,
                    COALESCE(SUM(TotalTokens), 0) AS DayTotal,
                    COUNT(*) AS DayReq
                FROM TokenUsageRecords
                GROUP BY LocalDate
                ORDER BY LocalDate ASC;
                """;
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var dateStr = reader.GetString(0);
                var dayTotal = reader.GetInt64(1);
                var dayReq = reader.GetInt32(2);
                if (!DateOnly.TryParseExact(dateStr, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedDate))
                {
                    continue;
                }

                dailyTotals[parsedDate] = (dayTotal, dayReq);
                if (dayTotal > peakDayTokens || (dayTotal == peakDayTokens && dayTotal > 0 && string.CompareOrdinal(dateStr, peakDayDate) > 0))
                {
                    peakDayTokens = dayTotal;
                    peakDayDate = dateStr;
                }
            }
        }

        var activeDates = dailyTotals
            .Where(kv => kv.Value.Tokens > 0)
            .Select(kv => kv.Key)
            .OrderBy(d => d)
            .ToList();

        var (currentStreak, longestStreak) = ComputeActivityStreaks(activeDates, today);
        var activityOverview = new TokenActivityOverview(
            TotalTokens: allTotalTokens,
            TotalRequests: allTotalRequests,
            PeakDayTokens: peakDayTokens,
            PeakDayDate: peakDayDate,
            TotalElapsedMs: allTotalElapsedMs,
            CurrentStreakDays: currentStreak,
            LongestStreakDays: longestStreak,
            ActiveDaysCount: activeDates.Count);

        // 3. 52-week aligned heatmap (Sunday-first 52 full weeks + current week ending strictly at `today`)
        var daysSinceSunday = (int)today.DayOfWeek; // Sunday = 0 .. Saturday = 6
        var heatmapStart = today.AddDays(-daysSinceSunday - (52 * 7));
        var heatmapCells = new List<HeatmapDayCell>(372);
        var positiveValues = new List<long>(128);
        long maxYearDayTokens = 0;
        long totalYearTokens = 0;

        for (var d = heatmapStart; d <= today; d = d.AddDays(1))
        {
            if (dailyTotals.TryGetValue(d, out var info) && info.Tokens > 0)
            {
                positiveValues.Add(info.Tokens);
                totalYearTokens += info.Tokens;
                if (info.Tokens > maxYearDayTokens)
                {
                    maxYearDayTokens = info.Tokens;
                }
            }
        }

        // Compute P95 scale anchor so a single outlier spike doesn't flatten normal active days
        long intensityRefMax = maxYearDayTokens;
        if (positiveValues.Count >= 5)
        {
            positiveValues.Sort();
            var p95Index = Math.Clamp((int)Math.Floor((positiveValues.Count - 1) * 0.95), 0, positiveValues.Count - 1);
            intensityRefMax = Math.Max(1L, positiveValues[p95Index]);
        }

        for (var d = heatmapStart; d <= today; d = d.AddDays(1))
        {
            dailyTotals.TryGetValue(d, out var info);
            var level = ComputeHeatmapIntensityLevel(info.Tokens, intensityRefMax);
            heatmapCells.Add(new HeatmapDayCell(d, info.Tokens, info.Requests, level));
        }

        var heatmap = new TokenActivityHeatmap(
            StartDate: heatmapStart,
            EndDate: today,
            Cells: heatmapCells,
            MaxDayTokens: maxYearDayTokens,
            TotalTokensInYear: totalYearTokens);

        // 4. Current window vs previous window KPIs & deltas
        var curStart = today.AddDays(-(windowDays - 1));
        var prevEnd = curStart.AddDays(-1);
        var prevStart = prevEnd.AddDays(-(windowDays - 1));

        var curStartStr = curStart.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var todayStr = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var prevStartStr = prevStart.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var prevEndStr = prevEnd.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        var (curIn, curCache, curTotal) = QueryPeriodTotals(conn, curStartStr, todayStr);
        var (prevIn, prevCache, prevTotal) = QueryPeriodTotals(conn, prevStartStr, prevEndStr);

        var curCacheRate = curIn > 0 ? Math.Min(1.0, (double)curCache / curIn) : 0.0;
        var prevCacheRate = prevIn > 0 ? Math.Min(1.0, (double)prevCache / prevIn) : 0.0;
        var curDailyAvg = (long)Math.Round((double)curTotal / windowDays, MidpointRounding.AwayFromZero);
        var prevDailyAvg = (long)Math.Round((double)prevTotal / windowDays, MidpointRounding.AwayFromZero);
        var hasPrev = prevTotal > 0;

        double? cacheRateDelta = hasPrev || prevIn > 0
            ? (curCacheRate - prevCacheRate) * 100.0
            : (curTotal > 0 ? null : 0.0);
        double? totalDelta = prevTotal > 0
            ? ((curTotal - prevTotal) / (double)prevTotal) * 100.0
            : (curTotal > 0 ? null : 0.0);
        double? avgDelta = prevDailyAvg > 0
            ? ((curDailyAvg - prevDailyAvg) / (double)prevDailyAvg) * 100.0
            : (curDailyAvg > 0 ? null : 0.0);

        var trendKpi = new TokenTrendKpiSnapshot(
            WindowDays: windowDays,
            CacheHitRate: curCacheRate,
            TotalTokens: curTotal,
            DailyAverageTokens: curDailyAvg,
            PrevCacheHitRate: prevCacheRate,
            PrevTotalTokens: prevTotal,
            PrevDailyAverageTokens: prevDailyAvg,
            CacheHitRateDeltaPct: cacheRateDelta,
            TotalTokensDeltaPct: totalDelta,
            DailyAvgDeltaPct: avgDelta,
            HasPreviousPeriodData: hasPrev);

        // 5. Per-day per-model breakdown for the selected trend window
        var trendDays = new List<DateOnly>(windowDays);
        for (var i = 0; i < windowDays; i++)
        {
            trendDays.Add(curStart.AddDays(i));
        }

        var rawModelBuckets = new Dictionary<string, MutableModelSeries>(StringComparer.OrdinalIgnoreCase);
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT
                    LocalDate,
                    Model,
                    MAX(ProviderId),
                    COUNT(*),
                    COALESCE(SUM(InputTokens), 0),
                    COALESCE(SUM(CachedTokens), 0),
                    COALESCE(SUM(OutputTokens), 0),
                    COALESCE(SUM(TotalTokens), 0)
                FROM TokenUsageRecords
                WHERE LocalDate >= $startDate AND LocalDate <= $endDate
                GROUP BY LocalDate, Model
                ORDER BY LocalDate ASC;
                """;
            cmd.Parameters.AddWithValue("$startDate", curStartStr);
            cmd.Parameters.AddWithValue("$endDate", todayStr);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var dateStr = reader.GetString(0);
                if (!DateOnly.TryParseExact(dateStr, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
                {
                    continue;
                }

                var model = reader.GetString(1);
                if (string.IsNullOrWhiteSpace(model))
                {
                    model = "unknown";
                }

                var providerId = reader.GetString(2);
                var reqs = reader.GetInt32(3);
                var inTok = reader.GetInt64(4);
                var cacheTok = reader.GetInt64(5);
                var outTok = reader.GetInt64(6);
                var totTok = reader.GetInt64(7);

                if (!rawModelBuckets.TryGetValue(model, out var bucket))
                {
                    bucket = new MutableModelSeries(model, providerId);
                    rawModelBuckets[model] = bucket;
                }

                bucket.Requests += reqs;
                bucket.InputTokens += inTok;
                bucket.CachedTokens += cacheTok;
                bucket.OutputTokens += outTok;
                bucket.TotalTokens += totTok;
                bucket.AddPoint(d, inTok, cacheTok, outTok, totTok);
            }
        }

        var orderedBuckets = rawModelBuckets.Values
            .Where(b => b.TotalTokens > 0)
            .OrderByDescending(b => b.TotalTokens)
            .ThenByDescending(b => b.Requests)
            .ThenBy(b => b.Model, StringComparer.OrdinalIgnoreCase)
            .ToList();

        // Cap visible series at 8 cleanly: top 7 + rolled-up "Other Models"
        const int maxVisibleModels = 8;
        if (orderedBuckets.Count > maxVisibleModels)
        {
            var mergedOther = new MutableModelSeries("__other__", string.Empty)
            {
                DisplayNameOverride = CoreStrings.TokenOtherModelsLabel,
            };
            foreach (var extra in orderedBuckets.Skip(maxVisibleModels - 1))
            {
                mergedOther.Requests += extra.Requests;
                mergedOther.InputTokens += extra.InputTokens;
                mergedOther.CachedTokens += extra.CachedTokens;
                mergedOther.OutputTokens += extra.OutputTokens;
                mergedOther.TotalTokens += extra.TotalTokens;
                foreach (var pt in extra.Points.Values)
                {
                    mergedOther.AddPoint(pt.Date, pt.InputTokens, pt.CachedTokens, pt.OutputTokens, pt.TotalTokens);
                }
            }

            orderedBuckets = orderedBuckets.Take(maxVisibleModels - 1).ToList();
            orderedBuckets.Add(mergedOther);
        }

        var modelSeries = new List<ModelTrendSeries>(orderedBuckets.Count);
        for (var i = 0; i < orderedBuckets.Count; i++)
        {
            var b = orderedBuckets[i];
            var displayName = b.DisplayNameOverride ?? ShortenDashboardModelName(b.Model);
            modelSeries.Add(new ModelTrendSeries(
                Model: b.Model,
                DisplayName: displayName,
                ProviderId: b.ProviderId,
                TotalTokens: b.TotalTokens,
                InputTokens: b.InputTokens,
                CachedTokens: b.CachedTokens,
                OutputTokens: b.OutputTokens,
                Requests: b.Requests,
                ColorIndex: i,
                DailyPoints: b.Points));
        }

        return new TokenUsageDashboardData(
            ReferenceToday: today,
            ActivityOverview: activityOverview,
            Heatmap: heatmap,
            TrendWindow: trendWindow,
            TrendKpi: trendKpi,
            TrendDays: trendDays,
            ModelSeries: modelSeries);
    }

    private static (long InputTokens, long CachedTokens, long TotalTokens) QueryPeriodTotals(
        SqliteConnection conn,
        string startDate,
        string endDate)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT
                COALESCE(SUM(InputTokens), 0),
                COALESCE(SUM(CachedTokens), 0),
                COALESCE(SUM(TotalTokens), 0)
            FROM TokenUsageRecords
            WHERE LocalDate >= $start AND LocalDate <= $end;
            """;
        cmd.Parameters.AddWithValue("$start", startDate);
        cmd.Parameters.AddWithValue("$end", endDate);
        using var reader = cmd.ExecuteReader();
        if (reader.Read())
        {
            return (reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(2));
        }

        return (0, 0, 0);
    }

    private static (int CurrentStreak, int LongestStreak) ComputeActivityStreaks(List<DateOnly> sortedActiveDates, DateOnly today)
    {
        if (sortedActiveDates.Count == 0)
        {
            return (0, 0);
        }

        var longest = 1;
        var run = 1;
        for (var i = 1; i < sortedActiveDates.Count; i++)
        {
            if (sortedActiveDates[i] == sortedActiveDates[i - 1].AddDays(1))
            {
                run++;
                if (run > longest)
                {
                    longest = run;
                }
            }
            else if (sortedActiveDates[i] != sortedActiveDates[i - 1])
            {
                run = 1;
            }
        }

        var yesterday = today.AddDays(-1);
        var lastIdx = sortedActiveDates.Count - 1;
        while (lastIdx >= 0 && sortedActiveDates[lastIdx] > today)
        {
            lastIdx--;
        }

        if (lastIdx < 0)
        {
            return (0, longest);
        }

        var latest = sortedActiveDates[lastIdx];
        if (latest != today && latest != yesterday)
        {
            return (0, longest);
        }

        var current = 1;
        for (var i = lastIdx - 1; i >= 0; i--)
        {
            if (sortedActiveDates[i] == sortedActiveDates[i + 1].AddDays(-1))
            {
                current++;
            }
            else if (sortedActiveDates[i] != sortedActiveDates[i + 1])
            {
                break;
            }
        }

        return (current, Math.Max(longest, current));
    }

    private static int ComputeHeatmapIntensityLevel(long dayTokens, long refMax)
    {
        if (dayTokens <= 0)
        {
            return 0;
        }

        if (refMax <= 0)
        {
            return 1;
        }

        var ratio = Math.Sqrt(Math.Min(1.0, (double)dayTokens / refMax));
        return ratio switch
        {
            <= 0.30 => 1,
            <= 0.55 => 2,
            <= 0.80 => 3,
            _ => 4,
        };
    }

    private static string ShortenDashboardModelName(string model)
    {
        var trimmed = model.Trim();
        var slashIdx = trimmed.LastIndexOf('/');
        if (slashIdx >= 0 && slashIdx < trimmed.Length - 1)
        {
            trimmed = trimmed[(slashIdx + 1)..];
        }

        return trimmed.Length <= 24 ? trimmed : trimmed[..23] + "…";
    }

    private sealed class MutableModelSeries
    {
        public MutableModelSeries(string model, string providerId)
        {
            Model = model;
            ProviderId = providerId;
        }

        public string Model { get; }

        public string ProviderId { get; }

        public string? DisplayNameOverride { get; set; }

        public int Requests { get; set; }

        public long InputTokens { get; set; }

        public long CachedTokens { get; set; }

        public long OutputTokens { get; set; }

        public long TotalTokens { get; set; }

        public Dictionary<DateOnly, ModelDailyPoint> Points { get; } = [];

        public void AddPoint(DateOnly date, long input, long cached, long output, long total)
        {
            if (Points.TryGetValue(date, out var existing))
            {
                Points[date] = new ModelDailyPoint(
                    date,
                    existing.InputTokens + input,
                    existing.CachedTokens + cached,
                    existing.OutputTokens + output,
                    existing.TotalTokens + total);
            }
            else
            {
                Points[date] = new ModelDailyPoint(date, input, cached, output, total);
            }
        }
    }

    public IReadOnlyList<TokenUsageRecord> QueryTokenUsageRecordsForExport(
        TokenUsageTimeRange range,
        string? searchQuery = null)
    {
        EnsureInitialized();
        var startDate = ResolveStartLocalDate(range);
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        var whereSql = BuildTokenUsageWhereClause(cmd, startDate, searchQuery?.Trim());
        cmd.CommandText = $"""
            SELECT Id, CreatedAtUtc, LocalDate, ProviderId, ProviderDisplayName, Model, SessionId, SessionTitle, MessageId,
                   UsageSource, InputTokens, OutputTokens, CachedTokens, TotalTokens, IsEstimated, ElapsedMs, EstimatedCostUsd
            FROM TokenUsageRecords
            {whereSql}
            ORDER BY CreatedAtUtc DESC, Id DESC;
            """;

        var list = new List<TokenUsageRecord>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            list.Add(new TokenUsageRecord
            {
                Id = reader.GetInt64(0),
                CreatedAtUtc = reader.GetInt64(1),
                LocalDate = reader.GetString(2),
                ProviderId = reader.GetString(3),
                ProviderDisplayName = reader.GetString(4),
                Model = reader.GetString(5),
                SessionId = reader.IsDBNull(6) ? null : reader.GetString(6),
                SessionTitle = reader.IsDBNull(7) ? null : reader.GetString(7),
                MessageId = reader.IsDBNull(8) ? null : reader.GetInt64(8),
                UsageSource = reader.GetString(9),
                InputTokens = reader.GetInt32(10),
                OutputTokens = reader.GetInt32(11),
                CachedTokens = reader.GetInt32(12),
                TotalTokens = reader.GetInt32(13),
                IsEstimated = reader.GetInt32(14) != 0,
                ElapsedMs = reader.GetInt64(15),
                EstimatedCostUsd = reader.IsDBNull(16) ? null : reader.GetDouble(16),
            });
        }

        return list;
    }

    public void ResetTokenUsageHistory()
    {
        EnsureInitialized();
        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM TokenUsageRecords;";
            cmd.ExecuteNonQuery();
        }
    }

    private static string? ResolveStartLocalDate(TokenUsageTimeRange range)
    {
        var today = DateTimeOffset.Now.Date;
        return range switch
        {
            TokenUsageTimeRange.Today => today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            TokenUsageTimeRange.Last7Days => today.AddDays(-6).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            TokenUsageTimeRange.Last30Days => today.AddDays(-29).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            TokenUsageTimeRange.ThisMonth => new DateTime(today.Year, today.Month, 1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            TokenUsageTimeRange.AllTime => null,
            _ => today.AddDays(-6).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        };
    }

    private static string BuildTokenUsageWhereClause(
        SqliteCommand cmd,
        string? startLocalDate,
        string? searchQuery,
        string? extraCondition = null,
        string? tableAlias = null)
    {
        var prefix = string.IsNullOrEmpty(tableAlias) ? string.Empty : tableAlias + ".";
        var clauses = new List<string>(3);

        if (!string.IsNullOrWhiteSpace(startLocalDate))
        {
            clauses.Add($"{prefix}LocalDate >= $startDate");
            cmd.Parameters.AddWithValue("$startDate", startLocalDate);
        }

        if (!string.IsNullOrWhiteSpace(searchQuery))
        {
            var escaped = EscapeLike(searchQuery);
            cmd.Parameters.AddWithValue("$qLike", $"%{escaped}%");
            clauses.Add($"""
                (
                    {prefix}LocalDate LIKE $qLike ESCAPE '\'
                    OR {prefix}ProviderId LIKE $qLike ESCAPE '\'
                    OR {prefix}ProviderDisplayName LIKE $qLike ESCAPE '\'
                    OR {prefix}Model LIKE $qLike ESCAPE '\'
                    OR {prefix}UsageSource LIKE $qLike ESCAPE '\'
                )
                """);
        }

        if (!string.IsNullOrWhiteSpace(extraCondition))
        {
            clauses.Add(extraCondition);
        }

        return clauses.Count > 0 ? "WHERE " + string.Join(" AND ", clauses) : string.Empty;
    }
}

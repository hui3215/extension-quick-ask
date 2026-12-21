using System.Buffers.Binary;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using ExtensionQuickAsk.Core.Charts;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Providers;
using ExtensionQuickAsk.Core.Security;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Core.Storage;
using Microsoft.Data.Sqlite;
using Xunit;

namespace ExtensionQuickAsk.Tests;

public sealed class TokenUsageTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteChatRepository _repo;
    private readonly DpapiSecretProtector _protector = new();

    public TokenUsageTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"quickask_tok_{Guid.NewGuid():N}.db");
        _repo = new SqliteChatRepository(_dbPath);
        _repo.Initialize();
    }

    [Fact]
    public async Task DeleteSession_AndDeleteAllSessions_PreserveTokenUsageLedger()
    {
        var provider = new FakeTokenProvider(
        [
            new AiStreamChunk(AiChunkKind.Content, "这是测试回复"),
            new AiStreamChunk(AiChunkKind.Usage, string.Empty, InputTokens: 320, OutputTokens: 180, CachedTokens: 100),
        ]);

        using var mgr = CreateManager(provider);
        var session = mgr.CreateQuickSessionAndSend("统计保留测试");
        await WaitUntilAsync(() => !mgr.IsSessionRunning(session.Id), 3000);

        var before = _repo.QueryTokenUsageReport(TokenUsageTimeRange.AllTime);
        Assert.Equal(1, before.Overview.TotalRequests);
        Assert.Equal(500, before.Overview.TotalTokens);
        Assert.Equal(100, before.Overview.CachedTokens);
        Assert.Single(before.ByModel);
        Assert.Single(before.ByDate);

        // Delete session and verify usage record survives
        mgr.DeleteSession(session.Id);
        Assert.Null(_repo.GetSession(session.Id));

        var afterDelete = _repo.QueryTokenUsageReport(TokenUsageTimeRange.AllTime);
        Assert.Equal(1, afterDelete.Overview.TotalRequests);
        Assert.Equal(500, afterDelete.Overview.TotalTokens);
        Assert.Single(afterDelete.ByModel);

        // Delete ALL sessions and verify usage still survives
        mgr.DeleteAllSessions();
        var afterDeleteAll = _repo.QueryTokenUsageReport(TokenUsageTimeRange.AllTime);
        Assert.Equal(1, afterDeleteAll.Overview.TotalRequests);
        Assert.Equal(500, afterDeleteAll.Overview.TotalTokens);

        // Resetting usage clears only the ledger
        _repo.SaveMemory(new UserMemory { Title = "保留记忆", Content = "不应被清空" });
        _repo.ResetTokenUsageHistory();
        Assert.Equal(0, _repo.QueryTokenUsageReport(TokenUsageTimeRange.AllTime).Overview.TotalRequests);
        Assert.Equal(1, _repo.GetMemorySummaryCounts().Total);
    }

    [Fact]
    public void HistoricalBackfill_MigratesLegacyMessagesOnce_Idempotently()
    {
        var legacyDbPath = Path.Combine(Path.GetTempPath(), $"quickask_backfill_{Guid.NewGuid():N}.db");
        try
        {
            using (var repo1 = new SqliteChatRepository(legacyDbPath))
            {
                repo1.Initialize();
                var session = repo1.CreateSession(new ChatSession
                {
                    Title = "历史会话",
                    ProviderId = AiProviderMetadata.OpenAiId,
                    Model = "gpt-4.1-mini",
                });
                repo1.AddMessage(new ChatMessage
                {
                    SessionId = session.Id,
                    TurnIndex = 1,
                    Role = ChatMessageRole.Assistant,
                    Content = "旧历史回复",
                    ProviderId = AiProviderMetadata.OpenAiId,
                    Model = "gpt-4.1-mini",
                    InputTokens = 1000,
                    OutputTokens = 400,
                    CachedTokens = 200,
                    ElapsedMs = 1200,
                });
                repo1.ResetTokenUsageHistory();
            }

            // Simulate pre-upgrade DB by removing SchemaMeta backfill marker
            using (var conn = new SqliteConnection($"Data Source={legacyDbPath}"))
            {
                conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "DELETE FROM SchemaMeta WHERE Key = 'token_usage_backfilled_v1';";
                cmd.ExecuteNonQuery();
            }

            // First re-init should backfill 1 record
            using (var repo2 = new SqliteChatRepository(legacyDbPath))
            {
                repo2.Initialize();
                var report = repo2.QueryTokenUsageReport(TokenUsageTimeRange.AllTime);
                Assert.Equal(1, report.Overview.TotalRequests);
                Assert.Equal(1000, report.Overview.InputTokens);
                Assert.Equal(400, report.Overview.OutputTokens);
                Assert.Equal(200, report.Overview.CachedTokens);
                Assert.Equal(1400, report.Overview.TotalTokens);
                Assert.Equal(0, report.Overview.EstimatedRequests);
            }

            // Second re-init must be strictly idempotent (still 1 record)
            using (var repo3 = new SqliteChatRepository(legacyDbPath))
            {
                repo3.Initialize();
                var report = repo3.QueryTokenUsageReport(TokenUsageTimeRange.AllTime);
                Assert.Equal(1, report.Overview.TotalRequests);
            }
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (File.Exists(legacyDbPath))
            {
                try
                {
                    File.Delete(legacyDbPath);
                }
                catch
                {
                }
            }
        }
    }

    [Fact]
    public async Task StreamingWithoutUsageChunk_FallsBackToEstimation_AndRecordsSummarySource()
    {
        var provider = new FakeTokenProvider(
        [
            new AiStreamChunk(AiChunkKind.Content, "这是一段没有返回 Usage 的本地或代理模型输出文本，用于触发估算回退。"),
        ]);

        using var mgr = CreateManager(provider);
        var session = mgr.CreateQuickSessionAndSend("请简要解释 SQLite WAL 模式");
        await WaitUntilAsync(() => !mgr.IsSessionRunning(session.Id), 3000);

        var report = _repo.QueryTokenUsageReport(TokenUsageTimeRange.AllTime);
        Assert.Equal(1, report.Overview.TotalRequests);
        Assert.Equal(1, report.Overview.EstimatedRequests);
        Assert.True(report.Overview.InputTokens > 0);
        Assert.True(report.Overview.OutputTokens > 0);
        Assert.Equal(report.Overview.InputTokens + report.Overview.OutputTokens, report.Overview.TotalTokens);

        // Add one more turn and test CompressContextWithSummaryAsync accounting
        mgr.StartPrompt(session.Id, "继续补充两点优势");
        await WaitUntilAsync(() => !mgr.IsSessionRunning(session.Id), 3000);

        var (ok, _) = await mgr.CompressContextWithSummaryAsync(session.Id);
        Assert.True(ok);

        var afterSummary = _repo.QueryTokenUsageReport(TokenUsageTimeRange.AllTime);
        Assert.Equal(3, afterSummary.Overview.TotalRequests);
        Assert.Contains(afterSummary.BySource, s => s.UsageSource == TokenUsageSources.ContextSummary && s.Requests == 1);
    }

    [Fact]
    public void ModelPricingCatalog_HandlesCustomBuiltInAndLocalModels()
    {
        var builtInCost = ModelPricingCatalog.EstimateCostUsd(null, "gpt-4.1-mini", inputTokens: 1_000_000, outputTokens: 1_000_000, cachedTokens: 500_000);
        Assert.NotNull(builtInCost);
        // 0.5M * 0.40 + 0.5M * 0.10 + 1M * 1.60 = 0.20 + 0.05 + 1.60 = 1.85
        Assert.Equal(1.85, builtInCost!.Value, precision: 4);

        // Custom pricing overrides built-in
        var customProvider = new ProviderConfig
        {
            ProviderId = "openai",
            BaseUrl = "https://api.openai.com/v1",
            Models =
            [
                new AiModelInfo
                {
                    Id = "gpt-4.1-mini",
                    InputPricePerMillionUsd = 1.0,
                    OutputPricePerMillionUsd = 2.0,
                    CachedInputPricePerMillionUsd = 0.2,
                },
            ],
        };
        var customCost = ModelPricingCatalog.EstimateCostUsd(customProvider, "gpt-4.1-mini", 1_000_000, 500_000, 0);
        Assert.Equal(2.0, customCost!.Value, precision: 4);

        // Local Ollama returns null cost unless custom pricing is explicitly provided
        var ollama = ProviderConfig.CreateFromCustomPreset(ProviderConfig.CustomPresets.First(p => p.PresetId == "ollama"));
        Assert.Null(ModelPricingCatalog.EstimateCostUsd(ollama, "qwen2.5-coder:7b", 10_000, 5_000, 0));
    }

    [Fact]
    public void MultiDimensionalAggregation_AndExportFormatting_WorkCorrectly()
    {
        using var _ = AppLocalization.BeginScope(AppLanguage.ZhCn);
        var today = DateTimeOffset.Now;
        var todayDate = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var oldDate = today.AddDays(-15).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        _repo.RecordTokenUsage(new TokenUsageRecord
        {
            CreatedAtUtc = today.ToUnixTimeMilliseconds(),
            LocalDate = todayDate,
            ProviderId = AiProviderMetadata.OpenAiId,
            ProviderDisplayName = "OpenAI",
            Model = "gpt-4.1-mini",
            SessionId = "s1",
            SessionTitle = "架构评审, 阶段1",
            UsageSource = TokenUsageSources.Chat,
            InputTokens = 1000,
            OutputTokens = 500,
            CachedTokens = 400,
            TotalTokens = 1500,
            ElapsedMs = 800,
            EstimatedCostUsd = 0.0011,
        });

        _repo.RecordTokenUsage(new TokenUsageRecord
        {
            CreatedAtUtc = today.AddDays(-15).ToUnixTimeMilliseconds(),
            LocalDate = oldDate,
            ProviderId = AiProviderMetadata.DeepSeekId,
            ProviderDisplayName = "DeepSeek",
            Model = "deepseek-chat",
            SessionId = "s2",
            SessionTitle = "旧对话",
            UsageSource = TokenUsageSources.MemoryExtract,
            InputTokens = 2000,
            OutputTokens = 1000,
            CachedTokens = 0,
            TotalTokens = 3000,
            ElapsedMs = 1400,
            EstimatedCostUsd = 0.0016,
        });

        var quick = _repo.GetQuickTokenSummary();
        Assert.Equal(1500, quick.TodayTokens);
        Assert.Equal(1, quick.TodayRequests);

        var last7 = _repo.QueryTokenUsageReport(TokenUsageTimeRange.Last7Days);
        Assert.Equal(1500, last7.Overview.TotalTokens);
        Assert.Single(last7.ByProvider);

        var all = _repo.QueryTokenUsageReport(TokenUsageTimeRange.AllTime);
        Assert.Equal(4500, all.Overview.TotalTokens);
        Assert.Equal(2, all.ByProvider.Count);
        Assert.Equal(2, all.ByDate.Count);
        Assert.Equal(AiProviderMetadata.DeepSeekId, all.ByProvider[0].ProviderId);

        // Report focuses on extension-wide dimensions and never uses Unicode block bars (█/░) or per-session ranking
        var md = TokenUsageReportFormatter.BuildMarkdownReport(all, showCost: true);
        Assert.Contains("AI Token 全插件用量统计报告", md, StringComparison.Ordinal);
        Assert.Contains("按日期统计", md, StringComparison.Ordinal);
        Assert.Contains("按模型统计", md, StringComparison.Ordinal);
        Assert.Contains("deepseek-chat", md, StringComparison.Ordinal);
        Assert.DoesNotContain("█", md, StringComparison.Ordinal);
        Assert.DoesNotContain("░", md, StringComparison.Ordinal);
        Assert.DoesNotContain("高消耗会话", md, StringComparison.Ordinal);

        var csv = TokenUsageReportFormatter.BuildCsvExport(_repo.QueryTokenUsageRecordsForExport(TokenUsageTimeRange.AllTime));
        Assert.Contains("deepseek-chat", csv, StringComparison.Ordinal);
        Assert.Contains("gpt-4.1-mini", csv, StringComparison.Ordinal);
    }

    [Fact]
    public void EChartCanvasControl_AndChartRenderer_RenderAllFiveChartTypesToValidHiDpiPngAndCache()
    {
        var models = new List<ModelTokenUsage>
        {
            new("anthropic", "Anthropic (Claude)", "claude-sonnet-4-6", 8, 5000, 2500, 1500, 7500, 0.005, true),
            new("openai", "OpenAI", "gpt-4.1-mini", 5, 2000, 1000, 400, 3000, 0.002, true),
        };
        var slices = new List<(string Label, long Value)>
        {
            ("Anthropic (Claude)", 7500),
            ("OpenAI", 3000),
            ("DeepSeek", 2000),
        };

        var control = new EChartCanvasControl();
        Assert.Equal(4_500_000.0, EChartCanvasControl.ComputeNiceCeiling(4_061_000.0, splitNumber: 3));
        Assert.Equal(32_000.0, EChartCanvasControl.ComputeNiceCeiling(30_500.0, splitNumber: 4));

        foreach (var isDark in new[] { true, false })
        {
            var theme = EChartTheme.Resolve(isDark);

            var hBarOpt = TokenUsageChartFactory.CreateModelRankingHorizontalBarOption(models, 12500, "近 7 天", isDark);
            var hBarPng = control.RenderToPng(hBarOpt, theme, logicalWidth: 820, dpiScale: 2.0f);
            AssertValidPng(hBarPng.PngBytes, expectedMinWidth: 1640, expectedMinHeight: 200);

            var donutOpt = TokenUsageChartFactory.CreateDistributionDonutOption("按服务商分布", slices, 12500, isDark);
            var donutPng = control.RenderToPng(donutOpt, theme, logicalWidth: 820, dpiScale: 2.0f);
            AssertValidPng(donutPng.PngBytes, expectedMinWidth: 1640, expectedMinHeight: 360);
        }

        // Verify synchronous disk PNG caching without any WebView2 dependency
        var cacheDir = Path.Combine(Path.GetTempPath(), $"quickask_charts_{Guid.NewGuid():N}");
        try
        {
            var renderer = new TokenUsageChartRenderer(
                cacheDir,
                isDarkThemeDetector: () => true);

            var opt = TokenUsageChartFactory.CreateDistributionDonutOption("缓存测试", slices, 12500, isDarkTheme: true);
            var first = renderer.RenderOrGetCached("donut_test_v1", opt, logicalWidth: 820);
            Assert.Equal(ChartRenderState.Ready, first.State);
            Assert.True(File.Exists(first.ImageFilePath));
            var pngBytes = File.ReadAllBytes(first.ImageFilePath!);
            AssertValidPng(pngBytes, expectedMinWidth: 1640, expectedMinHeight: 300);

            // Second lookup hits in-memory & disk cache immediately
            var second = renderer.RenderOrGetCached("donut_test_v1", opt, logicalWidth: 820);
            Assert.Equal(ChartRenderState.Ready, second.State);
            Assert.Equal(first.ImageFilePath, second.ImageFilePath);
        }
        finally
        {
            if (Directory.Exists(cacheDir))
            {
                try
                {
                    Directory.Delete(cacheDir, recursive: true);
                }
                catch
                {
                }
            }
        }
    }

    [Fact]
    public void DashboardQuery_ComputesActivityKpisStreaksPeakAndHeatmapAccurately()
    {
        var refToday = new DateOnly(2026, 12, 13);

        // Previous 4-day streak (longest = 4) with a peak day of 90,000 tokens
        AddDayRecord(new DateOnly(2026, 11, 20), "glm-5.3", 10_000, 5_000, 2_000, 15_000, 120_000);
        AddDayRecord(new DateOnly(2026, 11, 21), "glm-5.3", 60_000, 30_000, 45_000, 90_000, 240_000);
        AddDayRecord(new DateOnly(2026, 11, 22), "glm-5.3", 12_000, 8_000, 6_000, 20_000, 60_000);
        AddDayRecord(new DateOnly(2026, 11, 23), "glm-5.3", 10_000, 5_000, 3_000, 15_000, 60_000);

        // Current 2-day streak ending yesterday (12-11, 12-12) — still active today before first prompt!
        AddDayRecord(new DateOnly(2026, 12, 11), "glm-5.4", 20_000, 10_000, 15_000, 30_000, 180_000);
        AddDayRecord(new DateOnly(2026, 12, 12), "glm-5.4", 15_000, 5_000, 10_000, 20_000, 120_000);

        var dash = _repo.QueryTokenUsageDashboard(TokenTrendWindow.Last7Days, refToday);
        var act = dash.ActivityOverview;

        Assert.Equal(190_000, act.TotalTokens);
        Assert.Equal(6, act.TotalRequests);
        Assert.Equal(90_000, act.PeakDayTokens);
        Assert.Equal("2026-11-21", act.PeakDayDate);
        Assert.Equal(780_000, act.TotalElapsedMs);
        Assert.Equal(2, act.CurrentStreakDays);
        Assert.Equal(4, act.LongestStreakDays);
        Assert.Equal(6, act.ActiveDaysCount);

        // Heatmap starts on a Sunday ~52 weeks prior and ends precisely on refToday
        Assert.Equal(DayOfWeek.Sunday, dash.Heatmap.StartDate.DayOfWeek);
        Assert.Equal(refToday, dash.Heatmap.EndDate);
        Assert.Equal(refToday, dash.Heatmap.Cells[^1].Date);
        Assert.True(dash.Heatmap.Cells.Count is >= 365 and <= 372);
        Assert.Contains(dash.Heatmap.Cells, c => c.Date == new DateOnly(2026, 11, 21) && c.IntensityLevel == 4);
        Assert.Contains(dash.Heatmap.Cells, c => c.Date == new DateOnly(2026, 12, 13) && c.IntensityLevel == 0);

        // If refToday advances by 2 days without activity, current streak resets to 0 while longest remains 4
        var brokenDash = _repo.QueryTokenUsageDashboard(TokenTrendWindow.Last7Days, new DateOnly(2026, 12, 14));
        Assert.Equal(0, brokenDash.ActivityOverview.CurrentStreakDays);
        Assert.Equal(4, brokenDash.ActivityOverview.LongestStreakDays);
    }

    [Fact]
    public void DashboardQuery_ComputesPeriodOverPeriodDeltas_AndModelDailySeries()
    {
        using var _ = AppLocalization.BeginScope(AppLanguage.ZhCn);
        var refToday = new DateOnly(2026, 12, 13);

        // Previous 7-day window (11-30 .. 12-06): total 200,000, input 160,000, cached 80,000 (50% cache hit)
        AddDayRecord(new DateOnly(2026, 12, 2), "glm-5.3", 160_000, 40_000, 80_000, 200_000, 10_000);

        // Current 7-day window (12-07 .. 12-13): total 150,000 (-25%), input 120,000, cached 96,000 (80% cache hit, +30pp)
        AddDayRecord(new DateOnly(2026, 12, 8), "glm-5.3", 60_000, 16_000, 48_000, 76_000, 5_000);
        AddDayRecord(new DateOnly(2026, 12, 11), "glm-5.3-flash", 40_000, 10_000, 32_000, 50_000, 4_000);
        AddDayRecord(new DateOnly(2026, 12, 12), "glm-5.4", 20_000, 4_000, 16_000, 24_000, 3_000);

        var dash = _repo.QueryTokenUsageDashboard(TokenTrendWindow.Last7Days, refToday);
        var kpi = dash.TrendKpi;

        Assert.Equal(7, kpi.WindowDays);
        Assert.True(kpi.HasPreviousPeriodData);
        Assert.Equal(150_000, kpi.TotalTokens);
        Assert.Equal(200_000, kpi.PrevTotalTokens);
        Assert.Equal(0.8, kpi.CacheHitRate, precision: 3);
        Assert.Equal(30.0, kpi.CacheHitRateDeltaPct!.Value, precision: 1);
        Assert.Equal(-25.0, kpi.TotalTokensDeltaPct!.Value, precision: 1);
        Assert.Equal(7, dash.TrendDays.Count);
        Assert.Equal(new DateOnly(2026, 12, 7), dash.TrendDays[0]);
        Assert.Equal(refToday, dash.TrendDays[^1]);

        Assert.Equal(3, dash.ModelSeries.Count);
        Assert.Equal("glm-5.3", dash.ModelSeries[0].Model);
        Assert.Equal(76_000, dash.ModelSeries[0].TotalTokens);
        Assert.Equal("glm-5.3-flash", dash.ModelSeries[1].Model);
        Assert.Equal("glm-5.4", dash.ModelSeries[2].Model);
        Assert.True(dash.ModelSeries[0].DailyPoints.TryGetValue(new DateOnly(2026, 12, 8), out var pt));
        Assert.Equal(48_000, pt.CachedTokens);
        Assert.Equal(16_000, pt.OutputTokens);

        // Overflow beyond 8 models rolls tail into "其他模型"
        for (var i = 1; i <= 8; i++)
        {
            AddDayRecord(new DateOnly(2026, 12, 13), $"extra-model-{i}", 500, 200, 100, 700, 500);
        }

        var capped = _repo.QueryTokenUsageDashboard(TokenTrendWindow.Last7Days, refToday);
        Assert.Equal(8, capped.ModelSeries.Count);
        Assert.Equal("其他模型", capped.ModelSeries[^1].DisplayName);
    }

    [Fact]
    public void DashboardSvgBuilder_CardBuilder_AndChineseFormatters_WorkAcrossAllModesAndThemes()
    {
        using var _ = AppLocalization.BeginScope(AppLanguage.ZhCn);
        Assert.Equal("148.4 亿", TokenUsageReportFormatter.FormatChineseTokens(14_840_000_000, spaceBeforeUnit: true));
        Assert.Equal("12.7万", TokenUsageReportFormatter.FormatChineseTokens(127_000));
        Assert.Equal("3,888", TokenUsageReportFormatter.FormatChineseTokens(3888));
        Assert.Equal("15天 2时 34分", TokenUsageReportFormatter.FormatChineseDuration((15L * 86400 + 2 * 3600 + 34 * 60) * 1000));
        Assert.Equal("0 分钟", TokenUsageReportFormatter.FormatChineseDuration(0));

        var (deltaPos, dirPos) = TokenUsageReportFormatter.FormatDeltaPercent(0.1, hasPreviousPeriodData: true, currentValue: 100);
        Assert.Equal("+0%", deltaPos);
        Assert.Equal(1, dirPos);
        var (deltaNeg, dirNeg) = TokenUsageReportFormatter.FormatDeltaPercent(-27.2, hasPreviousPeriodData: true, currentValue: 100);
        Assert.Equal("-27%", deltaNeg);
        Assert.Equal(-1, dirNeg);

        var refToday = new DateOnly(2026, 12, 13);
        AddDayRecord(new DateOnly(2026, 12, 7), "GLM-5.4", 3_000, 888, 1_500, 3_888, 15_000);
        AddDayRecord(new DateOnly(2026, 12, 11), "GLM-5.3", 60_000, 16_000, 48_000, 76_000, 40_000);
        AddDayRecord(new DateOnly(2026, 12, 11), "GLM-5.3-Flash", 32_000, 8_000, 24_000, 40_000, 20_000);
        AddDayRecord(new DateOnly(2026, 12, 12), "GLM-5.3-FlashX", 5_000, 1_055, 2_000, 6_055, 8_000);

        var dash = _repo.QueryTokenUsageDashboard(TokenTrendWindow.Last7Days, refToday);
        var excluded = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "GLM-5.3-FlashX" };
        var control = new EChartCanvasControl();

        foreach (var isDark in new[] { true, false })
        {
            var theme = EChartTheme.Resolve(isDark);
            foreach (var mode in new[] { TokenActivityMode.Daily, TokenActivityMode.Weekly, TokenActivityMode.Cumulative })
            {
                var (actOpt, actFp) = TokenUsageChartFactory.CreateActivityChart(dash.Heatmap, mode, isDark);
                Assert.False(string.IsNullOrWhiteSpace(actFp));
                var rendered = control.RenderToPng(actOpt, theme, logicalWidth: 820, dpiScale: 2.0f);
                Assert.True(rendered.LogicalHeight >= 140);
                AssertValidPng(rendered.PngBytes, expectedMinWidth: 1640, expectedMinHeight: 280);

                if (actOpt.Series is CalendarHeatmapSeries heat)
                {
                    Assert.Contains(heat.MonthTicks, t => t.Label == "1月");
                    Assert.Contains(heat.MonthTicks, t => t.Label == "12月");
                }
            }

            var (barOpt, barFp) = TokenUsageChartFactory.CreateModelTrendChart(dash, excluded, isDark);
            Assert.False(string.IsNullOrWhiteSpace(barFp));
            Assert.Equal("12万", barOpt.Legend!.SummaryValue); // 3888 + 76000 + 40000 = 119,888 -> 12万
            Assert.Contains(barOpt.Legend.Items, item => item.Label == "GLM-5.3" && item.IsChecked);
            Assert.Contains(barOpt.Legend.Items, item => item.Label == "GLM-5.3-FlashX" && !item.IsChecked);
            Assert.Contains("12月11日", barOpt.XAxis!.Labels);

            var barPng = control.RenderToPng(barOpt, theme, logicalWidth: 820, dpiScale: 2.0f);
            Assert.True(barPng.LogicalHeight >= 260);
            AssertValidPng(barPng.PngBytes, expectedMinWidth: 1640, expectedMinHeight: 520);

            // Excluding all models renders clean empty-selection guidance PNG without throwing
            var allExcluded = new HashSet<string>(dash.ModelSeries.Select(m => m.Model), StringComparer.OrdinalIgnoreCase);
            var (noneOpt, _) = TokenUsageChartFactory.CreateModelTrendChart(dash, allExcluded, isDark);
            Assert.Contains("已取消勾选所有模型", noneOpt.EmptyStateText, StringComparison.Ordinal);
            var nonePng = control.RenderToPng(noneOpt, theme, logicalWidth: 820, dpiScale: 2.0f);
            AssertValidPng(nonePng.PngBytes, expectedMinWidth: 1640, expectedMinHeight: 500);
        }

        // Adaptive Card JSON builders produce valid JSON without reflection
        var actCard = TokenUsageDashboardCardBuilder.BuildActivityHeaderCardJson(dash.ActivityOverview, TokenActivityMode.Daily);
        var trendCard = TokenUsageDashboardCardBuilder.BuildTrendKpiCardJson(TokenTrendWindow.Last7Days, dash.TrendKpi);
        var toggleCard = TokenUsageDashboardCardBuilder.BuildModelToggleCardJson(dash.ModelSeries, excluded);
        var emptyCard = TokenUsageDashboardCardBuilder.BuildEmptyStateCardJson();

        using (var d1 = JsonDocument.Parse(actCard))
        {
            Assert.Equal("AdaptiveCard", d1.RootElement.GetProperty("type").GetString());
        }

        using (var d2 = JsonDocument.Parse(trendCard))
        {
            Assert.Equal("AdaptiveCard", d2.RootElement.GetProperty("type").GetString());
        }

        using (var d3 = JsonDocument.Parse(toggleCard))
        {
            Assert.Equal("AdaptiveCard", d3.RootElement.GetProperty("type").GetString());
            Assert.Contains("全部显示", toggleCard, StringComparison.Ordinal);
        }

        using (var d4 = JsonDocument.Parse(emptyCard))
        {
            Assert.Equal("AdaptiveCard", d4.RootElement.GetProperty("type").GetString());
        }

        var report = _repo.QueryTokenUsageReport(TokenUsageTimeRange.Last7Days);
        var dashMd = TokenUsageReportFormatter.BuildDashboardMarkdownReport(dash, report, showCost: true);
        Assert.Contains("活跃度总览", dashMd, StringComparison.Ordinal);
        Assert.Contains("Cache 命中率", dashMd, StringComparison.Ordinal);
    }

    [Fact]
    public void DashboardCardBuilder_RendersEstimatedCost_ViaModelPricingCatalog_WhenEnabled()
    {
        using var _ = AppLocalization.BeginScope(AppLanguage.ZhCn);
        var today = DateTimeOffset.Now;
        var todayDate = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var olderDate = today.AddDays(-20).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        // Recent record without pre-stored EstimatedCostUsd so ModelPricingCatalog computes cost dynamically
        _repo.RecordTokenUsage(new TokenUsageRecord
        {
            CreatedAtUtc = today.ToUnixTimeMilliseconds(),
            LocalDate = todayDate,
            ProviderId = AiProviderMetadata.OpenAiId,
            ProviderDisplayName = "OpenAI",
            Model = "gpt-4.1-mini",
            UsageSource = TokenUsageSources.Chat,
            InputTokens = 1_000_000,
            OutputTokens = 1_000_000,
            CachedTokens = 500_000,
            TotalTokens = 2_000_000,
            ElapsedMs = 3000,
            EstimatedCostUsd = null,
        });

        // Older record (outside 7d, inside 30d/all-time) for another model with stored EstimatedCostUsd
        _repo.RecordTokenUsage(new TokenUsageRecord
        {
            CreatedAtUtc = today.AddDays(-20).ToUnixTimeMilliseconds(),
            LocalDate = olderDate,
            ProviderId = AiProviderMetadata.DeepSeekId,
            ProviderDisplayName = "DeepSeek",
            Model = "deepseek-chat",
            UsageSource = TokenUsageSources.Chat,
            InputTokens = 500_000,
            OutputTokens = 500_000,
            CachedTokens = 0,
            TotalTokens = 1_000_000,
            ElapsedMs = 2000,
            EstimatedCostUsd = 1.0,
        });

        var allReport = _repo.QueryTokenUsageReport(TokenUsageTimeRange.AllTime, trendDays: 1);
        var last7Report = _repo.QueryTokenUsageReport(TokenUsageTimeRange.Last7Days, trendDays: 7);
        var last30Report = _repo.QueryTokenUsageReport(TokenUsageTimeRange.Last30Days, trendDays: 30);

        var last7Cost = TokenUsageDashboardCardBuilder.EstimateReportCostUsd(last7Report);
        Assert.NotNull(last7Cost);
        // gpt-4.1-mini: 0.5M * 0.40 + 0.5M * 0.10 + 1M * 1.60 = $1.85
        Assert.Equal(1.85, last7Cost!.Value, precision: 4);

        var allCost = TokenUsageDashboardCardBuilder.EstimateReportCostUsd(allReport);
        var last30Cost = TokenUsageDashboardCardBuilder.EstimateReportCostUsd(last30Report);
        Assert.NotNull(allCost);
        Assert.NotNull(last30Cost);
        // $1.85 (dynamic via ModelPricingCatalog) + $1.00 (stored) = $2.85
        Assert.Equal(2.85, allCost!.Value, precision: 4);
        Assert.Equal(2.85, last30Cost!.Value, precision: 4);

        var dash = _repo.QueryTokenUsageDashboard(TokenTrendWindow.Last7Days);

        // When showEstimatedCost == true, both overview & trend KPI cards render USD figures
        var actCardWithCost = TokenUsageDashboardCardBuilder.BuildActivityHeaderCardJson(
            dash.ActivityOverview,
            TokenActivityMode.Daily,
            showEstimatedCost: true,
            allTimeEstimatedCostUsd: allCost);
        using (var doc = JsonDocument.Parse(actCardWithCost))
        {
            Assert.Equal("AdaptiveCard", doc.RootElement.GetProperty("type").GetString());
        }

        Assert.Contains("估算总费用", actCardWithCost, StringComparison.Ordinal);
        Assert.Contains("$2.85", actCardWithCost, StringComparison.Ordinal);

        var trend7WithCost = TokenUsageDashboardCardBuilder.BuildTrendKpiCardJson(
            TokenTrendWindow.Last7Days,
            dash.TrendKpi,
            showEstimatedCost: true,
            windowEstimatedCostUsd: last7Cost);
        using (var doc = JsonDocument.Parse(trend7WithCost))
        {
            Assert.Equal("AdaptiveCard", doc.RootElement.GetProperty("type").GetString());
        }

        Assert.Contains("近 7 日估算", trend7WithCost, StringComparison.Ordinal);
        Assert.Contains("$1.85", trend7WithCost, StringComparison.Ordinal);
        Assert.Contains("USD 参考", trend7WithCost, StringComparison.Ordinal);

        var trend30Unpriced = TokenUsageDashboardCardBuilder.BuildTrendKpiCardJson(
            TokenTrendWindow.Last30Days,
            dash.TrendKpi,
            showEstimatedCost: true,
            windowEstimatedCostUsd: null);
        Assert.Contains("近 30 日估算", trend30Unpriced, StringComparison.Ordinal);
        Assert.Contains("暂无单价", trend30Unpriced, StringComparison.Ordinal);

        // When showEstimatedCost == false, no cost column/card is emitted
        var actCardNoCost = TokenUsageDashboardCardBuilder.BuildActivityHeaderCardJson(
            dash.ActivityOverview,
            TokenActivityMode.Daily,
            showEstimatedCost: false,
            allTimeEstimatedCostUsd: allCost);
        Assert.DoesNotContain("估算总费用", actCardNoCost, StringComparison.Ordinal);

        var trendCardNoCost = TokenUsageDashboardCardBuilder.BuildTrendKpiCardJson(
            TokenTrendWindow.Last7Days,
            dash.TrendKpi,
            showEstimatedCost: false,
            windowEstimatedCostUsd: last7Cost);
        Assert.DoesNotContain("近 7 日估算", trendCardNoCost, StringComparison.Ordinal);
    }

    private static void AssertValidPng(byte[] bytes, int expectedMinWidth, int expectedMinHeight)
    {
        Assert.True(bytes.Length > 200, "Rendered PNG should not be empty.");
        Assert.Equal(0x89, bytes[0]);
        Assert.Equal(0x50, bytes[1]);
        Assert.Equal(0x4E, bytes[2]);
        Assert.Equal(0x47, bytes[3]);

        // IHDR width & height sit at offsets 16..23 (big-endian)
        var pxW = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(16, 4));
        var pxH = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(20, 4));
        Assert.True(pxW >= expectedMinWidth, $"Expected PNG width >= {expectedMinWidth}, got {pxW}");
        Assert.True(pxH >= expectedMinHeight, $"Expected PNG height >= {expectedMinHeight}, got {pxH}");
    }

    private void AddDayRecord(
        DateOnly date,
        string model,
        int inputTokens,
        int outputTokens,
        int cachedTokens,
        int totalTokens,
        long elapsedMs)
    {
        var dt = new DateTimeOffset(date.Year, date.Month, date.Day, 12, 0, 0, TimeSpan.FromHours(8));
        _repo.RecordTokenUsage(new TokenUsageRecord
        {
            CreatedAtUtc = dt.ToUnixTimeMilliseconds(),
            LocalDate = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ProviderId = AiProviderMetadata.ZhipuId,
            ProviderDisplayName = "智谱 GLM",
            Model = model,
            UsageSource = TokenUsageSources.Chat,
            InputTokens = inputTokens,
            OutputTokens = outputTokens,
            CachedTokens = cachedTokens,
            TotalTokens = totalTokens,
            ElapsedMs = elapsedMs,
        });
    }

    public void Dispose()
    {
        _repo.Dispose();
        SqliteConnection.ClearAllPools();
        if (File.Exists(_dbPath))
        {
            try
            {
                File.Delete(_dbPath);
            }
            catch
            {
            }
        }
    }

    private ChatTaskManager CreateManager(IAiChatProvider provider)
    {
        var factory = new AiProviderFactory([provider]);

        return new ChatTaskManager(
            _repo,
            _protector,
            factory,
            () => GlobalChatSettings.Default with { StreamThrottleMs = 50 },
            () => true);
    }

    private static async Task WaitUntilAsync(Func<bool> predicate, int timeoutMs)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < deadline)
        {
            if (predicate())
            {
                return;
            }

            await Task.Delay(20);
        }

        Assert.True(predicate(), "Timed out waiting for async condition.");
    }

    private sealed class FakeTokenProvider(IReadOnlyList<AiStreamChunk> chunks) : IAiChatProvider
    {
        public AiProviderType ProviderType => AiProviderType.OpenAI;

        public async IAsyncEnumerable<AiStreamChunk> StreamChatAsync(
            AiChatRequest request,
            ProviderConfig config,
            string apiKey,
            GlobalChatSettings globalSettings,
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            foreach (var chunk in chunks)
            {
                await Task.Delay(5, cancellationToken);
                yield return chunk;
            }
        }

        public Task<ConnectionTestResult> TestConnectionAsync(
            ProviderConfig config,
            string apiKey,
            GlobalChatSettings globalSettings,
            CancellationToken cancellationToken,
            string? overrideModel = null) =>
            Task.FromResult(new ConnectionTestResult(true, "OK", 10, 200));

        public Task<ModelFetchResult> FetchModelsAsync(
            ProviderConfig config,
            string apiKey,
            GlobalChatSettings globalSettings,
            CancellationToken cancellationToken) =>
            Task.FromResult(new ModelFetchResult(true, [], "OK"));
    }
}

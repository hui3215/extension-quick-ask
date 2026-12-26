using System.Text.Json;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Services;
using ExtensionQuickAsk.Core.Storage;
using Xunit;

namespace ExtensionQuickAsk.Tests;

public sealed class HotpathAndLifecycleTests : IDisposable
{
    private readonly List<string> _tempDirs = [];

    [Fact]
    public async Task MermaidDiagramRenderer_PrunesDiskCacheByFileCount_KeepingNewest()
    {
        var cacheDir = CreateTempDir();
        var renderer = new MermaidDiagramRenderer(
            cacheDirectory: cacheDir,
            httpClientFactory: null,
            localRenderer: (_, _, _) => Task.FromResult<byte[]?>(CreateValidPngBytes(512)),
            isDarkThemeDetector: () => true,
            maxCachedFiles: 3,
            maxCacheBytes: 10 * 1024 * 1024,
            maxMemoryEntries: 16);

        var settings = GlobalChatSettings.Default with { MermaidRenderMode = MermaidRenderMode.LocalOnly };
        var paths = new List<string>();

        for (var i = 0; i < 6; i++)
        {
            var entry = await renderer.RenderAndCacheAsync($"graph TD\nN{i}-->N{i + 1}", settings);
            Assert.Equal(MermaidRenderState.Ready, entry.State);
            Assert.False(string.IsNullOrWhiteSpace(entry.ImageFilePath));
            paths.Add(entry.ImageFilePath!);
        }

        renderer.PruneCacheNow();

        var remainingPngs = Directory.GetFiles(cacheDir, "*.png");
        Assert.True(remainingPngs.Length <= 3, $"Expected at most 3 cached Mermaid PNGs, found {remainingPngs.Length}");

        // Newest 3 diagrams survive; oldest 3 are evicted
        Assert.False(File.Exists(paths[0]));
        Assert.False(File.Exists(paths[1]));
        Assert.False(File.Exists(paths[2]));
        Assert.True(File.Exists(paths[3]));
        Assert.True(File.Exists(paths[4]));
        Assert.True(File.Exists(paths[5]));
    }

    [Fact]
    public async Task MermaidDiagramRenderer_PrunesDiskCacheByByteBudget()
    {
        var cacheDir = CreateTempDir();
        var renderer = new MermaidDiagramRenderer(
            cacheDirectory: cacheDir,
            httpClientFactory: null,
            localRenderer: (_, _, _) => Task.FromResult<byte[]?>(CreateValidPngBytes(1200)),
            isDarkThemeDetector: () => false,
            maxCachedFiles: 50,
            maxCacheBytes: 3000,
            maxMemoryEntries: 50);

        var settings = GlobalChatSettings.Default with { MermaidRenderMode = MermaidRenderMode.LocalOnly };
        string? latestPath = null;

        for (var i = 0; i < 5; i++)
        {
            var entry = await renderer.RenderAndCacheAsync($"sequenceDiagram\nA->>B: msg {i}", settings);
            Assert.Equal(MermaidRenderState.Ready, entry.State);
            latestPath = entry.ImageFilePath;
        }

        renderer.PruneCacheNow();

        var files = Directory.GetFiles(cacheDir, "*.png").Select(p => new FileInfo(p)).ToList();
        var totalBytes = files.Sum(f => f.Length);
        Assert.True(totalBytes <= 3000, $"Expected total disk bytes <= 3000, got {totalBytes}");
        Assert.True(files.Count <= 2, $"Expected <= 2 files under 3000-byte budget, got {files.Count}");
        Assert.NotNull(latestPath);
        Assert.True(File.Exists(latestPath!));
    }

    [Fact]
    public async Task MermaidDiagramRenderer_PrunesInMemoryEntriesWithinCap()
    {
        var cacheDir = CreateTempDir();
        var renderer = new MermaidDiagramRenderer(
            cacheDirectory: cacheDir,
            httpClientFactory: null,
            localRenderer: (_, _, _) => Task.FromResult<byte[]?>(CreateValidPngBytes(256)),
            isDarkThemeDetector: () => true,
            maxCachedFiles: 50,
            maxCacheBytes: 10 * 1024 * 1024,
            maxMemoryEntries: 3);

        var settings = GlobalChatSettings.Default with { MermaidRenderMode = MermaidRenderMode.LocalOnly };

        for (var i = 0; i < 8; i++)
        {
            var entry = await renderer.RenderAndCacheAsync($"flowchart LR\nA{i}-->B{i}", settings);
            Assert.Equal(MermaidRenderState.Ready, entry.State);
        }

        Assert.True(renderer.MemoryEntryCount <= 3, $"Expected MemoryEntryCount <= 3, got {renderer.MemoryEntryCount}");
    }

    [Fact]
    public async Task MermaidDiagramRenderer_DeletedDiskFile_IsDetectedAndClearCacheEmptiesAll()
    {
        var cacheDir = CreateTempDir();
        var renderCalls = 0;
        var renderer = new MermaidDiagramRenderer(
            cacheDirectory: cacheDir,
            httpClientFactory: null,
            localRenderer: (_, _, _) =>
            {
                Interlocked.Increment(ref renderCalls);
                return Task.FromResult<byte[]?>(CreateValidPngBytes(300));
            },
            isDarkThemeDetector: () => true);

        var settings = GlobalChatSettings.Default with { MermaidRenderMode = MermaidRenderMode.LocalOnly };
        const string diagram = "graph LR\nStart-->End";

        var first = await renderer.RenderAndCacheAsync(diagram, settings);
        Assert.Equal(MermaidRenderState.Ready, first.State);
        Assert.Equal(1, renderCalls);
        Assert.True(File.Exists(first.ImageFilePath));

        // Delete cached file externally and verify GetOrQueueRender does not return stale path
        File.Delete(first.ImageFilePath!);
        var afterDelete = renderer.GetOrQueueRender(diagram, settings);
        Assert.NotEqual(MermaidRenderState.Ready, afterDelete.State);

        // Wait briefly for queued re-render to finish
        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (DateTime.UtcNow < deadline && !File.Exists(first.ImageFilePath!))
        {
            await Task.Delay(25);
        }

        Assert.True(File.Exists(first.ImageFilePath!));
        Assert.True(Volatile.Read(ref renderCalls) >= 2);

        renderer.ClearCache();
        Assert.Equal(0, renderer.MemoryEntryCount);
        Assert.Empty(Directory.GetFiles(cacheDir, "*.png"));
    }

    [Fact]
    public void TokenUsageDashboardCardBuilder_EstimateSeriesCostUsd_UsesModelPricingCatalogAndCustomPricing()
    {
        var customProvider = new ProviderConfig
        {
            ProviderId = "custom.gateway",
            DisplayName = "Custom Gateway",
            Protocol = ProviderProtocols.OpenAi,
            BaseUrl = "https://gateway.example.com/v1",
            IsCustom = true,
            Models =
            [
                new AiModelInfo
                {
                    Id = "my-custom-model",
                    InputPricePerMillionUsd = 2.0,
                    OutputPricePerMillionUsd = 6.0,
                    CachedInputPricePerMillionUsd = 0.5,
                },
            ],
        };

        var ollamaProvider = ProviderConfig.CreateFromCustomPreset(
            ProviderConfig.CustomPresets.First(p => p.PresetId == "ollama"));

        var providers = new Dictionary<string, ProviderConfig>(StringComparer.OrdinalIgnoreCase)
        {
            [customProvider.ProviderId] = customProvider,
            [ollamaProvider.ProviderId] = ollamaProvider,
        };

        var series = new List<ModelTrendSeries>
        {
            // Custom model: 0.5M uncached * $2 + 0.5M cached * $0.5 + 0.5M output * $6 = $1 + $0.25 + $3 = $4.25
            new("my-custom-model", "my-custom-model", customProvider.ProviderId, 1_500_000, 1_000_000, 500_000, 500_000, 10, 0, new Dictionary<DateOnly, ModelDailyPoint>()),
            // Local Ollama model (unpriced -> ignored cleanly)
            new("qwen2.5-coder:7b", "qwen2.5-coder:7b", ollamaProvider.ProviderId, 100_000, 60_000, 0, 40_000, 5, 1, new Dictionary<DateOnly, ModelDailyPoint>()),
            // Synthetic __other__ bucket -> skipped cleanly
            new("__other__", "其他模型", string.Empty, 10_000, 6_000, 0, 4_000, 1, 2, new Dictionary<DateOnly, ModelDailyPoint>()),
        };

        var total = TokenUsageDashboardCardBuilder.EstimateSeriesCostUsd(series, providers);
        Assert.NotNull(total);
        Assert.Equal(4.25, total!.Value, precision: 4);

        // Series with only unpriced local Ollama model returns null
        var localOnly = TokenUsageDashboardCardBuilder.EstimateSeriesCostUsd([series[1]], providers);
        Assert.Null(localOnly);

        // Verify activity header & trend cards emit valid JSON for custom calculated cost
        var overview = new TokenActivityOverview(1_610_000, 16, 500_000, "2026-12-18", 120_000, 3, 5, 4);
        var headerJson = TokenUsageDashboardCardBuilder.BuildActivityHeaderCardJson(
            overview,
            TokenActivityMode.Daily,
            showEstimatedCost: true,
            allTimeEstimatedCostUsd: total);
        using var doc = JsonDocument.Parse(headerJson);
        Assert.Equal("AdaptiveCard", doc.RootElement.GetProperty("type").GetString());
        Assert.Contains("$4.25", headerJson, StringComparison.Ordinal);
    }

    [Fact]
    public void GlobalChatSettings_AllowRemoteImageLoading_DefaultsTrue_AndSupportsOverride()
    {
        Assert.True(GlobalChatSettings.Default.AllowRemoteImageLoading);

        var disabled = GlobalChatSettings.Default with { AllowRemoteImageLoading = false };
        Assert.False(disabled.AllowRemoteImageLoading);
    }

    [Fact]
    public void EnterToSendIdlePolicy_DeactivatesAfterUnfocusedThreshold_AndResetsOnQuickReturn()
    {
        var policy = new EnterToSendIdlePolicy(
            unfocusedDeactivateThresholdMs: 10_000,
            searchBoxDeactivateThresholdMs: 1_500);

        // Initial focus loss enters event-driven wait with full remaining budget
        var d0 = policy.Evaluate(EnterToSendObservationKind.CmdPalUnfocused, nowMs: 1_000);
        Assert.Equal(EnterToSendIdleAction.WaitForForegroundOrTimeout, d0.Action);
        Assert.Equal(10_000, d0.WaitTimeoutMs);

        // Still unfocused 4s later -> remaining budget shrinks to 6s
        var d1 = policy.Evaluate(EnterToSendObservationKind.CmdPalUnfocused, nowMs: 5_000);
        Assert.Equal(EnterToSendIdleAction.WaitForForegroundOrTimeout, d1.Action);
        Assert.Equal(6_000, d1.WaitTimeoutMs);

        // Quick Alt+Tab back to CmdPal composer resets unfocused grace window
        var dBack = policy.Evaluate(EnterToSendObservationKind.ComposerFocused, nowMs: 6_000);
        Assert.Equal(EnterToSendIdleAction.Poll, dBack.Action);
        Assert.Equal(EnterToSendIdlePolicy.DefaultFocusedPollIntervalMs, dBack.WaitTimeoutMs);

        // Unfocused again starts a fresh 10s window and deactivates cleanly once elapsed
        var d2 = policy.Evaluate(EnterToSendObservationKind.CmdPalUnfocused, nowMs: 20_000);
        Assert.Equal(EnterToSendIdleAction.WaitForForegroundOrTimeout, d2.Action);
        Assert.Equal(10_000, d2.WaitTimeoutMs);

        var d3 = policy.Evaluate(EnterToSendObservationKind.CmdPalUnfocused, nowMs: 30_000);
        Assert.Equal(EnterToSendIdleAction.DeactivateComposer, d3.Action);
    }

    [Fact]
    public void EnterToSendIdlePolicy_DeactivatesOnSustainedSearchBoxFocus_ButNotDuringLongReading()
    {
        var policy = new EnterToSendIdlePolicy(
            unfocusedDeactivateThresholdMs: 15_000,
            searchBoxDeactivateThresholdMs: 1_500);

        // Reading response body (other CmdPal control) never triggers deactivation
        for (var t = 0L; t <= 120_000; t += 10_000)
        {
            var reading = policy.Evaluate(EnterToSendObservationKind.CmdPalOtherControlFocused, nowMs: t);
            Assert.Equal(EnterToSendIdleAction.Poll, reading.Action);
            Assert.Equal(EnterToSendIdlePolicy.DefaultCmdPalIdlePollIntervalMs, reading.WaitTimeoutMs);
        }

        // Navigating to CmdPal Home / another extension focuses SearchBox -> deactivates after threshold
        var s0 = policy.Evaluate(EnterToSendObservationKind.CmdPalSearchBoxFocused, nowMs: 200_000);
        Assert.Equal(EnterToSendIdleAction.Poll, s0.Action);

        var s1 = policy.Evaluate(EnterToSendObservationKind.CmdPalSearchBoxFocused, nowMs: 201_000);
        Assert.Equal(EnterToSendIdleAction.Poll, s1.Action);

        var s2 = policy.Evaluate(EnterToSendObservationKind.CmdPalSearchBoxFocused, nowMs: 201_500);
        Assert.Equal(EnterToSendIdleAction.DeactivateComposer, s2.Action);
    }

    [Fact]
    public void SqliteChatRepository_GetSessionsByIds_BatchLoadsDistinctExistingSessions()
    {
        var dbPath = Path.Combine(CreateTempDir(), "batch_sessions.db");
        using var repo = new SqliteChatRepository(dbPath);
        repo.Initialize();

        var s1 = repo.CreateSession(new ChatSession { Title = "Alpha", ProviderId = AiProviderMetadata.OpenAiId, Model = "gpt-4.1-mini" });
        var s2 = repo.CreateSession(new ChatSession { Title = "Beta", ProviderId = AiProviderMetadata.DeepSeekId, Model = "deepseek-chat", IsPinned = true });
        _ = repo.CreateSession(new ChatSession { Title = "Gamma", ProviderId = AiProviderMetadata.OpenAiId, Model = "gpt-4.1-mini" });

        var found = repo.GetSessionsByIds([s1.Id, s2.Id, s1.Id, "missing-id", "", "   "]);
        Assert.Equal(2, found.Count);
        Assert.Equal("Alpha", found[s1.Id].Title);
        Assert.Equal("Beta", found[s2.Id].Title);
        Assert.True(found[s2.Id].IsPinned);
        Assert.Empty(repo.GetSessionsByIds([]));
    }

    public void Dispose()
    {
        foreach (var dir in _tempDirs)
        {
            if (Directory.Exists(dir))
            {
                try
                {
                    Directory.Delete(dir, recursive: true);
                }
                catch
                {
                }
            }
        }
    }

    private string CreateTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"quickask_hotpath_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        _tempDirs.Add(dir);
        return dir;
    }

    private static byte[] CreateValidPngBytes(int totalBytes)
    {
        var bytes = new byte[Math.Max(128, totalBytes)];
        // Standard PNG signature
        bytes[0] = 0x89;
        bytes[1] = 0x50;
        bytes[2] = 0x4E;
        bytes[3] = 0x47;
        bytes[4] = 0x0D;
        bytes[5] = 0x0A;
        bytes[6] = 0x1A;
        bytes[7] = 0x0A;
        return bytes;
    }
}
